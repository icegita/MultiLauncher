using System.Diagnostics;

namespace MultiLauncher;

// ============================================================================
// 「引擎更新」单独一条（DEC-232）
// ============================================================================
// 由来：Strata 那条升级链原本是「覆盖源码 → 顺带同步引擎」一步做完，引擎没有自己的渠道。
// 于是出现"源码已是最新、引擎却落后 / 丢了 / 上次同步失败"这一档时，界面上没有任何按钮能单独重拉引擎 ——
// 检查更新只会说「已是最新」，升级入口根本不出现。这一支补的就是那一块：
//
//   · 勾选（可选）：更新窗第三行那枚「同时更新引擎」，默认勾上 = 行为与 DEC-232 之前一字不差；
//     取消 = 只覆盖源码，引擎留到下面这条单独升。值落 MultiLauncher.ini 的 `SyncEngineOnUpgrade`。
//   · 单独入口：设置页 Strata「维护」组的「引擎更新」行（一枚「更新…」）。
//
// 走的路子 = 官方 `setup.py --update`（= UPDATE.bat 那一头，不动源码、不起模型）：
// 引擎按官方 MIN_ENGINE 地板换（低于地板才真下载替换），顺带升 Python 包与各模型配置。
// **口径上不许把它说成"引擎已升到最新"**：这条路不看远端 tag，装了足够新的引擎时它一个字节都不换
//（`update_installed_engine` 里的 `ver >= MIN_ENGINE → return`）—— 所以收尾那句必须按
// 「跑前版本 vs 跑后版本」实报（EngineUpdateResultText），不按 exit code 编好话。
public partial class MainForm
{
    /// <summary>升级源码时要不要顺带同步引擎（DEC-232）。默认 true = 老行为。
    /// 值落 [Current]（反射读写，不必登记读写代码）；它**不是设置页的字段**，不进 CopySettingsWindowFields
    /// 那份手写白名单也不会被冲掉（那趟是拿 `_config.Current` 原地改字段，不新建对象）。</summary>
    // 窗体上的可写属性要显式声明"不进设计器序列化"，否则 WinForms 分析器报 WFO1000（这是一枚行为开关，不是控件属性）
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool SyncEngineOnUpgrade
    {
        get => _config.Current.SyncEngineOnUpgrade;
        set
        {
            if (_config.Current.SyncEngineOnUpgrade == value) return;
            _config.Current.SyncEngineOnUpgrade = value;
            SaveConfig(commitParams: false);
            LogS(value
                ? "升级时会连同引擎一起同步（官方预编译）。"
                : "升级时不再同步引擎：只覆盖源码，引擎到设置页「引擎更新」单独升（DEC-232）。");
        }
    }

    /// <summary>官方 `--update` 要跑的那个脚本：新布局 = `terminal\setup.py`（= SetupEntry 自己），
    /// 旧布局的 SetupEntry 是 `START-HERE.bat` —— 它里面就是 `\.venv\Scripts\python.exe setup.py %*`，
    /// 所以这里直接点名根目录的 setup.py（少一层 cmd，也不用开控制台窗）。</summary>
    internal static string SetupScriptOf(StrataLayout layout)
        => layout.SetupIsPython ? layout.SetupEntry : Path.Combine(layout.Root, "setup.py");

    /// <summary>收尾那句话（纯函数，自检直接喂三组版本断言，不联网也不碰引擎）。
    /// **不许把"没变"说成成功升级**：官方这条路只在低于它的最低要求时才换引擎，其余情况一个字节都不动。</summary>
    internal static string EngineUpdateResultText(string? before, string? after, int code)
    {
        string b = (before ?? "").Trim(), a = (after ?? "").Trim();
        if (code != 0)
            return "引擎更新没有完成（exit code " + code + "）：引擎仍是 " + (b.Length > 0 ? "v" + b : "未知") + "，详见日志";
        if (a.Length == 0)
            return "引擎没装上：engine\\BUILD.json 读不到版本（这个目录里可能还没有引擎）";
        if (b.Length == 0) return "引擎已装好 v" + a;
        if (!string.Equals(b, a, StringComparison.OrdinalIgnoreCase)) return "引擎已更新：v" + b + " → v" + a;
        return "引擎没变（v" + b + "）：官方这条路只在低于它的最低要求时才替换";
    }

    // ---------------- 入口（设置页 Strata「维护」组那一行） ----------------

