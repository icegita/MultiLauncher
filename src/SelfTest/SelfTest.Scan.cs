using System.Text;

namespace MultiLauncher;

// 用例 0 + ⑤ + ⑥ + 0b：两个后端的只读数据 —— 模型扫描与估算大小、llama.cpp 的 ini 解析与版本、
// 分片模型把兄弟块一起数、.strata 档（Qwen4 那族）的就绪判定与大小估算、KV 公式对着 DEC-007 四个实测值复算。
// 要真件（某几段没有 gguf 就自己跳过）；⑥ 那一段自带临时目录夹具，不依赖真件。
// 2026-10-15 从 RunBody 整体搬出（块内一行未改；跨块的 models/target/localVersion 见 SelfTest.State.cs）。
internal static partial class SelfTest
{
    internal static void ScanAndSizes()
    {
        // 拆分收尾账（2026-10-15）：target 提升成字段后，编译器不再跨方法跟踪"RunBody 已判过非空"
        //（那条 `target is null` 早退在 RunBody 里），于是这里出现 CS8602。给一个本地非空别名把可空性
        // 交回编译器 —— 零行为改动（判据仍只认 RunBody 那一条早退），只是把编译器的账平掉。
        var target = SelfTest.target!;
            // --- 用例 0：两个后端的只读数据（估算大小 / llama.cpp 的 ini 解析与版本） ---
            foreach (var m in models) W($"  估算 {m.Tag} [{m.Backend}] size={m.SizeText} ready={m.Ready}");
            Check("Strata 模型能算出估算大小", models.Any(m => m.SizeText.Length > 0));
            var def = new Settings();
            // DEC-079：家底路径固定 = exe 同目录（实跑就是 D:\MultiLauncher\llama_models.ini）。
            // 开发目录里没这份，就按壳启动那条**缺才拷**的逻辑取种子（① 旧 ini 记着的老路径 ② 仓库 config\ 那份）；
            // 真拿不到就跳过"要真件"的用例 —— 它们是"用户家底读得出多少模型"的回归，不是壳的逻辑。
            MainForm.EnsureRouterIniPresent("", out var iniSeed);
            routerLive = MainForm.RouterIniPath();
            haveLive = File.Exists(routerLive);
            W("llama_models.ini（固定 = exe 同目录）: " + routerLive + (haveLive ? "" : "  —— 不在，相关用例跳过"));
            var llamaModels = MainForm.ScanLlamaModels(routerLive);
            W("llama.cpp ini: " + routerLive + " -> " + llamaModels.Count + " 个模型");
            foreach (var m in llamaModels) W($"  {m.Tag}  ready={m.Ready}  size={m.SizeText}  {m.ConfigPath}");
            if (haveLive)
            {
                Check("解析 llama_models.ini 得到模型列表", llamaModels.Count > 0);
                Check("llama.cpp 模型能算出估算大小", llamaModels.Any(m => m.SizeText.Length > 0));
                Check("家底路径固定在 data\\config\\llama（DEC-118 归位；不再来自 [Current]，DEC-084 之后是新名 llama_models.ini）",
                    MainForm.DefaultRouterIniPath() == Path.Combine(AppContext.BaseDirectory,
                        "data", "config", "llama", "llama_models.ini")
                    && def.RouterIni.Length == 0, $"默认值 RouterIni=\"{def.RouterIni}\"｜{MainForm.DefaultRouterIniPath()}");
                // 自检期间这条路径必须已经改道（否则上面那些"点保存"的用例会写进他的真件）
                Check("⓪ 自检期间 llama 家底已改道（RouterIniPath 指在 data\\tmp\\ 的副本窝里）",
                    MainForm.LlamaHomeOverriddenForTest
                    && MainForm.RouterIniPath().StartsWith(MainForm.TempDir(), StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(MainForm.RouterIniPath(), MainForm.DefaultRouterIniPath(), StringComparison.OrdinalIgnoreCase),
                    MainForm.RouterIniPath());
            }
            // DEC-138（E-7）：软跳过必须留下一条**看得见**的断言。以前这里只 `W(...)` 写一行说明，
            // 于是少跑两条、条数静默下降，末行照样 ALL PASS —— 与 DEC-126 第③条"空判据"是同一件事的两面。
            else Check("DEC-138（E-7）用例前提：llama 家底副本在（不在 = 上面那两条『解析模型列表 / 估算大小』根本没跑，条数不许静默少）",
                       false, "副本读不到：" + MainForm.RouterIniPath());

            // --- ⑤（2026-10-03 用户反馈）：分片模型要把兄弟块一起数进来 ---
            // 本机现象：swift 那份 --native/--ple-gguf 都只指 00001（317 个张量），00002 里还有 907 个张量没被数到，
            // 于是显示 44.6 vs 83.8（实际只差 10%）。这里用临时目录合成一套三片模型来断言补齐与去重。
            var shardDir = MainForm.Scratch("selftest-shard-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                Directory.CreateDirectory(shardDir);
                File.WriteAllBytes(Path.Combine(shardDir, "m-00001-of-00003.gguf"), new byte[1000]);
                File.WriteAllBytes(Path.Combine(shardDir, "m-00002-of-00003.gguf"), new byte[2000]);
                File.WriteAllBytes(Path.Combine(shardDir, "m-00003-of-00003.gguf"), new byte[3000]);
                File.WriteAllBytes(Path.Combine(shardDir, "mmproj-m-F16.gguf"), new byte[9]);      // 不该被当成兄弟
                var first = Path.Combine(shardDir, "m-00001-of-00003.gguf");
                long all3 = ModelSize.ModelBytes(new[] { first });
                Check("⑤ 分片补齐：三片都数到、mmproj 不误收", all3 == 6000, "实算 " + all3);
                Check("⑤ 分片去重：点名两片也只数三份的总量",
                    ModelSize.ModelBytes(new[] { first, Path.Combine(shardDir, "m-00002-of-00003.gguf") }) == 6000);
                Check("⑤ 非分片文件名原样返回（不去凑兄弟）",
                    ModelSize.ModelBytes(new[] { Path.Combine(shardDir, "mmproj-m-F16.gguf") }) == 9);
                // DEC-235：qwen4 的 GGUF 档 `--native trunk40.gguf`（由第一片切出）+ `--ple-gguf <第二片>`；
                // 第二片不是"代表整套的第一块"，不许把它前面的第一片拉进来（那是老算法的 +24.7 GB 虚高）。
                Check("⑤ 点名的不是第一块时不去凑兄弟（第二块自己就是一块，凑不出整套）",
                    ModelSize.ModelBytes(new[] { Path.Combine(shardDir, "m-00002-of-00003.gguf") }) == 2000);
            }
            finally { try { Directory.Delete(shardDir, true); } catch { /* 临时目录删不掉不影响结论 */ } }
            Check("DEC-234 「已下载但未配置」认变体档：目录 qwen4-35b-a3b 对得上 qwen4-35b-a3b-balanced / -ud-q4_k_xl",
                MainForm.ModelDirCoveredByTags("qwen4-35b-a3b", new[] { "qwen4-35b-a3b-balanced", "iq3_s" })
                && MainForm.ModelDirCoveredByTags("IQ3_S", new[] { "iq3_s" }));      // 全等那一路也不分大小写
            Check("DEC-234 不许乱认：不相干的 tag 一条都不算（免得把真没配的目录悄悄藏起来）",
                !MainForm.ModelDirCoveredByTags("qwen4-35b-a3b", new[] { "iq3_s", "swift-iq3_xxs" })
                && !MainForm.ModelDirCoveredByTags("swift-IQ3_XXS", new[] { "qwen4-35b-a3b-balanced" }));
            Check("Muse-Glimmer 模板识别：family / arch=muse-glimmer / --mmproj / --vision-mode 都认，Qwen4 的 .strata 不认",
                MainForm.IsGlimmerConfig(System.Text.Json.Nodes.JsonNode.Parse("{\"family\":\"glimmer\"}") as System.Text.Json.Nodes.JsonObject)
                && MainForm.IsGlimmerConfig(System.Text.Json.Nodes.JsonNode.Parse("{\"arch\":\"muse-glimmer\"}") as System.Text.Json.Nodes.JsonObject)
                && MainForm.IsGlimmerConfig(System.Text.Json.Nodes.JsonNode.Parse("{\"args\":[\"--mmproj\",\"x.gguf\"]}") as System.Text.Json.Nodes.JsonObject)
                && MainForm.IsGlimmerConfig(System.Text.Json.Nodes.JsonNode.Parse("{\"args\":[\"--vision-mode\",\"gpu\"]}") as System.Text.Json.Nodes.JsonObject)
                && !MainForm.IsGlimmerConfig(System.Text.Json.Nodes.JsonNode.Parse("{\"arch\":\"qwen4exp_q4_lite\",\"args\":[\"--model\",\"x.strata\",\"--ple-gguf\",\"p.gguf\"]}") as System.Text.Json.Nodes.JsonObject));
            Check("IsGlimmerConfig 的 args 含非字符串元素时不抛且仍能认出 --mmproj",
                MainForm.IsGlimmerConfig(System.Text.Json.Nodes.JsonNode.Parse("{\"args\":[1,\"--mmproj\",\"x.gguf\"]}") as System.Text.Json.Nodes.JsonObject));
            Check("ModelDirCoveredByModelPath 遇非法路径不抛也不误认",
                !MainForm.ModelDirCoveredByModelPath("models", new[]
                {
                    new ModelEntry("bad", "", "", true, "") { ModelPath = "bad|path\\x.gguf" }
                }));

            // --- ⑥（DEC-233）：.strata 档（Qwen4 那一族）的就绪判定与大小估算 ---
            // 这份配置用 `--model <.strata>` + `--ple-gguf`，**没有** `--pack/--native`。旧判据只认后者，于是满配被标
            // 「配置里缺 --pack/--native」= 未就绪，大小也显示为空。这里用临时目录合成六份配置，把四条就绪判据、
            // tokenizer 回退路径与大小估算各喂一遍；GGUF 档也放一份，钉住"不能回归"。
            var q4Dir = MainForm.Scratch("selftest-strata-q4-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                var mdl = Path.Combine(q4Dir, "models");
                var tokDir = Path.Combine(q4Dir, "tok");
                var noTokDir = Path.Combine(q4Dir, "tok-novocab");
                var packDir = Path.Combine(q4Dir, "pack");
                Directory.CreateDirectory(mdl);
                Directory.CreateDirectory(tokDir);
                Directory.CreateDirectory(noTokDir);
                Directory.CreateDirectory(Path.Combine(packDir, "tokenizer"));
                File.WriteAllBytes(Path.Combine(tokDir, "vocab.json"), new byte[16]);
                File.WriteAllBytes(Path.Combine(noTokDir, "tokenizer.json"), new byte[16]);      // 只有 tokenizer.json，缺 vocab.json
                File.WriteAllBytes(Path.Combine(packDir, "tokenizer", "vocab.json"), new byte[16]);
                var strataFile = Path.Combine(mdl, "Qwen4-35B-A3B-Balanced.strata");
                var pleFile = Path.Combine(mdl, "Qwen4-35B-A3B-PLE-Q8_0.gguf");
                var nativeFile = Path.Combine(mdl, "gguf-native.gguf");
                File.WriteAllBytes(strataFile, new byte[100]);
                File.WriteAllBytes(pleFile, new byte[200]);
                File.WriteAllBytes(nativeFile, new byte[300]);
                var glimmerGguf = Path.Combine(mdl, "glimmer-size.gguf");
                var glimmerDraft = Path.Combine(mdl, "dflash.gguf");
                var glimmerMm = Path.Combine(mdl, "mmproj.gguf");
                var glimmerVis = Path.Combine(mdl, "vision-mmproj.gguf");
                File.WriteAllBytes(glimmerGguf, SyntheticGguf("muse-glimmer", 1, 2, 128, 128));
                File.WriteAllBytes(glimmerDraft, new byte[400]);
                File.WriteAllBytes(glimmerMm, new byte[500]);
                File.WriteAllBytes(glimmerVis, new byte[600]);
                Directory.CreateDirectory(Path.Combine(mdl, "tokenizer"));                        // 回退路径用
                File.WriteAllBytes(Path.Combine(mdl, "tokenizer", "vocab.json"), new byte[16]);

                void Cfg(string tag, object cfg) => File.WriteAllText(
                    Path.Combine(q4Dir, "strata-" + tag + ".json"),
                    System.Text.Json.JsonSerializer.Serialize(cfg), new UTF8Encoding(false));

                Cfg("q4-ok", new { model_name = "q4-ok", tokenizer = tokDir, arch = "qwen4exp_q4_lite",
                    args = new[] { "--model", strataFile, "--ple-gguf", pleFile, "--max-ctx", "262144", "--kv", "int8" } });
                Cfg("q4-nomodel", new { model_name = "q4-nomodel", tokenizer = tokDir,
                    args = new[] { "--model", Path.Combine(mdl, "nope.strata"), "--ple-gguf", pleFile } });
                Cfg("q4-nople", new { model_name = "q4-nople", tokenizer = tokDir,
                    args = new[] { "--model", strataFile, "--ple-gguf", Path.Combine(mdl, "nope.gguf") } });
                Cfg("q4-notok", new { model_name = "q4-notok", tokenizer = noTokDir,
                    args = new[] { "--model", strataFile, "--ple-gguf", pleFile } });
                Cfg("q4-fallback", new { model_name = "q4-fallback",          // 没有 tokenizer 字段 → --model 同目录的 tokenizer\
                    args = new[] { "--model", strataFile, "--ple-gguf", pleFile } });
                Cfg("gguf-ok", new { model_name = "gguf-ok",
                    args = new[] { "--pack", packDir, "--native", nativeFile } });
                Cfg("glimmer-ok", new { model_name = "glimmer-ok", tokenizer = tokDir,
                    args = new[] { "--model", nativeFile, "--draft", pleFile } });
                Cfg("glimmer-nomodel", new { model_name = "glimmer-nomodel", tokenizer = tokDir,
                    args = new[] { "--model", Path.Combine(mdl, "nope.gguf") } });
                Cfg("glimmer-size", new { model_name = "glimmer-size", tokenizer = tokDir, family = "glimmer",
                    args = new[] { "--model", glimmerGguf, "--ctx", "16384", "--kv", "q8_0",
                                   "--draft", glimmerDraft, "--mmproj", glimmerMm },
                    vision = new { mmproj = glimmerVis } });
                Cfg("glimmer-mmproj-only", new { model_name = "glimmer-mmproj-only", tokenizer = tokDir,
                    args = new[] { "--model", glimmerGguf, "--max-context", "524288", "--kv", "q8_0", "--mmproj", glimmerMm } });
                Cfg("glimmer-vision-read", new { model_name = "glimmer-vision-read", tokenizer = tokDir,
                    family = "glimmer", glimmer_vision_device = "cpu",
                    args = new[] { "--model", glimmerGguf, "--vision-mode", "gpu" } });
                Cfg("glimmer-vision-arg", new { model_name = "glimmer-vision-arg", tokenizer = tokDir,
                    args = new[] { "--model", glimmerGguf, "--vision-mode", "gpu" } });
                Cfg("glimmer-vision", new { model_name = "glimmer-vision", tokenizer = tokDir, family = "glimmer",
                    glimmer_mmproj = Path.Combine(mdl, "nope-mmproj.gguf"),      // 故意不在：应回退模板 args 里的 --mmproj
                    args = new[] { "--model", glimmerGguf, "--mmproj", glimmerMm, "--vision-mode", "gpu" } });

                var q4 = MainForm.ScanModels(q4Dir);
                ModelEntry? One(string tag) => q4.Find(m => string.Equals(m.Tag, tag, StringComparison.OrdinalIgnoreCase));
                var ok = One("q4-ok");
                Check("DEC-233 .strata 档满配（--model 与 --ple-gguf 都在、tokenizer 有 vocab.json）判就绪",
                    ok is { Ready: true } && ok.Note.Length == 0, $"ready={ok?.Ready} note={ok?.Note}");
                var noModel = One("q4-nomodel");
                Check("DEC-233 .strata 档 --model 指向的文件不存在：未就绪，note 点名 .strata 模型文件",
                    noModel is { Ready: false } && noModel.Note.Contains(".strata", StringComparison.Ordinal),
                    $"ready={noModel?.Ready} note={noModel?.Note}");
                var noPle = One("q4-nople");
                Check("DEC-233 .strata 档 --ple-gguf 指向的文件不存在：未就绪，note 点名 --ple-gguf",
                    noPle is { Ready: false } && noPle.Note.Contains("--ple-gguf", StringComparison.Ordinal),
                    $"ready={noPle?.Ready} note={noPle?.Note}");
                var noTok = One("q4-notok");
                Check("DEC-233 .strata 档 tokenizer 目录里没有 vocab.json：未就绪，note 点名 vocab.json",
                    noTok is { Ready: false } && noTok.Note.Contains("vocab.json", StringComparison.Ordinal),
                    $"ready={noTok?.Ready} note={noTok?.Note}");
                var fallback = One("q4-fallback");
                Check("DEC-233 .strata 档 config 没有 tokenizer 字段时回退到 --model 同目录的 tokenizer\\",
                    fallback is { Ready: true }, $"ready={fallback?.Ready} note={fallback?.Note}");
                var ggufOk = One("gguf-ok");
                Check("DEC-233 GGUF 档仍走 --pack/--native（判定没有回归）",
                    ggufOk is { Ready: true }, $"ready={ggufOk?.Ready} note={ggufOk?.Note}");
                var glimmerOk = One("glimmer-ok");
                Check("Muse-Glimmer 档（--model <GGUF> + tokenizer、无 --ple-gguf）判就绪并记下模型落点",
                    glimmerOk is { Ready: true } && glimmerOk.ModelPath == nativeFile,
                    $"ready={glimmerOk?.Ready} note={glimmerOk?.Note} path={glimmerOk?.ModelPath}");
                var glimmerMissing = One("glimmer-nomodel");
                Check("Muse-Glimmer 档 GGUF 不存在：未就绪，note 点名 GGUF 模型文件",
                    glimmerMissing is { Ready: false } && glimmerMissing.Note.Contains("GGUF", StringComparison.Ordinal),
                    $"ready={glimmerMissing?.Ready} note={glimmerMissing?.Note}");
                Check("「已下载但未配置」按模板真实模型落点认目录，且不相干目录不认",
                    MainForm.ModelDirCoveredByModelPath("models", q4)
                    && !MainForm.ModelDirCoveredByModelPath("other-dir", q4));
                long wantBytes = ModelSize.TotalBytes(ModelSize.ModelBytes(new[] { strataFile, pleFile }), 0, 0);
                Check("DEC-233 .strata 档的大小估算把 --model 与 --ple-gguf 都算进模型体积（不再为空）",
                    ok is not null && ok.SizeText == "~" + ModelSize.Format(wantBytes),
                    $"实得 {ok?.SizeText}，应为 ~{ModelSize.Format(wantBytes)}");
                var gs = One("glimmer-size");
                long wantGlimmer = ModelSize.TotalBytes(
                    ModelSize.ModelBytes(new[] { glimmerGguf }), 400 + 500 + 600, 0);
                Check("Muse-Glimmer 估算含 --draft / --mmproj / vision.mmproj，且 KV 不套全层全上下文公式",
                    gs is not null && gs.SizeText == "~" + ModelSize.Format(wantGlimmer),
                    $"实得 {gs?.SizeText}，应为 ~{ModelSize.Format(wantGlimmer)}");
                var mmOnly = One("glimmer-mmproj-only");
                long wantMm = ModelSize.TotalBytes(ModelSize.ModelBytes(new[] { glimmerGguf }), 500, 0);
                Check("只靠 --mmproj 认出的 Glimmer 档也不套全层全上下文 KV 公式",
                    mmOnly is not null && mmOnly.SizeText == "~" + ModelSize.Format(wantMm),
                    $"实得 {mmOnly?.SizeText}，应为 ~{ModelSize.Format(wantMm)}");
                var vr = new Settings();
                MainForm.ReadKnobsFromModel(q4Dir, "glimmer-vision-read", vr);
                var va = new Settings();
                MainForm.ReadKnobsFromModel(q4Dir, "glimmer-vision-arg", va);
                Check("Glimmer 视觉读回：优先 glimmer_vision_device，缺时回退 --vision-mode",
                    vr.Vision == "cpu" && va.Vision == "gpu", $"read={vr.Vision} arg={va.Vision}");
                var gm = new Settings
                {
                    Root = q4Dir, Model = "glimmer-vision", Port = "8080", Host = "127.0.0.1",
                    Context = "16384", Kv = "q8_0", Spec = "4", SpecMinP = "0.5",
                    ExpertCache = "auto", Prefill = "auto", VramReserveMib = "0", Vision = "cpu",
                };
                bool gmOk = MainForm.BuildEffectiveConfig(gm, out var gmEff, out var gmErr);
                var gmNode = gmOk && File.Exists(gmEff)
                    ? System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(gmEff)) as System.Text.Json.Nodes.JsonObject
                    : null;
                var gmArgs = (gmNode?["args"] as System.Text.Json.Nodes.JsonArray)?
                    .Select(x => x?.GetValue<string>() ?? "").ToList() ?? new List<string>();
                int iMm = gmArgs.IndexOf("--mmproj");
                Check("Glimmer 物化：剥 Qwen 旗标，--mmproj 回退模板路径，视觉写 glimmer_vision_device",
                    gmNode is not null && iMm >= 0 && iMm + 1 < gmArgs.Count && gmArgs[iMm + 1] == glimmerMm
                    && gmArgs.Contains("--vision-mode") && !gmArgs.Contains("--vision")
                    && !gmArgs.Contains("--vram-reserve-mib")
                    && gmNode?["glimmer_vision_device"]?.GetValue<string>() == "cpu"
                    && gmNode?["glimmer_mmproj"]?.GetValue<string>() == glimmerMm,
                    gmOk ? string.Join(" ", gmArgs) : gmErr);
            }
            finally { try { Directory.Delete(q4Dir, true); } catch { /* 临时目录删不掉不影响结论 */ } }

            W("⑤ 两个 Strata 模型的估算：" + string.Join(" / ", models.Where(m => m.SizeText.Length > 0).Select(m => m.Tag + "=" + m.SizeText)));

            // --- 用例 0b：KV 公式对着 DEC-007 的四个 llama.cpp 实测值复算（要求误差 0） ---
            // DEC-234（2026-12-05）：这四条原来读他 ini 里点名的真 gguf —— 他把 OvisOCR2 / Qwen3.6-35B 删掉换成
            // OvisOCR3 / Qwen3.8 之后，两条变成「ini 里没有这一节」常红（dev 那份老种子又是「文件不在 → -1 MiB」）。
            // 判据要守的是**公式**（每元素字节 / 混合注意力的 KV 头展开），不是"他机器上恰好留着哪几份模型"——
            // 改成合成一只只带元数据、没有张量的 GGUF 喂进去（尺寸与算 KV 要的那几项严格按四个实测样本的形状），
            // 哪个机器上都跑得出同一组数。
            var kvDir = MainForm.Scratch("selftest-dec007-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                Directory.CreateDirectory(kvDir);
                foreach (var (name, want, ctx, heads, kLen, vLen, ck, cv) in
                         new (string, long, long, int, int, int, string, string)[]
                         {
                             ("OvisOCR2-BF16", 768, 65536, 12, 256, 256, "f16", "f16"),
                             ("MiniCPM5-2B-F16", 5376, 131072, 84, 128, 128, "f16", "f16"),
                             ("Qwen3.8-27B-GSQ-IQ3_S", 8704, 262144, 64, 256, 256, "q8_0", "q8_0"),
                             ("Qwen3.6-35B-A3B-UD-Q6_K_XL", 1360, 131072, 20, 256, 256, "q8_0", "q8_0"),
                         })
                {
                    var pg = Path.Combine(kvDir, name + ".gguf");
                    File.WriteAllBytes(pg, SyntheticGguf("q4t", 1, heads, kLen, vLen));
                    var g = GgufMeta.Read(pg);
                    long gotMib = g is not null ? ModelSize.KvBytes(g, ctx, ck, cv) >> 20 : -1;
                    Check($"DEC-007 复算 {name} = {want} MiB（合成 GGUF：kvHeadsΣ={heads} kLen={kLen} vLen={vLen} ctx={ctx} {ck}）",
                        gotMib == want,
                        $"实算 {gotMib} MiB (kvHeadsΣ={g?.KvHeadsTotal()} block={g?.BlockCount} ctx={ctx} {ck})");
                }
            }
            finally { try { Directory.Delete(kvDir, true); } catch { /* 临时目录删不掉不影响结论 */ } }
            var llamaVer = LlamaIni.DirVersion(def.LlamaDir);
            W("llama.cpp 版本: " + llamaVer + "  (目录 " + def.LlamaDir + ")");
            Check("从 llama.cpp 目录名取到 build 号", llamaVer.StartsWith('b'), llamaVer);
            Check("目录名里没有 build 号时返回空", LlamaIni.DirVersion(@"D:\not-a-llama-dir") == "");
            // 内置默认目录只是出厂值：用户升过级之后那个版本目录可能已经不在了
            // （2026-10-03 实测：默认写 b11259，机器上已经换成 b11370），所以探不到就退回同父目录里任意一份真在的
            var probeDir = def.LlamaDir;
            var rtVer = LlamaIni.RuntimeVersion(probeDir);
            if (!rtVer.StartsWith('v'))
            {
                // 挨个试同父目录里其它真在跑的 llama.cpp（新 build 优先）：老目录可能缺运行库、探不出版本
                var parent = Path.GetDirectoryName(probeDir) ?? "";
                foreach (var d in (Directory.Exists(parent)
                             ? Directory.EnumerateDirectories(parent, "llama-b*-bin-win-*")
                                 .Where(x => File.Exists(Path.Combine(x, "llama-server.exe")))
                                 .OrderByDescending(LlamaIni.DirVersion)
                             : Enumerable.Empty<string>()))
                {
                    var v = LlamaIni.RuntimeVersion(d);
                    if (!v.StartsWith('v')) continue;
                    probeDir = d; rtVer = v; break;
                }
            }
            W("llama.cpp 运行时版本: " + rtVer + "  (llama-server --version, 目录 " + probeDir + ")");
            Check("llama 运行时版本（探 --version）形如 v<版本>-b<build>", rtVer.StartsWith('v') && rtVer.Contains("-b"), rtVer);
            Check("版本解析：0.5.0-dev + build 11259 -> v0.5.0-b11259",
                LlamaIni.FormatRuntimeVersion("version: 0.5.0-dev (build 11259, commit d280808f5)", "") == "v0.5.0-b11259",
                LlamaIni.FormatRuntimeVersion("version: 0.5.0-dev (build 11259, commit d280808f5)", ""));
            Check("版本解析：只有 build -> 退回 b 号", LlamaIni.FormatRuntimeVersion("", "b11259") == "b11259");
            Check("版本解析：只有版本无 build -> v0.5.0", LlamaIni.FormatRuntimeVersion("version: 0.5.0", "") == "v0.5.0");
            var nativeGguf = Value(BaseArgs(target.ConfigPath), "--native")
                          ?? Value(BaseArgs(target.ConfigPath), "--model") ?? "";
            var meta = nativeGguf.Length > 0 ? GgufMeta.Read(nativeGguf) : null;
            W($"GGUF 元数据 {Path.GetFileName(nativeGguf)}: arch={meta?.Architecture} block={meta?.BlockCount} " +
              $"kvHeadsΣ={meta?.KvHeadsTotal()} kLen={meta?.KeyLength} vLen={meta?.ValueLength} interval={meta?.FullAttentionInterval}" +
              (meta is null && GgufMeta.LastError.Length > 0 ? "  ERR=" + GgufMeta.LastError : ""));
            Check("读到 GGUF 元数据（算 KV 用）", meta is not null && meta.KvHeadsTotal() > 0 && meta.KeyLength > 0 && meta.ValueLength > 0);

    }

