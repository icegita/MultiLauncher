using System.Text;

namespace MultiLauncher;

// 第四模块 Seppia（2026-12-22）的自检：命令行纯函数、护栏、端口、家底往返、扫描就绪、显存互斥、状态文案、模块表接线。
internal static partial class SelfTest
{
    internal static void SeppiaChecks()
    {
        var s = new Settings();
        var argv = MainForm.SeppiaArgv(s, 8071);
        string ArgvText(List<string> a) => string.Join(" ", a);
        string Val(List<string> a, string flag)
        {
            int i = a.IndexOf(flag);
            return i >= 0 && i + 1 < a.Count ? a[i + 1] : "";
        }

        Check("S-1 Seppia 命令行固定安全参数：serve + 模型文件 + ple-io ram + kv-host-budget 6gb + drafter hybrid/int8 + draft-tokens 7 + vision w4a8 + embed-host + vram-budget auto + max-batch 1 + port/model-id/effort",
            argv.Count > 0 && argv[0] == "serve" && argv[1] == s.SeppiaModelPath
            && Val(argv, "--ple-io") == "ram" && Val(argv, "--kv-host-budget") == "6gb"
            && Val(argv, "--drafter") == "hybrid" && Val(argv, "--drafter-path") == s.SeppiaDrafterPath
            && Val(argv, "--draft-tokens") == "7"
            && Val(argv, "--quant") == "kv=int8,drafter=int8,vision=w4a8"
            && Val(argv, "--vision") == s.SeppiaVisionPath && Val(argv, "--ctx") == "524288"
            && argv.Contains("--embed-host") && Val(argv, "--vram-budget") == "auto"
            && Val(argv, "--max-batch") == "1"
            && Val(argv, "--port") == "8071" && Val(argv, "--model-id") == MainForm.SeppiaDefaultTag
            && Val(argv, "--default-effort") == "xhigh"
            && !argv.Contains("--temperature") && !argv.Contains("--top-p") && !argv.Contains("--top-k")
            && !argv.Contains("--min-p") && !argv.Contains("--presence-penalty") && !argv.Contains("--repeat-penalty"),
            ArgvText(argv));

        var noVis = s.Clone();
        noVis.SeppiaVision = false;
        var argvNo = MainForm.SeppiaArgv(noVis, 8071);
        Check("S-2 视觉关：命令行不带 --vision 与 vision=w4a8（量化仍是 kv=int8,drafter=int8）",
            !argvNo.Contains("--vision") && Val(argvNo, "--quant") == "kv=int8,drafter=int8"
            && !ArgvText(argvNo).Contains("vision="),
            ArgvText(argvNo));

        var ex = s.Clone();
        ex.SeppiaExtraArgs = "--kv-disk off --cache-isolation tenant";
        var argvEx = MainForm.SeppiaArgv(ex, 8071);
        Check("S-3 附加参数原样追加在末尾；固定安全旗标被护栏拦下（--port/--quant/--drafter/--ple-io/--api-key/--max-batch/采样…）",
            argvEx[^4] == "--kv-disk" && argvEx[^3] == "off" && argvEx[^2] == "--cache-isolation" && argvEx[^1] == "tenant"
            && MainForm.SeppiaExtraArgsProblem("--kv-disk off") is null
            && MainForm.SeppiaExtraArgsProblem("--port 9999") is not null
            && MainForm.SeppiaExtraArgsProblem("--quant kv=bf16") is not null
            && MainForm.SeppiaExtraArgsProblem("--drafter mtp") is not null
            && MainForm.SeppiaExtraArgsProblem("--api-key x") is not null
            && MainForm.SeppiaExtraArgsProblem("--max-batch 8") is not null
            && MainForm.SeppiaExtraArgsProblem("--temperature 0.5") is not null
            && MainForm.SeppiaExtraArgsProblem("serve") is not null,
            ArgvText(argvEx));

        var adv = s.Clone();
        adv.SeppiaTemperature = "0.6"; adv.SeppiaTopP = "0.95"; adv.SeppiaTopK = "20";
        adv.SeppiaMinP = "0.05"; adv.SeppiaPresence = "-0.5"; adv.SeppiaRepeatPenalty = "1.05";
        adv.SeppiaMaxBatch = "8";
        var argvAdv = MainForm.SeppiaArgv(adv, 8071);
        Check("S-3c 高级区参数进命令行：采样六格只在非空时追加、并发数 --max-batch 取界面值（1..16）",
            Val(argvAdv, "--temperature") == "0.6" && Val(argvAdv, "--top-p") == "0.95"
            && Val(argvAdv, "--top-k") == "20" && Val(argvAdv, "--min-p") == "0.05"
            && Val(argvAdv, "--presence-penalty") == "-0.5" && Val(argvAdv, "--repeat-penalty") == "1.05"
            && Val(argvAdv, "--max-batch") == "8"
            && MainForm.SeppiaMaxBatchProblem("1") is null && MainForm.SeppiaMaxBatchProblem("16") is null
            && MainForm.SeppiaMaxBatchProblem("0") is not null && MainForm.SeppiaMaxBatchProblem("17") is not null
            && MainForm.SeppiaMaxBatchProblem("") is not null && MainForm.SeppiaMaxBatchProblem("abc") is not null
            && MainForm.SeppiaSamplingProblem(new Settings { SeppiaTemperature = "2.1" }) is not null
            && MainForm.SeppiaSamplingProblem(new Settings { SeppiaTopP = "0" }) is not null
            && MainForm.SeppiaSamplingProblem(new Settings { SeppiaTopK = "-1" }) is not null
            && MainForm.SeppiaSamplingProblem(new Settings { SeppiaMinP = "1.1" }) is not null
            && MainForm.SeppiaSamplingProblem(new Settings { SeppiaPresence = "-2.1" }) is not null
            && MainForm.SeppiaSamplingProblem(new Settings { SeppiaRepeatPenalty = "0" }) is not null
            && MainForm.SeppiaSamplingProblem(adv) is null,
            ArgvText(argvAdv));

        var withKey = s.Clone();
        withKey.ApiKey = "sk-seppia-test";
        var argvKey = MainForm.SeppiaArgv(withKey, 8071);
        Check("S-3b API Key 与另三模块同口径：设了就传 --api-key，空则一个字节不写（附加参数里不能顶这枚）",
            Val(argvKey, "--api-key") == "sk-seppia-test" && !argv.Contains("--api-key")
            && MainForm.RedactApiKey(ArgvText(argvKey), "sk-seppia-test").Contains("***"),
            MainForm.RedactApiKey(ArgvText(argvKey), "sk-seppia-test"));

        Check("S-4 思考档与上下文校验：xhigh/off/minimal 合法、乱词拒；ctx 只认 1024..1048576",
            MainForm.SeppiaEffortProblem("xhigh") is null && MainForm.SeppiaEffortProblem("off") is null
            && MainForm.SeppiaEffortProblem("minimal") is null && MainForm.SeppiaEffortProblem("") is null
            && MainForm.SeppiaEffortProblem("turbo") is not null
            && MainForm.SeppiaCtxProblem("524288") is null && MainForm.SeppiaCtxProblem("1048576") is null
            && MainForm.SeppiaCtxProblem("0") is not null && MainForm.SeppiaCtxProblem("abc") is not null
            && MainForm.SeppiaCtxProblem("2097152") is not null,
            "effort=" + MainForm.SeppiaEffortProblem("turbo") + " ctx=" + MainForm.SeppiaCtxProblem("2097152"));

        Check("S-5 内部端口：留空 = 公开+1（8071）；避开 Strata/llama/Ninfer 内部口与在占端口；非法回默认",
            MainForm.SeppiaPortChoose(8070, "", 8081, 8082, 8069, 0, 0, 0, 0) == 8071
            && MainForm.SeppiaPortChoose(8070, "8071", 8081, 8082, 8069, 0, 0, 0, 0) == 8071
            && MainForm.SeppiaPortChoose(8070, "8070", 8081, 8082, 8069, 0, 0, 0, 0) == 8071
            && MainForm.SeppiaPortChoose(8070, "8081", 8081, 8082, 8069, 0, 0, 0, 0) != 8081
            && MainForm.SeppiaPortChoose(8070, "8069", 8081, 8082, 8069, 0, 0, 0, 0) != 8069
            && MainForm.SeppiaPortChoose(8070, "8071", 8081, 8082, 8069, 8071, 0, 0, 0) != 8071,
            "choose=" + MainForm.SeppiaPortChoose(8070, "8081", 8081, 8082, 8069, 0, 0, 0, 0));

        Check("S-5b 上游端口取实际在跑的那个（2026-12-23 修：引擎在 8071 跑时选择器不许避开它返回 8072 → 502）",
            MainForm.SeppiaUpstreamPort(8071, () => 8072) == 8071
            && MainForm.SeppiaUpstreamPort(0, () => 8071) == 8071
            && MainForm.SeppiaUpstreamPort(8072, () => 8071) == 8072,
            "active8071=" + MainForm.SeppiaUpstreamPort(8071, () => 8072));

        Check("S-6 端口校验纳入 Seppia / Ninfer：内部口撞公开口或互相撞都拦下",
            MainForm.PortConflictAtSave(8070, "", "", "", "8070") is { } c1 && c1.Contains("Seppia")
            && MainForm.PortConflictAtSave(8070, "8071", "", "", "8071") is { } c2 && c2.Contains("Seppia") && c2.Contains("Strata")
            && MainForm.PortConflictAtSave(8070, "", "", "8072", "8072") is { } c3 && c3.Contains("Seppia") && c3.Contains("Ninfer")
            && MainForm.PortConflictAtSave(8070, "", "", "8073", "8072") is null,
            MainForm.PortConflictAtSave(8070, "8071", "", "", "8071") ?? "null");

        var readyLine = "[17:55:34.064] [info] seppia serve: ready model=qwen4-35b-a3b url=http://127.0.0.1:8003 ready_s=17.221683";
        Check("S-7 就绪判据：日志 marker 认 seppia serve: ready（端口要对上）；/v1/models 的 data[0].state=ready 认得出",
            MainForm.SeppiaReadyMarker(readyLine, 8003) && !MainForm.SeppiaReadyMarker(readyLine, 8071)
            && MainForm.SeppiaReadyMarker(readyLine, 0) && !MainForm.SeppiaReadyMarker("hello", 0)
            && MainForm.SeppiaModelsReadyJson("{\"data\":[{\"id\":\"qwen4-35b-a3b\",\"state\":\"ready\"}]}")
            && !MainForm.SeppiaModelsReadyJson("{\"data\":[{\"id\":\"qwen4-35b-a3b\",\"state\":\"loading\"}]}")
            && !MainForm.SeppiaModelsReadyJson("not json"),
            readyLine);

        var home = MainForm.Scratch("selftest-seppia-ini");
        try { Directory.CreateDirectory(home); } catch { /* 建不出来下面会红 */ }
        var homeBak = Path.GetDirectoryName(MainForm.SeppiaIniPath()) ?? "";
        MainForm.UseTempSeppiaHomeForTest(home);
        try
        {
            var a = new Settings();
            File.WriteAllText(MainForm.SeppiaIniPath(), SeppiaIni.ToText(a), new UTF8Encoding(false));
            var b = new Settings { SeppiaCtx = "1", SeppiaEffort = "bad", SeppiaVision = false, SeppiaExtraArgs = "x", SeppiaMaxBatch = "99", SeppiaTemperature = "9" };
            var loaded = SeppiaIni.LoadInto(b, MainForm.SeppiaIniPath());
            var eff = SeppiaIni.ValuesOf(b);
            Check("S-8 seppia.ini 往返：ToText → LoadInto 值一致（ctx/effort/vision/extra/采样六格/并发数/三条路径），Diff 空",
                loaded && b.SeppiaCtx == "524288" && b.SeppiaEffort == "xhigh" && b.SeppiaVision
                && b.SeppiaModelPath == a.SeppiaModelPath && b.SeppiaDrafterPath == a.SeppiaDrafterPath
                && b.SeppiaVisionPath == a.SeppiaVisionPath && b.SeppiaExtraArgs == ""
                && b.SeppiaMaxBatch == "1" && b.SeppiaTemperature == "" && b.SeppiaTopP == ""
                && SeppiaIni.Diff(eff, b).Count == 0,
                "ctx=" + b.SeppiaCtx + " effort=" + b.SeppiaEffort + " maxbatch=" + b.SeppiaMaxBatch);
            b.SeppiaCtx = "262144";
            b.SeppiaVision = false;
            b.SeppiaExtraArgs = "--kv-disk off";
            var diff = SeppiaIni.Diff(eff, b);
            Check("S-9 seppia.ini 差异清单：改三格只报三条（含中文标签与开关文案）",
                diff.Count == 3 && diff.Any(d => d.StartsWith("上下文", StringComparison.Ordinal))
                && diff.Any(d => d.StartsWith("视觉", StringComparison.Ordinal))
                && diff.Any(d => d.StartsWith("附加参数", StringComparison.Ordinal)),
                string.Join(" | ", diff));
            b.SeppiaMaxBatch = "8";
            b.SeppiaTemperature = "0.6";
            var diff2 = SeppiaIni.Diff(eff, b);
            Check("S-9b seppia.ini 新增键也进差异清单（并发数 / temperature）",
                diff2.Any(d => d.StartsWith("并发数", StringComparison.Ordinal))
                && diff2.Any(d => d.StartsWith("temperature", StringComparison.Ordinal)),
                string.Join(" | ", diff2));
        }
        finally { MainForm.UseTempSeppiaHomeForTest(homeBak); }

        {
            var root = MainForm.Scratch("selftest-seppia-scan");
            try { Directory.CreateDirectory(root); } catch { /* 建不出来下面会红 */ }
            var homeBak2 = Path.GetDirectoryName(MainForm.SeppiaIniPath()) ?? "";
            var mdl = Path.Combine(root, "m.gguf");
            var drf = Path.Combine(root, "dflash2");
            var vis = Path.Combine(root, "mmproj.gguf");
            try
            {
                File.WriteAllBytes(mdl, new byte[] { 1, 2, 3 });
                Directory.CreateDirectory(drf);
                File.WriteAllBytes(vis, new byte[] { 1 });
                MainForm.UseTempSeppiaHomeForTest(root);
                var s1 = new Settings { SeppiaModelPath = mdl, SeppiaDrafterPath = drf, SeppiaVisionPath = vis, SeppiaVision = true };
                var good = MainForm.ScanSeppiaModelsForTest(s1);
                File.Delete(vis);
                var bad = MainForm.ScanSeppiaModelsForTest(s1);
                var s2 = s1.Clone();
                s2.SeppiaVision = false;
                var noVisOk = MainForm.ScanSeppiaModelsForTest(s2);
                Check("S-10 模型扫描就绪判定：三件齐=Ready；视觉文件缺=未就绪并点名；关掉视觉=不检查 mmproj 仍 Ready",
                    good.Count == 1 && good[0].Ready && good[0].Backend == ModelEntry.BackendSeppia
                    && good[0].ModelName == MainForm.SeppiaDefaultTag
                    && bad.Count == 1 && !bad[0].Ready && bad[0].Note.Contains("视觉文件")
                    && noVisOk.Count == 1 && noVisOk[0].Ready,
                    $"good={good[0].Ready} bad={bad[0].Ready}({bad[0].Note}) novis={noVisOk[0].Ready}");
            }
            finally { MainForm.UseTempSeppiaHomeForTest(homeBak2); }
        }

        Check("S-11 显存互斥台账包含 Seppia：别的模块起件看到它，Seppia 自己起件不把自己算成占用",
            MainForm.GpuHeldByOther("strata", new[] { new MainForm.GpuHolder("seppia", "Seppia 的引擎（x）") }) is { } m1 && m1.Contains("Seppia")
            && MainForm.GpuHeldByOther("seppia", new[] { new MainForm.GpuHolder("seppia", "Seppia 的引擎（x）") }) is null,
            "strata 看到=" + (MainForm.GpuHeldByOther("strata", new[] { new MainForm.GpuHolder("seppia", "x") }) ?? "null"));

        Check("S-12 状态与灯：待机那句与另三页一字不差；运行中/外部/已停止文案同族",
            MainForm.SeppiaLight(false, false, false, false, true, 8070).Desc == "待机 · 模型未加载 · 端口 8070"
            && MainForm.SeppiaLight(false, true, true, false, false, 8070).Desc == "运行中 · 模型已加载 · 端口 8070"
            && MainForm.SeppiaLight(false, false, false, true, false, 8070).Desc == "运行中 · 外部服务 · 端口 8070"
            && MainForm.SeppiaLight(false, false, false, false, false, 8070).Desc == "已停止 · 端口 8070"
            && MainForm.StartStopTextForSeppia(false, false, false) == "启动"
            && MainForm.StartStopTextForSeppia(false, false, true) == "停止"
            && MainForm.ModelActionTextForSeppia("", false) == "加载"
            && MainForm.ModelActionTextForSeppia("", true) == "卸载",
            MainForm.SeppiaLight(false, true, true, false, false, 8070).Desc);

        Check("S-13 模块表与网关 hooks：Seppia 在 ModuleRegistry.All、EnableSeppia 默认开、挂 hooks（公开 8070→内部口）、无更新链",
            ModuleRegistry.All.Any(m => m.Key == "seppia") && ModuleRegistry.SeppiaEnabled(new Settings())
            && uiForm.ViewsForTest.Any(v => v.Key == "seppia")
            && uiForm.View("seppia").Gateway is { } gw && gw.OwnedBy == ModelEntry.BackendSeppia
            && gw.WakeFromHomeNote is not null && !uiForm.View("seppia").UpdateBusy()
            && uiForm.View("seppia").Offer().Show == false,
            "views=" + string.Join("/", uiForm.ViewsForTest.Select(v => v.Key)));

        {
            var prev = MainForm.SeppiaStartDryRunForTest;
            MainForm.SeppiaStartDryRunForTest = true;
            try { uiForm.StartSeppiaServerForTest("custom-tag"); }
            finally { MainForm.SeppiaStartDryRunForTest = prev; }
            Check("S-14 干跑真入口：StartSeppiaServer 收显式 tag（与界面选中无关）",
                uiForm.SeppiaLastStartTagForTest == "custom-tag", uiForm.SeppiaLastStartTagForTest);
            int srv = CodeHitsBetween("MainForm.Seppia.cs", "void StartSeppiaServer", "var s = wakeFromSection", "RescanModelsIfHomeChanged");
            int gwHook = CodeHitsBetween("MainForm.Seppia.cs", "void StartSeppiaGateway", "if (!SeppiaGatewayUp) return;", "RescanModelsIfHomeChanged");
            Check("S-15 接线：拉起引擎与只立网关两处各挂一次 RescanModelsIfHomeChanged（DEC-222 同口径）",
                srv is 1 or -1 && gwHook is 1 or -1, $"StartSeppiaServer={srv} StartSeppiaGateway={gwHook}");
        }

        var def = new Settings();
        Check("S-16 默认值：Seppia 自动启动默认 True、更新源 = sfumato-ai/seppia、并发数默认 1、采样六格默认留空",
            def.AutoStartSeppia && def.SeppiaUpdateUrl == "https://github.com/sfumato-ai/seppia"
            && def.SeppiaMaxBatch == "1" && def.SeppiaTemperature == "" && def.SeppiaTopP == ""
            && def.SeppiaTopK == "" && def.SeppiaMinP == "" && def.SeppiaPresence == "" && def.SeppiaRepeatPenalty == "",
            $"auto={def.AutoStartSeppia} url={def.SeppiaUpdateUrl} maxbatch={def.SeppiaMaxBatch}");

        Check("S-17 更新链纯函数：版本解析 / 更新源校验 / 资产名（cu134）/ 包计划（白名单 + 拒 .. + 必含 bin/seppia.exe）",
            MainForm.SeppiaVersionNumberFromLine("seppia v0.8.2") == "0.8.2"
            && MainForm.SeppiaVersionNumberFromLine("v0.9.0") == "0.9.0"
            && MainForm.SeppiaVersionNumberFromLine("seppia") == ""
            && MainForm.SeppiaCheckProblem(def) is null
            && MainForm.SeppiaCheckProblem(new Settings { SeppiaUpdateUrl = "" }) is not null
            && MainForm.SeppiaCheckProblem(new Settings { SeppiaUpdateUrl = "not a url" }) is not null
            && MainForm.SeppiaReleaseAsset("seppia-windows-x86_64-cu134.zip")
            && !MainForm.SeppiaReleaseAsset("seppia-windows-x86_64-cu128.zip")
            && !MainForm.SeppiaReleaseAsset("SHA256SUMS.txt")
            && MainForm.PlanSeppiaPackage(new[] { "bin/seppia.exe", "bin/cudart64_13.dll", "bin/cublasLt64_13.dll", "LICENSE", "THIRD_PARTY_NOTICES.txt" }).Error == ""
            && MainForm.PlanSeppiaPackage(new[] { "bin/cudart64_13.dll" }).Error.Length > 0
            && MainForm.PlanSeppiaPackage(new[] { "bin/seppia.exe", "../evil.txt" }).Error.Length > 0,
            "ver=" + MainForm.SeppiaVersionNumberFromLine("seppia v0.8.2"));

        Check("S-18 更新窗入口接的是真链（不是「无更新链」占位）：Seppia 的 StatusMemo 初始为空、Offer 默认不显示",
            uiForm.View("seppia").StatusMemo().Memo == ""
            && uiForm.View("seppia").Offer().Show == false
            && uiForm.View("seppia").UpdateArrowLit() == false,
            "memo=[" + uiForm.View("seppia").StatusMemo().Memo + "]");

        Check("S-21 Seppia 界面日志整理（单行摘要）：启动噪声/台账隐藏，model/gpu/drafter 留原词摘要，chat/perf 摘要（perf 按需显示 prefill/decode 的 token 数 + tok/s；实时路径另由 SeppiaLogMerger 合并成一行），warn/error 保留，就绪行收短",
            MainForm.SeppiaLogForUi("[00:14:10.871] [info] qwen4: moe-host 33/40 layers backed in pinned host RAM") == ""
            && MainForm.SeppiaLogForUi("  . : = +###   sfumato - seppia v0.8.2  ready in 19.2 s") == ""
            && MainForm.SeppiaLogForUi("   . : = +###   listen     http://127.0.0.1:8071") == ""
            && MainForm.SeppiaLogForUi("              license    BUSL-1.1 (free < $1M) | enterprise@scrapegraphai.com") == ""
            && MainForm.SeppiaLogForUi(" : = +####   model      qwen4-35b-a3b-agentic387-ud-iq4_xs | dense=q5_k expert=iq4_xs | kv int8 | resident (40/40, embed host)").StartsWith("model qwen4-35b-a3b")
            && MainForm.SeppiaLogForUi("  . : = +###   gpu        RTX 4090 (sm_89, 24.0 GB | 1.0 TB/s) | 1,048,576 tok").StartsWith("gpu RTX 4090")
            && MainForm.SeppiaLogForUi(" : = +####   drafter    Tree-DFlash2 (int8 | T<=8 user) + Suffix | parking 6.0 GB").StartsWith("drafter Tree-DFlash2")
            && MainForm.SeppiaLogForUi("[00:14:29.280] [info] seppia serve: ready model=qwen4-35b-a3b-agentic387-ud-iq4_xs url=http://127.0.0.1:8071 ready_s=19.176203") == ""
            && MainForm.SeppiaLogForUi("[seppia:perf] decode_graph=ON(replays=1) spec_graph=ON(replays=56)") == ""
            && MainForm.SeppiaLogForUi("start id=chatcmpl-ae1b90a5c9a742f5370134a40b161325 prompt=215") == ""
            && MainForm.SeppiaLogForUi("request id=chatcmpl-ae1b90a5c9a742f5370134a40b161325 reuse=none reused=0 prefilled=215 generated=158 prefill_s=0.641 decode_s=1.188") == ""
            && MainForm.SeppiaLogForUi("chat id=chatcmpl-ae1b90a5c9a742f5370134a40b161325 prompt=215 completion=158 finish=stop queued_s=0.001 ttft_s=0.643 tok_s=132.1") == "chat prompt=215 completion=158 finish=stop tok_s=132.1"
            && MainForm.SeppiaLogForUi("[seppia:perf] decode_graph=ON(replays=1) spec_graph=ON(replays=276) mega_graph=ON(replays=276) wide_suffix=N/A batch_tree=ON(replays=38) l2_hints=ON l2_persist=ON prefill_gemm_pin=ON sliding_l2_split=N/A moe_mma=ON kv_format=int8 reuse=checkpoint reused=17344 prefilled=35458 generated=1373 accept=3.97/rnd prefill=1.707s decode=2.406s ttft=1.707s total=4.114s vram=22.24/23.99GiB")
                == "perf reuse=checkpoint prefill 35458 tokens (20772.1 tok/s) decode 1373 tokens (570.7 tok/s)"
            && MainForm.SeppiaLogForUi("[seppia:perf] kv_format=int8 reuse=none reused=0 prefilled=215 generated=158 accept=1.98/rnd prefill=0.641s decode=1.188s ttft=0.641s total=1.829s vram=21.83/23.99GiB")
                == "perf prefill 215 tokens (335.4 tok/s) decode 158 tokens (133.0 tok/s)"
            && MainForm.SeppiaLogForUi("[seppia:perf] kv_format=seal2 reuse=extend reused=54174 prefilled=133 generated=14755 accept=0.80/rnd prefill=0.058s decode=27.469s ttft=0.058s total=27.528s vram=23.60/23.99GiB")
                == "perf kv=seal2 reuse=extend accept=0.80/rnd prefill 133 tokens (2293.1 tok/s) decode 14755 tokens (537.2 tok/s) vram=23.60/23.99GiB"
            && MainForm.SeppiaLogForUi("[seppia:perf] prefill=0.500s decode=1.000s") == "perf prefill 0.500s decode 1.000s"
            && MainForm.SeppiaLogForUi("[seppia:perf:warn] thinking_loop_cut(x1: repeated thinking n-gram forced close)") == "[warn] thinking_loop_cut(x1: repeated thinking n-gram forced close)"
            && MainForm.SeppiaLogForUi("[00:14:31.000] [error] boom") == "[error] boom"
            && MainForm.SeppiaLogForUi("网关收到 POST /v1/chat/completions（model=qwen4-35b-a3b-agentic387-ud-iq4_xs）") == "网关收到 POST /v1/chat/completions"
            && MainForm.SeppiaReadyLogLine("[00:14:29.280] [info] seppia serve: ready model=qwen4-35b-a3b-agentic387-ud-iq4_xs url=http://127.0.0.1:8071 ready_s=19.176203", 8071)
                == "Seppia 引擎已就绪（qwen4-35b-a3b-agentic387-ud-iq4_xs · 内部端口 8071 · 启动 19.2 秒）",
            "chat=[" + MainForm.SeppiaLogForUi("chat id=x prompt=215 completion=158 finish=stop ttft_s=0.643 tok_s=132.1") + "]");

        var kvS = new Settings { SeppiaKv = "seal2", SeppiaCtx = "2097152" };
        var kvArgv = MainForm.SeppiaArgv(kvS, 8071);
        Check("S-20 KV 精度可切 int8 / seal2（不再钉死 int8）：argv quant 跟着走，seal2 上下文上限 2M、int8 上限 1M",
            Val(kvArgv, "--quant") == "kv=seal2,drafter=int8,vision=w4a8"
            && MainForm.SeppiaKvValue(kvS) == "seal2" && MainForm.SeppiaKvValue(new Settings()) == "int8"
            && MainForm.SeppiaKvProblem("int8") is null && MainForm.SeppiaKvProblem("seal2") is null
            && MainForm.SeppiaKvProblem("bf16") is not null
            && MainForm.SeppiaCtxProblem("2097152", "seal2") is null
            && MainForm.SeppiaCtxProblem("2097153", "seal2") is not null
            && MainForm.SeppiaCtxProblem("2097152", "int8") is not null
            && MainForm.SeppiaCtxProblem("1048576", "int8") is null,
            "quant=" + Val(kvArgv, "--quant") + " ctxSeal2=" + MainForm.SeppiaCtxProblem("2097152", "seal2"));

        var seppiaMetrics = string.Join("\n",
            "# HELP seppia_live_prefill_tok_s live",
            "seppia_live_prefill_tok_s{model=\"qwen4-35b-a3b-agentic387-ud-iq4_xs\"} 1305.400",
            "seppia_live_decode_tok_s{model=\"qwen4-35b-a3b-agentic387-ud-iq4_xs\"} 683.142",
            "seppia_requests_waiting{model=\"qwen4-35b-a3b-agentic387-ud-iq4_xs\"} 2",
            "seppia_prefix_cache_hits_tokens_total{model=\"qwen4-35b-a3b-agentic387-ud-iq4_xs\",tier=\"l1_vram\"} 535064",
            "seppia_prefix_cache_hits_tokens_total{model=\"qwen4-35b-a3b-agentic387-ud-iq4_xs\",tier=\"l2_ram\"} 180192",
            "seppia_prefix_cache_hits_tokens_total{model=\"qwen4-35b-a3b-agentic387-ud-iq4_xs\",tier=\"l3_disk\"} 0",
            "seppia_prefix_cache_queries_tokens_total{model=\"qwen4-35b-a3b-agentic387-ud-iq4_xs\"} 903844",
            "seppia_tokens_prompt_total{model=\"qwen4-35b-a3b-agentic387-ud-iq4_xs\"} 903844",
            "seppia_tokens_generated_total{model=\"qwen4-35b-a3b-agentic387-ud-iq4_xs\"} 70598",
            "seppia_spec_accept_rate{model=\"qwen4-35b-a3b-agentic387-ud-iq4_xs\"} 2.4800");
        var reqLine = "request id=chatcmpl-x reuse=checkpoint reused=26048 prefilled=583 generated=202 prefill_s=2.176 decode_s=3.702";
        var reqStats = MainForm.SeppiaRequestStats(reqLine);
        var seppiaPack = MainForm.SeppiaPackFromMetrics(seppiaMetrics, 583, 2.176, 202, 3.702);
        Check("S-22 Seppia 状态栏取数：/metrics 解析（当前 prefill/decode、队列、输入/输出、缓存命中三 tier 求和、MTP 接受率 = accept_rate ÷ draft-tokens 设置值）+ request 行累加平均",
            MainForm.SeppiaMetricSum(seppiaMetrics, "seppia_prefix_cache_hits_tokens_total") == 715256
            && reqStats.Prefilled == 583 && reqStats.PrefillSec == 2.176
            && reqStats.Generated == 202 && reqStats.DecodeSec == 3.702
            && MainForm.SeppiaRequestStats("chat id=x prompt=1 completion=2").Prefilled is null
            && seppiaPack.PrefillNow == 1305.4 && seppiaPack.DecodeNow == 683.142
            && seppiaPack.Queue == 2 && seppiaPack.TokIn == 903844 && seppiaPack.TokOut == 70598
            && seppiaPack.Accept is { } ap && Math.Abs(ap - 35.43) < 0.05
            && seppiaPack.CacheHitPct is { } cp && Math.Abs(cp - 79.13) < 0.05
            && seppiaPack.PrefillAvg is { } pa && Math.Abs(pa - 267.9) < 0.1
            && seppiaPack.DecodeAvg is { } da && Math.Abs(da - 54.6) < 0.1,
            $"cache={seppiaPack.CacheHitPct:0.00} accept={seppiaPack.Accept:0.0} preAvg={seppiaPack.PrefillAvg:0.0} decAvg={seppiaPack.DecodeAvg:0.0}");
        uiForm.SetSeppiaPackForTest(seppiaPack);
        var wiredPack = uiForm.View("seppia").StatsValues();
        uiForm.SetSeppiaPackForTest(MainForm.EmptyPack);
        Check("S-22b Seppia 模块表状态栏接线：StatsValues 读 _seppiaPack（喂进去能读到），空包时各档全短横",
            wiredPack.PrefillNow == 1305.4 && wiredPack.Queue == 2 && wiredPack.TokOut == 70598
            && uiForm.View("seppia").StatsValues().PrefillNow is null
            && uiForm.View("seppia").StatsValues().Queue is null,
            $"wired={wiredPack.PrefillNow}");

        // S-23：chat + perf 合并（DEC-256，他：两行像、合成一行、优先保留 chat）
        var chatLine = "chat id=chatcmpl-x prompt=221355 completion=654 finish=tool_calls queued_s=0.000 ttft_s=0.834 tok_s=376.4";
        var perfLine = "[seppia:perf] kv_format=int8 reuse=extend reused=26048 prefilled=4205 generated=654 accept=1.20/rnd prefill=0.834s decode=1.737s ttft=0.834s total=2.571s vram=22.50/23.99GiB";
        const string mergedExpect = "chat prompt=221355 completion=654 finish=tool_calls tok_s=376.4 reuse=extend prefill 4205 tokens (5042.0 tok/s)";
        var t0 = new DateTime(2026, 12, 23, 1, 5, 0);
        string MergeRun(string first, string second, out int pendingLeft)
        {
            var m = new SeppiaLogMerger();
            var outs = new List<string>();
            m.Feed(first, t0, (_, s) => { if (s.Length > 0) outs.Add(s); });
            m.Feed(second, t0.AddMilliseconds(200), (_, s) => { if (s.Length > 0) outs.Add(s); });
            m.Flush(t0.AddSeconds(10), SeppiaLogMerger.PairTimeoutSeconds, (_, s) => { if (s.Length > 0) outs.Add(s); });
            pendingLeft = m.PendingCount;
            return string.Join(" | ", outs);
        }
        var mg1 = MergeRun(chatLine, perfLine, out var p1);
        var mg2 = MergeRun(perfLine, chatLine, out var p2);
        Check("S-23 chat + perf 合并成一行（两种到达顺序都能配：chat 为主 + reuse + prefill token 数/速度，decode 不重复）",
            mg1 == mergedExpect && mg2 == mergedExpect && p1 == 0 && p2 == 0, "mg1=[" + mg1 + "] mg2=[" + mg2 + "]");

        var chatB = "chat id=chatcmpl-y prompt=228051 completion=951 finish=stop queued_s=0.000 ttft_s=0.250 tok_s=316.0";
        var perfB = "[seppia:perf] kv_format=int8 reuse=extend reused=1 prefilled=79 generated=951 accept=1.10/rnd prefill=0.250s decode=3.009s ttft=0.250s total=3.259s vram=22.00/23.99GiB";
        var m3 = new SeppiaLogMerger();
        var o3 = new List<string>();
        void E3(DateTime _, string s) { if (s.Length > 0) o3.Add(s); }
        m3.Feed(chatLine, t0, E3); m3.Feed(chatB, t0.AddMilliseconds(50), E3);
        m3.Feed(perfB, t0.AddMilliseconds(100), E3); m3.Feed(perfLine, t0.AddMilliseconds(150), E3);
        m3.Flush(t0.AddSeconds(10), SeppiaLogMerger.PairTimeoutSeconds, E3);
        Check("S-23b 并发交错按数值配对（completion==generated 且 ttft≈prefill）：A 的 chat 配 A 的 perf、B 配 B",
            o3.Count == 2 && o3.Contains(mergedExpect)
            && o3.Contains("chat prompt=228051 completion=951 finish=stop tok_s=316.0 reuse=extend prefill 79 tokens (316.0 tok/s)"),
            string.Join(" | ", o3));

        var m4 = new SeppiaLogMerger();
        var o4 = new List<string>();
        void E4(DateTime _, string s) { if (s.Length > 0) o4.Add(s); }
        m4.Feed(chatLine, t0, E4);
        m4.Feed("[seppia:perf] kv_format=int8 reuse=none reused=0 prefilled=10 generated=999 accept=2.00/rnd prefill=0.500s decode=1.000s ttft=0.500s total=1.500s vram=22.00/23.99GiB", t0.AddMilliseconds(100), E4);
        int before4 = o4.Count;
        m4.Flush(t0.AddSeconds(4), SeppiaLogMerger.PairTimeoutSeconds, E4);
        Check("S-23c 配不上 / 只剩单条：不硬拼，超时后各自按单行摘要输出（chat / perf 带 decode）",
            before4 == 0 && o4.Count == 2
            && o4[0] == "chat prompt=221355 completion=654 finish=tool_calls tok_s=376.4"
            && o4[1] == "perf prefill 10 tokens (20.0 tok/s) decode 999 tokens (999.0 tok/s)",
            string.Join(" | ", o4));

        var m5 = new SeppiaLogMerger();
        var o5 = new List<string>();
        m5.Feed("[00:14:31.000] [error] boom", t0, (_, s) => { if (s.Length > 0) o5.Add(s); });
        m5.Feed("[seppia:perf:warn] thinking_loop_cut(x1: repeated thinking n-gram forced close)", t0, (_, s) => { if (s.Length > 0) o5.Add(s); });
        Check("S-23d 非 chat/perf 行原样走界面摘要（warn/error 照留，不参与配对）",
            o5.Count == 2 && o5[0] == "[error] boom"
            && o5[1] == "[warn] thinking_loop_cut(x1: repeated thinking n-gram forced close)",
            string.Join(" | ", o5));

        var chatSeal = "chat id=chatcmpl-z prompt=1000 completion=654 finish=stop queued_s=0.000 ttft_s=0.058 tok_s=537.0";
        var perfSeal = "[seppia:perf] kv_format=seal2 reuse=extend reused=1 prefilled=133 generated=654 accept=0.80/rnd prefill=0.058s decode=27.469s ttft=0.058s total=27.527s vram=23.60/23.99GiB";
        var m6 = MergeRun(chatSeal, perfSeal, out var p6);
        Check("S-23e 合并时按需字段照旧（kv 非 int8 / accept<1.0 / vram≥97% 追加；decode 仍不重复）",
            m6 == "chat prompt=1000 completion=654 finish=stop tok_s=537.0 kv=seal2 reuse=extend accept=0.80/rnd prefill 133 tokens (2293.1 tok/s) vram=23.60/23.99GiB"
            && p6 == 0,
            "m6=[" + m6 + "]");

        // S-19：构造时 MirrorSavedParams 早于 seppia.ini 装载 —— 必须把家底值同步进 _savedParams，
        // 否则设置页保存走 ForDisk 会把 ctx/max_batch 等写回出厂默认（真实文件 ctx=1048576 会被冲回 524288）。
        var baseHome = MainForm.Scratch("selftest-seppia-baseline");
        try { Directory.CreateDirectory(baseHome); } catch { /* 建不出来下面会红 */ }
        // 记下当前改道目录（selftest-seppia）以便恢复
        var curIni = MainForm.SeppiaIniPath();
        var curHome = Path.GetDirectoryName(curIni) ?? "";
        try
        {
            var baselineText = "# test\nmodel_path = C:\\m.gguf\ndrafter_path = C:\\dflash2\nvision_path = C:\\mmproj.gguf\n" +
                "ctx = 1048576\neffort = xhigh\nvision = true\nextra_args =\nmax_batch = 8\ntemperature = 0.6\n";
            // 按当前选中档取家底（DEC-226 / BUG-052：用例不许把用户选的档钉死）
            var curTag = "";
            try
            {
                foreach (var line in File.ReadAllLines(MainForm.ConfigPathForTest))
                    if (line.Trim().StartsWith("SeppiaModel=", StringComparison.OrdinalIgnoreCase))
                        curTag = line.Trim()["SeppiaModel=".Length..].Trim();
            }
            catch { /* 读不动 = 默认档 */ }
            MainForm.UseTempSeppiaHomeForTest(baseHome);
            File.WriteAllText(MainForm.SeppiaIniPath(), baselineText, new UTF8Encoding(false));
            if (curTag.Length > 0)
                File.WriteAllText(MainForm.SeppiaIniPathFor(curTag), baselineText, new UTF8Encoding(false));
            using (var fBase = new MainForm())
            {
                fBase.CreateControl();
                Check("S-19 家底值同步进磁盘基线（构造早于家底装载，跟随当前选中档）：ctx=1048576 / max_batch=8 不会被 ForDisk 写回默认",
                    fBase.SeppiaBaselineCtxForTest == "1048576" && fBase.SeppiaBaselineMaxBatchForTest == "8",
                    $"ctx={fBase.SeppiaBaselineCtxForTest} maxbatch={fBase.SeppiaBaselineMaxBatchForTest}");
            }
        }
        finally { MainForm.UseTempSeppiaHomeForTest(curHome); }

        // S-24：手动安装入口常驻 + 连败阈值（直链/校验值只在连败 N 次后额外贴出）
        Check("S-24 手动安装常驻 + 连败阈值：未探到远端 Ready=false，探到后 Ready=true；同 tag 连败累计，换 tag 从 1 计，满 3 次才贴直链",
            MainForm.SeppiaManualDownloadAfterFails == 3
            && MainForm.SeppiaFailCountAfter(0, "v0.8.2", "v0.8.3") == 1
            && MainForm.SeppiaFailCountAfter(1, "v0.8.3", "v0.8.3") == 2
            && MainForm.SeppiaFailCountAfter(2, "v0.8.3", "v0.8.3") == 3
            && MainForm.SeppiaFailCountAfter(5, "v0.8.3", "v0.8.4") == 1
            && !MainForm.SeppiaManualShowLink(2) && MainForm.SeppiaManualShowLink(3)
            && MainForm.SeppiaManualInfoFor(0, "", "", 0, "", "a.zip") is { Ready: false }
            && MainForm.SeppiaManualInfoFor(0, "v0.8.3", "https://x/a.zip", 100, "abc", "a.zip") is { Ready: true, Failures: 0 },
            "阈值=3 / 未检查时禁用 / 探到后常驻可用 / 换 tag 重计");

        var mi = MainForm.SeppiaManualInfoFor(3, "v0.8.3",
            "https://github.com/sfumato-ai/seppia/releases/download/v0.8.3/seppia-windows-x86_64-cu134.zip",
            820697463, "14821e1e5f01cf777b140ae40d303fdc0c219b78c002ac09db966a7549636f4f",
            "seppia-windows-x86_64-cu134.zip");
        Check("S-24b 连败 3 次后带齐 GitHub 永久直链、体积、sha256 与失败次数（不贴 302 后的临时签名地址）",
            mi is { Ready: true } && mi.Failures == 3 && mi.Size == 820697463
            && mi.Url.Contains("github.com/sfumato-ai/seppia/releases/download/v0.8.3/")
            && mi.Sha256 == "14821e1e5f01cf777b140ae40d303fdc0c219b78c002ac09db966a7549636f4f"
            && mi.FileName == "seppia-windows-x86_64-cu134.zip",
            mi?.ToString() ?? "null");

        // S-24c：手动安装成功后走全链统一收口问是否删本地安装包；只有点「删除」才动用户挑的文件（实跑目录无源码时 -1 跳过扫描）。
        var askHook = CodeHits("ApplySeppiaZip(src, newTag, () => " + "OfferDeleteUpdatePackages");
        Check("S-24c 手动安装成功后问是否删本地安装包，只有点「删除」才动文件（统一收口挂接）",
            !MainForm.UpdatePackageDeleteWanted(DialogResult.No)
            && !MainForm.UpdatePackageDeleteWanted(DialogResult.Cancel)
            && MainForm.UpdatePackageDeleteWanted(DialogResult.Yes)
            && askHook is -1 or 1,
            "挂接命中 " + askHook);

        // S-25（DEC-276）：Seppia 自带离线聊天网页端 = serve 根路径 /，卡2「打开网页」出面（与 Strata / llama 同位）
        {
            var pageBak = uiForm.ActiveModuleForTest;
            try
            {
                uiForm.SwitchModuleForTest("strata");
                var webSlot = uiForm.Card2SideSlotsForTest().web;
                uiForm.SwitchModuleForTest("seppia");
                var seppiaSlot = uiForm.Card2SideSlotsForTest().web;
                var badge = uiForm.NinferEngineBadgeForTest().Bounds;
                var url = uiForm.SeppiaWebUrlForTest();
                Check("S-25 Seppia 页卡2 出「打开网页」（与 Strata 同位、只读引擎铭牌仍在画外）",
                    uiForm.View("seppia").WebButtonShown && seppiaSlot == webSlot
                    && seppiaSlot.Left >= 0 && badge.Left < -1000,
                    $"seppiaWeb={seppiaSlot} strataWeb={webSlot} badge={badge}");
                Check("S-25b Seppia 网页入口 = serve 根路径 /（自带聊天页，不是 API 的 /v1）",
                    Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    && uri.Scheme == "http" && uri.AbsolutePath == "/" && uri.Query.Length == 0
                    && uri.Port is >= 1 and <= 65535,
                    url);
            }
            finally { uiForm.SwitchModuleForTest(pageBak); }
        }

        // S-26~S-35（DEC-279/281/282）：Seppia 多档机制（内置第二档已撤，用合成档名验通用能力）
        {
            const string extraTag = "test-extra-profile";
            var dir = MainForm.Scratch("selftest-seppia-profiles");
            try { Directory.CreateDirectory(dir); } catch { /* 建不出来下面会红 */ }
            var profilesHomeBak = Path.GetDirectoryName(MainForm.SeppiaIniPath()) ?? "";
            MainForm.UseTempSeppiaHomeForTest(dir);
            string QVal(List<string> a, string flag)
            {
                int i = a.IndexOf(flag);
                return i >= 0 && i + 1 < a.Count ? a[i + 1] : "";
            }
            try
            {
                var baseS = new Settings();
                Check("S-26 档到家底映射：默认档仍是 seppia.ini，其余档 = <档名>.ini，非法字符被洗掉",
                    MainForm.SeppiaIniPathFor(MainForm.SeppiaDefaultTag) == MainForm.SeppiaIniPath()
                    && MainForm.SeppiaIniPathFor(extraTag).EndsWith(extraTag + ".ini", StringComparison.Ordinal)
                    && MainForm.SeppiaIniPathFor("../evil tag").Contains("_evil_tag.ini", StringComparison.Ordinal)
                    && MainForm.SeppiaIniPathFor("") == MainForm.SeppiaIniPath(),
                    MainForm.SeppiaIniPathFor(extraTag));

                var extra = baseS.Clone();
                extra.SeppiaModel = extraTag;
                extra.SeppiaCtx = "524288"; extra.SeppiaEffort = "high"; extra.SeppiaPleIo = "mmap"; extra.SeppiaMaxBatch = "2";
                extra.SeppiaTemperature = "1.0"; extra.SeppiaTopP = "0.95"; extra.SeppiaTopK = "20";
                extra.SeppiaMinP = "0.0"; extra.SeppiaPresence = "0.0"; extra.SeppiaRepeatPenalty = "1.0";
                var argvExtra = MainForm.SeppiaArgv(extra, 8071);
                Check("S-27 额外档参数出命令行：512K + 推荐采样六格 + effort=high + ple-io mmap + 并发 2，草稿/视觉沿用现成件",
                    QVal(argvExtra, "--ple-io") == "mmap" && QVal(argvExtra, "--ctx") == "524288"
                    && QVal(argvExtra, "--temperature") == "1.0" && QVal(argvExtra, "--top-p") == "0.95"
                    && QVal(argvExtra, "--top-k") == "20" && QVal(argvExtra, "--min-p") == "0.0"
                    && QVal(argvExtra, "--presence-penalty") == "0.0" && QVal(argvExtra, "--repeat-penalty") == "1.0"
                    && QVal(argvExtra, "--default-effort") == "high" && QVal(argvExtra, "--max-batch") == "2"
                    && QVal(argvExtra, "--model-id") == extraTag
                    && QVal(argvExtra, "--drafter-path") == baseS.SeppiaDrafterPath
                    && QVal(argvExtra, "--vision") == baseS.SeppiaVisionPath,
                    string.Join(" ", argvExtra));

                Check("S-28 PLE I/O 归一与校验：auto/direct/mmap/ram 合法，乱词拒；老档默认 ram 不被动",
                    MainForm.SeppiaPleIoValue(new Settings()) == "ram"
                    && MainForm.SeppiaPleIoValue(extra) == "mmap"
                    && MainForm.SeppiaPleIoProblem("auto") is null && MainForm.SeppiaPleIoProblem("direct") is null
                    && MainForm.SeppiaPleIoProblem("mmap") is null && MainForm.SeppiaPleIoProblem("ram") is null
                    && MainForm.SeppiaPleIoProblem("") is null && MainForm.SeppiaPleIoProblem("disk") is not null,
                    "val=" + MainForm.SeppiaPleIoValue(extra));

                var shard1 = Path.Combine(dir, "Test-Model-00001-of-00002.gguf");
                var shard2 = Path.Combine(dir, "Test-Model-00002-of-00002.gguf");
                try { File.WriteAllBytes(shard1, new byte[] { 1, 2, 3 }); } catch { }
                Check("S-29 分片 GGUF 校验：缺第二片当场点名",
                    MainForm.SeppiaSplitShardsProblem(shard1) is { } se && se.Contains("00002-of-00002"),
                    MainForm.SeppiaSplitShardsProblem(shard1) ?? "null");
                try { File.WriteAllBytes(shard2, new byte[] { 4, 5 }); } catch { }
                Check("S-29b 分片齐了放行；单文件与主文件不在都不误报",
                    MainForm.SeppiaSplitShardsProblem(shard1) is null
                    && MainForm.SeppiaSplitShardsProblem(Path.Combine(dir, "single.gguf")) is null
                    && MainForm.SeppiaSplitShardsProblem(Path.Combine(dir, "absent-00001-of-00002.gguf")) is null,
                    "ok");

                var extraDisk = extra.Clone();
                extraDisk.SeppiaModelPath = shard1;
                extraDisk.SeppiaDrafterPath = dir;
                extraDisk.SeppiaVision = false;
                File.WriteAllText(MainForm.SeppiaIniPathFor(MainForm.SeppiaDefaultTag), SeppiaIni.ToText(baseS), new UTF8Encoding(false));
                File.WriteAllText(MainForm.SeppiaIniPathFor(extraTag), SeppiaIni.ToText(extraDisk), new UTF8Encoding(false));
                var tags = MainForm.SeppiaProfileTags();
                var scanned = MainForm.ScanSeppiaModelsForTest(baseS);
                Check("S-30 多档发现：两份家底 -> 两个档，默认档在前；额外档从自己那份读、就绪判定认两片齐",
                    tags.Count == 2 && tags[0] == MainForm.SeppiaDefaultTag && tags[1] == extraTag
                    && scanned.Count == 2 && scanned[0].Tag == MainForm.SeppiaDefaultTag
                    && scanned[0].ConfigPath == MainForm.SeppiaIniPathFor(MainForm.SeppiaDefaultTag)
                    && scanned[1].Tag == extraTag && scanned[1].Ready
                    && scanned[1].ConfigPath == MainForm.SeppiaIniPathFor(extraTag),
                    string.Join("/", tags) + " ready=" + string.Join("/", scanned.Select(x => x.Ready)));

                var stampBefore = uiForm.SeppiaListStamp();
                File.WriteAllText(Path.Combine(dir, "extra-profile.ini"), SeppiaIni.ToText(extraDisk), new UTF8Encoding(false));
                Check("S-31 列表戳覆盖整个档目录：新加一份档 ini 戳就变（DEC-222 重扫能带上）",
                    stampBefore.Length > 0 && uiForm.SeppiaListStamp() != stampBefore,
                    "before=" + stampBefore + " after=" + uiForm.SeppiaListStamp());
                File.Delete(Path.Combine(dir, "extra-profile.ini"));

                using (var fProf = new MainForm())
                {
                    fProf.CreateControl();
                    fProf.ApplySeppiaRecord(extraTag);
                    Check("S-32 切档读盘：ApplySeppiaRecord 把额外档的 512K/推荐参数/ple_io=mmap 读上当前档",
                        fProf.SeppiaCurrentTagForTest == extraTag
                        && fProf.SeppiaCurrentPleIoForTest == "mmap"
                        && fProf.SeppiaCurrentModelPathForTest == shard1,
                        "tag=" + fProf.SeppiaCurrentTagForTest + " ple=" + fProf.SeppiaCurrentPleIoForTest);
                    fProf.ApplySeppiaRecord(MainForm.SeppiaDefaultTag);
                    Check("S-33 切回默认档：IQ4 家底一字未动，ple_io 仍 ram、默认上下文 524288",
                        fProf.SeppiaCurrentTagForTest == MainForm.SeppiaDefaultTag
                        && fProf.SeppiaCurrentPleIoForTest == "ram"
                        && fProf.SeppiaCurrentModelPathForTest == baseS.SeppiaModelPath,
                        "tag=" + fProf.SeppiaCurrentTagForTest + " ple=" + fProf.SeppiaCurrentPleIoForTest);
                }

                var round = extra.Clone();
                round.SeppiaPleIo = "bogus";
                SeppiaIni.LoadInto(round, MainForm.SeppiaIniPathFor(extraTag));
                Check("S-34 seppia.ini 往返带上 ple_io：Diff 能报出 PLE I/O 改动，LoadInto 读回 mmap",
                    round.SeppiaPleIo == "mmap"
                    && SeppiaIni.Diff(SeppiaIni.ValuesOf(round), extraDisk).Count == 0
                    && SeppiaIni.Diff(SeppiaIni.ValuesOf(round), extra).Any(d => d.StartsWith("模型文件", StringComparison.Ordinal))
                    && SeppiaIni.Keys.Contains(SeppiaIni.KeyPleIo),
                    "ple=" + round.SeppiaPleIo);

                // S-35（跨档 ple_io 泄漏回归，2026-12-30）：老 seppia.ini 没有 ple_io 键，
                // 从额外档（mmap）切回来时必须回 ram，不能继承上一档内存值。
                var noPle = SeppiaIni.ToText(baseS).Replace("ple_io = ram\r\n", "").Replace("ple_io = ram\n", "");
                File.WriteAllText(MainForm.SeppiaIniPathFor(MainForm.SeppiaDefaultTag), noPle, new UTF8Encoding(false));
                using (var fLeak = new MainForm())
                {
                    fLeak.CreateControl();
                    fLeak.ApplySeppiaRecord(extraTag);
                    var exPle = fLeak.SeppiaCurrentPleIoForTest;
                    fLeak.ApplySeppiaRecord(MainForm.SeppiaDefaultTag);
                    var defPle = fLeak.SeppiaCurrentPleIoForTest;
                    Check("S-35 切档不漏 ple_io：额外档 mmap → 回默认档（ini 缺键）必须回 ram，不继承 mmap",
                        exPle == "mmap" && defPle == "ram",
                        $"extra={exPle} default={defPle}");
                }
            }
            finally { MainForm.UseTempSeppiaHomeForTest(profilesHomeBak); }
        }
    }
}
