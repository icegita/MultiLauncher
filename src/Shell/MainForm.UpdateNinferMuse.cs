using System.Diagnostics;

namespace MultiLauncher;

// DEC-268：Muse 槽从「只查 Release + 打开发布页」切到自动整套更新链（7z 包），保留「打开发布页」手动兜底。
// 目标目录硬绑定 `NinferDirFor(s, NinferIni.EngineMuse)`（= NinferDirMain）——本文件绝不写 Qwen4 目录。
// 链形与 Qwen4 zip 整套链（MainForm.UpdateNinferMain.cs）对齐：
//   检查（挑适配 sm 架构的 Windows 7z 包、按 BUILD-INFO.json 比 tag）→ Offer 进原三行更新窗
//   → 升级：下齐分卷 → 逐卷体积+sha256 校验 → 调本机 7z 解到临时目录（未停引擎、本机零影响）
//   → 白名单规划（根目录 *.exe / *.dll / BUILD-INFO.json + backends\ 全树；不碰 run.bat / configs 等用户文件）
//   → 备份旧整套到 data\backup\infer-muse\（留 3 套）→ 覆盖 → --version 探测失败整套回滚。
// 纯函数面（解析/选包/白名单）住同 partial 的 MainForm.UpdateNinferMuse.Plan.cs。
public partial class MainForm
{
    // —— Muse 会话态：最近查到的发布页（手动兜底用）与本轮可下载分卷清单 ——
    string _museReleasePageUrl = "";
    string _museReleaseSource = "";
    List<MuseVolumeInfo> _museRemoteVolumes = new();

    // ---------------- 纯函数：跨次复用的 Muse 下载缓存 ----------------
    // 804 MB 分卷在 GitHub CDN 上长连接频繁被 RST，单次点击内的重试预算常不够下齐。
    // 缓存固定落在 data\tmp\ninfer-muse-dl，文件名绑定「资产叶子名 + 远端体积 + sha 指纹」：
    // 同一份包跨点击续传，远端换包则用新文件名、绝不复用旧半截包；升级成功才问一句删不删，失败保留。

    internal static string MuseDownloadCacheDir() => Path.Combine(TempDir(), "ninfer-muse-dl");

    internal static string MuseCacheFileName(string assetName, long size, string sha)
    {
        var leaf = Path.GetFileName((assetName ?? "").Replace('\\', '/'));
        var hex = (sha ?? "").Trim();
        int colon = hex.IndexOf(':');
        if (colon >= 0) hex = hex[(colon + 1)..];
        var fp = hex.Length >= 12 ? hex[..12] : hex;
        fp = new string(fp.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();
        if (fp.Length == 0) fp = "nosha";
        return $"{leaf}.{size}.{fp}.part";
    }

    internal static string MuseCachePath(string cacheDir, MuseVolumeInfo vol) =>
        Path.Combine(cacheDir, MuseCacheFileName(vol.Name, vol.Size, vol.Sha));

    // ---------------- 纯函数：7z 定位与命令行参数 ----------------

    internal static List<string> BuildSevenZipCandidates(string? baseDir, string? pf, string? pfx86, string? pathEnv)
    {
        var list = new List<string>();
        void Add(string? dir, string leaf) { if (!string.IsNullOrWhiteSpace(dir)) list.Add(Path.Combine(dir.Trim().Trim('"'), leaf)); }
        Add(baseDir, "7z.exe"); Add(baseDir, "7za.exe");
        if (!string.IsNullOrWhiteSpace(baseDir)) { Add(Path.Combine(baseDir, "tools"), "7z.exe"); }
        Add(pf, Path.Combine("7-Zip", "7z.exe")); Add(pfx86, Path.Combine("7-Zip", "7z.exe"));
        list.Add(Path.Combine("C:\\Program Files", "7-Zip", "7z.exe"));
        var dirs = (pathEnv ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var d in dirs) Add(d, "7z.exe");
        foreach (var d in dirs) Add(d, "7za.exe");
        return list;
    }

    internal static string ResolveSevenZipFromCandidates(IEnumerable<string>? candidates, Func<string, bool> exists)
    {
        if (candidates is null) return "";
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            try { if (exists(c)) return c; } catch { /* 判不了换下一条 */ }
        }
        return "";
    }

    static string FindSevenZipExe() => ResolveSevenZipFromCandidates(BuildSevenZipCandidates(
        AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetEnvironmentVariable("PATH")), File.Exists);

