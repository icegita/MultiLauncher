namespace MultiLauncher;

// 壳自己的设置（MultiLauncher.ini 持久化；旧名 StrataLauncher.ini 首启一次性改名，DEC-037）：只保存界面状态与「本机已存在的可调项」。
// 纪律：壳不改 Strata 项目里的任何文件；可调项在启动时物化成一份自己的运行配置（见 MainForm.Models.cs）。
public class Settings
{
    public string Root { get; set; } = @"D:\Strata";        // Strata 目录（含 .venv / strata-*.json；0.2.16 起源码在 terminal\ 下；2026-10-02 起改名去版本号）
    public string StrataUpdateUrl { get; set; } = "https://github.com/Niko1221/Strata";
                                                             // DEC-110④：Strata 那条更新链的上游仓库（网页或 api 地址都吃）。
                                                             // 以前写死在代码里；留空或认不出 owner/repo = 回落到默认那一头（不许因为改坏这格就没法检查）
    public string Model { get; set; } = "";                  // Strata 侧配置 tag，即 strata-<tag>.json
    public string LlamaModel { get; set; } = "";             // llama.cpp 侧选中的段名（B 段：两个模块各自记住选中）
    public string Port { get; set; } = "8080";
    public string Host { get; set; } = "127.0.0.1";          // 127.0.0.1 = 仅本机；0.0.0.0 = 局域网可访问
    public string ApiKey { get; set; } = "";
    public string ApiModel { get; set; } = "";               // API 调用时客户端填的 model 名（config 的 model_name）
    public string Gpu { get; set; } = "";                    // 留空 = 引擎自行选卡；0 = 单卡；0,2 = 多卡拆分（B 段后住 Strata 高级区）
    public string LayerSplit { get; set; } = "";             // 多卡时各后续卡的起始层，留空 = auto
    public string Context { get; set; } = "131072";          // --max-context
    public string Kv { get; set; } = "int8";                 // --kv：int8 / q4_0 / k8v4
    public bool KvResident { get; set; } = false;            // --kv-resident 32768（64K 以上才由 SETUP 默认打开）
    public string Spec { get; set; } = "4";                  // --spec
    public string SpecMinP { get; set; } = "0.5";            // --spec-min-p
    public string ExpertCache { get; set; } = "auto";        // --expert-cache
    public string Prefill { get; set; } = "auto";            // --prefill
    // —— 采样六格（2026-12-08）——
    // 落点不是 args，是运行产物 <tag>.json 的 `"sampling"` 块（Strata 的采样默认就住那儿，服务端启动时读一次：
    // `sampling_defaults_from_config` → 请求没带采样时用它）。留空 = **这个键不写** = 回落到模板里那一份 / 模型卡默认；
    // 模板里本来就有的键不会被删（壳只覆盖它自己填过的那几格）。改动要「停止 → 启动」才生效（实测：服务跑着改配置不认）。
    // 生效面 = 请求自己没带采样的客户端；客户端显式传 temperature 等仍以客户端为准。
    // 名字不带 Strata 前缀：`strata_models.ini` 一个模型一段、段里已有 Context / Kv / Spec 那一套无前缀键，
    // 这六格与它们同一张表（`ModelOwnedKeys`），带前缀反而成了段里的异类。
    public string Temperature { get; set; } = "";             // sampling.temperature
    public string TopP { get; set; } = "";                    // sampling.top_p
    public string TopK { get; set; } = "";                    // sampling.top_k（引擎上限 64，超了不静默截断，写前就拦）
    public string MinP { get; set; } = "";                    // sampling.min_p
    public string PresencePenalty { get; set; } = "";         // sampling.presence_penalty（服务端翻成 penalty_present）
    public string RepeatPenalty { get; set; } = "";           // sampling.repetition_penalty（服务端翻成 penalty_repeat）
    // （原 LowRam/--mmap-experts：2026-10-04 DEC-075 整链删除——界面上没有「低内存模式」了，
    //  ini 里旧键读不认、随下次保存自然消失；配置 args 里自带 --mmap-experts 则原样透传）
    public string Vision { get; set; } = "gpu";              // none / gpu / cpu（模型没配视觉时不可用）
    public string VramReserveMib { get; set; } = "700";      // --vram-reserve-mib
    public string ArenaPinGib { get; set; } = "";            // STRATA_ARENA_PIN_GIB；留空 = 沿用配置里的值（不覆盖），填值才写入
    public bool HeadLate { get; set; } = false;              // STRATA_HEAD_LATE（回旧加载位置，仅 A/B 用）
    // Qwen4 Loop（2 steps）：qwen4-35b-a3b 一族（族前缀）出面，裸 tag 与别族不出面（DEC-241）。三态字符串（DEC-236）：
    // 空 = 跟随模板（模板有 qwen4_loop 就带、没有就不带）；on = 强制写 qwen4_loop；off = 强制删该键。
    // 只落 [Current]、不进 17 格（那 17 格有 Length==17 硬断言）；物化写产物、不碰 D:\Strata 家底。
    // 值不用 bool 是留出"跟随模板"这一档 —— 他实测两份配置都加了 qwen4_loop，默认就照模板走、不被壳盖掉。
    public string Qwen4Loop { get; set; } = "";
    // Qwen4 的草稿数（DEC-242）：qwen4 一族**真管草稿窗口**的是配置顶层的 `qwen4_mtp_spec`，不是 args 里的 `--spec`
    //（那个只是"没有 MTP 时的下限"，引擎要求 >= 2）。这一格与 `Spec` **共用界面那一格**「投机解码」：
    // qwen4 显示/写它，别族仍走 `Spec` → `--spec`（别族行为一个字不变）。
    // 空串 = 跟随模板（模板的 `qwen4_mtp_spec`），模板也没有就按 3（SETUP 的默认值）。
    // 名字不带 Strata 前缀、进 `ModelOwnedKeys`：家在 `strata_models.ini` 该模型那一段（跟着模型走）。
    public string Qwen4MtpSpec { get; set; } = "";
    public string Parallel { get; set; } = "1";              // Strata 的并发请求数（0.1.66 起）：配置的 parallel，服务端翻成引擎的 --batch N；1 = 一次一条，单卡不拆层最多 8；留空 = 不写
    public string ExtraArgs { get; set; } = "";              // 原样追加到 Strata 引擎参数末尾
    public string ReasoningEffort { get; set; } = "";        // 共享默认思考档（2026-10-04）：none / low / medium / high；留空 = 不写（聊天页里设的照旧）。写进运行配置同名的 <tag>.shared-settings.json
    public bool OpenBrowser { get; set; } = true;            // 就绪后自动打开网页
    // WakeOnRequest / LlamaRouteMode 已随统一路由形态删除（DEC-277）：旧 ini 键读不认、随下次保存消失。
    // 四个模块都只有「按需唤醒」这一档：引擎跑内部端口、壳守公开口，请求到达时按 model 名唤醒。
    public string InternalPort { get; set; } = "";           // 内部端口；留空 = 公开端口 + 1
    public string IdleStopMinutes { get; set; } = "10";      // 空闲停服分钟数；留空 = 关
    public bool AutoStartService { get; set; } = false;      // 遗留字段（B 段拆成每模块一个）；只为迁移旧 ini 保留读入
    public bool AutoStartStrata { get; set; } = false;       // 打开启动器后自动启动 Strata 服务/网关
    public bool AutoStartLlama { get; set; } = false;        // 打开启动器后自动拉起 llama-server
    public bool AutoStartWithWindows { get; set; } = false;  // 开机自启（HKCU Run）
    public bool SaveLog { get; set; } = false;               // 日志同时写入 logs\<模块>.log（按模块分文件）
    // —— 通用 Tab（开关类：改了即时生效并落盘）——
    public bool HideToTrayOnStart { get; set; } = false;     // 随系统启动时保持后台常驻、不弹主窗口
    public bool CloseToTray { get; set; } = true;            // 点 ✕ 隐藏窗口到托盘（原为固定行为，改为可配）
    public bool StopServiceOnExit { get; set; } = true;      // 退出启动器时同步结束由本程序启动的服务
    public bool FilterDebugInfo { get; set; } = true;        // 界面隐藏引擎的调试/噪声行（`Program.NoiseContains` 那些形状 + `LogNoise` 那八类引擎台账；只挡界面）
    // DEC-163：`EngineFullLedger`（「引擎调试日志（写全量）」）整套退役 —— 八类引擎台账文件照记（简单去重），
    // 过滤只管界面。旧键读不认、随下次保存消失（口径同 LowRam DEC-075 / LlamaUseRawIni DEC-079）。
    public bool ShowStatusBar { get; set; } = true;         // 底部状态栏（预填充/解码/MTP）；关掉整条区域都不占位（DEC-041）
    // DEC-125②（用户点名"打开开关时下方拓展出子选项，可以复选若干显示选项"）：勾了哪些档 = csv，项与次序都在
    // `MainForm.StatItemDefs` 那张表里（表外 id 读到时忽略，别为了一格手改把状态栏弄炸）。
    // **默认 = 现有那三档**（升级当天界面一个字都不变），其余档由人到设置页里勾出来。
    // DEC-128②：本键的语义 = 「实时」（可带平均的行）/「唯一勾选」（其余行）那一枚的勾选集合 —— 语义没动，
    // 只是带平均的两行多出一枚**独立**的「平均」（见下一键）。
    public string StatusBarItems { get; set; } = "prefill,decode,mtp";
    // 其中哪些档把「平均」也显示出来（`平均|当前`）。只有表里 HasAvg 的两行吃这一格 ——
    // 他的原话："平均不是每个参数都有,如勾选 decode 时,才出现 decode 这个的平均值复选"。
    // DEC-128②（他挑的"同排两枚独立"）：与上一键**各自独立** —— 勾「平均」不再要求先勾「实时」，
    // 只勾平均 = 状态栏只出平均值；老 ini（两键都存在但平均没见过独立语义）读出来照旧（默认也不会有平均独立的情形）。
    public string StatusBarAvg { get; set; } = "prefill,decode";
    // DEC-128②：九行的**全量视觉次序**（设置页拖出来的先后，勾没勾都记）。留空 = 还没存过新键的老 ini ——
    // 读取时按 `StatRowOrder(StatusBarItems)` 兜底（正是升级前那一套），任一格存过一次之后就是九个 id 全量。
    // 为什么要它：平均独立之后「只勾平均」的行也有次序，光凭 Items/Avg 两键推不出并集在整排里的位置。
    public string StatusBarOrder { get; set; } = "";
    // —— 模块开关（B 段地基，DEC-024：关闭 = 全隐身——不扫描其模型、不探活、不起进程、界面剔除）——
    // 至少启用一个（设置窗保存时拦 + 启动时兜底，见 ModuleRegistry）。
    public bool EnableStrata { get; set; } = true;           // Strata 模块
    public bool EnableLlama { get; set; } = true;            // llama.cpp 模块
    public bool EnableNinfer { get; set; } = true;           // Ninfer 模块（DEC-096：第三个模块；2026-12-16 起单后端 WIN，无后端开关）
    public string ActiveModule { get; set; } = "strata";     // B 段：主区上次激活的模块页（strata / llama / ninfer）
    // 左栏「模块状态」的折叠态（2026-10-15 他点名：折叠态横排三个「灯 + 简称」、悬浮出完整状态；
    // 并明确"记住上次"）—— 所以它落 [Current]，点一次折叠按钮就落一次盘（不是参数格，不进「保存」那套）。
    public bool LightsCollapsed { get; set; } = false;       // false = 展开（默认，与加折叠之前的界面一致）

