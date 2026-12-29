using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace MultiLauncher;

// Seppia 模块（第四模块，2026-12-22）—— 家底、参数拼装、端口与版本这一段。
// 位置与形态：
//   · 外部引擎 F:\Seppia\bin\seppia.exe（只拉起，不把上游代码/二进制打进仓库）；
//   · 家底 = data\config\seppia\<档名>.ini（壳写，key=value 平铺；默认档 = seppia.ini），备份在 data\backup\seppia\（留 3 份）；
//   · 多档机制保留（2026-12-29 DEC-279 / 2026-12-30 DEC-282 撤掉内置第二档）：默认档 qwen4-35b-a3b-agentic387-ud-iq4_xs，其余档按需放 <档名>.ini；
//     对外 model-id 与壳里显示一致 = 这个档名（2026-12-22 按他反馈改，不再另起短名 qwen4-35b-a3b）。
public partial class MainForm
{
    internal const string SeppiaIniFileName = "seppia.ini";
    internal const string SeppiaDefaultTag = "qwen4-35b-a3b-agentic387-ud-iq4_xs";
    internal const string SeppiaExeName = "seppia.exe";
    internal const string SeppiaIniBackupPrefix = "seppia-";
    internal const int SeppiaBackupKeep = 3;

    // ---------------- 路径与测试改道 ----------------

    internal static string DefaultSeppiaIniPath() => Path.Combine(ModuleConfigDir("seppia"), SeppiaIniFileName);

    static string? _seppiaHomeForTest;
    internal static void UseTempSeppiaHomeForTest(string dir) => _seppiaHomeForTest = dir;
    internal static bool SeppiaHomeOverriddenForTest => _seppiaHomeForTest is not null;
    static string SeppiaConfigDir() => _seppiaHomeForTest ?? ModuleConfigDir("seppia");
    internal static string SeppiaIniPath() => Path.Combine(SeppiaConfigDir(), SeppiaIniFileName);

    internal static string RealSeppiaIniBackupDir() => ModuleBackupDir("seppia");
    internal static string SeppiaBackupDir() => _seppiaHomeForTest is null
        ? RealSeppiaIniBackupDir() : Path.Combine(_seppiaHomeForTest, "backups");
    internal static List<string> ListSeppiaIniBackups() => ListBackupsIn(SeppiaBackupDir(), SeppiaIniBackupPrefix);
    internal static int TrimSeppiaIniBackups() => TrimBackupsIn(SeppiaBackupDir(), SeppiaBackupKeep, SeppiaIniBackupPrefix);

    internal static bool BackupSeppiaIni(out string? name, out string error, string? tag = null)
    {
        if (!BackupFileTo(SeppiaIniPathFor(tag), SeppiaBackupDir(), SeppiaIniBackupPrefix, out name, out error)) return false;
        TrimSeppiaIniBackups();
        return true;
    }

    internal static string SeppiaExePath(Settings s)
    {
        var dir = (s.SeppiaDir ?? "").Trim();
        return dir.Length == 0 ? "" : Path.Combine(dir, "bin", SeppiaExeName);
    }

    internal static string SeppiaTag(Settings s)
        => (s.SeppiaModel ?? "").Trim() is { Length: > 0 } t ? t : SeppiaDefaultTag;

    // ---------------- 端口 ----------------

    int SeppiaPublicPortValue()
        => int.TryParse(_txtPortSeppia.Text.Trim(), out var p) && p is >= 1 and <= 65535 ? p : 8070;

    /// <summary>内部端口选择：留空/非法/等于公开口 = 公开口 + 1；避开三模块内部口与**实际还占着**的口。</summary>
    internal static int SeppiaPortChoose(int pub, string? text, int strataInternal, int llamaInternal, int ninferInternal,
                                         int busyGw, int busySvc, int busyLlama, int busyNinfer)
    {
        bool Reserved(int x) => x == pub || x == strataInternal || x == llamaInternal || x == ninferInternal;
        bool Busy(int x) => x == busyGw || x == busySvc || x == busyLlama || x == busyNinfer;
        int v = int.TryParse((text ?? "").Trim(), out var p) && p is >= 1 and <= 65535 && p != pub ? p : pub + 1;
        if (Reserved(v) || Busy(v))
        {
            bool found = false;
            for (int cand = pub + 1; cand < pub + 40 && cand <= 65535; cand++)
            {
                if (Reserved(cand) || Busy(cand)) continue;
                v = cand;
                found = true;
                break;
            }
            if (!found) v = 0;      // 上探没找着 → 下面往下探；别把撞车的那个值原样返回
        }
        if (v is >= 1 and <= 65535) return v;
        for (int down = pub - 1; down >= 1; down--)
            if (!Reserved(down) && !Busy(down)) return down;
        return 1;
    }

