namespace MultiLauncher;

// Ninfer 节（DEC-096 第三个模块；2026-12-16 起 = 共用 → 引擎 → 维护）。
// 2026-10-15 从 SettingsForm.cs 整段搬出；2026-12-16 WSL 后端移除，WSL 那一组与维护里 WSL 三行删掉。
internal sealed partial class SettingsForm : Form
{
    // ---------------- Ninfer 节（DEC-096 第三个模块；共用 → 引擎 → 维护）----------------
    // 「公开端口」这一行**没有**（DEC-089）：它与卡1「监听端口」是同一个值，单一入口在主界面那一格。
    // DEC-264 / DEC-268：Ninfer 三槽更新源与各自引擎目录成对放在「引擎」组（行名无括号），
    // 「维护」组只留 引擎 exe 回退 / 改动前自动备份（无版本行、无更新源）。
    FlowLayoutPanel PageNinfer()
    {
        var page = NewPage();
        GroupTitle(page, "共用");
        ValueRow(page, "内部端口", "引擎实际绑定的端口。留空 = 公开端口 + 1，撞车会自动避让。",
            _s.NinferInternalPort, v => _s.NinferInternalPort = v);
        // DEC-157：「显存互斥处理」这一格**挪到「通用 → 显存」**—— 这一档从设计第一天就是跨模块的（支点 I「三模块
        // 一视同仁」），而 Strata / llama 两头今天也接上了，留在 Ninfer 一节会让人以为它只管 Ninfer（他点名"是共同的设置"）。
        AboutRow(page, "模型配置", MainForm.NinferIniPath(), openText: "打开", onOpen: () => _main.RevealNinferIni());

        GroupTitle(page, "引擎");
        // DEC-264 / DEC-265：三对「引擎目录 + 更新源」在「引擎」组成对无括号；
        // 每行更新源地址框右端紧跟一枚「更新」按钮（写死本行槽位，绝不跟主界面下拉走），副行显示「当前版本：…」。
        _mainRowSub.Clear();
        ValueRow(page, "Qwen3.8 引擎目录", "旧环引擎（段里 engine 缺省 = qwen3.8，兼容写 win）的 exe 目录。",
            _s.NinferDir, v => _s.NinferDir = v, pb: PathBtn.PickFolder);
        UpdateSourceRow(page, "Qwen3.8 更新源", NinferIni.EngineQwen38, _s.NinferUpdateUrl, v => _s.NinferUpdateUrl = v);
        ValueRow(page, "Muse 引擎目录", "Muse 引擎（段里 engine = muse，旧写 main 兼容）的 exe 与依赖库目录（ninfer-all）。",
            _s.NinferDirMain, v => _s.NinferDirMain = v, pb: PathBtn.PickFolder);
        UpdateSourceRow(page, "Muse 更新源", NinferIni.EngineMuse, _s.NinferMuseUpdateUrl, v => _s.NinferMuseUpdateUrl = v);
        ValueRow(page, "Qwen4 引擎目录", "Qwen4 专用引擎（段里 engine = qwen4，旧写 qwen 兼容）的 exe 目录。",
            _s.NinferDirQwen, v => _s.NinferDirQwen = v, pb: PathBtn.PickFolder);
        UpdateSourceRow(page, "Qwen4 更新源", NinferIni.EngineQwen4, _s.NinferMainUpdateUrl, v => _s.NinferMainUpdateUrl = v);
        ValueRow(page, "空闲停服(分钟)", "多久没有请求就停服还显存。", _s.NinferIdleWin, v => _s.NinferIdleWin = v);

        GroupTitle(page, "维护");
        // DEC-266：「维护」组不再放「版本」行（它显示的是主界面下拉那套模型的版本，放这误导且与三行副行当前版本重复）；
        // _lblNinferVer 保持 null（RefreshUpdateRows 有空判）。
        ButtonRow(page, "引擎 exe 回退", "换 exe 前会自动存一份备份，这里挑一份退回去。",
            "恢复 exe…", () => _main.RestoreNinferExeFromBackup());
        ButtonRow(page, "改动前自动备份", "每次写配置前自动存一份备份。",
            "恢复…", () => _main.RestoreNinferIniFromBackup());
        return page;
    }