    // ================= Ninfer（DEC-096；2026-12-16 起单后端 WIN，WSL 后端移除）=================
    // 「服务怎么跑」这一档归 [Current]；「这一件怎么起」那一批格子**不落 [Current]**
    //（家底 = exe 同目录那份 ninfer_models.ini 的对应段，见 NinferIni.cs；口径同 DEC-079 的 llama 侧）。
    public string NinferModel { get; set; } = "";            // 选中的段名 = 对外 model-id
    public string NinferPort { get; set; } = "8068";         // 公开端口（卡1 那格可编辑 = 壳网关听的口）。**不复用全局 Settings.Port**（DEC-083）
    public string NinferInternalPort { get; set; } = "";     // 引擎实际绑的内部口；留空 = 公开口 + 1（= 8069），且「实际占用也避让」
    public string NinferIdleWin { get; set; } = "10";        // 空闲停服（分钟）；2026-12-16 起 Ninfer 只有 WIN 一侧，阈值只此一份
    public string GpuWakeWaitSec { get; set; } = "300";      // DEC-157 起三模块共用：请求从公开口进来时等显存/等冷起的上限（秒；可配到 600，超时回 504）。旧键 NinferWakeWaitSec 由 ParseConfigLines 认一次
    public string GpuMutex { get; set; } = "queue";         // **跨模块**显存互斥处理（DEC-157 起 Strata / llama / Ninfer 三族同一档，旧键 NinferGpuMutex 认一次）：queue 排队等 / reject 直接报错（默认排队等，DEC-083 第 6 条；DEC-097② 起 off 档已退役，旧值由 GpuMutexMode 兜成 queue）
    public string NinferDir { get; set; } = @"D:\infer-engine\engine";  // 旧环引擎目录（段里 engine 缺省 = win：ninfer-serve-89.exe 与两个 27B 件都在这）
    // DEC-259：Muse 槽引擎目录（段里 engine = muse 或旧写 main 的段用它；存储属性名 NinferDirMain 沿用不改）。
    // 目录里放 ninfer-serve.exe 与它依赖的 6 个 DLL（avcodec-62 / avformat-62 / avutil-60 / swresample-6 / swscale-9 / z）
    // —— DLL 只从 exe 所在目录加载，所以壳起它时 WorkingDirectory 也落在这里。
    public string NinferDirMain { get; set; } = @"D:\infer-engine\engine\main";   // DEC-259：engine = muse（及旧写 main）的引擎目录
    public string NinferDirQwen { get; set; } = @"D:\infer-engine\engine\qwen4";   // DEC-259 / DEC-262：engine = qwen4（旧写 qwen 兼容）的专属引擎目录
    public string NinferUpdateUrl { get; set; } = "https://github.com/1314521gjy/ninfer-fusion-kvmem/releases";
                                                              // WIN 那条更新链的发布页（网页或 api 地址都吃，同 llama 那条）
    // DEC-264（方案甲）：Qwen4 槽的更新源（存储属性名 NinferMainUpdateUrl 沿用，避免废键）。
    // 默认上游 `1314521gjy/sss-ninfer-4080s`（zip 整套包，目标目录锁死 NinferDirQwen，只动 qwen4 目录）。
    public string NinferMainUpdateUrl { get; set; } = "https://github.com/1314521gjy/sss-ninfer-4080s";
    // DEC-264 / DEC-268：Muse 槽的更新源（默认 iamwavecut/ninfer-all）—— 7z 整套自动更新（另保留「打开发布页」手动兜底）。
    public string NinferMuseUpdateUrl { get; set; } = "https://github.com/iamwavecut/ninfer-all";
    // DEC-268：Muse 最近一次经本链装上的 tag + exe sha（辅助记账；本机版本展示优先读 BUILD-INFO.json 的 version）
    public string NinferMuseInstalledTag { get; set; } = "";
    public string NinferMuseInstalledSha { get; set; } = "";
    // 本机装的是哪一版（DEC-097④ 同一条纪律：有出处才记）：升级成功后写 tag + 那支 exe 的 sha256；
    // 检查时只有"记录的 sha 与现在这支 exe 逐字节相同"才认这个 tag —— 被人在本机换过就按"不是这条链装的"处理。
    public string NinferMainInstalledTag { get; set; } = "";
    public string NinferMainInstalledSha { get; set; } = "";
    public bool AutoStartNinfer { get; set; } = false;       // 打开启动器后自动启动 Ninfer
    public string NinferSkipVersion { get; set; } = "";      // 已跳过的远端版本（三条链各一份：Strata / llama / Ninfer）

