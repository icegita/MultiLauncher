using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MultiLauncher;

// 引擎版本来源（DEC-246）：Strata 0.2.16 起引擎搬进用户组件目录
//（%LOCALAPPDATA%\Strata\components），源码仓里的 engine\BUILD.json 只是历史旧副本 ——
// 左栏「版本」行必须读**在用**组件引擎，不再读那份 0.1.72。
// 定位优先级：engine.pinned（手动回退选中的文件夹）> shapes\<shape>\engine\ 下版本号最大的
//（官方 newest_installed_version 口径）> components\engine\ 下版本号最大的 > 旧布局 engine\BUILD.json。
// 版本号优先问引擎 exe 自己（--version），读不到才退该文件夹 BUILD.json，再退旧布局那份。
public partial class MainForm
{
    /// <summary>组件根：与官方 strata.py 同口径（STRATA_COMPONENTS_DIR 优先，否则 %LOCALAPPDATA%\Strata\components）。</summary>
    internal static string EngineComponentsDir()
    {
        var env = Environment.GetEnvironmentVariable("STRATA_COMPONENTS_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Strata", "components");
    }

    /// <summary>版本号长什么样（`0.1.81` 这种数字点分串）；自检断言与选文件夹共用一条判据。</summary>
    internal static bool LooksLikeEngineVersion(string v) => v.Length > 0 && Regex.IsMatch(v, @"^\d+(?:\.\d+)+$");

