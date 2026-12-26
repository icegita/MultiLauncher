using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace MultiLauncher;

// 引擎升级的官方签名 feed 通道（DEC-246）：`<python> <terminal>\strata.py update`。
// 旧路 `setup.py --update` 只在引擎低于 MIN_ENGINE 地板时才换（本机 0.1.79/0.1.81 高于地板 → 一个字节不动），
// 不是升级通道。新路一次 upgrade 最多两趟：
//   ① `update --check --output json` 读 feed 决策（Control 落后就先跑一趟 `--no-engine` 只升 Control ——
//      官方要新 Control 接管之后才切引擎）；
//   ② 完整 `update --output json --yes --stop-model --start-again`（不加 `--want-engine`：本机模板用的是
//      `component:strata-q4-lite` shape 引擎，加它会把用不到的 Strata 主引擎 527 MB 也一并装下来）。
// 收尾按 json 的结构化结果判（ok:true 且版本升到 offered），不再读 engine\BUILD.json。
public partial class MainForm
{
    internal const int EngineUpdateCheckTimeoutMs = 90_000;       // --check 只读 feed，无响应别让界面傻等
    internal const int EngineUpdateTimeoutMs = 15 * 60_000;       // 完整更新含 500 MB+ 下载，给足但要有上限
    internal const int EngineUpdateTimeoutCode = 124;             // 超时（映射到 EngineUpdateResultText 的明确文案）
    internal const int EngineUpdateIncompleteCode = 125;          // 命令返回成功但版本没到 feed 给的 offered

    /// <summary>新布局 = `terminal\strata.py`；旧布局回退候选只用于报错路径展示。找不到返回期望的那一份路径。</summary>
    internal static string EngineUpdateScriptOf(StrataLayout layout)
    {
        var candidates = new[]
        {
            Path.Combine(layout.SetupWorkingDir, "strata.py"),
            Path.Combine(layout.Root, "terminal", "strata.py"),
            Path.Combine(layout.Root, "strata.py"),
        };
        foreach (var p in candidates)
            if (File.Exists(p)) return p;
        return candidates[1];
    }

    /// <summary>`--check --output json` 的决策快照。Installed/Offered 指的是**这条机器上在用的那一档引擎**：
    /// 有 shape 引擎就是该 shape（本机 q4_lite），没有就读 Strata 主引擎。</summary>
    internal sealed record EngineCheckSnapshot(
        string Shape, string Installed, string Offered, bool EngineUpdateAvailable,
        string ControlInstalled, bool ControlUpdateAvailable);

    /// <summary>`update --output json` 的结果：Ok = 顶层 ok 且目标行不是 failed；After = 目标行更新后的版本（current 时取 installed_before）。</summary>
    internal sealed record EngineUpdateOutcome(bool Ok, int ExitCode, string After, string Error);

    internal sealed record EngineUpdateRun(int Code, string Before, string After);

    static string JsonStr(JsonObject o, string key)
    {
        try { return o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s ?? "" : ""; }
        catch { return ""; }
    }

    static string JsonVersion(JsonNode? n)
    {
        try
        {
            if (n is JsonValue v && v.TryGetValue<string>(out var s)) return s ?? "";
            if (n is JsonObject o) return JsonStr(o, "version");
        }
        catch { }
        return "";
    }

    static JsonObject? ParseJsonObjectLoose(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var trimmed = text.Trim();
        try { if (JsonNode.Parse(trimmed) is JsonObject whole) return whole; } catch { }
        foreach (var line in trimmed.Split('\n').Reverse())
        {
            var s = line.Trim();
            if (s.Length == 0 || s[0] != '{') continue;
            try { if (JsonNode.Parse(s) is JsonObject one) return one; } catch { }
        }
        return null;
    }