    // —— DEC-097④：两侧的版本**查出来就固定**（旧行为 = 只在内存里，点过一次「更新…」才看得见）——
    // 存"版本 + 当时那支可执行的 sha256"这一对，而不是只存版本串：WIN 那侧本地算 sha 很便宜（读一次盘），
    // 所以能判"缓存还作不作数"——exe 被人换过 = 缓存失效，宁可报「未知构建」也不报一个过时的号。
    public string NinferWinVersion { get; set; } = "";       // 上次反查到的 WIN 侧版本 tag（空 = 从没查出来过）
    public string NinferWinVersionSha { get; set; } = "";    // 那次反查对应的本地 exe sha256（裸 hex，小写）

    // —— Ninfer 高级区/卡2/卡1 的界面载体（家底都在 ninfer_models.ini 的那一段里，随 RetiredCurrentKeys 不落 [Current]）——
    public string NinferCtx { get; set; } = "";                  // --max-context
    public string NinferKvDtype { get; set; } = "";              // --kv-dtype
    public string NinferPool { get; set; } = "";                 // --kv-capacity（设备池）
    public string NinferHostKib { get; set; } = "";              // --host-kv-mib（主机缓存 MiB）
    public string NinferPrefill { get; set; } = "";              // --prefill-chunk
    public string NinferSpec { get; set; } = "";                 // --spec（取值按后端各一张）
    public string NinferDraft { get; set; } = "";                // --draft-tokens
    public string NinferMaxTokens { get; set; } = "";            // --default-max-tokens
    // 并发数（--max-concurrency）只在无环引擎槽（engine = muse / qwen4，含旧写 main / qwen）的段有界面格；qwen3.8 旧环原样透传。
    //（旧环那代硬拒 mc>1，给格子 = 给陷阱）。名字沿用 WSL 时代退役的那个键（已在 RetiredCurrentKeys 里），
    // 所以它不落 [Current]、只当界面载体。
    public string NinferConcurrency { get; set; } = "";
    // （NinferSharedPrefix 整属性已删 —— DEC-107 他第 1 条「去掉共享前缀上限」：界面不再管这枚旗标，
    //   段里写着的 `--max-shared-prefixes 0` 原样透传；旧 ini 里那个键读到就命中"没这个属性"被忽略，
    //   随下次保存自然消失 —— 口径同 LowRam，DEC-075）
    public string NinferExtraArgs { get; set; } = "";            // 原样追加到 ninfer 起服务命令行末尾（DEC-107；不进段里的 args）
    public string NinferTemperature { get; set; } = "";          // --temperature
    public string NinferTopP { get; set; } = "";                 // --top-p
    public string NinferTopK { get; set; } = "";                 // --top-k
    public string NinferPresence { get; set; } = "";             // --presence-penalty
    public string NinferEffort { get; set; } = "";               // --default-reasoning-effort（空白 = 不写这枚旗标）
    public bool NinferLmHead { get; set; }                       // --lm-head-draft

