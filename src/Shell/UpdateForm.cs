namespace MultiLauncher;

// 更新窗（DEC-058：用户批复「不同模块分开，各自弹」）：一个模块一个窗，托盘点「检查更新」或设置页点「更新…」都开它，
// 开窗即自动开查——治的是"主窗藏着时点检查更新完全没反馈"（结果以前只进日志与设置窗那行，窗没开就等于没落点）。
//
// 摆位口径（用户逐轮拍定，别再自行调整）：
//   · 三行各带分隔线；状态文字左边缘落在**值列**上，与上方「当前版本」同列；
//   · 按钮恒在最右侧，**每行一枚**，只换字不换位：
//       第一行（版本）末尾 = 跳过 / 取消跳过；
//       第二行（检查更新）末尾 = 查看更新内容（有新版本时）/ 检查更新（没有时）；
//       第三行末尾 = 更新。
//   · 进度条、小 X、阶段名**只在第三行**，不再跑到第二行去（同一个控件只有一个家）。
//   · 说明性文字一律不写（红框 2 那段按用户要求删了，README 里有）。
//
// 关窗不停流程：升级在半路时关掉窗，流程继续跑（进度与结果仍写日志），托盘那条读「升级中…」并置灰。
//
// 2026-12-16（DEC-244）：Ninfer 的 WSL 后端移除，那扇 WSL 小窗与其 side 参数一并删掉 ——
// 三个模块现在都走同一扇三行窗，形状与 Strata / llama 一字不差。
internal sealed class UpdateForm : Form
{
    readonly MainForm _main;
    // DEC-202：以前这里钉死 `MainForm.ModuleView`（模块表那一行）。「本程序」是第 4 条链、不在模块表里，
    // 所以放宽成 IUpdatePane（窗真正用到的那几项）。ModuleView 显式实现它 → 现有三条链一字不变。
    readonly IUpdatePane _v;
    readonly Label _grp, _verTitle, _ver, _actTitle, _status, _phase;
    readonly FlatButton _btnSkip, _btnDetail, _btnUpgrade, _btnClose;
    // 内置下载连续失败多次后的手动下载兜底（只在 _v.ManualDownload() 非 null 时出面；前三行摆位一字不动）
    readonly Panel _manual;
    readonly Label _manualTitle, _manualSize, _manualHint;
    readonly TextBox _manualUrl, _manualSha;
    readonly FlatButton _btnLocal;
    readonly ThinProgress _bar;
    readonly TinyX _x;
    /// <summary>DEC-232：第三行那枚「同时更新引擎」（只有 Strata 那面会给 <c>HasEngineOption = true</c>）。
    /// 以前引擎同步是升级里必做的一步、没有第二枚控件；现在它是一枚勾选 —— 摆位见 LayoutRows。</summary>
    readonly CheckItem _chkEngine;
    bool _engineOptShown;               // 意图位（窗没显示时 Control.Visible 恒 false，自检读它）
    bool _settingEngineChk;             // 程序化推值时不写回（免得自己触发自己）
    readonly Panel _row1, _row2, _row3;
    readonly HairLine _h1, _h2, _h3;   // 行间一条、行间一条、页脚前一条（与设置窗/弹窗同一口径）
    // 2026-12-16：WSL 那一行的控件随 WSL 小窗一起删除。
    // 意图值：窗没显示时 Control.Visible 恒 false（这个坑本项目一天踩过三次），自检与出图一律读这四个
    bool _skipShown, _detailShown, _upgradeShown, _barShown, _xShown, _manualShown, _manualLinkShown;
    Action? _refresh;                   // 挂进 MainForm 的刷新广播（关窗时摘掉）

    const int PadX = 18, LabelW = 92, RowH = 44, Gap = 10;

    // 旧签名保留（DEC-202）：现有三条链与自检那一批 `new UpdateForm(main, "strata")` 全走它，行为一字不变。
    // 键照模块表认（View(key) 认不出的键当场抛，不会"不认识的一律走 Strata 那条链"）。
    public UpdateForm(MainForm main, string key) : this(main, main.View(key)) { }

