using System.Text.RegularExpressions;

namespace MultiLauncher;

// Seppia 日志的界面整理（2026-12-23，他反馈「日志看起来太乱了，过滤/整理/保留关键信息」）。
// 只改**界面显示**（FilterDebugInfo 开着时）：日志文件与内存历史仍存引擎原文（DEC-163 口径）；
// 关掉「调试信息过滤」= 看到全量原文。规则只认实测日志里确认过的形状，别乱滤错误行。
public partial class MainForm
{
    readonly SeppiaLogMerger _seppiaLogMerger = new();

    /// <summary>把实时配对缓冲里超时没配上的行吐出去（5 秒定时拍 / 引擎退出时调；只写当前页）。
    /// <paramref name="all"/> = true 时不等超时、全部刷出（引擎退出用）。</summary>
    internal void FlushSeppiaLogPending(bool all = false)
    {
        if (IsDisposed || _activeModule != "seppia" || !_config.Current.FilterDebugInfo) return;
        _seppiaLogMerger.Flush(all ? DateTime.MaxValue : DateTime.Now, all ? 0 : SeppiaLogMerger.PairTimeoutSeconds,
            AppendShownLogLine);
    }

    static readonly Regex SeppiaEngineLevel = new(
        @"^(?:\[\d{2}:\d{2}:\d{2}(?:\.\d+)?\]\s*)?\[(info|warn|warning|error|debug|trace)\]\s*(.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>剥掉引擎自带时间戳与 `[info]`/`[warn]`… 级别标签，返回正文（level = 小写级别，没有则 null）。
    /// 界面摘要与 chat/perf 配对共用这一条，别各剥各的。</summary>
    internal static string SeppiaLogBody(string text, out string? level)
    {
        var t = (text ?? "").Trim();
        level = null;
        if (t.Length == 0) return "";
        var m = SeppiaEngineLevel.Match(t);
        if (m.Success)
        {
            level = m.Groups[1].Value.ToLowerInvariant();
            t = m.Groups[2].Value.Trim();
        }
        return t;
    }

    /// <summary>把 Seppia 通道的一行整理成界面显示的一行；返回空串 = 界面不显示（文件/历史仍有原文）。</summary>
    internal static string SeppiaLogForUi(string text)
    {
        var t = SeppiaLogBody(text, out var level);
        if (t.Length == 0) return "";

        // 警告 / 错误永远留（只去掉引擎自己的时间戳与冗余标签；前缀仍用引擎原词，不翻译）
        if (t.StartsWith("[seppia:perf:warn]", StringComparison.OrdinalIgnoreCase))
        {
            var warn = t["[seppia:perf:warn]".Length..].Trim();
            return "[warn] " + warn;
        }
        if (level is "warn" or "warning") return "[warn] " + t;
        if (level == "error") return "[error] " + t;

        // 每个请求的 4 行：start/request 是重复台账，隐藏；chat 与 perf 各收成一行（perf 保留 prefill/decode/vram 等关键数）
        if (t.StartsWith("[seppia:perf]", StringComparison.OrdinalIgnoreCase)) return SeppiaPerfSummary(t);
        if (t.StartsWith("start id=", StringComparison.Ordinal)) return "";
        if (t.StartsWith("request id=", StringComparison.Ordinal)) return "";
        if (t.StartsWith("chat id=", StringComparison.Ordinal)) return SeppiaChatSummary(t);

        // 启动横幅：model / gpu / drafter 留成三行（去掉 ASCII 前缀，标签保持原词）；sfumato / listen / license 由壳自己的就绪行与状态栏承接
        if (TrySeppiaBanner(t, out var key, out var rest))
        {
            return key is "model" or "gpu" or "drafter" ? key + " " + rest : "";
        }

        // 其余引擎 [info]（加载阶段 moe-host/moe-cache/PLE/dflash2/engine pool/sampling defaults/ready…）界面不显示
        if (level is not null) return "";

        // 壳自己的网关行：Seppia 只有固定一个模型，界面把重复的长 model 括号收掉
        if (t.StartsWith("网关收到 ", StringComparison.Ordinal))
        {
            int i = t.IndexOf("（model=", StringComparison.Ordinal);
            if (i >= 0)
            {
                int j = t.IndexOf('）', i);
                if (j > i) t = (t[..i] + t[(j + 1)..]).Trim();
            }
        }
        return t;
    }

    /// <summary>把引擎 `chat id=… prompt=… completion=… finish=… queued_s=… ttft_s=… tok_s=…` 去掉长 id，
    /// 只留 prompt / completion / finish / tok_s（ttft 与 perf 的 prefill 同值、queued_s 通常 0 → 不再每条重复）。</summary>
    static string SeppiaChatSummary(string t)
    {
        string prompt = "", completion = "", finish = "", tokS = "";
        foreach (var part in t.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("prompt=", StringComparison.Ordinal)) prompt = part["prompt=".Length..];
            else if (part.StartsWith("completion=", StringComparison.Ordinal)) completion = part["completion=".Length..];
            else if (part.StartsWith("finish=", StringComparison.Ordinal)) finish = part["finish=".Length..];
            else if (part.StartsWith("tok_s=", StringComparison.Ordinal)) tokS = part["tok_s=".Length..];
        }
        var parts = new List<string>();
        if (prompt.Length > 0) parts.Add("prompt=" + prompt);
        if (completion.Length > 0) parts.Add("completion=" + completion);
        if (finish.Length > 0) parts.Add("finish=" + finish);
        if (tokS.Length > 0) parts.Add("tok_s=" + tokS);
        return parts.Count == 0 ? t : "chat " + string.Join(" ", parts);
    }

