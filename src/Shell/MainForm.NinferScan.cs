using System.Diagnostics;
using System.Drawing;
using System.Text;

namespace MultiLauncher;

// Ninfer 的扫描：家底里的段 = 下拉的件（2026-12-16 起单后端 WIN）。
// 2026-10-15 从 MainForm.Ninfer.cs 整段搬出；WSL 那套 VM 扫描随后端移除整段删掉。
public partial class MainForm
{
    // ---------------- 扫描：两个后端各扫各的（DEC-087 第④条：关掉那一侧 = 连扫都不扫） ----------------

    /// <summary>Ninfer 侧的模型列表（下拉用它）。判据是**家底里的段**，不是扫到的件：
    /// 壳不新建段、也不猜（同 llama 的"段不存在就报错不猜"），所以「扫到但没有段」的件不进下拉，
    /// 只在日志里点一句（他要是想加新件，仍然只能自己往 ini 里加一段）。</summary>
    List<ModelEntry> ScanNinferModels()
    {
        var s = _config.Current;
        var list = new List<ModelEntry>();
        var all = ReadNinferSections();
        // DEC-136（C-3）：段名 = 对外 model-id，**必须两两不同名** —— 判据 `DuplicateModelIds` 早就写好了，
        // 可全代码只有自检在喂样本（"判据写了没接线"这一族第四次：BUG-044 的 `StartGateway("ninfer")`、
        // `NinferModelAction` 无人挂、`NinferExeBackupDir` 只写不读、这次）。重名时壳与引擎都只会命中第一段
        // （下面三处 `FirstOrDefault(Name == tag)`），界面出现两枚逐字相同的项、起的是上面那一件，一行日志都没有。
        var dup = NinferIni.DuplicateModelIds(all);
        if (dup is not null)
            LogN($"段名重复：[{dup}] 在这份文件里出现了不止一次 —— model-id 必须两两不同名，" +
                 "引擎与壳都只会命中第一段，另一段的家底一个字用不上。请把其中一段改个名字。");
        foreach (var sec in all)
        {
            if (!NinferIni.UsableSectionName(sec.Name)) { LogN($"段名 [{sec.Name}] 不能当 model-id 用（带空格或方括号），这一条不列"); continue; }
            bool ready = true; string note = ""; string size = "";
            var path = NinferWinArtifactPath(s, sec.File, NinferIni.EngineOf(sec));
            if (path.Length == 0) { ready = false; note = "段里没写 file，而且引擎目录里也没有同名件"; }
            else if (!File.Exists(path)) { ready = false; note = "件不存在：" + path; }
            sec.File = path;         // 起服务用绝对路径（段里允许只写叶子名 = 相对引擎目录）
            // 占用估算那一格：与起前那道显存账**共用** NinferNeedGiBFor —— 件字节 + 池 × 档表，
            // 不加余量。量不到（件不在）就空着，与升级前同形。
            if (NinferNeedGiBFor(sec.Name) is { } need) size = "≈" + need.ToString("0.0") + "G";
            // DEC-136（C-3）：重名那两段一律标灰 —— 引擎与壳都只会命中第一段 = 起错件，宁可在界面上把话说明白
            if (dup is not null && string.Equals(sec.Name, dup, StringComparison.OrdinalIgnoreCase))
            { ready = false; note = "段名与另一段重复（model-id 必须两两不同名）：这一段的家底壳用不上"; }
            list.Add(new ModelEntry(sec.Name, sec.File, sec.Name, ready, note)
            {
                Backend = ModelEntry.BackendNinfer,
                SizeText = size,
            });
        }
        return list;
    }

    List<ModelEntry> _ninferModels = new();          // 下拉那一路用的缓存（模块表从这儿取）

    /// <summary>WIN 侧件路径：段里写绝对路径就用它；只写叶子名（或写的目录换了）就到**这一段自己的引擎目录**里
    /// 找同名件（按段级 engine：qwen3.8 = 「Qwen3.8 引擎目录」，muse = 「Muse 引擎目录」，qwen4 = 「Qwen4 引擎目录」）。
    /// 两个方向都不猜路径之外的东西。</summary>
    internal static string NinferWinArtifactPath(Settings s, string fileIn, string engine = NinferIni.EngineQwen38)
    {
        var f = (fileIn ?? "").Trim();
        var dir = NinferDirFor(s, engine);
        if (f.Length > 0 && Path.IsPathRooted(f) && File.Exists(f)) return f;
        var leaf = f.Length > 0 ? Path.GetFileName(f) : "";
        if (leaf.Length > 0 && dir.Length > 0 && File.Exists(Path.Combine(dir, leaf))) return Path.Combine(dir, leaf);
        return f.Length > 0 ? f : "";              // 原样交回去，Ready 那一步会报"件不存在"
    }
}