    /// <summary>DEC-202：任何实现 <see cref="IUpdatePane"/> 的那一面都能开这扇窗（「本程序」= <see cref="AppUpdateCard"/>）。</summary>
    public UpdateForm(MainForm main, IUpdatePane pane)
    {
        _main = main;
        _v = pane;
        Text = "更新 · " + _v.DisplayName;
        BackColor = UiTheme.Window;
        ForeColor = UiTheme.Text;
        Font = new Font("Microsoft YaHei UI", 9f);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false;
        ShowInTaskbar = false;
        // 位置跟其他窗同一口径：弹窗族与设置窗都是 CenterParent（在父窗内部居中），不自己独树一帜。
        // 从托盘开（主窗藏着）时由 OpenUpdateWindow 按设置窗那条既有办法改 CenterScreen。
        StartPosition = FormStartPosition.CenterParent;
        // 标题栏统一走弹窗族那一串（DEC-058 首版漏了 Apply，拍出来是系统浅色标题栏；
        // DEC-063 起这一档 = 与设置窗同一口径：只开系统暗色、不上自定义色）
        CreateControl();
        UiTheme.CaptureDpi(Handle);
        UiDark.ApplyDialog(this);
        ClientSize = new Size(UiTheme.S(this, 560), UiTheme.S(this, 232));

        _grp = MkLabel(_v.PrimarySectionTitle ?? _v.DisplayName, 9.5f, UiTheme.Brand, bold: true);
        _row1 = MkRow(); _row2 = MkRow(); _row3 = MkRow();
        _h1 = new HairLine { Backdrop = UiTheme.Window, Height = 1 };
        _h2 = new HairLine { Backdrop = UiTheme.Window, Height = 1 };
        _h3 = new HairLine { Backdrop = UiTheme.Window, Height = 1 };

        _verTitle = MkLabel("版本", 9.5f, UiTheme.Text);
        _ver = MkLabel("", 9f, UiTheme.TextMuted);
        _btnSkip = Secondary("跳过");

        _actTitle = MkLabel("检查更新", 9.5f, UiTheme.Text);
        _status = MkLabel("", 9f, UiTheme.TextMuted);
        _btnDetail = Secondary("检查更新");

        _bar = new ThinProgress { BackColor = UiTheme.Window, Visible = false };
        _x = new TinyX { Backdrop = UiTheme.Window, Size = new Size(UiTheme.S(this, 20), UiTheme.S(this, 20)), Visible = false };
        _phase = MkLabel("", 8.5f, UiTheme.TextMuted);
        // DEC-232：勾选与「更新」同一行、紧贴它的左边（那一行的右侧原本只有一枚按钮）。
        // 用仓库自绘的 CheckItem（原生 CheckBox 在深色窗里是一块白底，DEC-127 已经为此重画过这一族）。
        _chkEngine = new CheckItem { Caption = "同时更新引擎", Backdrop = UiTheme.Window, Visible = false };
        _btnUpgrade = new FlatButton
        {
            Text = "更新", Backdrop = UiTheme.Window, FillColor = UiTheme.Brand,
            HoverColor = UiTheme.BrandHover, TextColor = UiTheme.BrandOn,
            Font = new Font("Microsoft YaHei UI", 9f), Height = UiTheme.S(this, 30),
        };
        _btnClose = Secondary("关闭");
        _btnClose.Click += (_, _) => Close();

        _manual = new Panel { BackColor = UiTheme.Window, Visible = false };
        _manualTitle = MkLabel("", 9.5f, UiTheme.Brand, bold: true);
        _manualUrl = MkRoBox();
        _manualSize = MkLabel("", 8.5f, UiTheme.TextMuted);
        _manualSha = MkRoBox();
        _manualHint = MkLabel("", 8.5f, UiTheme.TextMuted);
        _btnLocal = Secondary("从本地包安装…");
        _btnLocal.Click += (_, _) => _v.InstallFromLocalFile();
        _manual.Controls.AddRange(new Control[] { _manualTitle, _manualUrl, _manualSize, _manualSha, _manualHint, _btnLocal });

        _row1.Controls.AddRange(new Control[] { _verTitle, _ver, _btnSkip });
        _row2.Controls.AddRange(new Control[] { _actTitle, _status, _btnDetail });
        _row3.Controls.AddRange(new Control[] { _bar, _x, _phase, _chkEngine, _btnUpgrade });
        Controls.AddRange(new Control[] { _grp, _row1, _h1, _row2, _h2, _row3, _h3, _manual, _btnClose });

        // 语义全部沿用设置页那三枚（同一批 MainForm 出口，不另写一套流程）
        _btnSkip.Click += (_, _) => { if (_btnSkip.Text == "跳过") Skip(); else Unskip(); };
        _btnDetail.Click += (_, _) =>
        {
            var t = _btnDetail.Text;
            if (t == "检查更新") Check();
            else if (t == "查看更新内容") Detail();
            else _v.ClickSecondaryAction();   // DEC-268：SecondaryActionLabel 覆写档（如 Muse「打开发布页」）
        };
        _btnUpgrade.Click += (_, _) => Upgrade();
        // DEC-232：勾一下就落盘（值住 MultiLauncher.ini 的 SyncEngineOnUpgrade）—— 升级时读它决定要不要同步引擎。
        // 程序化推值（RefreshUi 把磁盘上的值推回来）不写回：那条路上只是把界面与设置对齐，不该再落一次盘。
        _chkEngine.CheckedChanged += (_, _) => { if (!_settingEngineChk) _v.EngineSync = _chkEngine.Checked; };
        _x.Click += (_, _) => { _x.Enabled = false; _v.RequestCancelUpdate(); };

        Layout += (_, _) => LayoutRows();
        _refresh = RefreshUi;
        _main.AddUpdateUiRefresh(_refresh);
        FormClosed += (_, _) => { if (_refresh is not null) _main.RemoveUpdateUiRefresh(_refresh); };
        RefreshUi();
    }

