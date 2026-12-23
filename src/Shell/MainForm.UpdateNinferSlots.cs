using System.Diagnostics;

namespace MultiLauncher;

// DEC-264 / DEC-268：Ninfer 三槽各自独立的更新源与更新策略。
//   · qwen3.8（旧环，缺省）→ ring-exe：单 exe 自动更新链（NinferUpdateUrl，只换 exe 不动 DLL）。
//   · qwen4 → qwen4-zip：zip 整套升级链（NinferMainUpdateUrl 作存储键，目录锁死 NinferDirQwen，白名单换 exe+运行库、整套备份可回滚）。
//   · muse → muse-release（路由常量沿用）：7z 整套自动升级链（NinferMuseUpdateUrl，默认 iamwavecut/ninfer-all；
//     DEC-268 起自动下分卷 + 7z 解压 + 白名单覆盖 + 整套备份回滚，见 MainForm.UpdateNinferMuse.cs），
//     手动兜底「打开发布页」保留（无报价时更新窗第二行右端按钮，详情弹窗说明里附发布页 URL）。
public partial class MainForm
{
    internal const string RouteRingExe = "ring-exe";
    internal const string RouteMuseRelease = "muse-release";
    internal const string RouteQwen4Zip = "qwen4-zip";

    /// <summary>按段级 engine（含旧写别名归一）取更新路由；无法识别的 engine 返回空串 = 不给升级。</summary>
    internal static string NinferUpdateRouteFor(string? engine) => NinferIni.NormalizeEngine(engine) switch
    {
        NinferIni.EngineMuse => RouteMuseRelease,
        NinferIni.EngineQwen4 => RouteQwen4Zip,
        NinferIni.EngineQwen38 => RouteRingExe,
        _ => "",
    };

    /// <summary>更新窗第二行右端按钮文案覆写（null = 照旧显示「检查更新」）。只在 muse 槽已探到发布页链接时给「打开发布页」。</summary>
    internal static string? NinferMuseSecondaryLabel(string? engine, string? releasePageUrl, string? releaseSource, string? currentSource)
    {
        if (NinferUpdateRouteFor(engine) == RouteMuseRelease
            && (releasePageUrl ?? "").Trim().Length > 0
            && string.Equals((releaseSource ?? "").Trim(), (currentSource ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            return "打开发布页";
        return null;
    }

    internal string? NinferSecondaryActionLabelForSettings() => NinferSecondaryActionLabelForSlot(NinferEngineOfCurrentSelection());

    internal string? NinferSecondaryActionLabelForSlot(string slotEngine) =>
        NinferMuseSecondaryLabel(NinferIni.NormalizeEngine(slotEngine), _museReleasePageUrl, _museReleaseSource, _config.Current.NinferMuseUpdateUrl);

    internal bool NinferOfferSeenForSettings() => NinferOfferSeenForSlot(NinferEngineOfCurrentSelection());

    internal bool NinferOfferSeenForSlot(string slotEngine)
    {
        var slot = NinferIni.NormalizeEngine(slotEngine);
        return _ninferRemoteTag.Length > 0
            && string.Equals(_ninferRemoteEngine, slot, StringComparison.OrdinalIgnoreCase);
    }

    // —— Muse 会话态字段在 MainForm.UpdateNinferMuse.cs（_museReleasePageUrl / _museReleaseSource / _museRemoteVolumes）——

    /// <summary>手动兜底：浏览器打开最近一次查到的 Muse 发布页（测试态绝不拉起浏览器）。</summary>
    internal void OpenNinferMuseReleasePage()
    {
        var url = _museReleasePageUrl.Trim();
        if (url.Length == 0) { LogN("还没有 Muse 的发布页链接，请先点「检查更新」。"); return; }
        LogN("$ 打开发布页（muse 槽手动更新）: " + url);
        if (VersionProbeDisabledForTest) return;   // 测试态绝不拉起浏览器
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex)
        {
            LogN("打开发布页失败（复制到浏览器打开即可）：" + ex.Message);
            Toast.Show(this, "打不开浏览器，链接见日志：\n" + url, Toast.Kind.Warn);
        }
    }

    // ---------------- DEC-265：设置页更新源行尾「更新」按钮（写死各自槽，绝不看主界面下拉模型） ----------------

    internal static string NinferCleanVersionSummary(string? raw) =>
        (raw ?? "").Trim().Replace("· 点「更新…」查一次", "").Trim();

    internal static string NinferFormatSlotSub(string? currentVersion, string? suffix)
    {
        var v = NinferCleanVersionSummary(currentVersion);
        var s = (suffix ?? "").Trim();
        return "当前版本：" + (v.Length > 0 ? v : "未读取") + (s.Length > 0 ? "｜" + s : "");
    }

    internal string NinferSlotCurrentVersionText(string slotEngine) =>
        NinferCleanVersionSummary(NinferVersionForSettings(NinferIni.NormalizeEngine(slotEngine)));

    internal string NinferSlotInitialSubText(string slotEngine) =>
        NinferFormatSlotSub(NinferSlotCurrentVersionText(slotEngine), "");

    /// <summary>纯函数：把指定槽的更新源键设为给定 URL（返回 false = 槽名不合法）。自检可直调。</summary>
    internal static bool NinferSetSlotUpdateUrl(Settings s, string slotEngine, string url)
    {
        switch (NinferIni.NormalizeEngine(slotEngine))
        {
            case NinferIni.EngineQwen38: s.NinferUpdateUrl = url; return true;
            case NinferIni.EngineMuse: s.NinferMuseUpdateUrl = url; return true;
            case NinferIni.EngineQwen4: s.NinferMainUpdateUrl = url; return true;
            default: return false;
        }
    }

    internal static string NinferSlotDisplayName(string slotEngine) => NinferIni.NormalizeEngine(slotEngine) switch
    {
        NinferIni.EngineMuse => "Muse",
        NinferIni.EngineQwen4 => "Qwen4",
        _ => "Qwen3.8",
    };

    /// <summary>把该行框里当前 URL 写入本槽更新源键并落盘（自检/界面共用；不碰其它两槽键）。</summary>
    internal void SaveNinferSlotUpdateUrl(string slotEngine, string url)
    {
        if (NinferSetSlotUpdateUrl(_config.Current, NinferIni.NormalizeEngine(slotEngine), (url ?? "").Trim()))
            SaveConfig(commitParams: false);
    }

    // DEC-267：设置页行尾「更新」不再自造计时器轮询 + Confirm/Message 流程，
    // 统一开三行更新窗（入口见 MainForm.UpdateWindow.cs 的 OpenNinferSlotUpdateWindow，取数面 = NinferSlotUpdatePane）。

}
