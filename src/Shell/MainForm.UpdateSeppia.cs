using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace MultiLauncher;

// Seppia 更新链（2026-12-22，第四模块）：上游 GitHub 仓库 `sfumato-ai/seppia`（Release 挂 Windows 整包 zip）。
// 形状照 Ninfer 新主线那一条（MainForm.UpdateNinferMain.cs）：
//   · 检查 = 拉 releases 列表 → 挑最新一条带 `seppia-windows-x86_64-cu134.zip` 的发布 → 与本机 `seppia --version` 比；
//   · 升级 = 下 zip → 校验 digest+size → 解包校验（bin/seppia.exe 必在）→ 停引擎 → 备份现有 bin 整套 →
//            覆盖 bin + LICENSE + THIRD_PARTY_NOTICES → 跑一次 `--version` 确认起得来 → 不行整套回滚；
//   · 备份住 `data\backup\seppia-exe\<时间戳>\`（按目录轮转留 3 套），设置页「引擎回退」可挑一份退回去。
// 包布局 = 上游 release.yml：`Compress-Archive -Path stage\bin, stage\LICENSE, stage\THIRD_PARTY_NOTICES.txt`
// → zip 内是 `bin/seppia.exe`、`bin/cudart64_13.dll`、`bin/cublasLt64_13.dll`、`LICENSE`、`THIRD_PARTY_NOTICES.txt`。
public partial class MainForm
{
    internal const string SeppiaWindowsAssetName = "seppia-windows-x86_64-cu134.zip";
    internal const int SeppiaExeBackupKeep = 3;

    bool _seppiaUpdating;
    bool _seppiaHasUpdate, _seppiaSkippedShown;
    string _seppiaRemoteTag = "", _seppiaRemoteNotes = "", _seppiaRemoteUrl = "", _seppiaRemoteAssetName = "", _seppiaRemotePublished = "";
    string _seppiaRemoteSha256 = "";
    long _seppiaRemoteAssetSize;
    string _seppiaMemo = "";
    System.Drawing.Color _seppiaMemoColor = UiTheme.TextMuted;
    string _seppiaPhase = "";
    double _seppiaFrac = -1;
    volatile bool _seppiaCancelWanted;

    // ---------------- 纯函数 ----------------

    /// <summary>Release 里哪只资产是 Seppia 的 Windows 包：本机 CUDA 13.4 → cu134 那一只（上游还发 cu128 与别名包）。</summary>
    internal static bool SeppiaReleaseAsset(string? name) =>
        string.Equals((name ?? "").Trim(), SeppiaWindowsAssetName, StringComparison.OrdinalIgnoreCase);

    /// <summary>检查前置：更新源空着 / 认不出 GitHub owner/repo 时返回给用户看的那一句；null = 可以查。</summary>
    internal static string? SeppiaCheckProblem(Settings s)
    {
        var url = (s.SeppiaUpdateUrl ?? "").Trim();
        if (url.Length == 0) return "「更新源」没填 —— 留空 = 不检查";
        if (LlamaReleasesApi(url).Length == 0) return "「更新源」里认不出 GitHub 的 owner/repo：" + url;
        return null;
    }