    // ================= Seppia（第四模块，2026-12-22；外部引擎 F:\Seppia\bin\seppia.exe）=================
    // 服务/身份/端口/开关落 [Current]（反射读写）；模型那一档的路径与参数是界面载体，
    // 家底在 data\config\seppia\<档名>.ini（默认档 = seppia.ini；随 RetiredCurrentKeys 不落 [Current]，见 MainForm.SeppiaConfig.cs）。
    public bool EnableSeppia { get; set; } = true;               // Seppia 模块
    public string SeppiaModel { get; set; } = "";                // 选中的模型 tag（默认档 IQ4_XS；多档机制保留）
    public string SeppiaDir { get; set; } = @"F:\Seppia";        // Seppia 安装目录（exe = bin\seppia.exe）
    public string SeppiaPort { get; set; } = "8070";             // 公开端口（壳网关听的口）
    public string SeppiaInternalPort { get; set; } = "";         // 引擎实际绑的内部口；留空 = 公开口 + 1（8071），撞车自动避让
    public string SeppiaIdleWin { get; set; } = "10";            // 空闲停服（分钟）
    public bool AutoStartSeppia { get; set; } = true;            // 打开启动器后自动启动 Seppia 网关（2026-12-22 改默认 True）
    public bool SeppiaAutoStartMigrated { get; set; } = false;   // 一次性迁移标记：旧 ini 缺这个键时把 AutoStartSeppia 升成 True
    public string SeppiaUpdateUrl { get; set; } = "https://github.com/sfumato-ai/seppia";   // 远端仓库 / releases 地址
    public string SeppiaSkipVersion { get; set; } = "";          // 跳过的那一版 tag
    public string SeppiaModelPath { get; set; } = @"F:\Seppia\models\Agentic387-UD-IQ4_XS\Qwen4-35B-A3B-Agentic387-UD-IQ4_XS.gguf";
    public string SeppiaDrafterPath { get; set; } = @"F:\Seppia\models\dflash2";
    public string SeppiaVisionPath { get; set; } = @"F:\Seppia\models\mmproj-BF16.gguf";
    public string SeppiaCtx { get; set; } = "524288";            // --ctx（所有并发槽共享的 KV 池上限）
    public string SeppiaKv { get; set; } = "int8";               // KV 精度：int8（默认，上限 1M）/ seal2（2-bit，上限 2M）
    public string SeppiaEffort { get; set; } = "xhigh";          // --default-effort；空白 = 不写这枚旗标
    public string SeppiaPleIo { get; set; } = "ram";             // --ple-io（每档一份，默认 ram = UVA pinned zero-copy GPU gather）
    public bool SeppiaVision { get; set; } = true;               // 视觉：关 = 不传 --vision 与 vision 量化
    public string SeppiaExtraArgs { get; set; } = "";            // 原样追加到命令行末尾（走参数护栏）
    // 高级区：采样六格（空白 = 不写，用引擎默认）+ 并发数（--max-batch，默认 1，上限 16）
    public string SeppiaTemperature { get; set; } = "";          // --temperature [0,2]
    public string SeppiaTopP { get; set; } = "";                 // --top-p (0,1]
    public string SeppiaTopK { get; set; } = "";                 // --top-k 整数，0 = off
    public string SeppiaMinP { get; set; } = "";                 // --min-p [0,1]
    public string SeppiaPresence { get; set; } = "";             // --presence-penalty [-2,2]
    public string SeppiaRepeatPenalty { get; set; } = "";        // --repeat-penalty >0（1 = off）
    public string SeppiaMaxBatch { get; set; } = "1";            // --max-batch 1..16