    internal void UpdateEngineOnly(IWin32Window? owner = null)
    {
        if (_updating)
        {
            Toast.Show(this, "正在升级 / 更新引擎，等这一轮跑完再来", Toast.Kind.Info);
            return;
        }
        var s = CollectSettings();
        var layout = StrataLayout.Resolve(s.Root);
        if (layout.Python.Length == 0)
        {
            Dialogs.Message(this, "找不到 Python 环境",
                "找不到：\n  " + string.Join("\n  ", StrataLayout.PythonCandidates(s.Root)),
                "Strata 目录对不对？到设置页「Strata」节里核对。", danger: true);
            return;
        }
        var script = SetupScriptOf(layout);
        if (!File.Exists(script))
        {
            Dialogs.Message(this, "找不到 setup.py", "找不到 " + script,
                "Strata 目录对不对？到设置页「Strata」节里核对。", danger: true);
            return;
        }
        // 引擎 exe 正在跑就换不动（Windows 会锁住）—— 与升级同一档：先问再停，取消即零影响
        var old = _process;
        bool needStop = old is { HasExited: false };
        if (needStop)
        {
            var r = Dialogs.Confirm(this, "更新引擎前先停服务",
                "更新引擎要替换 engine 里的文件，先停止正在运行的服务。", "现在停止并继续？",
                yes: "停止并更新", no: "取消");
            if (r != DialogResult.Yes) return;
        }
        _updating = true;
        _updateBusy = "更新引擎中…";
        SetState("● 更新引擎中…", Color.DarkOrange);
        ReportProgress(true, "更新引擎", -1);      // 更新窗开着就出那条来回扫的条子（拿不到总量 = 不确定态）
        PokeUpdateUi();
        Task.Run(() => EngineUpdateWork(s, old, needStop));
    }

    void EngineUpdateWork(Settings s, Process? old, bool needStop)
    {
        var layout = StrataLayout.Resolve(s.Root);
        var script = SetupScriptOf(layout);
        string before = ReadEngineVersion(s.Root);
        int code;
        try
        {
            if (needStop)
            {
                LogS("更新引擎：先停服务，然后才动 engine 目录里的文件。");
                UiPost(StopServer);
                try { old?.WaitForExit(20000); } catch { /* 已经退出 */ }
                if (old is { HasExited: false })
                {
                    LogS("服务停不下来（20 秒），不更新引擎：本机保持原样。");
                    FinishEngineUpdate(false, before, before, -1);
                    return;
                }
            }
            LogS($"$ 更新引擎: {Path.GetFileName(layout.Python)} {script} --update（cwd={layout.SetupWorkingDir}；"
                + "与官方 UPDATE.bat 同一条路，只动引擎/依赖，不动源码）");
            code = RunStreaming(layout.Python, new[] { script, "--update" }, layout.SetupWorkingDir, line => LogS(line));
        }
        catch (Exception ex)
        {
            LogS("更新引擎出错: " + ex.Message);
            code = -1;
        }
        string after = ReadEngineVersion(s.Root);
        LogS(EngineUpdateResultText(before, after, code));
        FinishEngineUpdate(code == 0, before, after, code);
    }

    void FinishEngineUpdate(bool ok, string before, string after, int code)
    {
        void Ui()
        {
            _updating = false;
            _updateBusy = "";
            _strataPhase = ""; _strataFrac = -1;
            _strataCancelWanted = false; CancelResetsForTest++;      // 与 FinishUpgrade 同一条纪律：真收尾里归零
            RefreshVersions();                                        // 设置页「版本」行 / 左栏版本行跟着换
            SetButtons(_process is { HasExited: false });
            SetState(_process is { HasExited: false } ? "● 运行中" : "已停止",
                _process is { HasExited: false } ? Color.ForestGreen : Color.Gray);
            string msg = EngineUpdateResultText(before, after, code);
            SetUpdateInfo(msg, !ok ? Color.Firebrick
                : string.Equals(before, after, StringComparison.OrdinalIgnoreCase) ? UiTheme.TextMuted : Color.Green);
            Toast.Show(this, msg, !ok ? Toast.Kind.Error
                : string.Equals(before, after, StringComparison.OrdinalIgnoreCase) ? Toast.Kind.Info : Toast.Kind.Ok);
            PokeUpdateUi();
        }
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(new Action(Ui)); } catch { } return; }
        Ui();
    }
}
