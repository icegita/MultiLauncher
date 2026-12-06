using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MultiLauncher;

// 运行配置物化（界面参数 → 引擎实读的那一份）。2026-10-15 从 MainForm.Models.cs 整段搬出，一行未改。
public partial class MainForm
{
    // ---------------- 运行配置物化 ----------------

    /// <summary>DEC-097④：上下文超过训练长度时必须开 rope 扩展（他那份 512K 实测文档的原话：
    /// "512K 必须开 rope 扩展"，引擎启动行里就是 <c>rope scaling yarn, factor 2 … against a trained context of 262144</c>）。
    /// 界面上只有「上下文」一格，所以这两枚由壳按 <c>因子 = 上下文 / 训练长度</c> 推 ——
    /// 与 SETUP 自己的规则一致（文档验算过：393216→1.5、524288→2、786432→3）。
    /// 返回 null = 不用开（上下文没超过训练长度）。**训练长度从模板反推**：模板自己那把
    /// <c>--max-context</c> 除以模板已带的 <c>--rope-scale</c>（没带就当 1）——
    /// 这样"模板本来就是 512K + yarn 2"的场合推出来还是 262144，不会把 524288 当训练长度再乘一次。</summary>
    internal static (string Mode, string Factor)? RopeFor(long trainedContext, long ctx)
    {
        if (trainedContext <= 0 || ctx <= trainedContext) return null;
        double f = Math.Round((double)ctx / trainedContext, 2);
        return ("yarn", f.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>从模板 args 里反推训练长度（见 <see cref="RopeFor"/>）。取不到数就给 0 = 这条不推。</summary>
    internal static long TrainedContextOf(IReadOnlyList<string> args)
    {
        // IReadOnlyList 没有 IndexOf（List.IndexOf 那个扩展要 List<T>），自己扫一遍标记位
        string? At(string flag)
        {
            for (int i = 0; i + 1 < args.Count; i++)
                if (args[i] == flag) return args[i + 1];
            return null;
        }
        if (!long.TryParse(At("--max-context"), out var baseCtx) || baseCtx <= 0) return 0;
        var scale = At("--rope-scale");
        if (scale is not null && double.TryParse(scale, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var s) && s > 0)
            return (long)Math.Round(baseCtx / s);
        return baseCtx;
    }

    // ---- DEC-236：Qwen4 Loop（2 steps）三态 ----
    // 开关是两态，配置是三态（空 = 跟随模板 / on / off）。空档下亮灭由**模板**里有没有 qwen4_loop 决定，
    // 这样他实测那份 terminal 配置加了键、界面开着壳也不夺权；拨过一次就落 on/off 明确覆盖。
    internal static string Qwen4LoopModeFromSwitch(bool on) => on ? "on" : "off";

    /// <summary>模板（D:\Strata 家底，只读）里 qwen4_loop 的值；没有就是空串。</summary>
    internal static string Qwen4LoopPathInTemplate(Settings s)
    {
        if (!IsQwen4LoopModel(s.Model)) return "";
        var basePath = Path.Combine(s.Root, "strata-" + s.Model + ".json");
        if (!File.Exists(basePath)) return "";
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(basePath)) as JsonObject;
            return node?["qwen4_loop"]?.GetValue<string>() ?? "";
        }
        catch { return ""; }   // 读不动 = 当作没有（起前 BuildEffectiveConfig 自己会报，这里只管亮灭）
    }

    /// <summary>开关该不该亮：显式 on/off 照值；空档 = 模板里有 qwen4_loop 就亮。</summary>
    internal static bool Qwen4LoopCheckedFor(Settings s)
    {
        var mode = (s.Qwen4Loop ?? "").Trim();
        if (mode.Equals("on", StringComparison.OrdinalIgnoreCase)) return true;
        if (mode.Equals("off", StringComparison.OrdinalIgnoreCase)) return false;
        return Qwen4LoopPathInTemplate(s).Length > 0;
    }

    /// <summary>物化时 qwen4_loop 该写什么路径。显式 on：沿用模板值（有的话），没就按标准文件名从数据目录推；
    /// 空档：完全不动模板原样。off：删键。返回 null = 不写也不删（保持模板原样）。</summary>
    internal static string? Qwen4LoopPathForMaterialize(Settings s, string templateValue, out bool remove)
    {
        remove = false;
        var mode = (s.Qwen4Loop ?? "").Trim();
        if (mode.Equals("off", StringComparison.OrdinalIgnoreCase)) { remove = true; return null; }
        if (mode.Equals("on", StringComparison.OrdinalIgnoreCase))
        {
            if (templateValue.Length > 0) return templateValue;
            // 模板没写但人拨了 on：按 SETUP 的标准落点推（模型数据目录下的 Loop 文件）。
            var data = FindDataDir(s.Root);
            return data.Length > 0
                ? Path.Combine(data, "models", "qwen4-35b-a3b", "Qwen4-35B-A3B-Loop.safetensors")
                : "";
        }
        return null;   // 空档 = 跟随模板：模板有就留着（本来就在 node 里），没有就不写
    }