    readonly Dictionary<string, Label> _mainRowSub = new(StringComparer.OrdinalIgnoreCase);

    void UpdateSourceRow(FlowLayoutPanel page, string title, string slotEngine, string value, Action<string> set)
    {
        var holder = new Label?[1];
        RoundedTextBox box = null!;
        // DEC-267：行尾「更新」统一开原三行更新窗（写死本行槽位、owner = 本设置窗），不再另造弹窗与轮询计时器
        box = ValueRow(page, title, _main.NinferSlotInitialSubText(slotEngine), value, set,
            actionText: "更新",
            onAction: () => _main.OpenNinferSlotUpdateWindow(slotEngine, () => box.IsDisposed ? null : box.Text.Trim(), this),
            descOut: holder);
        if (holder[0] is { } lb) _mainRowSub[slotEngine] = lb;
    }

    FlowLayoutPanel PageGeneral()
    {
        var page = NewPage();
        // 路径（2026-10-22 DEC-211，他点名）：这一组放到**最顶端**、组名改成「路径」，只留两行 ——
        // 「数据目录 / 日志目录」按他红框删掉（要用时从「配置文件」那一行所在目录往上走一层就够了）。
        // 形状照三个模块节的「模型配置」：名称 + 全路径 + 一枚「打开」。
        GroupTitle(page, "路径");
        AboutRow(page, "配置文件", MainForm.LauncherIniPath(),
            openText: "打开", onOpen: () => _main.OpenLauncherFolder("ini"));
        AboutRow(page, "程序目录", AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),
            openText: "打开", onOpen: () => _main.OpenLauncherFolder("exe"));
        // 模块开关（B 段地基，DEC-024/025）：全隐身语义；至少启用一个、关闭前先停服务（都在保存时拦）
        // 第 0 轮 DEC-094：**每个启用模块一节** 的派发从 `Key=="llama" ? ... : ...` 改成按键点名的 switch（见 PageForModule）
        GroupTitle(page, "模块");
        foreach (var m in ModuleRegistry.All)
            SwitchRow(page, m.DisplayName, m.Description, () => m.Enabled(_s), v => m.SetEnabled(_s, v));
        // DEC-110②：那句「至少启用一个；关闭前须先停止服务。」按用户点名删掉 ——
        // 两条约束本来就在「保存」那一关当场拦下并说清（ModuleSwitchAtSave / NinferBackendAtSave），
        // 常驻一行解释 = 同义反复（口径同 DEC-082 那一族"能删就删"）。
        GroupTitle(page, "启动行为");
        SwitchRow(page, "随系统启动", "登录 Windows 后自动启动本启动器。", () => _s.AutoStartWithWindows, v => _s.AutoStartWithWindows = v);
        SwitchRow(page, "启动时隐藏到托盘", "随系统启动时保持后台常驻，不弹主窗口。", () => _s.HideToTrayOnStart, v => _s.HideToTrayOnStart = v);
        // B 段（DEC-025）：「自动启动服务」按模块各一个 —— 第 0 轮起这排格子由模块表长出来
        //（行名 = 「自动启动服务 · 」+ 显示名，说明文字与落点字段都在那一行里）
        foreach (var v in _main.ModuleViews)
            SwitchRow(page, "自动启动服务 · " + v.DisplayName, v.AutoStartDesc,
                () => v.AutoStart(_s), on => v.SetAutoStart(_s, on));
        SwitchRow(page, "就绪后打开网页", "服务就绪后用浏览器打开对应网页。", () => _s.OpenBrowser, v => _s.OpenBrowser = v);
        // DEC-165②（他批"放通用"）：API Key 三模块共用一枚 —— 客户端视角只有一个入口（三页对外是同一批客户端），
        // 落点各模块**各自物化**：Strata = 运行配置的 `api_key`；llama = `--api-key`；Ninfer = `--api-key`。
        // 留空 = 不鉴权（引擎默认；段里手写过的 key 壳也不碰）。
        GroupTitle(page, "接口");
        ValueRow(page, "API Key", "三模块共用。留空 = 不鉴权。设了以后，客户端要带 `Authorization: Bearer <key>`" +
            "（Ninfer 也认 `x-api-key`）。",
            _s.ApiKey, v => _s.ApiKey = v);
        // DEC-157（他批的第 2 条）：这一档住「通用」—— 一张卡上三族共用，判据与那一格都只有一份家。
        // 说明按他点名改写：原来那句只说"请求从公开口进来"，现在它同时管着 Strata / llama / Ninfer 三条唤醒路。
        GroupTitle(page, "显存");
        ChoiceRow(page, "显存互斥处理", "一张卡同时只允许一件模型驻留显存。" +
            "进入队列 = 排队等待；返回报错 = 直接拒绝。",
            new[] { "进入队列", "返回报错" },
            MainForm.GpuMutexMode(_s) == "reject" ? 1 : 0,
            i => _s.GpuMutex = i == 1 ? "reject" : "queue");
        // DEC-159（他问"这是什么唤醒时间?需要界面吗?"之后上的格）：这一档到 DEC-157 已经**管三族**了，
        // 却还只住在 ini 里；而它原来还有一处不诚实 —— 网关等这一次唤醒的总时限写死 300 秒，
        // 于是设到 300 以上时那句点名"前面是谁"的 504 永远被顶掉（算式现在收进 GatewayWakeTimeoutSeconds 一个家）。
        ValueRow(page, "排队等显存上限(秒)", "「进入队列」时最多排多久（30~600）。",
            _s.GpuWakeWaitSec, v => _s.GpuWakeWaitSec = v);
        GroupTitle(page, "关闭行为");
        SwitchRow(page, "关闭到托盘", "点 ✕ 隐藏窗口，托盘菜单可真正退出。", () => _s.CloseToTray, v => _s.CloseToTray = v);
        SwitchRow(page, "退出时停止服务", "退出启动器时同步结束由本程序启动的服务。", () => _s.StopServiceOnExit, v => _s.StopServiceOnExit = v);
        GroupTitle(page, "日志");
        SwitchRow(page, "写入日志文件", "按模块分文件写入 logs/ 目录。界面仍按模块分流显示。", () => _s.SaveLog, v => _s.SaveLog = v);
        // DEC-163（他拍 B 路径）：原来下面那枚「引擎调试日志（写全量）」整套退役 —— 八类引擎台账文件照记（简单去重），
        // 过滤只管界面。这一格的说明顺带把"记"的口径写清（旧句只提"隐藏"，会让人以为文件也不记）。
        SwitchRow(page, "调试信息过滤", "界面上隐藏引擎的调试与噪声行。只挡界面，日志文件照记。", () => _s.FilterDebugInfo, v => _s.FilterDebugInfo = v);
        // DEC-125②（用户点名）：开关一打开，下面立刻长出"这一行显示哪几档"的一排复选；关掉连那一排都不占位。
        // 说明压到一句（原来那句把三档名字抄了一遍 —— 现在那三个名字长在下面的行里，抄了就是两处家）。
        var swBar = SwitchRow(page, "显示状态栏", "窗口底部那一行数值；开着可在下面挑显示哪几档。",
            () => _s.ShowStatusBar, v => _s.ShowStatusBar = v,
            hairline: false);    // DEC-131①：这条线归那一块自己画（挂在行最后一像素的的老画法在"滚到底"时会丢）
        StatusBarOptionRows(page, swBar);
        return page;
    }

}