    internal static List<string> BuildSevenZipExtractArgs(string archivePath, string outDir) =>
        new() { "x", archivePath, "-o" + outDir, "-y", "-bso0", "-bsp0" };

    /// <summary>跑 `7z x &lt;.7z.001&gt; -o&lt;dir&gt; -y`（ArgumentList 传参不经 cmd 拼接）；先挂异步读再限时轮询等退出，
    /// 轮询间查取消（取消即杀进程树），超时 10 分钟兜底防挂死。</summary>
    internal static (bool Ok, bool Cancelled, string Error) RunSevenZipExtract(string sevenZip, string archivePath, string outDir, Func<bool> cancel)
    {
        try
        {
            Directory.CreateDirectory(outDir);
            var psi = new ProcessStartInfo(sevenZip)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var a in BuildSevenZipExtractArgs(archivePath, outDir)) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return (false, false, "7z 进程没拉起来");
            var outT = p.StandardOutput.ReadToEndAsync();
            var errT = p.StandardError.ReadToEndAsync();
            var sw = Stopwatch.StartNew();
            while (!p.WaitForExit(200))
            {
                if (cancel())
                {
                    try { p.Kill(true); } catch { }
                    try { p.WaitForExit(5000); } catch { }
                    return (false, true, "已取消");
                }
                if (sw.Elapsed.TotalMinutes > 10)
                {
                    try { p.Kill(true); } catch { }
                    return (false, false, "7z 解压超过 10 分钟未完成");
                }
            }
            Task.WaitAll(new Task[] { outT, errT }, TimeSpan.FromSeconds(5));
            string err = "";
            try { err = errT.IsCompletedSuccessfully ? errT.Result : ""; } catch { }
            string so = "";
            try { so = outT.IsCompletedSuccessfully ? outT.Result : ""; } catch { }
            if (p.ExitCode != 0)
            {
                var tail = (err.Trim().Length > 0 ? err.Trim() : so.Trim());
                if (tail.Length > 600) tail = tail[^600..];
                return (false, false, $"7z 解压退出码 {p.ExitCode}" + (tail.Length > 0 ? "：" + tail : ""));
            }
            return (true, false, "");
        }
        catch (Exception ex) { return (false, false, "调 7z 出错：" + ex.Message); }
    }

    // ---------------- 备份与回滚（按目录整套留 3 套，带相对路径支持 backends 子树） ----------------

    internal static string RealNinferMuseBackupDir() => ModuleBackupDir("infer-muse");
    internal static string NinferMuseBackupDir() => _ninferHomeForTest is null
        ? RealNinferMuseBackupDir()
        : Path.Combine(_ninferHomeForTest, "backups-muse");

    internal static int TrimNinferMuseBackups()
    {
        try
        {
            var root = NinferMuseBackupDir();
            if (!Directory.Exists(root)) return 0;
            var dirs = new DirectoryInfo(root).GetDirectories().OrderByDescending(d => d.Name, StringComparer.Ordinal).ToList();
            int del = 0;
            foreach (var d in dirs.Skip(NinferBackupKeep))
            {
                try { d.Delete(true); del++; } catch { }
            }
            return del;
        }
        catch { return 0; }
    }

    static string ToOsPath(string rel) => rel.Replace('/', Path.DirectorySeparatorChar);

    /// <summary>把指定相对路径里本地已存在的文件按原相对结构备份进 backupDir（只复制不删源），返回备份文件数。</summary>
    internal static int BackupNinferMuseFiles(string installDir, string backupDir, IEnumerable<string> relFiles)
    {
        int n = 0;
        foreach (var rel in relFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var src = Path.Combine(installDir, ToOsPath(rel));
            if (!File.Exists(src)) continue;
            var dst = Path.Combine(backupDir, ToOsPath(rel));
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(src, dst, overwrite: true);
            n++;
        }
        return n;
    }

    /// <summary>整套回滚：先把备份目录里的文件按原相对路径逐个拷回（恢复旧 exe / BUILD-INFO / backends 全部旧文件），
    /// 再删掉这一趟新建的那些目标文件（不写回用户未碰过的文件），最后只收 backends 下空了的目录。</summary>
    internal static void RollbackNinferMuse(string installDir, string backupDir, IEnumerable<string>? writtenFullPaths)
    {
        if (Directory.Exists(backupDir))
        {
            foreach (var f in Directory.EnumerateFiles(backupDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(backupDir, f);
                var dst = Path.Combine(installDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(f, dst, overwrite: true);
            }
        }
        foreach (var w in writtenFullPaths ?? Enumerable.Empty<string>())
        {
            try { if (File.Exists(w)) File.Delete(w); } catch { }
        }
        try
        {
            var bRoot = Path.Combine(installDir, "backends");
            if (Directory.Exists(bRoot))
            {
                foreach (var d in Directory.GetDirectories(bRoot, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                    if (!Directory.EnumerateFileSystemEntries(d).Any()) { try { Directory.Delete(d); } catch { } }
            }
        }
        catch { }
    }

    // ---------------- 检查：查 Release → 比 BUILD-INFO 版本 → 填共享 _ninferRemote* 报价 ----------------

    internal void NinferCheckUpdateMuse()
    {
        if (VersionProbeDisabledForTest) { LogN("测试态：不真查 Muse 更新（自检/出图台）"); return; }
        if (_ninferUpdating) return;
        var s = _config.Current;
        var url = (s.NinferMuseUpdateUrl ?? "").Trim();
        var api = LlamaReleasesApi(url);
        if (api.Length == 0)
        {
            ClearNinferOffer(); SetNinferInfo("检查失败", System.Drawing.Color.Firebrick);
            LogN("检查 Muse 更新失败：「Muse 更新源」里认不出 GitHub 的 owner/repo（" + url + "）");
            return;
        }
        var exe = NinferExePathFor(s, NinferIni.EngineMuse);
        if (exe.Length == 0 || !File.Exists(exe))
        {
            ClearNinferOffer(); SetNinferInfo("检查失败", System.Drawing.Color.Firebrick);
            LogN("检查 Muse 更新失败：Muse 目录里找不到 ninfer-serve.exe（" + NinferDirFor(s, NinferIni.EngineMuse) + "）");
            return;
        }
        var cap = NinferComputeCapability();
        var sm = MuseSmTokenFromCap(cap);
        if (sm.Length == 0)
        {
            ClearNinferOffer(); SetNinferInfo("检查失败", System.Drawing.Color.Firebrick);
            LogN("检查 Muse 更新失败：取不到本机 compute capability（nvidia-smi 没应答），不猜架构不下包。");
            return;
        }
        _ninferUpdating = true;
        _ninferCancelWanted = false;
        ClearNinferOffer();
        PokeUpdateUi();
        LogN($"$ 检查 Muse 更新源（7z 整套链，sm{sm}）: {api}（当前源 URL 内所有分卷都要下齐）");
        _ = Task.Run(() =>
        {
            var tmp = Path.Combine(TempDir(), "ninfer-muse-releases.json");
            try
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                if (!Net.Download(api, tmp, StrataLayout.FindPython(s.Root), out var derr))
                {
                    LogN("检查 Muse 更新失败（网络不可达？）: " + derr);
                    SetNinferInfo("检查失败", System.Drawing.Color.Firebrick);
                    return;
                }
                string json;
                try { json = File.ReadAllText(tmp); }
                catch (Exception ex) { LogN("读 Muse 发布信息失败: " + ex.Message); SetNinferInfo("检查失败", System.Drawing.Color.Firebrick); return; }
                var rel = ParseNinferMusePackageRelease(json, cap);
                if (rel.Error.Length > 0 || rel.Tag.Length == 0 || rel.Volumes.Count == 0)
                {
                    LogN("Muse 更新检查失败：" + (rel.Error.Length > 0 ? rel.Error : "无可用包"));
                    SetNinferInfo("检查失败", System.Drawing.Color.Firebrick);
                    return;
                }
                var cfgNow = _config.Current;
                var dirLocal = NinferDirFor(cfgNow, NinferIni.EngineMuse);
                var localVer = MuseBuildInfoVersionAt(dirLocal);
                string srcNow = (cfgNow.NinferMuseUpdateUrl ?? "").Trim();
                UiPost(() =>
                {
                    if (IsDisposed) return;
                    _museReleasePageUrl = rel.PageUrl;
                    _museReleaseSource = srcNow;
                    ClearNinferOffer();
                });
                if (localVer.Length > 0 && CompareVersion(rel.Tag.TrimStart('v', 'V'), localVer.TrimStart('v', 'V')) <= 0)
                {
                    LogN($"Muse 已是最新（本机 {localVer}，远端 {rel.Tag}）；更新窗第二行仍给「打开发布页」手动兜底");
                    SetNinferInfo("已是最新", System.Drawing.Color.Green);
                    return;
                }
                if (localVer.Length == 0)
                {
                    DateTime localWrite = DateTime.MinValue;
                    try { localWrite = File.GetLastWriteTimeUtc(exe); } catch { }
                    if (NinferMainLooksNewer(localWrite, rel.Published))
                    {
                        LogN($"Muse 本机无 BUILD-INFO 版本且 exe 写入时间比远端 {rel.Tag} 新 —— 防误降级不提示升级（可打开发布页手动处理）");
                        SetNinferInfo("本机这套看起来更新", UiTheme.TextMuted);
                        return;
                    }
                }
                var skipVer = (cfgNow.NinferSkipVersion ?? "").Trim();
                bool isSkipped = skipVer.Length > 0 && string.Equals(skipVer, rel.Tag, StringComparison.OrdinalIgnoreCase);
                UiPost(() =>
                {
                    if (IsDisposed) return;
                    _ninferRemoteEngine = NinferIni.EngineMuse;
                    _ninferRemoteTag = rel.Tag;
                    _ninferRemoteNotes = rel.Notes;
                    _ninferRemoteUrl = rel.Volumes[0].Url;
                    _ninferRemoteAssetName = rel.FirstAssetName;
                    _ninferRemotePublished = rel.Published;
                    _ninferRemoteSha256 = rel.Volumes[0].Sha;
                    _ninferRemoteAssetSize = rel.Volumes.Sum(v => v.Size);
                    _museRemoteVolumes = rel.Volumes;
                    _ninferHasUpdate = !isSkipped;
                    _ninferSkippedShown = isSkipped;
                    SetNinferInfo(isSkipped ? $"远端 {rel.Tag}（你已跳过）" : $"发现新版本 {rel.Tag}", isSkipped ? UiTheme.TextMuted : System.Drawing.Color.Green);
                    LogN($"发现 Muse 可升级版本 {rel.Tag}（包 {rel.FirstAssetName}，{rel.Volumes.Count} 卷共 {rel.Volumes.Sum(v => v.Size) / 1048576.0:F0} MB；目标目录 {dirLocal}）");
                });
            }
            catch (Exception ex)
            {
                LogN("检查 Muse 更新出错: " + ex.Message);
                SetNinferInfo("检查失败", System.Drawing.Color.Firebrick);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                FinishNinfer();
            }
        });
    }

    // ---------------- 升级：下齐校验 → 7z 解压 → 规划 → 停引擎 → 备份 → 覆盖 → 起不来回滚 ----------------

    internal void NinferUpgradeMuse()
    {
        if (VersionProbeDisabledForTest) return;
        if (_ninferUpdating) return;
        var newTag = (_ninferRemoteTag ?? "").Trim();
        var vols = new List<MuseVolumeInfo>(_museRemoteVolumes);
        var pageUrl = _museReleasePageUrl;
        if (newTag.Length == 0 || vols.Count == 0 || vols.Any(v => v.Url.Length == 0)
            || !string.Equals(_ninferRemoteEngine, NinferIni.EngineMuse, StringComparison.OrdinalIgnoreCase))
        {
            LogN("Muse 升级没开始：报价不属于 muse 或分卷清单为空（先点「检查更新」）。");
            Toast.Show(this, "Muse 报价或分卷清单无效，请先检查更新", Toast.Kind.Warn);
            return;
        }
        var s = _config.Current;
        var installDir = NinferDirFor(s, NinferIni.EngineMuse);
        var exe = NinferExePathFor(s, NinferIni.EngineMuse);
        if (installDir.Length == 0 || exe.Length == 0 || !File.Exists(exe))
        {
            LogN("Muse 升级没开始：Muse 目录里找不到 ninfer-serve.exe（" + installDir + "）");
            Toast.Show(this, "Muse 引擎目录不对，没法升级", Toast.Kind.Error);
            return;
        }
        var sevenZip = FindSevenZipExe();
        if (sevenZip.Length == 0)
        {
            LogN("Muse 自动升级没开始：本机找不到 7-Zip（7z.exe），未动任何引擎文件。手动发布页：" + pageUrl);
            UiPost(() =>
            {
                SetNinferInfo("缺 7-Zip，未自动解压", System.Drawing.Color.Firebrick);
                var owner = Form.ActiveForm is { IsDisposed: false } af ? af : this;
                Dialogs.Message(owner, "Muse 自动更新缺 7-Zip", "本机没找到 7z.exe，没有改动任何引擎文件。",
                    "可手动到发布页下载（或把 7z.exe 放进 PATH 后重试）：\n" + pageUrl, danger: true);
            });
            return;
        }
        _ninferUpdating = true;
        _ninferCancelWanted = false;
        PokeUpdateUi();
        LogN($"$ 开始升级 Muse 引擎 → {newTag}（7z 整套链，工具 {sevenZip}；只换 exe/DLL/BUILD-INFO 与 backends/，目录 {installDir}）");
        _ = Task.Run(() =>
        {
            string stageRoot = Path.Combine(TempDir(), "ninfer-muse-upgrade-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            string dlDir = MuseDownloadCacheDir(), extDir = Path.Combine(stageRoot, "ext");
            string backupDir = "";
            var written = new List<string>();
            var usedParts = new List<string>();
            bool backupReady = false, upgradeDone = false;
            var python = StrataLayout.FindPython(_config.Current.Root);
            try
            {
                Directory.CreateDirectory(dlDir);
                for (int i = 0; i < vols.Count; i++)
                {
                    var v = vols[i];
                    var leaf = Path.GetFileName(v.Name);      // DEC-136（B-7）：远端资产名一律收叶子名
                    var partPath = MuseCachePath(dlDir, v);
                    usedParts.Add(partPath);
                    string phase = vols.Count > 1 ? $"下载 Muse 分卷 {i + 1}/{vols.Count}" : "下载 Muse 包";
                    ReportNinferProgress(phase, -1);
                    if (!Net.Download(v.Url, partPath, python, out var derr,
                            (got, total) => ReportNinferProgress(phase, total > 0 ? (i + (double)got / total) / vols.Count : -1),
                            () => _ninferCancelWanted, v.Size, keepPartialOnCancel: true))
                    {
                        bool cancelled = _ninferCancelWanted || derr.Contains("取消", StringComparison.Ordinal);
                        LogN("Muse 下载" + (cancelled ? "已取消" : "失败") + "（半截包已留缓存，下次续传）: " + derr);
                        SetNinferInfo(cancelled ? "已取消" : "下载失败", cancelled ? UiTheme.TextMuted : System.Drawing.Color.Firebrick);
                        return;
                    }
                    ReportNinferProgress("校验 Muse 包", -1);
                    if (!Net.VerifyDownload(partPath, v.Size, v.Sha, out var verr))
                    {
                        LogN("Muse 包校验没过（" + leaf + "）：" + verr + "（未覆盖任何引擎文件）");
                        SetNinferInfo("校验没过，没升级", System.Drawing.Color.Firebrick);
                        UiPost(() => Toast.Show(this, "Muse 更新包校验没过，没有升级：" + verr, Toast.Kind.Error));
                        return;
                    }
                }
                // 校验全过 → 7z 解压到临时目录（还没到停引擎/覆盖阶段，本机零影响）
                var part0 = MuseCachePath(dlDir, vols[0]);
                ReportNinferProgress("解压 Muse 包", -1);
                var extRes = RunSevenZipExtract(sevenZip, part0, extDir, () => _ninferCancelWanted);
                if (extRes.Cancelled || _ninferCancelWanted)
                {
                    SetNinferInfo("已取消", UiTheme.TextMuted);
                    LogN("Muse 升级已取消：只删临时文件，引擎目录一点没动。");
                    return;
                }
                if (!extRes.Ok)
                {
                    LogN("Muse 解压失败：" + extRes.Error + "（引擎目录一点没动；手动发布页 " + pageUrl + "）");
                    SetNinferInfo("解压失败，没升级", System.Drawing.Color.Firebrick);
                    UiPost(() => Toast.Show(this, "Muse 包解压失败，没动引擎文件", Toast.Kind.Error));
                    return;
                }
                var rels = Directory.EnumerateFiles(extDir, "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(extDir, f).Replace('\\', '/')).ToList();
                var plan = PlanNinferMusePackage(rels);
                if (plan.Error.Length > 0)
                {
                    LogN("Muse 升级中止（包结构白名单没过）：" + plan.Error + "（引擎目录一点没动）");
                    SetNinferInfo("包结构不符，没升级", System.Drawing.Color.Firebrick);
                    return;
                }
                // 校验 + 解压 + 规划全过才停引擎（DEC-138 D-7 同口径）
                if (NinferRunning) { LogN("Muse 包就绪：现在停掉 Ninfer 引擎再备份覆盖。"); UiPost(StopNinferServer); }
                if (!WaitNinferProcessGone(TimeSpan.FromSeconds(30)))
                {
                    LogN("Muse 升级停在这里：引擎停不下来（进程还在），exe 未动。手动发布页：" + pageUrl);
                    SetNinferInfo("停不下来，没升级", System.Drawing.Color.Firebrick);
                    return;
                }
                // 备份范围 = 本次将写的全部目标相对路径 ∪ 现有 backends 全树 ∪ BUILD-INFO.json
                var backupSet = new HashSet<string>(plan.Items.Select(x => x.Rel), StringComparer.OrdinalIgnoreCase) { "BUILD-INFO.json" };
                var curBackends = Path.Combine(installDir, "backends");
                if (Directory.Exists(curBackends))
                    foreach (var f in Directory.EnumerateFiles(curBackends, "*", SearchOption.AllDirectories))
                        backupSet.Add(Path.GetRelativePath(installDir, f).Replace('\\', '/'));
                backupDir = Path.Combine(NinferMuseBackupDir(), DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                int suffix = 1;
                while (Directory.Exists(backupDir)) backupDir = Path.Combine(NinferMuseBackupDir(), DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + (++suffix));
                int backedN = BackupNinferMuseFiles(installDir, backupDir, backupSet);
                TrimNinferMuseBackups();
                backupReady = true;
                LogN($"Muse 旧的一套已备份 {backedN} 个文件到 {DisplayDataPath(backupDir)}（留 {NinferBackupKeep} 套）");

                ReportNinferProgress("覆盖 Muse 整套引擎", -1);
                foreach (var (entry, rel) in plan.Items)
                {
                    var src = Path.Combine(extDir, ToOsPath(entry));
                    var dst = Path.Combine(installDir, ToOsPath(rel));
                    bool existed = File.Exists(dst);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(src, dst, overwrite: true);
                    if (!existed) written.Add(dst);
                }
                if (ProbeExeVersionLine(exe).Length == 0)
                {
                    RollbackNinferMuse(installDir, backupDir, written);
                    LogN("Muse 换完 --version 没答：已从备份整套回滚");
                    SetNinferInfo("新引擎起不来，已回滚", System.Drawing.Color.Firebrick);
                    UiPost(() => Toast.Show(this, "Muse 新引擎起不来，已回滚到旧的一套", Toast.Kind.Error));
                    return;
                }
                var newSha = SafeNinferSha(exe);
                UiPost(() =>
                {
                    if (IsDisposed) return;
                    var cfg = _config.Current;
                    cfg.NinferMuseInstalledTag = newTag;
                    cfg.NinferMuseInstalledSha = newSha;
                    SaveConfig(commitParams: false);
                    SetNinferInfo("已升级到 " + newTag, System.Drawing.Color.Green);
                    Toast.Show(this, "Muse 引擎已升级到 " + newTag, Toast.Kind.Ok);
                    ClearNinferOffer();
                    RefreshModels(NinferKey);
                });
                LogN($"Muse 引擎已换到 {newTag}（只覆盖白名单 exe/DLL/BUILD-INFO 与 backends/；旧一套在 {DisplayDataPath(backupDir)}）。");
                upgradeDone = true;
            }
            catch (Exception ex)
            {
                LogN("Muse 升级出错: " + ex.Message);
                if (backupReady)
                {
                    try { RollbackNinferMuse(installDir, backupDir, written); LogN("Muse 异常后已执行整套回滚"); } catch { }
                }
                SetNinferInfo("升级出错", System.Drawing.Color.Firebrick);
                UiPost(() => Toast.Show(this, "Muse 升级出错（详见日志；可到发布页手动下载）", Toast.Kind.Error));
            }
            finally
            {
                CleanupStagingDir(stageRoot);
                // 升级成功才问删已用缓存，收尾交给 onDone（忙态覆盖整个删包决策）；失败/取消留着续传
                if (upgradeDone)
                    OfferDeleteUpdatePackages("Muse 引擎已升级到 " + newTag, LogN, usedParts, FinishNinfer);
                else FinishNinfer();
            }
        });
    }
}
