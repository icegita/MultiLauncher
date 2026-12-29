using System.Text;

namespace MultiLauncher;

// Seppia 的家底（`data\config\seppia\<档名>.ini`，壳写、key=value 平铺；默认档 = seppia.ini）。
// 每档一份：模型/草稿/视觉路径 + 上下文/思考档/PLE I/O/视觉开关/附加参数都住自己那一份。
// 写盘与备份归 MainForm.SeppiaConfig.cs（BackupFileTo / TrimBackupsIn 那一套）；这里只做纯解析与取值。
internal static class SeppiaIni
{
    internal const string KeyModelPath = "model_path";
    internal const string KeyDrafterPath = "drafter_path";
    internal const string KeyVisionPath = "vision_path";
    internal const string KeyCtx = "ctx";
    internal const string KeyKv = "kv";
    internal const string KeyEffort = "effort";
    internal const string KeyPleIo = "ple_io";
    internal const string KeyVision = "vision";
    internal const string KeyExtraArgs = "extra_args";
    internal const string KeyTemperature = "temperature";
    internal const string KeyTopP = "top_p";
    internal const string KeyTopK = "top_k";
    internal const string KeyMinP = "min_p";
    internal const string KeyPresence = "presence_penalty";
    internal const string KeyRepeatPenalty = "repeat_penalty";
    internal const string KeyMaxBatch = "max_batch";

    internal static readonly string[] Keys =
    {
        KeyModelPath, KeyDrafterPath, KeyVisionPath, KeyCtx, KeyKv, KeyEffort, KeyPleIo, KeyVision, KeyExtraArgs,
        KeyTemperature, KeyTopP, KeyTopK, KeyMinP, KeyPresence, KeyRepeatPenalty, KeyMaxBatch,
    };