    // ---------------- 行工厂 ----------------

    static Label MkLabel(string text, float pt, Color color, bool bold = false) => new()
    {
        Text = text, ForeColor = color, AutoSize = true, BackColor = UiTheme.Window,
        Font = new Font("Microsoft YaHei UI", pt, bold ? FontStyle.Bold : FontStyle.Regular),
    };

    Panel MkRow() => new() { BackColor = UiTheme.Window };

    TextBox MkRoBox() => new()
    {
        ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = UiTheme.Window,
        ForeColor = UiTheme.Text, Font = new Font("Microsoft YaHei UI", 8.5f),
        AutoSize = false, WordWrap = false, TabStop = false,
    };

    FlatButton Secondary(string text) => new()
    {
        Text = text, Backdrop = UiTheme.Window, FillColor = UiTheme.Input,
        HoverColor = Color.FromArgb(0x33, 0x33, 0x33), TextColor = UiTheme.Text,
        BorderColor = UiTheme.Border, Font = new Font("Microsoft YaHei UI", 9f),
        Height = UiTheme.S(this, 30),
    };

    int W(string text) => TextRenderer.MeasureText(text, _btnSkip.Font, new Size(int.MaxValue, int.MaxValue),
        TextFormatFlags.NoPadding).Width + UiTheme.S(this, 22);

