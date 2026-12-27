using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace MultiLauncher;

// Qwen4 槽（engine = qwen4）的 zip 整套更新链（2026-12-19 建；DEC-264 方案甲正式接回为 Qwen4 专属链）。
// 上游默认 `1314521gjy/sss-ninfer-4080s`（设置页「Qwen4 更新源」，存储键 NinferMainUpdateUrl），Release 挂 zip（exe + 运行库）。
// **目标目录硬绑定 `NinferDirFor(s, NinferIni.EngineQwen4)`（= `NinferDirQwen`）**：本文件一律不写 `NinferDirMain`，
// 从路径上保证这套链碰不到 muse 目录。与 qwen3.8 单换 exe 不同：它是成套换（白名单 exe + av* / sw* / z DLL），
// 旧的一套先整套备份到 `data\backup\infer-qwen4\`，升级后 `--version` 起不来或异常当场整套回滚。
public partial class MainForm
{
    // ---------------- 白名单与包规划（纯函数，自检直接喂名单） ----------------

    /// <summary>新引擎包里认哪个文件名：`ninfer-serve.exe` 与它依赖的那 6 个运行库（名字带版本号，
    /// 所以按 `avcodec-62.dll` 这种形状认，别写成固定清单 —— 上游换版本号时不该逼着改代码）。
    /// 其余一律不认：别的 exe / 系统 DLL / CUDA 运行库 / 说明文件一个字节都不解、不覆盖。</summary>
    internal static bool NinferMainFileAllowed(string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) return false;
        if (string.Equals(n, "ninfer-serve.exe", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(n, "z.dll", StringComparison.OrdinalIgnoreCase)) return true;
        return Regex.IsMatch(n, @"^(avcodec|avformat|avutil|swresample|swscale)-\d+\.dll$", RegexOptions.IgnoreCase);
    }

    /// <summary>一份包的解压计划：Entry = zip 里那条完整路径，Leaf = 落到本机目录的文件名。
    /// 包内可以带一层子目录（按叶子名认）；同名叶子出现两次 = 拒（覆盖顺序不定 = 结果不可复现）；
    /// 缺 `ninfer-serve.exe` = 拒（这份包没法当新引擎用）。</summary>
    internal readonly record struct NinferMainPlan(List<(string Entry, string Leaf)> Files, string Error);

