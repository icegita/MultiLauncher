using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Text.Json.Nodes;

namespace MultiLauncher;

// Seppia 模块（第四模块，2026-12-22）—— 进程启停、就绪判据、状态与网关动作。
// 与 Ninfer 同一条形状：壳守公开端口（网关），引擎跑内部口；左栏「启动」只立网关，
// 模型由 /v1 请求唤醒或卡3「加载」拉起；空闲停服由网关按 SeppiaIdleWin 触发。
public partial class MainForm
{
    Process? _seppiaProcess;
    volatile bool _seppiaExternal;
    volatile bool _seppiaStopping;
    volatile bool _seppiaRunFailed;
    volatile bool _seppiaReady;
    volatile string _seppiaOp = "";
    int _seppiaActivePort;
    DateTime _seppiaStartedAt;
    string _seppiaRunningTag = "";
    TaskCompletionSource<bool>? _seppiaReadyTcs;
    internal bool SeppiaRunning => _seppiaProcess is { HasExited: false };
    internal string? SeppiaStartFailure;

    internal static bool SeppiaStartDryRunForTest;
    internal string SeppiaLastStartTagForTest = "";

    // ---------------- 就绪判据（纯函数） ----------------

    /// <summary>引擎日志里的就绪行：`... seppia serve: ready model=qwen4-35b-a3b url=http://127.0.0.1:8003 ready_s=...`。</summary>
    internal static bool SeppiaReadyMarker(string? line, int port)
    {
        if (string.IsNullOrEmpty(line)) return false;
        if (!line.Contains("seppia serve: ready", StringComparison.OrdinalIgnoreCase)) return false;
        if (port <= 0) return true;
        return line.Contains(":" + port, StringComparison.Ordinal);
    }

