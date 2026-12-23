using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MultiLauncher;

internal sealed record MuseVolumeInfo(string Name, string Url, string Sha, long Size);

internal sealed record MusePackageRelease(string Tag, string Notes, string PageUrl, string Published,
    string FirstAssetName, List<MuseVolumeInfo> Volumes, string Error);

/// <summary>Muse 解压计划：Entry = 解压目录下的相对路径（`/` 分隔），Rel = 相对包根/目标安装目录的路径（`/` 分隔）。</summary>
internal readonly record struct NinferMusePlan(List<(string Entry, string Rel)> Items, string Error);

// DEC-268：Muse 7z 自动整套链的纯函数面（从 MainForm.UpdateNinferMuse.cs 按职责拆出，判据不改）——
// 资产挑选、分卷归组、Release 解析、BUILD-INFO 版本与解压白名单规划，全部无副作用供自检直调（含红侧）。
public partial class MainForm
{
    // ---------------- 纯函数：资产挑选、分卷归组、发布解析 ----------------

    /// <summary>compute capability（如 "8.9" 或已去点的 "89"）→ 包名 sm 列表里的记号（"89"；"12.0a" → "120a"）。认不出返回空串。</summary>
    internal static string MuseSmTokenFromCap(string? computeCap)
    {
        var m = Regex.Match((computeCap ?? "").Trim(), @"^(\d+)(?:\.(\d+))?([a-zA-Z]?)$");
        return m.Success ? m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value.ToLowerInvariant() : "";
    }

    /// <summary>包名里 `-sm` 段携带的架构清单（如 "75-80-86-89-120a"）；Dual 包不带 `-sm` 段 → 返回空串。</summary>
    internal static string MuseSmListInAssetName(string? assetName)
    {
        var n = assetName ?? "";
        int i = n.IndexOf("-sm", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return "";
        // sm 清单本身是横杠分隔的（如 sm75-80-86-89-120a-<commit>）：逐段收 arch 记号（2~3 位数字 + 可选单字母），
        // 遇到非 arch 段（commit 哈希、7z、说明词）即停 —— 不能在第一个横杠就停，否则 75-80-86-89 只剩 75。
        var parts = n[(i + 1)..].Split('-');      // parts[0] = "sm75..."（或 "sm75.7z..."）
        if (parts.Length == 0) return "";
        var tokens = new List<string>();
        for (int k = 0; k < parts.Length; k++)
        {
            var seg = k == 0 ? parts[k][2..] : parts[k];
            int dot = seg.IndexOf('.');
            if (dot >= 0) seg = seg[..dot];
            if (seg.Length == 0 || !Regex.IsMatch(seg, @"^\d{2,3}[a-zA-Z]?$")) break;
            tokens.Add(seg);
        }
        return string.Join('-', tokens);
    }

    /// <summary>这只 `.7z.001` 包是否适配本机 Windows / sm 架构（Dual 不带 sm 清单 = 通吃；带清单必须点名含本机 sm）。</summary>
    internal static bool MuseWindowsAssetCompatible(string? assetName, string? computeCap)
    {
        var n = (assetName ?? "").Trim();
        if (!n.EndsWith(".7z.001", StringComparison.OrdinalIgnoreCase)) return false;
        if (!n.Contains("windows", StringComparison.OrdinalIgnoreCase)) return false;
        var smList = MuseSmListInAssetName(n);
        if (smList.Length == 0) return true;                       // Dual（无 -sm 段）通用包
        var token = MuseSmTokenFromCap(computeCap);
        if (token.Length == 0) return false;
        return smList.Split('-').Any(t => string.Equals(t, token, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>从一批资产名里挑首选包（返回 `.7z.001` 首卷名）：① 含本机 sm 的单 CUDA 13 包（体积小且对齐 CUDA 13 驱动）
    /// ② Dual 双 CUDA 通用包 ③ 含本机 sm 的单 CUDA 12 包。没有 → 空串。</summary>
    internal static string PickMusePackageFirstName(IEnumerable<string>? assetNames, string? computeCap)
    {
        if (assetNames is null) return "";
        static int Rank(string n) => n.Contains("-sm", StringComparison.OrdinalIgnoreCase)
            ? (n.Contains("cuda13", StringComparison.OrdinalIgnoreCase) ? 0 : 2)
            : 1;
        return assetNames.Where(n => MuseWindowsAssetCompatible(n, computeCap))
            .OrderBy(Rank).ThenBy(n => n.Length).FirstOrDefault() ?? "";
    }

    /// <summary>把首卷对应的全部编号分卷收齐并按编号数值升序排（.001 → .002 → …，数值排防 .010 排到 .002 前）。
    /// 缺第 1 卷返回空表（分卷不齐绝不拿半套去解）。</summary>
    internal static List<MuseVolumeInfo> CollectMuseVolumes(IEnumerable<MuseVolumeInfo>? allAssets, string? firstName)
    {
        var result = new List<MuseVolumeInfo>();
        var f = (firstName ?? "").Trim();
        if (!f.EndsWith(".7z.001", StringComparison.OrdinalIgnoreCase) || allAssets is null) return result;
        var prefix = f[..^4];       // 去掉末尾 ".001"，留 "xxx.7z"
        var found = new List<(long Num, MuseVolumeInfo Vol)>();
        foreach (var v in allAssets)
        {
            if (v.Name is null || !v.Name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase)) continue;
            var tail = v.Name[(prefix.Length + 1)..];
            if (tail.Length == 0 || !tail.All(char.IsAsciiDigit)) continue;
            if (long.TryParse(tail, out var num)) found.Add((num, v));
        }
        found.Sort((a, b) => a.Num.CompareTo(b.Num));
        if (found.Count == 0 || found[0].Num != 1) return new List<MuseVolumeInfo>();
        return found.Select(x => x.Vol).ToList();
    }

    /// <summary>解析 releases 列表 JSON → 最新一条「带适配本机 sm 的 Windows .7z 包且分卷齐」的非 draft Release。</summary>
    internal static MusePackageRelease ParseNinferMusePackageRelease(string json, string? computeCap)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonArray arr)
                return new MusePackageRelease("", "", "", "", "", new(), "发布信息不是有效的 Release 列表 JSON");
            var candidates = new List<(string Tag, string Notes, string Html, string Pub, List<MuseVolumeInfo> Assets)>();
            foreach (var n in arr)
            {
                if (n is not JsonObject r) continue;
                if (r["draft"]?.ToString() is "true" or "True") continue;
                var tag = r["tag_name"]?.ToString() ?? "";
                var html = r["html_url"]?.ToString() ?? "";
                var pub = r["published_at"]?.ToString() ?? "";
                if (tag.Length == 0 || html.Length == 0 || r["assets"] is not JsonArray assets) continue;
                var list = new List<MuseVolumeInfo>();
                foreach (var a in assets)
                {
                    if (a is not JsonObject o) continue;
                    var name = o["name"]?.ToString() ?? "";
                    var url = o["browser_download_url"]?.ToString() ?? "";
                    if (name.Length == 0) continue;
                    long.TryParse(o["size"]?.ToString(), out var size);
                    list.Add(new MuseVolumeInfo(name, url, o["digest"]?.ToString() ?? "", size));
                }
                candidates.Add((tag, r["body"]?.ToString() ?? "", html, pub, list));
            }
            foreach (var c in candidates.OrderByDescending(x => x.Pub, StringComparer.Ordinal))
            {
                var first = PickMusePackageFirstName(c.Assets.Select(a => a.Name), computeCap);
                if (first.Length == 0) continue;
                var vols = CollectMuseVolumes(c.Assets, first);
                if (vols.Count > 0 && vols.All(v => v.Url.Length > 0))
                    return new MusePackageRelease(c.Tag, c.Notes, c.Html, c.Pub, first, vols, "");
            }
            return new MusePackageRelease("", "", "", "", "", new(), "各 Release 里都没有适配本机架构的 Windows 7z 包（或分卷/下载地址不全）");
        }
        catch (Exception ex)
        {
            return new MusePackageRelease("", "", "", "", "", new(), "解析 Muse 发布信息出错：" + ex.Message);
        }
    }

