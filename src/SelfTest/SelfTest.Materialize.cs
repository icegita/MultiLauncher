using System.Text;
using System.Text.Json.Nodes;

namespace MultiLauncher;

// 物化组（用例 1 / 1b / DEC-097④ rope / 2 / 3 / 4 / 4c / 4d / 4e / 4b）：界面参数 → 物化运行配置的全套判据。
// seeded + BaseCase() 是这个组的本地基准（原 RunBody try 里的局部量，随组一起搬来，一行未改）。
// 2026-10-15 从 RunBody 整体搬出；跨块的 models/target 见 SelfTest.State.cs。
internal static partial class SelfTest
{
    internal static void MaterializeAndKnobs()
    {
        // 拆分收尾账（2026-10-15）：target 提升成字段后，编译器不再跨方法跟踪"RunBody 已判过非空"
        //（那条 `target is null` 早退在 RunBody 里），于是这里出现 CS8602。给一个本地非空别名把可空性
        // 交回编译器 —— 零行为改动（判据仍只认 RunBody 那一条早退），只是把编译器的账平掉。
        var target = SelfTest.target!;
            var baseArgs = BaseArgs(target.ConfigPath);
            W("base args: " + string.Join(" ", baseArgs));
            var baseObj = JsonNode.Parse(File.ReadAllText(target.ConfigPath)) as JsonObject;
            bool baseGlimmer = MainForm.IsGlimmerConfig(baseObj);
            var visionProbe = new Settings { Root = root, Model = target.Tag };
            if (baseGlimmer) MainForm.ReadKnobsFromModel(root, target.Tag, visionProbe);
            bool baseHasVision = baseGlimmer
                ? visionProbe.Vision != "none"
                : baseObj?["vision"] is JsonObject;
            W("模型自带视觉: " + baseHasVision);
            // DEC-036：配置 env 里的 arena pin 是 0.1.35 的本机 WDDM 修复，留着对照"留空 = 沿用"
            var baseEnvPin = (JsonNode.Parse(File.ReadAllText(target.ConfigPath)) as JsonObject)?["env"]?["STRATA_ARENA_PIN_GIB"]?.GetValue<string>() ?? "";
            // 2026-12-22：模板可能自带别的 env 键（本机 qwen4 模板有 STRATA_SPEC_COST）——「留空不产生 env 节点」
            // 这条判据改为认「壳没往里添 pin」；模板本来没有 env 时才要求整节点不出现（不再被他的配置决定红绿）。
            bool baseHasEnv = (JsonNode.Parse(File.ReadAllText(target.ConfigPath)) as JsonObject)?["env"] is JsonObject;
            W("模型配置 env pin: '" + baseEnvPin + "'");
            // 用例的基准 = 界面首次运行时的样子：先按模型自己的配置播种可调项
            var seeded = new Settings { Root = root, Model = target.Tag };
            MainForm.ReadKnobsFromModel(root, target.Tag, seeded);
            W("播种参数: ctx=" + seeded.Context + " kv=" + seeded.Kv + " kvResident=" + seeded.KvResident + " vision=" + seeded.Vision);
            Settings BaseCase() => new Settings
            {
                Root = root, Model = target.Tag, Port = "8080", Host = "127.0.0.1",
                Context = seeded.Context, Kv = seeded.Kv, KvResident = seeded.KvResident,
                Spec = seeded.Spec, SpecMinP = seeded.SpecMinP, ExpertCache = seeded.ExpertCache, Prefill = seeded.Prefill,
                Vision = seeded.Vision, VramReserveMib = seeded.VramReserveMib,
                Gpu = seeded.Gpu, LayerSplit = seeded.LayerSplit,
            };

            // --- 用例 1：界面默认设置 ---
            var s1 = BaseCase();
            if (Materialize(s1, out var n1, out var e1))
            {
                var a1 = ArgList(n1);
                W("默认 args: " + string.Join(" ", a1));
                Check("默认：--max-context 与模型配置一致", Value(a1, "--max-context") == seeded.Context, Value(a1, "--max-context") ?? "");
                Check("默认：--kv 与模型配置一致", Value(a1, "--kv") == seeded.Kv);
                Check("默认：模型路径参数原样保留",
                    Value(a1, "--pack") == Value(baseArgs, "--pack") && Value(a1, "--native") == Value(baseArgs, "--native") &&
                    Value(a1, "--mtp") == Value(baseArgs, "--mtp") && Value(a1, "--ple-gguf") == Value(baseArgs, "--ple-gguf") &&
                    Value(a1, "--expert-profile") == Value(baseArgs, "--expert-profile"));
                Check("默认：受管 flag 各只出现一次", new[] { "--max-context", "--kv", "--spec", "--spec-min-p", "--expert-cache", "--prefill", "--vision", "--vram-reserve-mib" }
                    .All(f => a1.Count(x => x == f) <= 1));
                Check("默认：config 的 port / host 正确", n1?["port"]?.GetValue<int>() == 8080 && n1?["host"]?.GetValue<string>() == "127.0.0.1");
                Check("默认：视觉与模型能力一致", baseGlimmer
                    ? (baseHasVision ? a1.Contains("--vision-mode") : !a1.Contains("--vision-mode"))
                    : baseHasVision ? a1.Contains("--vision") : n1?["vision"] is null);
                Check("默认：arena pin 留空 = 沿用配置里的值（不删）",
                    (n1?["env"]?["STRATA_ARENA_PIN_GIB"]?.GetValue<string>() ?? "") == baseEnvPin, "配置 pin='" + baseEnvPin + "'");
            }
            else Check("默认设置物化成功", false, e1);

            // --- 用例 1b：从模型自己的配置播种（换模型 / 首次运行的路径） ---
            var s5 = new Settings { Root = root, Model = target.Tag };
            Check("能从模型配置读出可调项", MainForm.ReadKnobsFromModel(root, target.Tag, s5));
            W("读出参数: ctx=" + s5.Context + " kv=" + s5.Kv + " kvResident=" + s5.KvResident + " spec=" + s5.Spec +
              " vision=" + s5.Vision + " gpu='" + s5.Gpu + "' vram=" + s5.VramReserveMib);
            Check("读出：上下文等于模型配置", s5.Context == (Value(baseArgs, "--max-context") ?? Value(baseArgs, "--ctx")));
            Check("读出：KV 驻留与模型配置一致", s5.KvResident == baseArgs.Contains("--kv-resident"));
            Check("读出：视觉与模型配置一致", (s5.Vision != "none") == baseHasVision);
            Check("读出：模型名 = 配置里的 model_name",
                s5.ApiModel == ((JsonNode.Parse(File.ReadAllText(target.ConfigPath)) as JsonObject)?["model_name"]?.GetValue<string>() ?? ""));
            // Muse-Glimmer 模板只声明 --ctx/--kv 等，spec / expert-cache / prefill 由壳在物化时补；模板没写的就不比。
            Check("读出：spec / expert-cache / prefill 与模型一致（模板写了才比）",
                (Value(baseArgs, "--spec") is not { } bs || s5.Spec == bs)
                && (Value(baseArgs, "--expert-cache") is not { } be || s5.ExpertCache == be)
                && (Value(baseArgs, "--prefill") is not { } bp || s5.Prefill == bp));
            if (Materialize(s5, out var n5, out var e5))
            {
                var a5 = ArgList(n5);
                var m5 = Managed(a5);
                var mb = Managed(baseArgs);
                var diff = m5.Where(kv => mb.TryGetValue(kv.Key, out var bv) && bv is not null && kv.Value != bv)
                             .Select(kv => kv.Key + ":" + kv.Value + "!=" + mb[kv.Key]).ToList();
                Check("读出的参数物化后与 SETUP 配的那一套完全一致", diff.Count == 0, string.Join(" ", diff));
            }
            else Check("播种用例物化成功", false, e5);

            var s6 = BaseCase();
            s6.ApiModel = "my-strata";
            if (Materialize(s6, out var n6, out var e6))
                Check("模型名写进 config 的 model_name", n6?["model_name"]?.GetValue<string>() == "my-strata");
            else Check("模型名用例物化成功", false, e6);

            // --- DEC-097④：上下文超过训练长度 → 壳自动补 rope（界面上不给它长格子） ---
            Check("rope 推法：等于训练长度不开、超了就按 因子 = 上下文/训练长度",
                MainForm.RopeFor(262144, 262144) is null
                && MainForm.RopeFor(262144, 393216)!.Value.Factor == "1.5"
                && MainForm.RopeFor(262144, 524288)!.Value is ("yarn", "2")
                && MainForm.RopeFor(262144, 786432)!.Value.Factor == "3"
                && MainForm.RopeFor(262144, 1048576)!.Value.Factor == "4"
                && MainForm.RopeFor(0, 524288) is null,        // 训练长度取不到 = 这条不推（不拿猜出来的因子写坏配置）
                MainForm.RopeFor(262144, 524288)?.ToString() ?? "null");
            Check("训练长度从模板反推：模板自己带 yarn 2 @524288 时基数还是 262144（不是把 524288 当基数再乘一次）",
                MainForm.TrainedContextOf(new List<string> { "--max-context", "262144" }) == 262144
                && MainForm.TrainedContextOf(new List<string> { "--max-context", "524288", "--rope-scaling", "yarn", "--rope-scale", "2" }) == 262144
                && MainForm.TrainedContextOf(new List<string> { "--max-context", "524288", "--rope-scale", "4" }) == 131072);
            // 2026-12-16：这四条以前拿 target 那份真实模板当「训练长度」基准，模板一旦被调成 512K
            //（F://Strata 那份如今 --max-context=524288 且自带 fit_max_tokens:true），「物化到 512K」就不再是
            // 超训练长度、fit 也歪打正着被模板自带的 true 满足 —— 用例红绿被「用户机器上恰好是什么配置」
            // 绑架（BUG-052 同族，口径同 DEC-126 的「走真路径先喂样本」）。改成自建受控夹具：训练长度写死
            // 262144、无 fit 键、无 rope flags，无论真实模板被改成什么都不影响这几条判据。产品逻辑一字未改。
            var ropeRoot = MainForm.Scratch("rope-root");
            try
            {
                Directory.CreateDirectory(ropeRoot);
                File.WriteAllText(Path.Combine(ropeRoot, "strata-rope.json"),
                    "{\"args\":[\"--max-context\",\"262144\",\"--pack\",\"x\"],\"port\":8080}",
                    new UTF8Encoding(false));
                Settings RopeCase(string ctx)
                {
                    var rc = BaseCase();
                    rc.Root = ropeRoot; rc.Model = "rope"; rc.Context = ctx; rc.Vision = "none";
                    return rc;
                }
                var s512 = RopeCase("524288");
                if (Materialize(s512, out var n512, out var e512))
                {
                    var a512 = ArgList(n512);
                    Check("物化到 512K：--rope-scaling yarn 与 --rope-scale 2 自动出现在 args 里",
                        Value(a512, "--rope-scaling") == "yarn" && Value(a512, "--rope-scale") == "2"
                        && Value(a512, "--max-context") == "524288",
                        "--rope-scaling=" + (Value(a512, "--rope-scaling") ?? "无") + " --rope-scale=" + (Value(a512, "--rope-scale") ?? "无"));
                    var sBack = RopeCase("262144");
                    if (Materialize(sBack, out var nBack, out _))
                        Check("改回训练长度以内：那两枚自动摘掉（不许把上一次的 yarn 留在文件里）",
                            Value(ArgList(nBack), "--rope-scaling") is null && Value(ArgList(nBack), "--rope-scale") is null);
                    else Check("回落那一发物化成功", false);
                }
                else Check("512K 用例物化成功", false, e512);
                // DEC-098④ 续：同一个触发条件下顺带补 fit_max_tokens（夹具模板无此键 → 壳补 true）。
                var sFit = RopeCase("524288");
                if (Materialize(sFit, out var nFit, out _))
                    Check("超训练长度且模板没写过 fit_max_tokens → 物化出来是 true（客户端不该被 400 弹回来）",
                        nFit?["fit_max_tokens"]?.GetValue<bool>() == true,
                        (nFit?["fit_max_tokens"]?.ToJsonString() ?? "没有这一键"));
                else Check("fit_max_tokens 用例物化成功", false);
                var sFitBack = RopeCase("262144");
                if (Materialize(sFitBack, out var nFitBack, out _))
                    Check("回到训练长度以内：这一枚跟着消失（物化每次从模板全量重建，不许留上一次的 true）",
                        nFitBack?["fit_max_tokens"] is null,
                        nFitBack?["fit_max_tokens"]?.ToJsonString() ?? "没有这一键");
            }
            catch (Exception ex) { Check("rope/fit 的模板夹具建得出来", false, ex.Message); }
            {
                var fitRoot = MainForm.Scratch("fit-root");
                try
                {
                    Directory.CreateDirectory(fitRoot);
                    File.WriteAllText(Path.Combine(fitRoot, "strata-fitt.json"),
                        "{\"args\":[\"--max-context\",\"262144\",\"--pack\",\"x\"],\"fit_max_tokens\":false,\"port\":8080}",
                        new UTF8Encoding(false));
                    var sOwn = BaseCase();
                    sOwn.Root = fitRoot; sOwn.Model = "fitt"; sOwn.Context = "524288"; sOwn.Vision = "none";
                    if (Materialize(sOwn, out var nOwn, out var eOwn))
                        Check("模板里自己写了 fit_max_tokens:false → 壳不覆盖（想拒绝\"悄悄截短输出\"就有这个出口）",
                            nOwn?["fit_max_tokens"]?.GetValue<bool>() == false,
                            (nOwn?["fit_max_tokens"]?.ToJsonString() ?? "没有这一键") + "｜" + eOwn);
                    else Check("自带 false 那一发物化成功", false, eOwn);
                }
                catch (Exception ex) { Check("fit_max_tokens 的模板夹具建得出来", false, ex.Message); }
            }
            Check("视觉能力探测只读 Strata 那份几 KB 的 json（llama 的 GGUF / Ninfer 的 .ninfer 是几 GB 的二进制）",
                MainForm.ReadsModelConfigForVision(ModelEntry.BackendStrata)
                && !MainForm.ReadsModelConfigForVision(ModelEntry.BackendLlama)
                && !MainForm.ReadsModelConfigForVision(ModelEntry.BackendNinfer));

            // --- 用例 2：全量改一遍（含边界值） ---
            var s2 = new Settings
            {
                Root = root, Model = target.Tag, Port = "8123", Host = "0.0.0.0", ApiKey = "secret-key",
                Gpu = "0,2", LayerSplit = "16", Context = "262144", Kv = "q4_0", KvResident = true,
                Spec = "6", SpecMinP = "0.35", ExpertCache = "4096", Prefill = "2048",
                Vision = "none", VramReserveMib = "900",
                ArenaPinGib = "12", HeadLate = true, ExtraArgs = "--my-flag 7",
            };
            if (Materialize(s2, out var n2, out var e2))
            {
                var a2 = ArgList(n2);
                W("改后 args: " + string.Join(" ", a2));
                Check("改后：--max-context = 262144", Value(a2, "--max-context") == "262144");
                Check("改后：--kv = q4_0 且 --kv-resident = 32768", Value(a2, "--kv") == "q4_0" && Value(a2, "--kv-resident") == "32768");
                // DEC-242：qwen4 一族的 --spec / --spec-min-p 归引擎接管（引擎按 MTP 状态剥了重写），
                // 产物里原样保留**模板**那两个值；别族照旧 = 界面值。
                bool q4Target = MainForm.IsQwen4Model(target.Tag);
                Check("改后：--spec / --spec-min-p", q4Target
                    ? Value(a2, "--spec") == Value(baseArgs, "--spec") && Value(a2, "--spec-min-p") == Value(baseArgs, "--spec-min-p")
                    : Value(a2, "--spec") == "6" && Value(a2, "--spec-min-p") == "0.35",
                    "--spec=" + (Value(a2, "--spec") ?? "无") + " / --spec-min-p=" + (Value(a2, "--spec-min-p") ?? "无"));
                Check("改后：--expert-cache / --prefill", Value(a2, "--expert-cache") == "4096" && Value(a2, "--prefill") == "2048");
                Check("改后：视觉关闭时无 --vision、config 无 vision", !a2.Contains("--vision") && n2?["vision"] is null);
                Check("改后：附加参数原样追加在末尾", a2.Count >= 2 && a2[^2] == "--my-flag" && a2[^1] == "7");
                Check("改后：显卡 = 0,2 且 layer_split = 16", n2?["gpu"]?.GetValue<string>() == "0,2" && n2?["layer_split"]?.GetValue<string>() == "16");
                Check("改后：env 写入 arena pin 与 head late",
                    n2?["env"]?["STRATA_ARENA_PIN_GIB"]?.GetValue<string>() == "12" && n2?["env"]?["STRATA_HEAD_LATE"]?.GetValue<string>() == "1");
                Check("改后：端口 / host / api_key", n2?["port"]?.GetValue<int>() == 8123 && n2?["host"]?.GetValue<string>() == "0.0.0.0" && n2?["api_key"]?.GetValue<string>() == "secret-key");
            }
            else Check("改设置物化成功", false, e2);

            // --- 用例 3：单卡 + 留空 pin（原「低内存」用例；「低内存模式」已整链删除，DEC-075） ---
            var s3 = BaseCase();
            s3.Gpu = "0";
            s3.KvResident = false;
            if (Materialize(s3, out var n3, out var e3))
            {
                var a3 = ArgList(n3);
                Check("单卡：界面关 KV 驻留就真的不带 --kv-resident", !a3.Contains("--kv-resident"));
                Check("配置里若自带 --mmap-experts，原样透传（壳不再删也不再补，DEC-075）",
                    !baseArgs.Contains("--mmap-experts") || a3.Contains("--mmap-experts"));
                Check("留空：arena pin 沿用配置里的值（不删）",
                    (n3?["env"]?["STRATA_ARENA_PIN_GIB"]?.GetValue<string>() ?? "") == baseEnvPin, "配置 pin='" + baseEnvPin + "'");
                Check("留空且配置无 pin：env 里没有壳添的 STRATA_ARENA_PIN_GIB（模板本来无 env 时也不产生 env 节点）",
                    baseEnvPin.Length > 0
                    || (n3?["env"]?["STRATA_ARENA_PIN_GIB"] is null && (baseHasEnv || n3?["env"] is null)));
                Check("head late 关：env 里没有 STRATA_HEAD_LATE", n3?["env"]?["STRATA_HEAD_LATE"] is null);
                Check("单卡：gpu = 0 且无 layer_split", n3?["gpu"]?.GetValue<int>() == 0 && n3?["layer_split"] is null);
            }
            else Check("单卡用例物化成功", false, e3);

            var s4 = BaseCase();
            s4.Gpu = "";
            if (Materialize(s4, out var n4, out var e4))
                Check("留空显卡：config 里没有 gpu / layer_split", n4?["gpu"] is null && n4?["layer_split"] is null);
            else Check("留空显卡用例物化成功", false, e4);

            // --- 用例 4f：gpu 的三档形状「读侧 ↔ 写侧」互逆（收掉 DEC-138 那条「多卡 gpu 形状缺样本」）---
            // 写侧（`MainForm.RunConfig.cs` 那三条）产三档：留空 = 删键 / 单卡 = JSON 整数 / 多卡 = 逗号串；
            // 读侧（`ReadKnobsFromFile`）以前只有整数那档有样本，另两档一路落在 `JsonNode.ToString()` 上、从没验过。
            // 界面上那一格吃的是「0」「0,2」这种写法，所以三档都得读回它，不许带 JSON 标点（带引号的串会被下一次「保存」原样写进产物）。
            foreach (var (gpuJson, want, label) in new[]
            {
                ("0", "0", "整数（写侧单卡那档）"),
                ("\"0,2\"", "0,2", "逗号串（写侧多卡那档）"),
                ("[0,2]", "0,2", "数组（SETUP / 手改的形状）"),
            })
            {
                var gpuPath = Path.Combine(runTmp, "gpu-shape.json");
                File.WriteAllText(gpuPath, "{\"gpu\":" + gpuJson + "}", new UTF8Encoding(false));
                var sg = new Settings { Root = root, Model = target.Tag };
                bool gpuRead = MainForm.ReadKnobsFromFile(gpuPath, sg);
                Check("gpu 形状「" + label + "」读回界面那种写法", gpuRead && sg.Gpu == want,
                    (gpuRead ? "读出『" + sg.Gpu + "』" : "整份没读进") + "，需『" + want + "』");
            }

            // --- 用例 4：非法输入必须被挡住 ---
            Check("非法端口被拒", Rejects(new Settings { Root = root, Model = target.Tag, Port = "abc", Vision = "none" }, "端口"));
            Check("非法上下文被拒", Rejects(new Settings { Root = root, Model = target.Tag, Context = "1" }, "上下文"));
            Check("非法显卡被拒", Rejects(new Settings { Root = root, Model = target.Tag, Gpu = "x" }, "显卡"));
            Check("非法 spec-min-p 被拒", Rejects(new Settings { Root = root, Model = target.Tag, SpecMinP = "2" }, "spec-min-p"));
            Check("非法端口越界被拒", Rejects(new Settings { Root = root, Model = target.Tag, Port = "70000" }, "端口"));
            Check("模型不存在被拒", Rejects(new Settings { Root = root, Model = "no-such-model" }, "找不到"));
            Check("非法思考深度被拒", Rejects(new Settings { Root = root, Model = target.Tag, ReasoningEffort = "ultra" }, "思考"));
            if (!baseHasVision)
                Check("模型无视觉块时开启视觉被拒", Rejects(new Settings { Root = root, Model = target.Tag, Vision = "gpu" }, "视觉"));

            // --- 用例 4c：思考档位的共享文件 merge 语义（2026-10-04；写临时文件，不碰真实运行目录） ---
            {
                var md = MainForm.Scratch("selftest-shared-" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(md);
                var sp = Path.Combine(md, "x.shared-settings.json");
                try
                {
                    MainForm.MergeSharedReasoningEffort(sp, "low");
                    Check("共享文件：不存在就新建、键名写对（服务端读的就是 reasoning_effort）",
                        File.ReadAllText(sp).Contains("\"reasoning_effort\": \"low\""));
                    File.WriteAllText(sp, "{\"temperature\": 0.7, \"reasoning_effort\": \"high\"}");
                    MainForm.MergeSharedReasoningEffort(sp, "medium");
                    var t2 = File.ReadAllText(sp);
                    Check("共享文件：覆盖旧档位、别的键（temperature）原样保留",
                        t2.Contains("\"reasoning_effort\": \"medium\"") && t2.Contains("\"temperature\": 0.7") && !t2.Contains("high"));
                    File.WriteAllText(sp, "{ 这不是 JSON");
                    MainForm.MergeSharedReasoningEffort(sp, "high");
                    Check("共享文件：坏 JSON 按空重来（服务端对它的态度也是「读不了就当没有」）",
                        File.ReadAllText(sp).Contains("\"reasoning_effort\": \"high\""));
                }
                finally { try { Directory.Delete(md, true); } catch { /* 临时目录清理失败不影响结论 */ } }
            }

            // --- 用例 4d：思考档位怎么落进运行目录（物化）：填了 = 写；留空 = 一个字不碰（2026-10-04） ---
            {
                var md = MainForm.Scratch("selftest-effort-" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(md);
                const string etag = "fixture-effort";
                File.WriteAllText(Path.Combine(md, "strata-" + etag + ".json"),
                    "{\"model_name\":\"m\",\"args\":[\"--max-context\",\"131072\"]}");
                var effS = new Settings { Root = md, Model = etag, Port = "8080", Context = "131072", ReasoningEffort = "low", Vision = "none" };
                if (Materialize(effS, out _, out var effErr))
                {
                    var sp = MainForm.SharedSettingsPath(etag);
                    try
                    {
                        Check("物化：填了档位就写进 <tag>.shared-settings.json",
                            File.Exists(sp) && File.ReadAllText(sp).Contains("\"reasoning_effort\": \"low\""), sp);
                        File.WriteAllText(sp, "{\"reasoning_effort\": \"high\", \"temperature\": 0.7}");
                        var keep = File.ReadAllText(sp);
                        var effS2 = effS.Clone();
                        effS2.ReasoningEffort = "";
                        Materialize(effS2, out _, out _);
                        Check("物化：档位留空 = 一个字都不碰（聊天页里设的原样留着）",
                            File.ReadAllText(sp) == keep);
                    }
                    finally
                    {
                        try { File.Delete(sp); } catch { /* 清不掉不影响结论 */ }
                        try { File.Delete(MainForm.EffectiveConfigPath(etag)); } catch { }
                    }
                }
                else Check("思考深度物化用例跑通", false, effErr);
                try { Directory.Delete(md, true); } catch { }
            }

            // --- 用例 4e：两个系统选择器的定位方式（2026-10-04）：目录走 InitialDirectory；
            // 文件夹选择器不碰 SelectedPath、文件选择器「文件名:」框只放叶子名——两处都会把长路径挤成截断的尾巴 ---
            // 用户截图：底栏「文件夹:」框里只剩名字尾巴（"win-cuda-13.4-x64"）——.NET 对 SelectedPath 会把
            // 叶子名预填进那个框（SetFileName(叶子名)），光标停在尾部；InitialDirectory 只导航不开预填。
            {
                var exeDir = Path.GetFullPath(AppContext.BaseDirectory);
                using var fd = new FolderBrowserDialog();
                SettingsForm.SeedFolderDialog(fd, exeDir);
                Check("选择器定位：存在的目录走 InitialDirectory、SelectedPath 保持空（底栏不预填名字）",
                    fd.InitialDirectory.TrimEnd('\\').Equals(exeDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                    && fd.SelectedPath.Length == 0, $"init='{fd.InitialDirectory}' sel='{fd.SelectedPath}'");
                using var fd2 = new FolderBrowserDialog();
                SettingsForm.SeedFolderDialog(fd2, Path.Combine(exeDir, "definitely-not-there-" + Guid.NewGuid().ToString("N")));
                Check("选择器定位：目录不存在 = 什么都不设（让它从默认位置开）",
                    fd2.InitialDirectory.Length == 0 && fd2.SelectedPath.Length == 0,
                    $"init='{fd2.InitialDirectory}'");
                // 2026-10-04 用户补充：ini 文件那份（「选文件」）同一条根因——FileName 原样交给 IFileDialog，
                // 全路径挤在「文件名:」框里被截断。口径：目录走 InitialDirectory、框里只放文件名。
                var pickFile = MainForm.Scratch("selftest-pick.ini");
                File.WriteAllText(pickFile, "");
                try
                {
                    using var od1 = new OpenFileDialog();
                    SettingsForm.SeedFileDialog(od1, pickFile);
                    Check("文件选择器定位：目录走 InitialDirectory、框里只放文件名（不是整条路径）",
                        od1.InitialDirectory.TrimEnd('\\').Equals(MainForm.TempDir().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                        && od1.FileName == "selftest-pick.ini",
                        $"init='{od1.InitialDirectory}' name='{od1.FileName}'");
                }
                finally { try { File.Delete(pickFile); } catch { /* 清不掉不影响结论 */ } }
                using var od2 = new OpenFileDialog();
                SettingsForm.SeedFileDialog(od2, Path.Combine(exeDir, "no-such-file-" + Guid.NewGuid().ToString("N") + ".ini"));
                Check("文件选择器定位：文件不在 = 只定位到目录、框不预填",
                    od2.InitialDirectory.TrimEnd('\\').Equals(exeDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                    && od2.FileName.Length == 0, $"init='{od2.InitialDirectory}' name='{od2.FileName}'");
            }

            // --- 用例 4b：就绪行识别（对着 serve/server.py 真实打印的格式） ---
            Check("识别真实就绪行",
                MainForm.TryParseReady("ready: http://127.0.0.1:8080/v1  (OpenAI: /v1/chat/completions, Anthropic: /v1/messages, context 131072 tokens, images on)", out var readyUrl)
                && readyUrl == "http://127.0.0.1:8080/v1", readyUrl);
            Check("识别局域网启动时的就绪行",
                MainForm.TryParseReady("ready: http://127.0.0.1:8123/v1  (OpenAI: /v1/chat/completions)", out var readyUrl2) && readyUrl2 == "http://127.0.0.1:8123/v1");
            Check("不把普通行误判成就绪",
                !MainForm.TryParseReady("[strata] almost ready ...", out _)
                && !MainForm.TryParseReady("loading the model (the first start takes a minute or two) ...", out _)
                && !MainForm.TryParseReady("", out _));

            ExtraOverlayChecks();
            Qwen4LoopChecks();
            Qwen4LoopSaveChecks();
            Qwen4MtpSpecChecks();
    }

    /// <summary>DEC-236：Qwen4 Loop（2 steps）三态 —— 只认 qwen4 两件、默认跟随模板、on/off 只改产物不碰家底。
    /// 全部喂样本、只碰 data\tmp 的临时文件，不读写他的真配置。</summary>
    internal static void Qwen4LoopChecks()
    {
        // 1. tag 判定：qwen4 一族的每一档都出面，裸 tag 与别族一律不出面；大小写不敏感。
        Check("DEC-236① Loop 开关按 qwen4 一族出面（裸 tag 与别族不出面，大小写不敏感）",
            MainForm.IsQwen4LoopModel("qwen4-35b-a3b-balanced")
            && MainForm.IsQwen4LoopModel("QWEN4-35B-A3B-UD-Q4_K_XL")
            && MainForm.IsQwen4LoopModel("qwen4-35b-a3b-gsq-rco-iq3_xxs")
            && !MainForm.IsQwen4LoopModel("iq3_s")
            && !MainForm.IsQwen4LoopModel("swift-iq3_xxs")
            && !MainForm.IsQwen4LoopModel("qwen4-35b-a3b"));

        // 2. 三态映射 + 亮灭：显式 on/off 照值，空档读模板。
        Check("DEC-236② 开关两态 → 配置三态（拨一次就明确覆盖，不留含糊）",
            MainForm.Qwen4LoopModeFromSwitch(true) == "on" && MainForm.Qwen4LoopModeFromSwitch(false) == "off");

        var md = MainForm.Scratch("selftest-qwen4-loop-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(md);
        Directory.CreateDirectory(Path.Combine(md, "Strata-data")); // FindDataDir 要有落点，⑥ 才能推出 Loop 路径
        const string tag = "qwen4-35b-a3b-balanced";
        const string loopPath = "D:\\Strata-data\\models\\qwen4-35b-a3b\\Qwen4-35B-A3B-Loop.safetensors";
        // 模板：有 qwen4_loop 键（= 他实测加过键的那份形状），另一份没有 —— 两种都测。
        var tplWith = "{\"model_name\":\"q4\",\"qwen4_loop\":" + System.Text.Json.JsonSerializer.Serialize(loopPath)
            + ",\"args\":[\"--model\",\"m.strata\",\"--ple-gguf\",\"p.gguf\",\"--max-context\",\"262144\",\"--spec\",\"4\"]}";
        var tplWithout = "{\"model_name\":\"q4\",\"args\":[\"--model\",\"m.strata\",\"--ple-gguf\",\"p.gguf\",\"--max-context\",\"262144\",\"--spec\",\"4\"]}";
        File.WriteAllText(Path.Combine(md, "strata-" + tag + ".json"), tplWith);
        File.WriteAllText(Path.Combine(md, "strata-qwen4-35b-a3b-ud-q4_k_xl.json"), tplWithout);
        // 别族样本（DEC-237⑥：两族值域不串）
        File.WriteAllText(Path.Combine(md, "strata-q4-effort-other.json"), tplWithout);
        Settings Sample(string m, string model = tag) => new()
        {
            Root = md, Model = model, Port = "8080", Host = "127.0.0.1", Context = "262144",
            Spec = "4", SpecMinP = "0.5", ExpertCache = "auto", Prefill = "auto",
            Vision = "none", VramReserveMib = "700", Qwen4Loop = m,
        };
        bool Effective(Settings s, out JsonObject? node)
        {
            node = null;
            if (!MainForm.BuildEffectiveConfig(s, out var eff, out _)) return false;
            node = JsonNode.Parse(File.ReadAllText(eff)) as JsonObject;
            return node is not null;
        }
        try
        {
            Check("DEC-236③ 空档跟随模板：模板有 qwen4_loop → 开关亮、产物带着键（壳不夺权）",
                MainForm.Qwen4LoopCheckedFor(Sample("")) && Effective(Sample(""), out var follow)
                && follow!["qwen4_loop"]?.GetValue<string>() == loopPath);
            Check("DEC-236④ 空档跟随模板：模板没键 → 开关灭、产物也不写（不凭空给别族加 Loop）",
                !MainForm.Qwen4LoopCheckedFor(Sample("", "qwen4-35b-a3b-ud-q4_k_xl"))
                && Effective(Sample("", "qwen4-35b-a3b-ud-q4_k_xl"), out var noKey)
                && noKey!["qwen4_loop"] is null);
            Check("DEC-236⑤ 显式 off：即使模板有键也从产物删掉（模板那份一字没动）",
                !MainForm.Qwen4LoopCheckedFor(Sample("off")) && Effective(Sample("off"), out var off)
                && off!["qwen4_loop"] is null
                && File.ReadAllText(Path.Combine(md, "strata-" + tag + ".json")).Contains("qwen4_loop"));
            Check("DEC-236⑥ 显式 on：模板没键也补上（按 SETUP 标准落点推路径）",
                MainForm.Qwen4LoopCheckedFor(Sample("on", "qwen4-35b-a3b-ud-q4_k_xl"))
                && Effective(Sample("on", "qwen4-35b-a3b-ud-q4_k_xl"), out var on)
                && (on!["qwen4_loop"]?.GetValue<string>() ?? "").Contains("Qwen4-35B-A3B-Loop.safetensors"));
            Check("DEC-236⑦ 别族（iq3_s）即使三态写 on 也不碰 Loop（开关不出面、物化不加键）",
                !MainForm.IsQwen4LoopModel("iq3_s") && MainForm.Qwen4LoopPathInTemplate(Sample("on", "iq3_s")).Length == 0);
            Check("DEC-236⑧ 三态大小写/空格容错：On / OFF 照认",
                MainForm.Qwen4LoopCheckedFor(Sample(" On "))
                && !MainForm.Qwen4LoopCheckedFor(Sample("OFF")));

            // --- DEC-237：qwen4 思考档位走顶层 effort，别族照旧 reasoning_effort ---
            Check("DEC-237① qwen4 两件认 effort 四档（off/low/high/xhigh），别族认 reasoning_effort 四档",
                MainForm.IsQwen4Model("qwen4-35b-a3b-balanced") && MainForm.IsQwen4Model("QWEN4-35B-A3B-UD-Q4_K_XL")
                && !MainForm.IsQwen4Model("iq3_s"));
            Settings Q4Eff(string level) => new()
            {
                Root = md, Model = tag, Port = "8080", Host = "127.0.0.1", Context = "262144",
                Spec = "4", SpecMinP = "0.5", ExpertCache = "auto", Prefill = "auto",
                Vision = "none", VramReserveMib = "700", ReasoningEffort = level,
            };
            Check("DEC-237② qwen4 填档：产物顶层 effort = 选定值，且不写 reasoning_effort（写了会压掉 effort）",
                Effective(Q4Eff("xhigh"), out var q4High)
                && q4High!["effort"]?.GetValue<string>() == "xhigh"
                && q4High["reasoning_effort"] is null
                && !(File.Exists(Path.Combine(MainForm.RunProductDir(), tag + ".shared-settings.json"))
                     && File.ReadAllText(Path.Combine(MainForm.RunProductDir(), tag + ".shared-settings.json")).Contains("\"reasoning_effort\": \"xhigh\"")));
            Check("DEC-237③ qwen4 填 Off：产物 effort = off（引擎翻 enable_thinking=false）",
                Effective(Q4Eff("off"), out var q4Off) && q4Off!["effort"]?.GetValue<string>() == "off");
            Check("DEC-237④ qwen4 留空：跟随模板（模板 effort=high 原样在产物里，不写 shared）",
                Effective(Q4Eff(""), out var q4Blank)
                && (q4Blank!["effort"] is null || q4Blank["effort"]!.GetValue<string>() == "high"));
            Check("DEC-237⑤ qwen4 拒收 medium（那是别族的词，qwen4 不认）",
                !MainForm.BuildEffectiveConfig(Q4Eff("medium"), out _, out var q4Err)
                && q4Err.Contains("思考"));
            // 别族若选 qwen4 的词也应被拒（用样本 tag，模板已有，改 ReasoningEffort=off）
            Check("DEC-237⑥ 别族拒收 off / xhigh（两族值域不串）",
                !MainForm.BuildEffectiveConfig(new Settings
                {
                    Root = md, Model = "q4-effort-other", Port = "8080", Host = "127.0.0.1", Context = "131072",
                    Spec = "4", SpecMinP = "0.5", ExpertCache = "auto", Prefill = "auto",
                    Vision = "none", VramReserveMib = "700", ReasoningEffort = "xhigh",
                }, out _, out var otherErr) && otherErr.Contains("思考"));
        }
        finally
        {
            try { File.Delete(MainForm.EffectiveConfigPath(tag)); } catch { }
            try { File.Delete(MainForm.EffectiveConfigPath("qwen4-35b-a3b-ud-q4_k_xl")); } catch { }
            try { Directory.Delete(md, true); } catch { }
        }
    }

    /// <summary>DEC-238：Loop（2 步）开关并进参数表之后的手感 —— 拨了才亮「保存」、没点保存不许被顺手落盘。
    /// 自己搭一只窗体 + 一份 data\tmp 里的临时 ini / 家底（口径同判据 14c），不读也不写他的真配置。</summary>
    internal static void Qwen4LoopSaveChecks()
    {
        var md = MainForm.Scratch("selftest-qwen4-save-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(md);
        const string tag = "qwen4-35b-a3b-ud-q4_k_xl";
        var iniBak = MainForm.ConfigPathForTest;
        var runBak = MainForm.RunConfigDirOverrideForTest;
        var scratchIni = Path.Combine(md, "MultiLauncher.ini");
        MainForm? f = null;
        var rootBak = "";
        try
        {
            // 家底只放一件 qwen4，模板不带 qwen4_loop 键（= 三态"空档"那一侧的起点）
            File.WriteAllText(Path.Combine(md, "strata-" + tag + ".json"),
                "{\"model_name\":\"" + tag + "\",\"args\":[]}");
            // 自己的 ini 只留 Root：Qwen4Loop 一行都没有 = 跟随模板（不依赖他机器上那份 ini 此刻是什么值）
            File.WriteAllText(scratchIni, "[Current]\nRoot=" + md + "\n");
            MainForm.UseTempConfigForTest(scratchIni);
            // 模型参数那一份（strata_models.ini）与它的备份也另给一窝：这一组要真的点两次「保存」，
            // 落在共用那窝里会多出备份、把后面 A 组「写前备份」的判据顶红（备份名同秒加 -2/-3 后缀）。
            var myRun = Path.Combine(md, "run");
            Directory.CreateDirectory(myRun);
            MainForm.UseTempRunConfigDirForTest(myRun);
            f = new MainForm();
            f.CreateControl();
            rootBak = f.GetRootForTest();
            f.SetRootForTest(md);
            f.RefreshModelsForTest(MainForm.StrataKey);
            f.SelectModelForTest(tag);

            Check("DEC-238 用例前提：选中 qwen4 那件、开关在空档（模板没键 → 灭）、三态值是空串",
                f.SelectedTagForTest == tag && !f.Qwen4LoopSwitchCheckedForTest
                && f.CollectedForTest().Qwen4Loop.Length == 0,
                $"选中={f.SelectedTagForTest} 开关亮={f.Qwen4LoopSwitchCheckedForTest} 收集=「{f.CollectedForTest().Qwen4Loop}」");

            // ① 没拨过：改别的格子 → 点「保存」，Qwen4Loop 不许被顺手钉成 on/off（DEC-236 的三态保住）
            var ctxBak = f.ContextBoxForTest;
            f.SetContextForTest(ctxBak == "131072" ? "147456" : "131072");
            bool litByOther = f.SaveButtonEnabledForTest;
            bool savedOther = f.SaveParameterEditsForTest();
            var afterOther = f.CurrentValueInIniForTest("Qwen4Loop");
            Check("DEC-238① 没拨过 Loop：改别的格子点「保存」不会把空串钉成 on/off（三态原样留着）",
                litByOther && savedOther && afterOther.Length == 0,
                $"按钮亮={litByOther} 保存={savedOther} 文件里=「{afterOther}」");

            // ② 拨一下：按钮立刻亮、脏判定认这一格、收集到 on（= 明确覆盖）
            f.SetQwen4LoopForTest(true);
            Check("DEC-238② 拨了 Loop：按钮立刻亮、脏判定认这一格（拨一次 = 明确覆盖 on）",
                f.PendingParamEditsForTest && f.SaveButtonEnabledForTest && f.CollectedForTest().Qwen4Loop == "on",
                $"待保存={f.PendingParamEditsForTest} 按钮亮={f.SaveButtonEnabledForTest} 收集=「{f.CollectedForTest().Qwen4Loop}」");

            // ③ 拨了没点保存：切一次页把界面值收进内存（真实路径），再走一次非提交式落盘（关窗到托盘 / 设置页保存都走这条）
            //    → 文件里必须还是空（冻结表把它按回上次提交值）。这一条才是"拨完不会自己存住"的判据。
            f.SetModuleEnabledForTest(MainForm.LlamaKey, true);       // 只改内存；切页要求那一页启用
            f.SwitchModuleRealForTest(MainForm.LlamaKey);
            bool memHasOn = f.CollectedForTest().Qwen4Loop == "on";
            f.SwitchModuleRealForTest(MainForm.StrataKey);
            f.SaveWithoutCommitForTest();
            var afterNonCommit = f.CurrentValueInIniForTest("Qwen4Loop");
            Check("DEC-238③ 拨了没点保存：切页收进内存后走非提交式落盘，文件里仍是空（冻结表按回上次提交值）",
                memHasOn && afterNonCommit.Length == 0, $"内存里有 on={memHasOn} 文件里=「{afterNonCommit}」");

            // ④ 点「保存」：on 才落进 [Current]，按钮回灰（与其它参数同一条路）
            bool savedLoop = f.SaveParameterEditsForTest();
            var afterSave = f.CurrentValueInIniForTest("Qwen4Loop");
            Check("DEC-238④ 点「保存」：on 才写进 [Current]，按钮回灰（拨动与其它参数同一条路）",
                savedLoop && afterSave == "on" && !f.SaveButtonEnabledForTest,
                $"保存={savedLoop} 文件里=「{afterSave}」按钮亮={f.SaveButtonEnabledForTest}");
        }
        finally
        {
            MainForm.UseTempConfigForTest(iniBak);
            MainForm.UseTempRunConfigDirForTest(runBak);
            if (f is not null && rootBak.Length > 0) f.SetRootForTest(rootBak);
            try { f?.Dispose(); } catch { /* 释放失败不影响结论 */ }
            try { Directory.Delete(md, true); } catch { /* 清不掉不影响结论 */ }
        }
    }

    /// <summary>DEC-242：qwen4 的「投机解码」格 = 草稿数（产物顶层的 `qwen4_mtp_spec`），并按 MTP 工不工作置灰。
    /// 全部喂样本 + `data\tmp` 里的临时家底 / ini；不读也不写他的真配置。别族那几条同样钉住 —— 那边行为一个字不许变。</summary>
    internal static void Qwen4MtpSpecChecks()
    {
        var md = MainForm.Scratch("selftest-qwen4-mtp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(md);
        const string tagMtp = "qwen4-35b-a3b-mtpfix";     // MTP 工作：模板没有 qwen4_loop、mtp_mode 不是 off
        const string tagLoop = "qwen4-35b-a3b-loopfix";   // Loop 开：模板带 qwen4_loop
        const string tagOff = "qwen4-35b-a3b-mtpofffix";  // 模板 qwen4_mtp_mode = off
        const string tagNoKey = "qwen4-35b-a3b-nokeyfix"; // 老配置兜底：模板没有 qwen4_mtp_spec
        const string tagFive = "qwen4-35b-a3b-fivefix";   // 模板自己写了 5（界面该显示 5）
        const string tagOther = "fixture-iq3_s";          // 别族样本
        // 模板一律带 --spec 2（GGUF 的"没有 MTP 时的下限"，SETUP 那份实测就是这个数）
        string Tpl(string extra) =>
            "{\"model_name\":\"m\"" + extra + ",\"args\":[\"--max-context\",\"131072\",\"--spec\",\"2\"]}";
        File.WriteAllText(Path.Combine(md, "strata-" + tagMtp + ".json"), Tpl(",\"qwen4_mtp_spec\":3"));
        File.WriteAllText(Path.Combine(md, "strata-" + tagLoop + ".json"),
            Tpl(",\"qwen4_mtp_spec\":3,\"qwen4_loop\":\"F:\\\\x\\\\Loop.safetensors\""));
        File.WriteAllText(Path.Combine(md, "strata-" + tagOff + ".json"), Tpl(",\"qwen4_mtp_spec\":3,\"qwen4_mtp_mode\":\"off\""));
        File.WriteAllText(Path.Combine(md, "strata-" + tagNoKey + ".json"), Tpl(""));
        File.WriteAllText(Path.Combine(md, "strata-" + tagFive + ".json"), Tpl(",\"qwen4_mtp_spec\":5"));
        File.WriteAllText(Path.Combine(md, "strata-" + tagOther + ".json"),
            "{\"model_name\":\"m\",\"args\":[\"--max-context\",\"131072\",\"--spec\",\"4\"]}");
        Settings Sample(string model, string own, string spec = "4") => new()
        {
            Root = md, Model = model, Port = "8080", Host = "127.0.0.1", Context = "131072",
            Spec = spec, SpecMinP = "0.5", ExpertCache = "auto", Prefill = "auto",
            Vision = "none", VramReserveMib = "700", Qwen4MtpSpec = own,
        };
        bool Effective(Settings s, out JsonObject? node)
        {
            node = null;
            if (!MainForm.BuildEffectiveConfig(s, out var eff, out _)) return false;
            node = JsonNode.Parse(File.ReadAllText(eff)) as JsonObject;
            return node is not null;
        }
        string SpecOf(JsonObject? o) => o?["qwen4_mtp_spec"]?.ToJsonString() ?? "无";
        try
        {
            // ① 显示值：ini 填过 → 用它；没填 → 模板的；模板也没有 → 3（只作兜底，不等于落盘）
            Check("DEC-242① 这一格的显示值：ini 填过的优先、没填读模板的 qwen4_mtp_spec、模板也没有就 3",
                MainForm.Qwen4MtpSpecFor(Sample(tagMtp, "")) == "3"
                && MainForm.Qwen4MtpSpecFor(Sample(tagMtp, "4")) == "4"
                && MainForm.Qwen4MtpSpecFor(Sample(tagFive, "")) == "5"
                && MainForm.Qwen4MtpSpecFor(Sample(tagNoKey, "")) == "3",
                $"mtp='{MainForm.Qwen4MtpSpecFor(Sample(tagMtp, ""))}' 填4='{MainForm.Qwen4MtpSpecFor(Sample(tagMtp, "4"))}'"
                + $" five='{MainForm.Qwen4MtpSpecFor(Sample(tagFive, ""))}' nokey='{MainForm.Qwen4MtpSpecFor(Sample(tagNoKey, ""))}'");

            // ② 平面谓词穷举：Loop 开 / mtp_mode=off / 别族 三种"不生效"，只有第四种生效
            Check("DEC-242② MTP 工不工作 = qwen4 且 Loop 没开 且 模板 mtp_mode 不是 off（别族一律不适用）",
                MainForm.Qwen4MtpWorks(Sample(tagMtp, "5"))
                && !MainForm.Qwen4MtpWorks(Sample(tagLoop, "5"))
                && !MainForm.Qwen4MtpWorks(Sample(tagOff, "5"))
                && !MainForm.Qwen4MtpWorks(Sample(tagOther, "5", "4")));

            // ③ MTP 工作 + 界面填 5 → 产物 qwen4_mtp_spec = 5，且 args 的 --spec 仍是模板原值 2
            Check("DEC-242③ qwen4 + MTP 工作：填 5 → 产物 qwen4_mtp_spec = 5，args 里的 --spec 仍等于模板原值（2）",
                Effective(Sample(tagMtp, "5", "9"), out var mtpOn)
                && mtpOn!["qwen4_mtp_spec"]?.GetValue<int>() == 5
                && Value(ArgList(mtpOn), "--spec") == "2",    // 界面上 Spec=9 不许影响 args
                "qwen4_mtp_spec=" + SpecOf(mtpOn) + " --spec=" + (Value(ArgList(mtpOn), "--spec") ?? "无"));

            // ④ 没改过（空串）→ 一个字不动，模板的 3 原样在产物里
            Check("DEC-242④ qwen4 + MTP 工作但这一格没改过（空串）：产物保持模板的 3（兜底值不落盘）",
                Effective(Sample(tagMtp, ""), out var untouched) && untouched!["qwen4_mtp_spec"]?.GetValue<int>() == 3,
                "qwen4_mtp_spec=" + SpecOf(untouched));

            // ⑤ Loop 开（MTP 不工作）：填 5 也不写，模板的 3 原样留着；--spec 仍 2
            Check("DEC-242⑤ qwen4 + Loop 开：填 5 也不写（产物 qwen4_mtp_spec 与模板一致）、--spec 仍 2",
                Effective(Sample(tagLoop, "5"), out var loopOn)
                && loopOn!["qwen4_mtp_spec"]?.GetValue<int>() == 3
                && Value(ArgList(loopOn), "--spec") == "2"
                && loopOn["qwen4_loop"] is not null,
                "qwen4_mtp_spec=" + SpecOf(loopOn) + " --spec=" + (Value(ArgList(loopOn), "--spec") ?? "无"));

            // ⑥ 模板 mtp_mode=off（MTP 不工作）：填 5 同样不写
            Check("DEC-242⑥ qwen4 + 模板 qwen4_mtp_mode=off：填 5 也不写（产物仍是模板的 3）",
                Effective(Sample(tagOff, "5"), out var mtpOff) && mtpOff!["qwen4_mtp_spec"]?.GetValue<int>() == 3,
                "qwen4_mtp_spec=" + SpecOf(mtpOff));

            // ⑦ 别族：界面的 Spec 6 → 产物 --spec = 6；这一格填了 5 也不算数（产物里没有 qwen4_mtp_spec）
            Check("DEC-242⑦ 别族（非 qwen4）：填 6 → 产物 args 的 --spec = 6，且产物里没有 qwen4_mtp_spec",
                Effective(Sample(tagOther, "5", "6"), out var other)
                && Value(ArgList(other), "--spec") == "6" && other!["qwen4_mtp_spec"] is null,
                "qwen4_mtp_spec=" + SpecOf(other) + " --spec=" + (Value(ArgList(other), "--spec") ?? "无"));

            // ⑧ 校验：qwen4 的草稿数必须是 >= 2 的整数（填 1 / 非数字都拒，话里点明"至少 2、默认 3"）
            Check("DEC-242⑧ qwen4 的草稿数不是 >= 2 的整数就拒收（错误里点明「至少 2（默认 3）」）",
                Rejects(Sample(tagMtp, "1"), "草稿数") && Rejects(Sample(tagMtp, "abc"), "草稿数"),
                "填 1=" + (MainForm.BuildEffectiveConfig(Sample(tagMtp, "1"), out _, out var e1) ? "放过了" : e1)
                + "｜填 abc=" + (MainForm.BuildEffectiveConfig(Sample(tagMtp, "abc"), out _, out var e2) ? "放过了" : e2));
        }
        finally
        {
            foreach (var t in new[] { tagMtp, tagLoop, tagOff, tagNoKey, tagFive, tagOther })
            { try { File.Delete(MainForm.EffectiveConfigPath(t)); } catch { } }
            try { Directory.Delete(md, true); } catch { /* 清不掉不影响结论 */ }
        }

        // ---- 界面那一头：显示值 / 置灰 / 提示 / 人改过才收 ----
        var ui = MainForm.Scratch("selftest-qwen4-mtp-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ui);
        var iniBak = MainForm.ConfigPathForTest;
        var runBak = MainForm.RunConfigDirOverrideForTest;
        var scratchIni = Path.Combine(ui, "MultiLauncher.ini");
        MainForm? f = null;
        var rootBak = "";
        try
        {
            File.WriteAllText(Path.Combine(ui, "strata-" + tagMtp + ".json"), Tpl(",\"qwen4_mtp_spec\":3"));
            File.WriteAllText(Path.Combine(ui, "strata-" + tagOff + ".json"), Tpl(",\"qwen4_mtp_spec\":3,\"qwen4_mtp_mode\":\"off\""));
            File.WriteAllText(Path.Combine(ui, "strata-" + tagNoKey + ".json"), Tpl(""));
            File.WriteAllText(Path.Combine(ui, "strata-" + tagOther + ".json"),
                "{\"model_name\":\"m\",\"args\":[\"--max-context\",\"131072\",\"--spec\",\"4\"]}");
            File.WriteAllText(scratchIni, "[Current]\nRoot=" + ui + "\n");
            MainForm.UseTempConfigForTest(scratchIni);
            var myRun = Path.Combine(ui, "run");
            Directory.CreateDirectory(myRun);
            MainForm.UseTempRunConfigDirForTest(myRun);
            f = new MainForm();
            f.CreateControl();
            rootBak = f.GetRootForTest();
            f.SetRootForTest(ui);
            f.RefreshModelsForTest(MainForm.StrataKey);

            // ⑨ 切到 qwen4（MTP 工作）：格子显示 3、可编辑、提示是原文案
            f.SelectModelForTest(tagMtp);
            Check("DEC-242⑨ 切到 qwen4（MTP 工作）：这一格显示模板的 3、可编辑、提示是原文案",
                f.SelectedTagForTest == tagMtp && f.SpecBoxForTest == "3"
                && f.SpecBoxEnabledForTest && f.SpecTipForTest == MainForm.SpecTip,
                $"选中={f.SelectedTagForTest} 格子=「{f.SpecBoxForTest}」可编辑={f.SpecBoxEnabledForTest} 提示=「{f.SpecTipForTest}」");

            // ⑩ 拨开 Loop → 变灰 + 换提示；拨回 → 恢复可编辑 + 原文案
            f.SetQwen4LoopForTest(true);
            bool greyOn = !f.SpecBoxEnabledForTest && f.SpecTipForTest == MainForm.SpecGreyTip;
            f.SetQwen4LoopForTest(false);
            bool greyOff = f.SpecBoxEnabledForTest && f.SpecTipForTest == MainForm.SpecTip;
            Check("DEC-242⑩ Loop 开着 → 这一格置灰且提示换成「Loop 开着时 MTP 不工作」；拨回 → 恢复可编辑与原文案",
                greyOn && greyOff, $"开着={greyOn} 拨回={greyOff} 提示=「{f.SpecTipForTest}」");

            // ⑪ 界面填 5 → 收集到 Qwen4MtpSpec（Spec 不被改写）→ 产物 qwen4_mtp_spec = 5
            var specBefore = f.CollectedForTest().Spec;
            f.SetSpecForTest("5");
            var collected = f.CollectedForTest();
            bool lit = f.SaveButtonEnabledForTest;
            bool built = MainForm.BuildEffectiveConfig(collected, out var effUi, out var errUi);
            var prodUi = built ? JsonNode.Parse(File.ReadAllText(effUi)) as JsonObject : null;
            Check("DEC-242⑪ 界面填 5 → 收进 Qwen4MtpSpec（args 用的 Spec 原样不动）、按钮亮、产物 qwen4_mtp_spec = 5",
                collected.Qwen4MtpSpec == "5" && collected.Spec == specBefore && lit
                && prodUi?["qwen4_mtp_spec"]?.GetValue<int>() == 5,
                $"收集={collected.Qwen4MtpSpec} 模板Spec='{specBefore}' 现在Spec='{collected.Spec}' 按钮亮={lit} 产物={SpecOf(prodUi)}｜{errUi}");

            // ⑫ 模板 mtp_mode=off 那一件：切过去同样置灰（不靠 Loop 开关也给灰）
            f.SelectModelForTest(tagOff);
            Check("DEC-242⑫ 切到模板 qwen4_mtp_mode=off 的那件：这一格同样置灰（草稿层根本不带）",
                f.SelectedTagForTest == tagOff && !f.SpecBoxEnabledForTest,
                $"选中={f.SelectedTagForTest} 可编辑={f.SpecBoxEnabledForTest}");
            // ⑬ 切到别族：这一格照旧可编辑、提示原文案、显示的是它自己的 --spec（4）—— 行为一个字不变
            f.SelectModelForTest(tagOther);
            Check("DEC-242⑬ 切到别族：这一格照旧可编辑、提示原文案、显示它自己的 --spec（4）",
                f.SelectedTagForTest == tagOther && f.SpecBoxEnabledForTest && f.SpecTipForTest == MainForm.SpecTip
                && f.SpecBoxForTest == "4",
                $"选中={f.SelectedTagForTest} 格子=「{f.SpecBoxForTest}」可编辑={f.SpecBoxEnabledForTest} 提示=「{f.SpecTipForTest}」");
        }
        finally
        {
            MainForm.UseTempConfigForTest(iniBak);
            MainForm.UseTempRunConfigDirForTest(runBak);
            if (f is not null && rootBak.Length > 0) f.SetRootForTest(rootBak);
            try { f?.Dispose(); } catch { /* 释放失败不影响结论 */ }
            foreach (var t in new[] { tagMtp, tagOff, tagNoKey, tagOther })
            { try { File.Delete(MainForm.EffectiveConfigPath(t)); } catch { } }
            try { Directory.Delete(ui, true); } catch { /* 清不掉不影响结论 */ }
        }
    }
    /// 全部喂样本、只碰 data\tmp 里的临时文件，不读也不写任何一份真配置。</summary>
    internal static void ExtraOverlayChecks()
    {
        const string ov = "fixture.extra.json";
        // 模板样本：一个普通带值 flag、两个壳接管的 flag、一个无值 flag
        var tpl = new List<string> { "--pack", "m.gguf", "--max-context", "131072", "--spec", "4", "--mmap-experts" };

        // --- 判据 1：新 flag 追加、同名 flag 原位替换、裸值追加并告警 ---
        {
            // 2026-10-24 甲：模板里没有这个 flag → 追加**并出声**（拼错时这是唯一的信号；不是白名单，只提示）
            var w = new List<string>();
            var m = MainForm.MergeExtraArgs(tpl, new List<string> { "--fake-flag", "1" }, ov, w, out var ignored);
            Check("C 判据1a 合并：模板里没有的 flag 追加到末尾（值成对跟过来）+ 一条提示点名「模板里没有这一项」",
                m.Count == tpl.Count + 2 && m[^2] == "--fake-flag" && m[^1] == "1" && ignored == 0
                && w.Count == 1 && w[0].Contains("--fake-flag") && w[0].Contains("模板里没有"),
                string.Join(" ", m) + "｜告警 " + w.Count + " 条：" + string.Join(" / ", w));
        }
        {
            // 2026-10-24 覆盖出声：同名换了个值 → 原位替换 + 点名「模板原来是 X、现在按 Y 走」
            var w = new List<string>();
            var m = MainForm.MergeExtraArgs(tpl, new List<string> { "--pack", "other.gguf" }, ov, w, out _);
            Check("C 判据1b 合并：同名 flag 原位替换（位置不动、整份只出现一次），值真变了就出声点出原值与新值",
                m.Count == tpl.Count && m[0] == "--pack" && m[1] == "other.gguf" && m.Count(x => x == "--pack") == 1
                && w.Count == 1 && w[0].Contains("--pack") && w[0].Contains("m.gguf") && w[0].Contains("other.gguf"),
                string.Join(" ", m) + "｜" + string.Join(" / ", w));
        }
        {
            // 覆盖出声的反面：手加键写的值与模板一模一样 → 不出声（不制造噪声）
            var w = new List<string>();
            var m = MainForm.MergeExtraArgs(tpl, new List<string> { "--pack", "m.gguf" }, ov, w, out _);
            Check("C 判据1b2 合并：手加键的值与模板一模一样 → 一条告警都不出（静默通过）",
                m.Count == tpl.Count && w.Count == 0,
                string.Join(" ", m) + "｜告警 " + w.Count + " 条：" + string.Join(" / ", w));
        }
        {
            var w = new List<string>();
            var m = MainForm.MergeExtraArgs(tpl, new List<string> { "positional-x" }, ov, w, out _);
            Check("C 判据1c 合并：裸值（位置参数）追加末尾 + 告警一条点名它",
                m[^1] == "positional-x" && m.Count == tpl.Count + 1 && w.Count == 1 && w[0].Contains("positional-x"),
                string.Join(" ", m) + "｜" + string.Join(" / ", w));
        }
        {
            // 2026-10-24 他点「同一段同一条只报一次」：同一个 flag 手写了两遍 → 提示只出一条
            var w = new List<string>();
            var m = MainForm.MergeExtraArgs(tpl, new List<string> { "--fake-flag", "1", "--fake-flag", "2" }, ov, w, out _);
            Check("C 判据1e 合并：同一个 flag 手加键写了两遍 → 「模板里没有这一项」只报一次（同一段同一条只报一次）",
                m.Count(x => x == "--fake-flag") == 1 && w.Count == 1 && w[0].Contains("--fake-flag"),
                string.Join(" ", m) + "｜告警 " + w.Count + " 条：" + string.Join(" / ", w));
        }
        {
            // 同一条覆盖写了两遍也同理：只报一条，且点的是模板原值（不是中间那次手加值）
            var w = new List<string>();
            var m = MainForm.MergeExtraArgs(tpl, new List<string> { "--pack", "other.gguf", "--pack", "third.gguf" }, ov, w, out _);
            Check("C 判据1f 合并：同一条覆盖写了两遍 → 只报一条，点的是模板原值到最终值",
                m.Count(x => x == "--pack") == 1 && Value(m, "--pack") == "third.gguf"
                && w.Count == 1 && w[0].Contains("m.gguf") && w[0].Contains("other.gguf"),
                string.Join(" ", m) + "｜告警 " + w.Count + " 条：" + string.Join(" / ", w));
        }
        {
            // 模板自己重复写同一个 flag（上游配错）时也收成一条 —— 方案 C6 要的是"合并结果里只出现一次"
            var dup = new List<string> { "--pack", "a", "--pack", "b" };
            var w = new List<string>();
            var m = MainForm.MergeExtraArgs(dup, new List<string> { "--pack", "c" }, ov, w, out _);
            Check("C 判据1d 合并：模板自己重复写的同一 flag 也被收成一条（不留两个 --pack 让 argparse 去赌）",
                m.Count(x => x == "--pack") == 1 && m[0] == "--pack" && m[1] == "c", string.Join(" ", m));
        }

        // --- 判据 2：覆盖层写壳接管的 flag → 结果里没有它，且告警点名 ---
        {
            var w = new List<string>();
            var m = MainForm.MergeExtraArgs(tpl, new List<string> { "--spec", "8" }, ov, w, out var ignored);
            Check("C 判据2a 合并：壳接管的值型 flag 被丢弃（模板里那个界面值原样留着）、告警点名",
                Value(m, "--spec") == "4" && ignored == 1 && w.Count == 1
                && w[0].Contains("--spec") && w[0].Contains(ov) && w[0].Contains("界面接管"),
                "--spec=" + (Value(m, "--spec") ?? "无") + "｜ignored=" + ignored + "｜" + string.Join(" / ", w));
        }
        {
            var w = new List<string>();
            var m = MainForm.MergeExtraArgs(tpl, new List<string> { "--vision" }, ov, w, out var ignored);
            Check("C 判据2b 合并：壳接管的布尔 flag（--vision）同样丢弃 + 点名",
                !m.Contains("--vision") && ignored == 1 && w.Count == 1 && w[0].Contains("--vision"),
                string.Join(" ", m));
        }

        // --- 判据 3：覆盖层坏 JSON / 结构不对 → 合并按空处理，不抛 ---
        {
            var md = MainForm.Scratch("selftest-extra-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(md);
            try
            {
                var missW = new List<string>();
                var miss = MainForm.ReadExtraOverlay(Path.Combine(md, "nope.extra.json"), missW);
                Check("C 判据3a 覆盖层：文件不存在 = 静默返回空（一条告警都没有）",
                    miss.Count == 0 && missW.Count == 0, "告警 " + missW.Count + " 条");

                var p = Path.Combine(md, "bad.extra.json");
                File.WriteAllText(p, "{ \"args\": [\"--a\", ");
                var w1 = new List<string>();
                List<string> r1 = new();
                bool threw = false;
                try { r1 = MainForm.ReadExtraOverlay(p, w1); } catch { threw = true; }
                Check("C 判据3b 覆盖层：坏 JSON = 按空处理、不抛、告警里点名那份文件",
                    !threw && r1.Count == 0 && w1.Count == 1 && w1[0].Contains("bad.extra.json"),
                    threw ? "抛异常了" : string.Join(" / ", w1));

                File.WriteAllText(p, "[1,2,3]");
                var w2 = new List<string>();
                var r2 = MainForm.ReadExtraOverlay(p, w2);
                File.WriteAllText(p, "{\"args\": \"--a 1\"}");
                var w3 = new List<string>();
                var r3 = MainForm.ReadExtraOverlay(p, w3);
                File.WriteAllText(p, "{\"args\": [\"--a\", 1]}");
                var w4 = new List<string>();
                var r4 = MainForm.ReadExtraOverlay(p, w4);
                Check("C 判据3c 覆盖层：顶层不是对象 / args 不是数组 / args 里有非字符串 → 一律整份按空 + 告警",
                    r2.Count == 0 && w2.Count == 1 && r3.Count == 0 && w3.Count == 1 && r4.Count == 0 && w4.Count == 1,
                    string.Join(" / ", w2.Concat(w3).Concat(w4)));

                File.WriteAllText(p, "{\"gpu\": 0, \"model\": \"x\", \"args\": [\"--a\", \"1\"]}");
                var w5 = new List<string>();
                var r5 = MainForm.ReadExtraOverlay(p, w5);
                Check("C 判据3d 覆盖层：只认 args —— args 照读，其它顶层键点名忽略",
                    r5.Count == 2 && r5[0] == "--a" && r5[1] == "1" && w5.Count == 1
                    && w5[0].Contains("gpu") && w5[0].Contains("model"),
                    string.Join(" ", r5) + "｜" + string.Join(" / ", w5));
            }
            finally { try { Directory.Delete(md, true); } catch { /* 清不掉不影响结论 */ } }
        }

        // --- 判据 4：端到端 —— 造模板 + 造手加键 → 物化 → 产物里有那个 flag，壳接管键仍是界面值 ---
        {
            var md = MainForm.Scratch("selftest-extra-e2e-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(md);
            const string etag = "fixture-extra";
            var storePath = MainForm.ModelParamsPath();          // 物化改道之后 = data\tmp\selftest-run\strata_models.ini
            var storeBefore = File.Exists(storePath) ? File.ReadAllText(storePath) : null;
            try
            {
                File.WriteAllText(Path.Combine(md, "strata-" + etag + ".json"),
                    "{\"model_name\":\"m\",\"args\":[\"--max-context\",\"131072\",\"--spec\",\"4\",\"--pack\",\"m.gguf\"]}");
                // 手加参数现在住 strata_models.ini 该段的 ArgsN 行（DEC-210）
                WriteArgsBlockForTest(etag, new[] { "--fake-flag", "1", "--spec", "8" });
                var es = new Settings
                {
                    Root = md, Model = etag, Port = "8080", Host = "127.0.0.1", Context = "131072",
                    Spec = "4", SpecMinP = "0.5", ExpertCache = "auto", Prefill = "auto",
                    Vision = "none", VramReserveMib = "700",
                };
                var notes = new List<string>();
                if (MainForm.BuildEffectiveConfig(es, out var eff, out var err, notes))
                {
                    var a = BaseArgs(eff);      // 读回**产物**（引擎实际读的那一份），不是内存里的推想
                    Check("C 判据4a 端到端：args 块里壳不认识的新 flag 真进了产物（引擎实读的那一份）",
                        Value(a, "--fake-flag") == "1", string.Join(" ", a));
                    Check("C 判据4b 端到端：壳接管的键仍是界面值（args 块写 --spec 8 不算数）、且只出现一次",
                        Value(a, "--spec") == "4" && a.Count(x => x == "--spec") == 1, "--spec=" + (Value(a, "--spec") ?? "无"));
                    Check("C 判据4c 端到端：模板自带、壳不管的参数原样还在（手加键不许把它们挤掉）",
                        Value(a, "--pack") == "m.gguf", "--pack=" + (Value(a, "--pack") ?? "无"));

                    // --- 判据 5：来源摘要与被忽略的点名都在"要打进日志的那一批话"里，且那批话真被送进日志 ---
                    Check("C 判据5a 日志：来源摘要一行报清 合并几条 / 忽略几条 / 哪一份文件（哪个模型）",
                        notes.Any(l => l.Contains("合并") && l.Contains("2 条") && l.Contains("1 条被忽略")
                                       && l.Contains(MainForm.ModelParamsFileName) && l.Contains(etag)),
                        string.Join(" ⏎ ", notes));
                    Check("C 判据5b 日志：被忽略的 --spec 有一行点名（说了是界面接管、也点了那一份文件）",
                        notes.Any(l => l.Contains("--spec") && l.Contains("界面接管") && l.Contains(MainForm.ModelParamsFileName)),
                        string.Join(" ⏎ ", notes));
                    // 结束锚点跟 DEC-229 换：启动那一趟的 python 路径改由 StrataLayout 解析（原来是 Path.Combine 一行）
                    int wired = CodeHitsBetween("MainForm.Service.cs", "bool matOk = BuildEffectiveConfig", "var layout = StrataLayout.Resolve", "LogS(n)");
                    Check("C 判据5c 那一批话真被送进日志（启动那一趟逐条 LogS；-1 = 源码不在旁边）",
                        wired is 1 or -1, "hits=" + wired);
                }
                else Check("C 判据4 端到端物化成功", false, err);

                // 硬规则②的端到端面（方案 C4）：那一份写坏 = 不阻断启动、产物照常生成。
                // DEC-210 跟改（不是删断言）：ini 的"写坏"不是整份解析失败（任何文本都能当 ini 读），
                // 而是**某一段的段头坏掉** → 那一段认不出来 → 手加参数退化成空。这里钉的仍是"坏输入不许阻断启动"。
                File.WriteAllText(storePath, "[" + es.Model + "\nArgs1=--fake-flag\nArgs2=9\n");   // 段头缺右括号
                var n2 = new List<string>();
                bool badOk = MainForm.BuildEffectiveConfig(es, out var eff2, out var err2, n2);
                Check("C 判据4d 参数文件写坏（段头缺右括号）：那一段认不出来、手加参数退化成空，物化照旧成功不阻断启动",
                    badOk && File.Exists(eff2) && !BaseArgs(eff2).Contains("--fake-flag"),
                    badOk ? "产物参数 " + BaseArgs(eff2).Count + " 项｜" + string.Join(" ⏎ ", n2) : err2);
            }
            finally
            {
                try
                {
                    if (storeBefore is null) { if (File.Exists(storePath)) File.Delete(storePath); }
                    else File.WriteAllText(storePath, storeBefore);
                }
                catch { /* 清不掉不影响结论 */ }
                try { File.Delete(MainForm.EffectiveConfigPath(etag)); } catch { }
                try { Directory.Delete(md, true); } catch { }
            }
        }

        // --- 判据 4 的真模板那一面：拿本机**真模板**（40+ 个参数、含壳不认识的那些）跑同一趟 ---
        // 为什么还要这一条：fixture 模板太干净，喂不出"不认识的 flag 挨着值 / 布尔"这类解析错；
        // 产物照旧落在改道后的 data\tmp（真产物一份不碰），也不起引擎。
        if (target is not null)
        {
            var storePath = MainForm.ModelParamsPath();
            var storeBefore = File.Exists(storePath) ? File.ReadAllText(storePath) : null;
            try
            {
                WriteArgsBlockForTest(target.Tag, new[] { "--fake-real-flag", "7" });
                var rs = new Settings
                {
                    Root = root, Model = target.Tag, Port = "8080", Host = "127.0.0.1", Context = "131072",
                    Spec = "4", SpecMinP = "0.5", ExpertCache = "auto", Prefill = "auto",
                    Vision = "none", VramReserveMib = "700",
                };
                if (MainForm.BuildEffectiveConfig(rs, out var rEff, out var rErr, new List<string>()))
                {
                    var ra = BaseArgs(rEff);
                    var rb = BaseArgs(target.ConfigPath);
                    // DEC-242：qwen4 一族不写 --spec（模板原值原样带过去），别族仍是界面值 4
                    Check("C 判据4e 真模板端到端：新 flag 进产物、壳接管键各只出现一次、模板自己的参数原样还在",
                        Value(ra, "--fake-real-flag") == "7"
                        && ra.Count(x => x == "--spec") <= 1
                        && Value(ra, "--spec") == (MainForm.IsQwen4Model(target.Tag) ? Value(rb, "--spec") : "4")
                        && Value(ra, "--pack") == Value(rb, "--pack")
                        && Value(ra, "--native") == Value(rb, "--native")
                        && Value(ra, "--mtp") == Value(rb, "--mtp"),
                        $"产物 {ra.Count} 项 / 模板 {rb.Count} 项｜--fake-real-flag=" + (Value(ra, "--fake-real-flag") ?? "无"));
                }
                else Check("C 判据4e 真模板物化成功", false, rErr);
            }
            finally
            {
                try
                {
                    if (storeBefore is null) { if (File.Exists(storePath)) File.Delete(storePath); }
                    else File.WriteAllText(storePath, storeBefore);
                }
                catch { /* 清不掉不影响结论 */ }
                try { File.Delete(MainForm.EffectiveConfigPath(target.Tag)); } catch { }
            }
        }

        // --- 判据 6（DEC-219）：花括号写法的端到端 —— 只写在段里的 `{参数名 = 值}` 行，物化之后是不是真进了产物 ---
        // 为什么单独一条：13a/13d 只钉到"读出来 / 合并对了"，真正能让引擎看见的是**产物那个 json**。
        {
            var md = MainForm.Scratch("selftest-brace-e2e-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(md);
            const string btag = "fixture-brace";
            var storePath = MainForm.ModelParamsPath();
            var storeBefore = File.Exists(storePath) ? File.ReadAllText(storePath) : null;
            try
            {
                File.WriteAllText(Path.Combine(md, "strata-" + btag + ".json"),
                    "{\"model_name\":\"m\",\"args\":[\"--max-context\",\"131072\",\"--spec\",\"4\",\"--pack\",\"m.gguf\"]}");
                Directory.CreateDirectory(MainForm.RunConfigDir());
                // 手写进段里（不用 WriteArgsBlockForTest —— 那条走的是 ArgsN 写侧，这里要的正是"他手打的那些行"）
                File.WriteAllText(storePath,
                    "[" + btag + "]\nContext=131072\n{resident-budget-gib = 48}\n{pool-workers = 15}\n{spec = 8}\n",
                    new UTF8Encoding(false));
                var bs = new Settings
                {
                    Root = md, Model = btag, Port = "8080", Host = "127.0.0.1", Context = "131072",
                    Spec = "4", SpecMinP = "0.5", ExpertCache = "auto", Prefill = "auto",
                    Vision = "none", VramReserveMib = "700",
                };
                var bNotes = new List<string>();
                if (MainForm.BuildEffectiveConfig(bs, out var bEff, out var bErr, bNotes))
                {
                    var ba = BaseArgs(bEff);
                    Check("C 判据6a 端到端：段里手写的 {resident-budget-gib = 48} / {pool-workers = 15} 真进了产物（引擎实读那一份）",
                        Value(ba, "--resident-budget-gib") == "48" && Value(ba, "--pool-workers") == "15",
                        string.Join(" ", ba));
                    Check("C 判据6b 端到端：花括号写的壳接管键（{spec = 8}）同样不算数，界面值 4 只出现一次",
                        Value(ba, "--spec") == "4" && ba.Count(x => x == "--spec") == 1,
                        "--spec=" + (Value(ba, "--spec") ?? "无"));
                    Check("C 判据6c 端到端：花括号块本身不会被当成参数塞进产物（产物里不许出现带花括号的 token）",
                        !ba.Any(x => x.Contains('{') || x.Contains('}')),
                        string.Join(" ", ba.Where(x => x.Contains('{') || x.Contains('}'))));
                }
                else Check("C 判据6 花括号端到端物化成功", false, bErr);
            }
            finally
            {
                try
                {
                    if (storeBefore is null) { if (File.Exists(storePath)) File.Delete(storePath); }
                    else File.WriteAllText(storePath, storeBefore);
                }
                catch { /* 清不掉不影响结论 */ }
                try { File.Delete(MainForm.EffectiveConfigPath(btag)); } catch { }
                try { Directory.Delete(md, true); } catch { }
            }
        }

        // --- 判据 7（2026-12-08）：采样六格 → 产物 `"sampling"` 块 ---
        // 钉三件事：① 六格写进产物的名字与数值对（引擎按 sampling 块读，名字错一个就等于没配）；
        // ② 模板里壳不管的键（seed 这类）必须原样留着 —— 整块替换会把他手写的键冲掉；
        // ③ 六格全空时产物不许凭空多出块、也不许把模板原有的块删掉（留空 = 跟随模板）。
        {
            var md = MainForm.Scratch("selftest-sampling-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(md);
            const string stag = "fixture-sampling";
            var shPath = MainForm.SharedSettingsPath(stag);
            try
            {
                Directory.CreateDirectory(MainForm.RunConfigDir());
                File.WriteAllText(Path.Combine(md, "strata-" + stag + ".json"),
                    "{\"model_name\":\"m\",\"args\":[\"--max-context\",\"131072\",\"--spec\",\"4\"],"
                    + "\"sampling\":{\"seed\":7}}");
                var ss = new Settings
                {
                    Root = md, Model = stag, Port = "8080", Host = "127.0.0.1", Context = "131072",
                    Spec = "4", SpecMinP = "0.5", ExpertCache = "auto", Prefill = "auto",
                    Vision = "none", VramReserveMib = "700",
                    Temperature = "0.31", TopP = "0.42", TopK = "7", MinP = "0.05",
                    PresencePenalty = "0.9", RepeatPenalty = "1.1",
                };
                double? D(JsonObject? o, string k) => o?[k] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
                if (MainForm.BuildEffectiveConfig(ss, out var sEff, out var sErr))
                {
                    var sp = (JsonNode.Parse(File.ReadAllText(sEff)) as JsonObject)?["sampling"] as JsonObject;
                    Check("判据7a 采样六格进了产物 sampling 块（temperature/top_p/top_k/min_p/presence_penalty/repetition_penalty 六样对得上）",
                        D(sp, "temperature") == 0.31 && D(sp, "top_p") == 0.42 && D(sp, "top_k") == 7
                        && D(sp, "min_p") == 0.05 && D(sp, "presence_penalty") == 0.9 && D(sp, "repetition_penalty") == 1.1,
                        (sp?.ToJsonString() ?? "没有 sampling 块") + "｜" + sErr);
                    Check("判据7b 模板里壳不管的键（seed）原样留着 —— 采样块只覆盖填过的格子，不是整块替换",
                        D(sp, "seed") == 7, sp?.ToJsonString() ?? "");
                    var shNode = File.Exists(shPath) ? JsonNode.Parse(File.ReadAllText(shPath)) as JsonObject : null;
                    Check("判据7c 界面填的 temperature / top_p / top_k 同步写进 shared-settings（否则网页聊天页那三个键会静默压过配置）",
                        D(shNode, "temperature") == 0.31 && D(shNode, "top_p") == 0.42 && D(shNode, "top_k") == 7,
                        shNode?.ToJsonString() ?? "shared 文件没生成");

                    // ③ 六格全空：产物照旧、模板的块一字不动
                    ss.Temperature = ss.TopP = ss.TopK = ss.MinP = ss.PresencePenalty = ss.RepeatPenalty = "";
                    if (MainForm.BuildEffectiveConfig(ss, out var sEff2, out var sErr2))
                    {
                        var sp2 = (JsonNode.Parse(File.ReadAllText(sEff2)) as JsonObject)?["sampling"] as JsonObject;
                        Check("判据7d 六格全空：模板原有的 sampling 块原样留着（留空 = 跟随模板，不是把块删掉）",
                            D(sp2, "seed") == 7 && D(sp2, "temperature") is null, sp2?.ToJsonString() ?? "没有 sampling 块");
                    }
                    else Check("判据7d 六格全空物化成功", false, sErr2);
                }
                else Check("判据7a 采样物化成功", false, sErr);

                // ④ top-k 超 64 要拦（引擎会静默按 64 跑 = 界面填 128 实际 64）
                var bad = new Settings
                {
                    Root = md, Model = stag, Port = "8080", Host = "127.0.0.1", Context = "131072",
                    Spec = "4", SpecMinP = "0.5", ExpertCache = "auto", Prefill = "auto",
                    Vision = "none", VramReserveMib = "700", TopK = "128",
                };
                Check("判据7e top-k 填 128 被拦下（引擎会静默按 64 跑，不能让它悄悄变成另一个数）",
                    !MainForm.BuildEffectiveConfig(bad, out _, out var tkErr) && tkErr.Contains("top-k"),
                    tkErr);
            }
            finally
            {
                try { File.Delete(MainForm.EffectiveConfigPath(stag)); } catch { }
                try { File.Delete(shPath); } catch { }
                try { Directory.Delete(md, true); } catch { }
            }
        }
    }
}