    /// <summary>`seppia v0.8.2` / `v0.8.2` / `0.8.2` → `0.8.2`；读不到返回空串。</summary>
    internal static string SeppiaVersionNumberFromLine(string? line)
    {
        var m = Regex.Match(line ?? "", @"v?(\d+(?:\.\d+)+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : "";
    }

    /// <summary>一份 Seppia 包的解压计划：Entry = zip 里那条完整路径，Rel = 落到 SeppiaDir 下的相对路径
    /// （`bin\...` / `LICENSE` / `THIRD_PARTY_NOTICES.txt`）。白名单外的一律不认；`..` 直接拒；
    /// 缺 `bin/seppia.exe` = 拒（这份包没法当新引擎用）。</summary>
    internal readonly record struct SeppiaPackagePlan(List<(string Entry, string Rel)> Files, string Error);

    internal static SeppiaPackagePlan PlanSeppiaPackage(IEnumerable<string> entryNames)
    {
        var list = new List<(string Entry, string Rel)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in entryNames)
        {
            var e = (raw ?? "").Replace('\\', '/').Trim();
            if (e.Length == 0 || e.EndsWith("/", StringComparison.Ordinal)) continue;
            if (e.Contains("..", StringComparison.Ordinal) || e.StartsWith('/') || e.Contains(':'))
                return new SeppiaPackagePlan(list, "包里有一条不安全的路径：" + e);
            var rel = e;
            bool allowed = string.Equals(rel, "LICENSE", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rel, "THIRD_PARTY_NOTICES.txt", StringComparison.OrdinalIgnoreCase)
                || (rel.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) && rel.Length > 4);
            if (!allowed) continue;
            if (!seen.Add(rel)) return new SeppiaPackagePlan(list, "包里同一个路径出现了两次：" + rel);
            list.Add((e, rel));
        }
        if (!list.Any(f => string.Equals(f.Rel, "bin/seppia.exe", StringComparison.OrdinalIgnoreCase)))
            return new SeppiaPackagePlan(list, "包里没有 bin/seppia.exe（新引擎的可执行不在这份包里）");
        return new SeppiaPackagePlan(list, "");
    }

    // ---------------- 备份那一格（整套一个子目录；按目录轮转留 3 套） ----------------

    internal static string RealSeppiaExeBackupDir() => ModuleBackupDir("seppia-exe");
    internal static string SeppiaExeBackupDir() => _seppiaHomeForTest is null
        ? RealSeppiaExeBackupDir() : Path.Combine(_seppiaHomeForTest, "backups-exe");

    internal static List<string> ListSeppiaExeBackups()
    {
        try
        {
            var root = SeppiaExeBackupDir();
            if (!Directory.Exists(root)) return new List<string>();
            return new DirectoryInfo(root).GetDirectories()
                .OrderByDescending(d => d.Name, StringComparer.Ordinal).Select(d => d.Name).ToList();
        }
        catch { return new List<string>(); }
    }

    internal static int TrimSeppiaExeBackups()
    {
        try
        {
            var root = SeppiaExeBackupDir();
            if (!Directory.Exists(root)) return 0;
            int del = 0;
            foreach (var d in new DirectoryInfo(root).GetDirectories()
                         .OrderByDescending(d => d.Name, StringComparer.Ordinal).Skip(SeppiaExeBackupKeep))
            {
                try { d.Delete(true); del++; } catch { /* 删不动就留着（不挡这次升级） */ }
            }
            return del;
        }
        catch { return 0; }
    }

    /// <summary>把 SeppiaDir 里现有那一套（bin 整目录 + LICENSE + THIRD_PARTY_NOTICES）复制进 backupDir。</summary>
    static int BackupSeppiaBin(string seppiaDir, string backupDir)
    {
        int n = 0;
        Directory.CreateDirectory(backupDir);
        var bin = Path.Combine(seppiaDir, "bin");
        if (Directory.Exists(bin))
        {
            var dstBin = Path.Combine(backupDir, "bin");
            Directory.CreateDirectory(dstBin);
            foreach (var f in Directory.GetFiles(bin, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(bin, f);
                var dst = Path.Combine(dstBin, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(f, dst, overwrite: true);
                n++;
            }
        }
        foreach (var name in new[] { "LICENSE", "THIRD_PARTY_NOTICES.txt" })
        {
            var src = Path.Combine(seppiaDir, name);
            if (!File.Exists(src)) continue;
            File.Copy(src, Path.Combine(backupDir, name), overwrite: true);
            n++;
        }
        return n;
    }

    /// <summary>把 backupDir 里的整套文件按相对路径拷回 seppiaDir；created 收集这一趟新建的文件（回滚时删）。</summary>
    static void RestoreSeppiaFiles(string backupDir, string seppiaDir, List<string> created)
    {
        foreach (var f in Directory.GetFiles(backupDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(backupDir, f);
            var dst = Path.Combine(seppiaDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            if (!File.Exists(dst)) created.Add(dst);
            File.Copy(f, dst, overwrite: true);
        }
    }

    static void RollbackSeppia(string seppiaDir, string backupDir, IReadOnlyList<string> created)
    {
        RestoreSeppiaFiles(backupDir, seppiaDir, new List<string>());
        foreach (var f in created)
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { /* 删不动也不影响旧的一套回来 */ }
        }
    }

    bool WaitSeppiaProcessGone(TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            Process? p;
            try { p = _seppiaProcess; } catch { return true; }
            if (p is null) return true;
            try { if (p.HasExited) return true; } catch { return true; }
            Thread.Sleep(120);
        }
        return false;
    }

    // ---------------- 状态与回显 ----------------

    internal bool SeppiaUiBusy => _seppiaUpdating;
    internal bool SeppiaCancellable => _seppiaUpdating && PhaseCancellable(_seppiaPhase);

    void SetSeppiaInfo(string text, System.Drawing.Color color)
    {
        if (InvokeRequired) { try { BeginInvoke(new Action(() => SetSeppiaInfo(text, color))); } catch { } return; }
        _seppiaMemo = text;
        _seppiaMemoColor = color;
        if (text.Length > 0) LogP("Seppia 更新状态：" + text);
        PokeUpdateUi();
    }

    internal (string Text, System.Drawing.Color Color) SeppiaUpdateStatusForSettings()
    {
        if (_seppiaUpdating && _seppiaPhase.Length == 0 && _seppiaMemo.Length == 0) return ("检查中…", System.Drawing.Color.DarkOrange);
        if (_seppiaUpdating && _seppiaPhase.Length > 0) return (_seppiaPhase, System.Drawing.Color.DarkOrange);
        if (_seppiaMemo.Length > 0) return (_seppiaMemo, _seppiaMemoColor);
        return ("", UiTheme.TextMuted);
    }

    internal UpdateOffer SeppiaUpdateOfferForSettings()
    {
        if (_seppiaRemoteTag.Length == 0 || (!_seppiaHasUpdate && !_seppiaSkippedShown))
            return new UpdateOffer(false, "", "", "跳过", "", -1, false);
        var when = _seppiaRemotePublished.Length >= 10 ? _seppiaRemotePublished.Substring(0, 10) : "";
        var ver = _seppiaRemoteTag + (when.Length > 0 ? " · 发布 " + when : "");
        var note = _seppiaHasUpdate ? "" : "这个版本你之前跳过一次（记在 MultiLauncher.ini 的 SeppiaSkipVersion）";
        return new UpdateOffer(true, ver, note, _seppiaHasUpdate ? "跳过" : "取消跳过", _seppiaPhase, _seppiaFrac, SeppiaCancellable);
    }

    void FinishSeppia()
    {
        if (InvokeRequired) { try { BeginInvoke(new Action(FinishSeppia)); } catch { } return; }
        _seppiaUpdating = false;
        _seppiaPhase = ""; _seppiaFrac = -1;
        _seppiaCancelWanted = false;
        PokeUpdateUi();
    }

    void ClearSeppiaOffer()
    {
        _seppiaHasUpdate = false;
        _seppiaSkippedShown = false;
        _seppiaRemoteTag = _seppiaRemoteNotes = _seppiaRemoteUrl = _seppiaRemoteAssetName = _seppiaRemotePublished = _seppiaRemoteSha256 = "";
        _seppiaRemoteAssetSize = 0;
        PokeUpdateUi();
    }

    void ReportSeppiaProgress(string phase, double frac)
    {
        if (InvokeRequired) { try { BeginInvoke(new Action(() => ReportSeppiaProgress(phase, frac))); } catch { } return; }
        _seppiaPhase = phase; _seppiaFrac = frac;
        PokeUpdateUi();
    }

    internal void RequestCancelSeppiaUpdate()
    {
        _seppiaCancelWanted = true;
        LogP("已请求取消 Seppia 更新：等当前这一步停下（下载/解压能停；覆盖 bin 不能停）。");
        PokeUpdateUi();
    }

    // ---------------- 检查 ----------------

    internal void SeppiaCheckUpdate()
    {
        if (VersionProbeDisabledForTest) { LogP("测试态：不真查 Seppia 更新（自检/出图台）"); return; }
        if (_seppiaUpdating) return;
        var s = _config.Current;
        if (SeppiaCheckProblem(s) is { } bad)
        {
            ClearSeppiaOffer();
            SetSeppiaInfo("未配置更新源", UiTheme.TextMuted);
            LogP("检查 Seppia 更新没做：" + bad);
            return;
        }
        var exe = SeppiaExePath(s);
        if (exe.Length == 0 || !File.Exists(exe))
        {
            ClearSeppiaOffer();
            SetSeppiaInfo("检查失败", System.Drawing.Color.Firebrick);
            LogP("检查 Seppia 更新失败：找不到引擎可执行（" + s.SeppiaDir + "）");
            return;
        }
        var api = LlamaReleasesApi(s.SeppiaUpdateUrl);
        _seppiaUpdating = true;
        _seppiaCancelWanted = false;
        ClearSeppiaOffer();
        _seppiaMemo = "检查中…"; _seppiaMemoColor = System.Drawing.Color.DarkOrange;
        PokeUpdateUi();
        LogP($"$ 检查 Seppia 更新: {api}（要 {SeppiaWindowsAssetName}）");
        _ = Task.Run(() =>
        {
            var tmp = Path.Combine(TempDir(), "seppia-releases.json");
            try
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* 留着也无妨 */ }
                if (!Net.Download(api, tmp, StrataLayout.FindPython(_config.Current.Root), out var derr))
                {
                    LogP("检查 Seppia 更新失败（网络不可达？）: " + derr);
                    SetSeppiaInfo("检查失败", System.Drawing.Color.Firebrick);
                    return;
                }
                string json;
                try { json = File.ReadAllText(tmp); }
                catch (Exception ex) { LogP("读发布信息失败: " + ex.Message); SetSeppiaInfo("检查失败", System.Drawing.Color.Firebrick); return; }
                var rel = ParseNinferRelease(json, SeppiaReleaseAsset);
                if (rel.Tag.Length == 0 || rel.Url.Length == 0)
                {
                    LogP("没找到可用的发布（Release 列表里没有带 " + SeppiaWindowsAssetName + " 的版本？）");
                    SetSeppiaInfo("检查失败", System.Drawing.Color.Firebrick);
                    return;
                }
                var localLine = SeppiaVersionLineCached(exe);
                var local = SeppiaVersionNumberFromLine(localLine);
                if (local.Length == 0)
                {
                    LogP("检查 Seppia 更新失败：读不到本机 seppia.exe 的版本（--version 没答：" + (localLine.Length > 0 ? localLine : "空") + "）");
                    SetSeppiaInfo("检查失败", System.Drawing.Color.Firebrick);
                    return;
                }
                var remoteVer = rel.Tag.TrimStart('v', 'V');
                if (CompareVersion(remoteVer, local) <= 0)
                {
                    LogP($"已是最新（本机 {local}，远端 {rel.Tag}，发布 {rel.Published}）");
                    SetSeppiaInfo("已是最新", System.Drawing.Color.Green);
                    return;
                }
                var skipped = (_config.Current.SeppiaSkipVersion ?? "").Trim();
                bool isSkipped = skipped.Length > 0 && string.Equals(skipped, rel.Tag, StringComparison.OrdinalIgnoreCase);
                UiPost(() =>
                {
                    if (IsDisposed) return;
                    if (!string.Equals(_seppiaFailTag, rel.Tag, StringComparison.OrdinalIgnoreCase))
                        ClearSeppiaFailures();
                    _seppiaRemoteTag = rel.Tag;
                    _seppiaRemoteNotes = rel.Notes;
                    _seppiaRemoteUrl = rel.Url;
                    _seppiaRemoteAssetName = rel.Asset;
                    _seppiaRemotePublished = rel.Published;
                    _seppiaRemoteSha256 = rel.Sha;
                    _seppiaRemoteAssetSize = rel.Size;
                    _seppiaHasUpdate = !isSkipped;
                    _seppiaSkippedShown = isSkipped;
                    SetSeppiaInfo(isSkipped ? $"远端 {rel.Tag}（你已跳过）" : $"发现新版本 {rel.Tag}",
                        isSkipped ? UiTheme.TextMuted : System.Drawing.Color.Green);
                    LogP(isSkipped
                        ? $"远端 Seppia {rel.Tag}（本机 {local}）你跳过过一次；要升就点「取消跳过」。"
                        : $"发现 Seppia 新版本 {rel.Tag}（本机 {local}）：「更新」会下载 {rel.Asset}，旧的一套先备份。");
                });
            }
            catch (Exception ex)
            {
                LogP("检查 Seppia 更新出错: " + ex.Message);
                SetSeppiaInfo("检查失败", System.Drawing.Color.Firebrick);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* 删不动不影响结论 */ }
                FinishSeppia();
            }
        });
    }

    internal void ShowSeppiaUpdateDetail()
    {
        if (_seppiaRemoteTag.Length == 0) { LogP("还没有远端版本信息，请先点「检查更新」。"); return; }
        var notes = _seppiaRemoteNotes.Length > 0 ? _seppiaRemoteNotes : "（这次发布没有写更新说明）";
        var local = SeppiaVersionNumberFromLine(SeppiaVersionLineCached(SeppiaExePath(_config.Current)));
        var res = Dialogs.UpdateDetailDialog(this, _seppiaRemoteTag, local.Length > 0 ? local : SeppiaVersionForSettings(), notes);
        if (res == DialogResult.Yes) SeppiaUpgrade();
        else if (res == DialogResult.Ignore) SeppiaSkip();
    }

    internal void SeppiaSkip()
    {
        if (_seppiaRemoteTag.Length == 0) return;
        string skippedTag = _seppiaRemoteTag;
        _config.Current.SeppiaSkipVersion = _seppiaRemoteTag;
        SaveConfig(commitParams: false);
        SetSeppiaInfo($"已跳过 {_seppiaRemoteTag}", UiTheme.TextMuted);
        ClearSeppiaOffer();
        Toast.Show(this, "已跳过 " + skippedTag + "（下次探到它不再提示；要恢复就在更新窗点「取消跳过」）", Toast.Kind.Info);
    }

    internal void SeppiaUnskip()
    {
        if (_seppiaRemoteTag.Length == 0) return;
        _config.Current.SeppiaSkipVersion = "";
        SaveConfig(commitParams: false);
        _seppiaSkippedShown = false;
        _seppiaHasUpdate = true;
        SetSeppiaInfo($"已取消对 {_seppiaRemoteTag} 的跳过", System.Drawing.Color.Green);
        LogP($"已取消对 {_seppiaRemoteTag} 的跳过：现在点「更新」就能升级。");
        Toast.Show(this, "已取消对 " + _seppiaRemoteTag + " 的跳过，点「更新」即可升级", Toast.Kind.Ok);
        PokeUpdateUi();
    }

    // ---------------- 升级（下载 → 校验 → 停引擎 → 备份 → 覆盖 bin → 探测 → 回滚兜底） ----------------

    internal void SeppiaUpgrade()
    {
        if (_seppiaUpdating) return;
        var newTag = (_seppiaRemoteTag ?? "").Trim();
        var url = (_seppiaRemoteUrl ?? "").Trim();
        if (newTag.Length == 0 || url.Length == 0)
        {
            LogP("还没有可升级的 Seppia 版本：先点「检查更新」。");
            Toast.Show(this, "先检查更新，探到新的版本才谈升级", Toast.Kind.Info);
            return;
        }
        var s = _config.Current;
        var dir = (s.SeppiaDir ?? "").Trim();
        var exe = SeppiaExePath(s);
        if (dir.Length == 0 || exe.Length == 0 || !File.Exists(exe))
        {
            LogP("升级没开始：找不到 seppia.exe（" + dir + "）");
            Toast.Show(this, "Seppia 目录不对，没法升级", Toast.Kind.Error);
            return;
        }
        var asset = _seppiaRemoteAssetName;
        var wantSha = _seppiaRemoteSha256;
        var wantSize = _seppiaRemoteAssetSize;
        _seppiaUpdating = true;
        _seppiaCancelWanted = false;
        _seppiaMemo = "更新中…"; _seppiaMemoColor = System.Drawing.Color.DarkOrange;
        PokeUpdateUi();
        LogP($"$ 开始升级 Seppia → {newTag}（{asset}；旧的一套先备份到 data\\backup\\seppia-exe）");
        _ = Task.Run(() =>
        {
            var zip = UpdateCachePath(url, asset, wantSize, wantSha);
            try
            {
                ReportSeppiaProgress("下载 " + asset, -1);
                if (!Net.Download(url, zip, StrataLayout.FindPython(_config.Current.Root), out var derr,
                        (got, total) => ReportSeppiaProgress("下载 " + asset, total > 0 ? (double)got / total : -1),
                        () => _seppiaCancelWanted, wantSize, keepPartialOnCancel: true))
                {
                    if (_seppiaCancelWanted) { LogP("已取消 Seppia 更新（半截包已留缓存，下次续传；本机一点没碰）"); SetSeppiaInfo("已取消", UiTheme.TextMuted); }
                    else { LogP("下载失败（半截包已留缓存，下次续传）: " + derr); SetSeppiaInfo("下载失败", System.Drawing.Color.Firebrick); NoteSeppiaDownloadFailure("下载失败: " + derr); }
                    FinishSeppia();
                    return;
                }
                if (!Net.VerifyDownload(zip, wantSize, wantSha, out var verr))
                {
                    try { File.Delete(zip); } catch { /* 删不动也绝不覆盖 */ }
                    LogP("校验没过，已删掉刚下载的包：" + verr);
                    SetSeppiaInfo("校验没过，没升级", System.Drawing.Color.Firebrick);
                    UiPost(() => Toast.Show(this, "校验没过，没有升级：" + verr, Toast.Kind.Error));
                    NoteSeppiaDownloadFailure(verr);
                    FinishSeppia();
                    return;
                }
                ReportSeppiaProgress("校验通过（sha256 与 release 资产 digest 一致）", -1);
                ApplySeppiaZip(zip, newTag, () => OfferDeleteUpdatePackages("Seppia 已升级到 " + newTag, LogP, new[] { zip }, FinishSeppia));
            }
            catch { FinishSeppia(); }   // 收尾统一由 ApplySeppiaZip 负责；这里只兜不可预期的入口异常
        });
    }

    /// <summary>zip 已下载并校验过：解包计划 → 停引擎 → 整套备份 → 覆盖 bin 与许可 → --version 探测 → 失败回滚。
    /// 成功时才调 onSuccess（内置下载与手动安装都由它走统一收口问一句留不留安装包）。</summary>
    void ApplySeppiaZip(string zip, string newTag, Action? onSuccess = null)
    {
        string stage = "", backupDir = "";
        bool finishHandedOff = false;   // 同一线程置位/判断，成功把收尾交给删包框的 onDone，其余分支这里收
        var written = new List<string>();
        var dir = (_config.Current.SeppiaDir ?? "").Trim();
        var exe = SeppiaExePath(_config.Current);
        try
        {
            // 先按 zip 中央目录算计划：白名单外不落盘；缺 bin/seppia.exe 拒；有 .. 拒
            SeppiaPackagePlan plan;
            try
            {
                using var za = ZipFile.OpenRead(zip);
                plan = PlanSeppiaPackage(za.Entries.Select(e => e.FullName));
            }
            catch (Exception ex) { LogP("读包失败: " + ex.Message); SetSeppiaInfo("包不能用，没升级", System.Drawing.Color.Firebrick); return; }
            if (plan.Error.Length > 0)
            {
                LogP("升级没开始（包不能用）：" + plan.Error);
                SetSeppiaInfo("包不能用，没升级", System.Drawing.Color.Firebrick);
                return;
            }
            stage = Path.Combine(TempDir(), "seppia-upgrade-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(stage);
            if (!ExtractWithProgress(zip, stage, (i, n) => ReportSeppiaProgress("解压", (double)i / n), () => _seppiaCancelWanted))
            {
                LogP("已取消 Seppia 更新（只删临时解压目录，本机一点没碰）");
                SetSeppiaInfo("已取消", UiTheme.TextMuted);
                return;
            }
            if (!File.Exists(Path.Combine(stage, "bin", "seppia.exe")))
            {
                LogP("解压完了但找不到 bin/seppia.exe（包结构不认识）：" + stage);
                SetSeppiaInfo("更新没完成", System.Drawing.Color.Firebrick);
                return;
            }
            // 校验过了才停引擎（前面任何收手路本机一个字都没动）
            if (SeppiaRunning)
            {
                LogP("校验过了：现在停掉 Seppia 引擎，然后才备份旧的一套与覆盖。");
                UiPost(StopSeppiaServer);
            }
            if (!WaitSeppiaProcessGone(TimeSpan.FromSeconds(30)))
            {
                LogP("升级停在这里：Seppia 引擎停不下来（进程还在），本机没动。先手动停掉再试。");
                SetSeppiaInfo("停不下来，没升级", System.Drawing.Color.Firebrick);
                return;
            }
            backupDir = Path.Combine(SeppiaExeBackupDir(), DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var backed = BackupSeppiaBin(dir, backupDir);
            var trimmed = TrimSeppiaExeBackups();
            LogP($"旧的一套已备份到 {DisplayDataPath(backupDir)}（{backed} 个文件" +
                 (trimmed > 0 ? $"；这一格超出 {SeppiaExeBackupKeep} 套，已收掉最旧的 {trimmed} 套" : "") + "）");
            ReportSeppiaProgress("覆盖 bin 与许可文件", -1);
            foreach (var (_, rel) in plan.Files)
            {
                var src = Path.Combine(stage, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(src)) { LogP("包里那条解出来不见了：" + rel); SetSeppiaInfo("更新没完成", System.Drawing.Color.Firebrick); return; }
                var dst = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                if (!File.Exists(dst)) written.Add(dst);
                File.Copy(src, dst, overwrite: true);
            }
            var nowLine = ProbeExeVersionLine(exe);
            if (nowLine.Length == 0)
            {
                RollbackSeppia(dir, backupDir, written);
                LogP($"换完起不来（--version 没答）：已从 {DisplayDataPath(backupDir)} 整套回滚");
                SetSeppiaInfo("新引擎起不来，已回滚", System.Drawing.Color.Firebrick);
                UiPost(() => Toast.Show(this, "新 Seppia 起不来，已回滚到旧的一套", Toast.Kind.Error));
                return;
            }
            var kept = DisplayDataPath(backupDir);
            LogP($"Seppia 已升级到 {newTag}（旧的一套在 {kept}；bin 与许可文件整套一起换，新版本自报 {nowLine}）");
            ClearSeppiaFailures();
            if (onSuccess is not null) finishHandedOff = true;   // 成功收尾交给删包框的 onDone
            UiPost(() =>
            {
                try
                {
                    SetSeppiaInfo("已升级到 " + newTag, System.Drawing.Color.Green);
                    ClearSeppiaOffer();
                    RefreshModels(SeppiaKey);
                    RefreshVersions();
                    Toast.Show(this, "Seppia 已升级到 " + newTag, Toast.Kind.Ok);
                }
                finally
                {
                    // 前置 UI 动作万一抛异常，收尾也不能被吞掉（否则 finishHandedOff 把 busy 永久卡住）
                    if (onSuccess is not null) onSuccess();   // 内置下载与手动安装都走统一收口问留不留安装包
                    else FinishSeppia();
                }
            });
        }
        catch (Exception ex)
        {
            LogP("升级 Seppia 出错: " + ex.Message + (backupDir.Length > 0
                ? "（旧的一套在 " + DisplayDataPath(backupDir) + "，要是起不来就手工拷回）" : ""));
            if (backupDir.Length > 0)
            {
                try { RollbackSeppia(dir, backupDir, written); } catch { /* 日志已交代备份落点 */ }
            }
            SetSeppiaInfo("升级出错", System.Drawing.Color.Firebrick);
        }
        finally
        {
            CleanupStagingDir(stage);
            if (!finishHandedOff) FinishSeppia();
        }
    }

    // ---------------- 引擎回退（设置页「引擎回退 · 恢复…」） ----------------

    internal void RestoreSeppiaExeFromBackup()
    {
        if (_seppiaUpdating) return;
        var snaps = ListSeppiaExeBackups();
        if (snaps.Count == 0)
        {
            LogP("还没有 Seppia 引擎备份（壳每次升级换 bin 之前才存一份），没什么可恢复。");
            Toast.Show(this, "还没有 Seppia 引擎备份", Toast.Kind.Info);
            return;
        }
        string? pick = snaps.Count == 1 ? snaps[0] : Dialogs.PickSnapshot(this, snaps, 0);
        if (pick is null) return;
        var s = _config.Current;
        var dir = (s.SeppiaDir ?? "").Trim();
        var exe = SeppiaExePath(s);
        var backupDir = Path.Combine(SeppiaExeBackupDir(), pick);
        if (dir.Length == 0 || exe.Length == 0 || !File.Exists(exe))
        {
            LogP("恢复没做：先找到现在的 seppia.exe 再说（" + dir + "）。");
            Toast.Show(this, "现在的 seppia.exe 不在，恢复取消", Toast.Kind.Warn);
            return;
        }
        if (!Directory.Exists(backupDir) || !File.Exists(Path.Combine(backupDir, "bin", "seppia.exe")))
        {
            LogP("恢复没做：那一份备份不完整（缺 bin\\seppia.exe）：" + pick);
            Toast.Show(this, "那一份备份不完整，恢复取消", Toast.Kind.Warn);
            return;
        }
        if (Dialogs.Confirm(this, "回退 Seppia 引擎",
                "会用这份备份覆盖现在的 bin 与许可文件：\n" + pick + "\n\n" +
                "覆盖前会先把现在这一套也备份一份（所以这一步退得回去）。服务在跑的话会先停掉。",
                null, yes: "覆盖", no: "取消", danger: true) != DialogResult.Yes) return;
        _seppiaUpdating = true;
        _seppiaCancelWanted = false;
        _seppiaMemo = "回退中…"; _seppiaMemoColor = System.Drawing.Color.DarkOrange;
        PokeUpdateUi();
        LogP($"$ 回退 Seppia 引擎到备份 {pick}");
        _ = Task.Run(() =>
        {
            string preBackup = "";
            var written = new List<string>();
            try
            {
                if (SeppiaRunning)
                {
                    LogP("回退前先停掉 Seppia 引擎。");
                    UiPost(StopSeppiaServer);
                }
                if (!WaitSeppiaProcessGone(TimeSpan.FromSeconds(30)))
                {
                    LogP("回退停在这里：Seppia 引擎停不下来，本机没动。");
                    SetSeppiaInfo("停不下来，没回退", System.Drawing.Color.Firebrick);
                    return;
                }
                preBackup = Path.Combine(SeppiaExeBackupDir(), DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                BackupSeppiaBin(dir, preBackup);
                TrimSeppiaExeBackups();
                RestoreSeppiaFiles(backupDir, dir, written);
                var nowLine = ProbeExeVersionLine(exe);
                if (nowLine.Length == 0)
                {
                    RollbackSeppia(dir, preBackup, written);
                    LogP($"回退后起不来（--version 没答）：已把刚备份的那一套换回去（{DisplayDataPath(preBackup)}）");
                    SetSeppiaInfo("回退后起不来，已还原", System.Drawing.Color.Firebrick);
                    UiPost(() => Toast.Show(this, "回退后起不来，已还原回回退前那一套", Toast.Kind.Error));
                    return;
                }
                LogP($"Seppia 已回退到 {pick}（新版本自报 {nowLine}；回退前那一套在 {DisplayDataPath(preBackup)}）");
                UiPost(() =>
                {
                    SetSeppiaInfo("已回退到 " + pick, System.Drawing.Color.Green);
                    Toast.Show(this, "Seppia 引擎已回退到 " + pick, Toast.Kind.Ok);
                    RefreshModels(SeppiaKey);
                    RefreshVersions();
                });
            }
            catch (Exception ex)
            {
                LogP("回退 Seppia 出错: " + ex.Message);
                if (preBackup.Length > 0)
                {
                    try { RollbackSeppia(dir, preBackup, written); } catch { /* 日志已交代 */ }
                }
                SetSeppiaInfo("回退出错", System.Drawing.Color.Firebrick);
            }
            finally { FinishSeppia(); }
        });
    }
}
