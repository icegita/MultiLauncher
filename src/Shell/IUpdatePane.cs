namespace MultiLauncher;

/// <summary>更新窗真正要的那一面（DEC-202 第 4 条链的解耦点）。
///
/// 背景：`UpdateForm` 以前直接持 `MainForm.ModuleView` —— 而 `ModuleView` 是**模块表的一行**
/// （40+ 个 required 成员、带模块开关 / 状态灯 / 卡1 格子 / 设置节）。「本程序」不是引擎后端，
/// 塞进模块表会把那一整套拖进来；所以把窗实际用到的这几个成员抽成接口，
/// `ModuleView` 显式实现（现有三条链零行为变化），新增的 <see cref="AppUpdateCard"/> 也实现它 ——
/// 「本程序」白得同一扇三行窗。
///
/// 成员清单 = 施工前逐处核过的 `_v.xxx` 调用点全集（DEC-202 §4.4 那 13 项 + `Key`）。
/// 加成员前先问：窗真的读它吗？模块表能不能不表态？</summary>
/// <summary>手动安装入口（Ready = 探到远端版本、可按摘要装本地包）；连败达到阈值时另带直链与校验值。</summary>
internal sealed record ManualDownloadInfo(string Url, long Size, string Sha256, string FileName, int Failures, bool Ready);

internal interface IUpdatePane
{
    /// <summary>窗口字典的键与日志里的身份（模块 = 模块键；本程序 = "app"）。</summary>
    string Key { get; }
    /// <summary>标题栏那句「更新 · &lt;它&gt;」。</summary>
    string DisplayName { get; }
    /// <summary>主段标题；null = 用 DisplayName（单段模块的既有口径）。</summary>
    string? PrimarySectionTitle { get; }
    /// <summary>第二、三行的数据源（有没有新版本 / 被跳过那一版 / 阶段与进度）。</summary>
    UpdateOffer Offer();
    /// <summary>第二行那句状态话与颜色（检查中 / 已是最新 / 检查失败）。</summary>
    (string Memo, Color Color) StatusMemo();
    /// <summary>这条链在不在忙（按钮置灰、进度条出面都认它）。</summary>
    bool UpdateBusy();
    /// <summary>这一进程里探到过没有（开窗即查的"不必再查"判据）。</summary>
    bool UpdateOfferSeen();
    /// <summary>「版本」那一行的当前值。</summary>
    string CurrentVersion();

    /// <summary>这一面的升级要不要问「同时更新引擎」（DEC-232）。只有 Strata 一条链管两样东西 ——
    /// 源码 + 引擎；llama.cpp / Ninfer 换的是整包二进制、本程序换的是自己的 exe，都没有第二个可选项。
    /// false = 更新窗第三行不出现那枚勾选（形状与 DEC-232 之前一字不差）。</summary>
    bool HasEngineOption { get; }

    /// <summary>那枚「同时更新引擎」勾选的值（写回 = 落 MultiLauncher.ini 的 [Current]）。
    /// 只在 <see cref="HasEngineOption"/> 为真的那一面有意义；其余的读写都是空操作。</summary>
    bool EngineSync { get; set; }

    void CheckUpdateNow();
    void ShowUpdateDetail();
    void StartUpgrade();
    void SkipOffer();
    void UnskipOffer();
    /// <summary>窗里那枚小 X（只有下载/解压那两档给取消，DEC-055）。</summary>
    void RequestCancelUpdate();

    /// <summary>手动安装入口信息（常驻；连败多次时另带直链与校验值）；默认 null = 这一面没有入口（目前只有 Seppia 给）。</summary>
    ManualDownloadInfo? ManualDownload() => null;
    /// <summary>从用户挑的本地包继续安装（复用该链后段的校验/备份/回滚）；默认空操作。</summary>
    void InstallFromLocalFile() { }

    /// <summary>第二行右端按钮在非 offer 状态下的文案覆写（默认 null = 照旧显示「检查更新」）。
    /// 目前只有 Ninfer 的 muse 在探到上游 Release 后给「打开发布页」手动兜底（点击走 ClickSecondaryAction）。</summary>
    string? SecondaryActionLabel() => null;

    /// <summary>第二行右端按钮显示为「SecondaryActionLabel 覆写文案」（非「检查更新」也非「查看更新内容」）时的点击动作；
    /// 默认回退 ShowUpdateDetail（保持 DEC-264 既有行为），Muse 覆写为打开浏览器发布页。</summary>
    void ClickSecondaryAction() => ShowUpdateDetail();
}
