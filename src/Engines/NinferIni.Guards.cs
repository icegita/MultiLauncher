using System.Text.RegularExpressions;

namespace MultiLauncher;

// Ninfer 的起前算数与护栏（纯函数，拒绝启动的每一条都从这里出）。
// 2026-10-15 从 NinferIni.cs 整段搬出，一行未改。
internal static partial class NinferIni
{
    // ---------------- 起前算数与护栏（纯函数，拒绝启动的每一条都从这里出） ----------------

    /// <summary>包文档给的两个换算（教程-KVMem与短测 §172 / §178）：
    /// 64 token = 1 页；主机池在 k8v4 这一档 ≈ 25 KiB / token。判据原文 = 主机池页数 + 设备池页数 ≥ 逻辑上下文页数。</summary>
    public const int TokensPerPage = 64;
    public const double KibPerTokenK8V4 = 25.0;

    /// <summary>「起前算数」这一条只认得 k8v4 那一档的换算表（包文档只给了它）。
    /// 别的 KV 精度档**按"没这条校验"处理**（口径同 DEC-067：上游没给判据就不许误杀），
    /// 返回值里 checked=false 就是这个意思，日志会交代一句。</summary>
    internal readonly struct PageMath
    {
        public readonly bool Checked;          // false = 这一档没有换算表，这条不判
        public readonly long NeedHostKib;      // 主机池至少要多少 KiB
        public readonly long HaveHostKib;      // --host-kv-mib 给了多少
        public readonly string Text;           // 说给用户听的那一句
        public PageMath(bool chk, long need, long have, string text)
        { Checked = chk; NeedHostKib = need; HaveHostKib = have; Text = text; }
    }

    /// <summary>算一页 = 64 token 的那条不等式。任一量读不进去就返回「不判」（别拿猜出来的数拒绝启动）。</summary>
    public static PageMath HostPages(string? maxContext, string? kvCapacity, string? hostKvMib, string? kvDtype)
    {
        if (!string.Equals((kvDtype ?? "").Trim(), "k8v4", StringComparison.OrdinalIgnoreCase)
            || !long.TryParse((maxContext ?? "").Trim(), out var ctx) || ctx <= 0
            || !long.TryParse((kvCapacity ?? "").Trim(), out var pool) || pool <= 0
            || !long.TryParse((hostKvMib ?? "").Trim(), out var mib) || mib <= 0)
            return new PageMath(false, 0, 0, "");
        long logical = (ctx + TokensPerPage - 1) / TokensPerPage;
        long poolPages = pool / TokensPerPage;
        long needPages = Math.Max(0, logical - poolPages);
        long needKib = needPages * TokensPerPage * (long)Math.Round(KibPerTokenK8V4);
        long haveKib = mib * 1024;
        // 单位是 **MiB**（haveKib/1024 = MiB）：原来写成 GiB，那行日志会报"主机池 16384 GiB vs 需要 ≥ 5050 GiB"
        // —— 16 TB 的池子，看着就像算错了（DEC-098 实跑核对读数时抓到的）。界面上那一格填的也是 MiB。
        var text = $"主机池 {haveKib / 1024} MiB vs 需要 ≥ {needKib / 1024} MiB" +
                   $"（逻辑上下文 {logical} 页 − 设备池 {poolPages} 页 = {needPages} 页，k8v4 每 token ≈ {KibPerTokenK8V4:0} KiB）";
        return new PageMath(true, needKib, haveKib, text);
    }

    /// <summary>思考档 = llama 同款七档（空白档一律不写字）。2026-12-16 WSL 后端移除，只剩这一张；
    /// backend 形参保留只为兼容既有调用点，恒返回这七档。</summary>
    public static readonly string[] WinEfforts = { "default", "minimal", "low", "medium", "high", "xhigh", "max" };

    public static string[] EffortsFor(string backend) => WinEfforts;

