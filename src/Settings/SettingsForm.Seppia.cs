namespace MultiLauncher;

// Seppia 节（第四模块，2026-12-22；外部引擎 F:\Seppia\bin\seppia.exe）。
// 2026-12-22 重排：参照另三节 —— 共用（内部端口 / 模型配置）→ 引擎（目录与路径 / 空闲停服）→ 维护（更新源 / 版本 / 回退 / 备份）。
// **参数格（公开端口 / 上下文 / 思考深度 / 采样 / 并发 / 视觉 / 附加参数）全在主界面**，这里不再重复（DEC-092 单一入口）。
internal sealed partial class SettingsForm : Form
{
    FlowLayoutPanel PageSeppia()
    {
        var page = NewPage();
        GroupTitle(page, "共用");
        ValueRow(page, "内部端口", "引擎实际绑定的端口。留空 = 公开端口 + 1，撞车会自动避让。",
            _s.SeppiaInternalPort, v => _s.SeppiaInternalPort = v);
        AboutRow(page, "模型配置", MainForm.SeppiaIniPathFor(MainForm.SeppiaTag(_s)), openText: "打开", onOpen: () => _main.RevealSeppiaIni());

        GroupTitle(page, "引擎");
        ValueRow(page, "目录", "Seppia 安装目录（含 bin\\seppia.exe）。",
            _s.SeppiaDir, v => _s.SeppiaDir = v, pb: PathBtn.PickFolder);
        ValueRow(page, "模型文件", "当前档主 GGUF（拆分分片填 00001-of-0000N 那一片；每档各有自己的家底 ini）。",
            _s.SeppiaModelPath, v => _s.SeppiaModelPath = v, pb: PathBtn.PickFileAny);
        ValueRow(page, "草稿模型目录", "DFlash2 草稿模型目录（含 model.safetensors）。",
            _s.SeppiaDrafterPath, v => _s.SeppiaDrafterPath = v, pb: PathBtn.PickFolder);
        ValueRow(page, "视觉文件", "mmproj 视觉文件；关掉「视觉」时不检查它。",
            _s.SeppiaVisionPath, v => _s.SeppiaVisionPath = v, pb: PathBtn.PickFileAny);
        ValueRow(page, "空闲停服(分钟)", "多久没有请求就停服还显存。",
            _s.SeppiaIdleWin, v => _s.SeppiaIdleWin = v);

        GroupTitle(page, "维护");
        ValueRow(page, "更新源", "GitHub 仓库地址（Release 里挂 Windows 包）。",
            _s.SeppiaUpdateUrl, v => _s.SeppiaUpdateUrl = v);
        _lblSeppiaVer = AboutRow(page, "版本", _main.SeppiaVersionForSettings(),
            openText: "更新…", onOpen: () => _main.OpenUpdateWindow(MainForm.SeppiaKey, this));
        ButtonRow(page, "引擎回退", "换 bin 前会自动存一份备份，这里挑一份退回去。",
            "恢复…", () => _main.RestoreSeppiaExeFromBackup());
        ButtonRow(page, "改动前自动备份", "每次写配置前自动存一份备份。",
            "恢复…", () => _main.RestoreSeppiaIniFromBackup());
        return page;
    }
}