    public string LlamaCtx { get; set; } = "";               // llama 卡2「上下文」= ini 段的 ctx-size（DEC-079 起可编辑、住段里，不再落 [Current]）
    public string LlamaKv { get; set; } = "";                // llama 卡2「KV 精度」= cache-type-k / cache-type-v 的显示串「k / v」
    public bool LlamaFlashAttn { get; set; }                 // llama 高级区「flash-attn」两态开关 = 段里的 flash-attn（DEC-079；界面载体，不落 [Current]）
    // —— llama.cpp Tab ——
    // M1 已接上：这些项驱动 llama-server 的拉起（合并 ini 覆盖、--models-max、--sleep-idle-seconds）。
    public string LlamaDir { get; set; } = @"D:\llama-b11259-bin-win-cuda-13.5-x64"; // 含 llama-server.exe
    public string RouterIni { get; set; } = "";                                     // 已退役（DEC-079）：家底固定 = exe 同目录的 llama_models.ini，见 MainForm.RouterIniPath()。留着只为读旧 ini 里那条老路径，一次性把文件搬到实跑目录（搬完不再写回 [Current]）
    public string LlamaModelsDir { get; set; } = "";                                 // 可选；不参与壳的扫描，也不传给 server（DEC-012）
    public string LlamaInternalPort { get; set; } = "";                              // 留空 = 公开端口 + 2
    public string LlamaModelsMax { get; set; } = "1";                                // --models-max
    public string LlamaSleepIdleMinutes { get; set; } = "5";                         // DEC-151：空闲卸载**分钟数**（与 Strata「空闲停服」/ Ninfer「空闲阈值」同单位），传 --sleep-idle-seconds 时 ×60
                                                                                     // 留空/0 = 不自动卸（不传旗标 = 引擎默认 -1）；旧键 LlamaSleepIdleSeconds（秒）由 ParseConfigLines 一次性换算后退役
    public string LlamaUpdateUrl { get; set; } = "https://github.com/ggml-org/llama.cpp/releases";
    // 「用原始 ini 启动」(LlamaUseRawIni) 与 merged.ini 一起退役（DEC-079 取消融合层）：
    // 属性直接删掉（旧 ini 里那个键读不认、随下次保存消失，口径同 LowRam DEC-075）。
    // llama 高级项（DEC-079 起：这些值住在 llama_models.ini 选中模型那一段里，[Current] 已不再写它们，
    // 属性只当界面载体 —— 见 MainForm.RetiredCurrentKeys）。留空 = 这一段与全局都没写 = 用引擎默认。
    // （flash-attn / context-shift 原来有开关，2026-10-01 被删；flash-attn 在 DEC-079 以"两态开关 + 写选中段"回来，
    //   context-shift 照旧不在界面里。）
    public string LlamaTemperature { get; set; } = "";
    public string LlamaTopP { get; set; } = "";
    public string LlamaTopK { get; set; } = "";
    public string LlamaMinP { get; set; } = "";
    public string LlamaPresencePenalty { get; set; } = "";
    public string LlamaRepeatPenalty { get; set; } = "";
    public string LlamaSpecDraftNMax { get; set; } = "";
    public string LlamaSpecType { get; set; } = "";          // llama 高级区「投机方式」= 段里的 spec-type（DEC-145；空白 = 删键回继承）
    public string LlamaMmprojOffload { get; set; } = "";     // llama 高级区「视觉」= 段里的 mmproj-offload（"true" = GPU / "false" = CPU / "" = 跟随全局；DEC-145）
    public string LlamaExtraArgs { get; set; } = "";         // 原样追加到 llama-server 命令行末尾（DEC-075；不进合并 ini）
    // 思考深度（2026-10-04，替换原「并行数」）：合并 ini 的 reasoning-effort；留空 = 用 ini 里的值（[*] 段照旧透传）
    public string LlamaReasoningEffort { get; set; } = "";
    public string SkipVersion { get; set; } = "";            // 已跳过的远端版本
    public string LlamaSkipVersion { get; set; } = "";       // llama.cpp 各跳各的（DEC-049：与 Strata 那份互不影响）
    // DEC-232：Strata 那条链「源码 + 引擎」两样东西，同步引擎从"必做"改成"可选"（更新窗第三行那枚勾选，默认勾上）。
    // 落 [Current]，反射读写不必登记；它**不是设置页的字段**，所以不进 CopySettingsWindowFields 那份手写白名单
    //（那趟是从 `_config.Current` 原地改字段，不新建对象，因此不会把这一格冲掉）。
    public bool SyncEngineOnUpgrade { get; set; } = true;    // 升级源码时是否顺带同步引擎（false = 只覆盖源码）