    // ---------------- 高级区那几只下拉的项表（**按后端各一张**，原型对照表 = 施工唯一判据源） ----------------
    // 表外的值（段里手写过别的）由 MainForm.SelectWithFallback 补成一项再选中，不静默丢（DEC-076 口径）。
    // WSL 那侧的 设备池 / 投机深度 / 分块预填充 是**文本框**（那代是全驻留形状，262144 / 3 / 1024 不在 WIN 那三档里），
    // 所以这里只给 WIN 的档。

    /// <summary>KV 精度下拉给的档 = <see cref="KvChoices"/>（**用户 2026-10-08 批复：bf16 / int8 / rk4v4 / rk2v4-e8 不再列**）。
    /// 历史：两代引擎各读过自己的 `--help`、取值同一批九个（WIN = 用户 2026-10-07 贴的 usage，
    /// WSL = 2026-10-08 进 VM 跑 `ninfer-serve --help` 读回的那行），DEC-100④ 曾照拍板给全九档。
    /// **去掉的那四档引擎仍认** → 校验照旧收 <see cref="AllowedKvDtypes"/> 九档：段里手写过它们的老文件
    /// 读得出来、保存不拦（只有表外的写法才拒）；swift 件 × 行粒度 KV 那条起前护栏一字未动（RowGranularKv）。</summary>
    public static string[] KvDtypesFor(string backend) => KvChoices;

    /// <summary>下拉保留的五档（次序 = 原九档里剩下的那一段顺序）。</summary>
    internal static readonly string[] KvChoices = { "fp8", "nvfp4", "k8v4", "rk8v4", "rk4v4-e8" };

    /// <summary>新主线引擎（engine = main）的 KV 精度表：在旧五档基础上补回 `rk4v4` ——
    /// 那是本轮实测的性价比档（512K c1 free 3.90 GiB / decode 586），旧环那一代把它批掉过，新引擎这边要用。</summary>
    internal static readonly string[] KvChoicesMain = { "fp8", "rk4v4", "rk4v4-e8", "rk8v4", "k8v4", "nvfp4" };

    /// <summary>按**段级 engine** 取 KV 精度下拉项表（win = 旧五档，main = 补回 rk4v4 那六档）。
    /// 校验白名单不分引擎（<see cref="AllowedKvDtypes"/> 九档照旧）。</summary>
    public static string[] KvDtypesForEngine(string engine) =>
        IsNonRingEngine(engine) ? KvChoicesMain : KvChoices;

    /// <summary>设备池（--kv-capacity）旧环引擎三档；&lt;17920 与 auto 一律拒绝启动（ValueProblem 那一条）。
    /// 新主线引擎不认这三档（它要求 kv-capacity ≥ max-context，容量跟着上下文走），见 <see cref="ValueProblem"/> 的 main 分支。</summary>
    public static readonly string[] WinPools = { "55296", "34816", "17920" };
    /// <summary>分块预填充（--prefill-chunk）WIN 三档；&gt;4,096 拒绝启动（ArgvProblemWin 那一条）。</summary>
    public static readonly string[] WinPrefills = { "4096", "2048", "1024" };
    /// <summary>主机缓存（--host-kv-mib）WIN 三档；&gt;16384 拒绝（256K 内实测无收益、纯吃内存）。</summary>
    public static readonly string[] WinHostKib = { "16384", "8192", "4096" };
    // （原「投机深度 --draft-tokens WIN 两档 { 12, 4 }」与「共享前缀上限 --max-shared-prefixes { 0 }」两张项表
    //   随 DEC-107 退役：前者改输入框（校验只要求 ≥1 整数）、后者整格去掉（旗标从段里透传，护栏仍在）。
    //   投机方式的取值表仍在下面（WslSpecs / WinSpecs —— 起前校验的白名单）。）

    /// <summary>旧环引擎（engine = win，缺省）的起前上限（原型对照表点名的两档数值护栏）。
    /// 返回值 = null 表示没问题，否则是给用户看的那一句（拒绝启动，不放行）。
    /// 新主线引擎走 <see cref="ArgvProblem"/> 的 main 分支（少一条 max-shared-prefixes）。</summary>
    internal static string? ArgvProblemWin(IReadOnlyList<string> tokens) => ArgvProblem(EngineQwen38, tokens);