    // ---------------- 纯函数：本机 BUILD-INFO 与解压白名单规划 ----------------

    internal static string ParseMuseBuildInfoVersion(string? json)
    {
        try { return JsonNode.Parse(json ?? "")?["version"]?.ToString().Trim() ?? ""; }
        catch { return ""; }
    }

    string MuseBuildInfoVersionAt(string dir)
    {
        try
        {
            var p = Path.Combine(dir, "BUILD-INFO.json");
            return File.Exists(p) ? ParseMuseBuildInfoVersion(File.ReadAllText(p)) : "";
        }
        catch { return ""; }
    }

    /// <summary>目标安装目录内的相对路径是否允许由更新包覆盖：只放行包根目录 `*.exe` / `*.dll` / `BUILD-INFO.json`
    /// 与 `backends/` 下全树文件。用户的 `run.bat` / `chat.bat` / `configs` / `help` / 目录外路径与 `..` 一律拒绝。</summary>
    internal static bool MusePackageRelFileAllowed(string? relPath)
    {
        var s = (relPath ?? "").Trim().Replace('\\', '/');
        if (s.Length == 0 || s.StartsWith("/", StringComparison.Ordinal) || s.Contains(':')) return false;
        var segs = s.Split('/');
        if (segs.Any(x => x.Length == 0 || x is "." or "..")) return false;
        if (segs.Length == 1)
            return segs[0].EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || segs[0].EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                || segs[0].Equals("BUILD-INFO.json", StringComparison.OrdinalIgnoreCase);
        return segs[0].Equals("backends", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>从解压后的相对路径全集规划拷贝清单（防包内多套目录拼错：以 `ninfer-serve.exe` 所在层为包根）。</summary>
    internal static NinferMusePlan PlanNinferMusePackage(IEnumerable<string>? extractedRelPaths)
    {
        var paths = (extractedRelPaths ?? Enumerable.Empty<string>())
            .Select(x => (x ?? "").Trim().Replace('\\', '/')).Where(x => x.Length > 0).ToList();
        var roots = paths.Where(p => p[(p.LastIndexOf('/') + 1)..].Equals("ninfer-serve.exe", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Length).ToList();
        if (roots.Count == 0) return new NinferMusePlan(new(), "包里没有 ninfer-serve.exe（不是可用的整套引擎包）");
        var r0 = roots[0];
        var prefix = r0.Contains('/') ? r0[..(r0.LastIndexOf('/') + 1)] : "";
        var items = new List<(string Entry, string Rel)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            if (!p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var sub = p[prefix.Length..];
            if (!MusePackageRelFileAllowed(sub)) continue;
            if (!seen.Add(sub)) return new NinferMusePlan(new(), "包里映射到同一目标文件的路径出现两次：" + sub);
            items.Add((p, sub));
        }
        if (!items.Any(x => x.Rel.Equals("ninfer-serve.exe", StringComparison.OrdinalIgnoreCase)))
            return new NinferMusePlan(new(), "包内缺少根级 ninfer-serve.exe");
        if (!items.Any(x => x.Rel.StartsWith("backends/", StringComparison.OrdinalIgnoreCase)))
            return new NinferMusePlan(new(), "包内没有 backends/ 运行库文件（不像整套引擎包，拒绝覆盖）");
        return new NinferMusePlan(items, "");
    }
}
