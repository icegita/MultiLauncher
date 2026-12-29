using System.Diagnostics;
using System.Text;

namespace MultiLauncher;

// 取远端内容：优先 .NET 的 HttpClient（走 schannel）。
// 本机实测：在受限环境下 schannel 会拿不到凭证（SEC_E_NO_CREDENTIALS，curl 同样报 0x8009030e），
// 而项目 .venv 里的 Python 自带 OpenSSL + 根证书、同一台机器上能正常访问 GitHub，
// 因此 HttpClient 失败时退回 Python 下载，保证「检查更新」在网络正常时不会因 TLS 后端而失效。
internal static class Net
{
    static readonly HttpClient Http = NewClient();

    static HttpClient NewClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(180) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("MultiLauncher");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    // 大包（几百 MB）在 GitHub CDN 上长连接频繁被 EOF/RST，4 轮预算常常在差几十 MB 时用尽。
    // 现在：最多 30 轮、只要本轮有进展就清零连续失败计数，连续 3 轮零进展才删半截包从头来；
    // 半截包已存在时跳过本机不稳的 HttpClient，直接走 Python（OpenSSL）按 Range 续传。
    internal const int MaxDownloadAttempts = 30;
    internal const int MaxZeroProgressAttempts = 3;

    // 纯函数：这一轮失败后是否重置本趟进度并从头再来。有进展（done > before）永不重置；
    // 只有连续零进展 / 拿不到总长 / 下过头才没法续传。缓存是否删由 keepPartialOnCancel 定。
    internal static bool DownloadShouldReset(long done, long before, long total, int zeroRun) =>
        total <= 0 || done > total || (done <= before && zeroRun >= MaxZeroProgressAttempts);

    // 纯函数：已有半截包时不再先试 HttpClient（本机 schannel 每轮第一时间 EOF），直接 Python 续传。
    internal static bool DownloadUseHttpFirst(long done) => done == 0;