    /// <summary>解析 `update --check --output json` 的输出（纯函数，自检喂样本）。不是 JSON / 顶层 ok 不为 true / 缺字段返回 null。</summary>
    internal static EngineCheckSnapshot? ParseEngineCheckJson(string json)
    {
        var root = ParseJsonObjectLoose(json);
        if (root is null) return null;
        if (!(root["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var okFlag) && okFlag)) return null;
        string shape = "", installed = "", offered = "";
        bool avail = false;
        if (root["shape_engines"] is JsonArray rows && rows.Count > 0)
        {
            JsonObject? pick = null;
            foreach (var n in rows)
            {
                if (n is not JsonObject row) continue;
                if (pick is null) pick = row;
                if (string.Equals(JsonStr(row, "shape"), "q4_lite", StringComparison.OrdinalIgnoreCase)) { pick = row; break; }
            }
            if (pick is not null)
            {
                shape = JsonStr(pick, "shape");
                installed = JsonStr(pick, "installed");
                offered = JsonStr(pick, "offered");
                avail = JsonStr(pick, "status") == "available";
            }
        }
        if (shape.Length == 0 && root["engine"] is JsonObject eng)
        {
            installed = JsonVersion(eng["installed"]);
            offered = JsonVersion(eng["offered"]);
            var st = JsonStr(eng, "status");
            avail = st is "available" or "install";
        }
        string controlInstalled = "";
        bool controlAvail = false;
        if (root["control"] is JsonObject ctl)
        {
            controlInstalled = JsonStr(ctl, "installed");
            controlAvail = JsonStr(ctl, "status") == "available";
        }
        return new EngineCheckSnapshot(shape, installed, offered, avail, controlInstalled, controlAvail);
    }

    /// <summary>解析 `update --output json` 的输出（纯函数）。shape 非空 = 找该 shape 的结果行；空 = 找 component=="engine" 行。
    /// 顶层失败（ok:false / error 事件 / 任意 failed 行）都会把错误原文带出来。</summary>
    internal static EngineUpdateOutcome ParseEngineUpdateJson(string json, string shape)
    {
        try
        {
            var root = ParseJsonObjectLoose(json);
            if (root is null) return new EngineUpdateOutcome(false, -1, "", "strata.py 的输出不是 JSON");
            bool ok = false;
            try { if (root["ok"] is JsonValue ov && ov.TryGetValue<bool>(out var b)) ok = b; } catch { }
            int exitCode = -1;
            try { if (root["exit_code"] is JsonValue ev && ev.TryGetValue<int>(out var ic)) exitCode = ic; } catch { }
            if (exitCode < 0 && ok) exitCode = 0;
            string error = "";
            if (root["error"] is JsonObject err) error = JsonStr(err, "message");
            string after = "";
            if (root["results"] is JsonArray results)
            {
                JsonObject? pick = null;
                foreach (var n in results)
                {
                    if (n is not JsonObject row) continue;
                    string rowShape = JsonStr(row, "shape");
                    string comp = JsonStr(row, "component");
                    string status = JsonStr(row, "status");
                    bool isTarget = shape.Length > 0
                        ? string.Equals(rowShape, shape, StringComparison.OrdinalIgnoreCase)
                        : comp == "engine";
                    if (status == "failed" && error.Length == 0)
                    {
                        var rowErr = JsonStr(row, "error");
                        if (rowErr.Length > 0) error = rowErr;
                    }
                    if (isTarget)
                    {
                        pick = row;
                        if (status != "failed") break;
                    }
                }
                if (pick is not null)
                {
                    after = JsonVersion(pick["installed_after"]);
                    if (after.Length == 0) after = JsonVersion(pick["installed_before"]);
                    if (JsonStr(pick, "status") == "failed") ok = false;
                }
            }
            if (!ok && exitCode == 0) exitCode = -1;
            return new EngineUpdateOutcome(ok, exitCode, after, error);
        }
        catch (Exception ex) { return new EngineUpdateOutcome(false, -1, "", "解析更新结果失败：" + ex.Message); }
    }

    static string EngineUpdateErrorDetail(string stdoutText, string stderrTail)
    {
        var root = ParseJsonObjectLoose(stdoutText);
        if (root?["error"] is JsonObject err)
        {
            var msg = JsonStr(err, "message");
            if (msg.Length > 0) return msg;
        }
        var clean = (stderrTail ?? "").Trim();
        if (clean.Length > 400) clean = clean.Substring(clean.Length - 400);
        return clean.Replace("\r", "").Replace("\n", " ");
    }

    /// <summary>给 strata.py 子进程注入 sitecustomize.py：让 urllib 请求默认带 Connection: close。
    /// 上游 netpolicy 的 keep-alive 连接复用在 GitHub release-assets CDN 上会多跳一条 301 →
    /// github.com/github-production-release-asset/... → 404，造成「源码升级成功、引擎同步失败」；
    /// 实测连 Range 分块请求也中招（无 close 直接 404、带 close 206），所以更新子进程统一关复用，
    /// 代价是 netpolicy 注释里那条高 RTT 链路加速（9.2 → 1.1 MB/s）在更新子进程内失效——这是绕开 404 的必要取舍。
    /// 不动上游源码、不动 feed 与签名，上游修好后也仍兼容；内容没变不重写，变了先写临时文件再原子改名，
    /// 免得并发起子进程时读到半截 sitecustomize.py。</summary>
    internal static string EnsureNoReusePatchDir()
    {
        var dir = Path.Combine(TempDir(), "strata-netpatch");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "sitecustomize.py");
        if (!File.Exists(file) || File.ReadAllText(file) != NoReuseSitecustomize)
        {
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, NoReuseSitecustomize, new UTF8Encoding(false));
            File.Move(tmp, file, true);
        }
        return dir;
    }

    /// <summary>找出用户 PYTHONPATH 里最先出现的 sitecustomize.py 所在目录，交给子进程补丁链式加载，避免前插补丁遮蔽用户钩子。</summary>
    internal static string UserSitecustomizeDirOf(string pythonPath)
    {
        if (pythonPath.Length == 0) return "";
        foreach (var dir in pythonPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var clean = dir.Trim().Trim('"');
            if (clean.Length == 0) continue;
            try
            {
                var file = Path.Combine(clean, "sitecustomize.py");
                if (File.Exists(file)) return Path.GetDirectoryName(file) ?? "";
            }
            catch { /* 非法路径跳过 */ }
        }
        return "";
    }

    internal const string NoReuseSitecustomize =
        "import os, urllib.request\n"
        + "_orig_init = urllib.request.Request.__init__\n"
        + "def _init(self, url, data=None, headers={}, origin_req_host=None, unverifiable=False, method=None):\n"
        + "    headers = dict(headers)\n"
        + "    if not any(str(k).lower() == 'connection' for k in headers):\n"
        + "        headers['Connection'] = 'close'\n"
        + "    return _orig_init(self, url, data, headers, origin_req_host, unverifiable, method)\n"
        + "urllib.request.Request.__init__ = _init\n"
        + "_orig_dir = os.environ.get('STRATA_ORIG_SITECUSTOMIZE_DIR')\n"
        + "if _orig_dir:\n"
        + "    import importlib.util, sys\n"
        + "    _p = os.path.join(_orig_dir, 'sitecustomize.py')\n"
        + "    if os.path.isfile(_p):\n"
        + "        _spec = importlib.util.spec_from_file_location('sitecustomize_user', _p)\n"
        + "        if _spec and _spec.loader:\n"
        + "            _mod = importlib.util.module_from_spec(_spec)\n"
        + "            sys.modules['sitecustomize_user'] = _mod\n"
        + "            _spec.loader.exec_module(_mod)\n";

    /// <summary>跑一次 strata.py 并把 stdout 原样带回（JSON 模式 stdout 是单个 JSON 对象）；stderr 逐行交给 onLine，不进 stdout 缓冲。
    /// 超时杀整棵进程树并返回 TimedOut=true。</summary>
    internal static (int Code, string Stdout, string StderrTail, bool TimedOut) RunStrataUpdateJson(
        string python, string script, IEnumerable<string> args, string? cwd, int timeoutMs, Action<string> onLine)
    {
        var psi = new ProcessStartInfo(python)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        var patchDir = EnsureNoReusePatchDir();
        var oldPythonPath = Environment.GetEnvironmentVariable("PYTHONPATH") ?? "";
        var origSite = UserSitecustomizeDirOf(oldPythonPath);
        if (origSite.Length > 0) psi.Environment["STRATA_ORIG_SITECUSTOMIZE_DIR"] = origSite;
        psi.Environment["PYTHONPATH"] = patchDir + (oldPythonPath.Length > 0 ? Path.PathSeparator + oldPythonPath : "");
        psi.ArgumentList.Add(script);
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (cwd is not null) psi.WorkingDirectory = cwd;
        using var p = Process.Start(psi);
        if (p is null) return (-1, "", "进程起不来", false);
        var stdout = new StringBuilder();
        var stderrTail = new StringBuilder();
        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (stdout) stdout.AppendLine(e.Data);
        };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (stderrTail) stderrTail.AppendLine(e.Data);
            onLine(e.Data);
        };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(true); } catch { /* 已经退了 */ }
            return (-1, "", "", true);
        }
        p.WaitForExit();
        int code = p.ExitCode;
        string outText, errText;
        lock (stdout) outText = stdout.ToString();
        lock (stderrTail) errText = stderrTail.ToString();
        return (code, outText, errText, false);
    }

    /// <summary>引擎升级整条路（「引擎更新」按钮与源码升级里的「同时更新引擎」共用）：
    /// 先 check 读决策，Control 落后先跑一趟 `--no-engine`，再跑完整 update；返回收尾文案要喂的 (Code, Before, After)。</summary>
    internal EngineUpdateRun RunStrataEngineUpdate(StrataLayout layout, string root)
    {
        string python = layout.Python;
        string script = EngineUpdateScriptOf(layout);
        string before = ReadEngineVersion(root);
        if (python.Length == 0 || !File.Exists(script))
        {
            LogS("引擎更新：找不到 Python 环境或 strata.py（" + script + "），本机保持原样。");
            return new EngineUpdateRun(-1, before, before);
        }

        LogS($"$ 检查引擎更新: {Path.GetFileName(python)} {script} update --check --output json");
        var chk = RunStrataUpdateJson(python, script,
            new[] { "update", "--check", "--output", "json" },
            layout.SetupWorkingDir, EngineUpdateCheckTimeoutMs, line => LogS(line));
        if (chk.TimedOut)
        {
            LogS("引擎更新检查超时（联网无响应），未做任何改动。");
            return new EngineUpdateRun(EngineUpdateTimeoutCode, before, before);
        }
        var snap = chk.Code == 0 ? ParseEngineCheckJson(chk.Stdout) : null;
        if (snap is null)
        {
            string detail = EngineUpdateErrorDetail(chk.Stdout, chk.StderrTail);
            LogS($"引擎更新检查失败（exit code {chk.Code}）" + (detail.Length > 0 ? "：" + detail : "：读不到结构化结果"));
            return new EngineUpdateRun(chk.Code != 0 ? chk.Code : -1, before, before);
        }
        if (snap.Installed.Length > 0) before = snap.Installed;
        static string Show(string v) => v.Length > 0 ? "v" + v : "未知";
        LogS($"引擎更新检查：在用{(snap.Shape.Length > 0 ? " " + snap.Shape : "主")}引擎 {Show(snap.Installed)}，"
            + $"feed 给 {Show(snap.Offered)}；Control {(snap.ControlUpdateAvailable
                ? Show(snap.ControlInstalled) + " 落后、先单独升一遍"
                : Show(snap.ControlInstalled) + " 已是最新")}");

        if (snap.ControlUpdateAvailable)
        {
            LogS($"$ 先更新 Control: {Path.GetFileName(python)} {script} update --output json --yes --stop-model --start-again --no-engine");
            var ctl = RunStrataUpdateJson(python, script,
                new[] { "update", "--output", "json", "--yes", "--stop-model", "--start-again", "--no-engine" },
                layout.SetupWorkingDir, EngineUpdateTimeoutMs, line => LogS(line));
            if (ctl.TimedOut)
            {
                LogS("Control 更新超时（15 分钟），已中止：引擎未动。");
                return new EngineUpdateRun(EngineUpdateTimeoutCode, before, before);
            }
            var ctlOut = ParseEngineUpdateJson(ctl.Stdout, "");
            if (ctl.Code != 0 || !ctlOut.Ok)
            {
                string detail = ctlOut.Error.Length > 0 ? ctlOut.Error : EngineUpdateErrorDetail(ctl.Stdout, ctl.StderrTail);
                LogS($"Control 更新没有完成（exit code {ctl.Code}）" + (detail.Length > 0 ? "：" + detail : "") + "：引擎未动。");
                return new EngineUpdateRun(ctl.Code != 0 ? ctl.Code : -1, before, before);
            }
            LogS("Control 已更新；接着升引擎。");
        }

        LogS($"$ 更新引擎: {Path.GetFileName(python)} {script} update --output json --yes --stop-model --start-again（官方签名 feed，不动源码）");
        var upd = RunStrataUpdateJson(python, script,
            new[] { "update", "--output", "json", "--yes", "--stop-model", "--start-again" },
            layout.SetupWorkingDir, EngineUpdateTimeoutMs, line => LogS(line));
        if (upd.TimedOut)
        {
            LogS("引擎更新超时（15 分钟），已中止：详见日志。");
            return new EngineUpdateRun(EngineUpdateTimeoutCode, before, before);
        }
        var outcome = ParseEngineUpdateJson(upd.Stdout, snap.Shape);
        string after = outcome.After.Length > 0 ? outcome.After : before;
        if (upd.Code != 0 || !outcome.Ok)
        {
            string detail = outcome.Error.Length > 0 ? outcome.Error : EngineUpdateErrorDetail(upd.Stdout, upd.StderrTail);
            int code = upd.Code != 0 ? upd.Code : outcome.ExitCode;
            LogS($"引擎更新没有完成（exit code {code}）" + (detail.Length > 0 ? "：" + detail : ""));
            return new EngineUpdateRun(code, before, after);
        }
        if (snap.Offered.Length > 0 && CompareVersion(after, snap.Offered) != 0)
        {
            LogS($"引擎更新命令返回成功，但版本没到 feed 给的新版（期望 {Show(snap.Offered)}，实际 {Show(after)}）。");
            return new EngineUpdateRun(EngineUpdateIncompleteCode, before, after);
        }
        LogS($"引擎更新完成：{Show(before)} → {Show(after)}");
        return new EngineUpdateRun(0, before, after);
    }
}