    /// <summary>从 `strata.exe --version` 的输出里取版本号（实测首行 `strata 0.1.81`）。</summary>
    internal static string ParseEngineVersionOutput(string output)
    {
        if (string.IsNullOrEmpty(output)) return "";
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("strata ", StringComparison.OrdinalIgnoreCase)) continue;
            var rest = line.Substring("strata ".Length).Trim();
            var m = Regex.Match(rest, @"^\d+(?:\.\d+)+");
            if (m.Success) return m.Value;
        }
        return "";
    }

    /// <summary>组件文件夹名开头的版本号（`0.1.81-windows-x86_64-cuda-cuda13` → `0.1.81`）。</summary>
    internal static string ParseEngineFolderVersion(string folderName)
    {
        var m = Regex.Match(folderName ?? "", @"^(\d+(?:\.\d+)+)");
        return m.Success ? m.Groups[1].Value : "";
    }

    internal static string ReadBuildJsonVersion(string path)
    {
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            return node?["version"]?.GetValue<string>() ?? "";
        }
        catch { return ""; }
    }

    /// <summary>state.json 的 `engine.pinned`：手动回退选的文件夹名（拒绝带路径分隔符的值，防指到组件目录外）。</summary>
    internal static string ReadPinnedEngineFolder(string componentsDir)
    {
        try
        {
            var path = Path.Combine(componentsDir, ".updates", "state.json");
            if (!File.Exists(path)) return "";
            var data = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            var value = data?["engine"]?["pinned"]?.GetValue<string>() ?? "";
            if (value.Length == 0 || value == "." || value == ".." || value.Contains('/') || value.Contains('\\')) return "";
            return value;
        }
        catch { return ""; }
    }

    static bool HasEnginePackageFiles(string dir)
        => File.Exists(Path.Combine(dir, "strata.exe"))
           || File.Exists(Path.Combine(dir, "BUILD.json"))
           || File.Exists(Path.Combine(dir, "engine-component.json"));

    /// <summary>定位在用引擎的版本文件夹（只读盘，不起进程）。找不到返回 ""。componentsDir 可注入（自检喂临时目录）。</summary>
    internal static string FindInUseEngineDir(string componentsDir)
    {
        if (string.IsNullOrWhiteSpace(componentsDir) || !Directory.Exists(componentsDir)) return "";
        var candidates = new List<(string Dir, string Version, bool Shape)>();
        try
        {
            var shapesDir = Path.Combine(componentsDir, "shapes");
            if (Directory.Exists(shapesDir))
            {
                foreach (var shapeDir in Directory.GetDirectories(shapesDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    var engineDir = Path.Combine(shapeDir, "engine");
                    if (!Directory.Exists(engineDir)) continue;
                    foreach (var pkg in Directory.GetDirectories(engineDir))
                    {
                        var ver = ParseEngineFolderVersion(Path.GetFileName(pkg));
                        if (ver.Length == 0 || !HasEnginePackageFiles(pkg)) continue;
                        candidates.Add((pkg, ver, true));
                    }
                }
            }
            var mainEngine = Path.Combine(componentsDir, "engine");
            if (Directory.Exists(mainEngine))
            {
                foreach (var pkg in Directory.GetDirectories(mainEngine))
                {
                    var ver = ParseEngineFolderVersion(Path.GetFileName(pkg));
                    if (ver.Length == 0 || !HasEnginePackageFiles(pkg)) continue;
                    candidates.Add((pkg, ver, false));
                }
            }
        }
        catch { return ""; }
        if (candidates.Count == 0) return "";
        string pinned = ReadPinnedEngineFolder(componentsDir);
        if (pinned.Length > 0)
        {
            var hit = candidates.FirstOrDefault(c => string.Equals(Path.GetFileName(c.Dir), pinned, StringComparison.OrdinalIgnoreCase));
            if (hit.Dir is not null) return hit.Dir;
        }
        // shape 引擎优先于主引擎：模板里用的是 `component:strata-q4-lite` 这一档（本机只有 shape 引擎）
        var shapePool = candidates.Where(c => c.Shape).ToList();
        var pool = shapePool.Count > 0 ? shapePool : candidates;
        var best = pool[0];
        foreach (var c in pool.Skip(1))
        {
            int cmp = CompareVersion(c.Version, best.Version);
            if (cmp > 0 || (cmp == 0 && string.CompareOrdinal(Path.GetFileName(c.Dir), Path.GetFileName(best.Dir)) > 0)) best = c;
        }
        return best.Dir;
    }

    /// <summary>跑 `strata.exe --version` 取版本；超时 / 非零 / 读不到都返回 ""（调用方回退 BUILD.json）。stderr 不进日志。</summary>
    internal static string ProbeEngineExeVersion(string exePath, int timeoutMs = 5000)
    {
        if (!File.Exists(exePath)) return "";
        try
        {
            var psi = new ProcessStartInfo(exePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("--version");
            using var p = Process.Start(psi);
            if (p is null) return "";
            var stdout = new StringBuilder();
            p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (stdout) stdout.AppendLine(e.Data); };
            p.ErrorDataReceived += (_, _) => { };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch { /* 已经退了 */ }
                return "";
            }
            p.WaitForExit();      // 参数化的 WaitForExit 不保证异步输出已读完，补一次无参调用收尾
            if (p.ExitCode != 0) return "";
            string text;
            lock (stdout) text = stdout.ToString();
            return ParseEngineVersionOutput(text);
        }
        catch { return ""; }
    }

    static readonly Dictionary<string, string> _engineExeVersionCache = new(StringComparer.OrdinalIgnoreCase);
    static readonly object _engineExeVersionCacheGate = new();

    /// <summary>带缓存的 exe 版本探测：按 (路径 + 修改时间 + 大小) 记结果，同一个 exe 一个进程只真跑一次。
    /// 必须缓存：更新窗 / 设置窗的 RefreshUi 挂在 PokeUpdateUi 上，升级解压/覆盖会上万次进度回调，
    /// 每次都真拉 63ms 的 strata.exe --version 会把 UI 线程堵死（2026-12-16 实跑抓到的卡死双箭头）。</summary>
    internal static string ProbeEngineExeVersionCached(string exePath)
    {
        if (!File.Exists(exePath)) return "";
        string key;
        try
        {
            var fi = new FileInfo(exePath);
            key = exePath + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
        }
        catch { return ""; }
        lock (_engineExeVersionCacheGate)
        {
            if (_engineExeVersionCache.TryGetValue(key, out var hit)) return hit;
        }
        string v = ProbeEngineExeVersion(exePath);
        if (v.Length > 0)
        {
            lock (_engineExeVersionCacheGate)
            {
                if (_engineExeVersionCache.Count > 32) _engineExeVersionCache.Clear();
                _engineExeVersionCache[key] = v;
            }
        }
        return v;
    }

    /// <summary>ReadEngineVersion 的可注入版本：自检喂临时组件目录，不碰真实 %LOCALAPPDATA%。</summary>
    internal static string ReadEngineVersionFrom(string root, string componentsDir)
    {
        try
        {
            var dir = FindInUseEngineDir(componentsDir);
            if (dir.Length > 0)
            {
                string v = VersionProbeDisabledForTest ? "" : ProbeEngineExeVersionCached(Path.Combine(dir, "strata.exe"));
                if (v.Length > 0) return v;
                v = ReadBuildJsonVersion(Path.Combine(dir, "BUILD.json"));
                if (v.Length > 0) return v;
            }
            return ReadBuildJsonVersion(Path.Combine(root, "engine", "BUILD.json"));
        }
        catch { return ""; }
    }
}