    /// <summary>按段级 engine 分派的 argv 层护栏（2026-12-19）。
    /// · win = 原样（预填充 ≤4,096 / 主机缓存 ≤16,384 / 共享前缀只认 0）；
    /// · main = 前两条照旧适用（新引擎也吃这两个上限，实测 1,024 与 4,096 都跑过），
    ///   **共享前缀那条不适用**（那是旧环超池重发的打砖判据，新引擎的默认值 = max(mc,7)，非 0 是正常写法）。</summary>
    internal static string? ArgvProblem(string engine, IReadOnlyList<string> tokens)
    {
        var pre = FlagValue(tokens, "prefill-chunk");
        if (pre is not null && double.TryParse(pre, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var pc) && pc > 4096)
            return $"分块预填充 {pre} 大于 4,096：这条环上实测会在 57K 题面丢埋针（两个独立进程各复现一次）。";
        var host = FlagValue(tokens, "host-kv-mib");
        if (host is not null && double.TryParse(host, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var hk) && hk > 16384)
            return $"主机缓存 {host} MiB 大于 16,384：256K 以内实测无收益、纯吃内存。";
        if (IsNonRingEngine(engine)) return null;
        var shared = FlagValue(tokens, "max-shared-prefixes");
        if (shared is not null && shared != "0")
            return $"共享前缀上限写了 {shared}：这条环只认 0 —— 非 0 会让超池题面逐字节重发，把实例打砖（此后全部 503）。";
        return null;
    }

    /// <summary>新主线引擎（engine = main）的硬判据：`kv-capacity` 必须 ≥ `max-context`
    /// （引擎自己也硬校验，壳先拦并说清原因；512K 档 = 524288/524288 是实测跑通的边界值）。
    /// 返回 null = 放行。只有 main 段判这一条 —— 旧环那一代的对应判据是反方向的
    /// 「上下文 &gt; 设备池」（`MainForm.CtxVsPoolProblem` + <see cref="HostPages"/> 那条页数不等式）。</summary>
    internal static string? KvCapacityVsContextProblem(string engine, string? maxContext, string? kvCapacity)
    {
        if (!IsNonRingEngine(engine)) return null;
        // 任一格留空 / 写了 auto / 读不成整数 = 这条不判（口径同 DEC-067：判不了就别拿猜出来的数拒绝启动）
        if (!long.TryParse((maxContext ?? "").Trim(), out var c) || !long.TryParse((kvCapacity ?? "").Trim(), out var p)) return null;
        if (c <= 0 || p <= 0 || p >= c) return null;
        return $"设备池（--kv-capacity）{p} 小于上下文（max-context）{c}：新引擎硬要求 kv-capacity ≥ max-context" +
               "（或把 max-context 降到 ≤ 设备池）。这条不满足 = 引擎起身几秒就 FATAL。";
    }

    /// <summary>新主线引擎（engine = main）的思考那对互斥：`--no-thinking` 与 `--default-reasoning-effort`
    /// **同时出现在实际命令行上** = 引擎当场 `--default-reasoning-effort conflicts with --no-thinking` 并 exit 1
    /// （2026-12-19 实跑日志抓到的就是这一条：段里 `no-thinking = true` 原样透传、界面「思考深度」按界面值追加，
    /// 两条路各走各的，拼起来必然是一把起不来的命令行）。壳在这里拦并点名两处落点 —— **不静默摘任何一枚**
    /// （口径同 DEC-088/DEC-136：护栏只换时机不换结论，段里的写法归用户改）。
    /// 只判 engine = main：旧环那一代没见引擎拒这对组合，判据一字不动。</summary>
    internal static string? ThinkingConflictProblem(string engine, IReadOnlyList<string> tokens)
    {
        if (!IsNonRingEngine(engine)) return null;
        if (!HasFlag(tokens, "no-thinking")) return null;
        var effort = FlagValue(tokens, "default-reasoning-effort");
        if (effort is null || effort.Trim().Length == 0) return null;
        return $"这一把命令行同时有 `--no-thinking` 与 `--default-reasoning-effort {effort.Trim()}`：" +
               "新主线引擎判这两枚互斥（`--default-reasoning-effort conflicts with --no-thinking`），起几秒就退。\n\n" +
               "两枚只能留一个：**想开思考**就把 ninfer_models.ini 这一段里的 `no-thinking = true` 删掉" +
               "（它界面上没有格子，壳原样透传，不会替你删）；**不想思考**就把「思考深度」那一格留空" +
               "（留空 = 不写这枚旗标）。";
    }