    /// <summary>网关要转发的上游端口：引擎正在跑就用它**实际绑的那个口**，否则才按配置挑一个。
    /// 2026-12-23 修（他实跑：首轮请求思考完就 502）：以前把 `_seppiaActivePort` 当「忙口」传进选择器，
    /// 引擎一跑起来（8071）选择器就避开它返回 8072，网关于是往 8072 转发 → 连不上内部服务。</summary>
    internal static int SeppiaUpstreamPort(int activePort, Func<int> choose)
        => activePort is >= 1 and <= 65535 ? activePort : choose();

    int SeppiaInternalPortValue()
        => SeppiaUpstreamPort(_seppiaActivePort, () =>
        {
            var s = _config.Current;
            var p = SeppiaPortChoose(SeppiaPublicPortValue(), s.SeppiaInternalPort,
                InternalPortValue(), LlamaPortValue(), NinferInternalPortValue(),
                AnyGateway?.Port ?? 0, _serviceBindPort, _llamaActivePort, _ninferActivePort);
            // 网关可能不止一个（Strata 与 Ninfer 同时立着）：只要落点还压着任何网关端口就继续避让
            for (int guard = 0; guard < 8 && GatewayPortOn(p) != 0; guard++)
                p = SeppiaPortChoose(SeppiaPublicPortValue(), p.ToString(),
                    InternalPortValue(), LlamaPortValue(), NinferInternalPortValue(),
                    p, _serviceBindPort, _llamaActivePort, _ninferActivePort);
            return p;
        });

    int SeppiaServicePortValue() => SeppiaGatewayUp ? SeppiaInternalPortValue() : SeppiaPublicPortValue();
    bool SeppiaGatewayUp => GatewayFor(ModelEntry.BackendSeppia) is not null;
    Gateway? SeppiaGateway => GatewayFor(ModelEntry.BackendSeppia);

    internal static int SeppiaIdleMinutes(Settings s)
        => int.TryParse((s.SeppiaIdleWin ?? "").Trim(), out var m) && m > 0 ? m : 0;

    // ---------------- 命令行（纯函数） ----------------

    internal static readonly string[] SeppiaEffortValues =
        { "none", "off", "minimal", "low", "medium", "high", "xhigh", "max" };

    internal static readonly string[] SeppiaKvChoices = { "int8", "seal2" };

    /// <summary>KV 精度归一：认 int8 / seal2，其它/空白回落 int8。</summary>
    internal static string SeppiaKvValue(Settings s)
    {
        var kv = (s.SeppiaKv ?? "").Trim().ToLowerInvariant();
        return SeppiaKvChoices.Contains(kv) ? kv : "int8";
    }

    internal static string? SeppiaKvProblem(string? kv)
    {
        var t = (kv ?? "").Trim().ToLowerInvariant();
        return t.Length == 0 || SeppiaKvChoices.Contains(t)
            ? null
            : "KV 精度只能是 " + string.Join(" / ", SeppiaKvChoices) + "。";
    }

    internal static string? SeppiaCtxProblem(string? ctx, string? kv = "int8")
    {
        var t = (ctx ?? "").Trim();
        if (!int.TryParse(t, out var n)) return "要填一个正整数（KV 池 token 数，例如 524288）。";
        if (n < 1024) return "太小（至少 1024）。";
        bool seal2 = string.Equals((kv ?? "").Trim(), "seal2", StringComparison.OrdinalIgnoreCase);
        int max = seal2 ? 2097152 : 1048576;
        if (n > max)
            return seal2
                ? "seal2 KV 实跑上限 2M（2097152），再大引擎起不来（--ctx 是所有并发槽共享的池）。"
                : "int8 KV 实跑上限 1M（1048576）；要用更大上下文请把「KV 精度」切到 seal2（上限 2M）。";
        return null;
    }

    internal static string? SeppiaEffortProblem(string? effort)
    {
        var t = (effort ?? "").Trim();
        if (t.Length == 0) return null;
        return SeppiaEffortValues.Contains(t, StringComparer.OrdinalIgnoreCase)
            ? null
            : "只能填 " + string.Join(" / ", SeppiaEffortValues) + "（或留空 = 不写这枚旗标，用引擎默认）。";
    }

    /// <summary>并发数（--max-batch）：默认 1，只认 1..16 的整数（他 2026-12-22 定）。</summary>
    internal static string? SeppiaMaxBatchProblem(string? v)
    {
        var t = (v ?? "").Trim();
        if (!int.TryParse(t, out var n) || n < 1 || n > 16)
            return "并发数要填 1-16 的整数（--max-batch）。";
        return null;
    }