    internal static bool BuildEffectiveConfig(Settings s, out string effPath, out string error)
        => BuildEffectiveConfig(s, out effPath, out error, null);

    /// <summary>物化。<paramref name="notes"/> = C（2026-10-22，DEC-205）那一层要对人说的话（覆盖层来源摘要 +
    /// 被忽略的点名）：传一份 List 进来就往里**追加**，由调用方逐行打进日志 —— 物化是纯静态的、不自己写日志，
    /// 自检也才能拿同一批话做判据（方案 C2「三层排障要有为什么」/ C3「静默失效」）。传 null = 只物化、不收集。</summary>
    internal static bool BuildEffectiveConfig(Settings s, out string effPath, out string error, List<string>? notes)
    {
        effPath = ""; error = "";
        if (s.Model.Length == 0) { error = "还没有选择模型。"; return false; }
        var basePath = Path.Combine(s.Root, "strata-" + s.Model + ".json");
        if (!File.Exists(basePath)) { error = "找不到模型配置: " + basePath; return false; }

        JsonObject? node;
        try { node = JsonNode.Parse(File.ReadAllText(basePath)) as JsonObject; }
        catch (Exception ex) { error = "模型配置不是合法 JSON: " + ex.Message; return false; }
        if (node is null) { error = "模型配置不是 JSON 对象: " + basePath; return false; }
        if (!int.TryParse(s.Port, out var port) || port < 1 || port > 65535) { error = "端口必须是 1-65535 的整数。"; return false; }
        if (!int.TryParse(s.Context, out var ctx) || ctx < 1024) { error = "上下文必须是 >= 1024 的整数。"; return false; }
        if (!int.TryParse(s.VramReserveMib, out var reserve) || reserve < 0) { error = "显存预留必须是 >= 0 的整数。"; return false; }
        if (s.Spec.Trim().Length == 0 || !int.TryParse(s.Spec, out _)) { error = "--spec 必须是整数（默认 4）。"; return false; }
        if (!double.TryParse(s.SpecMinP, out var specMinP) || specMinP < 0 || specMinP > 1) { error = "--spec-min-p 必须是 0-1 之间的数（默认 0.5）。"; return false; }
        if (s.ExpertCache.Trim().Length == 0) { error = "--expert-cache 不能为空（默认 auto）。"; return false; }
        if (s.Prefill.Trim().Length == 0) { error = "--prefill 不能为空（默认 auto）。"; return false; }
        if (s.ArenaPinGib.Trim().Length > 0 && (!int.TryParse(s.ArenaPinGib, out var pin) || pin < 0))
        { error = "arena pin 必须是 >= 0 的整数，或留空沿用配置里的值（不覆盖）。"; return false; }
        // 思考档位（DEC-237）：qwen4 两件走它自己的 effort 表（off/low/high/xhigh），别族照旧 reasoning_effort
        // 的 none/low/medium/high。留空 = 不写 = 跟随模板默认值（qwen4 的 SETUP 默认 high）。
        var effort = s.ReasoningEffort.Trim();
        bool q4Effort = IsQwen4Model(s.Model);
        bool effortOk = q4Effort
            ? effort is ("" or "off" or "low" or "high" or "xhigh")
            : effort is ("" or "none" or "low" or "medium" or "high");
        if (!effortOk)
        {
            error = q4Effort
                ? "Qwen4 思考档只能是 Off / Low / High / X-High（或留空 = 跟随模板）。"
                : "思考深度只能是 none / low / medium / high（或留空 = 不写）。";
            return false;
        }

        // GPU：留空 = 引擎自行选卡；0 = 单卡；0,2 = 多卡
        var gpu = s.Gpu.Trim();
        if (gpu.Length == 0) node.Remove("gpu");
        else if (gpu.Contains(',')) node["gpu"] = gpu;
        else if (int.TryParse(gpu, out var gi) && gi >= 0) node["gpu"] = gi;
        else { error = "指定显卡：留空、一个编号（0）或逗号分隔的多个（0,2）。"; return false; }
        if (gpu.Contains(','))
        {
            if (s.LayerSplit.Trim().Length > 0) node["layer_split"] = s.LayerSplit.Trim();
            else node.Remove("layer_split");
        }
        else node.Remove("layer_split");

        node["port"] = port;
        if (s.Host.Trim().Length > 0) node["host"] = s.Host.Trim(); else node.Remove("host");
        // 并发数（0.1.66）：写配置顶层的 parallel（官方 CLI 的 --parallel 同义），服务端再翻成引擎的 --batch N；
        // 直接写 args 会绕过服务端按显存/层拆分的收敛与日志说明。留空 = 不写这一键（= 一次一条）。
        var parallel = s.Parallel.Trim();
        if (parallel.Length == 0) node.Remove("parallel");
        else if (int.TryParse(parallel, out var par) && par >= 1) node["parallel"] = par;
        else { error = "并发数必须是 >= 1 的整数；留空 = 不写（引擎按一次一条）。"; return false; }
        // 界面已去掉 API 密钥字段：填了才写，留空则保留 config 里原有的（不主动删）
        if (s.ApiKey.Trim().Length > 0) node["api_key"] = s.ApiKey;
        // 服务对外宣告的模型名：客户端 API 里的 model 字段就是它（留空 = 保留 config 原本的）
        if (s.ApiModel.Trim().Length > 0) node["model_name"] = s.ApiModel.Trim();

        // 引擎参数：丢掉壳要接管的那些（值和布尔两种），再按当前界面追加
        var src = (node["args"] as JsonArray)?.Select(x => x?.GetValue<string>() ?? "").ToList() ?? new List<string>();
        // C（2026-10-22，DEC-205）：手加键插在"读模板"之后、"删壳接管 flag"之前（方案 §2.1）——
        // 位置就是它的语义：先让用户那层把模板补齐，再让界面把壳接管的那批盖回去（界面唯一真相，C1）。
        // 2026-10-22 第二版（DEC-207）：手加键不再是独立文件；第三版（DEC-210）起住
        // `strata_models.ini` 该段的 `Args1..ArgsN`（一行一个 token）。
        // 读不到 = 静默（规则③）；读坏了 = 按空 + 一条点名（规则②）；合并确实动了才写来源摘要（C2）。
        var noteSink = notes ?? new List<string>();
        var extraName = ModelParamsFileName + " 的 args 块（" + s.Model + "）";
        var extraArgs = ReadExtraArgsForTag(s.Model, noteSink);
        var effectiveSrc = src;
        if (extraArgs.Count > 0)
        {
            var mergeNotes = new List<string>();
            effectiveSrc = MergeExtraArgs(src, extraArgs, extraName, mergeNotes, out var ignored);
            noteSink.Add($"合并 {CountArgEntries(extraArgs)} 条手加键（其中 {ignored} 条被忽略）：{extraName}");
            noteSink.AddRange(mergeNotes);
        }
        var kept = new List<string>();
        for (int i = 0; i < effectiveSrc.Count; i++)
        {
            var a = effectiveSrc[i];
            if (BoolFlags.Contains(a)) continue;
            if (ValueFlags.Contains(a)) { i++; continue; }
            kept.Add(a);
        }
        kept.Add("--expert-cache"); kept.Add(s.ExpertCache.Trim());
        kept.Add("--prefill"); kept.Add(s.Prefill.Trim());
        kept.Add("--spec"); kept.Add(s.Spec.Trim());
        kept.Add("--spec-min-p"); kept.Add(s.SpecMinP.Trim());
        kept.Add("--max-context"); kept.Add(ctx.ToString());
        // DEC-097④：上下文超过训练长度 → 自动补 rope（yarn + 因子），回到训练长度以内就把这两枚摘掉。
        // 界面上不该再多两格：这两枚从来不是独立旋钮，它是「上下文」这个数的机械后果（写坏 = 拿没扩展的角度跑 2 倍长度）。
        // 训练长度照旧只从**模板**反推（`src`）：覆盖层插不进这两枚（都是壳接管的，写了也会被丢弃，方案 §5 坑 4）。
        var rope = RopeFor(TrainedContextOf(src), ctx);
        if (rope is not null)
        {
            kept.Add("--rope-scaling"); kept.Add(rope.Value.Mode);
            kept.Add("--rope-scale"); kept.Add(rope.Value.Factor);
            // DEC-098④ 续：同一个触发条件再补一枚 `fit_max_tokens`。超训练长度跑的就是"长提示 + 大 max_tokens"
            // 那种请求，而引擎默认对装不下的 max_tokens **直接回 400**（serve/server.py：`or add "fit_max_tokens": true`）；
            // 他那份 512K 实测里三件候选全都开了它（截断到装得下的量，而不是让客户端吃一个 400）。
            // **模板里写过就照模板的**（true / false 都尊重）：不想被悄悄截短就在
            // <Strata 目录>\strata-<tag>.json 里加 "fit_max_tokens": false —— 那份是他人手编的、壳只读。
            // 物化每次都是从模板全量重建，所以回到训练长度以内时这一枚自然消失，不会留下上一次的 true。
            if (node["fit_max_tokens"] is null) node["fit_max_tokens"] = true;
        }
        if (ctx > 8192) { kept.Add("--kv"); kept.Add(s.Kv.Trim()); }
        if (s.KvResident) { kept.Add("--kv-resident"); kept.Add("32768"); }
        // （原来这里按 s.LowRam 追加 --mmap-experts：2026-10-04 DEC-075 整链删除——配置 args 自带则原样透传）

        var vision = s.Vision;
        if (vision != "none")
        {
            if (node["vision"] is not JsonObject v)
            { error = $"模型 {s.Model} 的配置里没有视觉块，无法开启视觉；请跑 SETUP 开启，或把视觉设为「关闭」。"; return false; }
            v["gpu"] = vision == "gpu";
            v["max_tokens"] = vision == "gpu" ? 1024 : 300;
            if (vision == "cpu") v["threads"] = Math.Max(1, Environment.ProcessorCount / 2);
            else v.Remove("threads");
            kept.Add("--vision");
            kept.Add("--vram-reserve-mib");
            kept.Add(reserve.ToString());
        }
        else node.Remove("vision");

        foreach (var extra in s.ExtraArgs.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            kept.Add(extra);

        var arr = new JsonArray();
        foreach (var x in kept) arr.Add(JsonValue.Create(x));
        node["args"] = arr;

        // 本机修复相关环境变量：经 config 的 env 传给引擎（serve/server.py 的 child_env）。
        // STRATA_ARENA_PIN_GIB（2026-10-03，DEC-036）：**留空 = 沿用配置里的值（不删）**——0.1.35 起本机
        // WDDM 修复就写在配置的 env 里（官方机制），壳绝不能把它抹掉；填了值才覆盖（8 = 应急降级；0/auto ≈ 不设限，勿用）。
        var env = node["env"] as JsonObject ?? new JsonObject();
        if (s.ArenaPinGib.Trim().Length > 0) env["STRATA_ARENA_PIN_GIB"] = s.ArenaPinGib.Trim();
        if (s.HeadLate) env["STRATA_HEAD_LATE"] = "1";
        else env.Remove("STRATA_HEAD_LATE");
        if (env.Count > 0) node["env"] = env; else node.Remove("env");

        // DEC-236：qwen4_loop 三态。模板那一份从 node 读（壳只读家底、不写回），这里只改**内存里的产物**：
        // off = 删键（拨关就不要 Loop，即使模板写了）；on = 写路径（模板有就沿用，没有按标准落点推）；
        // 空 = 一个字不动（模板有就带、没有就不带 —— 他的配置加了键就天然生效）。
        if (IsQwen4LoopModel(s.Model))
        {
            var templateLoop = node["qwen4_loop"]?.GetValue<string>() ?? "";
            var loopPath = Qwen4LoopPathForMaterialize(s, templateLoop, out var removeLoop);
            if (removeLoop) node.Remove("qwen4_loop");
            else if (loopPath is not null) node["qwen4_loop"] = loopPath;
            // 同族的 loop_direct_t1 是 SETUP 的策略键（他那份配置里从未出现），壳一律不碰。
        }

        // 思考档位落点（DEC-237）：qwen4 走配置顶层 effort（off/low/high/xhigh），**不写** reasoning_effort ——
        // 服务端 `cfg["reasoning_effort"] = effort_default(cfg)` 一见这个键就返回 None（effort 被压掉），
        // 所以 qwen4 若还写 shared-settings，界面选的档位会被静默吞掉。留空 = 两个键都不动 = 跟随模板。
        // 别族照旧：写 shared-settings 的 reasoning_effort（聊天页 Thinking 同款，填了会盖掉聊天页的临时选择）。
        // 必须在 File.WriteAllText(effPath, node) **之前**改 node —— 产物是这一刻一次性序列化的。
        string sharedDst = "";
        if (effort.Length > 0)
        {
            if (q4Effort) { node["effort"] = effort; node.Remove("reasoning_effort"); }
            else sharedDst = SharedSettingsPath(s.Model);
        }

        try
        {
            var dir = RunProductDir();     // DEC-208：产物与伴生文件住 data\config\strata\run\
            Directory.CreateDirectory(dir);
            effPath = EffectiveConfigPath(s.Model);
            File.WriteAllText(effPath, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                new System.Text.UTF8Encoding(false));
            // 网页里的 Chat 设置存在 config 同名的 .shared-settings.json：第一次接过来，免得用户的偏好丢失。
            // 位置必须与产物**同一个目录**（server.py:7086 按 --config 去扩展名派生），所以同用 RunProductDir()。
            var sharedSrc = Path.Combine(s.Root, "strata-" + s.Model + ".shared-settings.json");
            var sharedCopyDst = SharedSettingsPath(s.Model);
            if (File.Exists(sharedSrc) && !File.Exists(sharedCopyDst)) File.Copy(sharedSrc, sharedCopyDst, false);
            if (sharedDst.Length > 0) MergeSharedReasoningEffort(sharedDst, effort);
        }
        catch (Exception ex) { error = "写入运行配置失败: " + ex.Message; return false; }
        return true;
    }

    // 把共享默认思考档并进 <configStem>.shared-settings.json（2026-10-04）：读旧的（坏 JSON 当空重来）→ 设键 → 写回。
    // 单独抽成静态的原因：自检能拿临时文件把四种情形（没有文件 / 保留别的键 / 覆盖旧值 / 坏文件重来）全断言一遍，
    // 不碰真实运行目录里的任何东西。
    internal static void MergeSharedReasoningEffort(string sharedPath, string level)
    {
        JsonObject shared;
        try
        {
            shared = File.Exists(sharedPath)
                ? JsonNode.Parse(File.ReadAllText(sharedPath)) as JsonObject ?? new JsonObject()
                : new JsonObject();
        }
        catch { shared = new JsonObject(); }   // 坏文件按空重来（服务端读它本来也是"读不了就当没有"）
        shared["reasoning_effort"] = level;
        File.WriteAllText(sharedPath, shared.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            new System.Text.UTF8Encoding(false));
    }

    // 让用户用官方 SETUP 装/配另一个模型（壳不接管几十 GB 的下载流程）。
    // 2026-10-02（DEC-033）：重扫从「启停服务」改挂到这里——SETUP 窗一关就自动重扫，
    // 新模型不用再靠"装完来回启停一次服务"拾取；原来那句"装完回来展开下拉会重扫"早已不成立（DEC-015 删了展开重扫）。
    // 2026-11-24（DEC-229）：新布局没有根 START-HERE.bat，入口改 `terminal\setup.py --setup`（cwd = terminal，
    // 与官方 bat 里的 cd 一致）；旧布局仍走 START-HERE.bat。两条都用 cmd /c call 起，弹独立的控制台窗。
    internal void RunSetup()
    {
        var s = CollectSettings();
        var layout = StrataLayout.Resolve(s.Root);
        string what;
        var psi = new ProcessStartInfo("cmd.exe")
        {
            WorkingDirectory = layout.SetupWorkingDir,
            UseShellExecute = false,
            CreateNoWindow = false,
        };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("call");
        if (layout.SetupIsPython)
        {
            if (layout.Python.Length == 0)
            {
                Dialogs.Message(this, "找不到 Python 环境",
                    "找不到：\n  " + string.Join("\n  ", StrataLayout.PythonCandidates(s.Root)),
                    "Strata 目录对不对？到设置页「Strata」节里核对。", danger: true);
                return;
            }
            psi.ArgumentList.Add(layout.Python);
            psi.ArgumentList.Add(layout.SetupEntry);
            what = "terminal\\setup.py --setup";
        }
        else
        {
            if (!File.Exists(layout.SetupEntry))
            {
                Dialogs.Message(this, "找不到 SETUP", "找不到 " + layout.SetupEntry,
                    "Strata 目录对不对？到设置页「Strata」节里核对。", danger: true);
                return;
            }
            psi.ArgumentList.Add(layout.SetupEntry);
            what = "START-HERE.bat --setup";
        }
        psi.ArgumentList.Add("--setup");
        LogS("$ 打开 SETUP（" + what + "）：按提示回答问题；关掉 SETUP 窗口后会自动重扫模型");
        try
        {
            var p = Process.Start(psi);
            if (p is not null)
            {
                p.EnableRaisingEvents = true;
                p.Exited += (_, _) =>
                {
                    try
                    {
                        BeginInvoke(new Action(() =>
                        {
                            if (IsDisposed) return;
                            LogS("SETUP 窗口已关闭：重新扫描模型");
                            RefreshModels();
                        }));
                    }
                    catch { /* 窗口已销毁 */ }
                };
            }
        }
        catch (Exception ex) { LogS("打开 SETUP 失败: " + ex.Message); }
    }

}