    public const string BackendWin = "win";
    public const string BackendWsl = "wsl";

    /// <summary>界面值 → argv 旗标（这一页那一圈格子；表外的组合在这里就拦掉，
    /// 不等引擎用一份静默答错的配置起来）。返回 null = 没问题，否则是给用户看的第一条原因。
    /// <paramref name="engine"/> = 这一段归哪套引擎（2026-12-19）：win（缺省）走旧环那套判据一字未改；
    /// main = 新主线引擎，`kv-capacity` 不再是"设备池三档"（容量跟着 max-context 走、允许 auto），
    /// 共享前缀上限也不再只认 0（见 <see cref="ArgvProblem"/>）。</summary>
    internal static string? ValueProblem(string flag, string value, string backend, string engine = EngineQwen38)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return null;                     // 留空 = 不写这枚旗标 = 引擎默认
        bool main = IsNonRingEngine(engine);
        switch (flag)
        {
            case "max-context":
            case "kv-capacity":
                if (flag == "kv-capacity" && string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    // 新引擎的 auto = context-cache 按可用显存当场定容量（它自己仍硬校验 kv-capacity ≥ max-context）；
                    // 旧环那一代缺了这条会被逐字节重发打砖，所以只放 main 这一侧。
                    if (main) return null;
                    return "设备池（--kv-capacity）不接受 auto：auto 会让引擎按可用显存当场决定池子，" +
                           "而这条环的「主机池 + 设备池 ≥ 逻辑上下文」就没人算了（实测超池会逐字节重发把实例打砖）。";
                }
                if (!long.TryParse(v, out var n) || n < 1) return flag + " 必须是正整数（或留空 = 不写）";
                if (flag == "kv-capacity" && !main && n < 17920)
                    return $"设备池 {n} 太小：这条环已测下限是 4,032 token（63 页），17,920 以下会把每轮可搬回的页数压薄到未验证区。";
                return null;
            case "pending-timeout-ms":
            case "draft-tokens":
            case "device-state-slots":
                if (!long.TryParse(v, out var m)) return flag + " 必须是整数（或留空 = 不写）";
                if (flag != "device-state-slots" && m < 1) return flag + " 必须 >= 1（或留空 = 不写）";
                return null;
            case "temperature":
            case "top-p":
            case "top-k":
            case "presence-penalty":
            case "max-shared-prefixes":
            case "max-concurrency":
            case "max-pending-requests":
            case "prefill-chunk":
            case "default-max-tokens":
            case "host-kv-mib":
                if (!double.TryParse(v, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var num))
                    return flag + " 得是个数（或留空 = 不写）";
                // DEC-088 批复：原「只读」那批改判成格子，**护栏只换时机不换结论** ——
                // 这三档上限从"界面上打不开"改成"起前拒绝并说明"（对照表 WIN 那一张的最后一行）。
                // DEC-261：这三条的理由全写在旧环上（超池逐字节重发 / 这条环 57K 丢埋针 / 主机缓存环上无收益），
                // 旧判据按 `backend == BackendWin` 判而 backend 恒 WIN，误伤无环的 muse / qwen4；现统一改按 `!main`（仅 win 旧环槽判）。
                if (flag == "max-shared-prefixes" && !main && num != 0)
                    return "共享前缀上限只认 0：非 0 会让超池题面逐字节重发，把实例打砖（此后全部 503）。";
                if (!main && flag == "prefill-chunk" && num > 4096)
                    return "分块预填充不能大于 4,096：这条环实测会在 57K 题面丢埋针（两个独立进程各复现一次）。";
                if (!main && flag == "host-kv-mib" && num > 16384)
                    return "主机缓存不能大于 16,384 MiB：256K 以内实测无收益、纯吃内存。";
                return null;
            case "kv-dtype":
                return AllowedKvDtypes.Any(t => string.Equals(t, v, StringComparison.OrdinalIgnoreCase))
                    ? null : "KV 精度只能是 " + string.Join(" / ", AllowedKvDtypes);
            case "spec":
                // DEC-261：无环两槽（muse / qwen4，ninfer-all）按引擎 --help 放七档（含 none 关投机）；
                // win 旧环槽仍只认 dflash2 / mtp。
                var specs = IsNonRingEngine(engine) ? NonRingSpecs : WinSpecs;
                return specs.Any(t => string.Equals(t, v, StringComparison.OrdinalIgnoreCase))
                    ? null : "投机方式只能是 " + string.Join(" / ", specs) +
                             "（件里没那个头 = 引擎 FATAL missing component，几秒就退）";
            default: return null;
        }
    }

    // 引擎 help 里 KV 存储的全部写法（次序照 help 那行）：WIN = 用户贴的 usage，WSL = 2026-10-08 进 VM 读回的
    // `--kv-dtype bf16|int8|fp8|nvfp4|k8v4|rk8v4|rk4v4|rk4v4-e8|rk2v4-e8` —— 两代同一批。
    // **DEC-101① 起这张表只当校验白名单**：界面下拉只列 `KvChoices` 那五档（用户批掉了 bf16/int8/rk4v4/rk2v4-e8），
    // 但去掉的那四档引擎仍认 —— 老文件里手写过的照旧读得出、保存不拦（不静默丢用户的写法）。
    internal static readonly string[] AllowedKvDtypes =
        { "bf16", "int8", "fp8", "nvfp4", "k8v4", "rk8v4", "rk4v4", "rk4v4-e8", "rk2v4-e8" };
    /// <summary>WIN 那一代的投机方式白名单。原本只有 `dflash2`（老两件 gsq / swift 带的都是 dflash2 草稿头）；
    /// DEC-187 起补 `mtp`：`Qwen3.8-27B-Coder390-…-Q4MTP / Q3MTP` 两件带的是 **MTP 头**（仓库口径：MTP 与 DFlash2 互斥），
    /// 本机 2026-10-17 就是用 `--spec mtp --draft-tokens 12` 跑通的（见 D:\infer-engine\调优记录-Coder390-LynnStyle.md）。
    /// 白名单只挡"填错名字这一档"，件里真没有那个头仍由引擎自己 FATAL missing component 秒退。</summary>
    internal static readonly string[] WinSpecs = { "dflash2", "mtp" };
    /// <summary>非环两槽（muse / qwen4）的投机方式白名单：照 ninfer-all `--help` 原文 `--spec none|mtp|dmtp|dflash|dflash2|dspark|dspine`（DEC-261）。</summary>
    internal static readonly string[] NonRingSpecs = { "none", "mtp", "dmtp", "dflash", "dflash2", "dspark", "dspine" };

    /// <summary>「swift 件 × 行粒度 KV = 静默答错」这条护栏（上游禁忌文档点名的两条硬判据之一）。
    /// 行粒度 = rk* 那一族与 fp8/int8 那几档量化；k8v4/bf16 不算。</summary>
    internal static readonly string[] RowGranularKv = { "fp8", "rk8v4", "rk4v4", "rk4v4-e8", "rk2v4-e8", "int8" };

    public static bool IsRowGranularKv(string? dtype) =>
        RowGranularKv.Contains((dtype ?? "").Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>model-id 两两不同名这条判据（同名 = 引擎静默命中第一个 = 起错件）。
    /// 返回重复的那两个段名，null = 没问题。</summary>
    public static string? DuplicateModelIds(IEnumerable<Section> sections)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sections)
            if (!seen.Add(s.Name)) return s.Name;
        return null;
    }

    /// <summary>段名必须是合法 model-id（不能空、不能带空格与方括号 —— 它同时是 ini 段头与 argv 里的值）。</summary>
    public static bool UsableSectionName(string name) =>
        !string.IsNullOrWhiteSpace(name) && !name.Contains(' ') && !name.Contains('[') && !name.Contains(']');
}
