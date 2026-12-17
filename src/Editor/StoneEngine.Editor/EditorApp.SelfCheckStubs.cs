#if !STONE_EDITOR_SELFCHECK
using System;

namespace StoneEngine.Editor;

/// <summary>
/// 产品编辑器（无自检）薄桩：自检代码已迁至独立工程 <c>StoneEngine.Editor.SelfCheck</c>（整套编辑器源码 + 自检分部另编一个 Exe）。
/// 产品代码中少量自检入口仍可编译；真正调用时打印"未包含自检"并以退出码 2 结束，避免静默假通过。
/// <para>本工程永远不定义 <c>STONE_EDITOR_SELFCHECK</c>，故本文件始终参与产品编译（约 46 行薄桩）；
/// 自检工程排除本文件并定义该常量。</para>
/// </summary>
public sealed partial class EditorApp : EngineGame
{
    // 自检分部中的"已执行"标记（产品帧循环用；无自检构建恒 false）
    private bool _tabsSelfCheckRan;
    private bool _levelSlotSelfCheckRan;
    private bool _stampSelfCheckRan;
    private bool _disabledSelfCheckRan;
    private bool _nodeRefSelfCheckRan;
    private bool _tplSelfCheckRan;

    /// <summary>报告当前构建未包含自检并以失败码退出（避免 --selfcheck 假通过）。</summary>
    private void ReportSelfCheckUnavailable(string api)
    {
        Console.WriteLine(
            $"[SelfCheck] 此构建未包含自检代码（{api}）：产品编辑器默认不含约 13.6k 行自检代码。" +
            "请运行 tools/StoneEngine.SelfCheck（自动构建并执行），或构建独立工程 " +
            "src/Editor/StoneEngine.Editor.SelfCheck/（产物 bin/<Config>/net8.0-windows/StoneEngine.Editor.exe）。");
        Environment.ExitCode = 2;
        try { Exit(); } catch { }
    }

    private void RunSelfCheck() => ReportSelfCheckUnavailable(nameof(RunSelfCheck));
    private void SelfCheckRuntimeExit() { }
    private void StartTrackEditorSmoke() { }
    public void RunTabsSelfCheck(bool keepStateForShot = false) => ReportSelfCheckUnavailable(nameof(RunTabsSelfCheck));
    public void RunLevelSlotSelfCheck(bool keepStateForShot = false) => ReportSelfCheckUnavailable(nameof(RunLevelSlotSelfCheck));
    public void RunSceneStampSelfCheck() => ReportSelfCheckUnavailable(nameof(RunSceneStampSelfCheck));
    public void RunDisabledSubSceneSelfCheck(bool keepStateForShot = false) => ReportSelfCheckUnavailable(nameof(RunDisabledSubSceneSelfCheck));
    public void RunNodeReferenceSelfCheck() => ReportSelfCheckUnavailable(nameof(RunNodeReferenceSelfCheck));
    public void RunTemplateSelfCheck(bool keepStateForShot = false) => ReportSelfCheckUnavailable(nameof(RunTemplateSelfCheck));

    // 截图/冒烟开关专用（自检类取证能力；无自检构建为空操作）
    private void SaveViewportShot(string path) { }
    private void SaveGuiOverlayShot() { }
}
#endif