    static string? SeppiaNumRange(string label, string? raw, double min, double max, bool minOpen, bool maxOpen)
    {
        var t = (raw ?? "").Trim();
        if (t.Length == 0) return null;
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || double.IsNaN(d) || double.IsInfinity(d))
            return $"「{label}」要填数字（当前「{t}」）。";
        bool lowOk = minOpen ? d > min : d >= min;
        bool highOk = maxOpen ? d < max : d <= max;
        if (!lowOk || !highOk)
            return $"「{label}」超出范围：允许 {(minOpen ? "(" : "[")}{min}..{max}{(maxOpen ? ")" : "]")}（当前 {t}）。";
        return null;
    }

    /// <summary>采样六格的数值校验（空白 = 不写这枚旗标；填了就必须落在引擎认的范围内）。</summary>
    internal static string? SeppiaSamplingProblem(Settings s)
    {
        if (SeppiaNumRange("temperature", s.SeppiaTemperature, 0, 2, false, false) is { } a) return a;
        if (SeppiaNumRange("top-p", s.SeppiaTopP, 0, 1, true, false) is { } b) return b;
        var topk = (s.SeppiaTopK ?? "").Trim();
        if (topk.Length > 0 && (!int.TryParse(topk, out var k) || k < 0))
            return $"「top-k」要填非负整数（当前「{topk}」）。";
        if (SeppiaNumRange("min-p", s.SeppiaMinP, 0, 1, false, false) is { } c) return c;
        if (SeppiaNumRange("presence-penalty", s.SeppiaPresence, -2, 2, false, false) is { } d) return d;
        if (SeppiaNumRange("repeat-penalty", s.SeppiaRepeatPenalty, 0, double.MaxValue, true, false) is { } e) return e;
        return null;
    }

    /// <summary>壳钉死的每轮最大草稿数（`--draft-tokens`）。状态栏 MTP 接受率按「每轮接受数 ÷ 这个设置值」算（2026-12-23 他拍的口径）。</summary>
    internal const int SeppiaDraftTokens = 7;

    // 固定参数归壳管：附加参数里再写一遍会顶掉壳钉死的安全值（drafter=int8 / ple-io ram / kv-host-budget 6gb…）。
    internal static readonly string[] SeppiaGuardedFlags =
    {
        "--ple-io", "--kv-host-budget", "--drafter", "--drafter-path", "--draft-tokens", "--quant",
        "--vision", "--ctx", "--embed-host", "--vram-budget", "--port", "--model-id", "--default-effort", "--host",
        "--api-key", "--max-batch", "--temperature", "--top-p", "--top-k", "--min-p", "--presence-penalty", "--repeat-penalty",
    };

    internal static string? SeppiaExtraArgsProblem(string? extra)
    {
        var text = (extra ?? "").Trim();
        if (text.Length == 0) return null;
        foreach (var tok in text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var flag = tok.Split('=', 2)[0].Trim();
            if (string.Equals(flag, "serve", StringComparison.OrdinalIgnoreCase))
                return "附加参数里不能再写 serve（子命令由壳拼）。";
            if (SeppiaGuardedFlags.Contains(flag, StringComparer.OrdinalIgnoreCase))
                return "附加参数里不能写 " + flag + "：这枚归壳管（固定安全值，写在 SeppiaArgv 里）。";
        }
        return null;
    }

    /// <summary>Seppia 起服务的完整参数表（纯函数，自检直接断言）。次序 = serve + 模型文件 + 固定安全旗标 +
    /// 视觉（可关）+ 上下文 + 壳钉死项 + 端口/模型名 + 思考档（可空）+ 附加参数（末尾原样追加）。</summary>
    internal static List<string> SeppiaArgv(Settings s, int port)
    {
        var kv = SeppiaKvValue(s);
        var list = new List<string>
        {
            "serve", (s.SeppiaModelPath ?? "").Trim(),
            "--ple-io", SeppiaPleIoValue(s),
            "--kv-host-budget", "6gb",
            "--drafter", "hybrid",
            "--drafter-path", (s.SeppiaDrafterPath ?? "").Trim(),
            "--draft-tokens", SeppiaDraftTokens.ToString(),
            "--quant", s.SeppiaVision ? $"kv={kv},drafter=int8,vision=w4a8" : $"kv={kv},drafter=int8",
        };
        if (s.SeppiaVision)
        {
            list.Add("--vision");
            list.Add((s.SeppiaVisionPath ?? "").Trim());
        }
        list.Add("--ctx");
        list.Add((s.SeppiaCtx ?? "").Trim());
        list.Add("--embed-host");
        list.Add("--vram-budget");
        list.Add("auto");
        void AddIf(string flag, string? val)
        {
            var v = (val ?? "").Trim();
            if (v.Length == 0) return;
            list.Add(flag);
            list.Add(v);
        }
        AddIf("--temperature", s.SeppiaTemperature);
        AddIf("--top-p", s.SeppiaTopP);
        AddIf("--top-k", s.SeppiaTopK);
        AddIf("--min-p", s.SeppiaMinP);
        AddIf("--presence-penalty", s.SeppiaPresence);
        AddIf("--repeat-penalty", s.SeppiaRepeatPenalty);
        list.Add("--max-batch");
        list.Add(string.IsNullOrWhiteSpace(s.SeppiaMaxBatch) ? "1" : s.SeppiaMaxBatch.Trim());
        list.Add("--port");
        list.Add(port.ToString());
        list.Add("--model-id");
        list.Add(SeppiaTag(s));
        var effort = (s.SeppiaEffort ?? "").Trim();
        if (effort.Length > 0)
        {
            list.Add("--default-effort");
            list.Add(effort);
        }
        // 与 Strata / llama / Ninfer 同一条 API Key 口径（DEC-165②）：壳里设了 key 就交给引擎守内部口，
        // 网关转发的 Authorization / x-api-key 原样带过去；空 = 不写这枚旗标（本机免鉴权）。
        var apiKey = (s.ApiKey ?? "").Trim();
        if (apiKey.Length > 0)
        {
            list.Add("--api-key");
            list.Add(apiKey);
        }
        var extra = (s.SeppiaExtraArgs ?? "").Trim();
        if (extra.Length > 0)
            list.AddRange(extra.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        return list;
    }

    /// <summary>起前校验（返回 null = 放行）。逐条点名缺什么，不让引擎起几秒才退。</summary>
    internal static string? SeppiaPreflight(Settings s, int port)
    {
        if (port is < 1 or > 65535) return "端口不是 1-65535 的整数：" + port;
        var dir = (s.SeppiaDir ?? "").Trim();
        if (dir.Length == 0) return "Seppia 目录没填（设置页 Seppia 节「目录」）。";
        var exe = SeppiaExePath(s);
        if (!File.Exists(exe))
            return "找不到引擎可执行：" + exe + "\n\n到设置页 Seppia 节核对「目录」（应为含 bin\\seppia.exe 的那一层）。";
        var model = (s.SeppiaModelPath ?? "").Trim();
        if (model.Length == 0) return "模型文件没填（设置页 Seppia 节「模型文件」）。";
        if (!File.Exists(model)) return "找不到模型文件：" + model;
        if (SeppiaSplitShardsProblem(model) is { } shardErr) return shardErr;
        var drafter = (s.SeppiaDrafterPath ?? "").Trim();
        if (drafter.Length == 0) return "草稿模型目录没填（设置页 Seppia 节「草稿模型目录」）。";
        if (!Directory.Exists(drafter) && !File.Exists(drafter)) return "找不到草稿模型目录：" + drafter;
        if (s.SeppiaVision)
        {
            var vision = (s.SeppiaVisionPath ?? "").Trim();
            if (vision.Length == 0) return "视觉文件没填（或到设置页关掉「视觉」）。";
            if (!File.Exists(vision)) return "找不到视觉文件：" + vision + "\n\n把它放到该路径，或在设置页关掉「视觉」。";
        }
        if (SeppiaKvProblem(s.SeppiaKv) is { } kvErr) return "「KV 精度」这一格：" + kvErr;
        if (SeppiaPleIoProblem(s.SeppiaPleIo) is { } pleErr) return "PLE I/O：" + pleErr;
        if (SeppiaCtxProblem(s.SeppiaCtx, SeppiaKvValue(s)) is { } ctxErr) return "「上下文」这一格：" + ctxErr;
        if (SeppiaEffortProblem(s.SeppiaEffort) is { } effErr) return "「思考深度」这一格：" + effErr;
        if (SeppiaMaxBatchProblem(s.SeppiaMaxBatch) is { } mbErr) return mbErr;
        if (SeppiaSamplingProblem(s) is { } sampErr) return sampErr;
        if (SeppiaExtraArgsProblem(s.SeppiaExtraArgs) is { } extraErr) return extraErr;
        return null;
    }

    // ---------------- 家底：按档分文件的读 / 写 / 备份 ----------------

    Dictionary<string, string> _seppiaEffective = new(StringComparer.OrdinalIgnoreCase);
    string _seppiaLoadedTag = "";
    string _seppiaIniStamp = "";

    internal string SeppiaIniStamp(string? tag = null)
    {
        try
        {
            var p = SeppiaIniPathFor(tag);
            if (!File.Exists(p)) return "missing";
            var fi = new FileInfo(p);
            return "f:" + fi.LastWriteTimeUtc.Ticks + ":" + fi.Length;
        }
        catch { return ""; }
    }

    void LoadSeppiaIntoCurrent()
    {
        var s = _config.Current;
        var tag = SeppiaTag(s);
        ApplySeppiaDefaultsForTag(s, tag);
        SeppiaIni.LoadInto(s, SeppiaIniPathFor(tag));
        _seppiaEffective = SeppiaIni.ValuesOf(s);
        _seppiaLoadedTag = s.SeppiaModel;
        _seppiaIniStamp = SeppiaIniStamp(s.SeppiaModel);
        SyncSeppiaBaselineFromRecord();
    }

    /// <summary>把 seppia.ini 读进来的那一档同步成「磁盘上那一份参数」（_savedParams）——
    /// 构造时 MirrorSavedParams 早于家底装载；不同步的话设置页保存用 ForDisk 会把 seppia.ini 写回出厂默认
    /// （比如把已存的 ctx=1048576 冲回 524288），关窗待确认明细也会平白列出假改动。</summary>
    void SyncSeppiaBaselineFromRecord()
    {
        var s = _config.Current;
        _savedParams.SeppiaModel = s.SeppiaModel;
        _savedParams.SeppiaModelPath = s.SeppiaModelPath;
        _savedParams.SeppiaDrafterPath = s.SeppiaDrafterPath;
        _savedParams.SeppiaVisionPath = s.SeppiaVisionPath;
        _savedParams.SeppiaCtx = s.SeppiaCtx;
        _savedParams.SeppiaKv = s.SeppiaKv;
        _savedParams.SeppiaEffort = s.SeppiaEffort;
        _savedParams.SeppiaPleIo = s.SeppiaPleIo;
        _savedParams.SeppiaVision = s.SeppiaVision;
        _savedParams.SeppiaExtraArgs = s.SeppiaExtraArgs;
        _savedParams.SeppiaTemperature = s.SeppiaTemperature;
        _savedParams.SeppiaTopP = s.SeppiaTopP;
        _savedParams.SeppiaTopK = s.SeppiaTopK;
        _savedParams.SeppiaMinP = s.SeppiaMinP;
        _savedParams.SeppiaPresence = s.SeppiaPresence;
        _savedParams.SeppiaRepeatPenalty = s.SeppiaRepeatPenalty;
        _savedParams.SeppiaMaxBatch = s.SeppiaMaxBatch;
    }

    /// <summary>首启安顿家底（缺才建：默认档 seppia.ini），并把选中档读进 Settings 载体与生效基线。</summary>
    internal bool EnsureSeppiaIni(out string note)
    {
        note = "";
        var path = SeppiaIniPath();
        var created = false;
        try
        {
            if (!File.Exists(path))
            {
                WriteSeppiaIniAtomically(path, _config.Current);
                created = true;
            }
        }
        catch (Exception ex)
        {
            LogP("Seppia 家底没能就位：" + ex.Message);
            LoadSeppiaIntoCurrent();
            return false;
        }
        LoadSeppiaIntoCurrent();
        if (created) note = "Seppia 家底已就位（默认配置）：" + path;
        return true;
    }

    /// <summary>按选中模型把对应档的家底读上界面（口径同 ApplyNinferRecord / ApplyLlamaRecord）。</summary>
    internal bool ApplySeppiaRecord(string tag)
    {
        tag = (tag ?? "").Trim();
        if (tag.Length == 0) tag = SeppiaDefaultTag;
        var s = CollectSettings();
        ApplySeppiaDefaultsForTag(s, tag);   // 先复位到本档出厂值，再让文件覆盖（缺键不继承上一档内存值）
        var path = SeppiaIniPathFor(tag);
        SeppiaIni.LoadInto(s, path);
        _seppiaEffective = SeppiaIni.ValuesOf(s);
        _seppiaLoadedTag = tag;
        _seppiaIniStamp = SeppiaIniStamp(tag);     // 刚按文件重读过：戳要跟上，否则下一次启动又会判"变了"再盖一遍界面草稿
        _config.Current.SeppiaModel = tag;
        _config.Current.SeppiaModelPath = s.SeppiaModelPath;
        _config.Current.SeppiaDrafterPath = s.SeppiaDrafterPath;
        _config.Current.SeppiaVisionPath = s.SeppiaVisionPath;
        _config.Current.SeppiaCtx = s.SeppiaCtx;
        _config.Current.SeppiaKv = s.SeppiaKv;
        _config.Current.SeppiaEffort = s.SeppiaEffort;
        _config.Current.SeppiaPleIo = s.SeppiaPleIo;
        _config.Current.SeppiaVision = s.SeppiaVision;
        _config.Current.SeppiaExtraArgs = s.SeppiaExtraArgs;
        _config.Current.SeppiaTemperature = s.SeppiaTemperature;
        _config.Current.SeppiaTopP = s.SeppiaTopP;
        _config.Current.SeppiaTopK = s.SeppiaTopK;
        _config.Current.SeppiaMinP = s.SeppiaMinP;
        _config.Current.SeppiaPresence = s.SeppiaPresence;
        _config.Current.SeppiaRepeatPenalty = s.SeppiaRepeatPenalty;
        _config.Current.SeppiaMaxBatch = s.SeppiaMaxBatch;
        SyncSeppiaBaselineFromRecord();
        ApplySettings(s);
        RefreshSeppiaTips();
        return true;
    }

    /// <summary>拉起前比一次当前档家底的版本戳：手改过就重读（没改 = 一个字节都不读，界面草稿照旧参与手动启动）。</summary>
    internal bool ReloadSeppiaRecordIfChanged()
    {
        var tag = SeppiaTag(_config.Current);
        var stamp = SeppiaIniStamp(tag);
        if (stamp.Length == 0 || stamp == _seppiaIniStamp) return false;
        _seppiaIniStamp = stamp;
        ApplySeppiaRecord(tag);
        return true;
    }

    /// <summary>把 Settings 当前那档写进它的家底文件（内容没变 = 一个字节都不写、也不留无谓备份）。</summary>
    internal bool WriteSeppiaIniIfChanged(Settings s, out string detail, out string error)
    {
        detail = ""; error = "";
        var changes = SeppiaIni.Diff(_seppiaEffective, s);
        if (changes.Count == 0) return false;
        var path = SeppiaIniPathFor(SeppiaTag(s));
        try
        {
            if (File.Exists(path) && !BackupSeppiaIni(out _, out error, SeppiaTag(s)))
            {
                error = "备份没做成，这次不写：" + error;
                return false;
            }
            WriteSeppiaIniAtomically(path, s);
            _seppiaEffective = SeppiaIni.ValuesOf(s);
            _seppiaIniStamp = SeppiaIniStamp(SeppiaTag(s));
            detail = string.Join("、", changes);
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    internal List<string> SeppiaPendingChanges(Settings s) => SeppiaIni.Diff(_seppiaEffective, s);
    internal string SeppiaBaselineCtxForTest => _savedParams.SeppiaCtx;
    internal string SeppiaBaselineMaxBatchForTest => _savedParams.SeppiaMaxBatch;
    internal string SeppiaCurrentTagForTest => SeppiaTag(_config.Current);
    internal string SeppiaCurrentPleIoForTest => _config.Current.SeppiaPleIo;
    internal string SeppiaCurrentModelPathForTest => _config.Current.SeppiaModelPath;

    /// <summary>主窗「保存」里 Seppia 那一步：把与生效基线不一样的键写进 seppia.ini。</summary>
    internal SegWrite SaveSeppiaSectionEdits(out string detail)
    {
        detail = "";
        if (WriteSeppiaIniIfChanged(_config.Current, out detail, out var err))
        {
            LogP($"已写入 seppia.ini：{detail}（已备份，现有 {ListSeppiaIniBackups().Count} 份）");
            return SegWrite.Wrote;
        }
        if (err.Length > 0)
        {
            LogP("写 seppia.ini 失败：" + err);
            Toast.Show(this, "没写进配置文件：" + err, Toast.Kind.Error);
            detail = "";
            return SegWrite.Failed;
        }
        return SegWrite.Nothing;
    }

    internal void RevealSeppiaIni()
    {
        var p = SeppiaIniPathFor(SeppiaTag(_config.Current));
        if (!File.Exists(p))
        {
            LogP("模型配置不在：" + p + "（点一次「保存」或重启会生成默认配置）");
            Toast.Show(this, "模型配置不在", Toast.Kind.Warn);
            return;
        }
        RevealInExplorer(p);
        LogP("$ 定位模型配置：" + p);
    }

    internal void RestoreSeppiaIniFromBackup()
    {
        var snaps = ListSeppiaIniBackups();
        if (snaps.Count == 0)
        {
            LogP("还没有配置备份（壳每次要写 Seppia 家底之前才存一份），没什么可恢复。");
            Toast.Show(this, "还没有配置备份", Toast.Kind.Info);
            return;
        }
        var target = SeppiaIniPathFor(SeppiaTag(_config.Current));
        var name = Path.GetFileName(target);
        string? pick = snaps.Count == 1 ? snaps[0] : Dialogs.PickSnapshot(this, snaps, 0);
        if (pick is null) return;
        if (Dialogs.Confirm(this, "恢复 Seppia 的配置",
                "会用这份备份覆盖现在的 " + name + "：\n" + pick + "\n\n" +
                "你现在文件里的改动会被替换（替换前会先存一份新备份，所以这一步也退得回去）。",
                null, yes: "覆盖", no: "取消", danger: true) != DialogResult.Yes) return;
        if (!File.Exists(target))
        {
            LogP("恢复没做：先找到现在的家底再说（" + target + " 不在）。");
            Toast.Show(this, "现在的 " + name + " 不在，恢复取消", Toast.Kind.Warn);
            return;
        }
        var bak = Path.Combine(SeppiaBackupDir(), pick);
        if (!File.Exists(bak))
        {
            LogP("恢复没做：列表里那一份已经不在了（" + pick + "）。");
            Toast.Show(this, "那一份备份不在了，恢复取消", Toast.Kind.Warn);
            return;
        }
        if (string.Equals(Sha256FileOrEmpty(bak), Sha256FileOrEmpty(target), StringComparison.OrdinalIgnoreCase)
            && Sha256FileOrEmpty(bak).Length > 0)
        {
            LogP("恢复没做：现在这份 " + name + " 与 " + pick + " 逐字节相同，什么都不用换。");
            Toast.Show(this, "现在这份就是要恢复的那一份，不用恢复", Toast.Kind.Info);
            return;
        }
        var deduped = DedupeBackupsByContent(SeppiaBackupDir(), SeppiaIniBackupPrefix);
        if (deduped > 0) LogP($"恢复前先按内容去重删掉 {deduped} 份重复备份");
        if (!BackupBeforeRestore(target, SeppiaBackupDir(), SeppiaIniBackupPrefix, out _, out var berr, out _))
        {
            LogP("备份没做成，恢复取消：" + berr);
            Toast.Show(this, "备份没做成，恢复取消", Toast.Kind.Error);
            return;
        }
        try
        {
            File.Copy(bak, target, overwrite: true);
            TrimSeppiaIniBackups();
        }
        catch (Exception ex)
        {
            LogP("恢复失败：" + ex.Message);
            Toast.Show(this, "恢复失败：" + ex.Message, Toast.Kind.Error);
            return;
        }
        ApplySeppiaRecord(SeppiaTag(_config.Current));   // 先把恢复后的家底读进 Settings，再按它重扫就绪态
        RefreshModels(SeppiaKey);
        LogP($"已从备份 {pick} 恢复 {name}（服务在跑的话要「停止 → 启动」才落到进程）");
        Toast.Show(this, "已恢复：" + pick, Toast.Kind.Ok);
    }

    // ---------------- 扫描（每档一份家底） ----------------

    List<ModelEntry> _seppiaModels = new();

    List<ModelEntry> ScanSeppiaModels() => ScanSeppiaModelsFor(_config.Current);
    internal static List<ModelEntry> ScanSeppiaModelsForTest(Settings s) => ScanSeppiaModelsFor(s);

    static (bool Ready, string Note) SeppiaRecordReadiness(Settings s)
    {
        var modelPath = (s.SeppiaModelPath ?? "").Trim();
        var drafter = (s.SeppiaDrafterPath ?? "").Trim();
        var vision = (s.SeppiaVisionPath ?? "").Trim();
        if (modelPath.Length == 0) return (false, "没填模型文件");
        if (!File.Exists(modelPath)) return (false, "模型文件不存在：" + modelPath);
        if (SeppiaSplitShardsProblem(modelPath) is { } shardErr) return (false, shardErr);
        if (drafter.Length == 0) return (false, "没填草稿模型目录");
        if (!Directory.Exists(drafter) && !File.Exists(drafter)) return (false, "草稿模型目录不存在：" + drafter);
        if (s.SeppiaVision && (vision.Length == 0 || !File.Exists(vision)))
            return (false, vision.Length == 0 ? "没填视觉文件（或关掉视觉）" : "视觉文件不存在：" + vision);
        return (true, "");
    }

    static List<ModelEntry> ScanSeppiaModelsFor(Settings s)
    {
        var curTag = SeppiaTag(s);
        var tags = SeppiaProfileTags();
        if (tags.Count == 0) tags.Add(curTag);   // 家底还没建：按当前 Settings 兜底（自检与此同口径）
        var list = new List<ModelEntry>();
        foreach (var tag in tags)
        {
            Settings one;
            if (string.Equals(tag, curTag, StringComparison.OrdinalIgnoreCase))
            {
                one = s;
            }
            else
            {
                one = s.Clone();
                ApplySeppiaDefaultsForTag(one, tag);
                SeppiaIni.LoadInto(one, SeppiaIniPathFor(tag));
            }
            var (ready, note) = SeppiaRecordReadiness(one);
            list.Add(new ModelEntry(tag, SeppiaIniPathFor(tag), tag, ready, note) { Backend = ModelEntry.BackendSeppia });
        }
        return list;
    }

    // ---------------- 版本（无自动更新链；读 seppia.exe --version） ----------------

    static readonly Dictionary<string, string> _seppiaVersionCache = new(StringComparer.OrdinalIgnoreCase);
    static readonly object _seppiaVersionCacheGate = new();

    internal static string SeppiaVersionLineCached(string exePath)
    {
        if (VersionProbeDisabledForTest) return "";
        if (exePath.Length == 0 || !File.Exists(exePath)) return "";
        string key;
        try
        {
            var fi = new FileInfo(exePath);
            key = exePath + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
        }
        catch { return ""; }
        lock (_seppiaVersionCacheGate)
        {
            if (_seppiaVersionCache.TryGetValue(key, out var hit)) return hit;
        }
        var line = ProbeExeVersionLine(exePath);
        lock (_seppiaVersionCacheGate)
        {
            if (_seppiaVersionCache.Count > 32) _seppiaVersionCache.Clear();
            _seppiaVersionCache[key] = line;
        }
        return line;
    }

    internal string SeppiaVersionForSettings()
    {
        var s = _config.Current;
        var exe = SeppiaExePath(s);
        if (exe.Length == 0 || !File.Exists(exe)) return "引擎不在：" + s.SeppiaDir;
        var line = SeppiaVersionLineCached(exe);
        if (line.Length > 0) return line;
        return VersionProbeDisabledForTest ? "未读（自检/出图期间不跑引擎 --version）" : "读不到版本（--version 没答）";
    }

    void RefreshSeppiaTips()
    {
        Tip.Set(_txtModelName, "Seppia 侧：多档并存（卡3 下拉切换），对外 model-id 就是壳里显示的档名（只展示，不可编辑）");
        Tip.Set(_txtContext, "Seppia 的 --ctx（所有并发槽共享的 KV 池上限，默认 524288）；改了写进当前档的家底 ini");
        Tip.Set(_cboKvSeppia, "KV 精度：int8（默认，实跑上限 1M）/ seal2（2-bit，约省 3.3× KV 显存，上限 2M；Agentic387 质量未验收）");
        Tip.Set(_cboSeppiaReasoning, "Seppia 的 --default-effort（none/off/minimal/low/medium/high/xhigh/max）；留空 = 不写这枚旗标");
        Tip.Set(_txtPortSeppia, "公开端口（Seppia 默认 8070）：客户端连的就是它；壳网关守这个口，引擎跑内部口");
        Tip.Set(_txtExtra, "原样追加到 seppia 命令行末尾（按空白切分）；固定安全旗标（--port/--quant/--drafter 等）会被护栏拦下");
        Tip.Set(_swSeppiaVision, "视觉：开 = 传 --vision 与 vision=w4a8；关 = 不传，也不检查 mmproj 文件");
        Tip.Set(_txtSeppiaTemperature, "服务级默认温度（--temperature [0,2]）；留空 = 不写，用引擎默认");
        Tip.Set(_txtSeppiaTopP, "服务级默认 top-p（--top-p (0,1]）；留空 = 不写");
        Tip.Set(_txtSeppiaTopK, "服务级默认 top-k（--top-k 整数，0 = off）；留空 = 不写");
        Tip.Set(_txtSeppiaMinP, "服务级默认 min-p（--min-p [0,1]）；留空 = 不写");
        Tip.Set(_txtSeppiaPresence, "服务级默认 presence-penalty（--presence-penalty [-2,2]）；留空 = 不写");
        Tip.Set(_txtSeppiaRepeatPenalty, "服务级默认 repeat-penalty（--repeat-penalty >0，1 = off）；留空 = 不写");
        Tip.Set(_txtSeppiaMaxBatch, "同时接几条请求（--max-batch，1-16，默认 1）；所有并发槽共享 --ctx 这个 KV 池");
    }
}
