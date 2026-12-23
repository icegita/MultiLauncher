namespace MultiLauncher;

/// <summary>设置页 Ninfer 某一槽更新源行尾「更新」的那一面（DEC-267）：与「本程序」的 <see cref="AppUpdateCard"/> 同思路，
/// 只实现 <see cref="IUpdatePane"/>，复用同一扇三行更新窗 <see cref="UpdateForm"/> —— 进度条、查看更新内容
/// （<c>Dialogs.UpdateDetailDialog</c>）、跳过/取消跳过、取消下载全都走原组件，不另造弹窗与计时器。
///
/// 与模块表里 Ninfer <see cref="MainForm.ModuleView"/> 的唯一差别：槽位写死在本行（qwen3.8 / muse / qwen4），
/// 不读主界面下拉 <c>NinferModel</c>。状态仍全部住在 MainForm 上，这里只做按槽取数与转发。</summary>
internal sealed class NinferSlotUpdatePane : IUpdatePane
{
    readonly MainForm _m;
    readonly string _slot;
    Func<string?>? _readUrl;

    internal NinferSlotUpdatePane(MainForm main, string slotEngine, Func<string?>? readUrl = null)
    {
        _m = main;
        _slot = NinferIni.NormalizeEngine(slotEngine);
        _readUrl = readUrl;
    }

    /// <summary>复用已开着的窗时换上最新一行的输入框取值器（旧设置窗关掉后旧 TextBox 已 Dispose）。</summary>
    internal Func<string?>? ReadUrl { get => _readUrl; set => _readUrl = value; }

    public string Key => "ninfer-slot:" + _slot;
    public string DisplayName => "Ninfer " + MainForm.NinferSlotDisplayName(_slot);
    public string? PrimarySectionTitle => "Ninfer · " + MainForm.NinferSlotDisplayName(_slot);

    public UpdateOffer Offer() => _m.NinferUpdateOfferForSettings(_slot);
    public (string Memo, Color Color) StatusMemo() => _m.NinferUpdateStatusForSettings();
    public bool UpdateBusy() => _m.NinferUiBusy;
    public bool UpdateOfferSeen() => _m.NinferOfferSeenForSlot(_slot);
    public string CurrentVersion() => _m.NinferSlotCurrentVersionText(_slot);

    // 三条 Ninfer 槽都只换各自引擎（单 exe / zip 整套 / 7z 整套），没有 Strata 那种「同时更新引擎」第二选项
    public bool HasEngineOption => false;
    public bool EngineSync { get => true; set { } }

    public void CheckUpdateNow()
    {
        // 检查前把该行输入框里的当前 URL 写进本槽键（纯函数按槽分键，不碰其它两槽）
        if (_readUrl?.Invoke() is { } url) _m.SaveNinferSlotUpdateUrl(_slot, url);
        _m.NinferCheckUpdate(_slot);
    }

    public void ShowUpdateDetail() => _m.ShowNinferUpdateDetail(_slot);
    public void StartUpgrade() => _m.NinferUpgrade(_slot);
    public void SkipOffer() => _m.NinferSkip();
    public void UnskipOffer() => _m.NinferUnskip();
    public void RequestCancelUpdate() => _m.RequestCancelNinferUpdate();
    public string? SecondaryActionLabel() => _m.NinferSecondaryActionLabelForSlot(_slot);
    public void ClickSecondaryAction() => _m.OpenNinferMuseReleasePage();   // 手动兜底：「打开发布页」开浏览器
}
