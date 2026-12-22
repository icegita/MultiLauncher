using System.Diagnostics;
using System.Drawing;
using System.Text;

namespace MultiLauncher;

// Ninfer 的项表刷新与卡1 监听端口（后端方块 2026-12-16 随 WSL 后端一起移除）
public partial class MainForm
{
    // ---------------- 后端方块：两枚面、轮换、按后端的项表（DEC-087 形④ / DEC-088 动画 / DEC-089 露边与单枚） ----------------

    /// <summary>「显存互斥处理」只有两档（DEC-097②：off 已退役 —— 它唯一的作用是让人自己承担 OOM，
    /// 而"不想排队"那一档 reject 已经覆盖）。**旧 ini 里残留的 off 在这里兜成 queue**：
    /// 判据只有这一个家，别在调用点各写各的（写侧的拦下 = <see cref="GpuMutexProblem"/>）。
    /// DEC-157：这一档从此**三模块共用**（Strata / llama 的唤醒与手动起件也吃它），方法名与键名一起去掉 Ninfer 前缀。</summary>
    internal static string GpuMutexMode(Settings s)
    {
        var m = ((s.GpuMutex ?? "").Trim().ToLowerInvariant());
        return m == "reject" ? "reject" : "queue";
    }

    /// <summary>「显存互斥处理」只认那两个词（DEC-083 第 6 条：人点启动 = 当场拒绝并点名，请求进来 = 排队等）。
    /// 非法值在设置页保存时就拦下，不许一路带到运行时被当成"不认识 = 不拦"。</summary>
    internal static string? GpuMutexProblem(Settings s)
    {
        var m = (s.GpuMutex ?? "").Trim().ToLowerInvariant();
        return m is "queue" or "reject" ? null
            : "「显存互斥处理」只能填 queue（请求排队等显存）/ reject（直接报错）。";
    }

    /// <summary>设置页 Ninfer 节那一枚「打开」：直达 exe 同目录的家底（口径同 llama 侧的 RevealRouterIni）。</summary>
    internal void RevealNinferIni()
    {
        var p = NinferIniPath();
        if (!File.Exists(p))
        {
            LogN("模型配置不在：" + p + "（把 ninfer_models.ini 放到程序目录，Ninfer 侧的模型与参数都靠它）");
            Toast.Show(this, "模型配置不在程序目录", Toast.Kind.Warn);
            return;
        }
        RevealInExplorer(p);
        LogN("$ 定位模型配置：" + p);
    }

    /// <summary>后端名恒为 WIN（2026-12-16 起单后端）。backend 形参保留只为兼容既有调用点。</summary>
    internal static string NinferFaceLabel(string backend) => "WIN";

    /// <summary>下拉项表（空白档一律在首 = 从 argv 里摘掉这枚旗标 = 用引擎默认）。</summary>
    internal static List<DarkItem> NinferSelectItems(IEnumerable<string> values)
    {
        var items = new List<DarkItem> { new() { Text = "", Tag = "" } };
        foreach (var v in values) items.Add(new DarkItem { Text = v, Tag = v });
        return items;
    }

    /// <summary>按当前后端把那几只下拉的项表换一遍，并重新选中当前值。
    /// DEC-107：投机方式 / 投机深度不再是下拉（改输入框，赋值在 RefreshNinferBackendUi 与 ApplySettings 里）。
    /// 2026-12-19 起按**段级 engine** 分派：main 的 KV 档补回 `rk4v4`；`kv-capacity` 在 main 不是"三档设备池"
    /// （容量必须跟着 max-context 走，实测档位 256K/512K/1M 各不相同）→ 项表只留空白档，
    /// 段里写着的那一个值由 `SelectWithFallback` 补成一项照常显示、照常回写（不静默丢；
    /// 要换别的值目前只能改段里那一行 —— 与"家底归他手编"同一条口径）。</summary>
    internal static List<DarkItem> NinferItemsFor(string flag, string backend, string engine = NinferIni.EngineWin) => flag switch
    {
        "reasoning" => NinferSelectItems(NinferIni.EffortsFor(backend)),
        "kv"        => NinferSelectItems(NinferIni.KvDtypesForEngine(engine)),
        "pool"      => string.Equals((engine ?? "").Trim(), NinferIni.EngineMain, StringComparison.OrdinalIgnoreCase)
                           ? NinferSelectItems(Array.Empty<string>())
                           : NinferSelectItems(NinferIni.WinPools),
        "prefill"   => NinferSelectItems(NinferIni.WinPrefills),
        "hostkib"   => NinferSelectItems(NinferIni.WinHostKib),
        _ => NinferSelectItems(Array.Empty<string>()),
    };

    /// <summary>把 Ninfer 页的下拉项表按当前档表重设一遍，再按 Settings 里的当前值重新选中。
    /// 2026-12-16 起单后端，不再有方块翻面与整套换视图 —— 这一支只在启动时 / 设置页保存时走一次。</summary>
    /// <summary>当前选中那一段归哪套引擎的**缓存位**（换段时由 <see cref="RefreshNinferBackendUi"/> 刷）。
    /// 高级区排版会反复问"并发数那一格出不出面"，不能每次排版都去读一遍家底文件（resize 也走排版）。
    /// 初值 = win（老家底缺省）。</summary>
    internal string _ninferEngine = NinferIni.EngineWin;