    /// <summary>`[seppia:perf]` 的按需片段（2026-12-23 他嫌每条都带全套太长；同日再反馈 prefill/decode 原先是耗时，
    /// 改成与其他模块日志同形的 token 数 + 速度：`prefill 133 tokens (2293.1 tok/s)`，速度 = prefilled/prefill 秒、generated/decode 秒）。
    /// 只有「非默认 / 值得看」的才追加 —— `kv=` 非 int8、`reuse=` 非 none、`accept=` 低于 1.0、`vram=` 用量 ≥97%。
    /// ttft 与 prefill 同值、total ≈ prefill+decode、reused 随 reuse 看；decode_graph/spec_graph/... 开关台账全藏。
    /// includeDecode=false 时去掉 decode 段 —— chat+perf 合并成一行时用（decode 与 completion/tok_s 重复）。</summary>
    static List<string> SeppiaPerfParts(string t, bool includeDecode)
    {
        var body = t["[seppia:perf]".Length..].Trim();
        string kv = "", reuse = "", accept = "", prefilled = "", generated = "", prefill = "", decode = "", vram = "";
        foreach (var part in body.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("kv_format=", StringComparison.Ordinal)) kv = part["kv_format=".Length..];
            else if (part.StartsWith("reuse=", StringComparison.Ordinal)) reuse = part["reuse=".Length..];
            else if (part.StartsWith("accept=", StringComparison.Ordinal)) accept = part["accept=".Length..];
            else if (part.StartsWith("prefilled=", StringComparison.Ordinal)) prefilled = part["prefilled=".Length..];
            else if (part.StartsWith("generated=", StringComparison.Ordinal)) generated = part["generated=".Length..];
            else if (part.StartsWith("prefill=", StringComparison.Ordinal)) prefill = part["prefill=".Length..];
            else if (part.StartsWith("decode=", StringComparison.Ordinal)) decode = part["decode=".Length..];
            else if (part.StartsWith("vram=", StringComparison.Ordinal)) vram = part["vram=".Length..];
        }
        var parts = new List<string>();
        if (kv.Length > 0 && !string.Equals(kv, "int8", StringComparison.OrdinalIgnoreCase)) parts.Add("kv=" + kv);
        if (reuse.Length > 0 && !string.Equals(reuse, "none", StringComparison.OrdinalIgnoreCase)) parts.Add("reuse=" + reuse);
        var acceptNum = accept.Split('/')[0];
        if (double.TryParse(acceptNum, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var acc) && acc < 1.0)
            parts.Add("accept=" + accept);
        var pre = SeppiaPerfStage("prefill", prefilled, prefill);
        if (pre.Length > 0) parts.Add(pre);
        if (includeDecode)
        {
            var dec = SeppiaPerfStage("decode", generated, decode);
            if (dec.Length > 0) parts.Add(dec);
        }
        if (SeppiaVramNearFull(vram)) parts.Add("vram=" + vram);
        return parts;
    }

    static string SeppiaPerfSummary(string t)
    {
        var parts = SeppiaPerfParts(t, includeDecode: true);
        return parts.Count == 0 ? "" : "perf " + string.Join(" ", parts);
    }

    // ---------------- chat + perf 合并（2026-12-23 他：两行像，合成一行、优先保留 chat） ----------------
    // chat 行的 completion / ttft_s 与 perf 行的 generated / prefill 秒同源（实测 0.641 vs 0.643 差 2ms 以内），
    // 用这两个数配对 —— perf 行不带请求 id、两条到达顺序也不固定，不能按"相邻两行"硬拼（并发会错配）。

    internal readonly record struct SeppiaChatInfo(int? Completion, double? TtftSec);
    internal readonly record struct SeppiaPerfInfo(int? Generated, double? PrefillSec);

    internal static SeppiaChatInfo SeppiaChatFields(string body)
    {
        int? completion = null; double? ttft = null;
        foreach (var part in body.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("completion=", StringComparison.Ordinal)
                && int.TryParse(part["completion=".Length..], out var c)) completion = c;
            else if (part.StartsWith("ttft_s=", StringComparison.Ordinal)
                && double.TryParse(part["ttft_s=".Length..], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var t)) ttft = t;
        }
        return new(completion, ttft);
    }

    internal static SeppiaPerfInfo SeppiaPerfFields(string body)
    {
        int? generated = null; double? prefill = null;
        foreach (var part in body.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("generated=", StringComparison.Ordinal)
                && int.TryParse(part["generated=".Length..], out var g)) generated = g;
            else if (part.StartsWith("prefill=", StringComparison.Ordinal)
                && double.TryParse(part["prefill=".Length..].TrimEnd('s'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var p)) prefill = p;
        }
        return new(generated, prefill);
    }

    internal static bool SeppiaChatPerfMatch(SeppiaChatInfo chat, SeppiaPerfInfo perf)
        => chat.Completion is { } c && perf.Generated is { } g && c == g
           && chat.TtftSec is { } t && perf.PrefillSec is { } p && Math.Abs(t - p) < 0.01;

    /// <summary>chat 行 + perf 行 → 一行（chat 为主，追加 perf 的独有部分：按需 kv/reuse/accept + prefill 的 token 数与速度 + 按需 vram）。
    /// decode 段与 chat 的 completion/tok_s 重复，不并入。</summary>
    internal static string SeppiaMergedLine(string chatRaw, string perfRaw)
    {
        var chat = SeppiaChatSummary(SeppiaLogBody(chatRaw, out _));
        var extra = SeppiaPerfParts(SeppiaLogBody(perfRaw, out _), includeDecode: false);
        return extra.Count == 0 ? chat : chat + " " + string.Join(" ", extra);
    }

    /// <summary>一档的 token 数 + 速度（与其他模块日志同形：`133 tokens (2293.1 tok/s)`，速度保留 1 位小数）。
    /// 秒数或 token 数缺 / 为 0 时退回能拿到的那一项（只剩时间就写原时间字面，别编一个速度出来）。</summary>
    static string SeppiaPerfStage(string name, string tokens, string seconds)
    {
        const System.Globalization.NumberStyles F = System.Globalization.NumberStyles.Float;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var secText = seconds.TrimEnd('s');
        bool hasTok = double.TryParse(tokens, F, inv, out var tok) && tok > 0;
        bool hasSec = double.TryParse(secText, F, inv, out var sec) && sec > 0;
        if (hasTok && hasSec)
            return name + " " + tokens + " tokens (" + (tok / sec).ToString("0.0", inv) + " tok/s)";
        if (hasTok) return name + " " + tokens + " tokens";
        if (seconds.Length > 0) return name + " " + seconds;
        return "";
    }

    static bool SeppiaVramNearFull(string vram)
    {
        var m = Regex.Match(vram ?? "", @"^([\d.]+)/([\d.]+)");
        return m.Success
            && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var used)
            && double.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var total)
            && total > 0 && used / total >= 0.97;
    }

    static bool TrySeppiaBanner(string t, out string key, out string rest)
    {
        key = ""; rest = "";
        int i = 0;
        while (i < t.Length && (char.IsWhiteSpace(t[i]) || ".:=+#-_".IndexOf(t[i]) >= 0)) i++;
        if (i >= t.Length) return false;
        var s = t[i..];
        foreach (var k in new[] { "model", "gpu", "drafter", "listen", "license", "sfumato" })
        {
            if (s.StartsWith(k, StringComparison.OrdinalIgnoreCase)
                && s.Length > k.Length && char.IsWhiteSpace(s[k.Length]))
            {
                key = k;
                rest = s[(k.Length)..].Trim();
                return true;
            }
        }
        return false;
    }

    /// <summary>就绪那一行的壳文案：把引擎原始 `seppia serve: ready model=… url=… ready_s=…` 收成一句。</summary>
    internal static string SeppiaReadyLogLine(string rawLine, int port)
    {
        var raw = (rawLine ?? "").Trim();
        var mModel = Regex.Match(raw, @"model=(\S+)", RegexOptions.IgnoreCase);
        var mReady = Regex.Match(raw, @"ready_s=([\d.]+)", RegexOptions.IgnoreCase);
        var model = mModel.Success ? mModel.Groups[1].Value : "";
        var sec = mReady.Success && double.TryParse(mReady.Groups[1].Value,
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? v.ToString("0.0") + " 秒" : "";
        var parts = new List<string>();
        if (model.Length > 0) parts.Add(model);
        parts.Add("内部端口 " + port);
        if (sec.Length > 0) parts.Add("启动 " + sec);
        return "Seppia 引擎已就绪（" + string.Join(" · ", parts) + "）";
    }
}