    internal static NinferMainPlan PlanNinferMainPackage(IEnumerable<string> entryNames)
    {
        var list = new List<(string Entry, string Leaf)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in entryNames)
        {
            var e = (raw ?? "").Replace('\\', '/').Trim();
            if (e.Length == 0 || e.EndsWith("/", StringComparison.Ordinal)) continue;      // 目录条目
            var leaf = e[(e.LastIndexOf('/') + 1)..];
            if (!NinferMainFileAllowed(leaf)) continue;
            if (!seen.Add(leaf)) return new NinferMainPlan(list, "包里同一个文件名出现了两次：" + leaf);
            list.Add((e, leaf));
        }
        if (!list.Any(f => string.Equals(f.Leaf, "ninfer-serve.exe", StringComparison.OrdinalIgnoreCase)))
            return new NinferMainPlan(list, "包里没有 ninfer-serve.exe（新引擎的可执行不在这份包里）");
        return new NinferMainPlan(list, "");
    }

    /// <summary>Release 里哪只资产是新引擎的包：`.zip` 就是（这个仓库只挂一只 zip，别的资产是工件与校验单）。
    /// 上游若哪天把 exe 单独发出来，这里也只认 zip —— 成套换的前提是一个包。</summary>
    internal static bool NinferMainReleaseAsset(string? name) =>
        (name ?? "").Trim().EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>检查前置（纯函数）：更新源空着 / 认不出 GitHub 的 owner/repo 时返回给用户看的那一句；null = 可以查。
    /// 空着也要**明说**（"没配置"与"查了没新版"是两回事）。</summary>
    internal static string? NinferMainCheckProblem(Settings s)
    {
        var url = (s.NinferMainUpdateUrl ?? "").Trim();
        if (url.Length == 0) return "「Qwen4 更新源」没填 —— 留空 = 不检查";
        if (LlamaReleasesApi(url).Length == 0)
            return "「Qwen4 更新源」里认不出 GitHub 的 owner/repo：" + url;
        return null;
    }

    /// <summary>本机装的是哪一版（tag）：**记录的 tag 与当前 exe 的 sha 逐字节相同**才认。
    /// 对不上 / 没记录 = 空串（= 这套不是从这条链装的、或被人在本机换过），检查那一步会当"有新版"处理。</summary>
    internal static string NinferMainInstalledTagFor(Settings s, string? localSha)
    {
        var sha = (localSha ?? "").Trim();
        var tag = (s.NinferMainInstalledTag ?? "").Trim();
        if (sha.Length == 0 || tag.Length == 0) return "";
        return string.Equals(sha, (s.NinferMainInstalledSha ?? "").Trim(), StringComparison.OrdinalIgnoreCase) ? tag : "";
    }

    /// <summary>「本机这套看起来比远端新」的粗判（只在**没有记账**那一档用：两代 exe 都自报 `untagged+unknown`，
    /// 没有版本号可比，只能拿文件写入时间与发布时间粗判）。宁可不提示升级，也不把自建/手换的那一套
    /// 静默降级回旧 Release —— 判不出来（时间读不到）一律按"不新"处理（照常提示）。
    /// 留一小时余量：发布时间是服务器时刻，构建产物还可能比它晚一点落盘。</summary>
    internal static bool NinferMainLooksNewer(DateTime localWriteUtc, string? published)
    {
        if (localWriteUtc == DateTime.MinValue) return false;
        if (!DateTimeOffset.TryParse((published ?? "").Trim(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var pub)) return false;
        return localWriteUtc > pub.UtcDateTime.AddHours(1);
    }

    // ---------------- 备份那一格（整套一个子目录；与单文件那一格 `infer-exe` 分开） ----------------

    /// <summary>新引擎整套的备份：`data\backup\infer-main\<时间戳>\`（exe 与那几个 DLL 同一次一个目录）。
    /// 单文件那套 `BackupFileTo` 是按文件名轮转的，套不上"一整套" —— 这里按**目录**轮转，留最近 <see cref="NinferBackupKeep"/> 套。</summary>
    internal static string RealNinferMainBackupDir() => ModuleBackupDir("infer-qwen4");
    internal static string NinferMainBackupDir() => _ninferHomeForTest is null
        ? RealNinferMainBackupDir()
        : Path.Combine(_ninferHomeForTest, "backups-qwen4");

    internal static int TrimNinferMainBackups()
    {
        try
        {
            var root = NinferMainBackupDir();
            if (!Directory.Exists(root)) return 0;
            var dirs = new DirectoryInfo(root).GetDirectories()
                .OrderByDescending(d => d.Name, StringComparer.Ordinal).ToList();
            int del = 0;
            foreach (var d in dirs.Skip(NinferBackupKeep))
            {
                try { d.Delete(true); del++; } catch { /* 删不动就留着（不挡这次升级） */ }
            }
            return del;
        }
        catch { return 0; }
    }

    /// <summary>把「装上的那一版」记进 ini（DEC-097④ 同一条纪律：有出处才记）。
    /// 值没变就不落盘。</summary>
    void RememberNinferMainVersion(string tag, string sha)
    {
        if (tag.Length == 0 || sha.Length == 0) return;
        var s = _config.Current;
        if (string.Equals(s.NinferMainInstalledTag, tag, StringComparison.Ordinal)
            && string.Equals(s.NinferMainInstalledSha, sha, StringComparison.OrdinalIgnoreCase)) return;
        s.NinferMainInstalledTag = tag;
        s.NinferMainInstalledSha = sha;
        SaveConfig(commitParams: false);
    }

    // ---------------- 检查 ----------------

    /// <summary>新主线引擎的「检查更新」：拉 releases 列表、挑最新一条带 zip 的发布，
    /// 与本机记账的 tag 比（旧环那条 GitHub 链一个字都不碰；两条链按段的 engine 分派，见 NinferCheckUpdate）。</summary>
    internal void NinferCheckUpdateMain()
    {
        if (VersionProbeDisabledForTest) { LogN("测试态：不真查新引擎更新（自检/出图台）"); return; }
        if (_ninferUpdating) return;
        var s = _config.Current;
        if (NinferMainCheckProblem(s) is { } bad)
        {
            ClearNinferOffer();
            SetNinferInfo("未配置 Qwen4 更新源", UiTheme.TextMuted);
            LogN("检查新引擎更新没做：" + bad);
            return;
        }
        var exe = NinferExePathFor(s, NinferIni.EngineQwen4);
        if (exe.Length == 0 || !File.Exists(exe))
        {
            SetNinferInfo("检查失败", System.Drawing.Color.Firebrick);
            LogN("检查 Qwen4 更新失败：Qwen4 目录里找不到 ninfer-serve.exe（" + NinferDirFor(s, NinferIni.EngineQwen4) + "）");
            return;
        }
        var api = LlamaReleasesApi(s.NinferMainUpdateUrl);
        _ninferUpdating = true;
        _ninferCancelWanted = false;      // 上一次异常退出留下的 true 会让这次在第一个分块就自我取消
        ClearNinferOffer();
        PokeUpdateUi();
        LogN($"$ 检查 Qwen4 更新: {api}");
        _ = Task.Run(() =>
        {
            var tmp = Path.Combine(TempDir(), "ninfer-main-releases.json");
            try
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* 留着也无妨 */ }
                if (!Net.Download(api, tmp, StrataLayout.FindPython(_config.Current.Root), out var derr))
                {
                    LogN("检查新引擎更新失败（网络不可达？）: " + derr);
                    SetNinferInfo("检查失败", System.Drawing.Color.Firebrick);
                    return;
                }
                string json;
                try { json = File.ReadAllText(tmp); }
                catch (Exception ex) { LogN("读发布信息失败: " + ex.Message); SetNinferInfo("检查失败", System.Drawing.Color.Firebrick); return; }
                var rel = ParseNinferRelease(json, NinferMainReleaseAsset);
                if (rel.Tag.Length == 0 || rel.Url.Length == 0)
                {
                    LogN("没找到可用的发布（Release 列表里没有带 .zip 的资产？）");
                    SetNinferInfo("检查失败", System.Drawing.Color.Firebrick);
                    return;
                }
                var localSha = SafeNinferSha(exe);
                var installed = NinferMainInstalledTagFor(_config.Current, localSha);
                if (localSha.Length == 0) LogN("本机 exe 的 sha256 没算出来（文件被占用？）：这一档按「不是从这条链装的」处理");
                // 有记账：按 tag 比。远端**不比本机新**就是已是最新（比本机旧也不提示 —— 绝不静默降级）
                if (installed.Length > 0)
                {
                    if (CompareVersion(rel.Tag.TrimStart('v', 'V'), installed.TrimStart('v', 'V')) <= 0)
                    {
                        LogN($"已是最新（本机 {installed}，远端 {rel.Tag}，资产 {rel.Asset}）");
                        SetNinferInfo("已是最新", System.Drawing.Color.Green);
                        return;
                    }
                }
                else
                {
                    // 没记账：两代 exe 都自报 `untagged+unknown`，没有版本号可比 —— 只能拿"本地 exe 写入时间 vs 远端发布时间"粗判。
                    // 本机这套看起来更新（自建 / 手动换过）就不提示；否则会把那一套静默降级回旧 Release。
                    var localWrite = DateTime.MinValue;
                    try { localWrite = File.GetLastWriteTimeUtc(exe); } catch { /* 读不到 = 判不了，按"不新"走 */ }
                    if (NinferMainLooksNewer(localWrite, rel.Published))
                    {
                        LogN($"本机这一套比远端 {rel.Tag} 看起来新（本地 exe 写于 {localWrite:yyyy-MM-dd HH:mm}Z，远端发布于 {rel.Published}）" +
                             " —— 没有可比的版本号，不当成有新版；要换成 Release 那一套请手动覆盖。");
                        SetNinferInfo("本机这套看起来更新", UiTheme.TextMuted);
                        return;
                    }
                }
                var skipped = (_config.Current.NinferSkipVersion ?? "").Trim();
                bool isSkipped = skipped.Length > 0 && string.Equals(skipped, rel.Tag, StringComparison.OrdinalIgnoreCase);
                UiPost(() =>
                {
                    if (IsDisposed) return;
                    _ninferRemoteEngine = NinferIni.EngineQwen4;
                    _ninferRemoteTag = rel.Tag;
                    _ninferRemoteNotes = rel.Notes;
                    _ninferRemoteUrl = rel.Url;
                    _ninferRemoteAssetName = rel.Asset;
                    _ninferRemotePublished = rel.Published;
                    _ninferRemoteSha256 = rel.Sha;
                    _ninferRemoteAssetSize = rel.Size;
                    _ninferHasUpdate = !isSkipped;
                    _ninferSkippedShown = isSkipped;
                    SetNinferInfo(isSkipped ? $"远端 {rel.Tag}（你已跳过）" : $"发现新版本 {rel.Tag}",
                        isSkipped ? UiTheme.TextMuted : System.Drawing.Color.Green);
                    LogN(isSkipped
                        ? $"远端新引擎 {rel.Tag}（本机 {(installed.Length > 0 ? installed : "不是这条链装的")}）你跳过过一次；要升就点「取消跳过」。"
                        : $"发现新引擎 {rel.Tag}（本机 {(installed.Length > 0 ? installed : "不是这条链装的")}）：「更新」整套换 exe 与那几个 DLL，旧的一套先备份。");
                });
            }
            catch (Exception ex)
            {
                LogN("检查新引擎更新出错: " + ex.Message);
                SetNinferInfo("检查失败", System.Drawing.Color.Firebrick);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* 删不动不影响结论 */ }
                FinishNinfer();
            }
        });
    }

    /// <summary>按白名单把包解到 destDir（只写字面名，包内路径一概不参与落盘 —— 防目录穿越）。
    /// 失败返回 null，error 带原因；成功返回解出来的清单。</summary>
    static NinferMainPlan? ExtractNinferMain(string zipPath, string destDir, out string error)
    {
        error = "";
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var plan = PlanNinferMainPackage(archive.Entries.Select(e => e.FullName));
            if (plan.Error.Length > 0) { error = plan.Error; return null; }
            Directory.CreateDirectory(destDir);
            foreach (var (entry, leaf) in plan.Files)
            {
                var e = archive.GetEntry(entry);
                if (e is null) { error = "包内那条不见了：" + entry; return null; }
                e.ExtractToFile(Path.Combine(destDir, leaf), overwrite: true);
            }
            return plan;
        }
        catch (Exception ex)
        {
            error = "解包失败：" + ex.Message;
            return null;
        }
    }

    // ---------------- 升级（整套换：exe + 白名单里的 DLL） ----------------

    internal void NinferUpgradeMain()
    {
        if (_ninferUpdating) return;
        var newTag = (_ninferRemoteTag ?? "").Trim();
        var url = (_ninferRemoteUrl ?? "").Trim();
        if (newTag.Length == 0 || url.Length == 0)
        {
            LogN("还没有可升级的新引擎：先点「检查更新」。");
            Toast.Show(this, "先检查更新，探到新的引擎版本才谈升级", Toast.Kind.Info);
            return;
        }
        var s = _config.Current;
        if (!string.Equals(_ninferRemoteEngine, NinferIni.EngineQwen4, StringComparison.OrdinalIgnoreCase))
        {
            LogN("Qwen4 zip 链拒绝升级：报价不属于 qwen4 槽（" + _ninferRemoteEngine + "）");
            return;
        }
        var exe = NinferExePathFor(s, NinferIni.EngineQwen4);
        if (exe.Length == 0 || !File.Exists(exe))
        {
            LogN("升级没开始：Qwen4 目录里找不到 ninfer-serve.exe（" + NinferDirFor(s, NinferIni.EngineQwen4) + "）");
            Toast.Show(this, "Qwen4 引擎目录不对，没法升级", Toast.Kind.Error);
            return;
        }
        // DEC-061：流程里要用的远端信息先取快照 —— ClearNinferOffer 之后还要用它说话
        var asset = _ninferRemoteAssetName;
        var wantSha = _ninferRemoteSha256;
        var wantSize = _ninferRemoteAssetSize;
        _ninferUpdating = true;
        _ninferCancelWanted = false;
        PokeUpdateUi();
        LogN($"$ 开始升级 Qwen4 引擎 → {newTag}（只换 {asset} 里白名单那一套；旧的一套先备份）");
        _ = Task.Run(() =>
        {
            string? stage = null;
            string backupDir = "";
            bool applied = false;                   // 只有装好了才问删安装包；半截包留着下次续传
            var written = new List<string>();       // 这一趟新建的文件（回滚时按它删掉）
            var zip = UpdateCachePath(url, asset, wantSize, wantSha);
            try
            {
                ReportNinferProgress("下载 " + asset, -1);
                if (!Net.Download(url, zip, StrataLayout.FindPython(_config.Current.Root), out var derr,
                        (got, total) => ReportNinferProgress("下载 " + asset, total > 0 ? (double)got / total : -1),
                        () => _ninferCancelWanted, wantSize, keepPartialOnCancel: true))
                {
                    if (_ninferCancelWanted) { LogN("已取消新引擎更新（半截包已留缓存，下次续传；本机一点没碰）"); SetNinferInfo("已取消", UiTheme.TextMuted); }
                    else { LogN("下载失败（半截包已留缓存，下次续传）: " + derr); SetNinferInfo("下载失败", System.Drawing.Color.Firebrick); }
                    return;
                }
                // 校验：比体积再比摘要（Release 资产带 digest；不符就删包收手 = 本机零影响）
                if (!Net.VerifyDownload(zip, wantSize, wantSha, out var verr))
                {
                    try { File.Delete(zip); } catch { /* 删不动也绝不覆盖 */ }
                    LogN("校验没过，已删掉刚下载的包：" + verr);
                    SetNinferInfo("校验没过，没升级", System.Drawing.Color.Firebrick);
                    UiPost(() => Toast.Show(this, "校验没过，没有升级：" + verr, Toast.Kind.Error));
                    return;
                }
                ReportNinferProgress("校验通过（sha256 与 release 资产 digest 一致）", -1);
                stage = Path.Combine(TempDir(), "ninfer-main-upgrade-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                var plan = ExtractNinferMain(zip, stage, out var xerr);
                if (plan is null)
                {
                    LogN("升级没开始（包不能用）：" + xerr);
                    SetNinferInfo("包不能用，没升级", System.Drawing.Color.Firebrick);
                    return;
                }
                // **校验过了才停引擎**（前面那几条收手路本机一个字都没动）
                if (NinferRunning)
                {
                    LogN("校验过了：现在停掉引擎，然后才备份旧的一套与覆盖。");
                    UiPost(StopNinferServer);
                }
                if (!WaitNinferProcessGone(TimeSpan.FromSeconds(30)))
                {
                    LogN("升级停在这里：引擎停不下来（进程还在），本机没动。先手动停掉再试。");
                    SetNinferInfo("停不下来，没升级", System.Drawing.Color.Firebrick);
                    return;
                }
                // 本机那一套先备份（同一次一个目录；按目录轮转留最近 3 套）
                var dir = Path.GetDirectoryName(exe)!;
                backupDir = Path.Combine(NinferMainBackupDir(), DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                Directory.CreateDirectory(backupDir);
                var existing = Directory.GetFiles(dir)
                    .Where(f => NinferMainFileAllowed(Path.GetFileName(f))).ToList();
                foreach (var f in existing) File.Copy(f, Path.Combine(backupDir, Path.GetFileName(f)), overwrite: true);
                var trimmed = TrimNinferMainBackups();
                LogN($"旧的一套已备份到 {DisplayDataPath(backupDir)}（{existing.Count} 个文件" +
                     (trimmed > 0 ? $"；这一格超出 {NinferBackupKeep} 套，已收掉最旧的 {trimmed} 套" : "") + "）");
                // 白名单覆盖（包里没带的旧文件原样留着：换版本号的那几个 DLL 并存无害，删了反而可能删掉要用的）
                ReportNinferProgress("覆盖整套引擎", -1);
                foreach (var (_, leaf) in plan.Value.Files)
                {
                    var dst = Path.Combine(dir, leaf);
                    bool existed = File.Exists(dst);
                    File.Copy(Path.Combine(stage, leaf), dst, overwrite: true);
                    if (!existed) written.Add(dst);
                }
                // 装上去那一支必须跑得起来（`--version` 有输出）；起不来就整套回滚到备份那一刻
                var nowLine = ProbeExeVersionLine(exe);
                if (nowLine.Length == 0)
                {
                    RollbackNinferMain(dir, backupDir, written);
                    LogN($"换完起不来（--version 没答）：已从 {DisplayDataPath(backupDir)} 整套回滚");
                    SetNinferInfo("新引擎起不来，已回滚", System.Drawing.Color.Firebrick);
                    UiPost(() => Toast.Show(this, "新引擎起不来，已回滚到旧的一套", Toast.Kind.Error));
                    return;
                }
                var newSha = SafeNinferSha(exe);
                if (newSha.Length == 0) LogN("新 exe 的 sha256 没算出来：「版本」那一行会按引擎自报的构建串显示，升级本身已经完成");
                var kept = DisplayDataPath(backupDir);
                LogN($"Qwen4 引擎已换到 {newTag}（旧的一套在 {kept}；exe 与那几个 DLL 整套一起换）。");
                applied = true;
                UiPost(() =>
                {
                    if (newSha.Length > 0)
                    {
                        _ninferMainShaNow = newSha;
                        _ninferMainShaPath = exe;
                        RememberNinferMainVersion(newTag, newSha);      // 「版本」那行从此报 tag，不再报「未知构建」
                    }
                    SetNinferInfo("已升级到 " + newTag, System.Drawing.Color.Green);
                    Toast.Show(this, "Qwen4 引擎已升级到 " + newTag, Toast.Kind.Ok);
                    ClearNinferOffer();
                    RefreshModels(NinferKey);       // 只重扫 Ninfer（DEC-097⑤）
                });
            }
            catch (Exception ex)
            {
                LogN("升级新引擎出错: " + ex.Message + (backupDir.Length > 0
                    ? "（旧的一套在 " + DisplayDataPath(backupDir) + "，要是起不来就手工拷回 Qwen4 目录）" : ""));
                if (backupDir.Length > 0)
                {
                    try { RollbackNinferMain(Path.GetDirectoryName(exe)!, backupDir, written); } catch { /* 上面那句已经把备份落点交代清楚 */ }
                }
                SetNinferInfo("升级出错", System.Drawing.Color.Firebrick);
            }
            finally
            {
                CleanupStagingDir(stage);
                // 装好了才问删包，收尾交给 onDone（忙态覆盖整个删包决策）；半截包留给下次 Range 续传
                if (applied) OfferDeleteUpdatePackages("Qwen4 引擎已升级到 " + newTag, LogN, new[] { zip }, FinishNinfer);
                else FinishNinfer();
            }
        });
    }

    /// <summary>整套回滚：备份目录里的文件逐个拷回，再把这一趟新建的文件删掉（包里换了名字的 DLL 不留在目录里）。</summary>
    static void RollbackNinferMain(string dir, string backupDir, IReadOnlyList<string> created)
    {
        foreach (var f in Directory.GetFiles(backupDir))
            File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), overwrite: true);
        foreach (var f in created)
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { /* 删不动也不影响"旧的一套回来了" */ }
        }
    }
}
