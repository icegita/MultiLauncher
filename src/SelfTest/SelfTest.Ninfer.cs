using System.Text;
namespace MultiLauncher;

// 用例 7f：Ninfer（DEC-096 第三个模块）—— 家底层纯函数 + 起前护栏 + 一句话状态 + 方块/格子/端口那一族。
// 2026-10-15 从 RunBody 整体搬出，块内一行未改。
internal static partial class SelfTest
{
    internal static void NinferChecks()
    {
            // --- 用例 7f：Ninfer（DEC-096 第三个模块）—— 家底层纯函数 + 起前护栏 + 一句话状态 =====
            {
                const string Wn = NinferIni.BackendWin, S = NinferIni.BackendWsl;   // S 仅剩常量本体；WSL 行为断言已随后端移除

                // ① argv 的拆与装：模板里已有的旗标**在原位置换值**（顺序不变）、没有的追加末尾、留空 = 摘掉
                var t0 = "--max-context 262144 --kv-dtype k8v4 --spec dflash2 --lm-head-draft";
                var r1 = NinferIni.Rewrite(t0, new[] { new NinferIni.Edit("kv-dtype", "int8", false) }, out int c1);
                Check("Ninfer argv：改一枚只动那一处，顺序与其余旗标一个字不变",
                    r1 == "--max-context 262144 --kv-dtype int8 --spec dflash2 --lm-head-draft" && c1 == 1, r1);
                var r2 = NinferIni.Rewrite(t0, new[] { new NinferIni.Edit("kv-dtype", "k8v4", false) }, out int c2);
                Check("Ninfer argv：值本来就一样 → changed=0（「打开看看、点保存」不许污染文件）",
                    c2 == 0 && r2 == t0, c2 + "｜" + r2);
                var r3 = NinferIni.Rewrite(t0, new[] { new NinferIni.Edit("kv-dtype", "", false) }, out int c3);
                Check("Ninfer argv：留空 = 把这枚旗标连同它的值一起摘掉",
                    r3 == "--max-context 262144 --spec dflash2 --lm-head-draft" && c3 == 1, r3);
                var r4 = NinferIni.Rewrite(t0, new[] { new NinferIni.Edit("lm-head-draft", "", true) }, out int c4);
                Check("Ninfer argv：布尔关档 = 从命令行里消失（没有值，只认在不在）",
                    !r4.Contains("--lm-head-draft") && c4 == 1, r4);
                var r5 = NinferIni.Rewrite(t0, new[] { new NinferIni.Edit("top-k", "20", false) }, out int c5);
                Check("Ninfer argv：模板里没有而界面给了值 = 追加到末尾",
                    r5.EndsWith("--top-k 20") && c5 == 1, r5);

                // ② 起服务那条路（支点 B1）：先摘壳管理的旗标再按界面值追加；**界面上没格子的带值旗标原样透传**
                var built = NinferIni.Build(t0 + " --max-concurrency 1 --prefill-chunk 4096",
                    MainForm.UiFlagsFor(Wn).ToList(),
                    new[] { new NinferIni.Edit("kv-dtype", "bf16", false), new NinferIni.Edit("max-context", "", false) },
                    new[] { ("model-id", "qwen3.8-27b-gsq-iq3s"), ("host", "0.0.0.0"), ("port", "8069") });
                // DEC-138（E-1）：这条原来写成「A && B && C || (D && E)」—— `&&` 优先于 `||`，
                // 于是只要 `--model-id` 与 `--port` 在串里**任意位置**出现过就绿，"摘模板旗标 / 界面值覆盖 / 三枚排末尾"
                // 三条一个都没守住。拆成三条各判各的（判据内容一字未改，只是不再互相顶缸）。
                Check("DEC-107/E-1 界面值覆盖：摘掉「这一侧有格子」的旗标、按界面上的值重加（bf16 进来、段里的 max-context 不许留在串里）",
                    built.Contains("--kv-dtype bf16") && !built.Contains("--max-context"), built);
                Check("DEC-107/E-1 壳定那三枚恒摘恒加，且**排在末尾**（件是位置参数、旗标在后才有意义）",
                    built.EndsWith("--model-id qwen3.8-27b-gsq-iq3s --host 0.0.0.0 --port 8069"), built);
                Check("DEC-107/E-1 反面：那三枚不许在串里别处再出现一次（旧写法 `Contains(...)||Contains(...)` 就是被这条抓住的）",
                    System.Text.RegularExpressions.Regex.Matches(built, "--model-id").Count == 1
                    && System.Text.RegularExpressions.Regex.Matches(built, "--port").Count == 1, built);
                Check("Ninfer 命令行：WIN 不给格的那几枚（并发数 / 状态槽数 / 排队两枚）照旧透传 —— 摘了就等于把「环硬拒 mc>1」那条护栏自己拆掉",
                    built.Contains("--max-concurrency 1") && !built.Contains("--prefill-chunk"), built);
                // DEC-187：`gpu-need-gib` 是壳自己的键（那一件的显存估算覆盖值），不是引擎旗标 —— 进命令行就是 unknown argument
                var needArgv = NinferIni.KeysToArgv(new[]
                {
                    new KeyValuePair<string, string>("backend", "win"),
                    new KeyValuePair<string, string>("gpu-need-gib", "22.3"),
                    new KeyValuePair<string, string>("max-context", "262144"),
                });
                Check("DEC-187 壳自己的键 gpu-need-gib 不进命令行（与 backend / file / args 同一类：文件里有、argv 里没有）",
                    !needArgv.Contains("gpu-need-gib") && needArgv == "--max-context 262144", needArgv);

                // ============ DEC-136（审查清单 M3 那一批）：形状漏洞各钉一面 ============
                // C-2：段里"有旗标没值"以前让「保存」在 UI 线程上抛 IndexOutOfRangeException
                var bare = "";
                bool threw = false;
                try { bare = NinferIni.Rewrite("--max-context 8192 --top-k",
                        new[] { new NinferIni.Edit("top-k", "20", false) }, out _); }
                catch (Exception ex) { threw = true; bare = ex.GetType().Name; }
                Check("DEC-136 C-2 Rewrite：旗标排在段尾（后面没有值）也不抛，值就地补在它后面",
                    !threw && bare == "--max-context 8192 --top-k 20", bare);
                Check("DEC-136 C-2 KeysToArgv：非布尔而值空 = 整枚不发（发了就是裸 token，BUG-041 那个形状的镜像）",
                    NinferIni.KeysToArgv(new[] { new KeyValuePair<string, string>("top-k", "") }) == ""
                    && NinferIni.KeysToArgv(new[] { new KeyValuePair<string, string>("top-k", "20") }) == "--top-k 20",
                    NinferIni.KeysToArgv(new[] { new KeyValuePair<string, string>("top-k", "") }));
                // C-4：布尔读侧以前完全忽略值 —— 他照 llama 侧的习惯写 `vision = false` 会被折成「开」（视觉真被起，约 0.6 GiB）
                Check("DEC-136 C-4 KeysToArgv：布尔认假值表（false/0/no/off = 不发这枚；空值仍算开 = 摊平出来的形状）",
                    !NinferIni.KeysToArgv(new[] { new KeyValuePair<string, string>("vision", "false") }).Contains("--vision")
                    && !NinferIni.KeysToArgv(new[] { new KeyValuePair<string, string>("vision", "0") }).Contains("--vision")
                    && NinferIni.KeysToArgv(new[] { new KeyValuePair<string, string>("vision", "true") }).Contains("--vision")
                    && NinferIni.KeysToArgv(new[] { new KeyValuePair<string, string>("vision", "") }).Contains("--vision"),
                    NinferIni.KeysToArgv(new[] { new KeyValuePair<string, string>("vision", "false") }));
                // C-8：Build 以前对布尔"一律摘掉再按界面追加"，WIN 段里的 WSL-only 布尔被摘了就没人加回来
                var winFlags = MainForm.UiFlagsFor(Wn).ToList();
                var boolPassthrough = NinferIni.Build("--vision --max-context 8192", winFlags,
                    new NinferIni.Edit[0], new[] { ("model-id", "x"), ("host", "0.0.0.0"), ("port", "8069") });
                Check("DEC-136 C-8 Build：这一侧没格子的布尔原样透传（文件里在 = 命令行也在，不再出现三处各说一话）",
                    boolPassthrough.Contains("--vision"), boolPassthrough);
                // C-1 的两面判据要真走 `NinferPreflight`（实例方法），挪到下面那块有 form 的用例里
                //（DEC-136 C-1：禁用旗标以前判段里的模板，附加参数挂在实际 argv 末尾 = 正好是它的盲区）
                // C-10：公开口填到顶格时内部口算出 65536 还被当合法值写盘
                var edgePort = MainForm.NinferPortChoose(65535, "", 8078, 8079, 0, 0, 0);
                Check("DEC-136 C-10 公开口 = 65535 时内部口仍夹在 1-65535（旧写法退回的就是那个越界值，日志还自称在范围内）",
                    edgePort is >= 1 and <= 65535 && edgePort != 65535, edgePort.ToString());

                // ③ 空白思考档在两代不是同一件事（原型对照表第 18 问）：WSL 空白 = 写 --no-thinking，WIN 空白 = 不写字
                var ws = new Settings { NinferEffort = "", NinferPool = "55296" };
                Check("Ninfer 思考档：空白档不写 --no-thinking（2026-12-16 起单后端 WIN 口径）",
                    MainForm.NinferNoThinkingValue(ws, S) == "" && MainForm.NinferNoThinkingValue(ws, Wn) == "",
                    MainForm.NinferNoThinkingValue(ws, S) + "/" + MainForm.NinferNoThinkingValue(ws, Wn));
                Check("Ninfer 思考档：填了档位就不再给 --no-thinking（两枚互斥由这一处说了算）",
                    MainForm.NinferNoThinkingValue(new Settings { NinferEffort = "medium" }, S) == "");

                // ④ 起前护栏（DEC-088：非法值不改界面，改成"起前拒绝并说明"）——逐条都必须是拒绝而不是放行
                Check("Ninfer 护栏：设备池 auto 与 <17,920 拒绝（超池逐字节重发会把实例打砖）",
                    NinferIni.ValueProblem("kv-capacity", "auto", Wn) is not null
                    && NinferIni.ValueProblem("kv-capacity", "17919", Wn) is not null
                    && NinferIni.ValueProblem("kv-capacity", "17920", Wn) is null);
                Check("Ninfer 护栏：共享前缀非 0 / 预填充 >4096 / 主机缓存 >16384 一律拒绝（只 WIN 那代有这三档上限）",
                    NinferIni.ValueProblem("max-shared-prefixes", "1", Wn) is not null
                    && NinferIni.ValueProblem("max-shared-prefixes", "0", Wn) is null
                    && NinferIni.ValueProblem("prefill-chunk", "4097", Wn) is not null
                    && NinferIni.ValueProblem("host-kv-mib", "16385", Wn) is not null);
                Check("Ninfer 护栏：留空 = 不写这枚旗标 = 用引擎默认（一律放行，别把留空当非法）",
                    NinferIni.ValueProblem("max-context", "", Wn) is null && NinferIni.ValueProblem("spec", "", Wn) is null);
                Check("Ninfer 护栏：行粒度 KV 认得 rk* 那一族与 int8/fp8，k8v4/bf16 不算（swift 件×行粒度 = 静默答错）",
                    NinferIni.IsRowGranularKv("rk4v4-e8") && NinferIni.IsRowGranularKv("int8")
                    && !NinferIni.IsRowGranularKv("k8v4") && !NinferIni.IsRowGranularKv("bf16"));
                Check("Ninfer 护栏：spec 表外的值按后端拒（WSL 选 dflash2 / WIN 选 dflash = 件里没那个头 = FATAL missing component）",
                    NinferIni.ValueProblem("spec", "dflash2", S) is null && NinferIni.ValueProblem("spec", "mtp", S) is null
                    // DEC-187：WIN 那代补进 mtp（Coder390 那两件带的是 MTP 头，2026-10-17 本机跑通），dflash2 照旧在
                    && NinferIni.ValueProblem("spec", "mtp", Wn) is null && NinferIni.ValueProblem("spec", "dflash2", Wn) is null
                    && NinferIni.ValueProblem("spec", "dflash", Wn) is not null);
                var math = NinferIni.HostPages("262144", "55296", "16384", "k8v4");
                Check("Ninfer 起前算数：256K 上下文 + 55,296 池 + 16 GiB 主机缓存 = 够（包文档那两个换算）",
                    math.Checked && math.HaveHostKib >= math.NeedHostKib, math.Text);
                var math2 = NinferIni.HostPages("262144", "55296", "1024", "k8v4");
                Check("Ninfer 起前算数：主机缓存只给 1 GiB = 不够，起之前就拒绝（省一次冷起 + 一行 FATAL）",
                    math2.Checked && math2.HaveHostKib < math2.NeedHostKib, math2.Text);
                Check("Ninfer 起前算数：表外精度档按「没这条校验」通过，不拿猜出来的数拦人（DEC-067 口径）",
                    !NinferIni.HostPages("262144", "55296", "1", "rk4v4-e8").Checked);
                Check("Ninfer 段判据：model-id 两两不同名（同名 = 引擎静默命中第一个 = 起错件）与段名可用性",
                    NinferIni.DuplicateModelIds(new[] { new NinferIni.Section { Name = "a" }, new NinferIni.Section { Name = "A" } }) == "A"
                    && NinferIni.DuplicateModelIds(new[] { new NinferIni.Section { Name = "a" }, new NinferIni.Section { Name = "b" } }) is null
                    && !NinferIni.UsableSectionName("带 空格") && NinferIni.UsableSectionName("qwen3.8-27b-wsl"));
                // 包文档点名的禁用旗标：出现在模板里 = 拒绝启动，别"顺手剥掉"继续跑
                var banned = NinferIni.FindBanned(NinferIni.Split("--disk-cache 8 --disk-kv-mib 4096 --max-context 262144"));
                Check("Ninfer 禁用旗标：--disk-cache（这代根本不存在）与 --disk-kv-*（预分配整块文件）都点名",
                    banned.Count == 2 && banned.Contains("--disk-cache") && banned.Contains("--disk-kv-mib"),
                    string.Join(" / ", banned));

                // ⑤ 端口：内部口留空 = 公开口 + 1，还要避开另两模块的内部口与**实际占用**；wslrelay 代绑不算撞车
                Check("Ninfer 端口：留空 = 公开 + 1，撞了另两模块的内部口就一级一级往上让（公开口只有一个，谁也不能抢）",
                    MainForm.NinferPortChoose(8068, "", 8069, 8070, 0, 0, 0) == 8071
                    && MainForm.NinferPortChoose(8068, "8068", 8069, 8070, 0, 0, 0) == 8071   // 填了公开口自己 = 让开
                    && MainForm.NinferPortChoose(8068, "1", 1, 2, 0, 0, 0) == 8070,           // 撞 Strata 又撞 llama → 让到公开 + 2
                    MainForm.NinferPortChoose(8068, "", 8069, 8070, 0, 0, 0).ToString());
                Check("Ninfer 端口：实际占用也避让（网关/服务改过端口要下次启动才让出；wslrelay 代绑不在这三个数里 = 不算撞车）",
                    MainForm.NinferPortChoose(8068, "", 8069, 8071, 8070, 0, 0) == 8072
                    && MainForm.NinferPortChoose(8068, "8070", 8069, 8071, 8070, 0, 0) == 8072
                    && MainForm.NinferPortChoose(8068, "8070", 8069, 8071, 0, 0, 0) == 8070);  // 没人占着就用它
                Check("Ninfer 端口：改值确认只认「合法且真变了」（取消 = 文本回滚 + 不标脏，DEC-091）",
                    MainForm.PortChangeNeedsConfirm("8068", "8078")
                    && !MainForm.PortChangeNeedsConfirm("8068", "8068")
                    && !MainForm.PortChangeNeedsConfirm("8068", "abc")
                    && !MainForm.PortChangeNeedsConfirm("8068", "70000")
                    && !MainForm.PortChangeNeedsConfirm("8068", "  "));

                // ⑥ 就绪 marker（§4 实测表）：形 `listening on http://0.0.0.0:8068 | model <对外名> | auth disabled`
                //    —— **IP 与模型名都不能进匹配串**，只认前半句 + 那个端口
                Check("Ninfer 就绪行：0.0.0.0 + 任意模型名都认（IP 与模型名不进判据）",
                    MainForm.NinferReadyMarker("2026-10-06 01:20:25.955 I listening on http://0.0.0.0:8068 | model qwen3.8-27b-gsq-iq3s | auth disabled", 8068)
                    && MainForm.NinferReadyMarker("listening on http://127.0.0.1:8069", 8069));
                Check("Ninfer 就绪行：端口不对 / 只是别的日志 → 不算就绪（别把模型名里的数字当端口）",
                    !MainForm.NinferReadyMarker("listening on http://0.0.0.0:8069 | model x", 8068)
                    && !MainForm.NinferReadyMarker("loading model 8068 tokens", 8068)
                    && !MainForm.NinferReadyMarker("", 8068));

                // ⑦ 灯态与按钮文字：与另两页同一句话（DEC-055 那条一致性判据现在管三页）
                var nIdle = MainForm.NinferLight(false, false, false, false, true, 8068);
                var sIdle = MainForm.StrataLight(false, false, false, false, true, 8068);
                var lIdle = MainForm.LlamaLight(false, "", true, false, 8068);
                Check("Ninfer 灯：待机那一句与 Strata/llama 一字不差（DEC-055/082/107「待机 · 模型未加载 · 端口 X」）",
                    nIdle.Desc == sIdle.desc && nIdle.Desc == lIdle.desc && nIdle.State == MainForm.LightState.Orange,
                    nIdle.Desc + " / " + sIdle.desc + " / " + lIdle.desc);
                Check("Ninfer 灯：只有两态动作没有重载 —— 起停按钮与模型行按钮的措辞各归各",
                    MainForm.StartStopTextForNinfer(true, false, false) == "停止"
                    && MainForm.StartStopTextForNinfer(false, false, true) == "停止"      // 2026-10-15：三档统一「停止」（原「停止网关」）
                    && MainForm.StartStopTextForNinfer(false, false, false) == "启动"
                    && MainForm.ModelActionTextForNinfer("", false) == "加载"
                    && MainForm.ModelActionTextForNinfer("", true) == "卸载"
                    && MainForm.ModelActionTextForNinfer("加载中…", true) == "加载中…");
                Check("Ninfer 灯：失败优先于一切，外部服务单独一句（不是本壳拉起的不能说成在跑）",
                    MainForm.NinferLight(true, true, true, true, true, 1).State == MainForm.LightState.Red
                    && MainForm.NinferLight(false, false, false, true, false, 8068).Desc.Contains("外部"));

                // ⑧ 后端方块（DEC-087 形④ / DEC-089 单枚只画那一枚）
                Check("Ninfer 格子表：WIN 不给并发数那一格（环架构级硬拒 mc>1，给格子 = 给陷阱），WSL 不给主机缓存与采样四项",
                    !MainForm.FlagShown("max-concurrency", Wn) && !MainForm.FlagShown("max-concurrency", S)
                    && MainForm.FlagShown("host-kv-mib", S) && MainForm.FlagShown("host-kv-mib", Wn)
                    && MainForm.FlagShown("temperature", S) && MainForm.FlagShown("temperature", Wn)
                    && !MainForm.FlagShown("vision", Wn) && !MainForm.FlagShown("vision", S)
                    && MainForm.FlagShown("max-context", Wn) && MainForm.FlagShown("max-context", S));

                // ⑨ 网关那一头：/v1/models 要列**全部三件**（与 Strata"只列已就绪"相反），owned_by = ninfer
                var three = new[]
                {
                    new ModelEntry("qwen3.8-27b-wsl", "", "x", true, "") { Backend = ModelEntry.BackendNinfer },
                    new ModelEntry("qwen3.8-27b-gsq-iq3s", "", "y", false, "件不存在") { Backend = ModelEntry.BackendNinfer },
                    new ModelEntry("qwen3.8-27b-swift-iq3s", "", "z", true, "") { Backend = ModelEntry.BackendNinfer },
                };
                var mj = MainForm.BuildNinferModelsJson(three);
                Check("Ninfer 网关：/v1/models 列全三件（未就绪的那件也要看得见，否则客户端切会话被引擎秒拒 404）",
                    mj.Contains("qwen3.8-27b-wsl") && mj.Contains("qwen3.8-27b-gsq-iq3s") && mj.Contains("qwen3.8-27b-swift-iq3s")
                    && mj.Contains("\"owned_by\":\"ninfer\"") && !mj.Contains("\"owned_by\":\"strata\""), mj);
                Check("Ninfer 外部实例按形状认（同族指纹：owned_by=ninfer，不能只看 200）",
                    MainForm.LooksLikeNinferModelsList(mj)
                    && !MainForm.LooksLikeNinferModelsList("{\"data\":[{\"id\":\"a\",\"owned_by\":\"llamacpp\"}]}")
                    && !MainForm.LooksLikeNinferModelsList("not json"));

                // ⑩ 显存账与"判不了就不判"（全项目第一条 nvidia-smi 判据）
                Check("Ninfer 显存账 = 权重 + 设备池那一档（DEC-156：不再加 0.5 GiB 余量；表外精度按 k8v4 那档估）",
                    MainForm.NinferGpuNeedGiB(14L * 1073741824, 55296, "k8v4") == Math.Round(14.0 + 55296 * 132.0 / 1048576, 1)
                    && MainForm.NinferGpuNeedGiB(0, 0, "k8v4") == 15.5
                    && MainForm.NinferGpuNeedGiB(14L * 1073741824, 262144, "rk4v4-e8")
                       < MainForm.NinferGpuNeedGiB(14L * 1073741824, 262144, "k8v4"));
                Check("显存互斥：排队超时默认 300 秒、可配到 600，表外值回默认（DEC-083 第 6 条；DEC-157 起三模块共用）",
                    MainForm.GpuWakeWaitSeconds("") == 300
                    && MainForm.GpuWakeWaitSeconds("600") == 600
                    && MainForm.GpuWakeWaitSeconds("5") == 300
                    && MainForm.GpuWakeWaitSeconds("9999") == 300);
                Check("显存互斥处理那一格只认两个词（DEC-097② 撤了 off；填错 = 排队那一档静默失效，保存时就拦）",
                    MainForm.GpuMutexProblem(new Settings { GpuMutex = "queue" }) is null
                    && MainForm.GpuMutexProblem(new Settings { GpuMutex = " QUEUE " }) is null
                    && MainForm.GpuMutexProblem(new Settings { GpuMutex = "off" }) is not null
                    && MainForm.GpuMutexProblem(new Settings { GpuMutex = "wait" }) is not null);
                Check("显存互斥：旧 ini 里残留的 off 在读取侧兜成 queue（护栏不许因为改档而静默失效）",
                    MainForm.GpuMutexMode(new Settings { GpuMutex = "off" }) == "queue"
                    && MainForm.GpuMutexMode(new Settings { GpuMutex = "" }) == "queue"
                    && MainForm.GpuMutexMode(new Settings { GpuMutex = "REJECT" }) == "reject");
                // ============ DEC-159 第 2 条：那枚"排队上限"不再与网关写死的 300 秒打架 ============
                Check("DEC-159 网关等这一次唤醒的总时限跟着排队上限走（30→300 不动历史值、300→360、600→660；点名那句 504 从此到得了客户端）",
                    MainForm.GatewayWakeTimeoutSeconds(30) == 300
                    && MainForm.GatewayWakeTimeoutSeconds(300) == 360
                    && MainForm.GatewayWakeTimeoutSeconds(600) == 660
                    && MainForm.GatewayWakeTimeoutSeconds(0) == 300);
                Check("DEC-159 那枚 300 秒只留一个家：StartGateway 不许再写死 FromSeconds(300)（钉住 = 以后谁改回写死，那一档又静默失效）",
                    CodeHits("TimeSpan.FromSeconds(30" + "0),") is -1 or 0,
                    "命中 " + CodeHits("TimeSpan.FromSeconds(30" + "0),"));
                Check("DEC-159「排队等显存上限(秒)」只认 30~600 的整数，表外值在设置页保存时就拦下（口径同「显存互斥处理」：填错不许静默回默认）",
                    MainForm.GpuWakeWaitProblem(new Settings { GpuWakeWaitSec = "300" }) is null
                    && MainForm.GpuWakeWaitProblem(new Settings { GpuWakeWaitSec = " 45 " }) is null
                    && MainForm.GpuWakeWaitProblem(new Settings { GpuWakeWaitSec = "600" }) is null
                    && MainForm.GpuWakeWaitProblem(new Settings { GpuWakeWaitSec = "29" }) is not null
                    && MainForm.GpuWakeWaitProblem(new Settings { GpuWakeWaitSec = "601" }) is not null
                    && MainForm.GpuWakeWaitProblem(new Settings { GpuWakeWaitSec = "" }) is not null
                    && MainForm.GpuWakeWaitProblem(new Settings { GpuWakeWaitSec = "一分钟" }) is not null);
                // ============ DEC-159 第 1 条：起不来的一句话按**入口**分落点（远端那一击不许弹模态）============
                {
                    // 真入口（DEC-126 那条硬规矩：走真路径先喂样本 —— 这里喂的是"起不来"那两句本身）
                    var att0 = Dialogs.AttemptsForTest;
                    using var fModal = new MainForm();
                    fModal.FailNinferForTest("自检 · 手动那一击", "这一句该弹框（点了必须有看得见的落点）。", modal: true);
                    var manualTries = Dialogs.AttemptsForTest - att0;
                    var manualTitle = Dialogs.LastTitleForTest;
                    var att1 = Dialogs.AttemptsForTest;
                    fModal.FailNinferForTest("自检 · 唤醒那一击", "这一句该只进日志并原样回客户端。", modal: false);
                    Check("DEC-159 手动那一击真走到弹框那一步（尝试 +1、标题对得上），而唤醒那一击一次都不要求弹（同一处代码分两条落点）",
                        manualTries == 1 && manualTitle == "自检 · 手动那一击" && Dialogs.AttemptsForTest == att1,
                        $"手动尝试 {manualTries}｜唤醒尝试 {Dialogs.AttemptsForTest - att1}｜最近标题 [{manualTitle}]");
                    Check("DEC-159 自检期间一道模态都不真弹（DEC-127⑥ 那一族的最后一道：ShownForTest == 0 而AttemptsForTest > 0 = 闸上着、证人位仍在涨，不是空判据）",
                        Dialogs.ShownForTest == 0 && Dialogs.AttemptsForTest > 0,
                        $"尝试 {Dialogs.AttemptsForTest} / 真弹 {Dialogs.ShownForTest}");
                    Check("DEC-159 起不来的那一句话两条路共用一个家：FailNinfer 记下的原句 = 唤醒那一路交出去的句子（含段名与落点，不说「上面几行日志」）",
                        fModal.NinferStartFailure == "自检 · 唤醒那一击：这一句该只进日志并原样回客户端。"
                        && MainForm.NinferWakeFailureLine("需要约 20.8 GiB，此刻只剩 3.0 GiB") == "需要约 20.8 GiB，此刻只剩 3.0 GiB"
                        && MainForm.NinferWakeFailureLine(null) == "引擎没能起来（上面几行日志写了原因）。"
                        && MainForm.NinferWakeFailureLine("").StartsWith("引擎没能起来"),
                        $"[{fModal.NinferStartFailure}] / 兜底 [{MainForm.NinferWakeFailureLine("")}]");
                }
                // **needle 必须拆开拼**：整串写在这里会被自己扫到 = 必假红（BUG-066① 那条先例）
                // 期望次数 = 数出来的真形状：4 处 FailNinfer 传参 + 1 处接缝 = 5；两处按 modal 决定弹不弹 = preflight 那一处 + FailNinfer 本体那一处
                // 2026-12-22：第四模块 Seppia 照同一形状也有一处 FailSeppia 本体（+1 传参、+1 护栏）→ 传参 4 / 护栏 3。
                Check("DEC-159「起不来」的落点都表了态：FailNinfer 传 modal + preflight 与 FailNinfer 本体各按 modal 走（漏一处 = 远端又能弹出框；Seppia 同形状 +1）",
                    CodeHits(", modal" + ");") is -1 or 4 && CodeHits("if (modal) Dialogs" + ".Message") is -1 or 3,
                    $"传参 {CodeHits(", modal" + ");")} / 护栏 {CodeHits("if (modal) Dialogs" + ".Message")}");
                Check("DEC-159 唤醒那一路把记下的原因原样 throw 出去（不是只回「引擎没能起来」），网关才有真句子回客户端",
                    CodeHits("NinferWakeFailureLine(started" + ".Why)") is -1 or 1,
                    "命中 " + CodeHits("NinferWakeFailureLine(started" + ".Why)"));
                Check("③（BUG-073）客户区那一张只给自检用：那一枚开关全代码只有一处置真（出图台照旧只留给人看的全窗图，含深色标题栏）",
                    CodeHits("PreviewClientShot = tr" + "ue;") is -1 or 1,
                    "命中 " + CodeHits("PreviewClientShot = tr" + "ue;"));
                // ============ DEC-157 第 1 条：那张卡上"另一枚真在显存里"这一档 = 三模块共用（以前只有 Ninfer 问这张卡）============
                var holdersEmpty = new List<MainForm.GpuHolder>();
                var holdersNinferWin = new List<MainForm.GpuHolder>
                {
                    new MainForm.GpuHolder(MainForm.NinferKey, "Ninfer 的引擎（WIN · qwen-gsq）"),
                };
                var holdersTwo = new List<MainForm.GpuHolder>
                {
                    new MainForm.GpuHolder(MainForm.StrataKey, "Strata 的服务（iq3_s）"),
                    new MainForm.GpuHolder(MainForm.NinferKey, "Ninfer 的引擎（WIN · a）"),
                };
                Check("DEC-157 显存台账：除自己之外有人占着 = 点名那枚；只剩自己 = 放行（同族切件不算抢卡）",
                    MainForm.GpuHeldByOther(MainForm.StrataKey, holdersNinferWin) is { } heldStrata
                    && heldStrata.Contains("Ninfer") && heldStrata.Contains("WIN") && heldStrata.Contains("qwen-gsq")
                    && MainForm.GpuHeldByOther(MainForm.NinferKey, holdersNinferWin) is null
                    && MainForm.GpuHeldByOther(MainForm.LlamaKey, holdersTwo) is { } heldTwo
                    && heldTwo.Contains("Strata") && heldTwo.Contains("Ninfer")
                    && MainForm.GpuHeldByOther(MainForm.StrataKey, holdersEmpty) is null,
                    MainForm.GpuHeldByOther(MainForm.StrataKey, holdersTwo)?.Replace("\n", " ") ?? "null（不该放行：Strata 自己也在台账里、还有 Ninfer）");
                // 真路径那一头：手动起件问的就是这份台账（AGENTS 那条"凡是走真路径的断言先把样本喂进去"）。
                // 只测纯函数会漏掉"快照那一步接错了线"这一族（BUG-044 / DEC-135 那条证人位的教训）。
                string? refuseStrata, refuseNinfer, refuseLlama, refuseEmpty;
                using (var fGpu = new MainForm())
                {
                    fGpu.CreateControl();
                    MainForm.GpuHoldersForTest = holdersNinferWin;
                    refuseStrata = fGpu.GpuMutexRefusal(MainForm.StrataKey);
                    refuseNinfer = fGpu.GpuMutexRefusal(MainForm.NinferKey);
                    MainForm.GpuHoldersForTest = holdersTwo;
                    refuseLlama = fGpu.GpuMutexRefusal(MainForm.LlamaKey);
                    MainForm.GpuHoldersForTest = null;
                    refuseEmpty = fGpu.GpuMutexRefusal(MainForm.StrataKey);
                }
                Check("DEC-157 真路径：手动起件那一步读的就是这份台账（Ninfer 在跑 → Strata/llama 被拒、Ninfer 自己放行；台账空 = 放行）",
                    refuseStrata is not null && refuseLlama is not null
                    && refuseNinfer is null && refuseEmpty is null,
                    refuseStrata?.Replace("\n", " ") ?? "null（Strata 该被拒却放行了）");
                // DEC-160：那一圈等待吃**这一发请求的**令牌 —— 取消 = 抛出去（调用方因此不会去起件）。
                // 两面都断：卡被占 + 取消 → 抛；卡净空 + 未取消 → 放行（只断正面那条就是空判据，DEC-127⑥ 同形）。
                bool gateThrew = false, gatePassedClean = false, gateFreePass = false;
                using (var fGate = new MainForm())
                {
                    fGate.CreateControl();
                    fGate.SetGpuMutexForTest("queue", 60);
                    using var gateCts = new CancellationTokenSource(1200);
                    try
                    {
                        // Task.Run = 把这一步挪到线程池上跑：自检跑在界面线程上，直接 GetResult() 会把
                        // `await Task.Delay(...)` 的续体排给正在被自己挡住的消息循环 = 死等（本轮实测挂过一次）
                        Task.Run(() => fGate.GpuGateAsync(MainForm.StrataKey, _ => { },
                            () => "需要约 20.8 GiB，此刻只剩 3.1 GiB", gateCts.Token)).GetAwaiter().GetResult();
                        gatePassedClean = true;                 // 走到这里 = 取消被当成"排到了"→ 会去起件（正是要治的那一条）
                    }
                    catch (OperationCanceledException) { gateThrew = true; }
                }
                using (var fFree = new MainForm())
                {
                    fFree.CreateControl();
                    fFree.SetGpuMutexForTest("queue", 60);
                    using var freeCts = new CancellationTokenSource();
                    try
                    {
                        Task.Run(() => fFree.GpuGateAsync(MainForm.StrataKey, _ => { },
                            () => null, freeCts.Token)).GetAwaiter().GetResult();
                        gateFreePass = true;
                    }
                    catch (OperationCanceledException) { }
                }
                Check("DEC-160 排队那一圈随这一发的令牌收手 = 抛取消（旧写法把取消当放行、接着去起件）；卡净空照旧放行",
                    gateThrew && !gatePassedClean && gateFreePass,
                    "排队中被取消=" + gateThrew + " 当放行=" + gatePassedClean + " 净空放行=" + gateFreePass);
                Check("DEC-157 排队那一句要说清前面是谁（支点 I：别让客户端以为是卡死），并且只取判据第一行",
                    MainForm.GpuWaitingLine("这张卡上此刻正跑着别的一枚：Ninfer 的引擎（WIN · a）。\n任一时刻只能有一件")
                        == "在排队等显存：这张卡上此刻正跑着别的一枚：Ninfer 的引擎（WIN · a）",
                    MainForm.GpuWaitingLine("这张卡上此刻正跑着别的一枚：Ninfer 的引擎（WIN · a）。\n任一时刻只能有一件"));
                // DEC-167（第 45 轮只读审查 F1）：取消**不记退避** —— 旧写法把 "A task was canceled." 也记进 5 秒退避，
                // 客户端 504 / 挂断后 5 秒内重试同一模型吃到退避、回一句英文异常原文的 503（且那 5 秒禁的与模型好坏无关）。
                Check("DEC-167 F1 取消不记退避：OCE+已取消=不记；OCE+没取消=照记；别的异常两种都照记（退避只记「这件起不来」的证据）",
                    !MainForm.WakeFailureCountsAsModelIssue(new OperationCanceledException(), new CancellationToken(true))
                    && MainForm.WakeFailureCountsAsModelIssue(new OperationCanceledException(), new CancellationToken(false))
                    && MainForm.WakeFailureCountsAsModelIssue(new InvalidOperationException("起不来"), new CancellationToken(true))
                    && MainForm.WakeFailureCountsAsModelIssue(new InvalidOperationException("起不来"), new CancellationToken(false)),
                    "OCE+取消=" + MainForm.WakeFailureCountsAsModelIssue(new OperationCanceledException(), new CancellationToken(true))
                    + " OCE+没取消=" + MainForm.WakeFailureCountsAsModelIssue(new OperationCanceledException(), new CancellationToken(false)));
                // 纯函数必须真接在 WakeAsync 的 catch 上（漏接 = 白判）。needle 拆开拼（BUG-066①：整串会被自己扫到）。
                var wakeFailHits = CodeHits("if (WakeFailureCountsAs" + "ModelIssue(ex, ct))");
                Check("DEC-167 F1 接线：WakeAsync 的 catch 按这个判据决定记不记退避（源码 1 处）",
                    wakeFailHits is -1 or 1, "命中 " + wakeFailHits);
                Check("DEC-157 等满那一句带上原判据（三族共用一个家，不是各写一套短句）",
                    MainForm.GpuWakeTimeoutLine("需要约 20.8 GiB，此刻只剩 3.1 GiB")
                        .StartsWith("在排队等显存，排到超时还没轮到：需要约 20.8 GiB"));
                // 三条真起进程的路都挂上这一档（端到端要点真进程才看得见 —— 归他实跑；这里钉源码调用点 = 判据只能这么取）
                var gpuWakeHits = CodeHits("await GpuGateAsync(" + "StrataKey, LogS, null, ct)");
                var gpuStrataHits = CodeHits("GpuMutexRefusal(" + "StrataKey)");
                var gpuLlamaHits = CodeHits("GpuMutexRefusal(" + "LlamaKey)");
                Check("DEC-157 三条路都挂上这一档：Strata 唤醒排队 1 处 + Strata 手动 1 处 + llama 手动 1 处（加载）",
                    gpuWakeHits is -1 or 1 && gpuStrataHits is -1 or 1 && gpuLlamaHits is -1 or 1,
                    $"唤醒 {gpuWakeHits} / Strata 手动 {gpuStrataHits} / llama 手动 {gpuLlamaHits}"
                    + (gpuWakeHits == -1 ? "（源码不在旁边 = 这条只登记）" : ""));

                // ⑪ 更新链纯函数（一支 exe 一个资产；按本机算力选；版本 = 本地哈希反查资产表）
                Check("Ninfer 资产名按 compute capability：8.9 → -89、12.0a → -120a、拿不到就不猜",
                    MainForm.NinferAssetForCap("8.9") == "ninfer-serve-89.exe"
                    && MainForm.NinferAssetForCap("12.0a") == "ninfer-serve-120a.exe"
                    && MainForm.NinferAssetForCap("") == "" && MainForm.NinferAssetForCap("8.x") == "");
                const string ninferRelJson = """
[
 {"tag_name":"engine-v0.12.0-x","draft":false,"prerelease":true,"published_at":"2026-10-05T01:00:00Z","body":"新构建",
  "assets":[
    {"name":"ninfer-serve-120a.exe","browser_download_url":"https://x/c.exe","size":10,"digest":"sha256:cccc"},
    {"name":"ninfer-serve-89.exe","browser_download_url":"https://x/b.exe","size":1511845888,"digest":"sha256:19222a2a68df6f7d"}]},
 {"tag_name":"engine-v0.11.0-kvmem-20261003","draft":false,"prerelease":true,"published_at":"2026-10-03T01:00:00Z","body":"旧构建",
  "assets":[{"name":"ninfer-serve-89.exe","browser_download_url":"https://x/a.exe","size":1,"digest":"sha256:aaaa"},
            {"name":"SHA256SUMS.txt","browser_download_url":"https://x/s.txt","size":2,"digest":"sha256:bbbb"}]}
]
""";
                var rel = MainForm.ParseNinferRelease(ninferRelJson, "ninfer-serve-89.exe");
                Check("Ninfer 更新：取**带匹配资产的最新一条**（pre-release 照收、草稿不算、没匹配架构的资产不算）",
                    rel.Tag == "engine-v0.12.0-x" && rel.Asset == "ninfer-serve-89.exe"
                    && rel.Url == "https://x/b.exe" && rel.Sha == "sha256:19222a2a68df6f7d" && rel.Size == 1511845888,
                    rel.Tag + " / " + rel.Asset + " / " + rel.Sha);
                Check("Ninfer 更新：本机哈希反查 tag（逐字节对上资产 digest 才算同一个构建）",
                    MainForm.NinferTagForLocalSha(ninferRelJson, "19222a2a68df6f7d") == "engine-v0.12.0-x"
                    && MainForm.NinferTagForLocalSha(ninferRelJson, "aaaa") == "engine-v0.11.0-kvmem-20261003"
                    && MainForm.NinferTagForLocalSha(ninferRelJson, "ffffffff") == "");
                Check("Ninfer 更新：列表里没有本机那支资产 = 拒绝并说明（没有 PTX 回退，装错架构直接起不来）",
                    MainForm.ParseNinferRelease(ninferRelJson, "ninfer-serve-86.exe").Tag == "");

                // ⑫ 家底写回 = 保真法则（DEC-079 那套：按字节读、按"一行 + 它自带的行尾"拼回）
                //     这一条在 data\tmp\ 的副本上做，真件一个字不碰。
                var fidDir = MainForm.Scratch("ninfer-fidelity");
                try { Directory.CreateDirectory(fidDir); } catch { /* 建不出来就跳过这一条 */ }
                var fidPath = Path.Combine(fidDir, "ninfer_models.ini");
                var fidText = "# 文件头注释\r\n[qwen3.8-27b-gsq-iq3s]\nbackend = win \nfile = D:\\infer-engine\\engine\\a.ninfer\n"
                            + "args = --max-context 262144 --kv-dtype k8v4  --lm-head-draft\n"
                            + "# ==== 下一件 ====\n\n[qwen3.8-27b-wsl]\nbackend = wsl\nfile = /home/user/a.ninfer\nargs = --max-context 262144\n";
                var fidBytes = new UTF8Encoding(false).GetBytes(fidText);      // 无 BOM；CRLF/LF 混着 + 行尾空格 + 注释块 = 本机那份的形状
                var fidOk = false;
                try { File.WriteAllBytes(fidPath, fidBytes); fidOk = true; } catch { /* 写不动就跳过 */ }
                if (fidOk)
                {
                    var secs = NinferIni.ReadSections(fidPath);
                    Check("Ninfer 家底：段与三个键都读得出来（注释行里的 = 不算键、段尾注释块不算段）",
                        secs.Count == 2 && secs[0].Backend == "win" && secs[0].Args.Contains("--kv-dtype k8v4")
                        && secs[1].Backend == "wsl", secs.Count + " 段");
                    var ok = LlamaIni.EditSection(fidPath, "qwen3.8-27b-gsq-iq3s",
                        new[] { new LlamaIni.IniEdit("args", "--max-context 262144 --kv-dtype int8 --lm-head-draft") },
                        MainForm.NinferWriteKeys, out int ch, out string ferr, _ => null);
                    var after = File.ReadAllBytes(fidPath);
                    var afterText = new UTF8Encoding(false).GetString(after);
                    Check("Ninfer 家底：就地改写整条 args 成功（changed=1）", ok && ch == 1, ferr + "｜changed=" + ch);
                    Check("Ninfer 家底保真：只动那一行 —— 别的段、注释块、行尾空格、LF/CRLF 混排、无 BOM 全部原样",
                        after.Length != 0
                        && afterText.Contains("backend = win \n")                       // 行尾那个空格还在
                        && afterText.Contains("# 文件头注释\r\n")                        // 它那对 CRLF 没被改成 LF
                        && afterText.Contains("# ==== 下一件 ====")                     // 注释块没被当成键行
                        && afterText.Contains("[qwen3.8-27b-wsl]")                      // 别的段一个字没动
                        && !afterText.Contains("--kv-dtype k8v4") && afterText.Contains("--kv-dtype int8")
                        && !(after.Length >= 3 && after[0] == 0xEF && after[1] == 0xBB && after[2] == 0xBF));   // 仍然无 BOM
                    var rejected = LlamaIni.EditSection(fidPath, "qwen3.8-27b-gsq-iq3s",
                        new[] { new LlamaIni.IniEdit("file", "D:\\别处\\x.ninfer") },
                        MainForm.NinferWriteKeys, out int rch, out string rerr, _ => null);
                    Check("Ninfer 白名单：名单外的键（file / backend）一律拒绝，且拒绝 = 零改动",
                        !rejected && rch == 0 && new UTF8Encoding(false).GetString(File.ReadAllBytes(fidPath)) == afterText,
                        rerr);
                }
                else Check("DEC-138（E-7）用例前提：Ninfer 那份保真副本写出来了（写不出来 = 这一族用例整块没跑，看得见才算数）",
                           false, "写不出：" + fidPath);
                // 白名单只有一个家：文件层壳只写 args（backend / file / model-id 归用户手编）
                Check("Ninfer 文件层白名单 = 只有 args 这一键",
                    MainForm.NinferWriteKeys.Length == 1 && MainForm.NinferWriteKeys[0] == "args",
                    string.Join(",", MainForm.NinferWriteKeys));

                // ⑭ DEC-097（实跑第二条）：排队超时的单位换算**一处只能发生一次**
                //     基线 = 界面口径（秒）、写出去 = argv 口径（毫秒）。ApplyNinferRecord 里多除一次 1000
                //     = 界面显示 0 = 「保存」被 `>= 1` 那条判据当场拒掉（WSL 那一侧永远存不下去）。
                var wslArgs = "--max-context 262144 --kv-dtype rk4v4-e8 --kv-capacity 262144 --max-concurrency 2 --default-reasoning-effort medium --pending-timeout-ms 600000";
                var effW = MainForm.NinferEffectiveFromArgs(wslArgs);
                Check("DEC-097 排队超时基线按界面口径存 = 600（不是 600000、也不是被二次换算弄成的 0）",
                    effW["pending-timeout-ms"] == "600", effW["pending-timeout-ms"]);
                // 夹具照 wslArgs 那一把的**界面口径**取值（effort 要给值，否则 WSL 侧的空白档 = --no-thinking，
                // 那是设计行为、不是"值没变也被写"）
                var stW = new Settings { NinferCtx = "262144", NinferKvDtype = "rk4v4-e8", NinferPool = "262144",
                                         NinferEffort = "medium" };
                var pendArgv = MainForm.NinferUiValue("pending-timeout-ms", stW, S);
                Check("2026-12-16 WSL 退役：pending-timeout-ms 不再有界面载体、也不再出格子（旗标仍从段里透传）",
                    pendArgv == "" && !MainForm.FlagShown("pending-timeout-ms", S), pendArgv);
                Check("DEC-097 排队超时：值没变就一条编辑都不产生（「打开看看、点保存」不许污染文件）",
                    MainForm.NinferSectionEdits(stW, S, effW).Count == 0,
                    string.Join("、", MainForm.NinferSectionEdits(stW, S, effW).Select(e => e.Flag + "=" + e.Value)));
                Check("DEC-097 明细单位：argv → 界面只翻一次（600000 报成「600 秒」，不是「0 秒」）",
                    MainForm.NinferArgvToUi("pending-timeout-ms", "600000") == "600"
                    && MainForm.NinferChangeText(new NinferIni.Change("pending-timeout-ms", "600", "300"))
                       == "pending-timeout-ms 600 秒 → 300 秒",
                    MainForm.NinferChangeText(new NinferIni.Change("pending-timeout-ms", "600", "300")));
                Check("DEC-097 保存的作用域：只校验本次真会写的那一家（另一页的格子不许把这一页的保存拦死）",
                    NinferIni.ValueProblem("pending-timeout-ms", "0", S) is not null    // 判据本身还在
                    && MainForm.GpuMutexProblem(new Settings { GpuMutex = "queue" }) is null);

                // ⑮ DEC-098②：两条"起不来"的根因各钉一条纯判据（都在他实跑的日志里）
                var winArgv = MainForm.NinferWinArgv("D:\\infer-engine\\engine\\gsq.ninfer",
                    "--max-context 262144 --max-concurrency 1 --model-id gsq");
                Check("DEC-098② 件路径必须是第一个位置参数（引擎 usage = <model.ninfer> [options]，缺了就把「1」当件名）",
                    winArgv.Count == 7 && winArgv[0] == "D:\\infer-engine\\engine\\gsq.ninfer"
                    && winArgv[1] == "--max-context" && winArgv[^1] == "gsq" && !winArgv.Contains(""),
                    string.Join(" ", winArgv));
                Check("DEC-098② 起前算数那行报的是 MiB（原来写 GiB：「主机池 16384 GiB」看着像算错了）",
                    NinferIni.HostPages("262144", "55296", "16384", "k8v4").Text.Contains("16384 MiB")
                    && !NinferIni.HostPages("262144", "55296", "16384", "k8v4").Text.Contains("GiB"),
                    NinferIni.HostPages("262144", "55296", "16384", "k8v4").Text);

                // ⑯ DEC-100①：左栏那一击做什么 = 纯函数四态；次序与"都没跑 → 只立网关"是本轮的核心改动
                Check("DEC-100① 「启动」四态次序：在跑→停引擎+关网关 / 外部→先结束它 / 只剩网关→关网关 / 都没跑→只立网关",
                    MainForm.PickNinferServiceMove(true, false, true) == MainForm.NinferServiceMove.StopBoth
                    && MainForm.PickNinferServiceMove(true, true, false) == MainForm.NinferServiceMove.StopBoth
                    && MainForm.PickNinferServiceMove(false, true, true) == MainForm.NinferServiceMove.StopExternal
                    && MainForm.PickNinferServiceMove(false, false, true) == MainForm.NinferServiceMove.StopGatewayOnly
                    && MainForm.PickNinferServiceMove(false, false, false) == MainForm.NinferServiceMove.GatewayOnly);
                Check("DEC-100②/107 待机那一句三页一字不差、且带回了「模型」二字（左栏加宽到 200 之后放得下）",
                    MainForm.StrataLight(false, false, false, false, true, 8068).desc
                        == MainForm.LlamaLight(false, "", true, false, 8068).desc
                    && MainForm.StrataLight(false, false, false, false, true, 8068).desc
                        == MainForm.NinferLight(false, false, false, false, true, 8068).Desc
                    && MainForm.NinferLight(false, false, false, false, true, 8068).Desc == "待机 · 模型未加载 · 端口 8068"
                    && MainForm.NinferLight(false, true, true, false, false, 8068).Desc == "运行中 · 模型已加载 · 端口 8068",
                    MainForm.NinferLight(false, true, true, false, false, 8068).Desc);

                // ⑰ DEC-100③：网关让位只看"公开口真撞车"（用户实跑问：为什么起一个另一个就退出）
                var twoUp = new[] { ("strata", 8077), ("ninfer", 8068) };
                Check("DEC-100③ 各守各的公开口 = 两份网关能同时在线（起 Ninfer 不停 Strata 的，反之也一样）",
                    MainForm.GatewaysToDisplace(twoUp, "ninfer", 8068).Count == 0
                    && MainForm.GatewaysToDisplace(twoUp, "strata", 8077).Count == 0,
                    string.Join("、", MainForm.GatewaysToDisplace(twoUp, "ninfer", 8068)));
                Check("DEC-100③ 公开口撞车时照旧先让对方（老口径没丢：把 Ninfer 的公开口填成 8077 就会让位）",
                    MainForm.GatewaysToDisplace(twoUp, "ninfer", 8077).SequenceEqual(new[] { "strata" })
                    && MainForm.GatewaysToDisplace(twoUp, "strata", 8068).SequenceEqual(new[] { "ninfer" })
                    && MainForm.GatewaysToDisplace(twoUp, "strata", 8077).Count == 0,   // 自己不算
                    string.Join("、", MainForm.GatewaysToDisplace(twoUp, "ninfer", 8077)));
                var listenLine = Gateway.GatewayListenLine(System.Net.IPAddress.Any, 8068);
                Check("DEC-100③ 网关那句监听行不再点名 Strata（两族共用一句，归属由日志通道分）",
                    !listenLine.Contains("Strata") && listenLine.Contains("引擎跑内部端口")
                    && listenLine.Contains("8068"), listenLine);

                // ⑱ DEC-101①：KV 精度下拉 = 用户 2026-10-08 批复保留的五档（bf16/int8/rk4v4/rk2v4-e8 不再列）；
                // 去掉的那四档引擎仍认 → 校验照旧收九档（老文件读得出、保存不拦）—— 两条一起钉，别只改一半
                var kvWin = NinferIni.KvDtypesFor(NinferIni.BackendWin);
                var kvWsl = NinferIni.KvDtypesFor(NinferIni.BackendWsl);
                Check("DEC-101① KV 精度下拉 = 保留的五档、两代同一批，且四枚批掉的档一个都不在",
                    kvWin.SequenceEqual(new[] { "fp8", "nvfp4", "k8v4", "rk8v4", "rk4v4-e8" })
                    && kvWsl.SequenceEqual(kvWin)
                    && !kvWin.Intersect(new[] { "bf16", "int8", "rk4v4", "rk2v4-e8" }).Any(),
                    string.Join("/", kvWin));

                // ⑲ DEC-101②：「● 待机 · 模型未加载」三页一字不差、必须同色 —— 原来 llama 那支写的是 DarkOrange。
                // DEC-125④（2026-10-09 他实跑再点名）：那句的**颜色跟着下方状态灯走**（"不要使用新颜色"），
                // 于是钉的值由 SteelBlue 改判成灯表那一档橙；改回蓝、或只动一页，这条会红。
                var sw = MainForm.StatusTextForStrata(false, false, false, false, true);
                var lw = MainForm.StatusTextForLlama(false, "", true, false, false);
                var nw = MainForm.StatusTextForNinfer(false, "", false, false, true);
                Check("DEC-125④（改判 DEC-101②）待机那句三页一字不差、同色 = 灯表那一档橙（改回 SteelBlue 或只动一页 = 这条会红）",
                    sw.Text == "● 待机 · 模型未加载" && sw.Text == lw.Text && lw.Text == nw.Text
                    && sw.Color.ToArgb() == MainForm.LightColor(MainForm.LightState.Orange).ToArgb()
                    && lw.Color.ToArgb() == sw.Color.ToArgb() && nw.Color.ToArgb() == sw.Color.ToArgb(),
                    $"{lw.Text} / {lw.Color}");
                Check("DEC-101② 运行中（绿）/ 已停止（灰）三页也别漂色（顺手核对，不额外改行为）",
                    MainForm.StatusTextForStrata(false, true, true, false, false).Color.ToArgb() == Color.ForestGreen.ToArgb()
                    && MainForm.StatusTextForLlama(false, "", true, true, false).Color.ToArgb() == Color.ForestGreen.ToArgb()
                    && MainForm.StatusTextForNinfer(false, "", true, false, false).Color.ToArgb() == Color.ForestGreen.ToArgb()
                    && MainForm.StatusTextForStrata(false, false, false, false, false).Color.ToArgb() == Color.Gray.ToArgb()
                    && MainForm.StatusTextForLlama(false, "", false, false, false).Color.ToArgb() == Color.Gray.ToArgb()
                    && MainForm.StatusTextForNinfer(false, "", false, false, false).Color.ToArgb() == Color.Gray.ToArgb(),
                    string.Join(" / ", MainForm.StatusTextForStrata(false, true, true, false, false).Color,
                        MainForm.StatusTextForLlama(false, "", true, true, false).Color,
                        MainForm.StatusTextForNinfer(false, "", true, false, false).Color));
                Check("DEC-100④ 新补进来的档不拆另一条护栏：swift 件 × 行粒度 KV（fp8/int8/rk*）仍起前拒绝",
                    NinferIni.IsRowGranularKv("rk4v4") && NinferIni.IsRowGranularKv("rk2v4-e8")
                    && NinferIni.IsRowGranularKv("fp8") && NinferIni.IsRowGranularKv("int8")
                    && NinferIni.IsRowGranularKv("rk8v4") && NinferIni.IsRowGranularKv("rk4v4-e8")
                    && !NinferIni.IsRowGranularKv("k8v4") && !NinferIni.IsRowGranularKv("bf16"),
                    // nvfp4 上游那份禁忌文档没点名（只点了 fp8 / rk8v4 / int8）→ 不猜，留在表外 = 这条不拦
                    string.Join("/", NinferIni.RowGranularKv) + "｜nvfp4 判=" + NinferIni.IsRowGranularKv("nvfp4"));

                // ============ ⑳ 2026-12-19：Ninfer 按模型段选引擎（旧环引擎 + 新主线引擎并存）============
                // 七条判据（方案 §9）：老段缺省逐字不变 / main 段换目录与 exe 且不注环环境变量 /
                // engine 不进命令行 / main 的 kv-capacity ≥ max-context / Legacy 与 Main 的护栏分派 /
                // 非法 engine 被拒 / 版本行跟着段切。全部走真函数与真家底读侧，只在 data\tmp 的副本上动笔。
                {
                    var engRoot = MainForm.Scratch("selftest-ninfer-engine");
                    try { Directory.CreateDirectory(engRoot); } catch { /* 建不出来下面会红，看得见 */ }
                    var dirWin = Path.Combine(engRoot, "win");
                    var dirMain = Path.Combine(engRoot, "main");
                    var okDirs = true;
                    try
                    {
                        Directory.CreateDirectory(dirWin);
                        Directory.CreateDirectory(dirMain);
                        File.WriteAllBytes(Path.Combine(dirWin, "ninfer-serve-89.exe"), new byte[] { 0x4d, 0x5a });
                        File.WriteAllBytes(Path.Combine(dirMain, "ninfer-serve.exe"), new byte[] { 0x4d, 0x5a });
                    }
                    catch { okDirs = false; }
                    Check("⑳-0 用例前提：两个引擎目录与替身 exe 都建出来了（建不出来 = 这一段整块没跑，看得见才算数）",
                        okDirs, engRoot);

                    // ① 老段缺省 engine：目录 / exe / 环境变量 / argv 与升级前一字不差
                    var stEng = new Settings { NinferDir = dirWin, NinferDirMain = dirMain };
                    var secLegacy = new NinferIni.Section { Name = "legacy-seg", File = Path.Combine(dirWin, "a.ninfer") };
                    var planLegacy = MainForm.NinferPlanFor(stEng, secLegacy,
                        "--max-context 262144 --kv-capacity 55296 --kv-dtype fp8 --max-concurrency 1");
                    var ringKeys = string.Join(",", MainForm.NinferRingEnv.Select(e => e.Key));
                    Check("⑳-1 老段（不写 engine）仍走旧环引擎：目录 = 引擎目录、exe = ninfer-serve-89.exe、注入那五枚 NINFER_KV_*",
                        planLegacy.Engine == NinferIni.EngineQwen38 && planLegacy.Dir == dirWin && planLegacy.InjectRingEnv
                        && string.Equals(planLegacy.ExePath, Path.Combine(dirWin, "ninfer-serve-89.exe"), StringComparison.OrdinalIgnoreCase)
                        && MainForm.NinferRingEnv.Length == 5
                        && ringKeys == "NINFER_KV_WINDOW,NINFER_KV_RETRIEVE,NINFER_KV_RING,NINFER_HOST_PAGEABLE,NINFER_KV_REUSE_HOSTBACKED"
                        && planLegacy.Argv[0] == secLegacy.File && planLegacy.Argv.Count == 9,
                        $"engine={planLegacy.Engine}｜dir={planLegacy.Dir}｜exe={planLegacy.ExePath}｜env={ringKeys}｜argv={string.Join(" ", planLegacy.Argv)}");

                    // ② engine = main：目录/exe 取自「新引擎目录」，且**不注**那五枚
                    var secMain = new NinferIni.Section
                    {
                        Name = "qwen4-seg", Engine = NinferIni.EngineMuse, File = Path.Combine(dirMain, "q.ninfer"),
                    };
                    var planMain = MainForm.NinferPlanFor(stEng, secMain,
                        "--max-context 524288 --kv-capacity 524288 --kv-dtype rk4v4");
                    Check("⑳-2 engine = main 段：exe 与工作目录都取自「新引擎目录」，那五枚 NINFER_KV_* 一枚都不注",
                        planMain.Engine == NinferIni.EngineMuse && planMain.Dir == dirMain && !planMain.InjectRingEnv
                        && string.Equals(planMain.ExePath, Path.Combine(dirMain, "ninfer-serve.exe"), StringComparison.OrdinalIgnoreCase)
                        && planMain.Argv[0] == secMain.File,
                        $"engine={planMain.Engine}｜dir={planMain.Dir}｜exe={planMain.ExePath}｜注环={planMain.InjectRingEnv}");

                    // ③ engine 是壳自有键：不进命令行；顺带钉住新补进 BoolFlags 那三枚不许被折成 `--xxx true`
                    var engArgv = NinferIni.KeysToArgv(new[]
                    {
                        new KeyValuePair<string, string>("engine", "main"),
                        new KeyValuePair<string, string>("file", "q.ninfer"),
                        new KeyValuePair<string, string>("gdn-state-fp16", "true"),
                        new KeyValuePair<string, string>("prefill-cublas", "true"),
                        new KeyValuePair<string, string>("wddm-evictable-budget", "true"),
                        new KeyValuePair<string, string>("max-context", "524288"),
                    });
                    Check("⑳-3 engine 不进命令行（与 backend / file / gpu-need-gib 同一类），三枚新布尔折成裸旗标、不产生 `true` 裸值",
                        !engArgv.Contains("engine") && !engArgv.Contains("true")
                        && engArgv.Contains("--gdn-state-fp16") && engArgv.Contains("--prefill-cublas")
                        && engArgv.Contains("--wddm-evictable-budget") && engArgv.EndsWith("--max-context 524288"), engArgv);

                    // ④ main 的硬判据：kv-capacity ≥ max-context（旧环那条是反方向的"上下文 > 设备池"）
                    var mainCapOk = NinferIni.KvCapacityVsContextProblem(NinferIni.EngineMuse, "262144", "262144");
                    var mainCapBad = NinferIni.KvCapacityVsContextProblem(NinferIni.EngineMuse, "262144", "55296");
                    Check("⑳-4 main 段护栏：262144/262144 放行；262144/55296 被拦且提示同时点名 kv-capacity 与 max-context",
                        mainCapOk is null && mainCapBad is { } bad4
                        && bad4.Contains("kv-capacity") && bad4.Contains("max-context")
                        && NinferIni.ValueProblem("kv-dtype", "rk4v4", Wn, NinferIni.EngineMuse) is null
                        && NinferIni.ValueProblem("kv-capacity", "262144", Wn, NinferIni.EngineMuse) is null,
                        "过=" + (mainCapOk ?? "null") + "｜拦=" + (mainCapBad ?? "null（该拦却放行了）"));

                    // ⑤ Legacy 与 Main 的护栏分派（老判据逐条不变；main 只放宽那三条，两条上限照旧）
                    Check("⑳-5 护栏分派：设备池下限 17,920 / auto / 共享前缀非 0 只归旧环；预填充 >4,096 与主机缓存 >16,384 两套都拦",
                        NinferIni.ValueProblem("kv-capacity", "17919", Wn) is not null
                        && NinferIni.ValueProblem("kv-capacity", "17919", Wn, NinferIni.EngineMuse) is null
                        && NinferIni.ValueProblem("kv-capacity", "auto", Wn) is not null
                        && NinferIni.ValueProblem("kv-capacity", "auto", Wn, NinferIni.EngineMuse) is null
                        && NinferIni.ValueProblem("max-shared-prefixes", "1", Wn) is not null
                        && NinferIni.ValueProblem("max-shared-prefixes", "1", Wn, NinferIni.EngineMuse) is null
                        && NinferIni.ArgvProblem(NinferIni.EngineQwen38, NinferIni.Split("--max-shared-prefixes 1")) is not null
                        && NinferIni.ArgvProblem(NinferIni.EngineMuse, NinferIni.Split("--max-shared-prefixes 1")) is null
                        && NinferIni.ArgvProblem(NinferIni.EngineMuse, NinferIni.Split("--prefill-chunk 8192")) is not null
                        && NinferIni.ArgvProblem(NinferIni.EngineMuse, NinferIni.Split("--host-kv-mib 20000")) is not null,
                        "旧环 auto=" + (NinferIni.ValueProblem("kv-capacity", "auto", Wn) is not null)
                        + "／main auto=" + (NinferIni.ValueProblem("kv-capacity", "auto", Wn, NinferIni.EngineMuse) is not null));

                    // ⑤b main 段的思考互斥（2026-12-19 实跑日志：段里 no-thinking = true 原样透传 + 界面「思考深度」
                    //     追加 --default-reasoning-effort xhigh → 引擎 `--default-reasoning-effort conflicts with
                    //     --no-thinking` exit 1。壳此前拦不住，这条判据钉住"当场拒绝并点名两处落点"）
                    var thinkBoth = NinferIni.ThinkingConflictProblem(NinferIni.EngineMuse,
                        NinferIni.Split("--no-thinking --default-reasoning-effort xhigh"));
                    Check("⑳-5b main 段护栏：--no-thinking 与 --default-reasoning-effort 并存 = 拒绝并点名两处落点；只写一枚放行、旧环不判",
                        thinkBoth is { } tb && tb.Contains("no-thinking") && tb.Contains("default-reasoning-effort")
                        && NinferIni.ThinkingConflictProblem(NinferIni.EngineMuse, NinferIni.Split("--no-thinking --max-context 524288")) is null
                        && NinferIni.ThinkingConflictProblem(NinferIni.EngineMuse, NinferIni.Split("--default-reasoning-effort xhigh")) is null
                        && NinferIni.ThinkingConflictProblem(NinferIni.EngineQwen38, NinferIni.Split("--no-thinking --default-reasoning-effort xhigh")) is null,
                        thinkBoth ?? "两枚并存却放行了");

                    // ⑥ engine 值的读侧与合法性：缺省 win、大小写不敏感、非法值拒；段名 → engine 一条查得到
                    var engIni = Path.Combine(engRoot, "engine-models.ini");
                    var engIniOk = false;
                    try
                    {
                        File.WriteAllText(engIni, "[a]\nengine = main\nfile = q.ninfer\n\n[b]\nfile = x.ninfer\n", new UTF8Encoding(false));
                        engIniOk = true;
                    }
                    catch { /* 写不出来下面这条会红 */ }
                    var engSecs = engIniOk ? NinferIni.ReadSections(engIni) : new List<NinferIni.Section>();
                    Check("⑳-6 engine 值：非法值拒绝、缺省读成 win、main 大小写不敏感；按段名查得到那一段归哪套引擎",
                        !NinferIni.IsValidEngine("foo") && NinferIni.IsValidEngine("MAIN") && NinferIni.IsValidEngine("")
                        && NinferIni.EngineOf(new NinferIni.Section { Engine = "" }) == NinferIni.EngineQwen38
                        && NinferIni.EngineOf(new NinferIni.Section { Engine = "MAIN" }) == NinferIni.EngineMuse
                        && engSecs.Count == 2 && NinferIni.EngineOf(engSecs[0]) == NinferIni.EngineMuse
                        && NinferIni.EngineOf(engSecs[1]) == NinferIni.EngineQwen38
                        && NinferIni.EngineForTag(engSecs, "a") == NinferIni.EngineMuse
                        && NinferIni.EngineForTag(engSecs, "b") == NinferIni.EngineQwen38
                        && NinferIni.EngineForTag(engSecs, "没有这一段") == NinferIni.EngineQwen38,
                        $"段数={engSecs.Count}｜a={NinferIni.EngineForTag(engSecs, "a")}｜b={NinferIni.EngineForTag(engSecs, "b")}");

                    // ⑦ 版本行跟着段切：两个目录各放一支替身 exe，喂不同的版本串，切 engine 版本文本跟着变
                    var verBak = MainForm.NinferExeVersionLineForTest;
                    try
                    {
                        MainForm.NinferExeVersionLineForTest = exe =>
                            exe.Replace('\\', '/').Contains("/main/", StringComparison.OrdinalIgnoreCase)
                                ? "ninfer-serve untagged+unknown (nvcc 13.4.92, 89)" : "win-build-x";
                        using var fVer = new MainForm();
                        var winDirBak = fVer.NinferDirForTest;
                        var mainDirBak = fVer.NinferDirMainForTest;
                        try
                        {
                            fVer.SetNinferDirForTest(dirWin);
                            fVer.SetNinferDirMainForTest(dirMain);
                            var mainText = fVer.NinferVersionTextForTestOf(NinferIni.EngineMuse);
                            var winText = fVer.NinferVersionTextForTest;
                            Check("⑳-7 版本行按段的 engine 取：main 报「未知构建（引擎自报的构建串）」，win 照旧走 sha/缓存那条链（两串互不相同）",
                                mainText.StartsWith("未知构建", StringComparison.Ordinal) && mainText.Contains("nvcc 13.4.92")
                                && !mainText.Contains("ninfer-serve")
                                && !winText.StartsWith("未知构建", StringComparison.Ordinal)
                                && !string.Equals(mainText, winText, StringComparison.Ordinal),
                                "main=[" + mainText + "]｜win=[" + winText + "]");
                        }
                        finally
                        {
                            fVer.SetNinferDirForTest(winDirBak);
                            fVer.SetNinferDirMainForTest(mainDirBak);
                        }
                    }
                    finally { MainForm.NinferExeVersionLineForTest = verBak; }
                    try { MainForm.TryDeleteTree(engRoot); } catch { /* 清不掉下次启动兜底扫 */ }
                }

                // ============ ㉑ 2026-12-19 第二轮：main 的显存账 / 并发数那一格 ============
                {
                    // ① 显存估算：新主线引擎是"另一本账"（权重 + 显存里那一截 KV + 固定开销 + 上下文项 + 并发项），
                    //    三点两面都要断 —— 512K c1 落在实测区间、1M 更大、c2 更大、且远小于旧环那套（82+ GiB 会拦死）。
                    const long sixteenGib = 16L * 1073741824;
                    var needM512 = MainForm.NinferMainGpuNeedGiB(sixteenGib, 32768, 524288, 1);
                    var needM1M = MainForm.NinferMainGpuNeedGiB(sixteenGib, 32768, 1048576, 1);
                    var needMC2 = MainForm.NinferMainGpuNeedGiB(sixteenGib, 32768, 524288, 2);
                    var needLegacyPool = MainForm.NinferGpuNeedGiB(sixteenGib, 524288, "rk4v4");
                    Check("㉑-1 main 的显存账按模型分别算：512K c1 落在实测区间（18.5~22.5 GiB）、1M 与 c2 都更大，且远小于旧环那套（不把能跑的件拦死）",
                        needM512 is > 18.5 and < 22.5 && needM1M > needM512 && needMC2 > needM512
                        && needM512 < needLegacyPool / 2,
                        $"512K c1={needM512}｜1M c1={needM1M}｜512K c2={needMC2}｜旧环同池={needLegacyPool}");

                    // ② 并发数只归 main：旧环那侧的"有格子清单"里不许有它（那枚旗标必须继续原样透传），
                    //    main 那侧要把它算成壳管 —— 摘掉段里的旧值、按界面值重加。
                    var winFlags21 = MainForm.UiFlagsFor(Wn).ToList();
                    var mainFlags21 = MainForm.UiFlagsFor(Wn, NinferIni.EngineMuse).ToList();
                    var keepLegacyMc = NinferIni.Build("--max-concurrency 2 --max-context 8192", winFlags21,
                        new NinferIni.Edit[0], new[] { ("model-id", "x"), ("host", "127.0.0.1"), ("port", "8069") });
                    var rewriteMainMc = NinferIni.Build("--max-concurrency 2 --max-context 8192", mainFlags21,
                        new[] { new NinferIni.Edit("max-concurrency", "3") },
                        new[] { ("model-id", "x"), ("host", "127.0.0.1"), ("port", "8069") });
                    Check("㉑-2 并发数只归 main：旧环段里那枚仍原样透传（mc>1 那条环上硬拒的护栏不被拆），main 段按界面值重写",
                        !winFlags21.Contains("max-concurrency") && mainFlags21.Contains("max-concurrency")
                        && keepLegacyMc.Contains("--max-concurrency 2")
                        && rewriteMainMc.Contains("--max-concurrency 3") && !rewriteMainMc.Contains("--max-concurrency 2"),
                        $"旧环[{keepLegacyMc}]｜main[{rewriteMainMc}]");

                    // ③ 那一格的值真能写进段（编辑清单按 engine 分派）—— 旧环段一条都不产生、main 段产生一条
                    var effMc = MainForm.NinferEffectiveFromArgs("--max-context 524288 --max-concurrency 1");
                    var stMc = new Settings { NinferCtx = "524288", NinferConcurrency = "2" };
                    var editsLegacyMc = MainForm.NinferSectionEdits(stMc, Wn, effMc);
                    var editsMainMc = MainForm.NinferSectionEdits(stMc, Wn, effMc, NinferIni.EngineMuse);
                    Check("㉑-3 并发数写回：旧环段一条编辑都不产生（改不到），main 段产生一条 max-concurrency = 界面值",
                        !editsLegacyMc.Any(e => e.Flag == "max-concurrency")
                        && editsMainMc.Any(e => e.Flag == "max-concurrency" && e.Value == "2"),
                        "旧环 " + editsLegacyMc.Count + " 条｜main " + string.Join("、", editsMainMc.Select(e => e.Flag + "=" + e.Value)));

                    // ④ 界面那一格只在该出面时出面（走真排版：换 engine 后 AdvLayout 必须真跑一次）
                    using (var fAdv = new MainForm())
                    {
                        fAdv.CreateControl();
                        // 2026-12-22：先强制到旧环再量「旧环不出面」—— 初始态由他当前选中的那一段的 engine 决定
                        //（实跑目录选中的正是 engine = main 的段，原来不强制就量出 True = 把用户当前选择钉成了常量）。
                        fAdv.SetNinferEngineForTest(NinferIni.EngineQwen38);
                        var winPlaced = fAdv.AdvLabelStatesForTest()
                            .FirstOrDefault(x => x.Panel == "ninfer" && x.Name == "并发数").Placed;
                        fAdv.SetNinferEngineForTest(NinferIni.EngineMuse);
                        var mainPlaced = fAdv.AdvLabelStatesForTest()
                            .FirstOrDefault(x => x.Panel == "ninfer" && x.Name == "并发数").Placed;
                        fAdv.SetNinferEngineForTest(NinferIni.EngineQwen38);
                        var backPlaced = fAdv.AdvLabelStatesForTest()
                            .FirstOrDefault(x => x.Panel == "ninfer" && x.Name == "并发数").Placed;
                        Check("㉑-4 高级区「并发数」只在 main 段出面（旧环段藏起；换回去也藏回来 —— 只改一次状态不算）",
                            !winPlaced && mainPlaced && !backPlaced,
                            $"旧环={winPlaced}｜main={mainPlaced}｜换回旧环={backPlaced}");
                    }

                    // ⑤ 并发数必须进 ParamFields 的脏判定（他 2026-12-19 实跑抓到：改了这一格「保存」不亮，
                    //    而手动「加载」吃界面草稿 → 看着像"直接生效"，其实一个字节都没落盘）。
                    using (var fConc = new MainForm())
                    {
                        fConc.CreateControl();
                        fConc.SetNinferConcurrencyForTest("");     // 先归零再设基线，保证接下来那一次一定是"改动"
                        fConc.MarkParamsSavedForTest();
                        var litBefore = fConc.SaveButtonEnabledForTest;
                        fConc.SetNinferConcurrencyForTest("2");
                        var litAfter = fConc.SaveButtonEnabledForTest;
                        fConc.MarkParamsSavedForTest();
                        Check("㉑-5 并发数进脏判定：改了它「保存」当场点亮（漏进 ParamFields 就是「看着生效、其实没落盘」）",
                            !litBefore && litAfter, $"改前亮={litBefore}｜改后亮={litAfter}");
                    }
                }

                // ============ ㉓ 2026-12-19 第三轮：新主线引擎（engine = main）的更新链 + 版本行写法 ============
                // 十条判据：版本写法与另两套引擎同一族 / 包白名单 / 包规划 / 发布解析 / 已安装判据 /
                // 无记账时的时间粗判 / 更新源三态 / 备份那一格 / 报价按引擎分派 / 设置页那一行。
                // 全部纯函数与真家底读侧，一次都不联网。
                {
                    // ① 版本行写法（他 2026-12-19 实跑点名"main 引擎的文字怎么与其他的不一样"）：
                    //    引擎原话 `ninfer-serve untagged+unknown (nvcc 13.4.92, 89)` 不许直接上界面。
                    var mainVer = MainForm.NinferMainVersionText("ninfer-serve untagged+unknown (nvcc 13.4.92, 89)");
                    var futureVer = MainForm.NinferMainVersionText("ninfer-serve v1.2.3 (nvcc 13.4.92, 89)");
                    Check("㉓-1 新引擎「版本」行与另两套引擎同一族：untagged+unknown → 未知构建（出处留在括号里）、左栏缩成「未知构建」；真版本号就取那一段",
                        mainVer == "未知构建（nvcc 13.4.92, 89）"
                        && MainForm.ShortVersionForSidebar(mainVer) == "未知构建"
                        && futureVer == "v1.2.3（nvcc 13.4.92, 89）"
                        && MainForm.ShortVersionForSidebar(futureVer) == "v1.2.3"
                        && MainForm.NinferMainVersionText("engine-v0.11.0-kvmem") == "engine-v0.11.0-kvmem"
                        && MainForm.NinferMainVersionText("") == "",
                        $"main=[{mainVer}]｜将来=[{futureVer}]｜认不出的形状原样交回");

                    // ② 包白名单：只放行 exe 与那几个运行库（名字带版本号，别写成固定清单）
                    Check("㉓-2 新引擎包白名单：ninfer-serve.exe 与 av*/sw*/z.dll 放行；别的 exe / 系统 DLL / 说明文件一律拒",
                        MainForm.NinferMainFileAllowed("ninfer-serve.exe")
                        && MainForm.NinferMainFileAllowed("NINFER-SERVE.EXE")
                        && MainForm.NinferMainFileAllowed("avcodec-62.dll")
                        && MainForm.NinferMainFileAllowed("avformat-62.dll")
                        && MainForm.NinferMainFileAllowed("avutil-60.dll")
                        && MainForm.NinferMainFileAllowed("swresample-6.dll")
                        && MainForm.NinferMainFileAllowed("swscale-9.dll")
                        && MainForm.NinferMainFileAllowed("z.dll")
                        && !MainForm.NinferMainFileAllowed("kernel32.dll")
                        && !MainForm.NinferMainFileAllowed("avcodec.dll")
                        && !MainForm.NinferMainFileAllowed("ninfer-serve-89.exe")
                        && !MainForm.NinferMainFileAllowed("readme.txt")
                        && !MainForm.NinferMainFileAllowed(""),
                        "exe/6 个运行库放行，其余拒");

                    // ③ 包规划：包内可带子目录（按叶子名认）；噪声跳过；同名两次与缺 exe 都当场拒
                    var planOk = MainForm.PlanNinferMainPackage(new[]
                    {
                        "ninfer-main/", "ninfer-main/ninfer-serve.exe", "ninfer-main/avcodec-62.dll",
                        "ninfer-main/z.dll", "ninfer-main/readme.txt", "ninfer-main/sub/avutil-60.dll",
                    });
                    var planDup = MainForm.PlanNinferMainPackage(new[] { "a/ninfer-serve.exe", "b/ninfer-serve.exe" });
                    var planNoExe = MainForm.PlanNinferMainPackage(new[] { "a/avcodec-62.dll" });
                    Check("㉓-3 包规划按叶子名认（子目录也认、噪声跳过）；同名文件两次、缺 ninfer-serve.exe 都拒",
                        planOk.Error.Length == 0 && planOk.Files.Count == 4
                        && planOk.Files.Any(f => f.Leaf == "avutil-60.dll")
                        && planDup.Error.Contains("ninfer-serve.exe") && planDup.Files.Count == 1
                        && planNoExe.Error.Length > 0,
                        $"正常 {planOk.Files.Count} 个｜重复={planDup.Error}｜缺 exe={planNoExe.Error}");

                    // ④ 发布解析：从 releases 列表里挑**最新一条带 .zip 的**（草稿跳过、只挂工件的那条不算）
                    const string mainRelJson = """
                    [
                      {"tag_name":"v0.2.0","draft":false,"published_at":"2026-12-10T00:00:00Z","body":"新版",
                       "assets":[{"name":"ninfer-win-x64-cuda13.zip","browser_download_url":"https://example.invalid/v2.zip",
                                  "digest":"sha256:aaaa","size":877060744}]},
                      {"tag_name":"v0.3.0-draft","draft":true,"published_at":"2026-12-12T00:00:00Z","body":"草稿",
                       "assets":[{"name":"ninfer-win-x64-cuda13.zip","browser_download_url":"https://example.invalid/d.zip",
                                  "digest":"sha256:dddd","size":1}]},
                      {"tag_name":"v0.1.5","draft":false,"published_at":"2026-12-08T00:00:00Z","body":"只挂工件",
                       "assets":[{"name":"Qwen4-35B-A3B-proposal-65k.ninfer","browser_download_url":"https://example.invalid/o.ninfer",
                                  "digest":"sha256:cccc","size":2}]},
                      {"tag_name":"v0.1.0","draft":false,"published_at":"2026-12-06T00:00:00Z","body":"旧版",
                       "assets":[{"name":"ninfer-win-x64-cuda13.zip","browser_download_url":"https://example.invalid/v1.zip",
                                  "digest":"sha256:bbbb","size":123}]}
                    ]
                    """;
                    var relMain = MainForm.ParseNinferRelease(mainRelJson, MainForm.NinferMainReleaseAsset);
                    Check("㉓-4 新引擎发布解析：跳过草稿、跳过只挂工件的发布，挑最新那条带 .zip 的（tag/url/digest/size 一起带出来）",
                        relMain.Tag == "v0.2.0" && relMain.Url == "https://example.invalid/v2.zip"
                        && relMain.Asset == "ninfer-win-x64-cuda13.zip"
                        && relMain.Sha == "sha256:aaaa" && relMain.Size == 877060744
                        && relMain.Published.StartsWith("2026-12-10", StringComparison.Ordinal)
                        && MainForm.ParseNinferRelease("[]", MainForm.NinferMainReleaseAsset).Tag.Length == 0,
                        $"tag={relMain.Tag}｜asset={relMain.Asset}｜digest={relMain.Sha}｜size={relMain.Size}");

                    // ⑤ 本机装的是哪一版：记账的 tag 只有与**现在这支 exe 的 sha 逐字节相同**才认
                    var sMainRec = new Settings { NinferMainInstalledTag = "v0.2.0", NinferMainInstalledSha = "aabb" };
                    Check("㉓-5 已安装判据三面：sha 对上才认 tag；exe 被换过（sha 变了）不认；没记录不认（按「不是这条链装的」处理）",
                        MainForm.NinferMainInstalledTagFor(sMainRec, "AABB") == "v0.2.0"
                        && MainForm.NinferMainInstalledTagFor(sMainRec, "ffee") == ""
                        && MainForm.NinferMainInstalledTagFor(new Settings(), "aabb") == ""
                        && MainForm.NinferMainInstalledTagFor(sMainRec, "") == "",
                        "对上/换过/没记录/算不出 sha 四面");

                    // ⑥ 没有记账时不许静默降级：本地 exe 写入时间比远端发布还新 = 自建/手换过，不提示升级
                    var pubTime = "2026-12-06T09:42:58Z";
                    Check("㉓-6 无记账时的时间粗判：本地 exe 比发布晚一周 → 判「本机更新」（不提示，免得把自建那套降级）；早于发布 / 时间读不到 → 照常提示",
                        MainForm.NinferMainLooksNewer(new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc), pubTime)
                        && !MainForm.NinferMainLooksNewer(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), pubTime)
                        && !MainForm.NinferMainLooksNewer(new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc), "")
                        && !MainForm.NinferMainLooksNewer(DateTime.MinValue, pubTime),
                        "晚一周/早一周/发布读不出/本地读不出 四面");

                    // ⑦ 检查前置三态：空 = 明说未配置（不是静默不查）、认不出 owner/repo 拒、仓库地址放行
                    var missUrl = MainForm.NinferMainCheckProblem(new Settings { NinferMainUpdateUrl = "" });
                    var badUrl = MainForm.NinferMainCheckProblem(new Settings { NinferMainUpdateUrl = "https://example.invalid/x" });
                    var goodUrl = MainForm.NinferMainCheckProblem(new Settings { NinferMainUpdateUrl = "https://github.com/1314521gjy/sss-ninfer-4080s" });
                    Check("㉓-7（DEC-264 更名）Qwen4 更新源三态：空 = 明说「没填/不检查」、认不出 GitHub 仓库拒、仓库地址放行",
                        missUrl is not null && missUrl.Contains("没填") && missUrl.Contains("不检查")
                        && badUrl is not null && badUrl.Contains("owner/repo")
                        && goodUrl is null,
                        $"空=[{missUrl}]｜坏=[{badUrl}]｜好={(goodUrl is null ? "放行" : goodUrl)}");

                    // ⑧ 备份那一格：Qwen4 zip 链整套一个子目录（`data\backup\infer-qwen4`），与单文件那格 `infer-exe` 分开
                    Check("㉓-8（DEC-264 更名）Qwen4 整套备份落在 data\\backup\\infer-qwen4（与单文件那一格 infer-exe 分开，不混为一起）",
                        MainForm.RealNinferMainBackupDir().EndsWith(Path.Combine("backup", "infer-qwen4"), StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(MainForm.RealNinferMainBackupDir(), MainForm.RealNinferExeBackupDir(), StringComparison.OrdinalIgnoreCase),
                        MainForm.RealNinferMainBackupDir());

                    // ⑨ 报价按引擎分派：换段后另一套引擎的旧报价不许亮（左栏小箭头读的就是 offer.Show）
                    var offerHome = MainForm.Scratch("selftest-ninfer-main-offer");
                    var offerHomeBak = Path.GetDirectoryName(MainForm.NinferIniPath())!;
                    try
                    {
                        Directory.CreateDirectory(offerHome);
                        File.WriteAllText(Path.Combine(offerHome, "ninfer_models.ini"),
                            "[legacy]\nfile = x.ninfer\n", new UTF8Encoding(false));
                        MainForm.UseTempNinferHomeForTest(offerHome);       // 段里不写 engine = 缺省 win（判据确定）
                        using var fOffer = new MainForm();
                        fOffer.CreateControl();
                        fOffer.SetNinferOfferForTest("v0.2.0", "2026-12-10T00:00:00Z", skipped: false);
                        var litSame = fOffer.NinferOfferForTest().Show;
                        fOffer.SetNinferOfferEngineForTest(NinferIni.EngineMuse);    // 谎报成另一套引擎的报价
                        var litMismatch = fOffer.NinferOfferForTest().Show;
                        fOffer.ClearNinferOfferForTest();
                        Check("㉓-9 报价归探到它的那一套引擎：同一段亮；换段（报价记的是另一套）不亮 —— 旧报价不会被当成本段的更新",
                            litSame && !litMismatch, $"同段={litSame}｜另一套={litMismatch}");
                    }
                    finally
                    {
                        MainForm.UseTempNinferHomeForTest(offerHomeBak);
                        try { MainForm.TryDeleteTree(offerHome); } catch { /* 清不掉下次启动兜底扫 */ }
                    }

                    // ⑩ 设置页那一行：维护组 = 更新源 → 新引擎更新源 → 版本（两个后端共用一条设置页）
                    using (var fRow = new MainForm())
                    {
                        fRow.CreateControl();
                        using var sfRow = new SettingsForm(fRow, new Settings());
                        sfRow.CreateControl();
                        var line = sfRow.DumpLayoutRows()
                            .FirstOrDefault(x => x.StartsWith("settings-Ninfer", StringComparison.Ordinal)) ?? "";
                        // DEC-261：那条链已退役（muse / qwen4 不接 GitHub 更新），设置页不再摆这行填了也不生效的死配置。
                        var mi264 = line.IndexOf("维护", StringComparison.Ordinal);
                        var mTail264 = mi264 >= 0 ? line[mi264..] : "";
                        Check("㉓-10（DEC-266 订正）Ninfer「维护」组无版本行/无更新源/无「更新…」按钮，行序为「维护 → 引擎 exe 回退 → 改动前自动备份」",
                            mTail264.Length > 0 && !mTail264.Contains("更新源", StringComparison.Ordinal)
                            && !mTail264.Contains("更新…", StringComparison.Ordinal)
                            && !mTail264.Contains("版本", StringComparison.Ordinal)
                            && InOrder(mTail264, "维护", "引擎 exe 回退", "改动前自动备份"), line);
                    }
                }

                // DEC-259 / DEC-262：Ninfer 三引擎槽（qwen3.8 / muse / qwen4），兼容旧写 win / main / qwen
                {
                    var root259 = MainForm.Scratch("selftest-ninfer-dec259");
                    try
                    {
                        var dirWin = Path.Combine(root259, "win");
                        var dirMuse = Path.Combine(root259, "muse");
                        var dirQwen = Path.Combine(root259, "qwen4");
                        foreach (var d in new[] { dirWin, dirMuse, dirQwen }) Directory.CreateDirectory(d);
                        File.WriteAllText(Path.Combine(dirWin, "ninfer-serve-89.exe"), "");
                        File.WriteAllText(Path.Combine(dirMuse, "ninfer-serve.exe"), "");
                        File.WriteAllText(Path.Combine(dirQwen, "ninfer-serve.exe"), "");
                        File.WriteAllText(Path.Combine(dirMuse, "leaf.ninfer"), "");
                        File.WriteAllText(Path.Combine(dirQwen, "leaf.ninfer"), "");
                        var s259 = new Settings { NinferDir = dirWin, NinferDirMain = dirMuse, NinferDirQwen = dirQwen };

                        Check("DEC-259-1（DEC-262 扩）engine 名归一：正名 qwen3.8/muse/qwen4，旧写 win/main/qwen 与空缺省全归对应正名、大小写不敏感，非法拒",
                            NinferIni.NormalizeEngine("win") == NinferIni.EngineQwen38 && NinferIni.NormalizeEngine("qwen") == NinferIni.EngineQwen4
                            && NinferIni.NormalizeEngine("QWEN3.8") == NinferIni.EngineQwen38
                            && NinferIni.EngineOf(new NinferIni.Section { Engine = "main" }) == NinferIni.EngineMuse
                            && NinferIni.EngineOf(new NinferIni.Section { Engine = "MUSE" }) == NinferIni.EngineMuse
                            && NinferIni.EngineOf(new NinferIni.Section { Engine = "QWEN" }) == NinferIni.EngineQwen4
                            && NinferIni.EngineOf(new NinferIni.Section { Engine = " " }) == NinferIni.EngineQwen38
                            && NinferIni.IsValidEngine("main") && NinferIni.IsValidEngine("muse") && NinferIni.IsValidEngine("qwen4")
                            && !NinferIni.IsValidEngine("foo")
                            && NinferIni.IsNonRingEngine("main") && NinferIni.IsNonRingEngine("muse") && NinferIni.IsNonRingEngine("qwen4")
                            && !NinferIni.IsNonRingEngine("win"), NinferIni.EngineProblemText);

                        Check("DEC-259-2 三槽目录解析：qwen3.8 / muse / qwen4（及旧写 win/qwen）各回各家目录，main 旧写回 muse 目录，非法 engine 返回空串不猜",
                            MainForm.NinferDirFor(s259, "win") == dirWin
                            && MainForm.NinferDirFor(s259, "muse") == dirMuse
                            && MainForm.NinferDirFor(s259, "main") == dirMuse && MainForm.NinferDirFor(s259, "win") == dirWin
                            && MainForm.NinferDirFor(s259, "qwen4") == dirQwen && MainForm.NinferDirFor(s259, "qwen") == dirQwen
                            && MainForm.NinferDirFor(s259, "foo") == "",
                            MainForm.NinferDirFor(s259, "qwen4"));

                        var pWin = MainForm.NinferPlanFor(s259, new NinferIni.Section { Name = "a", Engine = "win", File = "x.ninfer" }, "--max-context 8192");
                        var pMuse = MainForm.NinferPlanFor(s259, new NinferIni.Section { Name = "b", Engine = "muse", File = "x.ninfer" }, "--max-context 8192");
                        var pQwen = MainForm.NinferPlanFor(s259, new NinferIni.Section { Name = "c", Engine = "qwen4", File = "x.ninfer" }, "--max-context 8192");
                        var pLegacy = MainForm.NinferPlanFor(s259, new NinferIni.Section { Name = "d", Engine = "main", File = "x.ninfer" }, "--max-context 8192");
                        Check("DEC-259-3 三槽启动计划：只有 win 注环环境变量与 -89 exe；muse / qwen 各用本槽目录的 ninfer-serve.exe 且不注环",
                            pWin.InjectRingEnv && pWin.ExePath.EndsWith("ninfer-serve-89.exe", StringComparison.OrdinalIgnoreCase)
                            && !pMuse.InjectRingEnv && pMuse.Dir == dirMuse && pMuse.ExePath == Path.Combine(dirMuse, "ninfer-serve.exe") && pMuse.Engine == NinferIni.EngineMuse
                            && !pQwen.InjectRingEnv && pQwen.Dir == dirQwen && pQwen.ExePath == Path.Combine(dirQwen, "ninfer-serve.exe") && pQwen.Engine == NinferIni.EngineQwen4
                            && pLegacy.Engine == NinferIni.EngineMuse && pLegacy.Dir == dirMuse,
                            $"win={pWin.ExePath}｜muse={pMuse.ExePath}｜qwen={pQwen.ExePath}");

                        Check("DEC-259-4 三槽护栏与并发旗标：qwen 与 muse 一样走无环判据（容量≥上下文、auto 放行、并发数归壳管），win 不放宽",
                            NinferIni.KvCapacityVsContextProblem("qwen4", "524288", "262144") is not null
                            && NinferIni.KvCapacityVsContextProblem("muse", "524288", "262144") is not null
                            && NinferIni.KvCapacityVsContextProblem("win", "524288", "262144") is null
                            && NinferIni.ValueProblem("kv-capacity", "auto", Wn, "qwen4") is null
                            && NinferIni.ValueProblem("kv-capacity", "auto", Wn, "win") is not null
                            && MainForm.UiFlagsFor(Wn, "qwen4").Contains("max-concurrency")
                            && MainForm.UiFlagsFor(Wn, "muse").Contains("max-concurrency")
                            && !MainForm.UiFlagsFor(Wn, "win").Contains("max-concurrency"), "三槽护栏分派核对");

                        Check("DEC-259-5 下拉项表按槽分派：qwen / muse 的池不套旧环三档、KV 表含 rk4v4，win 照旧",
                            MainForm.NinferItemsFor("pool", Wn, "qwen4").Count == 1
                            && MainForm.NinferItemsFor("pool", Wn, "muse").Count == 1
                            && MainForm.NinferItemsFor("pool", Wn, "win").Count == NinferIni.WinPools.Length + 1
                            && MainForm.NinferItemsFor("kv", Wn, "qwen4").Any(i => Equals(i.Tag, "rk4v4")), "下拉表核对");

                        Check("DEC-259-6 模型件叶子名按槽目录定位：同一个文件名在 muse / qwen 槽各自落到本槽目录",
                            MainForm.NinferWinArtifactPath(s259, "leaf.ninfer", "muse") == Path.Combine(dirMuse, "leaf.ninfer")
                            && MainForm.NinferWinArtifactPath(s259, "leaf.ninfer", "qwen4") == Path.Combine(dirQwen, "leaf.ninfer")
                            && MainForm.NinferWinArtifactPath(s259, "leaf.ninfer", "main") == Path.Combine(dirMuse, "leaf.ninfer"),
                            "叶子名解析核对");

                        var oldVerFake = MainForm.NinferExeVersionLineForTest;
                        try
                        {
                            MainForm.NinferExeVersionLineForTest = p => p.Contains("qwen4", StringComparison.OrdinalIgnoreCase)
                                ? "ninfer-serve v1.2.3 (nvcc 13.4.92, 89)"
                                : "ninfer-serve v9.9.9 (nvcc 13.4.92, 89)";
                            using var fV259 = new MainForm();
                            fV259.CreateControl();
                            fV259.SetNinferDirMainForTest(dirMuse);
                            fV259.SetNinferDirQwenForTest(dirQwen);
                            var vMuse = fV259.NinferVersionTextForTestOf("muse");
                            var vQwen = fV259.NinferVersionTextForTestOf("qwen4");
                            Check("DEC-259-7 版本行只读本槽 --version：muse 与 qwen 各报各目录里 exe 的版本，互不串号",
                                vMuse.Contains("v9.9.9") && !vMuse.Contains("v1.2.3")
                                && vQwen.Contains("v1.2.3") && !vQwen.Contains("v9.9.9"), $"muse={vMuse}｜qwen={vQwen}");
                        }
                        finally { MainForm.NinferExeVersionLineForTest = oldVerFake; }

                        using (var fS259 = new MainForm())
                        {
                            fS259.CreateControl();
                            using var sf259 = new SettingsForm(fS259, new Settings());
                            sf259.CreateControl();
                            var row259 = sf259.DumpLayoutRows()
                                .FirstOrDefault(x => x.StartsWith("settings-Ninfer", StringComparison.Ordinal)) ?? "";
                            var fromS = new Settings { NinferDirQwen = @"D:\qwen-custom-engine" };
                            var toS = new Settings { NinferDirQwen = "" };
                            MainForm.CopySettingsWindowFields(fromS, toS);
                            Check("DEC-259-8（DEC-264 扩）设置页「引擎」组：三对目录/更新源成对且无括号、NinferDirQwen 持久化与保存白名单齐",
                                !MainForm.RetiredCurrentKeys.Contains(nameof(Settings.NinferDirQwen))
                                && toS.NinferDirQwen == @"D:\qwen-custom-engine"
                                && InOrder(row259, "引擎", "Qwen3.8 引擎目录", "Qwen3.8 更新源", "Muse 引擎目录", "Muse 更新源", "Qwen4 引擎目录", "Qwen4 更新源", "空闲停服"),
                                row259.Length > 0 ? "设置页三行齐且拷贝过白名单" : "DumpLayoutRows 为空");
                        }
                    }
                    catch (Exception ex)
                    {
                        Check("DEC-259 用例块执行无异常（抛异常 = 中途截断不许假绿）", false, ex.ToString());
                    }
                    finally
                    {
                        try { MainForm.TryDeleteTree(root259); } catch { /* 清不掉下次启动兜底 */ }
                    }
                }

                // DEC-260：Ninfer 卡2 右上「打开网页」空槽里的只读引擎铭牌（只展示不选择，别页一格不动）
                try
                {
                    Check("DEC-260-1 铭牌文案与提示归一：铭牌直接显槽名 muse / qwen4 / qwen3.8，旧写归一，提示含目录与只读说明",
                        MainForm.NinferEngineBadgeText("main") == "muse"
                        && MainForm.NinferEngineBadgeText("MUSE") == "muse"
                        && MainForm.NinferEngineBadgeText("qwen4") == "qwen4"
                        && MainForm.NinferEngineBadgeText("win") == "qwen3.8" && MainForm.NinferEngineBadgeText("") == "qwen3.8"
                        && MainForm.NinferEngineBadgeTip(new Settings { NinferDirQwen = @"D:\qe" }, "qwen4").Contains(@"D:\qe")
                        && MainForm.NinferEngineBadgeTip(new Settings(), "muse").Contains("只读"), "铭牌纯函数核对");

                    using var fb260 = new MainForm();
                    fb260.CreateControl();
                    var page0 = fb260.ActiveModuleForTest;
                    try
                    {
                        fb260.SwitchModuleForTest("strata");
                        var webSlot = fb260.Card2SideSlotsForTest().web;
                        fb260.SwitchModuleForTest("ninfer");
                        var bWin = fb260.SetNinferEngineForTestReturnBadge(NinferIni.EngineQwen38);
                        fb260.SetNinferEngineForTest(NinferIni.EngineMuse);
                        var bMuse = fb260.NinferEngineBadgeForTest();
                        fb260.SetNinferEngineForTest("main");
                        var bLegacy = fb260.NinferEngineBadgeForTest();
                        fb260.SetNinferEngineForTest(NinferIni.EngineQwen4);
                        var bQwen = fb260.NinferEngineBadgeForTest();
                        var px = fb260.NinferBadgePixelsForTest();
                        Check("DEC-260-2（含 BUG-096 像素判据）铭牌占空槽、按钮在画外、字即换不截断，且真画出字形像素（非空壳底框）",
                            bWin.Bounds == webSlot && bQwen.Bounds == webSlot
                            && fb260.Card2SideSlotsForTest().web.Left < -1000
                            && bWin.Text == "qwen3.8" && bMuse.Text == "muse"
                            && bLegacy.Text == "muse" && bQwen.Text == "qwen4"
                            && bWin.FitsWidth && bMuse.FitsWidth && bQwen.FitsWidth
                            && bQwen.Tip.Contains("只读")
                            && px.WithText > 80 && px.Blank < 5,
                            $"badge={bQwen.Bounds} webSlot={webSlot} txt={bQwen.Text} 字形像素={px.WithText} 空白像素={px.Blank}");

                        fb260.SwitchModuleForTest("strata");
                        var bOnStrata = fb260.NinferEngineBadgeForTest();
                        var sWebStrata = fb260.Card2SideSlotsForTest().web;
                        fb260.SwitchModuleForTest("seppia");
                        var bOnSeppia = fb260.NinferEngineBadgeForTest();
                        var sWebSeppia = fb260.Card2SideSlotsForTest().web;
                        Check("DEC-260-3 非 Ninfer 页铭牌一律停在画外：Strata 与 Seppia 的「打开网页」回原位（DEC-276）",
                            bOnStrata.Bounds.Left < -1000 && bOnSeppia.Bounds.Left < -1000
                            && sWebStrata == webSlot && sWebStrata.Left >= 0
                            && sWebSeppia == webSlot && sWebSeppia.Left >= 0,
                            $"strataBadge={bOnStrata.Bounds} seppiaBadge={bOnSeppia.Bounds} seppiaWeb={sWebSeppia}");
                    }
                    finally { fb260.SwitchModuleForTest(page0); }
                }
                catch (Exception ex)
                {
                    Check("DEC-260 用例块执行无异常（抛异常 = 中途截断不许假绿）", false, ex.ToString());
                }

                Check("DEC-261-1 过期判据大扫除：gumbel-sampling 拼裸旗标且不归壳管（透传不被摘）；muse/qwen 放开 4096/16384 与 spec none、win 照旧",
                    NinferIni.KeysToArgv(new Dictionary<string, string> { ["gumbel-sampling"] = "true" }) == "--gumbel-sampling"
                    && NinferIni.KeysToArgv(new Dictionary<string, string> { ["gumbel-sampling"] = "false" }) == ""
                    && !MainForm.UiFlagsFor(Wn, "muse").Contains("gumbel-sampling")
                    && !MainForm.UiFlagsFor(Wn, "qwen4").Contains("gumbel-sampling")
                    && MainForm.NinferSectionEdits(new Settings(), "qwen4", new Dictionary<string, string>(), "qwen4").All(e => e.Flag != "gumbel-sampling")
                    && NinferIni.ValueProblem("prefill-chunk", "8192", Wn, "qwen4") is null
                    && NinferIni.ValueProblem("prefill-chunk", "8192", Wn, "muse") is null
                    && NinferIni.ValueProblem("prefill-chunk", "8192", Wn, "win") is not null
                    && NinferIni.ValueProblem("host-kv-mib", "32768", Wn, "muse") is null
                    && NinferIni.ValueProblem("host-kv-mib", "32768", Wn, "win") is not null
                    && NinferIni.ValueProblem("spec", "none", Wn, "qwen4") is null
                    && NinferIni.ValueProblem("spec", "dspark", Wn, "muse") is null
                    && NinferIni.ValueProblem("spec", "none", Wn, "win") is not null,
                    "非环两槽与旧环 win 护栏分派核对");

                // DEC-265：更新入口在各更新源行尾（写死槽位）+ 副行「当前版本」；撤「维护→版本」旧按钮
                try
                {
                    using var f265 = new MainForm();
                    f265.CreateControl();
                    using var sf265 = new SettingsForm(f265, new Settings());
                    sf265.CreateControl();
                    var row265 = sf265.DumpLayoutRows().FirstOrDefault(x => x.StartsWith("settings-Ninfer", StringComparison.Ordinal)) ?? "";
                    string seg265(string label)
                    {
                        var parts = row265.Split('|');
                        return parts.FirstOrDefault(p => p.Contains(label, StringComparison.Ordinal)) ?? "";
                    }
                    var sU = new Settings();
                    bool uOk = MainForm.NinferSetSlotUpdateUrl(sU, "qwen3.8", "https://u/38")
                        && MainForm.NinferSetSlotUpdateUrl(sU, "muse", "https://u/m")
                        && MainForm.NinferSetSlotUpdateUrl(sU, "qwen4", "https://u/q4")
                        && !MainForm.NinferSetSlotUpdateUrl(sU, "bad", "x");
                    Check("DEC-265-1 更新源行尾带「更新」按钮与「当前版本」副行（无策略说明长句）、URL 纯函数三槽互不串、副行格式干净",
                        seg265("Qwen3.8 更新源").Contains("当前版本") && seg265("Muse 更新源").Contains("当前版本") && seg265("Qwen4 更新源").Contains("当前版本")
                        && seg265("Muse 更新源").Contains("更新") && !seg265("Muse 更新源").Contains("只查最新 Release") && !seg265("Muse 更新源").Contains("不自动覆盖目录")
                        && MainForm.NinferFormatSlotSub("未知构建（abc…）· 点「更新…」查一次", "上游最新 v2") == "当前版本：未知构建（abc…）｜上游最新 v2"
                        && MainForm.NinferFormatSlotSub("v1", "") == "当前版本：v1"
                        && uOk && sU.NinferUpdateUrl == "https://u/38" && sU.NinferMuseUpdateUrl == "https://u/m" && sU.NinferMainUpdateUrl == "https://u/q4",
                        seg265("Muse 更新源"));
                }
                catch (Exception ex)
                {
                    Check("DEC-265 用例块执行无异常（抛异常 = 中途截断不许假绿）", false, ex.ToString());
                }

                // DEC-267：设置页行尾「更新」复用原三行更新窗（NinferSlotUpdatePane + UpdateForm），写死本槽不读下拉
                try
                {
                    using var host267 = new MainForm();
                    host267.CreateControl();
                    IUpdatePane p38 = new NinferSlotUpdatePane(host267, NinferIni.EngineQwen38);
                    IUpdatePane pmu = new NinferSlotUpdatePane(host267, NinferIni.EngineMuse);
                    IUpdatePane pq4 = new NinferSlotUpdatePane(host267, NinferIni.EngineQwen4);
                    IUpdatePane[] all = { p38, pmu, pq4 };
                    host267.SetNinferOfferForTest("v-dec267", "2026-12-23", skipped: false);
                    try
                    {
                        var litPane = all.First(p => p.Offer().Show);
                        using var ufLit = new UpdateForm(host267, litPane);
                        ufLit.CreateControl(); ufLit.RefreshUi();
                        var otherPane = all.First(p => !p.Offer().Show);
                        using var ufOther = new UpdateForm(host267, otherPane);
                        ufOther.CreateControl(); ufOther.RefreshUi();
                        Check("DEC-267-1 三槽更新窗取数面实现 IUpdatePane、键与标题各归各槽、报价只在本槽亮（不串到另两槽）",
                            all.Select(p => p.Key).Distinct().Count() == 3
                            && p38.DisplayName.Contains("Qwen3.8") && pmu.DisplayName.Contains("Muse") && pq4.DisplayName.Contains("Qwen4")
                            && all.All(p => !p.HasEngineOption) && all.Count(p => p.Offer().Show) == 1,
                            string.Join("｜", all.Select(p => p.Key + ":" + p.Offer().Show)));
                        Check("DEC-267-2 槽位取数面喂进原 UpdateForm 即用原三行窗（查看更新内容/更新/版本列），别槽窗不带这份报价",
                            ufLit.LayoutTextForTest().Contains("查看更新内容") && ufLit.LayoutTextForTest().Contains("[更新]")
                            && !ufOther.LayoutTextForTest().Contains("查看更新内容")
                            && litPane.CurrentVersion().Length > 0 && !litPane.CurrentVersion().StartsWith("当前版本", StringComparison.Ordinal),
                            "lit=" + ufLit.LayoutTextForTest() + " || other=" + ufOther.LayoutTextForTest());
                    }
                    finally { host267.ClearNinferOfferForTest(); }
                }
                catch (Exception ex)
                {
                    Check("DEC-267 用例块执行无异常（抛异常 = 中途截断不许假绿）", false, ex.ToString());
                }

                // DEC-264 / DEC-268（去括号 + 更新源进「引擎」组成对）：三槽独立更新源、Qwen4 zip 链锁 qwen4 目录、Muse 7z 整套链并保留打开发布页兜底
                try
                {
                    bool CopyMuseOk()
                    {
                        var fromS = new Settings { NinferMuseUpdateUrl = "https://github.com/owner/repo-x" };
                        var toS = new Settings();
                        MainForm.CopySettingsWindowFields(fromS, toS);
                        return toS.NinferMuseUpdateUrl == "https://github.com/owner/repo-x";
                    }

                    Check("DEC-264-1 三更新源各自独立持久化：NinferMuseUpdateUrl 默认 iamwavecut/ninfer-all、进 [Current] 反射、过设置页拷贝白名单，与另两槽互不串值",
                        new Settings().NinferMuseUpdateUrl == "https://github.com/iamwavecut/ninfer-all"
                        && !MainForm.RetiredCurrentKeys.Contains(nameof(Settings.NinferMuseUpdateUrl))
                        && new Settings().NinferMainUpdateUrl == "https://github.com/1314521gjy/sss-ninfer-4080s"
                        && CopyMuseOk(), "Muse 更新源持久化与拷贝核对");

                    var sRoute = new Settings { NinferDir = @"D:\d38", NinferDirMain = @"D:\dmuse", NinferDirQwen = @"D:\dqwen4" };
                    Check("DEC-264-2 三槽更新路由与 Qwen4 目录锁：qwen3.8(含 win/空)→单 exe 链、muse(含 main)→muse 整套链路由、qwen4(含 qwen)→zip 链且目录恒取 NinferDirQwen 非 Muse 目录、非法值空路由",
                        MainForm.NinferUpdateRouteFor("qwen3.8") == MainForm.RouteRingExe
                        && MainForm.NinferUpdateRouteFor("win") == MainForm.RouteRingExe
                        && MainForm.NinferUpdateRouteFor("") == MainForm.RouteRingExe
                        && MainForm.NinferUpdateRouteFor("muse") == MainForm.RouteMuseRelease
                        && MainForm.NinferUpdateRouteFor("main") == MainForm.RouteMuseRelease
                        && MainForm.NinferUpdateRouteFor("qwen4") == MainForm.RouteQwen4Zip
                        && MainForm.NinferUpdateRouteFor("qwen") == MainForm.RouteQwen4Zip
                        && MainForm.NinferUpdateRouteFor("foo") == ""
                        && MainForm.NinferDirFor(sRoute, NinferIni.EngineQwen4) == @"D:\dqwen4"
                        && MainForm.NinferDirFor(sRoute, NinferIni.EngineQwen4) != MainForm.NinferDirFor(sRoute, NinferIni.EngineMuse)
                        && MainForm.NinferDirFor(sRoute, NinferIni.EngineMuse) == @"D:\dmuse", "三槽更新路由核对");

                    var sampleJson264 = "[" +
                        "{\"draft\":true,\"tag_name\":\"2099-draft\",\"html_url\":\"https://example.invalid/draft\",\"published_at\":\"2099-01-01T00:00:00Z\",\"assets\":[{\"name\":\"ninfer-windows-x64-cuda13.4-sm89-d.7z.001\",\"browser_download_url\":\"https://example.invalid/d\"}]}," +
                        "{\"draft\":false,\"tag_name\":\"2026-12-01.1\",\"html_url\":\"https://example.invalid/old\",\"published_at\":\"2026-12-01T00:00:00Z\",\"assets\":[{\"name\":\"ninfer-windows-x64-cuda13.4-sm89-old.7z.001\",\"browser_download_url\":\"https://example.invalid/a\"}]}," +
                        "{\"draft\":false,\"tag_name\":\"2026-12-23.1\",\"html_url\":\"https://github.com/iamwavecut/ninfer-all/releases/tag/2026-12-23.1\",\"published_at\":\"2026-12-23T01:00:00Z\",\"assets\":[{\"name\":\"ninfer-windows-x64-cuda12.9-13.4-abc.7z.001\",\"browser_download_url\":\"https://example.invalid/dual\"},{\"name\":\"ninfer-windows-x64-cuda13.4-sm75-80-86-89-120a-abc.7z.001\",\"browser_download_url\":\"https://example.invalid/w89\",\"digest\":\"sha256:aa\",\"size\":776}]}" +
                        "]";
                    var rel264 = MainForm.ParseNinferMusePackageRelease(sampleJson264, "8.9");
                    Check("DEC-264-3 Muse 发布解析与「打开发布页」手动兜底：离线挑最新非 draft 且适配 sm89 的包、html_url/下载地址/摘要准；打开发布页只在来源一致且非空时出现",
                        rel264.Tag == "2026-12-23.1"
                        && rel264.PageUrl.EndsWith("/2026-12-23.1")
                        && rel264.FirstAssetName.Contains("cuda13.4-sm") && rel264.Volumes.Count == 1
                        && rel264.Volumes[0].Url == "https://example.invalid/w89" && rel264.Volumes[0].Size == 776
                        && MainForm.ParseNinferMusePackageRelease("not json", "8.9").Error.Length > 0
                        && MainForm.NinferMuseSecondaryLabel("muse", rel264.PageUrl, "https://a/repo", "https://a/repo") == "打开发布页"
                        && MainForm.NinferMuseSecondaryLabel("muse", rel264.PageUrl, "https://a/old", "https://a/new") is null
                        && MainForm.NinferMuseSecondaryLabel("qwen4", rel264.PageUrl, "https://a/repo", "https://a/repo") is null
                        && MainForm.NinferMuseSecondaryLabel("muse", "", "https://a/repo", "https://a/repo") is null, rel264.Tag + " / " + rel264.FirstAssetName);
                }
                catch (Exception ex)
                {
                    Check("DEC-264 用例块执行无异常（抛异常 = 中途截断不许假绿）", false, ex.ToString());
                }

                // DEC-268：Muse 切 7z 整套自动更新链（白名单保住用户脚本/configs，分卷齐才解，整套备份回滚），保留打开发布页手动兜底
                try
                {
                    const string dualN = "ninfer-windows-x64-cuda12.9-13.4-aaa.7z.001";
                    const string c129N = "ninfer-windows-x64-cuda12.9-sm60-61-70-75-80-86-89-aaa.7z.001";
                    const string c134N = "ninfer-windows-x64-cuda13.4-sm75-80-86-89-120a-aaa.7z.001";
                    var names = new[] { "ninfer-linux-x64-cuda13.4-sm75-80-89-aaa.7z.001", dualN, c129N, c134N };
                    MuseVolumeInfo V(string leaf) => new(leaf, "https://example.invalid/" + leaf, "sha256:x", 10);
                    string P(string part) => "pkg.7z." + part;
                    var volAssets = new List<MuseVolumeInfo> { V(P("002")), V(P("010")), V("other.7z.001"), V(P("001")) };
                    var sortedVols = MainForm.CollectMuseVolumes(volAssets, P("001"));
                    Check("DEC-268-1 7z 选包与分卷归组：compute_cap 8.9 归一成 sm89、优先含本机架构的 CUDA13 单包再退 Dual、排除 Linux；分卷按数值排且缺第 1 卷返回空",
                        MainForm.MuseSmTokenFromCap("8.9") == "89" && MainForm.MuseSmTokenFromCap("12.0a") == "120a"
                        && MainForm.PickMusePackageFirstName(names, "8.9") == c134N
                        && MainForm.PickMusePackageFirstName(names, "9.0") == dualN
                        && MainForm.PickMusePackageFirstName(names, "60") == dualN
                        && sortedVols.Count == 3 && sortedVols[0].Name == P("001") && sortedVols[1].Name == P("002") && sortedVols[2].Name == P("010")
                        && MainForm.CollectMuseVolumes(new List<MuseVolumeInfo> { V(P("002")) }, P("001")).Count == 0,
                        sortedVols.Count.ToString());

                    var pkgPaths = new[]
                    {
                        "pkg/ninfer-serve.exe", "pkg/ninfer.exe", "pkg/BUILD-INFO.json",
                        "pkg/backends/cuda13/ninfer-runtime.dll", "pkg/backends/cuda13/architectures.txt",
                        "pkg/run.bat", "pkg/chat.bat", "pkg/configs/params.json", "pkg/model-catalog.txt", "pkg/README.md",
                        "other/deep/ninfer-serve.exe", "pkg2/far/ninfer-serve.exe",
                    };
                    var mPlan = MainForm.PlanNinferMusePackage(pkgPaths);
                    var relSet = mPlan.Items.Select(x => x.Rel).ToList();
                    Check("DEC-268-2 解压白名单只换根 exe/DLL/BUILD-INFO 与 backends 全树：用户的 bat/configs/说明不动，目录外路径不进来；缺 serve 或缺 backends 即拒",
                        mPlan.Error.Length == 0
                        && relSet.Contains("ninfer-serve.exe") && relSet.Contains("BUILD-INFO.json")
                        && relSet.Contains("backends/cuda13/ninfer-runtime.dll") && relSet.Count == 5
                        && !MainForm.MusePackageRelFileAllowed("../x.exe")
                        && !MainForm.MusePackageRelFileAllowed("backends/../../x.dll")
                        && !MainForm.MusePackageRelFileAllowed("configs/a.dll")
                        && MainForm.PlanNinferMusePackage(new[] { "pkg/run.bat", "pkg/backends/cuda13/a.dll" }).Error.Length > 0
                        && MainForm.PlanNinferMusePackage(new[] { "pkg/ninfer-serve.exe" }).Error.Length > 0,
                        string.Join(",", relSet));

                    string verHomeDir = MainForm.Scratch("muse-bi-ver");
                    using var fMuseV = new MainForm();
                    fMuseV.CreateControl();
                    string dirBakMain = fMuseV.NinferDirMainForTest;
                    try
                    {
                        Directory.CreateDirectory(verHomeDir);
                        File.WriteAllBytes(Path.Combine(verHomeDir, "ninfer-serve.exe"), new byte[] { 1, 2 });
                        File.WriteAllText(Path.Combine(verHomeDir, "BUILD-INFO.json"), "{\"version\":\"2026-12-23.1\"}");
                        fMuseV.SetNinferDirMainForTest(verHomeDir);
                        Check("DEC-268-3 BUILD-INFO 版本解析与版本行优先读 BUILD-INFO（无它才回退 --version），Muse 记账两键进 [Current] 不退役",
                            MainForm.ParseMuseBuildInfoVersion("{\"version\":\"2026-12-23.1\"}") == "2026-12-23.1"
                            && MainForm.ParseMuseBuildInfoVersion("bad") == ""
                            && fMuseV.NinferVersionTextForTestOf("muse") == "2026-12-23.1"
                            && !MainForm.RetiredCurrentKeys.Contains(nameof(Settings.NinferMuseInstalledTag))
                            && !MainForm.RetiredCurrentKeys.Contains(nameof(Settings.NinferMuseInstalledSha)), fMuseV.NinferVersionTextForTestOf("muse"));
                    }
                    finally { fMuseV.SetNinferDirMainForTest(dirBakMain); try { MainForm.TryDeleteTree(verHomeDir); } catch { } }

                    var cands = MainForm.BuildSevenZipCandidates(@"D:\app", @"C:\PF", @"C:\PF86", @"D:\bin;E:\7z");
                    var exArgs = MainForm.BuildSevenZipExtractArgs(@"D:\dl\p.7z.001", @"D:\ex dir");
                    Check("DEC-268-4 7z 定位候选顺序与抽取参数（ArgumentList 原样传参不拼 shell）：先应用目录/标准安装目录再 PATH，解析出第一个存在的路径",
                        cands.Count > 4 && cands[0] == Path.Combine(@"D:\app", "7z.exe") && cands.Contains(@"E:\7z\7z.exe")
                        && MainForm.ResolveSevenZipFromCandidates(new[] { "A", "B", "C" }, x => x == "B") == "B"
                        && MainForm.ResolveSevenZipFromCandidates(new[] { "A" }, _ => false) == ""
                        && exArgs[0] == "x" && exArgs[1] == @"D:\dl\p.7z.001" && exArgs.Contains("-oD:\\ex dir") && exArgs.Contains("-y"), string.Join("|", exArgs));

                    string rbRoot = MainForm.Scratch("muse-rb");
                    try
                    {
                        var inst = Path.Combine(rbRoot, "install"); var bak = Path.Combine(rbRoot, "bak");
                        Directory.CreateDirectory(Path.Combine(inst, "backends", "cuda13"));
                        File.WriteAllText(Path.Combine(inst, "ninfer-serve.exe"), "old-exe");
                        File.WriteAllText(Path.Combine(inst, "BUILD-INFO.json"), "old-bi");
                        File.WriteAllText(Path.Combine(inst, "backends", "cuda13", "keep.dll"), "old-dll");
                        File.WriteAllText(Path.Combine(inst, "backends", "cuda13", "obsolete.dll"), "old-obs");
                        File.WriteAllText(Path.Combine(inst, "run.bat"), "user-run");
                        var bset = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ninfer-serve.exe", "BUILD-INFO.json" };
                        foreach (var f in Directory.EnumerateFiles(Path.Combine(inst, "backends"), "*", SearchOption.AllDirectories))
                            bset.Add(Path.GetRelativePath(inst, f).Replace('\\', '/'));
                        int bCount = MainForm.BackupNinferMuseFiles(inst, bak, bset);
                        File.WriteAllText(Path.Combine(inst, "ninfer-serve.exe"), "new-exe");
                        var new1 = Path.Combine(inst, "backends", "cuda13", "new.dll");
                        var new2 = Path.Combine(inst, "backends", "cuda12", "nv12.dll");
                        Directory.CreateDirectory(Path.GetDirectoryName(new2)!);
                        File.WriteAllText(new1, "new-dll"); File.WriteAllText(new2, "nv12");
                        MainForm.RollbackNinferMuse(inst, bak, new List<string> { new1, new2 });
                        Check("DEC-268-5 备份+覆盖+回滚闭环：旧 exe/DLL 恢复原字节、新增文件删掉且空目录收掉、用户 run.bat 全程不碰",
                            bCount == 4
                            && File.ReadAllText(Path.Combine(inst, "ninfer-serve.exe")) == "old-exe"
                            && File.ReadAllText(Path.Combine(inst, "backends", "cuda13", "keep.dll")) == "old-dll"
                            && File.ReadAllText(Path.Combine(inst, "backends", "cuda13", "obsolete.dll")) == "old-obs"
                            && !File.Exists(new1) && !File.Exists(new2) && !Directory.Exists(Path.Combine(inst, "backends", "cuda12"))
                            && File.ReadAllText(Path.Combine(inst, "run.bat")) == "user-run", "rollback roundtrip");
                    }
                    finally { try { MainForm.TryDeleteTree(rbRoot); } catch { } }
                }
                catch (Exception ex)
                {
                    Check("DEC-268 用例块执行无异常（抛异常 = 中途截断不许假绿）", false, ex.ToString());
                }

                // 2026-12-24：804 MB 分卷在 GitHub CDN 上频繁 EOF/RST，单次点击 4 轮预算不够 → 跨次缓存 + 30 轮续传
                var volA = new MuseVolumeInfo("pkg/ninfer-windows-x64.7z.001", "https://example.invalid/a",
                    "sha256:ABCDEF0123456789abcdef0123456789", 843449159);
                var volB = volA with { Size = 843449160 };
                var volC = volA with { Sha = "sha256:00000000000000000000000000000000" };
                var cacheDir = MainForm.MuseDownloadCacheDir();
                var cacheA = MainForm.MuseCachePath(cacheDir, volA);
                Check("DEC-268-6 Muse 下载缓存跨次复用：固定目录在 TempDir\\ninfer-muse-dl，文件名由叶子名+体积+sha 指纹定，换包不复用旧半截包且不越界",
                    cacheDir == Path.Combine(MainForm.TempDir(), "ninfer-muse-dl")
                    && cacheA == MainForm.MuseCachePath(cacheDir, volA)
                    && cacheA != MainForm.MuseCachePath(cacheDir, volB)
                    && cacheA != MainForm.MuseCachePath(cacheDir, volC)
                    && Path.GetDirectoryName(cacheA) == cacheDir
                    && MainForm.MuseCacheFileName("../evil.7z.001", 10, "sha256:abcdef0123456789") == "evil.7z.001.10.abcdef012345.part",
                    cacheA);

                Check("DEC-268-7 大包续传策略穷举：最多 30 轮、连续 3 轮零进展才删半截包、有进展就续传、已有半截包跳过 HttpClient 直接 Python",
                    Net.MaxDownloadAttempts == 30 && Net.MaxZeroProgressAttempts == 3
                    && Net.DownloadUseHttpFirst(0) && !Net.DownloadUseHttpFirst(1)
                    && !Net.DownloadShouldReset(100, 10, 1000, 3)
                    && !Net.DownloadShouldReset(10, 10, 1000, 2)
                    && Net.DownloadShouldReset(10, 10, 1000, 3)
                    && Net.DownloadShouldReset(10, 10, 0, 0)
                    && Net.DownloadShouldReset(1001, 10, 1000, 0), "续传策略");

                // 2026-12-27（DEC-273）：把 Muse 那条跨次缓存续传推广到全链（网络环境不稳）
                var dnUrl = "https://example.invalid/pkg-a.zip";
                var dnName = Net.CacheFileName(dnUrl, "dir/pkg-a.zip", 12345, "sha256:ABCDEF0123456789ffff");
                Check("DEC-273-1 全链跨次下载缓存命名：统一家 update-dl，叶子名+体积+sha 前 12 位+URL 指纹，换包不复用旧半截包",
                    dnName.StartsWith("pkg-a.zip.12345.abcdef012345.", StringComparison.Ordinal)
                    && dnName.EndsWith(".part", StringComparison.Ordinal)
                    && dnName == Net.CacheFileName(dnUrl, "dir\\pkg-a.zip", 12345, "abcdef0123456789ffff")
                    && dnName != Net.CacheFileName(dnUrl + "?v=2", "dir/pkg-a.zip", 12345, "sha256:ABCDEF0123456789ffff")
                    && dnName != Net.CacheFileName(dnUrl, "dir/pkg-a.zip", 12346, "sha256:ABCDEF0123456789ffff")
                    && dnName != Net.CacheFileName(dnUrl, "dir/pkg-a.zip", 12345, "sha256:0000000000000000ffff")
                    && Net.CacheFileName(dnUrl, "../evil.exe", 10, "").StartsWith("evil.exe.10.nosha.", StringComparison.Ordinal)
                    && MainForm.UpdateDownloadCacheDir() == Path.Combine(MainForm.TempDir(), "update-dl")
                    && Path.GetDirectoryName(MainForm.UpdateCachePath(dnUrl, "pkg-a.zip", 12345)) == MainForm.UpdateDownloadCacheDir(),
                    dnName);

                var dnProbeDir = Path.Combine(MainForm.TempDir(), "selftest-dl-cache-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(dnProbeDir);
                    var dnPart = Path.Combine(dnProbeDir, "part.bin");
                    File.WriteAllBytes(dnPart, new byte[1234]);
                    bool dnHit = Net.Download("https://example.invalid/selftest-only", dnPart,
                        Path.Combine(dnProbeDir, "no-python.exe"), out var dnErr,
                        expectSize: 1234, keepPartialOnCancel: true);
                    Check("DEC-273-2 跨次缓存命中：同长半截包直接认账、不删文件、不联网重试",
                        dnHit && dnErr.Length == 0 && File.Exists(dnPart) && new FileInfo(dnPart).Length == 1234,
                        dnErr);

                    // DEC-282：update-dl 被 tmp 兜底扫收走后并不存在，Net.Download 必须自己把 dest 的父目录建出来
                    // （否则七条链的 HttpClient 与 strata-launcher-net.py 全报 Could not find a part of the path）。
                    // 用 cancel 在首轮请求前收手 = 纯离线验「目录建出来了」这一件，不碰网络。
                    var dnNested = Path.Combine(dnProbeDir, "update-dl", "nested");
                    var dnNestedDest = Path.Combine(dnNested, "pkg.part");
                    Net.Download("https://example.invalid/selftest-only", dnNestedDest,
                        Path.Combine(dnProbeDir, "no-python.exe"), out _, cancel: () => true, keepPartialOnCancel: true);
                    Check("DEC-282-1 下载前自建 dest 父目录（缓存家被清掉后首次升级不报路径不存在）",
                        Directory.Exists(dnNested), dnNested);
                }
                finally { MainForm.TryDeleteTree(dnProbeDir); }

                // -1 = 实跑目录没有源码可扫（与 CodeHits 同口径）；开发目录必须严格 7 条，漏一条即红。
                Check("DEC-273-3 七条大包下载链全部开启跨次缓存（源码扫描，漏一条即红）",
                    CachedDownloadCallCount() is -1 or 7, CachedDownloadCallCount().ToString());

                // 2026-12-27（DEC-275）：成功后问一句是否删安装包，全链统一收口（含以后接入的新引擎）。
                var pkgListDir = Path.Combine(MainForm.TempDir(), "selftest-pkg-list-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(pkgListDir);
                    var pkgA = Path.Combine(pkgListDir, "a.zip");
                    var pkgB = Path.Combine(pkgListDir, "b.7z.001");
                    File.WriteAllText(pkgA, "x");
                    File.WriteAllText(pkgB, "y");
                    var listed = MainForm.ExistingUpdatePackages(new[] { "", "  ", Path.Combine(pkgListDir, "none.zip"), pkgA, pkgA.ToUpperInvariant(), pkgB, null! });
                    Check("DEC-275-2 删包名单只收确实存在且去重的文件（空路径/不存在的绝不进名单）",
                        listed.Length == 2 && listed.Contains(pkgA) && listed.Contains(pkgB), listed.Length.ToString());
                }
                finally { MainForm.TryDeleteTree(pkgListDir); }

                Check("DEC-275-1 七份更新链源码全部走统一「成功后问删安装包」收口（剥注释后逐份核对，未来加链不假红）",
                    UnifiedDeletePromptChainCheck() is -1 or 1, UnifiedDeletePromptChainCheck().ToString());
                Check("DEC-275-3 删包确认框回车与 Esc 都是「保留」（enterNo 只在统一收口启用，Confirm 真认这个参数）",
                    ChainLineHits("MainForm.Update.cs", "enterNo: true") is -1 or 1
                    && ChainLineHits("Dialogs.Manual.cs", "enterNo ? DialogResult.No : DialogResult.Yes") is -1 or 1,
                    ChainLineHits("MainForm.Update.cs", "enterNo: true") + "/" +
                    ChainLineHits("Dialogs.Manual.cs", "enterNo ? DialogResult.No : DialogResult.Yes"));
                Check("DEC-275-4 Strata 的 applied 只在两处成功分支置位（引擎同步失败不弹删包框）",
                    ChainLineHits("MainForm.UpdateWindow.cs", "applied = true;") is -1 or 2,
                    ChainLineHits("MainForm.UpdateWindow.cs", "applied = true;").ToString());

            }
    }

    // DEC-273：扫 Shell 下所有更新链的 Net.Download 调用点，数开了跨次缓存的条数。
    // needle 拆开拼，避免自检源码自己被扫进去；只认 MainForm.* 文件（自检文件不在其中）。
    static int CachedDownloadCallCount()
    {
        var root = SourceDir();
        if (root is null) return -1;
        string call = "Net." + "Download(";
        string flag = "keepPartial" + "OnCancel: true";
        int cached = 0;
        foreach (var f in SourceFiles(root))
        {
            if (!Path.GetFileName(f).StartsWith("MainForm.", StringComparison.OrdinalIgnoreCase)) continue;
            string text;
            try { text = File.ReadAllText(f); } catch { return -2; }
            int at = 0;
            while ((at = text.IndexOf(call, at, StringComparison.Ordinal)) >= 0)
            {
                int end = text.IndexOf(");", at, StringComparison.Ordinal);
                if (end < 0) return -3;
                if (text.Substring(at, end - at).Contains(flag, StringComparison.Ordinal)) cached++;
                at = end + 2;
            }
        }
        return cached;
    }

    // DEC-275：七份必需更新链源码（逐份核对，未来新增第 8 条不假红、注释冒充不算命中）。
    static readonly string[] UpdateChainSources =
    {
        "MainForm.UpdateWindow.cs", "MainForm.LlamaUpdate.cs", "MainForm.UpdateNinferWin.cs",
        "MainForm.UpdateNinferMain.cs", "MainForm.UpdateNinferMuse.cs",
        "MainForm.UpdateSeppia.cs", "MainForm.UpdateSeppia.Manual.cs"
    };

    // DEC-275：-1 = 实跑目录无源码跳过；1 = 七份必需链剥注释后都真调了统一收口；0 = 有缺失。
    // needle 拆开拼，避免自检源码自己被扫进去。
    static int UnifiedDeletePromptChainCheck()
    {
        if (SourceDir() is null) return -1;
        string call = "OfferDelete" + "UpdatePackages(";
        foreach (var name in UpdateChainSources)
            if (ChainLineHits(name, call) <= 0) return 0;
        return 1;
    }

    // 按文件剥注释数 needle 命中（与 CodeHits 同口径：块注释 /* */、行注释与行尾注释都不算，URL 里的 // 不算）。
    // -1 = 实跑目录无源码；-2/-3 = 文件读不到。
    static int ChainLineHits(string fileName, string needle)
    {
        var root = SourceDir();
        if (root is null) return -1;
        var f = FindSource(root, fileName);
        if (f is null) return -2;
        string text;
        try { text = File.ReadAllText(f); } catch { return -3; }
        // 块注释换成等量换行，行号不变；避免 /* OfferDeleteUpdatePackages( */ 冒充真调用。
        text = System.Text.RegularExpressions.Regex.Replace(text, @"/\*[\s\S]*?\*/",
            m => new string('\n', m.Value.Count(c => c == '\n')));
        string[] lines = text.Split('\n');
        int hits = 0;
        foreach (var raw in lines)
        {
            var line = raw.TrimStart();
            if (line.StartsWith("//")) continue;
            int cut = -1;
            for (int i = line.IndexOf("//", StringComparison.Ordinal); i >= 0; i = line.IndexOf("//", i + 2, StringComparison.Ordinal))
            {
                if (i > 0 && line[i - 1] == ':') continue;
                cut = i; break;
            }
            if (cut >= 0) line = line[..cut];
            if (line.Contains(needle, StringComparison.Ordinal)) hits++;
        }
        return hits;
    }
}