    /// <summary>跨次下载缓存的文件名（纯函数）：叶子名 + 体积 + sha 前 12 位 + URL 指纹。
    /// 远端换包（URL / 体积 / 摘要任一变化）就换文件名，绝不复用旧半截包。</summary>
    internal static string CacheFileName(string url, string name, long size, string sha)
    {
        var leaf = Path.GetFileName((name ?? "").Replace('\\', '/'));
        var bad = Path.GetInvalidFileNameChars();
        leaf = new string(leaf.Select(c => Array.IndexOf(bad, c) >= 0 ? '_' : c).ToArray());
        if (leaf.Length == 0) leaf = "download";
        if (leaf.Length > 80) leaf = leaf[^80..];
        var hex = (sha ?? "").Trim();
        int colon = hex.IndexOf(':');
        if (colon >= 0) hex = hex[(colon + 1)..];
        var fp = new string(hex.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();
        if (fp.Length > 12) fp = fp[..12];
        if (fp.Length == 0) fp = "nosha";
        var u = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url ?? ""));
        var ufp = Convert.ToHexString(u.AsSpan(0, 4)).ToLowerInvariant();
        return $"{leaf}.{size}.{fp}.{ufp}.part";
    }

    // 下载 url 到 dest；成功返回 true，且**实际字节数与 Content-Length 逐字节对上**才算成功。
    // 中途断流（代理截断、连接被重置）不再当成"下完了"：保留半截包，按 Range 续传，最多 30 轮；
    // .NET HttpClient（schannel）先试一轮，不行退 Python（OpenSSL，本机对 GitHub 更稳）续传。
    // expectSize > 0 时：字节数已知，可拿它当 Range 续传的总长并校验缓存；dest 已有同长缓存直接返回 true
    // （内容完整性仍由调用方的 Net.VerifyDownload 按 sha256 把关）。
    // 失败时 error 带各后端原因；keepPartialOnCancel 为真时取消/失败保留半截包供下次续传，否则删掉。
    // onProgress(已下字节, 总字节)，总长拿不到时传 0。
    // cancel：DEC-055 的「取消」——每块搬运前问一次；取消后**不重试、不退后端**。
    public static bool Download(string url, string dest, string venvPython, out string error,
                                Action<long, long>? onProgress = null, Func<bool>? cancel = null,
                                long expectSize = 0, bool keepPartialOnCancel = false)
    {
        error = "";
        long done = 0, total = expectSize;
        int zeroRun = 0;
        var notes = new List<string>();
        // 统一缓存家 data\tmp\update-dl\ 是按需建的（DEC-273 才改的落点），清过 tmp 或首次升级时并不存在；
        // 下载之前先把 dest 的父目录建好，否则 HttpClient 与 Python 助手都会报「Could not find a part of the path」。
        // 建在这一处 = 所有更新链（含以后接入的新引擎）自动带上，不用各链自己记着建目录。
        try
        {
            var dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        catch (Exception ex) { error = "下载目录建不出来：" + ex.Message; return false; }
        // 跨次续传：缓存开关打开时先看 dest 上留的半截包（调用方用指纹文件名保证不与别的包串）
        if (keepPartialOnCancel)
        {
            try
            {
                if (File.Exists(dest))
                {
                    long cached = new FileInfo(dest).Length;
                    if (expectSize > 0 && cached == expectSize) return true;   // 已下齐，交给调用方校验
                    if (expectSize > 0 && cached > expectSize) TryDelete(dest); // 缓存比远端还长 = 串包，删掉重来
                    else done = cached;
                }
            }
            catch { /* 缓存读不到就当没有 */ }
        }
        for (int attempt = 0; attempt < MaxDownloadAttempts; attempt++)
        {
            if (cancel is not null && cancel()) { error = "已取消"; if (!keepPartialOnCancel) TryDelete(dest); return false; }
            bool isHttp = attempt == 0 && DownloadUseHttpFirst(done);
            if (!isHttp && !File.Exists(venvPython)) break;
            long before = done;
            bool ok = isHttp
                ? TryHttp(url, dest, onProgress, cancel, ref done, ref total, out var e)
                : TryPython(url, dest, venvPython, onProgress, cancel, ref done, ref total, out e);
            if (cancel is not null && cancel()) { error = "已取消"; if (!keepPartialOnCancel) TryDelete(dest); return false; }
            if (ok && (total <= 0 || done == total)) return true;
            notes.Add((isHttp ? "HttpClient" : "python") + ": " + e);
            zeroRun = done > before && total > 0 && done < total ? 0 : zeroRun + 1;
            // 有进展就留半截包，下一轮 Range: bytes=<done>- 续传；连续 3 轮零进展才收手
            if (DownloadShouldReset(done, before, total, zeroRun))
            {
                done = 0; total = 0; zeroRun = 0;
                if (!keepPartialOnCancel) TryDelete(dest);
                continue;
            }
            if (attempt < MaxDownloadAttempts - 1) Thread.Sleep(300);
        }
        error = string.Join(" | ", notes);
        if (!keepPartialOnCancel) TryDelete(dest);
        return false;
    }

    static bool TryHttp(string url, string dest, Action<long, long>? onProgress, Func<bool>? cancel,
                        ref long done, ref long total, out string error)
    {
        error = "";
        bool cancelled = false;
        try
        {
            long start = done;
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (start > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(start, null);
            using var resp = Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
            resp.EnsureSuccessStatusCode();
            bool append = resp.StatusCode == System.Net.HttpStatusCode.PartialContent && start > 0;
            long chunk = resp.Content.Headers.ContentLength ?? 0;
            if (chunk > 0) total = append ? start + chunk : chunk;
            if (!append) done = 0;
            using var src = resp.Content.ReadAsStream();
            using var file = new FileStream(dest, append ? FileMode.Append : FileMode.Create, FileAccess.Write);
            done = Pump(src, file, done, total, onProgress, cancel, ref cancelled);
            if (total > 0 && done != total)
                error = $"只拿到 {done}/{total} 字节（连接被中途截断）";
            return error.Length == 0;
        }
        catch (OperationCanceledException) { cancelled = true; error = "已取消"; }
        catch (Exception ex) { error = ex.Message; }
        if (cancelled) throw new OperationCanceledException();
        // 异常中断时文件里已经落盘的那部分才是真实进度，下一轮按它续传，不能少也不能多
        if (File.Exists(dest)) done = new FileInfo(dest).Length;
        return false;
    }

    static bool TryPython(string url, string dest, string venvPython, Action<long, long>? onProgress,
                          Func<bool>? cancel, ref long done, ref long total, out string error)
    {
        error = "";
        bool cancelled = false;
        try
        {
            var script = Path.Combine(Path.GetDirectoryName(dest) ?? Path.GetTempPath(), "strata-launcher-net.py");
            File.WriteAllText(script, PythonScript, new UTF8Encoding(false));
            var psi = new ProcessStartInfo(venvPython)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(url);
            psi.ArgumentList.Add(dest);
            psi.ArgumentList.Add(done.ToString(System.Globalization.CultureInfo.InvariantCulture));
            psi.ArgumentList.Add(total.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var p = Process.Start(psi)!;
            // stderr 要**并发**抽：串行等它会和 stdout 互相把管道卡住（子进程写满 stderr 缓冲区就停在
            // 下一行 print 上，父进程又停在 ReadLine 上 → 更新流程永久挂住，_updating 再没人清）。
            var errTask = p.StandardError.ReadToEndAsync();
            var rest = new StringBuilder();
            long got = done, len = total;
            string? line;
            while ((line = p.StandardOutput.ReadLine()) is not null)
            {
                // Python 侧每 0.5 秒报一行 "PROGRESS <done> <total>"（total 未知时 0）
                if (line.StartsWith("PROGRESS ", StringComparison.Ordinal))
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 3 && long.TryParse(parts[1], out var d) && long.TryParse(parts[2], out var t))
                    {
                        got = d; len = t;
                        Report(onProgress, got, len);
                    }
                    if (cancel is not null && cancel())
                    {
                        // 用户取消：杀掉 Python 子进程，别把它当「网络失败」再报一遍；半截包留不留由 keepPartialOnCancel 定
                        try { p.Kill(true); } catch { /* 已经退了 */ }
                        cancelled = true;
                        break;
                    }
                    continue;
                }
                rest.Append(line).AppendLine();
            }
            var stdout = rest.ToString();
            string stderr;
            try { stderr = errTask.Wait(3000) ? errTask.Result : "（stderr 读取超时）"; }
            catch { stderr = ""; }
            p.WaitForExit();
            if (cancelled) throw new OperationCanceledException();
            done = got; total = len;
            if (p.ExitCode == 0 && File.Exists(dest) && (total <= 0 || done == total)) return true;
            error = stderr.Trim().Length > 0 ? stderr.Trim() : stdout.Trim();
            if (error.Length == 0) error = $"只拿到 {done}/{total} 字节（退出码 {p.ExitCode}）";
        }
        catch (OperationCanceledException) { cancelled = true; error = "已取消"; }
        catch (Exception ex) { error = ex.Message; }
        if (cancelled) throw new OperationCanceledException();
        // 异常中断时文件里已经落盘的那部分才是真实进度，下一轮按它续传，不能少也不能多
        if (File.Exists(dest)) done = new FileInfo(dest).Length;
        return false;
    }


    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* 半截文件删不掉也不影响结论 */ }
    }

    // ---------------- 下载后的校验（DEC-067）----------------
    // 以前只验到"下完了、非空、解压时 CRC 对得上"，也就是**下坏了过不了解压**，但**下完整了却不是那个包**
    // （URL 指错、门户页伪装 200、CDN 串包）没人管。GitHub 的 release 资产现在带 digest 与 size，
    // 所以二进制包这条路可以做真校验；源码 zipball 没有官方摘要，改由调用方验包内版本号（见 MainForm.Update）。
    // 不符就删掉半截包并说清"什么都没改"，别留一个下次会被当成"已经下好了"的文件。

    internal static string Sha256File(string path)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }

    // digest 字面有两种写法：GitHub 给的是 "sha256:<hex>"，也接受裸 hex；大小写不敏感。
    // 空 digest = 上游没给摘要（不是校验失败），返回 true 让调用方按"没这条校验"继续。
    // 前缀不是 sha256 的一律判不符：我们只算了 sha256，拿别的算法的字面来比是假通过（自检抓到过 fail-open）。
    internal static bool DigestMatches(string? digest, string actualHex)
    {
        var want = (digest ?? "").Trim();
        if (want.Length == 0) return true;
        int colon = want.IndexOf(':');
        if (colon >= 0)
        {
            if (!string.Equals(want[..colon].Trim(), "sha256", StringComparison.OrdinalIgnoreCase)) return false;
            want = want[(colon + 1)..];
        }
        return string.Equals(want.Trim(), actualHex.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// 校验下载物：expectSize>0 比字节数，expectSha256 非空比摘要。任一条不符即失败并删文件。
    /// error 里带上"探到的 / 实际算出的"两个值，日志里能直接判是包错了还是路径错了。
    internal static bool VerifyDownload(string path, long expectSize, string? expectSha256, out string error)
    {
        error = "";
        try
        {
            var actual = new FileInfo(path).Length;
            if (expectSize > 0 && actual != expectSize)
            {
                error = $"体积不符：探到 {expectSize} 字节，实际 {actual} 字节";
                TryDelete(path);
                return false;
            }
            if (!string.IsNullOrWhiteSpace(expectSha256))
            {
                var hex = Sha256File(path);
                if (!DigestMatches(expectSha256, hex))
                {
                    error = $"sha256 不符：探到 {expectSha256}，实际 {hex}";
                    TryDelete(path);
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex) { error = "校验读不到文件：" + ex.Message; return false; }
    }

    // 分块搬运并按 ~2% 或 200ms 一次报进度（回调可能来自后台线程，调用方自己 marshal）；返回累计已下字节数
    static long Pump(Stream src, Stream file, long start, long total, Action<long, long>? onProgress,
                     Func<bool>? cancel, ref bool cancelled)
    {
        var buf = new byte[1 << 16];
        long done = start;
        DateTime last = DateTime.MinValue;
        int n;
        while ((n = src.Read(buf, 0, buf.Length)) > 0)
        {
            if (cancel is not null && cancel()) { cancelled = true; throw new OperationCanceledException(); }
            file.Write(buf, 0, n);
            done += n;
            var now = DateTime.UtcNow;
            bool byPct = total > 0 && done * 100 / total != (done - n) * 100 / total;
            if (byPct || (now - last).TotalMilliseconds >= 200)
            {
                last = now;
                Report(onProgress, done, total);
            }
        }
        Report(onProgress, done, total);
        return done;
    }

    static void Report(Action<long, long>? onProgress, long done, long total)
    {
        if (onProgress is null) return;
        try { onProgress(done, total); } catch { /* 进度只是显示用的，不能把下载带崩 */ }
    }

    const string PythonScript = @"import sys, time, urllib.error, urllib.request
url, dest = sys.argv[1], sys.argv[2]
start = int(sys.argv[3]) if len(sys.argv) > 3 else 0
total = int(sys.argv[4]) if len(sys.argv) > 4 else 0
def open_range(pos):
    req = urllib.request.Request(url, headers={'User-Agent': 'MultiLauncher'})
    if pos > 0:
        req.add_header('Range', 'bytes=%d-' % pos)
    try:
        return urllib.request.urlopen(req, timeout=180), pos
    except urllib.error.HTTPError as e:
        # 缓存恰好已下齐（416）或服务端不接受 Range：退回整包从头下，绝不把完整缓存当半截续
        if e.code == 416 and pos > 0:
            return urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': 'MultiLauncher'}), timeout=180), 0
        raise
r, start = open_range(start)
with r:
    append = r.status == 206 and start > 0
    if not append:
        start = 0
    clen = int(r.headers.get('Content-Length') or 0)
    if clen > 0:
        total = start + clen
    done, last = start, 0.0
    try:
        with open(dest, 'ab' if append else 'wb') as f:
            while True:
                chunk = r.read(1 << 16)
                if not chunk:
                    break
                f.write(chunk)
                done += len(chunk)
                now = time.time()
                if now - last >= 0.5:
                    last = now
                    print('PROGRESS', done, total, flush=True)
    finally:
        print('PROGRESS', done, total, flush=True)
if total > 0 and done != total:
    sys.exit(2)
";
}
