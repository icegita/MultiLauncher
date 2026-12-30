using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MultiLauncher;

// 模型扫描（两个后端各扫各的目录、估算大小、就绪判定）。2026-10-15 从 MainForm.Models.cs 整段搬出，一行未改。
public partial class MainForm
{
    // ---------------- 扫描 ----------------

    internal static List<ModelEntry> ScanModels(string root)
    {
        var list = new List<ModelEntry>();
        if (!Directory.Exists(root)) return list;
        foreach (var file in Directory.EnumerateFiles(root, "strata-*.json"))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".shared-settings.json", StringComparison.OrdinalIgnoreCase)) continue;
            var tag = name["strata-".Length..^".json".Length];
            string modelName = tag, note = "", modelPath = "";
            bool ready = true;
            try
            {
                var node = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
                var argv = (node?["args"] as JsonArray)?.Select(x => x?.GetValue<string>() ?? "").ToList() ?? new List<string>();
                modelName = node?["model_name"]?.GetValue<string>() ?? tag;
                string? Arg(string flag)
                {
                    var i = argv.IndexOf(flag);
                    return i >= 0 && i + 1 < argv.Count ? argv[i + 1] : null;
                }
                var pack = Arg("--pack");
                var native = Arg("--native");
                var mtp = Arg("--mtp");
                var model = Arg("--model");
                modelPath = model ?? native ?? "";
                if (model is not null)
                {
                    var ple = Arg("--ple-gguf");
                    var tok = node?["tokenizer"]?.GetValue<string>() ?? "";
                    // Muse-Glimmer 一族：--model <GGUF> + tokenizer 目录，**没有** --ple-gguf / --pack / --native。
                    // 就绪 = GGUF 在、tokenizer 目录里有 vocab.json（dflash 与 mmproj 是可选附件，引擎会自动降级）。
                    // tokenizer 目录同样优先取 config 的 tokenizer 字段，缺该字段才回退到 --model 同目录下的 tokenizer\。
                    if (ple is null && model.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
                    {
                        var tokDir = tok.Length > 0
                            ? tok
                            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(model)) ?? "", "tokenizer");
                        if (!File.Exists(model)) { ready = false; note = "GGUF 模型文件不存在（--model）"; }
                        else if (!File.Exists(Path.Combine(tokDir, "vocab.json")))
                        { ready = false; note = "tokenizer 目录里没有 vocab.json"; }
                    }
                    else
                    {
                        // .strata 档（Qwen4 那一族）：--model <.strata> + --ple-gguf <PLE.gguf>，**没有** --pack/--native。
                        // 就绪 = 两枚文件都在、tokenizer 目录里有 vocab.json。
                        // 注意：带 --model 就按这一支判，不再走下面的 GGUF 判定（两者不会同时出现在一份配置里）。
                        if (!File.Exists(model)) { ready = false; note = ".strata 模型文件不存在（--model）"; }
                        else if (ple is null) { ready = false; note = "配置里缺 --ple-gguf"; }
                        else if (!File.Exists(ple)) { ready = false; note = "PLE 文件不存在（--ple-gguf）"; }
                        else
                        {
                            var tokDir = tok.Length > 0
                                ? tok
                                : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(model)) ?? "", "tokenizer");
                            if (!File.Exists(Path.Combine(tokDir, "vocab.json")))
                            { ready = false; note = "tokenizer 目录里没有 vocab.json"; }
                        }
                    }
                }
                else if (argv.Contains("--model")) { ready = false; note = "--model 后面没有文件路径"; }
                else if (pack is null || native is null) { ready = false; note = "配置里缺 --pack/--native"; }
                else if (!Directory.Exists(pack)) { ready = false; note = "pack 目录不存在"; }
                else if (!File.Exists(Path.Combine(pack, "tokenizer", "vocab.json"))) { ready = false; note = "pack 还没生成 tokenizer"; }
                else if (!File.Exists(native)) { ready = false; note = "GGUF 模型文件不存在"; }
                else if (mtp is not null && !File.Exists(Path.Combine(mtp, "experts.bin"))) { ready = false; note = "MTP 草稿层不完整"; }
            }
            catch (Exception ex) { ready = false; note = "配置读取失败: " + ex.Message; }
            list.Add(new ModelEntry(tag, file, modelName, ready, note)
                { SizeText = ModelSize.EstimateStrata(file), ModelPath = modelPath });
        }
        return list;
    }

    // llama.cpp 侧的模型列表：只读解析 llama_models.ini 的 section（后端拉起在 MainForm.Llama.cs）
    internal static List<ModelEntry> ScanLlamaModels(string iniPath)
    {
        var list = new List<ModelEntry>();
        foreach (var m in LlamaIni.ReadModels(iniPath))
        {
            bool ready = m.GgufPath.Length > 0 && File.Exists(m.GgufPath);
            var note = m.GgufPath.Length == 0 ? "ini 的该段没有 model = ..." : ready ? "" : "GGUF 文件不存在";
            list.Add(new ModelEntry(m.Name, m.GgufPath, m.Name, ready, note)
            {
                Backend = ModelEntry.BackendLlama,
                SizeText = ModelSize.EstimateLlama(m),
            });
        }
        return list;
    }

    /// <summary>DEC-236：哪些模型出面「Loop（2 步）」开关 —— qwen4-35b-a3b 这一族的每一份配置：.strata 的三档
    /// （compact / balanced / ultra）、Unsloth 的 UD 各档、ISTA-DASLab 的 GSQ-RCO 各档。判据按族前缀（`qwen4-35b-a3b-`
    /// 加档位后缀）、不分大小写；裸 tag `qwen4-35b-a3b` 与别族（iq3_s / swift）不出面。
    /// 引擎侧的 Loop 是按模型架构给的（qwen4_family.LOOP_READY：GGUF 的每一档在 CUDA 上都是 True），所以按族判定
    /// 不会露出一个跑不了的开关。判据只认 tag，不读配置文件 —— 显示条件与「模板里有没有 qwen4_loop 键」解耦
    /// （否则他现在这份模板没键、开关就永远不露脸）。</summary>
    internal static bool IsQwen4LoopModel(string tag) =>
        tag.StartsWith("qwen4-35b-a3b-", StringComparison.OrdinalIgnoreCase);

    /// <summary>DEC-237：qwen4 一族的通用判定（思考档位也按这一组 tag 换表，与 Loop 那枚同一族）。</summary>
    internal static bool IsQwen4Model(string tag) => IsQwen4LoopModel(tag);

    // DEC-238 自检出口：读 / 拨那枚 Loop 开关。走真实的 CheckedChanged 链（`_qwen4LoopTouched` 照常置位），
    // 不另开一条"直接写值"的后门 —— 否则自检测的就不是用户那一击。
    internal bool Qwen4LoopSwitchCheckedForTest => _swQwen4Loop.Checked;
    internal void SetQwen4LoopForTest(bool on) => _swQwen4Loop.Checked = on;

    // ---- DEC-242：qwen4 的「投机解码」格 = 草稿数（产物顶层的 qwen4_mtp_spec） ----
    // 文案只有一个家：高级区 AddAdv 的提示与"置灰时换的那一句"都取这里，别在别处另抄一份。
    internal const string SpecTip = "--spec/qwen4_mtp_spec：MTP 每轮草稿 token 数（qwen4 写进 qwen4_mtp_spec；没有 MTP 时这一格置灰）";
    internal const string SpecGreyTip = "Loop 开着时 MTP 不工作，草稿数不生效";

    /// <summary>这一格此刻该不该置灰。三个触发点都要重算（ApplySettings 推视图 / Loop 开关那一拨 / 切模型）：
    /// · 别族（iq3_s / swift-*）永远可编辑 —— 行为一个字不变；
    /// · qwen4：Loop 开着、或模板 `qwen4_mtp_mode = "off"` → 不可编辑（这时候真正管草稿数的那条路不成立）。
    /// 「Loop 开着」读**开关当前面**，不读 Settings：空档下开关的亮灭本来就按"模板有没有 qwen4_loop"推出来，
    /// 而拨了没保存时 `_config.Current` 里还是旧的三态值（读它会让置灰慢一拍）。</summary>
    void RefreshQwen4SpecUi()
    {
        var tag = SelectedTag();
        bool grey = IsQwen4Model(tag)
            && (_swQwen4Loop.Checked || Qwen4MtpModeOff(_config.Current.Root, tag));
        if (_txtSpec.Enabled == grey) _txtSpec.Enabled = !grey;   // UserPaint 控件 Enabled 变化不保证重绘（DEC-020 的教训）
        Tip.Set(_txtSpec, grey ? SpecGreyTip : SpecTip);
    }

    // 自检出口：「投机解码」格的读写 / 可编辑态 / 当前提示。写走真实 TextChanged 链（`_qwen4MtpSpecTouched` 照常置位）。
    internal string SpecBoxForTest => _txtSpec.Text;
    internal void SetSpecForTest(string v) => _txtSpec.Text = v;
    internal bool SpecBoxEnabledForTest => _txtSpec.Enabled;
    internal string SpecTipForTest => Tip.TextOf(_txtSpec);

    /// <summary>「已下载但未配置」的认法（DEC-234）：**一个模型目录可以对应多个量化档**。
    /// qwen4 那一族是 `models\qwen4-35b-a3b\` 一个目录，配置却是 `strata-qwen4-35b-a3b-balanced.json` /
    /// `-ud-q4_k_xl.json` 好几份（SETUP 每装一档写一份）；旧判据按「目录名 == tag」一对一认，
    /// 于是已配好的目录被长期误报成"已下载但未配置"（他那台机器 2026-12-05 就是这个形状，
    /// 还连带把「模型卡→日志卡间距」那条判据顶红 —— 提示行不为空时它本来就不该量 12px）。
    /// 认法：tag 与目录名全等（不分大小写），或 tag 以「目录名-」起头（变体的后缀）。</summary>
    internal static bool ModelDirCoveredByTags(string dirName, IEnumerable<string> tags)
    {
        foreach (var t in tags)
            if (string.Equals(t, dirName, StringComparison.OrdinalIgnoreCase)
                || t.StartsWith(dirName + "-", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>模板是否走 Muse-Glimmer 内置视觉（--mmproj / --vision-mode）：这一族不吃 Qwen 的
    /// <c>vision</c> 块与 <c>--vision</c>，壳的「视觉」格要映射到 <c>glimmer_vision_device</c>。</summary>
    internal static bool IsGlimmerConfig(JsonObject? node)
    {
        if (node is null) return false;
        if (string.Equals(StrOf(node["family"]), "glimmer", StringComparison.OrdinalIgnoreCase)
            || string.Equals(StrOf(node["arch"]), "muse-glimmer", StringComparison.OrdinalIgnoreCase)) return true;
        return (node["args"] as JsonArray)?.Any(x => x is JsonValue jv
            && jv.TryGetValue<string>(out var v) && (v == "--mmproj" || v == "--vision-mode")) == true;
    }

    /// <summary>「已下载但未配置」的第二条认法：模板 tag 不必按模型目录名起头，只要 --model / --native
    /// 真指向这个目录里的文件，就算已配好（Muse-Glimmer 一族就是目录 Muse-Glimmer-1.5-30b、tag glimmer-*）。</summary>
    internal static bool ModelDirCoveredByModelPath(string dirName, IEnumerable<ModelEntry> entries)
    {
        foreach (var e in entries)
        {
            if (e.ModelPath.Length == 0) continue;
            string? dir;
            try { dir = Path.GetDirectoryName(Path.GetFullPath(e.ModelPath)); }
            catch (Exception) { continue; }   // 模板里写了非法/超长路径：跳过这一条，不让 RefreshModels 在 UI 线程崩
            if (dir is not null && string.Equals(Path.GetFileName(dir.TrimEnd('\\', '/')), dirName,
                    StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // 模型数据目录：Strata 目录下的 Strata-data，或与 Strata 目录同级的 Strata-data。
    internal static string FindDataDir(string root)
    {
        var a = Path.Combine(root, "Strata-data");
        if (Directory.Exists(a)) return a;
        var parent = Directory.GetParent(root.TrimEnd('\\', '/'));
        if (parent is not null)
        {
            var b = Path.Combine(parent.FullName, "Strata-data");
            if (Directory.Exists(b)) return b;
        }
        return "";
    }

    // 重扫模型目录 + 解析 llama.cpp ini，并刷新下拉、提示行、高级区。
    // **全量重扫**的调用点就这几处（别再加，尤其别加在下拉展开或服务启停/网关启停上 —— 那会白扫一遍还刷一屏日志）：
    //   · 外壳启动（MainForm 构造）
    //   · SETUP 窗口关闭（RunSetup 挂的 Exited）
    //   · 设置页改了 Strata 目录 / 模块开关（MainForm.Util.cs）
    // DEC-284 起所有升级 / 回退收尾都走 RefreshModels(onlyKey)（Strata 的取消与下载解压校验失败干脆不重扫），
    // DEC-097⑤ 当年留「Strata 升级全量」的理由（一次动多家）已随四模块家底各自收口而不成立。
    // 2026-10-02（DEC-033）：服务启停不【全量】重扫——那两个时点列表多半没变，扫了只有噪音。
    // 2026-10-25（DEC-222）：但「删掉某模型的配置段 → 停止再启动」确实会让列表变，所以启停那一刻补了一条
    // **带戳的窄路径**：只重扫那一个模块的列表 + 重摆下拉，不碰本函数尾部那三段、也不打扫描行 ——
    // 走 RescanModelsIfHomeChanged（MainForm.ModelRescan.cs），别在启停处直接调本函数。
    void RefreshModels() => RefreshModels(null);

    /// <summary>DEC-097⑤：<c>onlyKey</c> = 只有那一个模块的家底变了（Ninfer 切后端 / 某一侧恢复备份 / 某一侧升级完成）。
    /// 不传 = 全量重扫（启动、SETUP、Strata 升级那种确实会一次动到多家的时点）。
    /// 为什么要分：以前 Ninfer 页点一下后端方块走的是全量重扫，于是 Strata 与 llama 各多一行扫描日志
    /// —— 分流规则没错（标了模块的行只在本模块页显示），但那两行是**替 Ninfer 的动作记到别人账上**，
    /// 切到那两页会凭空多出没做过的操作，<c>logs\strata.log</c> / <c>logs\llama.log</c> 也一样被污染。</summary>
    void RefreshModels(string? onlyKey)
    {
        var root = _config.Current.Root;
        // 模块开关（B 段地基，DEC-024）：关闭 = 全隐身——不扫描它的模型（下拉 / 网关列表随之剔除）。
        bool strataOn = ModuleRegistry.StrataEnabled(_config.Current);
        bool llamaOn = ModuleRegistry.LlamaEnabled(_config.Current);
        bool ninferOn = ModuleRegistry.NinferEnabled(_config.Current);
        bool seppiaOn = ModuleRegistry.SeppiaEnabled(_config.Current);
        bool wantStrata = onlyKey is null || onlyKey == ModuleRegistry.Strata.Key;
        bool wantLlama = onlyKey is null || onlyKey == ModuleRegistry.Llama.Key;
        bool wantNinfer = onlyKey is null || onlyKey == ModuleRegistry.Ninfer.Key;
        bool wantSeppia = onlyKey is null || onlyKey == ModuleRegistry.Seppia.Key;
        if (wantStrata) _models = strataOn ? ScanModels(root) : new List<ModelEntry>();
        // llama.cpp 侧：解析家底那段 ini 出列表与估算（DEC-079 起这一份也能就地写；拉起在 MainForm.Llama.cs）
        if (wantLlama) _llamaModels = llamaOn ? ScanLlamaModels(RouterIniPath()) : new List<ModelEntry>();
        // Ninfer 侧（DEC-096）：段就是事实（2026-12-16 起单后端 WIN）
        if (wantNinfer) _ninferModels = ninferOn ? ScanNinferModels() : new List<ModelEntry>();
        // Seppia 侧（第四模块，2026-12-22）：单固定档
        if (wantSeppia) _seppiaModels = seppiaOn ? ScanSeppiaModels() : new List<ModelEntry>();
        EnsureActiveModuleValid();

        // 停用的模块连扫描日志都不打（全隐身）；本轮没重扫的模块也不打（DEC-097⑤）
        if (strataOn && wantStrata)
        {
            LogS($"已扫描 {_models.Count} 个 Strata 模型配置 ({root})");
            foreach (var m in _models.Where(m => !m.Ready))
                LogS($"  模型 {m.Tag} 未就绪：{m.Note}");
        }
        if (llamaOn && wantLlama)
        {
            LogL($"已解析 {_llamaModels.Count} 个 llama.cpp 模型（{RouterIniPath()}）");
            foreach (var m in _llamaModels.Where(m => !m.Ready))
                LogL($"  llama.cpp 模型 {m.Tag} 不可用：{m.Note}");
        }
        if (ninferOn && wantNinfer)
        {
            LogN($"已解析 {_ninferModels.Count} 个 Ninfer 模型（{NinferIniPath()}）");
            foreach (var m in _ninferModels.Where(m => !m.Ready))
                LogN($"  Ninfer 模型 {m.Tag} 不可用：{m.Note}");
        }
        else if (!ninferOn && _ninferModels.Count > 0) _ninferModels = new List<ModelEntry>();   // 模块停用 = 全隐身
        if (seppiaOn && wantSeppia)
        {
            LogP($"已解析 {_seppiaModels.Count} 个 Seppia 模型（{SeppiaIniPathFor(SeppiaTag(_config.Current))} 等）");
            foreach (var m in _seppiaModels.Where(m => !m.Ready))
                LogP($"  Seppia 模型 {m.Tag} 不可用：{m.Note}");
        }
        else if (!seppiaOn && _seppiaModels.Count > 0) _seppiaModels = new List<ModelEntry>();

        var data = strataOn && wantStrata ? FindDataDir(root) : "";
        var unconfigured = new List<string>();
        var modelsDir = data.Length > 0 ? Path.Combine(data, "models") : "";
        if (modelsDir.Length > 0 && Directory.Exists(modelsDir))
        {
            foreach (var d in Directory.GetDirectories(modelsDir))
            {
                var n = Path.GetFileName(d);
                if (ModelDirCoveredByTags(n, _models.Select(m => m.Tag))) continue;
                if (ModelDirCoveredByModelPath(n, _models)) continue;
                if (Directory.EnumerateFiles(d, "*.gguf").Any()) unconfigured.Add(n);
            }
        }
        // DEC-097①：Ninfer 页在家底缺失时，那一行说的是它自己的事 —— 模型下拉与那一圈格子的家底
        // 就是那份文件，缺了界面只会一片空白（用户实测："文件没有，导致现在无法启动，也看不到模型参数"）。
        // 只在**当前页是 Ninfer** 时顶掉 Strata 那条，另两页的提示一字不动。
        var homeMissing = ninferOn && ActiveView.Key == NinferKey && !File.Exists(NinferIniPath());
        // 本轮没重扫 Strata（DEC-097⑤ 那批作用域调用）就别动那条"未配置"提示，否则 Ninfer 的一次点击
        // 会把 Strata 页的提示行擦掉；家底缺失那一句照说，它是 Ninfer 自己的落点。
        if (wantStrata || homeMissing)
            SetHint(homeMissing ? NinferHomeMissingText(NinferIniPath())
                : unconfigured.Count == 0
                ? ""
                : "已下载但未配置：" + string.Join("、", unconfigured) + " —— 在设置页 Strata 节里点「运行 SETUP」配好后即可在此切换");
        if (unconfigured.Count > 0) LogS("已下载但未配置的模型: " + string.Join(", ", unconfigured));

        // 2026-10-02 反馈（BUG-027："加载模型时上方填的参数变回初始值"）：推视图前先把当前页的编辑
        // 收进 _config.Current——PushCard2ForActiveModule 是**从 _config.Current 推**的，不收就会用
        // 旧的已保存值把用户刚改的格子盖回去（加载/停止/服务退出都会走到这里）。
        _config.Current = CollectSettings();
        RefreshModuleScopedUi();    // 页头分段 / 卡2 / 卡3（含选中恢复）/ 左栏 / 状态灯（B 段整块视图）
        OnModelChanged();
        RefreshStatusUi();

        // DEC-222：这一趟刚按文件扫过，把**列表戳**记成最新 —— 之后拉起服务时"文件真变了才重扫"。
        // 只记本轮真扫过的模块（DEC-097⑤ 的作用域口径照旧）；与参数戳分开记，见 MainForm.ModelRescan.cs 那个文件头。
        if (wantStrata) _strataListStamp = StrataListStamp();
        if (wantLlama) _llamaListStamp = LlamaListStamp();
        if (wantNinfer) _ninferListStamp = NinferListStamp();
        if (wantSeppia) _seppiaListStamp = SeppiaListStamp();
    }

    ModelEntry? SelectedModel() => _cboModel.Selected?.Tag as ModelEntry;

    // 卡3 下拉（B 段）：只列激活模块的模型（分组标题自然消失），并恢复它自己上次的选中。
    // 事件被 _applying 压住——切页/重扫是"换视图"，不触发"载入模型参数"。
    // 第 0 轮 DEC-094：模型表与"选中记在哪一格"都从 ActiveView 要。
    void RebuildModelList()
    {
        _applying = true;
        _cboModel.SetItems(BuildModelItems());
        var tag = ActiveView.TagOf(_config.Current);
        if (tag.Length > 0) SelectModel(tag);
        if (_cboModel.Selected is null)
        {
            var src = ActiveView.Models();
            var first = src.FirstOrDefault(m => m.Ready) ?? src.FirstOrDefault();
            if (first is not null) _cboModel.SelectByTag(first);
        }
        _applying = false;
        var sel = SelectedTag();
        if (sel.Length > 0) ActiveView.SetTag(_config.Current, sel);
    }

    // 下拉的项：只列激活模块的模型，每项尾部带估算大小（B 段：分页后不再需要分组标题）
    List<DarkItem> BuildModelItems()
    {
        var src = ActiveView.Models();
        var items = src.Select(ToItem).ToList();
        if (items.Count == 0) items.Add(new DarkItem { Text = "（没有可用模型）", Enabled = false });
        return items;
    }

    DarkItem ToItem(ModelEntry m) => new()
    {
        Text = m.Display, Right = m.SizeText, Tag = m, Badge = ModelLoadedBadge(m),
    };

    // 「已加载」判据（DEC-065，纯函数供自检穷举）：这一枚模型此刻是不是真的在显存里。
    // · llama 侧 = 它的 router 报了 loaded/loading（models-max>1 时可以同时标好几枚）
    // · Strata 侧 = 本壳拉起的进程跑的就是它（_runningTag）；网关在听但模型已空闲停掉 → 不标，
    //   端口上是**外部**拉起的服务也一律不标 —— 不知道它加载了哪个，宁可不标也不标错。
    internal const string LoadedBadgeText = "已加载";

    // 第 0 轮的 bool 分岔参数换成按模块键走：三个模块三种"这件在不在显存里"的判据，
    // 再多一个模块时这里仍然是同一张 switch（加模块不许在这里长 if）。
    internal static string ModelLoadedBadgeFor(string backend, bool llamaModelLoaded,
                                               bool strataProcessRunsThisTag, bool ninferProcessRunsThisTag,
                                               bool seppiaProcessRunsThisTag = false)
        => backend switch
        {
            ModelEntry.BackendLlama => llamaModelLoaded ? LoadedBadgeText : "",
            ModelEntry.BackendNinfer => ninferProcessRunsThisTag ? LoadedBadgeText : "",
            ModelEntry.BackendSeppia => seppiaProcessRunsThisTag ? LoadedBadgeText : "",
            _ => strataProcessRunsThisTag ? LoadedBadgeText : "",
        };

    string ModelLoadedBadge(ModelEntry m) => ModelLoadedBadgeFor(
        m.Backend,
        _llamaLoaded.Contains(m.Tag),
        _process is { HasExited: false } && string.Equals(_runningTag, m.Tag, StringComparison.OrdinalIgnoreCase),
        NinferRunning && string.Equals(_ninferRunningTag, m.Tag, StringComparison.OrdinalIgnoreCase),
        SeppiaRunning && string.Equals(_seppiaRunningTag, m.Tag, StringComparison.OrdinalIgnoreCase));

    // 加载状态变了就把下拉里那几枚状态词原地刷一遍（不重建列表：重建会吞掉选中项与展开态）
    void RefreshModelBadges() => _cboModel.RefreshBadges(it =>
        it.Tag is ModelEntry m ? ModelLoadedBadge(m) : "");

    // 模型相关的可用性：模型没配视觉就禁用视觉项。
    // （「低内存模式」已于 2026-10-04 DEC-075 整链删除：开关 / Settings.LowRam / --mmap-experts 接管都没了——
    //  配置 args 里若自带 --mmap-experts 属于原样透传，壳不再删也不再补。）
    void OnModelChanged()
    {
        // DEC-236：Loop 开关的 shown 谓词按当前 tag 算，换模型必须重排一次高级区，
        // 否则从 qwen4 切到别族（或切回来）那枚开关还在/还没露脸。
        // 守卫：构造早期（BuildAdvancedItems 之前）这里还没有开关表，空排一次会把高度设成 0。
        if (_advStrataToggles.Count > 0) _advStrata.Height = AdvLayout(_advStrata);
        SetReasoningItemsFor(SelectedTag());   // DEC-237：思考档位换表（qwen4 = effort 四档）
        RefreshQwen4SpecUi();                  // DEC-242：「投机解码」格按新 tag 重算可编辑态（qwen4 / 别族 / Loop）
        var m = SelectedModel();
        if (m is null)
        {
            _cboVision.Enabled = false;
            return;
        }
        // 「这份模型配置里有没有视觉块」= 只有 Strata 那一族成立：**按 Strata 判，不是按"不是 llama"判**。
        // DEC-097 实跑抓到的 13 秒假死就在这儿：Ninfer 的 ModelEntry.ConfigPath 是那只 14 GB 的 .ninfer，
        // 第三个模块进来时这里没跟着改（还是两模块时代的 `== llama 就跳过`），于是切到 WIN 后端
        // 就把 .ninfer 当 JSON 整读一遍（File.ReadAllText 到 14 GB 直接 OOM 边缘跑十几秒），
        // 而 WSL 那侧的件路径是 /home/... 在 Windows 上秒失败 → 所以"只有 WSL→WIN 卡"。
        if (!ReadsModelConfigForVision(m.Backend))
        {
            _cboVision.Enabled = false;
            return;
        }
        bool hasVision = false, glimmer = false;
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(m.ConfigPath)) as JsonObject;
            glimmer = IsGlimmerConfig(node);
            // Glimmer 的视觉内置在引擎里（--mmproj / --vision-mode），没有 Qwen 那种 vision 块，
            // 但它一样有 GPU / CPU 两档可选，别把这一族 permanently 锁在「关闭」。
            hasVision = node?["vision"] is JsonObject || glimmer;
        }
        catch { /* 扫描时已报过 */ }

        _cboVision.Enabled = hasVision;
        if (!hasVision && VisionValue() != "none")
        {
            SetVision("none");
            LogS("模型 " + m.Tag + " 的配置里没有视觉块：视觉已置为「关闭」（要开视觉请跑 SETUP）");
        }
        Tip.Set(_cboVision, glimmer
            ? "让模型读图片（--mmproj，Glimmer 内置视觉）；GPU 为默认"
            : hasVision
            ? "让模型读图片（--vision）；GPU 为默认，CPU 省显存但很慢"
            : "该模型的配置里没有视觉块：需跑 SETUP 开启视觉后此项才可用");
    }

    /// <summary>要不要为这个模型读一次"配置里有没有视觉块"。**只有 Strata 那一族要**：
    /// Strata 的 <c>ConfigPath</c> 是几 KB 的 <c>strata-&lt;tag&gt;.json</c>，
    /// llama 的是几 GB 的 GGUF、Ninfer 的是几 GB 的 <c>.ninfer</c> —— 按 JSON 整读一遍就是十几秒的界面假死。
    /// 判据给的是"是不是 Strata"而不是"是不是 llama"，加第四个模块时不会再漏一次（DEC-094 那条教训的同族）。</summary>
    internal static bool ReadsModelConfigForVision(string backend) => backend == ModelEntry.BackendStrata;

    // 把某个模型 strata-<tag>.json 里的可调项读进 Settings：换模型时界面显示的就是该模型自己的参数。
    // 必要性：SETUP 写进去的值是该机该模型的合理默认（例如 128K 上下文时 --kv-resident 32768 是打开的、
    // 视觉块是否可用、显卡是怎么定的），壳若用一套硬编码默认值就会把这些静默改掉。
    // 把某个模型的运行配置读进 Settings：DEC-064 起有两个来源共用这套解析 ——
    // 配置模板 <Strata 目录>\strata-<tag>.json（SETUP 写的那份，只读）与物化出来的 data\config\strata\<tag>.json
    // （该模型此刻真正生效的那份，用于一次性迁移建快照）。
    internal static bool ReadKnobsFromModel(string root, string tag, Settings s)
        => ReadKnobsFromFile(Path.Combine(root, "strata-" + tag + ".json"), s);

    internal static bool ReadKnobsFromFile(string path, Settings s)
    {
        if (!File.Exists(path)) return false;
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            if (node is null) return false;
            var argv = (node["args"] as JsonArray)?.Select(x => x?.GetValue<string>() ?? "").ToList() ?? new List<string>();
            string? Arg(string flag)
            {
                var i = argv.IndexOf(flag);
                return i >= 0 && i + 1 < argv.Count ? argv[i + 1] : null;
            }
            var ctxArg = Arg("--max-context") ?? Arg("--ctx");
            if (ctxArg is { } ctx) s.Context = ctx;
            if (Arg("--kv") is { } kv) s.Kv = kv;
            if (Arg("--spec") is { } spec) s.Spec = spec;
            if (Arg("--spec-min-p") is { } smp) s.SpecMinP = smp;
            if (Arg("--expert-cache") is { } ec) s.ExpertCache = ec;
            if (Arg("--prefill") is { } pf) s.Prefill = pf;
            if (Arg("--vram-reserve-mib") is { } vr) s.VramReserveMib = vr;
            s.ApiModel = node["model_name"]?.GetValue<string>() ?? "";
            s.KvResident = argv.Contains("--kv-resident");
            // Muse-Glimmer 的视觉真值住 glimmer_vision_device / --vision-mode，没有 Qwen 那种 vision 块；
            // 读不回来就把视觉当 none，物化时会把 --mmproj / --vision-mode 一并剥掉（DEC-271 读侧闭环）。
            if (IsGlimmerConfig(node))
            {
                var gv = StrOf(node["glimmer_vision_device"]);
                if (gv.Length == 0) gv = Arg("--vision-mode") ?? "";
                s.Vision = gv is "gpu" or "cpu" ? gv : "none";
            }
            else s.Vision = node["vision"] is JsonObject v ? (v["gpu"]?.GetValue<bool>() == true ? "gpu" : "cpu") : "none";
            // 「指定显卡」那一格吃的是「留空 / 0 / 0,2」三种写法，与写侧（`MainForm.RunConfig.cs` 那三条）互逆。
            // 文件里可能是整数（单卡）、逗号串（多卡那档写回的样子）、也可能是数组（SETUP 或手改的形状），
            // 数组那一档**不能**吃 `JsonNode.ToString()` —— 它交出 "[0,2]"，界面上像填了个坏值，下一次「保存」还把方括号原样写回产物。
            s.Gpu = node["gpu"] switch
            {
                null => "",
                JsonValue gv when gv.TryGetValue<int>(out var gi) => gi.ToString(),
                JsonArray ga => string.Join(",", ga.Select(x => x?.ToString() ?? "").Where(t => t.Length > 0)),
                JsonValue gv => gv.ToString(),          // 字符串那一档：实测交回原串（不带引号）
                _ => "",
            };
            s.LayerSplit = node["layer_split"]?.GetValue<string>() ?? "";
            // 并发数（0.1.66）：配置正主是顶层 parallel；老写法/拆分引擎可能在 args 里写 --parallel / --batch / --slots，
            // 都认一次（三选一，按服务端 request_count 的优先级）。读不到 = 保持 Settings 的默认值。
            s.Parallel = node["parallel"] switch
            {
                JsonValue pv when pv.TryGetValue<int>(out var pi) => pi.ToString(),
                JsonValue pv => pv.ToString(),
                null => Arg("--parallel") ?? Arg("--batch") ?? Arg("--slots") ?? s.Parallel,
                _ => s.Parallel,
            };
            s.ArenaPinGib = node["env"]?["STRATA_ARENA_PIN_GIB"]?.GetValue<string>() ?? "";
            s.HeadLate = node["env"]?["STRATA_HEAD_LATE"] is not null;
            return true;
        }
        catch { return false; }
    }

    // 把 llama.cpp 模型的 ini 段读进 Settings：换模型时界面显示的就是该模型自己的参数
    // （与上面 ReadKnobsFromModel 对位，两个后端各读各的家底）。
    // DEC-079（取消融合层）起两件事变了：
    //   1) **读序 = 段 → `[*]`/文件头 → 引擎默认（空）**，对所有键一视同仁（用户批复 §10.1 第②条：
    //      "全局配置有好几个，读取时都要注意，优先级 = 优先模型单独配置，然后全局"）；
    //   2) 界面上这些格子从"只读展示"变成**可编辑并写回这一段**（inheritedOut 带出"这值是继承来的"，
    //      界面据此标「继承全局」，见 RefreshLlamaInheritanceTips）。
    // 段不存在才返回 false（= 保持界面原样，别把别的模型的格子当成它的值）。
    internal static bool ReadLlamaKnobsFromIni(string iniPath, string section, Settings s,
        HashSet<string>? inheritedOut = null)
    {
        if (!LlamaIni.SectionExists(iniPath, section)) return false;
        var sec = LlamaIni.ReadSectionValues(iniPath, section);
        var glob = LlamaIni.ReadGlobalValues(iniPath);
        string Get(string key) => LlamaIni.EffectiveValue(sec, glob, key).Value;
        bool Inh(string key) => LlamaIni.EffectiveValue(sec, glob, key).Inherited;
        void Note(string key)
        {
            if (inheritedOut is not null && Inh(key)) inheritedOut.Add(key);
        }
        var (ck, cv) = (Get("cache-type-k"), Get("cache-type-v"));
        s.LlamaKv = KvDisplay(ck, cv);
        s.LlamaCtx = Get("ctx-size");
        s.LlamaFlashAttn = LlamaIni.IsTrue(Get("flash-attn"));
        s.LlamaTemperature = Get("temperature");
        s.LlamaTopP = Get("top-p");
        s.LlamaTopK = Get("top-k");
        s.LlamaMinP = Get("min-p");
        s.LlamaPresencePenalty = Get("presence-penalty");
        s.LlamaRepeatPenalty = Get("repeat-penalty");
        s.LlamaSpecDraftNMax = Get("spec-draft-n-max");
        s.LlamaSpecType = Get("spec-type");                       // DEC-145
        var mm = MmprojOffloadWriteForm(sec, glob);               // DEC-145：两拼写折算（旧写取反）
        s.LlamaMmprojOffload = mm.Value;
        s.LlamaReasoningEffort = Get("reasoning-effort");
        foreach (var k in LlamaIniKeys)
        {
            if (k == "mmproj-offload") { if (inheritedOut is not null && mm.Inherited) inheritedOut.Add(k); continue; }
            Note(k);
        }
        return true;
    }

    // 用户在下拉里换模型时调用：载入该模型自己的参数（端口/地址/密钥等与模型无关的项保持不变）。
    // 两个后端各有各的家底：Strata 读 strata-<tag>.json；llama.cpp 读 llama_models.ini 的 [<tag>] 段
    // （用户反馈 2026-10-01：只有 Strata 模型能带出配置，llama 模型不行——两端都要有）。
    //
    // DEC-064 起 Strata 侧是「模板打底 + 该模型自己的快照覆盖」，并且**必须同步回 _config.Current**：
    // 以前只把值推到界面、_config.Current 里只更新 tag，于是"下拉记了 A、参数还是 B"能一路留在落盘的 ini 里
    // （启动时卡2 推的正是那份 ini 快照）。现在两边一起走，且各模型各存各的。
    /// <summary>自检夹具：走真实「换模型读家底」路径把当前 Strata 卡面拉回模板 ⊕ 记录（清掉前序用例留下的草稿）。</summary>
    internal void ReloadStrataModelForTest() => LoadKnobsFromModel(SelectedTag());

    void LoadKnobsFromModel(string tag)
    {
        if (tag.Length == 0) return;
        var s = CollectSettings();
        var sel = SelectedModel();
        var entry = sel is { } s0 && s0.Tag == tag
            ? s0
            : _models.Find(m => m.Tag == tag) ?? _llamaModels.Find(m => m.Tag == tag) ?? _ninferModels.Find(m => m.Tag == tag)
              ?? _seppiaModels.Find(m => m.Tag == tag);
        if (entry is not null && entry.Backend == ModelEntry.BackendNinfer)
        {
            ApplyNinferRecord(tag);       // DEC-096：家底在 ninfer_models.ini 的那一段 args 里
            return;
        }
        if (entry is not null && entry.Backend == ModelEntry.BackendSeppia)
        {
            ApplySeppiaRecord(tag);       // 2026-12-22：家底在 seppia.ini（单固定档）
            return;
        }
        if (entry is not null && entry.Backend == ModelEntry.BackendLlama)
        {
            ApplyLlamaRecord(tag);
            return;
        }
        _config.ModelSnaps.TryGetValue(tag, out var snap);   // 没快照 = snap 为 null（DEC-082：来源不再写日志）
        ApplyStrataRecord(tag, snap);
    }

    // llama 侧「按模型取家底」（DEC-079，与下面 Strata 侧的 ApplyStrataRecord 对位）：
    // 读 llama_models.ini 的 [<tag>] 那一段，读序 = 段 → `[*]`/文件头 → 引擎默认（空）。
    // 两条路都要它：下拉换模型（LoadKnobsFromModel）与启动/切页时的校正（Program.cs、SwitchModule）。
    // 顺带记下两份状态 —— 「保存」按 _llamaEffective（**含继承的生效值**）判哪些格子真的变了，
    // 所以"打开看看、点保存"不会把继承摊平成显式值；_llamaInherited 给界面标「继承全局」。
    // 这里**只读不写**：写段是「保存」那一条路的活（与"选完只写输入框、点保存才落盘"同口径）。
    bool ApplyLlamaRecord(string tag)
    {
        if (tag.Length == 0) return false;
        var s = CollectSettings();
        var inh = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!ReadLlamaKnobsFromIni(RouterIniPath(), tag, s, inh)) return false;
        _llamaInherited = inh;
        _llamaEffective = LlamaEffectiveWriteForm(RouterIniPath(), tag);
        _llamaLoadedTag = tag;
        // DEC-145：「视觉」那一格照 Strata 同款口径 —— 这一件没配 mmproj 路径就置灰（可用性判据与 Tips 分开收口）
        var secNow = LlamaIni.ReadSectionValues(RouterIniPath(), tag);
        _llamaHasMmproj = secNow.TryGetValue("mmproj", out var mmPath) && mmPath.Trim().Length > 0;
        // 界面载体也同步回 _config.Current（这批键不落 [Current]，但 CollectSettings / ParamSignature 读的是这份内存值；
        // **十四个键都要同步**——少一个，RestoreViewForTest/切页重推就会把界面上的旧 [Current] 值盖回来，
        // DEC-064 在 Strata 侧踩过的同一个坑：家底与选中的段不能各说各话）
        _config.Current.LlamaModel = tag;
        _config.Current.LlamaCtx = s.LlamaCtx;
        _config.Current.LlamaKv = s.LlamaKv;
        _config.Current.LlamaFlashAttn = s.LlamaFlashAttn;
        _config.Current.LlamaTemperature = s.LlamaTemperature;
        _config.Current.LlamaTopP = s.LlamaTopP;
        _config.Current.LlamaTopK = s.LlamaTopK;
        _config.Current.LlamaMinP = s.LlamaMinP;
        _config.Current.LlamaPresencePenalty = s.LlamaPresencePenalty;
        _config.Current.LlamaRepeatPenalty = s.LlamaRepeatPenalty;
        _config.Current.LlamaSpecDraftNMax = s.LlamaSpecDraftNMax;
        _config.Current.LlamaSpecType = s.LlamaSpecType;
        _config.Current.LlamaMmprojOffload = s.LlamaMmprojOffload;
        _config.Current.LlamaReasoningEffort = s.LlamaReasoningEffort;
        ApplySettings(s);                  // 里面会 PushCard2（llama 分支带出继承标注）+ MarkParamsSaved
        OnModelChanged();
        _llamaIniStamp = LlamaIniStamp();   // DEC-212：这一趟刚按文件载过，记下戳 —— 之后文件真变了才重读
        // 用户 2026-10-04 第 2 条：原来这里有一行「已按模型 X 的 llama_models.ini [X] 段载入参数（…）；
        // 继承全局的键：…」——日志区与 logs\llama.log 都不再打。卡2 与高级区本来就把这些值摆在界面上，
        // 换模型时它们就在变（那才是落点），再刷一行同义反复的话只是噪声；继承情况另有 tooltip 交代
        // （RefreshLlamaInheritanceTips）。logChange 这个开关位随之退役。
        return true;
    }

    // llama 家底（`llama_models.ini`）的"版本戳" + 手改检测（2026-10-22，他报"改完 ini 重启服务，
    // 界面上不更新，得切到别的模型再切回来才显示正确值"）。
    // 根因同 Strata 那一侧（DEC-211）：界面卡只在**载入某一段**时读文件，启动服务不读 —— 于是他手改文件后
    // 界面还是老值，而 `StartLlamaServer` 用 `CollectSettings()`（界面卡）取参数，起的还是老配置。
    static string _llamaIniStamp = "";
    internal static void ResetLlamaIniStampForTest() => _llamaIniStamp = "";

    internal string LlamaIniStamp()
    {
        try
        {
            var p = RouterIniPath();
            if (!File.Exists(p)) return "";
            var fi = new FileInfo(p);
            return fi.LastWriteTimeUtc.Ticks.ToString() + ":" + fi.Length.ToString();
        }
        catch { return ""; }
    }

    /// <summary>拉 llama 之前比一次 ini 的版本戳：变了就按当前选中的段重读一遍并推界面。
    /// 没变 = 一个字节都不读（界面上没保存的草稿照旧参与手动启动，DEC-122① 那条区分不被破坏）。</summary>
    internal bool ReloadLlamaRecordIfIniChanged()
    {
        var stamp = LlamaIniStamp();
        if (stamp.Length == 0 || stamp == _llamaIniStamp) return false;
        var tag = SelectedTag().Length > 0 ? SelectedTag() : _config.Current.LlamaModel;
        if (tag.Length == 0) { _llamaIniStamp = stamp; return false; }
        _llamaIniStamp = stamp;
        ApplyLlamaRecord(tag);
        LogL($"llama_models.ini 被改过，已按文件重读「{tag}」那一段");
        return true;
    }

    // Strata 侧「按模型取家底」：配置模板打底 + 该模型自己的快照覆盖，再同步回界面与 _config.Current。
    // 抽出来是因为有两条路都要它：换模型（LoadKnobsFromModel，按当前下拉选中项判后端）与
    // 启动时校正（Program.cs 直接按 _config.Current.Model 调 —— 启动时可能停在 llama 页，下拉里是 llama 模型）。
    // 这里**只读不写快照**：快照由「保存」（SaveConfig）与一次性迁移维护 —— 换模型只是看，
    // 没点保存就不该把这套值记成"你要的"（与设置页"选完只写输入框、点保存才落盘"同一条口径）。
    bool ApplyStrataRecord(string tag, Settings? snap)
    {
        var s = CollectSettings();
        // DEC-135（A-1）：先把那 17 格按回**出厂默认**，再读模板、再用快照覆盖 ——
        // 与唤醒那一条（`BuildWakeSettings`）同一次序、同一个家。少了这一步，模板里没有的那几格
        // （`ExtraArgs` 与 Context/Kv/Spec/SpecMinP/ExpertCache/Prefill/VramReserveMib）就把"上一件界面上那格"
        // 当成这一件的值；他当时点一次「保存」还会把这份幽灵值永久写进这一件的记录里。
        ResetModelFieldsToDefaults(s);
        if (!ReadKnobsFromModel(s.Root, tag, s)) return false;     // 模板读不到（换目录 / 删了配置）：保持原值
        if (snap is not null) ApplyModelFields(snap, s);
        // 「没有快照时思考档位必须归零」(DEC-064 那一格) 现在由上面的默认打底统一兜住，不再单独写。
        // DEC-242：家底**先**同步回 `_config.Current`、再推视图。`CollectSettings` 是从这份内存值起手的，
        // 而 qwen4 那一格不再把 `_txtSpec` 收进 `Spec`（真家在产物顶层的 `qwen4_mtp_spec`、由另一个字段承接），
        // 顺序反过来时 ApplySettings 里那次 MarkParamsSaved 会用**上一件**的 --spec 算基线，
        // 换完模型立刻冒出一个他从没改过的假差异（DEC-122③ 那条判据当场红）。
        ApplyModelFields(s, _config.Current);          // 家底与 tag 一起走，两者不再可能各说各话
        ApplySettings(s);
        // DEC-122③：这一族键的家已经搬出 [Current]（DEC-206/210 起落 strata_models.ini 的该段），[Current] 里那份副本退役之后，
        // "磁盘上那一份"的基准只能从记录取 —— 不这么做，关窗的「写进去 / 丢弃」就会列出十几行他从没改过的假差异。
        SyncModelBaselineFromRecord(tag);
        OnModelChanged();
        RefreshCommonTips();
        // 用户 2026-10-04 第 2 条（补问一句后确认"要一起删的"）：原来这里有一行
        // 「已按模型 X 的 参数快照 / strata-<tag>.json 载入参数（上下文…、KV…、视觉…）」——
        // 与 llama 侧那条同罪：卡2 / 高级区就是这些值的落点，换模型时它们就在变，日志里再抄一遍只是噪声。
        // 快照 vs 模板这条来源信息一并去掉（`hasSnap` 参数只为这行日志而存在，跟着退役）。
        return true;
    }

}
