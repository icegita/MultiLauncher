using System.Text;
using System.Text.Json.Nodes;

namespace MultiLauncher;

// 自检的静态helper家（2026-10-15 从 SelfTest.cs 整体迁出，纯搬家不改一行）：
// 取景判据、源码扫描、快照对照、报告收口、物化样本 —— 都是不依赖 RunBody 局部状态的静态成员。
internal static partial class SelfTest
{

    // ③（2026-10-03 反馈）弹窗族深色的断言法。**第 36 轮按 BUG-073 重做了一遍取景**：
    // 原来读的是 `PrintWindow` 那张全窗图，而自检把预览窗摆到画外（DEC-138 缺口 11 起）之后，
    // WinForms 不接 `WM_PRINTCLIENT` → 客户区实际吃 DWM 那份重定向表面 → 间歇拍到"客户区整片纯白 / 整张全黑"的空帧，
    // 于是那条判据把"相机没拍到"报成了"弹窗有白底"（实测同一构建九趟 5 绿 4 红；同一份代码摆屏上二十张全绿）。
    // 现在改吃**客户区那一张**（`DrawToBitmap` = 应用自己画进位图，与摆哪儿无关），并且把判据拆成两面：
    //   · 证人位：这一帧里有主按钮的品牌绿 = 应用真画过；没有 → 报「取景失败」，绝不冒充"有白底"，也绝不蒙绿；
    //   · 白底判据：只在有效帧上量成片白底（>0.2%）。
    // 全窗那张照旧写盘（出图台与标题栏深浅仍归它），note 里两个数都给，方便一眼看出取景器有没有退化。
    static bool DialogsPreviewIsDark(Form owner)
    {
        var dir = MainForm.Scratch("selftest-dlg");
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* 拍不出来时下面会报 */ }
        Directory.CreateDirectory(dir);     // 拍图是 bmp.Save，目录不存在会直接抛（RunPreview 里建了，这条路径要自己建）
        Dialogs.PreviewClientShot = true;   // ③：多写一份客户区图（判据吃它）
        Dialogs.SetPreview(true, dir);
        try { Dialogs.Message(owner, "自检 · 深色弹窗", "这一框由自检造出来，用来断言弹窗族没有白底。", "补充行：右下角是 Brand 绿主按钮。"); }
        finally { Dialogs.SetPreview(false); Dialogs.PreviewClientShot = false; }