    /// <summary>合成一只**只带元数据、没有张量**的 GGUF（v3），喂给 <see cref="GgufMeta.Read"/>。
    /// DEC-234：KV 公式那四条复算不再读他机器上的真模型文件（他把样本删了换新版，判据就只好常红），
    /// 改成在这里按样本形状造一只头 —— 只写算 KV 要的那五项，Read 读到元数据结束就返回，不需要张量区。
    /// 形状：block_count = 1、head_count_kv = 指定头数（标量），于是 KvHeadsTotal 正好等于头数。</summary>
    static byte[] SyntheticGguf(string arch, int blockCount, int kvHeads, int keyLen, int valueLen)
    {
        using var ms = new MemoryStream();
        void U32(uint v) => ms.Write(BitConverter.GetBytes(v));
        void U64(ulong v) => ms.Write(BitConverter.GetBytes(v));
        void Str(string s) { var b = Encoding.UTF8.GetBytes(s); U64((ulong)b.Length); ms.Write(b); }
        void KvStr(string k, string v) { Str(k); U32(8); Str(v); }        // 8 = STRING
        void KvU32(string k, int v) { Str(k); U32(4); U32((uint)v); }     // 4 = UINT32
        ms.Write(Encoding.ASCII.GetBytes("GGUF"));
        U32(3);                    // version
        U64(0);                    // tensor_count
        U64(5);                    // kv_count
        KvStr("general.architecture", arch);
        KvU32(arch + ".block_count", blockCount);
        KvU32(arch + ".attention.head_count_kv", kvHeads);
        KvU32(arch + ".attention.key_length", keyLen);
        KvU32(arch + ".attention.value_length", valueLen);
        return ms.ToArray();
    }
}
