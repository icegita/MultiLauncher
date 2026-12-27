namespace MultiLauncher;

// Seppia 手动安装入口（2026-12-23）：更新窗第四块常驻「从本地包安装…」，不依赖失败次数；
// 同一版本内置下载/校验连败 N 次后，这一块额外贴出 GitHub 永久直链与校验值。
// 本地包按同一条体积/sha256 核对 + 备份/覆盖/回滚链装进去；装成功后问一句是否删除安装包，只有点「删除」才动它。
public partial class MainForm
{
    /// <summary>同一版本内置下载/校验连续失败这么多次后额外贴出直链与校验值。</summary>
    internal const int SeppiaManualDownloadAfterFails = 3;

    int _seppiaFailCount;
    string _seppiaFailTag = "";

    /// <summary>同一 tag 连续失败次数（换 tag 重新从 1 计）。</summary>
    internal static int SeppiaFailCountAfter(int prev, string prevTag, string tag) =>
        tag.Length > 0 && string.Equals(prevTag, tag, StringComparison.OrdinalIgnoreCase) ? prev + 1 : 1;

    /// <summary>连败达到阈值才额外贴直链与校验值。</summary>
    internal static bool SeppiaManualShowLink(int failCount) => failCount >= SeppiaManualDownloadAfterFails;

    /// <summary>未探到远端版本时 Ready=false（按钮置灰并提示先检查更新）；探到后 Ready=true。</summary>
    internal static ManualDownloadInfo? SeppiaManualInfoFor(int failCount, string tag,
        string url, long size, string sha, string assetName) =>
        tag.Length == 0
            ? new ManualDownloadInfo("", 0, "", "", failCount, false)
            : new ManualDownloadInfo(url, size, sha, assetName, failCount, url.Length > 0);

    internal ManualDownloadInfo? SeppiaManualDownloadInfo() =>
        SeppiaManualInfoFor(
            string.Equals(_seppiaFailTag, _seppiaRemoteTag, StringComparison.OrdinalIgnoreCase) ? _seppiaFailCount : 0,
            _seppiaRemoteTag, _seppiaRemoteUrl, _seppiaRemoteAssetSize, _seppiaRemoteSha256, _seppiaRemoteAssetName);

    internal void ClearSeppiaFailures() { _seppiaFailTag = ""; _seppiaFailCount = 0; }

    void NoteSeppiaDownloadFailure(string reason)
    {
        var tag = (_seppiaRemoteTag ?? "").Trim();
        if (tag.Length == 0) return;
        _seppiaFailCount = SeppiaFailCountAfter(_seppiaFailCount, _seppiaFailTag, tag);
        _seppiaFailTag = tag;
        LogP($"Seppia {tag} 内置下载第 {_seppiaFailCount} 次失败：{reason}" +
             (_seppiaFailCount >= SeppiaManualDownloadAfterFails
                 ? "；已连续失败 " + SeppiaManualDownloadAfterFails + " 次，更新窗贴出手动下载直链与校验值" : ""));
        UiPost(PokeUpdateUi);
    }

    /// <summary>内置下载连败多次后的兜底：用户自己下好 zip，壳按同样的体积与 sha256 核对后走同一条备份/覆盖/回滚链。
    /// 校验不过或升级失败绝不删用户挑的文件；装成功后问一句是否删除安装包，只有点「删除」才动它。</summary>
    internal void SeppiaInstallFromLocalFile()
    {
        if (_seppiaUpdating) return;
        var info = SeppiaManualDownloadInfo();
        if (info is null || !info.Ready) return;
        using var ofd = new OpenFileDialog
        {
            Title = "选择已下载的 Seppia 更新包",
            Filter = "zip 更新包 (*.zip)|*.zip",
            FileName = info.FileName ?? "",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        var src = ofd.FileName;
        if (!File.Exists(src)) return;
        long size = new FileInfo(src).Length;
        if (info.Size > 0 && size != info.Size)
        {
            LogP($"本地包校验没过：体积不符（探到 {info.Size} 字节，实际 {size} 字节）：{src}");
            Toast.Show(this, $"这个包体积不对（预期 {info.Size} 字节，实际 {size} 字节），没升级", Toast.Kind.Error);
            return;
        }
        if (info.Sha256.Length > 0)
        {
            var hex = Net.Sha256File(src);
            if (!Net.DigestMatches(info.Sha256, hex))
            {
                LogP("本地包校验没过：sha256 不符（探到 " + info.Sha256 + "，实际 " + hex + "）：" + src);
                Toast.Show(this, "这个包 sha256 不对，没升级", Toast.Kind.Error);
                return;
            }
        }
        var newTag = _seppiaRemoteTag;
        _seppiaUpdating = true;
        _seppiaCancelWanted = false;
        _seppiaMemo = "安装本地包…"; _seppiaMemoColor = System.Drawing.Color.DarkOrange;
        PokeUpdateUi();
        LogP($"$ 从本地包安装 Seppia → {newTag}（{src}；体积与 sha256 已核对；旧的一套先备份）");
        _ = Task.Run(() =>
        {
            // 收尾统一由 ApplySeppiaZip 负责（成功交给删包框的 onDone，失败/异常走它自己的 finally）
            try { ApplySeppiaZip(src, newTag, () => OfferDeleteUpdatePackages("Seppia 已升级到 " + newTag, LogP, new[] { src }, FinishSeppia)); }
            catch { FinishSeppia(); }
        });
    }
}
