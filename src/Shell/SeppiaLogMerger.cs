namespace MultiLauncher;

// Seppia 界面日志的 chat + perf 配对缓冲（2026-12-23 · DEC-256）：
// 只用于界面显示（FilterDebugInfo 开着时）；日志文件与内存历史仍存引擎原文。
// 引擎的 chat 行与 [seppia:perf] 行属于同一个请求，但两条不带同一个 id、到达顺序也不固定（实测两种先后都有），
// 所以按「completion == generated 且 ttft_s ≈ prefill 秒」配对；配不上的留在缓冲里，超时 / 刷出时按单行摘要输出，不丢行。
internal sealed class SeppiaLogMerger
{
    internal const double PairTimeoutSeconds = 3.0;

    readonly record struct Pending(DateTime At, string Kind, string Raw);
    readonly List<Pending> _pending = new();

    internal int PendingCount => _pending.Count;

    internal void Clear() => _pending.Clear();

    /// <summary>喂一行原文；能配对的立即吐一行合并摘要，其余按 <see cref="MainForm.SeppiaLogForUi"/> 吐出（空串 = 不显示）。</summary>
    internal void Feed(string text, DateTime at, Action<DateTime, string> emit)
    {
        Flush(at, PairTimeoutSeconds, emit);
        var body = MainForm.SeppiaLogBody(text, out _);
        if (body.StartsWith("chat id=", StringComparison.Ordinal))
        {
            var chat = MainForm.SeppiaChatFields(body);
            for (int i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].Kind != "perf") continue;
                var perf = MainForm.SeppiaPerfFields(MainForm.SeppiaLogBody(_pending[i].Raw, out _));
                if (!MainForm.SeppiaChatPerfMatch(chat, perf)) continue;
                var perfRaw = _pending[i].Raw;
                _pending.RemoveAt(i);
                emit(at, MainForm.SeppiaMergedLine(text, perfRaw));
                return;
            }
            _pending.Add(new Pending(at, "chat", text));
            return;
        }
        if (body.StartsWith("[seppia:perf]", StringComparison.OrdinalIgnoreCase)
            && !body.StartsWith("[seppia:perf:warn]", StringComparison.OrdinalIgnoreCase))
        {
            var perf = MainForm.SeppiaPerfFields(body);
            for (int i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].Kind != "chat") continue;
                var chat = MainForm.SeppiaChatFields(MainForm.SeppiaLogBody(_pending[i].Raw, out _));
                if (!MainForm.SeppiaChatPerfMatch(chat, perf)) continue;
                var chatRaw = _pending[i].Raw;
                _pending.RemoveAt(i);
                emit(at, MainForm.SeppiaMergedLine(chatRaw, text));
                return;
            }
            _pending.Add(new Pending(at, "perf", text));
            return;
        }
        emit(at, MainForm.SeppiaLogForUi(text));
    }

    /// <summary>把缓冲里停留超过 <paramref name="timeoutSec"/> 秒的项按单行摘要吐出去（超时 0 = 全部）。</summary>
    internal void Flush(DateTime now, double timeoutSec, Action<DateTime, string> emit)
    {
        for (int i = 0; i < _pending.Count;)
        {
            if ((now - _pending[i].At).TotalSeconds < timeoutSec) { i++; continue; }
            var p = _pending[i];
            _pending.RemoveAt(i);
            emit(p.At, MainForm.SeppiaLogForUi(p.Raw));
        }
    }
}
