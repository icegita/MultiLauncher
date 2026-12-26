namespace MultiLauncher;

// 引擎版本来源与升级通道（DEC-246）：左栏「版本」读在用组件引擎；「引擎更新」走 strata.py update 签名 feed。
// 全部在 data\tmp 下的临时夹具里验，不碰真实组件目录、不起任何进程、不联网。
internal static partial class SelfTest
{
    internal static void EngineVersionSourceChecks()
    {
        var tmp = MainForm.Scratch("selftest-enginever-" + Guid.NewGuid().ToString("N")[..8]);
        string Wr(string rel, string content)
        {
            var p = Path.Combine(tmp, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content);
            return p;
        }

        // --- 版本号解析（纯函数） ---
        Check("引擎版本：strata.exe --version 输出取首条 strata 行的版本号",
            MainForm.ParseEngineVersionOutput("strata 0.1.81\r\n") == "0.1.81"
            && MainForm.ParseEngineVersionOutput("noise\nstrata 0.1.83\n") == "0.1.83");
        Check("引擎版本：空 / 杂讯 / 非版本号 → 空串",
            MainForm.ParseEngineVersionOutput("") == ""
            && MainForm.ParseEngineVersionOutput("hello world") == ""
            && MainForm.ParseEngineVersionOutput("strata ???") == "");
        Check("引擎版本：组件文件夹名前导版本号（0.1.81-windows-x86_64-cuda-cuda13 → 0.1.81）",
            MainForm.ParseEngineFolderVersion("0.1.81-windows-x86_64-cuda-cuda13") == "0.1.81"
            && MainForm.ParseEngineFolderVersion("0.1.100-windows-x86_64-cuda-cuda13") == "0.1.100"
            && MainForm.ParseEngineFolderVersion("not-a-version") == "");
        Check("引擎版本：像版本号的判据（自检全局那条用）",
            MainForm.LooksLikeEngineVersion("0.1.81")
            && !MainForm.LooksLikeEngineVersion("")
            && !MainForm.LooksLikeEngineVersion("abc"));

        // --- 在用引擎目录定位（pin 优先 / 取最大版本 / 主引擎兜底 / 空） ---
        var comp = Path.Combine(tmp, "components");
        Wr(@"components\shapes\q4_lite\engine\0.1.79-windows-x86_64-cuda-cuda13\BUILD.json", "{\"version\":\"0.1.79\"}");
        Wr(@"components\shapes\q4_lite\engine\0.1.81-windows-x86_64-cuda-cuda13\BUILD.json", "{\"version\":\"0.1.81\"}");
        Wr(@"components\shapes\q4_lite\engine\0.1.100-windows-x86_64-cuda-cuda13\BUILD.json", "{\"version\":\"0.1.100\"}");
        Wr(@"components\shapes\q4_lite\engine\garbage\BUILD.json", "{}");
        var maxShape = MainForm.FindInUseEngineDir(comp);
        Check("在用引擎：无 pin 取 shapes 下版本号最大的（按数值比，0.1.100 > 0.1.81）",
            Path.GetFileName(maxShape) == "0.1.100-windows-x86_64-cuda-cuda13", maxShape);

        Wr(@"components\.updates\state.json", "{\"engine\":{\"pinned\":\"0.1.79-windows-x86_64-cuda-cuda13\"}}");
        var pinned = MainForm.FindInUseEngineDir(comp);
        Check("在用引擎：engine.pinned 优先于更新版本（手动回退选中谁就用谁）",
            Path.GetFileName(pinned) == "0.1.79-windows-x86_64-cuda-cuda13", pinned);

        Wr(@"components\.updates\state.json", "{\"engine\":{\"pinned\":\"no-such-folder\"}}");
        Check("在用引擎：pin 指不到已装文件夹 → 回落到最大版本",
            Path.GetFileName(MainForm.FindInUseEngineDir(comp)) == "0.1.100-windows-x86_64-cuda-cuda13");
        Wr(@"components\.updates\state.json", "{\"engine\":{\"pinned\":\"../evil\"}}");
        Check("在用引擎：pin 带路径分隔符 → 不认",
            Path.GetFileName(MainForm.FindInUseEngineDir(comp)) == "0.1.100-windows-x86_64-cuda-cuda13",
            MainForm.ReadPinnedEngineFolder(comp));

        var compMain = Path.Combine(tmp, "components-main");
        Wr(@"components-main\engine\0.1.70-windows-x86_64-cuda-cuda13\BUILD.json", "{\"version\":\"0.1.70\"}");
        Wr(@"components-main\engine\0.1.72-windows-x86_64-cuda-cuda13\BUILD.json", "{\"version\":\"0.1.72\"}");
        Check("在用引擎：没有 shape 引擎时回落 components\\engine 下最大版本",
            Path.GetFileName(MainForm.FindInUseEngineDir(compMain)) == "0.1.72-windows-x86_64-cuda-cuda13",
            MainForm.FindInUseEngineDir(compMain));
        Check("在用引擎：组件目录为空 / 不存在 → 空串",
            MainForm.FindInUseEngineDir(Path.Combine(tmp, "empty-comp")) == ""
            && MainForm.FindInUseEngineDir(Path.Combine(tmp, "no-such-comp")) == "");

        // --- ReadEngineVersion：在用组件优先，读不到回旧布局 engine\BUILD.json ---
        var oldRoot = Path.Combine(tmp, "strata-root");
        Wr(@"strata-root\engine\BUILD.json", "{\"version\":\"0.1.72\"}");
        Check("引擎版本：没有组件目录 → 回退旧布局 engine\\BUILD.json",
            MainForm.ReadEngineVersionFrom(oldRoot, Path.Combine(tmp, "no-such-comp")) == "0.1.72");
        Wr(@"components\.updates\state.json", "{\"engine\":{}}");
        Check("引擎版本：有在用组件 → 取组件那份（selftest 里 exe 探测关闭，走文件夹 BUILD.json）",
            MainForm.ReadEngineVersionFrom(oldRoot, comp) == "0.1.100",
            MainForm.ReadEngineVersionFrom(oldRoot, comp));
        var compNoBuild = Path.Combine(tmp, "components-nobuild");
        Wr(@"components-nobuild\shapes\q4_lite\engine\0.1.81-windows-x86_64-cuda-cuda13\engine-component.json", "{}");
        Check("引擎版本：在用文件夹里 exe 与 BUILD.json 都读不到 → 回旧布局那份保底",
            MainForm.ReadEngineVersionFrom(oldRoot, compNoBuild) == "0.1.72");

        // --- --check --output json 解析 ---
        const string checkJson = "{\"schema_version\":1,\"ok\":true,"
            + "\"engine\":{\"installed\":null,\"offered\":{\"version\":\"0.1.83\"},\"status\":\"not-used\"},"
            + "\"shape_engines\":[{\"shape\":\"q4_lite\",\"installed\":\"0.1.81\",\"offered\":\"0.1.83\",\"status\":\"available\"}],"
            + "\"control\":{\"installed\":\"0.1.82\",\"offered\":\"0.1.83\",\"status\":\"available\"}}";
        var snap = MainForm.ParseEngineCheckJson(checkJson);
        Check("检查 JSON：shape 引擎 installed/offered/available 与 Control 落后都读出",
            snap is not null && snap.Shape == "q4_lite" && snap.Installed == "0.1.81" && snap.Offered == "0.1.83"
            && snap.EngineUpdateAvailable && snap.ControlInstalled == "0.1.82" && snap.ControlUpdateAvailable,
            snap is null ? "null" : $"{snap.Shape} {snap.Installed}->{snap.Offered} avail={snap.EngineUpdateAvailable} ctl={snap.ControlInstalled}/{snap.ControlUpdateAvailable}");
        var snapCur = MainForm.ParseEngineCheckJson(
            "{\"ok\":true,\"shape_engines\":[{\"shape\":\"q4_lite\",\"installed\":\"0.1.83\",\"offered\":\"0.1.83\",\"status\":\"current\"}],"
            + "\"control\":{\"installed\":\"0.1.83\",\"offered\":\"0.1.83\",\"status\":\"current\"}}");
        Check("检查 JSON：全 current → 无可用更新、Control 不用先升",
            snapCur is not null && !snapCur.EngineUpdateAvailable && !snapCur.ControlUpdateAvailable);
        var snapMain = MainForm.ParseEngineCheckJson(
            "{\"ok\":true,\"engine\":{\"installed\":{\"version\":\"0.1.80\"},\"offered\":{\"version\":\"0.1.83\"},\"status\":\"available\"},"
            + "\"shape_engines\":[],\"control\":{\"installed\":\"0.1.83\",\"offered\":\"0.1.83\",\"status\":\"current\"}}");
        Check("检查 JSON：没有 shape 引擎时读 Strata 主引擎（installed/offered 为带 version 的对象）",
            snapMain is not null && snapMain.Shape == "" && snapMain.Installed == "0.1.80" && snapMain.Offered == "0.1.83" && snapMain.EngineUpdateAvailable);
        Check("检查 JSON：不是 JSON / 顶层 ok:false（网络或签名失败）→ null",
            MainForm.ParseEngineCheckJson("Traceback (most recent call last)...") is null
            && MainForm.ParseEngineCheckJson("{\"ok\":false,\"error\":{\"code\":6,\"message\":\"github timeout\"}}") is null);

        // --- update --output json 解析 ---
        var updOk = MainForm.ParseEngineUpdateJson(
            "{\"schema_version\":1,\"ok\":true,\"exit_code\":0,\"results\":["
            + "{\"component\":\"strata-q4-lite\",\"shape\":\"q4_lite\",\"status\":\"updated\",\"installed_before\":\"0.1.81\",\"installed_after\":\"0.1.83\"},"
            + "{\"component\":\"control\",\"status\":\"current\",\"installed_before\":\"0.1.83\"}]}", "q4_lite");
        Check("更新结果 JSON：shape 引擎 updated → Ok 且 after = installed_after",
            updOk.Ok && updOk.ExitCode == 0 && updOk.After == "0.1.83" && updOk.Error == "", updOk.ToString());
        var updCur = MainForm.ParseEngineUpdateJson(
            "{\"ok\":true,\"exit_code\":0,\"results\":[{\"component\":\"strata-q4-lite\",\"shape\":\"q4_lite\",\"status\":\"current\",\"installed_before\":\"0.1.83\"}]}", "q4_lite");
        Check("更新结果 JSON：current 行没有 installed_after → after 取 installed_before",
            updCur.Ok && updCur.After == "0.1.83");
        var updFail = MainForm.ParseEngineUpdateJson(
            "{\"ok\":false,\"exit_code\":6,\"results\":[{\"component\":\"strata-q4-lite\",\"shape\":\"q4_lite\",\"status\":\"failed\",\"installed_before\":\"0.1.81\",\"error\":\"download broke\"}]}", "q4_lite");
        Check("更新结果 JSON：failed 行 → Ok=false、带退出码、错误原文与回退后的版本",
            !updFail.Ok && updFail.ExitCode == 6 && updFail.After == "0.1.81" && updFail.Error.Contains("download broke"), updFail.ToString());
        var updMain = MainForm.ParseEngineUpdateJson(
            "{\"ok\":true,\"exit_code\":0,\"results\":[{\"component\":\"engine\",\"status\":\"updated\",\"installed_before\":{\"version\":\"0.1.80\"},\"installed_after\":{\"version\":\"0.1.83\"}}]}", "");
        Check("更新结果 JSON：主引擎行（对象版本）→ after = installed_after.version",
            updMain.Ok && updMain.After == "0.1.83");
        var updErr = MainForm.ParseEngineUpdateJson(
            "{\"ok\":false,\"error\":{\"code\":5,\"message\":\"feed signature refused\"}}", "q4_lite");
        Check("更新结果 JSON：顶层 error 事件（feed / 网络失败）→ 带错误原文",
            !updErr.Ok && updErr.ExitCode < 0 && updErr.Error.Contains("feed signature refused"), updErr.ToString());

        // --- 收尾文案新增两态（超时 / 没升到 offered） ---
        Check("DEC-246 引擎更新收尾话补两态：超时明说超时、命令成功但版本没到新版说没完成",
            MainForm.EngineUpdateResultText("0.1.81", "0.1.81", MainForm.EngineUpdateTimeoutCode).Contains("超时")
            && MainForm.EngineUpdateResultText("0.1.81", "0.1.81", MainForm.EngineUpdateIncompleteCode).Contains("没有完成"),
            MainForm.EngineUpdateResultText("0.1.81", "0.1.81", MainForm.EngineUpdateTimeoutCode));

        // --- 子进程 no-reuse 补丁（规避 GitHub release-assets CDN 的 keep-alive 301→404） ---
        // 只写 Scratch 窝，不碰运行期 data\tmp\strata-netpatch\；注入点用源码扫描验，拆 needle 防自命中。
        var patchDir = MainForm.Scratch("selftest-netpatch");
        Directory.CreateDirectory(patchDir);
        var patchFile = Path.Combine(patchDir, "sitecustomize.py");
        File.WriteAllText(patchFile, MainForm.NoReuseSitecustomize, new System.Text.UTF8Encoding(false));
        var patch = File.ReadAllText(patchFile);
        Check("引擎更新补丁：写出 sitecustomize.py，给 urllib.Request 默认加 Connection: close 并链式加载用户钩子",
            patch == MainForm.NoReuseSitecustomize
            && patch.Contains("Connection'] = 'close'") && patch.Contains("urllib.request.Request.__init__")
            && patch.Contains("STRATA_ORIG_SITECUSTOMIZE_DIR"),
            patchDir);
        var injectHits = CodeHits("psi.Environment[\"PYTHON" + "PATH\"] = patchDir");
        var callHits = CodeHits("var patchDir = EnsureNoReusePatch" + "Dir();");
        Check("引擎更新补丁：PYTHONPATH 注入点与补丁调用真在 RunStrataUpdateJson 里（源码扫描）",
            injectHits is -1 or 1 && callHits is -1 or 1,
            $"注入={injectHits}｜调用={callHits}");
        Wr("sitecustomize.py", "# user site hook\n");
        Check("引擎更新补丁：用户 PYTHONPATH 里若有 sitecustomize.py，先记下其目录供子进程链式加载（不遮蔽）",
            MainForm.UserSitecustomizeDirOf("") == ""
            && MainForm.UserSitecustomizeDirOf(tmp + Path.PathSeparator + Path.Combine(tmp, "nope")) == tmp,
            tmp);
    }
}
