using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MultiLauncher;

// Ninfer 的版本显示地基（WIN 那条更新链共用）。
// 2026-12-16 WSL 后端移除：从 MainForm.UpdateNinferWsl.cs / UpdateNinferVersion.cs /
// MainForm.Wsl.cs / MainForm.NinferWslPure.cs 把 WIN 仍在用的部分整段搬来，块内一行未改。
public partial class MainForm
{

    // ---------------- JSON 取字符串（WIN 更新链反查版本用） ----------------
    static string Str(JsonNode? n)
    {
        if (n is null) return "";
        try { return n.GetValue<string>(); } catch { return n.ToString(); }
    }

    /// <summary>marker 判据（纯函数，自检喂真行与假行）。port 给 0 = 只认前半句（用于"这条是 marker"的探测）。</summary>
    internal static bool NinferReadyMarker(string? line, int port)
    {
        if (string.IsNullOrEmpty(line)) return false;
        if (!line.Contains("listening on http://", StringComparison.OrdinalIgnoreCase)) return false;
        if (port <= 0) return true;
        var i = line.IndexOf("http://", StringComparison.OrdinalIgnoreCase);
        var rest = line[i..];
        var seg = rest.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)[0];   // 只看那一段 URL，别把模型名里的数字算进来
        return seg.EndsWith(":" + port, StringComparison.Ordinal);
    }

    /// <summary>本机算力 → 资产名：`8.9` → `ninfer-serve-89.exe`；`12.0a` → `ninfer-serve-120a.exe`。
    /// 拿不到算力（nvidia-smi 不在/超时）就返回空串 = **不猜架构**，检查那一步会说明。</summary>
    internal static string NinferAssetForCap(string? computeCap)
    {
        var c = (computeCap ?? "").Trim();
        var m = Regex.Match(c, @"^(\d+)\.(\d+)([a-zA-Z]?)$");
        return m.Success ? $"ninfer-serve-{m.Groups[1].Value}{m.Groups[2].Value}{m.Groups[3].Value}.exe" : "";
    }

    /// <summary>问一次 nvidia-smi 要 compute capability（多卡取**第一个能对上资产表的**由调用方决定，这里只报第一张卡）。
    /// 失败返回空串 —— 判不了就当没这条判据，别拿猜出来的架构去下包。</summary>
    internal static string NinferComputeCapability()
    {
        // DEC-136（B-5）：原先这里自己拼一条 nvidia-smi（--query-gpu=compute_cap）= 全项目**第二处**问这张卡，
        // 而 `RunGpuQuery` 头上明写着"这是全项目问这张卡的唯一入口" —— 于是那道按进程的 GpuProbeDisabledForTest
        // 与证人位 GpuQueryCallsForTest 都管不到这一处（自检之所以没红，只是因为还没有用例走到它）。
        // 收成同一个入口之后：口径、超时、"先挂异步读再限时等"（DEC-061）都只剩一份。
        try
        {
            var rows = RunGpuQuery("compute_cap");
            return rows.Select(r => r.Length > 0 ? r[0].Trim() : "")
                       .FirstOrDefault(v => v.Length > 0) ?? "";
        }
        catch { return ""; }        // 判不了就当没这条判据：拿猜出来的架构去下包更糟（口径同 DEC-067）
    }

    /// <summary>DEC-136（B-1）：算 sha 不许把更新链炸掉 —— 读不动就交回空串（那一档按「未知构建」显示，
    /// 宁可不报版本号也不报一个过时的号）。`EnsureNinferWinSha` 那边一直包着 try，检查这一头以前是裸调，
    /// 两处口径不一致 = 一抛就把忙态锁死（Task 体里没兜底）。</summary>
    static string SafeNinferSha(string path)
    {
        try { return Net.Sha256File(path); } catch { return ""; }
    }

    /// <summary>releases 列表里挑**最新一条带着这支资产**的发布（列表顺序上游已按时间倒序给，但别赌，这里按 published_at 比）。
    /// 草稿照旧跳过；pre-release 照收（这条链每轮构建都发成 pre-release，与 llama.cpp 同一坑，DEC-049）。
    /// 返回七个空串 = 列表里没有匹配架构的资产 / 读不动。</summary>
    internal static (string Tag, string Notes, string Url, string Published, string Asset, string Sha, long Size)
        ParseNinferRelease(string json, string wantAsset)
        => ParseNinferRelease(json, name => string.Equals(name, wantAsset, StringComparison.OrdinalIgnoreCase));

    /// <summary>同上，但"要哪只资产"由谓词给（2026-12-19 新主线引擎：包里那只 zip 的名字不该写死）。</summary>
    internal static (string Tag, string Notes, string Url, string Published, string Asset, string Sha, long Size)
        ParseNinferRelease(string json, Func<string, bool> wantAsset)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonArray arr) return ("", "", "", "", "", "", 0);
            (string, string, string, string, string, string, long)? best = null;
            foreach (var n in arr)
            {
                if (n is not JsonObject r) continue;
                if (ReadBool(r["draft"])) continue;
                var tag = Str(r["tag_name"]);
                if (tag.Length == 0) continue;
                var published = Str(r["published_at"]);
                if (r["assets"] is not JsonArray assets) continue;
                foreach (var a in assets)
                {
                    if (a is not JsonObject o) continue;
                    var name = Str(o["name"]);
                    if (!wantAsset(name)) continue;
                    var url = Str(o["browser_download_url"]);
                    if (url.Length == 0) continue;
                    var digest = Str(o["digest"]);
                    long.TryParse(Str(o["size"]), out var size);
                    var cand = (tag, Str(r["body"]), url, published, name, digest, size);
                    if (best is null || string.CompareOrdinal(cand.Item4, best.Value.Item4) > 0) best = cand;
                }
            }
            return best ?? ("", "", "", "", "", "", 0);
        }
        catch { return ("", "", "", "", "", "", 0); }
    }

    /// <summary>本地哈希反查资产表：整张表里找 `digest` 与本地 sha256 相同的那一条，返回它的 tag。
    /// 查不到返回空串（= 未知构建，界面上报 sha 前 16 位）。</summary>
    internal static string NinferTagForLocalSha(string json, string localSha)
    {
        var sha = (localSha ?? "").Trim();
        if (sha.Length == 0) return "";
        try
        {
            if (JsonNode.Parse(json) is not JsonArray arr) return "";
            foreach (var n in arr)
            {
                if (n is not JsonObject r) continue;
                var tag = Str(r["tag_name"]);
                if (r["assets"] is not JsonArray assets) continue;
                foreach (var a in assets)
                {
                    var digest = Str(a?["digest"]);
                    if (digest.Length > 0 && Net.DigestMatches(digest, sha)) return tag;
                }
            }
        }
        catch { /* 读不动 = 查不到，界面报"未知构建" */ }
        return "";
    }

    // ---------------- 按段选引擎：版本行（2026-12-19） ----------------

    /// <summary>当前选中的那一段归哪套引擎（读家底；段不在 / 没选 = 缺省 win）。
    /// 版本行、更新链、参数下拉都从它分派 —— 判据只有一个家，别在三个地方各读一遍段。</summary>
    internal string NinferEngineOfCurrentSelection() =>
        NinferIni.EngineForTag(ReadNinferSections(), _config.Current.NinferModel);

    /// <summary>自检/出图期的版本串替身（null = 真去跑 `exe --version`）。只在"版本行跟着段切"那一族用例里喂假串，
    /// 绝不 spawn（本机策略会弹框，见 conventions 的启动方式那一条）。</summary>
    internal static Func<string, string>? NinferExeVersionLineForTest;

    static readonly Dictionary<string, string> _ninferExeVersionCache = new(StringComparer.OrdinalIgnoreCase);
    static readonly object _ninferExeVersionCacheGate = new();

    /// <summary>新主线引擎自己报的那一行（`--version` 的第一条非空输出，实测 `ninfer-serve untagged+unknown (nvcc 13.4.92, 89)`）。
    /// 缓存按 (路径 + 修改时间 + 大小)：刷状态栏会反复问「版本」，每次都真拉一次 450 MB 的 exe 会把界面堵住；
    /// **空结果也缓存**（起不来 / 被占住的那一份不该每一拍都重试一次 spawn）。</summary>
    internal static string NinferExeVersionLineCached(string exePath)
    {
        if (NinferExeVersionLineForTest is { } fake) return fake(exePath);
        if (VersionProbeDisabledForTest) return "";
        if (exePath.Length == 0 || !File.Exists(exePath)) return "";
        string key;
        try
        {
            var fi = new FileInfo(exePath);
            key = exePath + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
        }
        catch { return ""; }
        lock (_ninferExeVersionCacheGate)
        {
            if (_ninferExeVersionCache.TryGetValue(key, out var hit)) return hit;
        }
        var line = ProbeExeVersionLine(exePath);
        lock (_ninferExeVersionCacheGate)
        {
            if (_ninferExeVersionCache.Count > 32) _ninferExeVersionCache.Clear();
            _ninferExeVersionCache[key] = line;
        }
        return line;
    }

    /// <summary>跑一次 `exe --version` 取第一条非空行（非零退出 / 超时 / 读不到都返回空串，不猜）。</summary>
    static string ProbeExeVersionLine(string exePath)
    {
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
            var outT = p.StandardOutput.ReadToEndAsync();        // DEC-061：先挂异步读再限时等
            p.ErrorDataReceived += (_, _) => { };                 // stderr 只抽干、不进日志与界面
            p.BeginErrorReadLine();
            if (!p.WaitForExit(5000))
            {
                try { p.Kill(true); } catch { /* 已经退了 */ }
                return "";
            }
            var text = outT.GetAwaiter().GetResult();
            if (p.ExitCode != 0) return "";
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length > 0) return line;
            }
        }
        catch { /* 判不了就当读不到（口径同 DEC-067） */ }
        return "";
    }

    /// <summary>新主线引擎 `--version` 那行 → 「版本」格里的写法（与另两套引擎同一族，纯函数）。
    /// 引擎原话是 `ninfer-serve untagged+unknown (nvcc 13.4.92, 89)`：拿原文直接上界面的话，
    /// 宽的那一行（设置页 / 更新窗）是一整句英文、窄的那一行（左栏 ~S(96)）被裁成 `ninfer-serve` ——
    /// 与旧环的 `engine-v0.11.0` 完全不像（他 2026-12-19 实跑点名）。这里只做**换写法**、不改信息：
    ///   · 自报 `untagged+unknown` = 没有版本号 → 「未知构建」（旧环未标版本用的就是这个词）；
    ///   · 括号里那截（编译器 / 架构）当出处留在全角括号里 —— 与旧环 `未知构建（sha 前 16）` 同一形状；
    ///   · 将来引擎报了真版本号（如 `v1.2.3 (nvcc …)`），就写 `v1.2.3（nvcc …）`；
    ///   · 形状认不出（不以 exe 名开头）就原样交回，不猜。</summary>
    internal static string NinferMainVersionText(string? rawLine)
    {
        var v = (rawLine ?? "").Trim();
        if (v.Length == 0) return "";
        const string exe = "ninfer-serve";
        if (!v.StartsWith(exe, StringComparison.OrdinalIgnoreCase)) return v;
        var rest = v[exe.Length..].Trim();
        if (rest.StartsWith("-", StringComparison.Ordinal)) return v;      // 别的 exe 名（ninfer-serve-89 …）原样交回
        var tail = "";
        var open = rest.IndexOf('(');
        if (open >= 0)
        {
            tail = rest[open..].Trim().Trim('(', ')', ' ').Trim();
            rest = rest[..open].Trim();
        }
        var head = string.Equals(rest, "untagged+unknown", StringComparison.OrdinalIgnoreCase) ? "未知构建" : rest;
        if (head.Length == 0) head = "未知构建";
        return tail.Length > 0 ? head + "（" + tail + "）" : head;
    }

    /// <summary>「版本」那一行显示什么（WIN 侧）。DEC-097④ 把"点过一次检查才有值"改掉了，次序 =
    /// 本会话刚反查到的 &gt; 缓存（本地 sha 与缓存里那对 sha 逐字节相同）&gt; 「未知构建（sha 前 16）」&gt; 读取中。
    /// **缓存不是无条件照抄**：exe 被人在本机换过（旧壳、手动覆盖）时 sha 对不上，宁可报"未知构建"
    /// 也不报一个过时的号 —— 用户口径「在成功更新前读取固定值」，前提是那支 exe 还是当初查出这个值的那一支。</summary>
    internal string NinferVersionForSettings() => NinferVersionForSettings(NinferEngineOfCurrentSelection());

    /// <summary>按段级 engine 取版本行（2026-12-19）：win = 上面那套 sha/缓存判据（一字未改）：
    /// main = 问新引擎自己 `--version` 报的那一行（新引擎不接 GitHub 更新链，没有 tag 可反查），
    /// 再按 <see cref="NinferMainVersionText"/> 收成与另两套引擎同一族的写法。</summary>
    internal string NinferVersionForSettings(string engine)
    {
        var s0 = _config.Current;
        if (NinferIni.IsNonRingEngine(engine))
        {
            // DEC-268：muse 包内自带 BUILD-INFO.json（version = 上游 Release tag，如 2026-12-23.1），有它优先报它（即时精确），
            // 没有才回退 --version；qwen4 走 zip 更新链 —— 若本机 exe 的 sha 与链记账一致则报记账 tag，否则回退 --version。
            var dirLocal = NinferDirFor(s0, engine);
            var exeLocal = NinferExePathFor(s0, engine);
            if (exeLocal.Length == 0 || !File.Exists(exeLocal)) return "引擎不在：" + dirLocal;
            if (NinferUpdateRouteFor(engine) == RouteMuseRelease)
            {
                var biVer = MuseBuildInfoVersionAt(dirLocal);
                if (biVer.Length > 0) return biVer;
            }
            if (NinferUpdateRouteFor(engine) == RouteQwen4Zip)
            {
                EnsureNinferMainSha();
                if (s0.NinferMainInstalledTag.Length > 0
                    && string.Equals(_ninferMainShaPath, exeLocal, StringComparison.OrdinalIgnoreCase)
                    && (_ninferMainShaNow ?? "").Length > 0
                    && string.Equals(_ninferMainShaNow, s0.NinferMainInstalledSha, StringComparison.OrdinalIgnoreCase))
                    return s0.NinferMainInstalledTag;
            }
            var line = NinferExeVersionLineCached(exeLocal);
            if (line.Length > 0) return NinferMainVersionText(line);
            return VersionProbeDisabledForTest ? "未读（自检/出图期间不跑引擎 --version）" : "读不到版本（--version 没答）";
        }
        EnsureNinferWinSha();
        if (_ninferLocalTag.Length > 0) return _ninferLocalTag;
        var s = _config.Current;
        var exe = NinferWinExePath(s.NinferDir);
        if (exe.Length == 0 || !File.Exists(exe)) return "引擎不在：" + s.NinferDir;
        var sha = _ninferWinShaNow ?? "";
        if (sha.Length == 0)
            return VersionProbeDisabledForTest ? "未读（自检/出图期间不读盘算 sha）"
                : _ninferWinShaComputing ? "读取中…" : "读不到哈希（exe 被占用？）· 点「更新…」查一次";
        if (s.NinferWinVersion.Length > 0
            && string.Equals(sha, s.NinferWinVersionSha, StringComparison.OrdinalIgnoreCase)) return s.NinferWinVersion;
        // 这一支是不是"从备份恢复来的"：先看本会话那一拍**真走了恢复**时记下的出处，
        // 再退到"当前 exe 的 sha 与备份目录里某一份逐字节相同"这条**从文件系统推**的判据。
        // 为什么要有第二条：回退来源以前是纯会话内的字段，重启外壳就没了 —— 而"已经回退过、之后一直显示
        // 未知构建"恰恰就是这个形状（他 2026-10-20 实跑第二次点名）。备份目录里躺着的那一份只能是"某次被换掉的
        // exe"，当前工作 exe 与它逐字节相同 = 当前这一支就是从备份来的，这不依赖任何会话状态。
        var rolledFrom = _ninferRolledBackFrom.Length > 0 ? _ninferRolledBackFrom : FindNinferExeBackupMatching(sha);
        if (rolledFrom.Length > 0) return NinferRolledBackText(rolledFrom);
        return "未知构建（" + NinferShaShort(sha) + "）· 点「更新…」查一次";
    }

    /// <summary>备份目录里有没有一份 exe 与给定 sha 逐字节相同（有就返回它的文件名，没有返回空串）。
    /// 判据只认**内容相同**，不看文件名里的时间戳；读不动的那一份直接跳过（best effort，判不了就不当命中）。
    /// 开销：目录里最多留 <see cref="NinferBackupKeep"/> 份（3），每份一次 sha256 —— 而这条只在
    /// "缓存对不上、要报未知构建"那一档才走，正常路径一次都不读盘。</summary>
    internal string FindNinferExeBackupMatching(string sha)
    {
        // 不挂 VersionProbeDisabledForTest：那一枚挡的是"自动去读 1.5 GB 的 exe / 进 VM"这两件**有副作用**的事，
        // 而这里只在"缓存对不上、要报未知构建"那一档才走，读的是备份目录里最多 3 份、每份一次 sha256；
        // 挂上去反而会让"当前支是不是回退来的"这条判据在自检里永远为假（红侧当场抓到了这一点）。
        if ((sha ?? "").Trim().Length == 0) return "";
        try
        {
            var dir = NinferExeBackupDir();
            if (!Directory.Exists(dir)) return "";
            foreach (var name in ListBackupsIn(dir, NinferExeBackupPrefix))
            {
                var path = Path.Combine(dir, name);
                if (!File.Exists(path)) continue;
                if (string.Equals(SafeNinferSha(path), sha, StringComparison.OrdinalIgnoreCase)) return name;
            }
        }
        catch { /* 判不了就当没命中：宁可报未知构建，也不乱认一支 */ }
        return "";
    }

    /// <summary>回退过的引擎那一行说什么（纯函数，自检直接喂样本）。
    /// 与「未知构建」是**两回事**：未知构建 = 没出处；这一支的出处就是那条备份（文件名里带时间戳），
    /// 回退那一刻壳自己写下来的。长写法给设置页与更新窗，左栏那格由 <see cref="ShortVersionForSidebar"/> 收成一个词。</summary>
    internal static string NinferRolledBackText(string backupFileName)
    {
        var n = (backupFileName ?? "").Trim();
        return n.Length == 0 ? "" : "已回退（备份 " + n + "）· 点「更新…」查一次";
    }

    /// <summary>sha 短到能上界面（16 位 + 省略号；完整值只进日志与缓存字段）。</summary>
    internal static string NinferShaShort(string sha) =>
        sha.Length == 0 ? "读不到哈希" : sha[..Math.Min(16, sha.Length)] + "…";

    /// <summary>左栏「版本」行那块窄地（值列 ~S(96)、等宽 9pt）用的短写法（DEC-107，他点名：
    /// WIN 版本比较长，"只显示 -kvmem 前面的部分即可"）：
    ///   engine-v0.11.0-kvmem-20261003 → engine-v0.11.0（截到 -kvmem 之前）
    /// 其余长写法（状态类）也各缩到一个词，免得右对齐的格子里只剩尾巴：未知构建 / 读取中… / 未读 /
    /// 读不到 / 引擎不在 / 未启用 / 未查过 / 已回退（本会话从备份恢复过引擎，见 <see cref="NinferRolledBackText"/>）。
    /// **只管左栏那一行** —— 设置页与更新窗照旧显示全文。</summary>
    internal static string ShortVersionForSidebar(string raw)
    {
        var v = (raw ?? "").Trim();
        if (v.Length == 0) return "-";
        var i = v.IndexOf("-kvmem", StringComparison.OrdinalIgnoreCase);
        if (i > 0) return v[..i];
        foreach (var lead in new[] { "未知构建", "已回退", "读取中", "未读", "读不到", "引擎不在", "未启用", "未查过" })
            if (v.StartsWith(lead, StringComparison.Ordinal)) return lead == "读取中" ? "读取中…" : lead;
        // 2026-12-19：新主线引擎那行走的是「版本（出处）」形状（见 NinferMainVersionText）——
        // 未标版本那一档由上面「未知构建」先命中；将来引擎报了真版本号（`v1.2.3（nvcc …）`）就取括号前那一段。
        var paren = v.IndexOf('（');
        if (paren > 0) return v[..paren].Trim();
        return v;
    }

    /// <summary>本地 exe 的 sha256：会话内只算一次（那是一支 1.5 GB 的文件，读一遍盘只为刷一行字，
    /// 别在构造函数里挡界面）。算完刷一遍更新窗与设置页那三行。</summary>
    void EnsureNinferWinSha()
    {
        if (VersionProbeDisabledForTest || _ninferWinShaComputing || _ninferWinShaNow is not null) return;
        var exe = NinferWinExePath(_config.Current.NinferDir);
        if (exe.Length == 0 || !File.Exists(exe)) return;
        _ninferWinShaComputing = true;
        _ = Task.Run(() =>
        {
            string sha;
            try { sha = Net.Sha256File(exe); } catch { sha = ""; }   // 读不动（被占用）= 空串，界面按"未知"走
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    _ninferWinShaNow = sha;
                    _ninferWinShaComputing = false;
                    PokeUpdateUi();                                   // 设置页那行与更新窗都跟着重读一次
                }));
            }
            catch { /* 窗口已销毁 */ }
        });
    }

    /// <summary>DEC-110⑤：exe 被换过（从备份恢复、手工覆盖）之后，"本会话刚反查到的那一串"与"本地 sha"都不再作数 ——
    /// 清掉这两个判据位，让「版本」那一行按**现在这一支**重算。DEC-097④ 那条前提就是"缓存只在 exe 还是当初查出
    /// 这个值的那一支时才照抄"，恢复正好把它打破了。抽成方法是为了自检能喂一个假值进去再验它归零。</summary>
    internal void InvalidateNinferLocalVersion()
    {
        _ninferLocalTag = ""; _ninferLocalSha = "";
        _ninferWinShaNow = null;
        _ninferMainShaNow = null; _ninferMainShaPath = "";
        PokeUpdateUi();
    }

    /// <summary>新主线引擎 exe 的 sha256：会话内只算一次（那是一支约 450 MB 的文件，只为把「版本」那行
    /// 从「未知构建」换成记账的 tag）。判据与 <see cref="EnsureNinferWinSha"/> 同一套：
    /// 测试态不读盘；算完刷一遍更新窗与设置页。**按路径记账** —— 换了「新引擎目录」就重算。</summary>
    void EnsureNinferMainSha()
    {
        if (VersionProbeDisabledForTest || _ninferMainShaComputing) return;
        var exe = NinferExePathFor(_config.Current, NinferIni.EngineQwen4);
        if (exe.Length == 0 || !File.Exists(exe)) return;
        if (_ninferMainShaNow is not null && string.Equals(_ninferMainShaPath, exe, StringComparison.OrdinalIgnoreCase)) return;
        _ninferMainShaComputing = true;
        _ = Task.Run(() =>
        {
            var sha = SafeNinferSha(exe);
            if (IsDisposed) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    _ninferMainShaNow = sha;
                    _ninferMainShaPath = exe;
                    _ninferMainShaComputing = false;
                    PokeUpdateUi();                                   // 设置页那行与更新窗都跟着重读一次
                }));
            }
            catch { /* 窗口已销毁 */ }
        });
    }

    /// <summary>自检/出图台里**不自动做那两趟有副作用的读取**（DEC-097③④）：
    /// ① 本地 exe 的 sha256 = 读一遍 1.5 GB 的盘，只为刷一行字；
    /// ② WSL 版本 = 进一次 VM，那会把他的虚拟机拉起来（动全局状态，绝不能在跑测试时发生）。
    /// 关掉之后「版本」那两行显示的是缓存值或"读取中/未查过"，两条路径都有用例覆盖。</summary>
    internal static bool VersionProbeDisabledForTest = false;

    /// <summary>把「版本 + 当时那支 exe 的 sha256」钉进 ini（DEC-097④）。
    /// 只有两条路会调它：检查更新真反查到一个 tag、升级真把 exe 换掉了 —— 都是"这个值有出处"的时刻。
    /// 值没变就不落盘（同 llama 侧"打开看看、点保存不许污染文件"那条口径）。</summary>
    void RememberNinferWinVersion(string tag, string sha)
    {
        if (tag.Length == 0 || sha.Length == 0) return;
        var s = _config.Current;
        if (s.NinferWinVersion == tag && string.Equals(s.NinferWinVersionSha, sha, StringComparison.OrdinalIgnoreCase)) return;
        s.NinferWinVersion = tag;
        s.NinferWinVersionSha = sha;
        SaveConfig(commitParams: false);      // 顺手落盘那一档（同跳过位 / 内部端口避让），不算提交界面参数
    }


    // 出图/自检用：本地 sha 与版本缓存这一对可以直接喂（VersionProbeDisabledForTest 已挡住自动那两趟，
    // 所以这里给的是"算完了的样子"）；RememberNinferWinVersion 也开一个口，让自检能验"查过之后固定"那一步
    internal void SetNinferWinShaForTest(string? sha) { _ninferWinShaNow = sha; }
    /// <summary>自检那一族（DEC-097④ / DEC-198）断的是 **win 那条链**：这里显式钉 win，
    /// 免得"他当前选中的是哪一段"决定这批用例的红绿（BUG-052 同族；main 那一侧另有
    /// <see cref="NinferVersionTextForTestOf"/>）。</summary>
    internal string NinferVersionTextForTest => NinferVersionForSettings(NinferIni.EngineQwen38);
    internal string NinferVersionTextForTestOf(string engine) => NinferVersionForSettings(engine);
    internal string NinferDirForTest => _config.Current.NinferDir;
    internal void SetNinferDirForTest(string dir) => _config.Current.NinferDir = dir;
    internal string NinferDirMainForTest => _config.Current.NinferDirMain;
    internal void SetNinferDirMainForTest(string dir) => _config.Current.NinferDirMain = dir;
    internal string NinferDirQwenForTest => _config.Current.NinferDirQwen;
    internal void SetNinferDirQwenForTest(string dir) => _config.Current.NinferDirQwen = dir;
    internal (string Version, string Sha) NinferWinVersionCacheForTest
        => (_config.Current.NinferWinVersion, _config.Current.NinferWinVersionSha);
    internal void SetNinferWinVersionCacheForTest(string tag, string sha)
    {
        _config.Current.NinferWinVersion = tag;
        _config.Current.NinferWinVersionSha = sha;
    }
    internal void RememberNinferWinVersionForTest(string tag, string sha) => RememberNinferWinVersion(tag, sha);
    /// <summary>回退来源这一位的读写口（自检要验「回退过 ≠ 未知构建」那一条，又不想真去覆盖 1.5 GB 的 exe）。</summary>
    internal void SetNinferRolledBackFromForTest(string backupFileName) => _ninferRolledBackFrom = backupFileName ?? "";
    internal string NinferRolledBackFromForTest => _ninferRolledBackFrom;
    /// <summary>WIN 侧那只引擎可执行的实际路径（按目录里的 ninfer-serve-*.exe 认，与起服务同一判据）。</summary>
    internal static string NinferWinExePath(string dir)
    {
        dir = (dir ?? "").Trim();
        if (dir.Length == 0 || !Directory.Exists(dir)) return "";
        return Path.Combine(dir, NinferExeName(dir));
    }
}