    /// <summary>GET /v1/models 的响应里 data[0].state == "ready"（轮询兜底）。</summary>
    internal static bool SeppiaModelsReadyJson(string? body)
    {
        try
        {
            if (JsonNode.Parse(body ?? "") is not JsonObject o || o["data"] is not JsonArray arr || arr.Count == 0) return false;
            if (arr[0] is not JsonObject m) return false;
            return string.Equals(m["state"]?.GetValue<string>(), "ready", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    internal static string SeppiaWakeFailureLine(string? recorded) =>
        recorded is { Length: > 0 } r ? r : "Seppia 没能起来（上面几行日志写了原因）。";

    internal void StartSeppiaServerForTest(string? tagOverride, bool wakeFromSection = false)
        => StartSeppiaServer(tagOverride, wakeFromSection);

    // ---------------- 拉起 / 停止 ----------------

    void StartSeppiaServer(string? tagOverride, bool wakeFromSection)
    {
        if (SeppiaRunning) return;
        RescanModelsIfHomeChanged(SeppiaKey);
        SeppiaStartFailure = null;
        var modal = !wakeFromSection;
        if (ReloadSeppiaRecordIfChanged()) LogP("seppia.ini 被改过，已按文件重读");
        var s = wakeFromSection ? _config.Current.Clone() : CollectSettings();
        var tag = string.IsNullOrWhiteSpace(tagOverride) ? SeppiaTag(s) : tagOverride.Trim();
        if (wakeFromSection)
        {
            ApplySeppiaDefaultsForTag(s, tag);   // 网关唤醒切档：先复位本档出厂值再读文件，缺键不继承上一档的 ple_io 等
            SeppiaIni.LoadInto(s, SeppiaIniPathFor(tag));
        }
        s.SeppiaModel = tag;
        if (SeppiaStartDryRunForTest) { SeppiaLastStartTagForTest = tag; return; }
        if (!ModuleRegistry.SeppiaEnabled(s))
        {
            SeppiaStartFailure = "Seppia 模块没启用：不起引擎（设置页「通用 → 模块」里开启）。";
            LogP("Seppia 模块未启用：不拉起引擎（到设置页「通用 → 模块」里开启）");
            return;
        }
        if (_seppiaExternal)
        {
            if (!EnsurePortFree(SeppiaServicePortValue(), "引擎端口上已有 Seppia 在跑"))
            {
                SeppiaStartFailure = "引擎端口上已有别的 Seppia 在跑，壳没有结束它。";
                LogP("已取消：外部 Seppia 仍在跑");
                return;
            }
            _seppiaExternal = false;
            if (!WaitPortReleased(SeppiaServicePortValue(), 15_000))
                LogP("端口还没让出来（等了 15 秒）：引擎可能起不来，届时日志会点名是谁占着");
        }
        _seppiaRunFailed = false;
        var enginePort = SeppiaServicePortValue();
        var err = SeppiaPreflight(s, enginePort);
        if (err is null && !wakeFromSection && GpuMutexRefusal(SeppiaKey) is { } held) err = held;
        if (err is not null)
        {
            FailSeppia("没有启动：" + tag, err, modal);
            return;
        }
        var exe = SeppiaExePath(s);
        var argv = SeppiaArgv(s, enginePort);
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = (s.SeppiaDir ?? "").Trim(), UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in argv) psi.ArgumentList.Add(a);
        LogP(RedactApiKey("$ " + exe + " " + string.Join(" ", argv), ApiKeyValue()));
        try
        {
            _seppiaReady = false;
            if (_seppiaProcess is { HasExited: true }) _seppiaProcess = null;   // 上一件退干净了：别让它挡住新进程的输出
            var readyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _seppiaReadyTcs = readyTcs;
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            void OnLine(string? line)
            {
                if (line is null) return;
                if (line.IndexOf('\0') >= 0) return;
                // 旧进程残留的输出不能把新进程标成就绪：已经有别的壳进程在跑就直接丢
                if (_seppiaProcess is not null && !ReferenceEquals(_seppiaProcess, p)) return;
                if (SeppiaReadyMarker(line, enginePort) && !IsDisposed && !_seppiaReady)
                {
                    _seppiaReady = true;
                    _seppiaRunFailed = false;
                    readyTcs.TrySetResult(true);
                    GatewayFor(ModelEntry.BackendSeppia)?.NoteUpstreamActivity();
                    UiPost(() => { LogP(SeppiaReadyLogLine(line, enginePort)); RefreshStatusUi(); });
                }
                NoteSeppiaStats(line);
                Log(line, "seppia");
            }
            p.OutputDataReceived += (_, e) => OnLine(e.Data);
            p.ErrorDataReceived += (_, e) => OnLine(e.Data);
            var me = p;
            p.Exited += (_, _) =>
            {
                try { BeginInvoke(new Action(() => { if (ReferenceEquals(_seppiaProcess, me)) OnSeppiaExited(); })); }
                catch { /* 窗口已销毁 */ }
            };
            if (!p.Start())
            {
                _seppiaReadyTcs = null;
                _seppiaRunFailed = true;
                SeppiaStartFailure = "进程没有起来：" + exe;
                LogP("启动失败：进程没有起来（" + exe + "）");
                return;
            }
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _seppiaProcess = p;
            _seppiaActivePort = enginePort;
            _seppiaRunningTag = tag;
            _seppiaStartedAt = DateTime.UtcNow;
            ResetSeppiaStats();
            GatewayFor(ModelEntry.BackendSeppia)?.NoteUpstreamActivity();
            SetButtons(true);
            RefreshStatusUi();
            LogP($"引擎已拉起（内部端口 {enginePort} · 这一件 = {tag}）：壳守公开端口 {SeppiaPublicPortValue()}，" +
                 $"空闲 {SeppiaIdleMinutes(s)} 分钟没有请求就停服还显存，下次请求自动起");
            var tcs = _seppiaReadyTcs;
            _ = Task.Run(() => WaitSeppiaReadyByHttpAsync(enginePort, me, tcs));
        }
        catch (Exception ex)
        {
            _seppiaRunFailed = true;
            _seppiaReadyTcs = null;
            SeppiaStartFailure = "拉起引擎失败：" + ex.Message;
            LogP("启动失败: " + ex.Message);
        }
    }

    /// <summary>就绪轮询兜底：日志 marker 没出现时，每 1 秒问一次 /v1/models，直到 data[0].state == ready（上限 120 秒）。</summary>
    async Task WaitSeppiaReadyByHttpAsync(int port, Process me, TaskCompletionSource<bool>? tcs)
    {
        if (tcs is null) return;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 120_000)
        {
            if (IsDisposed || !ReferenceEquals(_seppiaProcess, me) || me.HasExited || tcs.Task.IsCompleted) return;
            try
            {
                using var resp = await ProbeGetAsync($"http://127.0.0.1:{port}/v1/models");
                if (resp.IsSuccessStatusCode && SeppiaModelsReadyJson(await resp.Content.ReadAsStringAsync()))
                {
                    if (!IsDisposed && ReferenceEquals(_seppiaProcess, me) && !_seppiaReady)
                    {
                        _seppiaReady = true;
                        _seppiaRunFailed = false;
                        tcs.TrySetResult(true);
                        GatewayFor(ModelEntry.BackendSeppia)?.NoteUpstreamActivity();
                        UiPost(() => { LogP("Seppia 引擎已就绪（/v1/models state=ready）"); RefreshStatusUi(); });
                    }
                    return;
                }
            }
            catch { /* 还没起来 */ }
            try { await Task.Delay(1000); } catch { return; }
        }
        if (!IsDisposed && ReferenceEquals(_seppiaProcess, me) && !tcs.Task.IsCompleted)
        {
            tcs.TrySetException(new TimeoutException("Seppia 启动超时：120 秒内 /v1/models 没报 ready"));
            UiPost(() => { LogP("Seppia 启动超时：120 秒内没就绪（看上面几行日志）"); RefreshStatusUi(); });
        }
    }

    void StopSeppiaServer()
    {
        var p = _seppiaProcess;
        if (p is null || p.HasExited) { SetButtons(false); RefreshStatusUi(); return; }
        LogP("$ 停止 Seppia 引擎…");
        _seppiaStopping = true;
        try { p.Kill(true); }
        catch (Exception ex) { _seppiaStopping = false; LogP("停止失败: " + ex.Message); }
    }

    void StopSeppiaQuiet()
    {
        var p = _seppiaProcess;
        if (p is null || p.HasExited) return;
        _seppiaStopping = true;
        try { p.Kill(true); } catch { /* 已经退了 */ }
    }

    void OnSeppiaExited()
    {
        int code = -1;
        try { if (_seppiaProcess is not null) code = _seppiaProcess.ExitCode; } catch { }
        bool quick = _seppiaStartedAt != default && (DateTime.UtcNow - _seppiaStartedAt).TotalSeconds < 25;
        if (code != 0 && !_seppiaStopping) _seppiaRunFailed = true;
        _seppiaStopping = false;
        _seppiaProcess = null;
        _seppiaExternal = false;
        _seppiaReady = false;
        _seppiaActivePort = 0;
        _seppiaRunningTag = "";
        _seppiaStartedAt = default;
        _seppiaOp = "";
        _seppiaReadyTcs?.TrySetException(new InvalidOperationException($"引擎进程已退出 (exit code {code})"));
        _seppiaReadyTcs = null;
        ResetSeppiaStats();
        FlushSeppiaLogPending(all: true);
        SetButtons(false);
        RefreshStatusUi();
        LogP($"Seppia 引擎已退出 (exit code {code})" +
             (quick && code != 0 ? "——刚拉起就退：多半是端口被占、显存不够，或路径不对（看上面几行）" : ""));
    }

    void FailSeppia(string title, string detail, bool modal)
    {
        _seppiaRunFailed = true;
        SeppiaStartFailure = title + "：" + detail;
        LogP(title + "：" + detail.Replace("\n", " "));
        if (modal) Dialogs.Message(this, title, detail, danger: true);
    }

    // ---------------- 网关 / 服务动作 ----------------

    internal enum SeppiaServiceMove { StopBoth, StopExternal, StopGatewayOnly, GatewayOnly }

    internal static SeppiaServiceMove PickSeppiaServiceMove(bool running, bool external, bool gatewayUp)
        => running ? SeppiaServiceMove.StopBoth
         : external ? SeppiaServiceMove.StopExternal
         : gatewayUp ? SeppiaServiceMove.StopGatewayOnly
         : SeppiaServiceMove.GatewayOnly;

    void ToggleSeppiaService()
    {
        switch (PickSeppiaServiceMove(SeppiaRunning, _seppiaExternal, SeppiaGatewayUp))
        {
            case SeppiaServiceMove.StopBoth: StopSeppiaServiceAndGateway(); return;
            case SeppiaServiceMove.StopExternal:
                if (!EnsurePortFree(SeppiaServicePortValue(), "结束外部 Seppia")) return;
                _seppiaExternal = false; RefreshStatusUi(); return;
            case SeppiaServiceMove.StopGatewayOnly: StopGateway(ModelEntry.BackendSeppia); return;
            default: StartSeppiaGateway(); return;
        }
    }

    void StartSeppiaGateway()
    {
        RescanModelsIfHomeChanged(SeppiaKey);
        StartGateway(ModelEntry.BackendSeppia);
        if (!SeppiaGatewayUp) return;
        LogP($"$ 网关已就绪（公开端口 {SeppiaPublicPortValue()}，Seppia 用内部端口 {SeppiaInternalPortValue()}）：当前不加载模型，/v1 请求到达时自动加载");
        RefreshRunInfo();
        RefreshStatusUi();
    }

    void StopSeppiaServiceAndGateway()
    {
        StopSeppiaServer();
        if (SeppiaGatewayUp) StopGateway(ModelEntry.BackendSeppia);
        RefreshStatusUi();
    }

    void SeppiaModelAction()
    {
        var m = SelectedModel();
        if (m is null || _seppiaOp.Length > 0) return;
        if (SeppiaRunning)
        {
            var t = UnloadTagFor(_seppiaRunningTag, m.Tag);
            LogP("$ 卸载模型 " + t + "（网关保留，下次 /v1 请求会自动加载）");
            _seppiaOp = "卸载中…"; RefreshStatusUi(); StopSeppiaServer(); _seppiaOp = ""; return;
        }
        if (!SeppiaGatewayUp) StartSeppiaGateway();
        if (!SeppiaGatewayUp) return;
        _seppiaOp = "加载中…";
        RefreshStatusUi();
        try { StartSeppiaServer(m.Tag, wakeFromSection: false); }
        finally { _seppiaOp = ""; if (!IsDisposed) RefreshStatusUi(); }
    }

    internal static string StartStopTextForSeppia(bool running, bool external, bool gatewayUp)
        => running || external || gatewayUp ? "停止" : "启动";

    internal static string ModelActionTextForSeppia(string? busy, bool running)
    {
        if (!string.IsNullOrEmpty(busy)) return busy;
        return running ? "卸载" : "加载";
    }

    internal static (string Text, Color Color) StatusTextForSeppia(bool failed, string op, bool running, bool ready,
                                                                   bool external, bool gatewayUp)
    {
        if (failed) return ("● 启动失败", LightColor(LightState.Red));
        if (op.Length > 0) return ("● " + op, LightColor(LightState.Orange));
        if (running) return ready ? ("● 运行中", LightColor(LightState.Green)) : ("● 启动中…", LightColor(LightState.Orange));
        if (external) return ("● 运行中（已有服务）", LightColor(LightState.Green));
        if (gatewayUp) return ("● 待机 · 模型未加载", LightColor(LightState.Orange));
        return ("已停止", LightColor(LightState.Gray));
    }

    internal (string Text, Color Color) SeppiaStatusText() =>
        StatusTextForSeppia(_seppiaRunFailed, _seppiaOp, SeppiaRunning, _seppiaReady, _seppiaExternal, SeppiaGatewayUp);

    internal static (LightState State, string Desc) SeppiaLight(bool failed, bool running, bool ready,
                                                                bool external, bool gatewayUp, int port)
    {
        if (failed) return (LightState.Red, "异常 · 启动失败");
        if (running) return ready ? (LightState.Green, $"运行中 · 模型已加载 · 端口 {port}")
                                  : (LightState.Orange, $"启动中 · 端口 {port}");
        if (external) return (LightState.Green, $"运行中 · 外部服务 · 端口 {port}");
        if (gatewayUp) return (LightState.Orange, $"待机 · 模型未加载 · 端口 {port}");
        return (LightState.Gray, $"已停止 · 端口 {port}");
    }

    void FixSeppiaInternalPort()
    {
        var pub = SeppiaPublicPortValue();
        var raw = _config.Current.SeppiaInternalPort.Trim();
        var want = SeppiaInternalPortValue();
        if (raw == want.ToString()) return;
        LogP($"Seppia 内部端口「{raw}」不能直接用（要避开公开端口 {pub} 与其它模块内部口，且在 1-65535）：已改为 {want}");
        _config.Current.SeppiaInternalPort = want.ToString();
        SaveConfig(commitParams: false);
    }

    void SeppiaGatewayStarted()
    {
        if (_seppiaProcess is { HasExited: false })
        {
            LogP($"引擎原本占着公开端口：按网关模式重启到内部端口 {SeppiaInternalPortValue()}");
            var tag = _seppiaRunningTag;
            StopSeppiaServer();
            _ = Task.Run(async () =>
            {
                await WaitPortReleasedAsync(SeppiaPublicPortValue());
                UiPost(() => { if (!IsDisposed) StartSeppiaServer(tag, wakeFromSection: true); });
            });
        }
        else UiPost(() => RefreshStatusUi());
    }

    void SeppiaGatewayStopped() => UiPost(() => RefreshStatusUi());

    // 网关唤醒这一头：显存互斥排队与 Ninfer / Strata 同一套（GpuGateAsync）
    async Task SeppiaWakeUpstream(string tag, CancellationToken ct)
    {
        await GpuGateAsync(SeppiaKey, LogP, null, ct);
        ct.ThrowIfCancellationRequested();
        var started = await UiAsync(() =>
        {
            StartSeppiaServer(tag, wakeFromSection: true);
            return (Running: SeppiaRunning, Why: SeppiaStartFailure);
        });
        if (!started.Running) throw new InvalidOperationException(SeppiaWakeFailureLine(started.Why));
        if (_seppiaReadyTcs is null) throw new InvalidOperationException("启动没有建立就绪信号");
    }

    async Task WaitSeppiaReadyAsync()
    {
        var ready = _seppiaReadyTcs;
        if (ready is null) throw new InvalidOperationException("Seppia 引擎没有在跑（或刚退出）：等不到就绪信号");
        await ready.Task;
    }

    async Task SeppiaStopUpstreamAndWait()
    {
        var old = _seppiaProcess;
        var port = _seppiaActivePort;
        UiPost(StopSeppiaServer);
        if (old is not null)
        {
            try { await Task.Run(() => old.WaitForExit(20000)); } catch { /* 已经退了 */ }
        }
        if (port > 0) await WaitPortReleasedAsync(port);
    }

    /// <summary>Seppia 自带离线聊天网页端 = serve 的根路径 /（与 API 同一个端口）。
    /// 引擎跑在内部口时开内部口；没跑时网关的 / 不唤醒模型，日志先给一句提示。</summary>
    string SeppiaWebUrl()
    {
        if (!SeppiaRunning && !_seppiaExternal)
            LogP("Seppia 引擎没在跑：先点第三张卡「加载」（或发一条 /v1 请求），起了再打开就是自带的网页端");
        return $"http://{ProbeHost()}:{(SeppiaRunning ? _seppiaActivePort : SeppiaPublicPortValue())}/";
    }

    internal string SeppiaWebUrlForTest() => SeppiaWebUrl();

    (string Path, string Note) SeppiaConfigTarget()
    {
        var ini = SeppiaIniPathFor(SeppiaTag(_config.Current));
        if (!File.Exists(ini)) return ("", $"找不到模型配置：{ini}（Seppia 侧的路径与参数都住在这份文件里）");
        return (ini, "");
    }

    List<ModelEntry> AllSeppiaModels() => ModuleRegistry.SeppiaEnabled(_config.Current) ? _seppiaModels : new List<ModelEntry>();

    // ---------------- 外部实例探测 ----------------

    async Task ProbeSeppiaExternal()
    {
        if (!ModuleRegistry.SeppiaEnabled(_config.Current))
        {
            if (_seppiaExternal) { _seppiaExternal = false; RefreshStatusUi(); }
            return;
        }
        if (_seppiaProcess is not null) { if (_seppiaExternal) { _seppiaExternal = false; RefreshStatusUi(); } return; }
        // 壳网关正占着公开口：外部实例不可能在公开口上，别拿内部口去探（内部口探到的是自己将要起的那一份）
        if (SeppiaGatewayUp) { if (_seppiaExternal) { _seppiaExternal = false; RefreshStatusUi(); } return; }
        var port = SeppiaPublicPortValue();
        bool up;
        try
        {
            using var resp = await ProbeGetAsync($"http://{ProbeHost()}:{port}/v1/models");
            up = resp.IsSuccessStatusCode && SeppiaModelsReadyJson(await resp.Content.ReadAsStringAsync());
        }
        catch { up = false; }
        if (IsDisposed || _seppiaProcess is not null) return;
        if (up != _seppiaExternal)
        {
            _seppiaExternal = up;
            if (up) LogP($"检测到 {ProbeHost()}:{port} 上已有 Seppia 引擎在跑（不是本启动器拉起的）");
            RefreshStatusUi();
        }
    }
}