    /// <summary>文件里现在有哪些键值（平铺 key=value；注释行 / 空行 / [段] 行忽略，大小写不敏感）。</summary>
    internal static Dictionary<string, string> Read(string path)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(path)) return map;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';') || line.StartsWith('[')) continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                map[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }
        }
        catch { /* 读不动 = 空表（调用方按默认值走） */ }
        return map;
    }

    /// <summary>Settings 里那一档的当前值（与文件同一套键名、同一套字符串口径）。</summary>
    internal static Dictionary<string, string> ValuesOf(Settings s) => new(StringComparer.OrdinalIgnoreCase)
    {
        [KeyModelPath] = (s.SeppiaModelPath ?? "").Trim(),
        [KeyDrafterPath] = (s.SeppiaDrafterPath ?? "").Trim(),
        [KeyVisionPath] = (s.SeppiaVisionPath ?? "").Trim(),
        [KeyCtx] = (s.SeppiaCtx ?? "").Trim(),
        [KeyKv] = MainForm.SeppiaKvValue(s),
        [KeyEffort] = (s.SeppiaEffort ?? "").Trim(),
        [KeyPleIo] = MainForm.SeppiaPleIoValue(s),
        [KeyVision] = s.SeppiaVision ? "true" : "false",
        [KeyExtraArgs] = (s.SeppiaExtraArgs ?? "").Trim(),
        [KeyTemperature] = (s.SeppiaTemperature ?? "").Trim(),
        [KeyTopP] = (s.SeppiaTopP ?? "").Trim(),
        [KeyTopK] = (s.SeppiaTopK ?? "").Trim(),
        [KeyMinP] = (s.SeppiaMinP ?? "").Trim(),
        [KeyPresence] = (s.SeppiaPresence ?? "").Trim(),
        [KeyRepeatPenalty] = (s.SeppiaRepeatPenalty ?? "").Trim(),
        [KeyMaxBatch] = (s.SeppiaMaxBatch ?? "").Trim(),
    };

    /// <summary>整份文件的文本（壳写：固定次序、`key = value`、UTF-8 无 BOM；空值写成 `key =` 不留尾随空格）。</summary>
    internal static string ToText(Settings s)
    {
        var v = ValuesOf(s);
        var sb = new StringBuilder();
        sb.AppendLine("# Seppia 模型参数（壳写；改完点「保存」或重启生效）");
        foreach (var k in Keys)
        {
            var val = v.TryGetValue(k, out var x) ? x : "";
            sb.AppendLine(val.Length > 0 ? k + " = " + val : k + " =");
        }
        return sb.ToString();
    }

    /// <summary>把文件里的已知键灌进 Settings（缺键保持原值 / 默认值）。返回文件在不在。</summary>
    internal static bool LoadInto(Settings s, string path)
    {
        if (!File.Exists(path)) return false;
        var m = Read(path);
        string Get(string k, string fallback) => m.TryGetValue(k, out var v) ? v : fallback;
        s.SeppiaModelPath = Get(KeyModelPath, s.SeppiaModelPath);
        s.SeppiaDrafterPath = Get(KeyDrafterPath, s.SeppiaDrafterPath);
        s.SeppiaVisionPath = Get(KeyVisionPath, s.SeppiaVisionPath);
        s.SeppiaCtx = Get(KeyCtx, s.SeppiaCtx);
        s.SeppiaKv = Get(KeyKv, s.SeppiaKv);
        s.SeppiaEffort = Get(KeyEffort, s.SeppiaEffort);
        s.SeppiaPleIo = Get(KeyPleIo, s.SeppiaPleIo);
        s.SeppiaVision = ParseBool(Get(KeyVision, s.SeppiaVision ? "true" : "false"));
        s.SeppiaExtraArgs = Get(KeyExtraArgs, s.SeppiaExtraArgs);
        s.SeppiaTemperature = Get(KeyTemperature, s.SeppiaTemperature);
        s.SeppiaTopP = Get(KeyTopP, s.SeppiaTopP);
        s.SeppiaTopK = Get(KeyTopK, s.SeppiaTopK);
        s.SeppiaMinP = Get(KeyMinP, s.SeppiaMinP);
        s.SeppiaPresence = Get(KeyPresence, s.SeppiaPresence);
        s.SeppiaRepeatPenalty = Get(KeyRepeatPenalty, s.SeppiaRepeatPenalty);
        s.SeppiaMaxBatch = Get(KeyMaxBatch, s.SeppiaMaxBatch);
        return true;
    }

    internal static bool ParseBool(string? text)
    {
        var t = (text ?? "").Trim().ToLowerInvariant();
        return t is "true" or "1" or "on" or "yes";
    }

    internal static string KeyLabel(string key) => key switch
    {
        KeyModelPath => "模型文件",
        KeyDrafterPath => "草稿模型目录",
        KeyVisionPath => "视觉文件",
        KeyCtx => "上下文",
        KeyKv => "KV 精度",
        KeyEffort => "思考深度",
        KeyPleIo => "PLE I/O",
        KeyVision => "视觉",
        KeyExtraArgs => "附加参数",
        KeyTemperature => "temperature",
        KeyTopP => "top-p",
        KeyTopK => "top-k",
        KeyMinP => "min-p",
        KeyPresence => "presence-penalty",
        KeyRepeatPenalty => "repeat-penalty",
        KeyMaxBatch => "并发数",
        _ => key,
    };

    /// <summary>与基线比一遍：哪些键变了（空表 = 一个字节都不用写）。布尔按「开 / 关」报，路径与值报原文。</summary>
    internal static List<string> Diff(Dictionary<string, string> effective, Settings s)
    {
        var cur = ValuesOf(s);
        var list = new List<string>();
        foreach (var k in Keys)
        {
            var a = effective.TryGetValue(k, out var av) ? av : "";
            var b = cur.TryGetValue(k, out var bv) ? bv : "";
            if (string.Equals(a, b, StringComparison.Ordinal)) continue;
            string Show(string v) => k == KeyVision ? (ParseBool(v) ? "开" : "关") : (v.Length > 0 ? v : "留空");
            list.Add($"{KeyLabel(k)} {Show(a)} → {Show(b)}");
        }
        return list;
    }
}