    /// <summary>自检接缝：钉住"当前段是哪个引擎"再排版一次，用来验并发数那一格只在该出面时出面。</summary>
    internal void SetNinferEngineForTest(string engine)
    {
        _ninferEngine = engine;
        RelayoutNinferAdv();
        ShowAdvancedForActiveModule();
    }
    internal string NinferEngineForTest => _ninferEngine;

    /// <summary>按 `_ninferEngine` 重摆一次 Ninfer 高级区。**必须直接调 AdvLayout**：只把面板高度设一遍
    /// 在"高度没变"时不会触发 Layout 事件 = 并发数那一格换段后仍留在画外（换段不改行数的那一档正是如此）。</summary>
    void RelayoutNinferAdv() => _advNinfer.Height = AdvLayout(_advNinfer);

    void RefreshNinferBackendUi()
    {
        // 项表跟着**当前选中那一段**的 engine 走（换段 = 换这套表；main 的 KV 档多一枚 rk4v4）
        var engine = NinferEngineOfCurrentSelection();
        _ninferEngine = engine;      // 高级区"并发数那一格出不出面"读的就是这一位（见 AdvArea）
        RelayoutNinferAdv();         // 这一位变了要立刻重摆（否则那一格停在上一次的出面/藏起状态）
        _cboNinferReasoning.SetItems(NinferItemsFor("reasoning", ActiveBackend, engine));
        _cboKvNinfer.SetItems(NinferItemsFor("kv", ActiveBackend, engine));
        _cboNinferPool.SetItems(NinferItemsFor("pool", ActiveBackend, engine));
        _cboNinferPrefill.SetItems(NinferItemsFor("prefill", ActiveBackend, engine));
        _cboNinferHostKib.SetItems(NinferItemsFor("hostkib", ActiveBackend, engine));
        SetNinferReasoning(_config.Current.NinferEffort);
        SelectWithFallback(_cboKvNinfer, _config.Current.NinferKvDtype);
        SelectWithFallback(_cboNinferPool, _config.Current.NinferPool);
        SelectWithFallback(_cboNinferPrefill, _config.Current.NinferPrefill);
        SelectWithFallback(_cboNinferHostKib, _config.Current.NinferHostKib);
        _txtNinferSpec.Text = _config.Current.NinferSpec;
        _txtNinferDraft.Text = _config.Current.NinferDraft;
        ShowAdvancedForActiveModule();
    }

    // ---------------- 卡1「监听端口」：可编辑 + 改值弹窗（DEC-089 撤只读 / DEC-091 定时机） ----------------

    /// <summary>要不要为这次改端口问一句：**值合法**且**与磁盘上那一份真不一样**才问（纯函数，自检喂组合）。
    /// 没改、改成非法值都不在这里拦（非法值由 <see cref="NinferPublicPortValue"/> 兜回 8068，
    /// 而"没改就不弹"是 DEC-068 取消静默那条口径）。</summary>
    internal static bool PortChangeNeedsConfirm(string oldPort, string newPort)
    {
        var o = (oldPort ?? "").Trim();
        var n = (newPort ?? "").Trim();
        if (o == n) return false;
        return int.TryParse(n, out var p) && p is >= 1 and <= 65535;
    }

    /// <summary>端口那一格的收口：失焦、点「保存」、切页与关窗都走这里（DEC-091 —— 少一条就等于给用户留了个绕过弹窗的后门）。
    /// 取消 = 文本回滚 + 不标脏（这次改动作废，保存/关窗照常往下走）；确定 = 写进内存 + 标脏（等「保存」落盘）。
    /// 返回 false 只有一种情况：值非法且用户不肯回滚 —— 此刻调用方别继续。</summary>
    internal bool SettleNinferPort(string where)
    {
        var committed = _config.Current.NinferPort.Trim();
        var text = _txtPortNinfer.Text.Trim();
        if (committed == text) return true;                                  // 没改
        if (!int.TryParse(text, out var p) || p is < 1 or > 65535)
        {
            LogN($"公开端口「{text}」不是 1-65535 的数：已回到 {committed}");
            Toast.Show(this, "端口得是 1-65535 的数，已回到 " + committed, Toast.Kind.Warn);
            _txtPortNinfer.Text = committed;
            return true;
        }
        if (!PortChangeNeedsConfirm(committed, text)) return true;
        if (Dialogs.Confirm(this, "改公开端口？",
                $"客户端连的就是这个端口（{committed} → {text}）。\n\n改这里 = 所有客户端配置都要跟着改。确认要改吗？",
                null, yes: "确定", no: "取消") != DialogResult.Yes)
        {
            _txtPortNinfer.Text = committed;              // 回滚 + 不标脏（「保存」保持原来的灰/亮状态）
            LogN($"没改端口：公开端口仍是 {committed}（{where}）");
            return true;
        }
        _config.Current.NinferPort = text;
        LogN($"公开端口已改为 {text}（原 {committed}）：{where}——这一步只写进内存，要点「保存」才落盘");
        UpdateApiLabel();
        RefreshRunInfo();
        WarnPortClash();
        return true;
    }

    // ============================================================================
    // S5：更新链（WIN 那条 = DEC-083 批复"第 1 轮就接"、DEC-096 落地；WSL 那条 = DEC-106 落地）
    // ============================================================================
}
