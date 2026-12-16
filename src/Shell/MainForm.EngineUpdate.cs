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
// 2026-12-16（DEC-246）改走官方签名 feed `strata.py update`（见 MainForm.EngineUpdateFeed.cs）：
// 旧路 `setup.py --update` 只在引擎低于官方 MIN_ENGINE 地板时才替换（本机高于地板 → 一个字节不动），
// 不是升级通道。收尾那句照旧必须按「跑前版本 vs 跑后版本」实报（EngineUpdateResultText），不按 exit code 编好话。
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

    /// <summary>收尾那句话（纯函数，自检直接喂版本样本断言，不联网也不碰引擎）。
    /// **不许把"没变"说成成功升级**：按喂进来的版本实报（超时 / 没升到 offered 各有明确一说）。</summary>
    internal static string EngineUpdateResultText(string? before, string? after, int code)
    {
        string b = (before ?? "").Trim(), a = (after ?? "").Trim();
        if (code == EngineUpdateTimeoutCode)
            return "引擎更新没有完成（超时）：联网或下载卡住了，已中止；引擎仍是 " + (b.Length > 0 ? "v" + b : "未知") + "，详见日志";
        if (code == EngineUpdateIncompleteCode)
            return "引擎更新没有完成：引擎仍是 " + (b.Length > 0 ? "v" + b : "未知") + "（没升到签名 feed 给的新版），详见日志";
        if (code != 0)
            return "引擎更新没有完成（exit code " + code + "）：引擎仍是 " + (b.Length > 0 ? "v" + b : "未知") + "，详见日志";
        if (a.Length == 0)
            return "引擎没装上：读不到在用引擎的版本（组件目录里可能还没有引擎）";
        if (b.Length == 0) return "引擎已装好 v" + a;
        if (!string.Equals(b, a, StringComparison.OrdinalIgnoreCase)) return "引擎已更新：v" + b + " → v" + a;
        return "引擎没变（v" + b + "）：签名 feed 没有给出更新的引擎版本（已是最新）";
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
        var script = EngineUpdateScriptOf(layout);
        if (!File.Exists(script))
        {
            Dialogs.Message(this, "找不到 strata.py", "找不到 " + script,
                "这个功能走官方签名 feed 的 strata.py update，需要含 terminal\\strata.py 的新布局；Strata 目录对不对？", danger: true);
            return;
        }
        // 引擎 exe 正在跑就换不动（Windows 会锁住）—— 与升级同一档：先问再停，取消即零影响
        var old = _process;
        bool needStop = old is { HasExited: false };
        if (needStop)
        {
            var r = Dialogs.Confirm(this, "更新引擎前先停服务",
                "更新引擎要替换正在使用的引擎文件，先停止正在运行的服务。", "现在停止并继续？",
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
        string before = ReadEngineVersion(s.Root);
        string after = before;
        int code;
        try
        {
            if (needStop)
            {
                LogS("更新引擎：先停服务，然后才动引擎组件目录里的文件。");
                UiPost(StopServer);
                try { old?.WaitForExit(20000); } catch { /* 已经退出 */ }
                if (old is { HasExited: false })
                {
                    LogS("服务停不下来（20 秒），不更新引擎：本机保持原样。");
                    FinishEngineUpdate(false, before, before, -1);
                    return;
                }
            }
            var run = RunStrataEngineUpdate(layout, s.Root);
            code = run.Code; before = run.Before; after = run.After;
        }
        catch (Exception ex)
        {
            LogS("更新引擎出错: " + ex.Message);
            code = -1;
            after = ReadEngineVersion(s.Root);
        }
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
