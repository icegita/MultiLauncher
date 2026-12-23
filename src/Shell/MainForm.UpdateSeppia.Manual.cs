namespace MultiLauncher;

// Seppia 内置下载连败后的手动下载兜底（2026-12-23）：同一版本连续下载/校验失败 N 次后，
// 更新窗常驻直链与校验值，用户自己下好 zip 再点「从本地包安装…」，按同一条校验/备份/覆盖/回滚链装进去。
public partial class MainForm
{
    /// <summary>同一版本内置下载/校验连续失败这么多次后给出手动下载兜底。</summary>
    internal const int SeppiaManualDownloadAfterFails = 3;

    int _seppiaFailCount;
    string _seppiaFailTag = "";

    /// <summary>同一 tag 连续失败次数（换 tag 重新从 1 计）。</summary>
    internal static int SeppiaFailCountAfter(int prev, string prevTag, string tag) =>
        tag.Length > 0 && string.Equals(prevTag, tag, StringComparison.OrdinalIgnoreCase) ? prev + 1 : 1;

    /// <summary>达到阈值且这一版与当前远端一致时，给出手动下载兜底信息；否则 null。</summary>
    internal static ManualDownloadInfo? SeppiaManualInfoFor(int failCount, string tag, string failTag,
        string url, long size, string sha, string assetName) =>
        failCount >= SeppiaManualDownloadAfterFails && tag.Length > 0 && url.Length > 0
        && string.Equals(failTag, tag, StringComparison.OrdinalIgnoreCase)
            ? new ManualDownloadInfo(url, size, sha, assetName, failCount)
            : null;

    internal ManualDownloadInfo? SeppiaManualDownloadInfo() =>
        SeppiaManualInfoFor(_seppiaFailCount, _seppiaRemoteTag, _seppiaFailTag,
            _seppiaRemoteUrl, _seppiaRemoteAssetSize, _seppiaRemoteSha256, _seppiaRemoteAssetName);

    internal void ClearSeppiaFailures() { _seppiaFailTag = ""; _seppiaFailCount = 0; }

    void NoteSeppiaDownloadFailure(string reason)
    {
        var tag = (_seppiaRemoteTag ?? "").Trim();
        if (tag.Length == 0) return;
        _seppiaFailCount = SeppiaFailCountAfter(_seppiaFailCount, _seppiaFailTag, tag);
        _seppiaFailTag = tag;
        LogP($"Seppia {tag} 内置下载第 {_seppiaFailCount} 次失败：{reason}" +
             (_seppiaFailCount >= SeppiaManualDownloadAfterFails
                 ? "；已连续失败 " + SeppiaManualDownloadAfterFails + " 次，更新窗给出手动下载直链与「从本地包安装…」" : ""));
        UiPost(PokeUpdateUi);
    }

    /// <summary>内置下载连败多次后的兜底：用户自己下好 zip，壳按同样的体积与 sha256 核对后走同一条备份/覆盖/回滚链。
    /// 校验不过只提示，绝不删用户挑的文件。</summary>
    internal void SeppiaInstallFromLocalFile()
    {
        if (_seppiaUpdating) return;
        var info = SeppiaManualDownloadInfo();
        if (info is null) return;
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
            try { ApplySeppiaZip(src, newTag); }
            finally { FinishSeppia(); }
        });
    }
}
