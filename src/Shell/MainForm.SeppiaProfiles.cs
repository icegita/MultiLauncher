// 从 MainForm.SeppiaConfig.cs 整段搬出（2026-12-29 DEC-279）：Seppia 多档（每档一份家底 ini）的纯逻辑。
// 默认档仍用 seppia.ini（老文件一字不动）；新增档 = <档名>.ini，按卡3 下拉切换、ApplySeppiaRecord 读盘。
// 2026-12-30（DEC-282）：内置第二档（UD-Q4_K_XL）已撤，多档机制保留以便日后按需加档。
using System.Text;

namespace MultiLauncher;

public partial class MainForm
{
    internal static readonly string[] SeppiaPleIoValues = { "auto", "direct", "mmap", "ram" };

    /// <summary>按档名取家底：默认档仍用 seppia.ini（老文件一字不动），其余档 = &lt;档名&gt;.ini。</summary>
    internal static string SeppiaIniPathFor(string? tag)
    {
        var t = (tag ?? "").Trim();
        if (t.Length == 0 || string.Equals(t, SeppiaDefaultTag, StringComparison.OrdinalIgnoreCase))
            return SeppiaIniPath();
        var safe = new string(t.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray());
        return Path.Combine(SeppiaConfigDir(), safe + ".ini");
    }

    /// <summary>目录里现有哪些档：seppia.ini = 默认档，其余 &lt;档名&gt;.ini = 各自档名；没有文件 = 空表（由 Settings 兜底）。</summary>
    internal static List<string> SeppiaProfileTags()
    {
        var list = new List<string>();
        try
        {
            var dir = SeppiaConfigDir();
            if (!Directory.Exists(dir)) return list;
            if (File.Exists(Path.Combine(dir, SeppiaIniFileName))) list.Add(SeppiaDefaultTag);
            foreach (var f in Directory.GetFiles(dir, "*.ini"))
            {
                var stem = Path.GetFileNameWithoutExtension(f);
                if (stem.Equals(Path.GetFileNameWithoutExtension(SeppiaIniFileName), StringComparison.OrdinalIgnoreCase)) continue;
                if (!list.Contains(stem, StringComparer.OrdinalIgnoreCase)) list.Add(stem);
            }
        }
        catch { /* 读不动 = 空表，按选中档兜底 */ }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>按档把参数格复位到出厂值（保留 SeppiaDir / 草稿与视觉路径等共用项），tag 仍保持传入档名。
    /// 必须先于 <see cref="SeppiaIni.LoadInto"/>：否则目标档 ini 缺键时会继承上一档内存里的值
    /// （2026-12-30 实测：387 档 seppia.ini 没有 ple_io，从 Q4 档切回来时 ple_io=mmap 漏过去，丢了 ram 的 zero-copy GPU gather）。</summary>
    internal static void ApplySeppiaDefaultsForTag(Settings s, string tag)
    {
        var d = new Settings();
        var t = (tag ?? "").Trim();
        s.SeppiaModel = t.Length > 0 ? t : SeppiaDefaultTag;
        s.SeppiaModelPath = d.SeppiaModelPath;
        s.SeppiaCtx = d.SeppiaCtx;
        s.SeppiaKv = d.SeppiaKv;
        s.SeppiaEffort = d.SeppiaEffort;
        s.SeppiaPleIo = d.SeppiaPleIo;
        s.SeppiaVision = d.SeppiaVision;
        s.SeppiaExtraArgs = d.SeppiaExtraArgs;
        s.SeppiaTemperature = d.SeppiaTemperature;
        s.SeppiaTopP = d.SeppiaTopP;
        s.SeppiaTopK = d.SeppiaTopK;
        s.SeppiaMinP = d.SeppiaMinP;
        s.SeppiaPresence = d.SeppiaPresence;
        s.SeppiaRepeatPenalty = d.SeppiaRepeatPenalty;
        s.SeppiaMaxBatch = d.SeppiaMaxBatch;
    }

    /// <summary>拆分 GGUF 的分片齐不齐：认 `...-00001-of-00002.gguf` 这种尾缀，缺片就点名。</summary>
    internal static string? SeppiaSplitShardsProblem(string? modelPath)
    {
        var p = (modelPath ?? "").Trim();
        if (p.Length == 0 || !File.Exists(p)) return null;     // 主文件自己不在由调用方先报
        var name = Path.GetFileName(p);
        var of = name.LastIndexOf("-of-", StringComparison.Ordinal);
        if (of < 0) return null;
        var dash = name.LastIndexOf('-', of - 1);
        if (dash < 0) return null;
        if (!int.TryParse(name[(dash + 1)..of], out var idx) || !int.TryParse(name[(of + 4)..].Replace(".gguf", "", StringComparison.OrdinalIgnoreCase), out var total)
            || idx < 1 || total < 2 || idx > total) return null;
        var dir = Path.GetDirectoryName(p) ?? "";
        var prefix = name[..(dash + 1)];
        for (int i = 1; i <= total; i++)
        {
            var shard = Path.Combine(dir, prefix + i.ToString("D5") + "-of-" + total.ToString("D5") + ".gguf");
            if (!File.Exists(shard)) return "缺分片：" + Path.GetFileName(shard) + "（与 " + name + " 同一目录）";
        }
        return null;
    }

    /// <summary>PLE（n-gram 表）I/O 模式归一：只认引擎四档，其它/空白回落 ram（老档原样）。</summary>
    internal static string SeppiaPleIoValue(Settings s)
    {
        var v = (s.SeppiaPleIo ?? "").Trim().ToLowerInvariant();
        return SeppiaPleIoValues.Contains(v) ? v : "ram";
    }

    internal static string? SeppiaPleIoProblem(string? v)
    {
        var t = (v ?? "").Trim();
        return t.Length == 0 || SeppiaPleIoValues.Contains(t, StringComparer.OrdinalIgnoreCase)
            ? null : "PLE I/O 只能是 " + string.Join(" / ", SeppiaPleIoValues) + "。";
    }

    static void WriteSeppiaIniAtomically(string path, Settings s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, SeppiaIni.ToText(s), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