    // ================= 本程序自更新（DEC-202，第 4 条链）=================
    // 「本程序」不是引擎后端、不进模块表，但它照样要一格更新源与一份跳过位 —— 都落 [Current]。
    // [Current] 是反射全属性读写，新键不必登记读写代码；但设置页保存那一趟是**手写白名单**
    //（MainForm.CopySettingsWindowFields），新字段不加进去 = 点「保存」即丢值（静默，不是编译错）。
    public string AppUpdateUrl { get; set; } = "https://github.com/icegita/MultiLauncher";
                                                              // 本程序那条更新链的上游仓库（网页或 api 地址都吃，口径同另三条）。
                                                              // 留空或认不出 owner/repo = 回落到上面这个默认值（填坏不瘫痪整条链）
    public string AppSkipVersion { get; set; } = "";          // 已跳过的远端版本（与另三条链同族，各记各的）

    public Settings Clone() => (Settings)MemberwiseClone();
}

public class Config
{
    public Settings Current { get; set; } = new();
    // 预设（旧 [Preset:模块:名] 段）已拆（2026-10-04，DEC-073）：参数只有一份家底 —— [Current]（全局项）
    // + 每个 Strata 模型各一段（DEC-206 起搬出本 ini，现在住 data\config\strata\strata_models.ini，DEC-210）；旧 ini 里遗留的 [Preset:] 段解析时**识别并跳过**
    // （不读进任何东西，防漏进 [Current]），随下一次保存自然消失。别再把预设加回来。

    // 每个 Strata 模型自己的参数快照（DEC-064）：键 = 模型 tag，值 = 只填了「模型家底」那批字段的 Settings。
    // 为什么非要有它：以前所有模型共用 [Current] 里的一份扁平值，而换模型时只有 tag 被记进配置、
    // 参数只进了界面 —— 于是「下拉是 iq3_s、上方模型名却是 swift-1.5-iq3_xxs」（用户 2026-10-04 反馈）。
    public Dictionary<string, Settings> ModelSnaps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    internal const string ModelSnapPrefix = "Model:";
    internal const string LegacyPresetPrefix = "Preset:";   // 只用于解析时认出来并跳过（DEC-073）

    internal static string ModelSnapKey(string tag) => ModelSnapPrefix + tag;

    internal static bool IsModelSnap(string section) => section.StartsWith(ModelSnapPrefix, StringComparison.Ordinal);

    internal static string ModelSnapTag(string section) => section[ModelSnapPrefix.Length..].Trim();
}
