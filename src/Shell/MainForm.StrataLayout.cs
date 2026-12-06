using System.IO;
using System.Text.RegularExpressions;

namespace MultiLauncher;

// Strata 0.2.16 起换了目录布局（源码 0.2.20 起）：Python / Rust 源码与入口从根目录搬进 `terminal\`，
// 根目录不再有 `CMakeLists.txt` / `setup.py` / `serve\`。壳原先有 5 处按旧布局写死了路径 ——
// 启动服务（serve\server.py）、源码版本（CMakeLists.txt）、SETUP 入口（START-HERE.bat）、
// 更新链校验（包内 CMakeLists.txt）、引擎同步（`import setup` 的工作目录）—— 这里集中解析，
// **新布局优先、旧布局回退**，各调用点不再各写一份候选。
// 2026-11-24（DEC-229）：隔离测试目录 D:\Strata-0220 = 源码 0.2.20 + 引擎 0.1.66；日常 D:\Strata 仍是旧的 0.1.45 布局。
internal sealed record StrataLayout(
    string Root,
    bool NewLayout,
    string Python,             // 选中的 python.exe；两处都没有时为空串（错误信息用 PythonCandidates 报两候选）
    string ServerScript,       // 选中的 server.py；两处都没有时给新布局候选（错误信息用 ServerCandidates 报两候选）
    string SetupEntry,         // 新布局 = terminal\setup.py；旧布局 = START-HERE.bat
    string ServiceWorkingDir,  // 服务的工作目录：新布局 = terminal\，旧布局 = Root
    string SetupWorkingDir)    // SETUP / 引擎同步的工作目录 = SetupEntry 所在目录（官方 START-HERE.bat 也是 cd 到 terminal）
{
    internal bool SetupIsPython => SetupEntry.EndsWith(".py", StringComparison.OrdinalIgnoreCase);

    /// <summary>0.2.20 的权威源码版本落点 = `terminal\strata_cli\__init__.py` 的 `PRODUCT_VERSION`。
    /// **新布局优先**：从旧布局原地升到 0.2.20 时根目录会留着旧的 CMakeLists.txt（覆盖只拷不删），
    /// 先读它就会继续报旧号、检查更新永远误报新版。读不到才回退 CMakeLists（旧布局）。</summary>
    internal static string ReadSourceVersion(string root)
    {
        var product = MatchVersion(Path.Combine(root, "terminal", "strata_cli", "__init__.py"),
            @"PRODUCT_VERSION\s*=\s*[""']([\d.]+)");
        if (product.Length > 0) return product;
        return MatchVersion(Path.Combine(root, "CMakeLists.txt"), @"project\(strata VERSION\s+([\d.]+)");
    }

    static string MatchVersion(string file, string pattern)
    {
        try
        {
            var m = Regex.Match(File.ReadAllText(file), pattern);
            if (m.Success) return m.Groups[1].Value;
        }
        catch { /* 文件缺失 / 读不动：调用方按"读不到"处理 */ }
        return "";
    }

    internal static StrataLayout Resolve(string root)
    {
        var terminal = Path.Combine(root, "terminal");
        var newServer = Path.Combine(terminal, "serve", "server.py");
        var oldServer = Path.Combine(root, "serve", "server.py");
        bool isNew = File.Exists(newServer);
        var server = isNew || !File.Exists(oldServer) ? newServer : oldServer;
        var newSetup = Path.Combine(terminal, "setup.py");
        var oldSetup = Path.Combine(root, "START-HERE.bat");
        // 新布局目录在就优先：从旧布局升上来之后根目录的 START-HERE.bat 可能还残留，不许它抢先
        var setup = File.Exists(newSetup) || !File.Exists(oldSetup) ? newSetup : oldSetup;
        return new StrataLayout(
            root,
            isNew,
            FindPython(root),
            server,
            setup,
            isNew ? terminal : root,
            Path.GetDirectoryName(setup) ?? root);
    }

    /// <summary>.venv 双位置都认：根 `.venv` 是老位置；0.2.16 起官方 START-HERE.bat 会把它迁到 `terminal\.venv`。</summary>
    internal static string FindPython(string root)
    {
        foreach (var p in PythonCandidates(root))
            if (File.Exists(p)) return p;
        return "";
    }

    internal static string[] PythonCandidates(string root) => new[]
    {
        Path.Combine(root, ".venv", "Scripts", "python.exe"),
        Path.Combine(root, "terminal", ".venv", "Scripts", "python.exe"),
    };

    internal static string[] ServerCandidates(string root) => new[]
    {
        Path.Combine(root, "terminal", "serve", "server.py"),
        Path.Combine(root, "serve", "server.py"),
    };
}