        var client = Directory.Exists(dir) ? Directory.GetFiles(dir, "*-客户区.png") : Array.Empty<string>();
        if (client.Length == 0 || !Dialogs.PreviewClientOk)
        {
            var all = Directory.Exists(dir) ? string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName)) : "(窝不存在)";
            Dialogs.PreviewNoteForTest = "取景失败：客户区那一张没出图（" +
                (UiPreviewForm.LastCaptureErrorForTest.Length > 0 ? UiPreviewForm.LastCaptureErrorForTest : "没有异常记录") +
                $"｜出图位={Dialogs.PreviewClientOk} 窝里的文件=[{all}]）—— 这不是弹窗有白底";
            return false;
        }
        using (var bmp = new Bitmap(client[0]))
        {
            var (white, brand, colors, total) = UiPreviewForm.ShotStats(bmp, 0);   // 客户区图没有标题栏，整张都算
            var verdict = UiPreviewForm.ShotVerdict(white, brand, total);
            Dialogs.PreviewNoteForTest = $"{Path.GetFileName(client[0])} {bmp.Width}x{bmp.Height} 白点 {white}/{total}" +
                $" 绿点 {brand} 色数 {colors} 判读 {verdict}｜全窗图 {WholeWindowShotNote(dir, owner)}";
            return verdict == "DarkAndPainted";
        }
    }

    // 全窗（PrintWindow）那张只做对照登记，不再当判据 —— 但空帧要能在 note 里看见（否则下次又得从头查一遍取景）
    static string WholeWindowShotNote(string dir, Form owner)
    {
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "dlg-01-*.png") : Array.Empty<string>();
        var whole = files.FirstOrDefault(f => !f.EndsWith("-客户区.png"));
        if (whole is null) return "无";
        using var bmp = new Bitmap(whole);
        var (white, brand, _, total) = UiPreviewForm.ShotStats(bmp, Math.Min(bmp.Height, UiTheme.S(owner, 34)));
        return $"白点 {white}/{total} 绿点 {brand}";
    }

    // ③（BUG-073）判据本体的三面 = **合成图喂进去**，不看时机、不靠运气（这条不涨也不掉都算白写）
    static void CheckShotVerdict(Action<string, bool, string> check)
    {
        check("③（BUG-073）判据三面：品牌绿不在 = Unpainted（取景失败）、在而成片白 = WhiteBackdrop（真有白底）、两者都过 = DarkAndPainted",
            UiPreviewForm.ShotVerdict(white: 48374, brand: 0, total: 48474) == "Unpainted"            // 实测那趟坏图的数（客户区整片白）
            && UiPreviewForm.ShotVerdict(white: 0, brand: 0, total: 12972) == "Unpainted"              // 整张全黑那趟 = 同样算没拍到
            && UiPreviewForm.ShotVerdict(white: 300, brand: 406, total: 12972) == "WhiteBackdrop"     // 有效帧里 2.3% 白 → 红
            && UiPreviewForm.ShotVerdict(white: 0, brand: 406, total: 12972) == "DarkAndPainted"      // 他看到的样子
            && UiPreviewForm.ShotVerdict(white: 25, brand: 406, total: 12972) == "DarkAndPainted",    // 0.19% 容差内（DEC-063 那几粒）
            "三面（含容差边界）各按字面判读");
        // 证人位不许是空判据：真拿一张合成白图去量，数必须与判据一致（画与判同一个家的取样节拍）
        using var white = new Bitmap(60, 40);
        using (var g = Graphics.FromImage(white)) g.Clear(Color.White);
        var w = UiPreviewForm.ShotStats(white, 0);
        using var dark = new Bitmap(60, 40);
        using (var g = Graphics.FromImage(dark))
        {
            g.Clear(UiTheme.Window);
            using var b = new SolidBrush(UiTheme.Brand);
            g.FillRectangle(b, 4, 4, 30, 20);          // 一枚"主按钮"
        }
        var d = UiPreviewForm.ShotStats(dark, 0);
        check("③（BUG-073）取样节拍与判据同一家：白图量出 brand=0 → Unpainted，暗图 + 品牌绿块 → DarkAndPainted（判据不是恒真）",
            w.White == w.Total && w.Brand == 0 && UiPreviewForm.ShotVerdict(w.White, w.Brand, w.Total) == "Unpainted"
            && d.Brand > 20 && d.White == 0 && UiPreviewForm.ShotVerdict(d.White, d.Brand, d.Total) == "DarkAndPainted",
            $"白图 白/总 {w.White}/{w.Total} 绿 {w.Brand}｜暗图 白 {d.White} 绿 {d.Brand} 色数 {d.Colors}");
    }

    // DEC-138（M6 缺口 5 / 缺口 2）：源码字面扫描。有些判据的形状是"这条路上根本不许出现某个调用"
    // 或"这一族收口必须有三处"，反射与运行时都拿不到调用点 —— 最省事的可靠办法就是把 .cs 当文本读。
    // 与注释同族的老坑：**注释里提到不算命中**（本仓库的注释大量在引用被禁的写法本身）。
    static string? SourceDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int up = 0; up < 6 && dir is not null; up++, dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "MultiLauncher.csproj"))) return dir.FullName;
        return null;
    }
    static int CodeHits(string needle)
    {
        var root = SourceDir();
        if (root is null) return -1;                                  // -1 = 源码不在旁边（实跑目录跑自检就是这种）
        int n = 0;
        // 2026-10-16 按域重组（DEC-185）：源码不再与 csproj 同层 → 递归扫源码树（排除表见 SourceSkipDirs）。
        foreach (var file in SourceFiles(root))
        {
            foreach (var raw in File.ReadAllLines(file))
            {
                var line = raw.TrimStart();
                if (line.StartsWith("//") || line.StartsWith("///")) continue;    // 注释里引用禁词不算命中
                // 行尾注释也得剥（`File.Move(...);  // 与 Directory.Move 不同` 就是这种，实测假红过一次）。
                // 但不能把 `https://` 那种一起切掉 —— 判据 = 前面不是冒号的 //。
                int cut = -1;
                for (int i = line.IndexOf("//", StringComparison.Ordinal); i >= 0; i = line.IndexOf("//", i + 2, StringComparison.Ordinal))
                {
                    if (i > 0 && line[i - 1] == ':') continue;                    // URL 里的那一对不算
                    cut = i; break;
                }
                if (cut >= 0) line = line[..cut];
                if (line.Contains(needle, StringComparison.Ordinal)) n++;
            }
        }
        return n;
    }

    // 2026-10-16 按域重组（DEC-185）：源码搬进 src\ 分域子目录后，扫描必须**递归**；
    // 但**绝不能**把构建产物与开发工具目录一起扫进来 —— `obj\` 里是 MSBuild 生成的 .cs、
    // `shots-m1\` 里是探针工程的 .cs、`data\tmp\` 里是临时副本，它们会让"命中数"判据整片假红
    //（本刀第一次跑就把 8 条红撑到 26 条，多出来的 18 条全来自这些目录）。
    // 用**排除表**而不是白名单：多扫到别的东西 = 当场红（看得见）；漏扫 = 假绿（看不见，本仓最忌的）。
    static readonly string[] SourceSkipDirs =
        { "bin", "obj", "data", "config", "publish", "shots", "shots-m1", ".git", ".public-snapshot", ".workbuddy-ai" };

    static List<string> SourceFiles(string root)
    {
        string[] all;
        try { all = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories); }
        catch { return new List<string>(); }
        var keep = new List<string>();
        foreach (var f in all)
        {
            var rel = f.Substring(root.Length).TrimStart('\\', '/');
            var top = rel.Split('\\', '/')[0];
            if (SourceSkipDirs.Contains(top, StringComparer.OrdinalIgnoreCase)) continue;
            keep.Add(f);
        }
        return keep;
    }

    // 2026-10-16 按域重组（DEC-185）：源码搬进 src\ 分域子目录后，"按文件名点一份源码"这一族
    // 不能再用 Path.Combine(root, file) —— 改成在整棵源码树里**按文件名**找。
    // 找不到返回 null，调用方照旧给 -2（= 判据自己没跑通，不猜）。
    static string? FindSource(string root, string name)
    {
        foreach (var f in SourceFiles(root))
            if (string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase)) return f;
        return null;
    }

    // DEC-138（D-7）的另一半：某一**段方法体**里不许出现某个调用。
    // 为什么要这一段：光断"停服务排在校验之后"抓不到旧写法 —— 旧写法是**入口那一击**（`DoUpgrade` / `LlamaUpgrade`）当场停服务，
    // 而校验在另一个方法（`UpgradeWork`）里，两个方法之间的行号次序怎么改都是"对"的。
    // 于是判据 = 从 `fromMark` 到 `toMark` 这一段里，`needle` 出现 0 次。返回 -1 = 没源码，-2 = 两个界标没都找到。
    static int CodeHitsBetween(string file, string fromMark, string toMark, string needle)
    {
        var root = SourceDir();
        if (root is null) return -1;
        var path = FindSource(root, file);
        if (path is null) return -2;
        string[] lines;
        try { lines = File.ReadAllLines(path); } catch { return -2; }
        int a = -1, b = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (a < 0 && lines[i].Contains(fromMark, StringComparison.Ordinal)) a = i;
            else if (a >= 0 && b < 0 && lines[i].Contains(toMark, StringComparison.Ordinal)) { b = i; break; }
        }
        if (a < 0 || b < 0 || b <= a) return -2;
        int n = 0;
        for (int i = a; i < b; i++)
        {
            var line = lines[i].TrimStart();
            if (line.StartsWith("//") || line.StartsWith("///")) continue;
            if (line.Contains(needle, StringComparison.Ordinal)) n++;
        }
        return n;
    }

    // DEC-138（D-7）的次序判据：同一份源码里，`first` 那一行必须排在 `then` 之前（只数代码行，注释不算）。
    // 返回 -1 = 源码不在旁边；-2 = 两行没都找到（判据自己不许悄悄空转）。
    static int CodeOrder(string file, string first, string then)
    {
        var root = SourceDir();
        if (root is null) return -1;
        var path = FindSource(root, file);
        if (path is null) return -2;
        string[] lines;
        try { lines = File.ReadAllLines(path); } catch { return -2; }
        int a = -1, b = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimStart();
            if (line.StartsWith("//") || line.StartsWith("///")) continue;
            if (a < 0 && line.Contains(first, StringComparison.Ordinal)) a = i;
            if (b < 0 && line.Contains(then, StringComparison.Ordinal)) b = i;
        }
        if (a < 0 || b < 0) return -2;
        return a < b ? 0 : 1;
    }

    // DEC-094 ⓪：真实运行目录的逐字节快照（文件名 -> SHA256）。目录不存在 = 空表（首次运行本来就没有产物）。
    // DEC-138（M6 缺口 9）：只拍**子目录名单**（GB 级那一格用这个，别拿 SHA256 去读整窝）。
    // 排序后拼成一串，跑前跑后一比：多出 / 少掉 / 被改名都看得见；目录不存在给"(不在)"，两边一致就算过。
    static string SnapshotDirNames(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return "(不在)";
            return string.Join(",", Directory.GetDirectories(dir).Select(Path.GetFileName)
                                 .OrderBy(n => n, StringComparer.Ordinal));
        }
        catch { return "(读不动)"; }
    }

    // DEC-208（2026-10-22）：产物搬进 `data\config\strata\run\` 之后，这条快照**必须递归** ——
    // 否则子目录里的产物不进快照，⓪ 那条"没动真实产物"的护栏就成了看不见子目录的假绿（本仓最忌）。
    // 键 = 相对路径（不再是文件名），两层目录才不会撞名。
    static Dictionary<string, string> SnapshotRunDir(string dir)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(dir)) return d;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                using var fs = File.OpenRead(f);
                d[Path.GetRelativePath(dir, f)] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fs));
            }
        }
        catch { /* 读不到就当空：这条断言的判据是"没被动过"，宁可两侧都空也别把自检弄炸 */ }
        return d;
    }

    // 两份快照的差异（空串 = 逐字节一致）：新增 / 内容变了 / 少了，三类都点名
    static string RunDirDelta(Dictionary<string, string> before, Dictionary<string, string> after)
    {
        var parts = new List<string>();
        foreach (var kv in after)
            if (!before.TryGetValue(kv.Key, out var b)) parts.Add("新增 " + kv.Key);
            else if (b != kv.Value) parts.Add("内容变了 " + kv.Key);
        foreach (var kv in before)
            if (!after.ContainsKey(kv.Key)) parts.Add("少了 " + kv.Key);
        return string.Join("、", parts);
    }

    /// DEC-084 之后"真件"可能是新名也可能是旧名（改名那一次由 GUI 启动做）：
    /// 快照 = 现在在场的那一份（新名优先），连文件名一起记下来 —— 自检跑完既要内容没变、也要名字没被换。
    static (string? path, byte[] bytes) SnapshotLlamaIni()
    {
        try
        {
            var now = MainForm.DefaultRouterIniPath();
            var old = Path.Combine(AppContext.BaseDirectory, MainForm.LegacyLlamaIniFileName);
            var p = File.Exists(now) ? now : (File.Exists(old) ? old : null);
            return p is null ? (null, Array.Empty<byte>()) : (p, File.ReadAllBytes(p));
        }
        catch { return (null, Array.Empty<byte>()); }
    }

    /// DEC-096：Ninfer 的家底快照（真件 = exe 同目录那份 ninfer_models.ini）。
    /// 自检期间路径已被 UseTempNinferHomeForTest 改道，这里**必须**读默认落点，才证得了"没动真件"。
    static (string? path, byte[] bytes) SnapshotNinferIni()
    {
        try
        {
            var p = MainForm.DefaultNinferIniPath();
            return File.Exists(p) ? (p, File.ReadAllBytes(p)) : (null, Array.Empty<byte>());
        }
        catch { return (null, Array.Empty<byte>()); }
    }

    /// <summary>Seppia 家底快照（真件 = data\config\seppia\seppia.ini；自检期间路径已改道）。</summary>
    static (string? path, byte[] bytes) SnapshotSeppiaIni()
    {
        try
        {
            var p = MainForm.DefaultSeppiaIniPath();
            return File.Exists(p) ? (p, File.ReadAllBytes(p)) : (null, Array.Empty<byte>());
        }
        catch { return (null, Array.Empty<byte>()); }
    }

    /// <summary>DEC-138（E-10）的地板：跑出来的条数少到这个数以下，几乎不可能是"正常少几条"，
    /// 只可能是那条巨型 try 中途抛了、后面一整块没跑 —— 这种情况必须红，不许末行照样 ALL PASS。
    /// 数 = 本批基线（DEC-138 那一趟实测 890 条）减 40（AGENTS 与排期表记的基线只许往上抬；抬判据时把这个数一起抬）。</summary>
    // DEC-174（空闲停服的计时锚点修复：壳起件/就绪时补刷锚点 + 上游加载中让一拍）那批：基线 = 1,045 条（1,041 + 4），地板 = 996
    // DEC-176（左栏「模块状态」折叠态：一行横排「灯 + 简称」+ 悬浮出完整状态；三档启停按钮统一「停止」）那批：基线 = 1,052 条（1,045 + 7），地板 = 1003
    // DEC-177（折叠态三条实跑反馈：箭头去底 / 灯与文字同中线 / 简称不被切）那批：基线 = 1,055 条（1,052 + 3），地板 = 1006
    // DEC-178（第二轮三条：折叠按钮撤 tooltip / 折叠态提示挂三处窗口且走单行档 / 箭头字号增大 100%）那批：基线 = 1,058 条（1,055 + 3），地板 = 1009
    // DEC-180（版本号整体后移一位 → v0.1.8.1 + 显示口径改「照 csproj 原样」）那批：基线 = 1,060 条（1,058 + 2：不吃进提交号 / csproj 只留一个 <Version> 真标签），地板 = 1011
    // 动效收口批（2026-10-16，方案文档 §5.1 曲线同源 / §5.2 胶囊滑动 / §7 悬停擦入）：基线 = 1,068 条（1,060 + 8），地板 = 1019
    //   新增八条 = UiMotion 两条曲线三面 + 叠放帧函数端点与单调 + 胶囊矩形插值 + 擦入判据四面 + 两处定时器存活计数 + 时长档位口径。
    //   红侧真跑过（shots-m1/st-motion-red.txt）：把 EaseOutCubic 改回线性、把 WipeApplies 的 `!bare` 摘掉 → 恰好这两条 FAIL 并点名。
    // 卡1 摆位与底色批（2026-10-16，DEC-182 甲 + 同夜两条反馈）：基线 = 1,076 条（1,060 + 16：动效那 15 条 + 卡1 每一格垫色 = 父层现值 1 条），地板 = 1027
    //   那条垫色判据**第一次就跑红过**（报「后端方块（住行容器）:ff232323≠ff1e1e1e」）—— 它抓到的是 `MainForm.Card3.cs`
    //   里那句写死的 `_backendToggle.Backdrop = Card` 在搬层之后把行容器给的色又覆盖回去；顺带也解释了 ninfer 页
    //   「监听端口/思考深度」那两格为什么一直有方角：`CardStart()` 的摆位循环设的是 `BackColor`，对自绘控件无效。
    // 清小账批（2026-10-16，第 56 轮：DEC-138 那条「多卡 gpu 形状缺样本」+ 说明书版本号欠账）：基线 = 1,080 条（1,076 + 4），地板 = 1,031
    //   gpu 三档形状那条**第一次跑就红在数组那一档**（报「读出『[0,2]』需『0,2』」）= 缺样本这条账的真实形状；整数与逗号串两档当场绿（逗号串那档实测 `JsonValue.ToString()` 不带引号）。
    //   说明书「适用版本」那条以前没人钉 → 落后三档没人发现（DEC-171 / DEC-173 各登记过一笔），现在与 `MainForm.VersionTag()` 同源，发版改号不跟着改那一行就红。
    // DEC-198（2026-10-20 他两次实跑：引擎回退后左栏「版本」一直报「未知构建」）：基线 = 1,087 条（1,080 + 7），地板 = 1,087 − 49 = 1,038
    //   4 条 = 回退过就别报未知构建 / 左栏缩成「已回退」/ 空串不造空话 / 清掉后回到原来那一档；
    //   3 条 = 判据改成**从备份目录推**（当前 exe 与备份里某一份同 sha → 已回退 / 对不上不许乱认 / 目录空不许误报）。
    // DEC-199（2026-10-20 他点名「备份前应检查 hash，如果有相同的版本，不要碰原文件」）：基线 = 1,092 条（1,087 + 5），地板 = 1,092 − 49 = 1,043
    //   5 条 = 用途前提 / 无同内容时照旧新建 / 同内容复用不新建 / 按内容去重留最早名字 / 去重不许误删不同内容。
    // DEC-200（2026-10-20 他理清后拍板「原来是这样,按这个逻辑改」）：备份名时间戳改成**原件时间**。基线 = 1,096 条（1,092 + 4），地板 = 1,096 − 49 = 1,047
    //   4 条 = StampForBackup 取 LastWriteTime / 文件名里那段戳 = 原件时间 / 备份那份的 mtime 也是原件时刻 / 读不出来退回当前时刻。
    // DEC-202（2026-10-21 本程序自更新施工第 4 批）：基线 = 1,114 条（1,096 + 18），地板 = 1,114 − 49 = 1,065
    //   18 条 = 更新源三档 / 资产挑选三面（命中·缺 sha 不给·别的 exe 不误挑）/ .sha256 四面 / 产物身份五面 /
    //   准入两面（测试态 + 开发态）/ 页头徽标出面与收 / 宽度兜底三档 / 徽标不压分段与按钮 / 关于页那格可编辑 /
    //   托盘三态 / 闸门先于联网 / 每进程一次与 30 秒防连点 / helper 脚本齐全 / helper 不许用 timeout。
    //   红侧（第 4 批同一刀）：把 helper 的 `ping` 改回 `timeout`、把 `AppProbeGate` 的 30 秒判断去掉 →
    //   恰好这两条 FAIL 并点名，其余全绿；`restore check` 后复跑 ALL PASS。
    // C 批第 1 批（2026-10-22，方案「Strata 参数拆分 + 手加键覆盖层」的 C / 判据 1~3）：基线 = 1,124 条（1,114 + 10），地板 = 1,124 − 49 = 1,075
    //   10 条 = 合并纯函数四面（新 flag 追加 / 同名原位替换 / 裸值追加并告警 / 模板自带重复收成一条）
    //          + 壳接管两面（值型 --spec 丢弃并点名、布尔 --vision 同样丢弃）
    //          + 覆盖层读取四面（文件不在 = 静默 / 坏 JSON / 顶层与 args 元素类型不对 / 只认 args 且点名其余顶层键）。
    //   红侧真跑过两趟（shots-m1/st-c-red1.txt、st-c-red2.txt）：去掉"模板重复收成一条"→ **恰好** 判据1d 红；
    //   去掉"壳接管丢弃"→ **恰好** 判据2a/2b 红；各自 restore 后复跑 ALL PASS（见 st-c-batch1.txt）。
    // C 批第 2 批（2026-10-22，接入物化 + 来源摘要，判据 4~5）：基线 = 1,132 条（1,124 + 8），地板 = 1,132 − 49 = 1,083
    //   8 条 = 端到端五面（新 flag 进产物 / 壳接管键仍是界面值 / 模板自带参数不被挤掉 / 覆盖层写坏不阻断启动 /
    //          本机真模板 29 参数那一趟同验）
    //          + 日志三面（来源摘要报清几条与文件名 / 被忽略的 flag 点名 / 那批话真被启动那一趟逐条 LogS）。
    //   红侧两趟（shots-m1/st-c-red3.txt、st-c-red4.txt）：拆掉 `LogS(n)` → **恰好** 判据5c 红（hits=0）；
    //   让物化绕开合并结果 → **恰好** 判据4a 红（产物里没有 --fake-flag）。restore 后复跑见 st-c-batch2.txt。
    // A 批（2026-10-22，方案 §8 第 3、4 批：ModelSnaps 持久化换家 + 迁移 + 备份链 + 「打开配置」语义）：
    //   基线 = 1,143 条（1,132 + 11），地板 = 1,143 − 49 = 1,094
    //   11 条 = 命名约束一条（<tag>.ui.json / <tag>.extra.json 不被 Preserve 认成模板）
    //          + 迁移五条（搬到文件 / 内容等价 / ini 一字未动 / 幂等 / 文件赢）
    //          + 往返四条（16 格存读一致 / 内容没变不刷盘 / 写前备份 / 备份留 3 份）
    //          + 「打开配置」改成目录后新加的一条（设置页「通用 → 位置」有配置文件那一行）。
    //   另有两处判据**跟改**（A5，不许删断言）：ini 那一组里"每个模型一段"改成正向的反面（写侧不再写 [Model:*]），
    //   "记录那一段写全 16 格"改喂 ModelSnapJson；`ValueInIniForTest` 见 "Model:<tag>" 时转读 <tag>.ui.json
    //   —— 于是 DEC-092/122 那十几条"保存才落盘"的判据仍打在真正的落点上。
    //   红侧一趟（shots-m1/st-a-red.txt）：把 LoadModelSnapFiles 的"文件赢"去掉 → **恰好** 判据7e/8a 红（同一处根因的两个面）。
    // DEC-207（2026-10-22 第二版：壳侧参数合并成一份 `strata_models.json`，`ui` 块 + `args` 块）：基线 = 1,147 条（1,143 + 4），地板 = 1,147 − 49 = 1,098
    //   4 条 = 老形态 `<tag>.ui.json` 并进来（判据7f）+ 老手加键文件并进 args 块（7g）
    //          + 壳只改 ui 块、不冲掉你写的 args/备注（8e）+ 文件坏了不写、原文件一个字节不动（8f）。
    //   红侧一趟（shots-m1/st-merge-red.txt）：把"只改 ui 块"改成"整组重建" → **恰好** 判据8e 红。
    // DEC-208（2026-10-22 第三版：产物与伴生文件藏进 `run\` 子目录，顶层只剩壳的 strata_models.json）：基线 = 1,149 条（1,147 + 2），地板 = 1,149 − 49 = 1,100
    //   2 条 = run\\ 搬家两面（普通产物搬进去、壳自己的文件不搬；两边都有都不动并点名）。
    //   另有两处判据**跟改**：自检的 `SnapshotRunDir` 改**递归**（不递归 = run\ 里的产物不进 ⓪ 快照 = 假绿，本仓最忌）、
    //   「打开配置」说明的断言改点名 run\\ 与 strata_models.json。红侧一趟（shots-m1/st-run-red.txt）：
    //   把"壳自己的文件不搬"摘掉 → **恰好** 判据7h 红（日志里看见 strata_models.json 被搬）。
    // DEC-209（2026-10-22 第四版：逐模型补齐 —— 已有记录之后新加的模型从各自模板补一份，ArenaPinGib 留空）：
    //   基线 = 1,152 条（1,149 + 3：已有记录时仍能补 / 取模板值且 arena 留空 / 幂等），地板 = 1,152 − 49 = 1,103。
    //   红侧一趟（shots-m1/st-fill-red.txt）：把 `snaps.ContainsKey(tag)` 摘掉 → **恰好** 判据9a/9b/9c 三条红
    //   （已有记录被模板盖掉、ArenaPinGib 没留空的对照也跟着变），restore 后复跑 ALL PASS。
    // DEC-210（2026-10-22 第五版：`strata_models.json` 换成 `strata_models.ini`，一个模型一段、`Args1..ArgsN` 一行一个）：
    //   基线 = 1,153 条（1,152 + 1：「DEC-207 的 json 并进 ini」那条 7i），地板 = 1,153 − 49 = 1,104。
    //   换格式是跟改一半判据、一半实现：7a/7b/7e/7g/8e/8f 与 `ValueInIniForTest` 都改读 ini 段，
    //   4d 从"坏 JSON 不阻断"改成"段头坏掉不阻断"，条数不变；只有 7i 是新增。
    // DEC-211（2026-10-22 第六版：「打开配置」直接开 ini、通用页「路径」置顶两行、拉起服务前重读被手改的 ini）：
    //   基线 = 1,158 条（1,153 + 3 个入口/重读 + DEC-212 的 2 条），地板 = 1,158 − 49 = 1,109。
    //   **订正（2026-10-23）**：这一条当时记的 1,158 与实际不符 —— 本轮开工实测是 **1,156**（那 3 条里有一条没落地）。
    //   下面第 71 轮那两刀加完正好 1,158，这条账就此对上；地板仍按 1,158 − 49 = 1,109，没动。
    // 第 71 轮（2026-10-23 只读审查 A / D 条整改，DEC-214）：
    //   基线 = 1,158 条（1,156 + 2），地板 = 1,158 − 49 = 1,109（不变）。
    //   2 条 = 12a（模型参数文件只在「提交」那一趟写：commitParams=false 不写，否则关窗 / 设置页保存会把手改的 ini
    //          盖回内存那份旧值）+ 12b（手删掉一整段 → 重读后内存里那条跟着消失，下一次落盘不会把它写回来）。
    //   红侧两趟（`shots-m1/st-r71-red1.txt` / `st-r71-red2.txt`）：
    //     ① `SaveWritesModelStore` 恒 true → 12a 红，**并连带**两条 DEC-092「非提交式落盘」红 —— 同一根因
    //        （非提交那一趟又走回"记快照 + 写盘"，界面没保存的值被记成"你要的"），不是三条独立缺陷；
    //     ② 把回收删除那刀摘掉 → **恰好** 12b 红（`gone=False 复活=True`）。恢复后复跑 ALL PASS。
    // BUG-082 / BUG-083（2026-10-23，自更新准入按形态判 + 联网那条不许因空列表假红）：
    //   基线 = 1,160 条（1,158 + 准入形态判据 1 条 + 取到列表那 1 条；联网那两条按环境在 1,158~1,161 间浮动），
    //   地板 = 1,160 − 49 = 1,111。
    // DEC-219（2026-10-24 花括号写法 `{参数名 = 值}`，他点的「统一写法」）：基线 = 1,168 条（1,160 + 8），
    //   地板 = 1,168 − 49 = 1,119。
    //   8 条 = 13a（一行一块摊成 --名字 + 值；无值开关；值带空格不串）1 条 + 13b（跨行块不认且点名）1 条
    //          + 13c（壳保存那 16 格时花括号行逐字原位不动）1 条 + 13d（ArgsN 在前、花括号在后合流；壳接管丢弃并点名）1 条
    //          + 13e（裸写 resident-budget-gib=48 不出 token，但点名「壳不认这个键」）1 条
    //          + 6a/6b/6c（花括号写法真进产物 / 壳接管键不算数 / 花括号块本身不进产物）3 条。
    //   【验证】实测 `TOTAL 1169 条（地板 1119）ALL PASS`（`data\tmp\selftest-final2-dec219.txt`；比记账多 1 条 = 联网那族浮动）。
    //   红侧：把 `ReadExtraArgsForTag` 里 `args.AddRange(ModelParamsIni.ReadBraceArgs(...))` 那行注释掉 → **恰好** 13d、6a 两条红
    //   （13d 报 `token=--fake-flag 1｜忽略 0 条`、6a 报产物里没有 --resident-budget-gib），其余 7 条仍 PASS（13a/13b 量的是
    //   `ReadBraceArgs` 纯函数、13c 量的是写回纪律、13e 量的是点名、6b/6c 量的是绝不多出来），恢复后复跑 ALL PASS。
    // DEC-220（2026-10-24 手加键两项出声 + 键值行改「Key = Value」）：
    //   基线 = 1,171 条（1,168 + 3：1b2「值相同不出声」1 条 + 14a「写出来是 Key = Value」1 条 + 14b「老的无空格行照读、只动壳那一格」1 条；
    //   原有的 1a/1b 是**跟改**不是新增 —— 1a 原先断言"不告警"，甲之后必须告警；1b 原先没有告警，现在要点出原值与新值）。
    //   地板 = 1,171 − 49 = 1,122。
    //   【验证】实测 TOTAL 1171 条（地板 1121）ALL PASS（data\tmp\selftest-dec220.txt；比记账多 1 条 = 联网那族浮动）。
    //   红侧：把 MergeExtraArgs 里那两条 warnings.Add 各注释掉 → 恰好 1a / 1b 红；把 KeyValueSeparator 改回 "=" →
    //   恰好 14a 红，其余全绿；恢复后复跑 ALL PASS。
    // DEC-220 补（2026-10-24 他点「同一段同一条只报一次」+ 实跑家底整份转格式）：
    //   基线 = 1,173 条（1,171 + 2：1e「模板里没有这一项，同一段同一条只报一次」+ 1f「同一条覆盖写了两遍只报一条」）。
    //   14a 是**跟改**不是新增（空值行断言从「LayerSplit = 尾随空格」收成「LayerSplit = 不带尾随空格」），条数不变。
    //   地板 = 1,173 − 49 = 1,124。
    // DEC-221（2026-10-25 他点「像这种空白值的参数，是不是不应该显示在配置文件里，更整洁一点」）：
    //   基线 = 1,178 条（1,173 + 5：15a「默认即空的名单是算出来的 6 格」1 条 + 15b「保存时那 6 格不再写行、
    //   老的空值行一并删掉」1 条 + 15c「默认非空的 10 格照旧照写」1 条 + 15d「注释与 ArgsN 一行不动」1 条 +
    //   15e「填了值就照写」1 条）。UiLayout 的 DEC-122③ 那条是**跟改**不是新增（从「16 格全在」收成
    //   「默认非空 10 格必须在 + 默认空 6 格不许剩空值行」），条数不变。
    //   地板 = 1,178 − 49 = 1,129。
    // DEC-222（2026-10-25 他报「删掉某模型的配置段、重启服务，模型列表里那件还在，只能退出程序重开」）：
    //   基线 = 1,186 条（1,179 + 7：14a llama 删段跟着少 / 14b 戳没变不重扫 / 14c Strata 删配置跟着少 /
    //   14d Ninfer 删段跟着少 / 14e 删的正是选中那件时落到还剩下的 / 14f-1 三处拉起入口各挂一次 /
    //   14f-2 Ninfer 两处各挂一次）。地板 = 1,186 − 49 = 1,137。
    // BUG-086（2026-10-27 他报「静默启动的时候还是有黑框闪过」）：WSL 侧清单改走 `\\wsl$\` 直读 + 静默启动那趟
    //   不许起 wsl.exe —— 基线 = 1,190 条（1,186 + 4：UNC 路径换算 / VM 路径回拼 / 走不通返回 null / 接线与闸）。
    //   地板 = 1,190 − 49 = 1,141。
    // BUG-088（同日他补一句「退出程序重新运行，还是有黑框一闪而过」）：真正的那个黑框是**主窗自己** —— 勾了
    //   「启动时隐藏到托盘」时老做法在 Shown 里 Hide()，那一帧已经画到屏幕上。改成 Show 之前挪到屏幕外，
    //   基线 = 1,192 条（1,190 + 2），地板 = 1,192 − 49 = 1,143。
    // BUG-089（同日他报「标题栏怎么搞成白色了」）：`ShowInTaskbar` 一切换就重建句柄、DWM 深色标题栏挂在旧句柄上，
    //   恢复那一步补一次 `UiDark.Apply` —— 基线 = 1,193 条（1,192 + 1），地板 = 1,193 − 49 = 1,144。
    // 2026-10-29（他实跑报「WIN 有更新、切到 WSL 箭头还亮」）：左栏小箭头的判据收进模块表
    //   `ModuleView.UpdateArrowLit`（按当前后端那一侧算）—— 基线 = 1,195 条（1,193 + 2：纯判据穷举 + 真页面两向），
    //   地板 = 1,195 − 49 = 1,146。
    // 2026-11-24（DEC-229，Strata 0.2.16 新布局兼容）：布局探测 6 条（旧/新布局选中路径、.venv 双位置、
    //   版本落点两向、根目录残留优先、更新校验包内身份）。
    // 2026-11-25（DEC-230 追加：Hy4-Flash 实测不好用、配置已剔除，hy4 那 6 条判据随功能一起删掉 —— 他的原话
    //   「后续没有继续使用 hy4 的想法，相关部分都删掉」）。基线回到 1,203 条，地板 = 1,203 − 49 = 1,154。
    // 2026-12-23 第七轮（Seppia 内置下载连败 3 次后的手动下载兜底 + Net.Download 完整性/续传）：新增 S-24 / S-24b 共 2 条，地板 1,243 → 1,245。
    // 2026-12-23 DEC-259（Ninfer 三引擎槽（DEC-262 正名 qwen3.8 / muse / qwen4，旧写 win/main/qwen 兼容）：muse 改名自 main，qwen4 独立目录槽，muse/qwen4 不接自动更新链）：
    //   新增 DEC-259-1~8 共 8 条，基线 1,282 → 1,290（实测 TOTAL 1,290 ALL PASS），地板 = 1,290 − 37 = 1,253。
    internal const int ChecksFloor = 1309;   // 2026-12-30（DEC-284 更新/回退收尾按模块窄扫：+3 条）：地板 = 1,306 + 3 = 1,309。
                                             // 2026-12-30（DEC-282 下载前自建父目录：+1 条）：地板 = 1,305 + 1 = 1,306。
                                             // 2026-12-29（DEC-279 Seppia 多档并存 + UD-Q4_K_XL 接入：+10 条 S-26~S-34）：地板 = 1,294 + 10 = 1,304。
                                             // 2026-12-28（DEC-278 下拉再点当前模型 = 恢复已保存配置：+2 条）：地板 = 1,292 + 2 = 1,294。
                                             // 2026-12-26（DEC-271 + BUG-099 + Glimmer 读侧闭环修复：+10 条）：地板 = 1,272 + 10 = 1,282。
                                             // 2026-12-24（DEC-268-6~7 Muse 跨次下载缓存 + 30 轮 Range 续传）：地板 = 1,268 + 2 = 1,270。
                                             // 2026-12-23 第十三轮（DEC-268 Muse 切 7z 自动整套链 +5 条 DEC-268-1~5）：地板 = 1,263 + 5 = 1,268（本轮开发目录自检实测 1,303 ALL PASS）。上轮 1,263：DEC-267 复用原更新窗 +2 条。
                                             // 2026-12-23 第六轮（Seppia 日志 chat+perf 合并：SeppiaLogMerger 配对，新增 S-23~S-23e 共 5 条）：
                                             //   基线 1,280（1,275 + 5），实测 1,278~1,280 条（GitHub 联网用例会抖 1~2 条），
                                             //   地板沿用「基线减 37」= 1,243。
                                             //   —— 上一轮 DEC-255：基线 1,275，地板 1,238。
    // 2026-12-19 第四轮（新主线引擎接上 GitHub 仓库 sss-ninfer-4080s）：新增 10 条
                                          //   （㉓-1 版本行与另两套引擎同一族 / ㉓-2 包白名单 / ㉓-3 包规划 /
                                          //    ㉓-4 发布解析（挑最新带 zip 的）/ ㉓-5 已安装判据（tag 要对上 exe sha）/
                                          //    ㉓-6 无记账时的时间粗判（不静默降级）/ ㉓-7 更新源三态 / ㉓-8 整套备份那一格 /
                                          //    ㉓-9 报价按引擎分派 / ㉓-10 设置页那一行），
                                          //   实测 1,238 条（GitHub 那几条联网用例会抖 1~2 条），地板沿用「基线减 37」= 1,201。
                                          //   2026-12-19 追加 ⑳-5b（main 段 --no-thinking × --default-reasoning-effort 互斥护栏）
                                          //   → 基线 1,239 条，地板 = 1,239 − 37 = 1,202。
    // 2026-12-19 第三轮（上下文快速选档 128K/256K/512K/1M）：新增 4 条
                                          //   （㉒-1 选档真填值 / ㉒-2 四档与 tag 齐 / ㉒-3 手填自定义不被改写 /
                                          //    ㉒-4 入口是框内箭头、下拉停在画外不占格），基线 1,223 → 1,228，地板 1,191；
                                          //   同日补 ㉑-5「并发数进脏判定，改了就点亮保存」→ 1,229，地板 1,192。
    // 2026-12-19 第二轮（main 显存账 + 并发数那一格）：新增 4 条（㉑-1 按模型分别算、
                                          //   ㉑-2 并发数只归 main 的 argv 分派、㉑-3 写回分派、㉑-4 高级区那一格只 main 出面），
                                          //   基线 1,219 → 1,223，地板 1,183 → 1,187。
    // 2026-12-19 Ninfer 按模型段选引擎（旧环 + 新主线并存）：
                                          //   新增 8 条（⑳-0 用例前提 + ⑳-1 老段逐字不变 / ⑳-2 main 段目录与 exe 且不注环 env /
                                          //   ⑳-3 engine 不进命令行且三枚新布尔不折裸值 / ⑳-4 main 的 kv-capacity ≥ max-context /
                                          //   ⑳-5 Legacy 与 Main 护栏分派 / ⑳-6 engine 值读写 / ⑳-7 版本行跟着段切），
                                          //   基线 1,211 → 1,219，地板 1,175 → 1,183（沿用"基线减 36"那一档余量）。
    // 沿革（往下都是历史）：2026-12-16 移除 Ninfer WSL 后端：删去 WSL 更新链/扫描/方块那批用例，
                                          // 基线回落约 1,214 条（随联网浮动），地板按新基线留余量 = 1,150
                                          // DEC-246（同日）引擎版本来源与升级通道（读在用组件引擎 + strata.py update）：
                                          // 新增 25 条（版本解析 / 定位穷举 / 两份 JSON 解析 / 收尾文案两态），基线 1,188 → 1,213，地板 1,150 → 1,175
                                          // 沿革：… → 1,217（DEC-233 .strata 档就绪判定与大小估算 +7 条）→ 1,219
                                          // （DEC-234 「已下载但未配置」认变体档 +2 条；四条 DEC-007 复算改成合成 GGUF，条数不变）→ 1,220
                                          // （DEC-235 分片补齐只认第一块 +1 条）→ 1,228
                                          // （DEC-236 Qwen4 Loop 开关三态 +8 条）→ 1,234
                                          // （DEC-237 qwen4 思考档位换表 +6 条）→ 1,239
                                          // （DEC-238 Loop 开关并入参数表 +5 条：拨了亮保存 / 没拨过不钉死 / 没保存不落盘）
                                          // （DEC-239/240/241 三批：采样六格 7a~7e、三页槽位顺序、qwen4 出面改按族 → 1,245）
                                          // （DEC-242 qwen4 草稿数落 qwen4_mtp_spec + 按 MTP 置灰 +13 条）→ 1,258

    // DEC-164（BUG-068 第二条残留：开机自启的 HKCU Run 键也按进程收口）那批：基线 = 1,011 条（1,009 + 2），地板 = 962
    // DEC-163（八类引擎台账改「去重照记」+ 「写全量」开关整套退役）那一批**净条数不变** = 基线仍 1,009、地板仍 960（组成变了，见 DEC-163）
    // DEC-162 那批：基线 = 1,009 条（1,011 − 2：删掉合并窗口/聚合行/fromNoiseTable 那 5 条，新增「合并档作废」枚举 + 守卫扫描 + 真路径两面 3 条，分类三合一），地板 = 1,009 − 49 = 960
    // 上一批 DEC-161：基线 = 1,011 条（1,007 + 4：时间戳判据三面 + 一个家三面 + 真路径两面 + 三个写点扫描），地板曾 = 962
    // DEC-160 那批：基线 = 1,007 条（+10：网关两条收手 + 挂断判据四面 + 排队两面 + 外部闸门两面 + 喂样本三族 + 那道闸只有一个家 + 引擎侧旗标禁令），地板 = 1,007 − 49
    // 原 DEC-159 口径：地板 948 =   // DEC-159 那批之后基线 = 997 条（+12：③ 取景三面与取样节拍 2 条 + DEC-159 五条 + 设置页那一格 1 条 + 其余 4 条），地板 = 997 − 49   // DEC-157 + DEC-158 起基线 **985**（开发目录实测 983~985：GitHub 那两条网络用例走没走到抖 1~2 条）；
                                           // 956 + 29 = DEC-157 那批 13 条（台账纯函数 + 真路径喂样本 + 三处接线 + 旧键换算三面 + 走段两面 + 方块确认 + 那一格只在「通用」+ 两句文案）
                                           //            + DEC-158 那批 16 条（分类逐档 + 不误伤 + 条件放行 + 合并/节流窗口 + 空行那面 + fromNoiseTable 命中 + 开关与设置页两面 + 按档穷举）。
                                           // 地板取最低那档再留余量 = 基线减 49

    static int Finish(StringBuilder sb, string outPath, int failures)
    {
        // 条数从**报告正文**数：`SelfTest.Gateway.cs` 那份 partial 有它自己的 Check 闭包，本地变量数不到它（少三十几条 = 第二个家）
        int checks = sb.ToString().Split('\n').Count(l => l.StartsWith("PASS ") || l.StartsWith("FAIL "));
        // 总条数进报告（"基线 N 条"这件事从此不只在文档里，deploy.ps1 的那一步也读这一行）
        sb.AppendLine($"TOTAL {checks} 条（地板 {ChecksFloor}）");
        if (checks < ChecksFloor)
            sb.AppendLine($"FAIL  条数掉到地板以下：跑了 {checks} 条 < {ChecksFloor} —— 大概率是某块断言整段没执行（看上面有没有 EXCEPTION 行）");
        sb.AppendLine();
        bool ok = failures == 0 && checks >= ChecksFloor;
        sb.AppendLine(ok ? "ALL PASS" : (failures == 0 ? "FAILURE(S): 条数不足" : failures + " FAILURE(S)"));
        try { File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false)); } catch { }
        return ok ? 0 : 1;
    }

    static bool Materialize(Settings s, out JsonObject? cfg, out string error)
    {
        cfg = null;
        if (!MainForm.BuildEffectiveConfig(s, out var eff, out error)) return false;
        try
        {
            cfg = JsonNode.Parse(File.ReadAllText(eff)) as JsonObject;
            return cfg is not null;
        }
        catch (Exception ex) { error = "读回运行配置失败: " + ex.Message; return false; }
    }

    static bool Rejects(Settings s, string keyword)
        => !MainForm.BuildEffectiveConfig(s, out _, out var err) && err.Contains(keyword);

    static List<string> ArgList(JsonObject? node) =>
        (node?["args"] as JsonArray)?.Select(x => x?.GetValue<string>() ?? "").ToList() ?? new List<string>();

    static List<string> BaseArgs(string configPath) =>
        ArgList(JsonNode.Parse(File.ReadAllText(configPath)) as JsonObject);

    static Dictionary<string, string?> Managed(List<string> args)
    {
        var keys = new[] { "--max-context", "--kv", "--kv-resident", "--spec", "--spec-min-p", "--expert-cache", "--prefill", "--vram-reserve-mib" };
        var d = keys.ToDictionary(k => k, k => Value(args, k));
        d["--vision"] = args.Contains("--vision") ? "1" : null;
        d["--mmap-experts"] = args.Contains("--mmap-experts") ? "1" : null;
        return d;
    }

    static string? Value(List<string> args, string flag)
    {
        var i = args.IndexOf(flag);
        return i >= 0 && i + 1 < args.Count ? args[i + 1] : null;
    }
        // 就地写保真用的两条逐字节比较（"没动的行必须逐字节原样"只有这么验才算数）
        static bool BytesEqual(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);
        static int DiffLines(byte[] a, byte[] b)
        {
            var la = SplitLf(Encoding.UTF8.GetString(a));
            var lb = SplitLf(Encoding.UTF8.GetString(b));
            if (la.Length != lb.Length) return Math.Abs(la.Length - lb.Length) + 1000;   // 行数都变了：给个大数
            int n = 0;
            for (int i = 0; i < la.Length; i++) if (la[i] != lb[i]) n++;
            return n;
        }
        static string[] SplitLf(string s) => s.Replace("\r\n", "\n").Split('\n');
}

// 自检里给自绘控件发 BM_CLICK 用的最小 P/Invoke（user32）
internal static class Win32
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    internal static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

}