    void LayoutRows()
    {
        int pad = UiTheme.S(this, PadX), lw = UiTheme.S(this, LabelW), gap = UiTheme.S(this, Gap);
        int rh = UiTheme.S(this, RowH), right = ClientSize.Width - pad;

        // DEC-061：按钮宽度要在**定位之前**定好。以前放在末尾，「跳过」→「取消跳过」、「检查更新」→「查看更新内容」
        // 这种变宽的字，第一次摆位用的是旧宽度 → 右端超出内缩边距，要等下一次广播重排才自愈（状态文字的最大宽同理）。
        foreach (var b in new[] { _btnSkip, _btnDetail, _btnUpgrade, _btnLocal, _btnClose }) b.Width = W(b.Text);

        _grp.Location = new Point(pad, UiTheme.S(this, 13));
        void PlaceRow(Panel row, int y, bool visible)
        {
            row.SetBounds(0, y, ClientSize.Width, rh);
            row.Visible = visible;
        }
        int y1 = _grp.Bottom + UiTheme.S(this, 6);
        PlaceRow(_row1, y1, true);
        _h1.SetBounds(pad, _row1.Bottom, ClientSize.Width - pad * 2, 1);
        PlaceRow(_row2, _h1.Bottom + UiTheme.S(this, 10), true);
        _h2.SetBounds(pad, _row2.Bottom, ClientSize.Width - pad * 2, 1);
        // 第三行收起时它上面那条分隔线也要收起，否则"检查更新"下面凭空多一道线 + 一段空白
        _h2.Visible = _row3.Visible;
        PlaceRow(_row3, _h2.Bottom + UiTheme.S(this, 10), _row3.Visible);

        // 第一行：值落在值列，按钮靠最右
        CenterV(_verTitle, _row1);
        _ver.MaximumSize = new Size(Math.Max(UiTheme.S(this, 120), right - (_verTitle.Left + lw) - W(_btnSkip.Text) - gap * 2), 0);
        _ver.Location = new Point(_verTitle.Left + lw, _verTitle.Top);
        _btnSkip.SetBounds(right - _btnSkip.Width, (_row1.Height - _btnSkip.Height) / 2, _btnSkip.Width, _btnSkip.Height);

        // 第二行：状态文字与上方当前版本**同列**，按钮靠最右
        CenterV(_actTitle, _row2);
        int stRight = right - (_detailShown ? _btnDetail.Width : 0) - gap;
        _status.MaximumSize = new Size(Math.Max(UiTheme.S(this, 100), stRight - (_verTitle.Left + lw)), 0);
        _status.Location = new Point(_verTitle.Left + lw, _actTitle.Top);
        _btnDetail.SetBounds(right - _btnDetail.Width, (_row2.Height - _btnDetail.Height) / 2, _btnDetail.Width, _btnDetail.Height);

        // 第三行：进度条 + 小 X + 阶段名靠左（同值列），更新按钮靠最右
        int bx = _verTitle.Left + lw;
        _bar.SetBounds(bx, _row3.Height / 2 - UiTheme.S(this, 3), UiTheme.S(this, 150), UiTheme.S(this, 6));
        _x.SetBounds(_bar.Right + UiTheme.S(this, 2), _row3.Height / 2 - UiTheme.S(this, 10), UiTheme.S(this, 20), UiTheme.S(this, 20));
        _phase.Location = new Point(_xShown ? _x.Right + UiTheme.S(this, 4) : _bar.Right + UiTheme.S(this, 10),
            (_row3.Height - _phase.Height) / 2);
        _btnUpgrade.SetBounds(right - _btnUpgrade.Width, (_row3.Height - _btnUpgrade.Height) / 2, _btnUpgrade.Width, _btnUpgrade.Height);
        // DEC-232：勾选紧贴「更新」左边；阶段名不许骑到它身上（MaximumSize 按勾选左缘收）
        int chkLeft = _engineOptShown ? _btnUpgrade.Left - gap - _chkEngine.Width : _btnUpgrade.Left;
        if (_engineOptShown)
            _chkEngine.SetBounds(chkLeft, (_row3.Height - _chkEngine.Height) / 2, _chkEngine.Width, _chkEngine.Height);
        _phase.MaximumSize = new Size(Math.Max(UiTheme.S(this, 60), chkLeft - UiTheme.S(this, 8) - _phase.Left), 0);

        // 第三行收起时（没查过 / 已是最新），页脚那条线要跟到第二行下面，别留一段空白
        // 第三行收起时不再画页脚那条线——第二行下面那条已经够了，画两条会挤成一道双线
        int footTop = _row3.Visible ? _row3.Bottom : _row2.Bottom + UiTheme.S(this, 10);
        // 三模块同一扇窗、没有第二段 —— 页脚直接跟第三行走。
        _h3.Visible = _row3.Visible || _manualShown;
        _h3.SetBounds(pad, footTop + UiTheme.S(this, 10), ClientSize.Width - pad * 2, 1);
        int nextY = _h3.Bottom + UiTheme.S(this, 10);
        int fullW = ClientSize.Width - pad * 2;
        _manual.Visible = _manualShown;
        if (_manualShown)
        {
            _manual.SetBounds(0, nextY, ClientSize.Width, UiTheme.S(this, _manualLinkShown ? 148 : 86));
            _manualTitle.SetBounds(pad, UiTheme.S(this, 4), fullW, UiTheme.S(this, 20));
            _manualUrl.Visible = _manualLinkShown;
            _manualSize.Visible = _manualLinkShown;
            _manualSha.Visible = _manualLinkShown && _manualSha.Text.Length > 0;
            _manualUrl.SetBounds(pad, _manualTitle.Bottom, fullW, UiTheme.S(this, 22));
            _manualSize.SetBounds(pad, _manualUrl.Bottom + UiTheme.S(this, 2), fullW, UiTheme.S(this, 18));
            _manualSha.SetBounds(pad, _manualSize.Bottom, fullW, UiTheme.S(this, 22));
            int hintTop = _manualLinkShown
                ? (_manualSha.Visible ? _manualSha.Bottom : _manualSize.Bottom) + UiTheme.S(this, 2)
                : _manualTitle.Bottom + UiTheme.S(this, 4);
            _manualHint.SetBounds(pad, hintTop, fullW, UiTheme.S(this, 18));
            _btnLocal.SetBounds(right - _btnLocal.Width, _manualHint.Bottom + UiTheme.S(this, 4), _btnLocal.Width, _btnLocal.Height);
            nextY = _manual.Bottom + UiTheme.S(this, 10);
        }
        _btnClose.SetBounds(right - _btnClose.Width, nextY, _btnClose.Width, _btnClose.Height);
        ClientSize = new Size(ClientSize.Width, Math.Max(UiTheme.S(this, 180), _btnClose.Bottom + UiTheme.S(this, 14)));
    }

