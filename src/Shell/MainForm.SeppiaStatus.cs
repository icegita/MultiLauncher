using System.Globalization;

namespace MultiLauncher;

// Seppia 状态栏取数（2026-12-23）：引擎自带 Prometheus `/metrics`（打实际在跑的内部口，不经网关、不唤醒模型），
// 与 Ninfer / Strata 同一条口径：
//   · 当前 prefill / decode = seppia_live_prefill_tok_s / seppia_live_decode_tok_s（引擎滚动窗口）
//   · 队列 = seppia_requests_waiting
//   · 缓存命中 = Σ seppia_prefix_cache_hits_tokens_total（分 tier 各一行）÷ seppia_prefix_cache_queries_tokens_total
//   · 输入 / 输出 = seppia_tokens_prompt_total / seppia_tokens_generated_total（引擎启动以来累计）
//   · 平均 prefill / decode = 日志 `request id=…` 行的 prefilled/generated 与 prefill_s/decode_s 累加
//     （引擎 metrics 没有累计耗时；口径同 llama 日志后路）
//   · MTP 接受率 = 引擎的每轮接受数（seppia_spec_accept_rate，如 2.48/rnd）÷ 壳钉死的 --draft-tokens 设置值（7）× 100
//     （2026-12-23 他拍的口径：草稿数按设置值算；累计 accepted/draft 两个计数器实测 > 100% 口径不自洽，不用）。
public partial class MainForm
{
    StatPack _seppiaPack = EmptyPack;
    double _seppiaPromptTok, _seppiaPromptSec, _seppiaDecodeTok, _seppiaDecodeSec;

    /// <summary>自检出口：喂一份包进去，证模块表 StatsValues 读的真是它（不是写死的 EmptyPack）。</summary>
    internal void SetSeppiaPackForTest(StatPack p) => _seppiaPack = p;

    /// <summary>同名的多行指标求和（`seppia_prefix_cache_hits_tokens_total` 按 tier 各一行）；一行都没取到 = null。</summary>
    internal static double? SeppiaMetricSum(string text, string name)
    {
        double sum = 0;
        bool any = false;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var sp = line.LastIndexOf(' ');
            if (sp <= 0) continue;
            var head = line[..sp];
            if (!head.StartsWith(name, StringComparison.Ordinal)) continue;
            if (head.Length != name.Length && !(head[name.Length] is ' ' or '{')) continue;
            if (double.TryParse(line[(sp + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            { sum += v; any = true; }
        }
        return any ? sum : null;
    }

    /// <summary>从 /metrics 文本 + 日志累加（token / 秒）算出状态栏那一份包（纯函数，自检喂真实样本）。
    /// 取不到的字段给 null = 短横。</summary>
    internal static StatPack SeppiaPackFromMetrics(string text, double promptTok, double promptSec,
        double decodeTok, double decodeSec)
    {
        var hits = SeppiaMetricSum(text, "seppia_prefix_cache_hits_tokens_total");
        var queries = MetricValue(text, "seppia_prefix_cache_queries_tokens_total");
        double? cachePct = hits is not null && queries is > 0 ? Math.Min(100.0, hits.Value * 100 / queries.Value) : null;
        var acceptRate = MetricValue(text, "seppia_spec_accept_rate");
        double? acceptPct = acceptRate is not null && SeppiaDraftTokens > 0
            ? Math.Clamp(acceptRate.Value * 100 / SeppiaDraftTokens, 0.0, 100.0) : null;
        return new StatPack(
            Rate(promptTok, promptSec * 1000), MetricValue(text, "seppia_live_prefill_tok_s"),
            Rate(decodeTok, decodeSec * 1000), MetricValue(text, "seppia_live_decode_tok_s"),
            acceptPct,
            MetricValue(text, "seppia_requests_waiting"),
            cachePct,
            MetricValue(text, "seppia_tokens_prompt_total"),
            MetricValue(text, "seppia_tokens_generated_total"),
            null, null, null);
    }

    /// <summary>日志 `request id=…` 行里的四个数（累加「启动以来平均」用）；不是这行 = 全 null。</summary>
    internal static (double? Prefilled, double? PrefillSec, double? Generated, double? DecodeSec) SeppiaRequestStats(string line)
    {
        var t = (line ?? "").Trim();
        if (!t.StartsWith("request id=", StringComparison.Ordinal)) return (null, null, null, null);
        double? Num(string key)
        {
            foreach (var part in t.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (part.StartsWith(key, StringComparison.Ordinal))
                    return double.TryParse(part[key.Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
            return null;
        }
        return (Num("prefilled="), Num("prefill_s="), Num("generated="), Num("decode_s="));
    }

    /// <summary>引擎 stdout 每行都过这里：`request id=` 行累加「启动以来平均」的 token 与秒。</summary>
    void NoteSeppiaStats(string line)
    {
        var (p, ps, g, ds) = SeppiaRequestStats(line);
        if (p is not null && ps is not null) { _seppiaPromptTok += p.Value; _seppiaPromptSec += ps.Value; }
        if (g is not null && ds is not null) { _seppiaDecodeTok += g.Value; _seppiaDecodeSec += ds.Value; }
    }

    /// <summary>状态栏那一拍（5 秒）：引擎在跑就问它自己的 /metrics；没在跑 / 连不上 = 全短横（不留假数）。</summary>
    async Task PollSeppiaStats()
    {
        if (!ModuleRegistry.SeppiaEnabled(_config.Current)) { ResetSeppiaStats(); return; }
        int port = SeppiaRunning ? _seppiaActivePort : (_seppiaExternal ? SeppiaPublicPortValue() : 0);
        if (port == 0) { ResetSeppiaStats(); return; }
        try
        {
            using var resp = await ProbeGetAsync($"http://{ProbeHost()}:{port}/metrics");
            if (!resp.IsSuccessStatusCode) { ResetSeppiaStats(); return; }
            var text = await resp.Content.ReadAsStringAsync();
            if (IsDisposed) return;
            _seppiaPack = SeppiaPackFromMetrics(text, _seppiaPromptTok, _seppiaPromptSec,
                _seppiaDecodeTok, _seppiaDecodeSec);
        }
        catch { ResetSeppiaStats(); return; }
        RefreshStatusBar();
    }

    void ResetSeppiaStats()
    {
        _seppiaPromptTok = _seppiaPromptSec = _seppiaDecodeTok = _seppiaDecodeSec = 0;
        _seppiaPack = EmptyPack;
        RefreshStatusBar();
    }
}