    void CenterV(Label l, Panel row) => l.Location = new Point(UiTheme.S(this, PadX), (row.Height - l.Height) / 2);

    // ---------------- 刷新（MainForm 各环节广播过来） ----------------

    internal void RefreshUi()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(new Action(RefreshUi)); } catch { } return; }
        var offer = _v.Offer();
        var (memo, memoColor) = _v.StatusMemo();
        bool busy = _v.UpdateBusy();                    // 两条链互斥共用一个忙态：按钮置灰认它（DEC-106）

        bool ownBusy = busy;
        _ver.Text = _v.CurrentVersion();
        if (offer.Show)
        {
            // 有新版本（或被跳过那一版）：三行都在，第一枚读「跳过 / 取消跳过」，第二枚换成「查看更新内容」
            _btnSkip.Text = offer.SkipLabel; _skipShown = true;
            _btnDetail.Text = "查看更新内容"; _detailShown = true;
            _status.Text = ownBusy ? "升级到 " + offer.Version
                : (offer.SkipLabel == "跳过" ? "发现新版本 " + offer.Version : offer.Version + "（你跳过一次）");
            _status.ForeColor = UiTheme.Brand;
            _upgradeShown = true;
        }
        else
        {
            // 没查过 / 已是最新 / 失败：只有前两行，第二枚回到「检查更新」
            _skipShown = false;
            // DEC-264 / DEC-268：无报价时可经 SecondaryActionLabel 给手动兜底文案（如 Muse 的「打开发布页」）；默认 null 时照旧「检查更新」。
            _btnDetail.Text = (!busy && _v.SecondaryActionLabel() is { Length: > 0 } altDetail) ? altDetail : "检查更新"; _detailShown = true;
            _status.Text = memo; _status.ForeColor = memoColor;
            // 检查中还没有 offer，但第三行要出来放那条来回扫的进度条（进度条只有这一个家）
            _upgradeShown = false;
        }

        // 进度条与小 X 只认第三行；**只在本链自己在忙时**出面（DEC-107：另一条链忙 = 这里一个字都不多写）
        bool showBar = ownBusy;
        _barShown = showBar; _xShown = showBar && offer.CanCancel;
        _bar.Fraction = offer.Show ? offer.Fraction : -1;
        _x.Enabled = showBar && offer.CanCancel;
        _phase.Text = showBar && offer.Phase.Length > 0
            ? (offer.Fraction >= 0 ? offer.Phase + " " + (int)(offer.Fraction * 100) + "%" : offer.Phase)
            : (ownBusy && !offer.Show ? "正在查询最新发布…" : "");
        _phase.Visible = _phase.Text.Length > 0;
        // 显隐只在真正 Show 过之后按意图值落一次（LayoutRows 也读同一批意图值）
        _btnSkip.Visible = _skipShown; _btnDetail.Visible = _detailShown;
        _btnUpgrade.Visible = _upgradeShown; _bar.Visible = _barShown; _x.Visible = _xShown;
        // DEC-232：勾选只在 Strata 那面出面；**忙时整枚收起**（不是灰掉）—— CheckItem 的禁用态把勾画成 Border 色，
        // 深底上看着就是"没勾"，而这一趟到底同步不同步引擎由第三行那行阶段名自己说（"同步官方预编译引擎"只在同步时出现）。
        _engineOptShown = _v.HasEngineOption && !busy;
        if (_v.HasEngineOption && _chkEngine.Checked != _v.EngineSync)
        {
            _settingEngineChk = true; _chkEngine.Checked = _v.EngineSync; _settingEngineChk = false;
        }
        _chkEngine.Visible = _engineOptShown;
        _row3.Visible = _upgradeShown || _barShown;

        // 手动安装入口常驻第四块；同一版本连败 N 次才额外贴出直链与校验值
        var manual = _v.ManualDownload();
        _manualShown = manual is not null;
        _manualLinkShown = _manualShown && manual!.Ready && manual.Failures >= MainForm.SeppiaManualDownloadAfterFails;
        if (manual is not null)
        {
            _manualTitle.Text = _manualLinkShown ? $"内置下载连续失败 {manual.Failures} 次 · 手动下载" : "手动安装";
            _manualUrl.Text = _manualLinkShown ? manual.Url : "";
            _manualSize.Text = _manualLinkShown
                ? (manual.Size > 0
                    ? $"预期体积 {manual.Size:N0} 字节" + (manual.Sha256.Length > 0 ? " ｜ sha256 见下方" : "（上游未给摘要）")
                    : "手动下载后按 sha256 校验")
                : "";
            _manualSha.Text = _manualLinkShown ? manual.Sha256 : "";
            _manualHint.Text = !manual.Ready
                ? "先点「检查更新」核对远端摘要，再选本地更新包"
                : _manualLinkShown
                    ? "下好 " + manual.FileName + " 后点「从本地包安装…」，不用自己解压"
                    : "已有 " + manual.FileName + "？点「从本地包安装…」，按远端摘要核对后安装，不用自己解压";
        }
        _btnLocal.Visible = _manualShown;
        _btnLocal.Enabled = _manualShown && manual!.Ready && !busy;

        // 忙态：三枚原地灰置（摆位不变），只留「关闭」——两条链互斥，任一条忙都不能点出第二条
        _btnSkip.Enabled = _btnDetail.Enabled = _btnUpgrade.Enabled = !busy;
        _btnDetail.Enabled = !busy;
        PerformLayout();
    }

    // ---------------- 动作：全部转给模块表那一行（每一行再转回 MainForm 现成出口） ----------------

    void Check() => _v.CheckUpdateNow();
    void Detail() => _v.ShowUpdateDetail();
    void Upgrade() => _v.StartUpgrade();
    void Skip() => _v.SkipOffer();
    void Unskip() => _v.UnskipOffer();

    // 出图/自检用：当前三枚按钮的字与显隐（不读 Control.Visible——窗没显示时父链会把它压成 false）
    internal void SetCancelHoverForTest(bool on) { _x.HoverForTest = on; _x.Invalidate(); }
    internal FormStartPosition StartPositionForTest => StartPosition;
    internal bool ButtonsEnabledForTest() => _btnSkip.Enabled && _btnDetail.Enabled && _btnUpgrade.Enabled;
    internal string VersionTextForTest() => _ver.Text;
    /// <summary>主段那行标题（自检/出图用）。</summary>
    internal string PrimaryTitleForTest => _grp.Text;
    // DEC-061 自检用：四枚按钮的右边缘都要落在内缩边距之内（换字后不许超出；以前宽度在摆位之后才改，
    // 「跳过」→「取消跳过」这种变宽的那一帧会顶出右边距）
    internal bool ButtonsFitForTest()
    {
        int right = ClientSize.Width - UiTheme.S(this, PadX);
        foreach (var b in new Control?[] { _btnSkip, _btnDetail, _btnUpgrade, _btnClose })
            if (b is not null && b.Right > right) return false;
        if (_manualShown && _btnLocal.Right > right) return false;
        return true;
    }
    /// <summary>自检/出图用：手动下载兜底块的内容（窗没显示时读意图值，不读 Control.Visible）。</summary>
    internal string ManualPanelTextForTest() => _manualShown
        ? (_manualLinkShown ? "link|" : "plain|") + _manualTitle.Text + "|" + _manualUrl.Text + "|" + _manualSize.Text
          + "|" + _manualSha.Text + "|" + _manualHint.Text
          + "|btn=" + _btnLocal.Text + (_btnLocal.Enabled ? "" : "/dis")
        : "hidden";
    internal string LayoutTextForTest() =>
        (_skipShown ? "[" + _btnSkip.Text + "]" : "[-]") +
        (_detailShown ? "[" + _btnDetail.Text + "]" : "[-]") +
        (_upgradeShown ? "[" + _btnUpgrade.Text + "]" : "[-]") +
        // DEC-232：第三行那枚勾选（出不出面 / 勾没勾 / 能不能点）—— 只有 Strata 那一面会给它这一段
        "|eng=" + (_engineOptShown ? (_chkEngine.Checked ? "on" : "off") + (_chkEngine.Enabled ? "" : "/dis") : "-") +
        "|status=" + _status.Text + "|phase=" + _phase.Text + "|bar=" + (_barShown ? 1 : 0) + "|x=" + (_xShown ? 1 : 0);

    /// <summary>DEC-232 自检/出图用：勾选与「更新」按钮、右内缩边的关系（重叠或顶出右边距都是错）。
    /// 窗没显示时也量得出（摆位在 LayoutRows 里算，与 Visible 无关）。</summary>
    internal string EngineCheckGeomForTest()
    {
        if (!_engineOptShown) return "hidden";
        int right = ClientSize.Width - UiTheme.S(this, PadX);
        return $"{_chkEngine.Left},{_chkEngine.Right},{_chkEngine.Width}｜btn={_btnUpgrade.Left}｜right={right}"
             + (_chkEngine.Right <= _btnUpgrade.Left && _chkEngine.Right <= right ? "｜ok" : "｜bad");
    }
}
