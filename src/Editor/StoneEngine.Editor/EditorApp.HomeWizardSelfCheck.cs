using System;
using System.IO;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Editor.UI;
using StoneEngine.ImGui;
using XnaButtonState = Microsoft.Xna.Framework.Input.ButtonState;

namespace StoneEngine.Editor;

public sealed partial class EditorApp
{
    private int _homeWizardAutoPhase;
    private int _homeWizardAutoMark;
    private Vector2 _homeWizardAutoPoint;
    private string _homeWizardAutoRoot = string.Empty;
    private bool _homeWizardAutoCreated;
    private bool _homeWizardAutoLogged;
    private bool _homeWizardAutoHeldEscape;

    private static MouseState HomeWizardAutoMouse(Vector2 point, bool down)
        => new MouseState((int)MathF.Round(point.X), (int)MathF.Round(point.Y), 0,
            down ? XnaButtonState.Pressed : XnaButtonState.Released,
            XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released, XnaButtonState.Released);

    /// <summary>
    /// 取证（<c>STONE_HOME_WIZARD_AUTOCLICK=1</c>，无工程启动）：
    /// 走真实 ImGui 按钮点击链路 Home「新建项目」→ 向导 Info → 下一步 → Modules → 下一步 → Confirm →「创建项目」。
    /// 名称/路径由测试直接写入草稿（等价于已填好），主按钮仍用 <see cref="ImGuiSystem.SelfCheckMouseOverride"/>
    /// 喂悬停/按下/松开，复现用户从主页创建项目的完整路径，并记录每一步的向导状态/错误。
    /// </summary>
    private void StepHomeWizardAutoClick()
    {
        bool TwoDrawsSinceMark() => RenderedFrameCount >= _homeWizardAutoMark + 2;
        string StepLabel() => _ui?.NewProjectWizardOpen == true
            ? $"step={_ui.NewProjectWizardStep} canNext={_ui.NewProjectWizardNextEnabled} canCreate={_ui.NewProjectWizardCreateEnabled} err='{_ui.WizardDialog.Draft.Error}'"
            : $"wizardOpen={_ui?.NewProjectWizardOpen} home={ShowHomePage} project={Project?.Name ?? "-"}";

        void Fail(string why)
        {
            ImGuiSystem.SelfCheckMouseOverride = null;
            _homeWizardAutoPhase = 99;
            Console.WriteLine($"[HomeWizardAuto] FAIL: {why} | {StepLabel()}");
            CleanupHomeWizardAuto();
            Environment.ExitCode = 9;
        }

        switch (_homeWizardAutoPhase)
        {
            case 0:
                if (!ShowHomePage || !HomePanel.TryGetSelfCheckNewProjectButtonCenter(out System.Numerics.Vector2 homeBtn))
                    return;
                if (Environment.GetEnvironmentVariable("STONE_HOME_WIZARD_HOLD_ESCAPE") == "1")
                {
                    // 回归模拟：在打开向导之前就按住 Esc（系统残留/长按），默认 repeat=true 的 IsKeyPressed 会在
                    // 几百毫秒后重复触发取消；修复后（repeat=false）整个向导/创建流程不受影响。
                    ImGuiNET.ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape, true);
                    _homeWizardAutoHeldEscape = true;
                    Console.WriteLine("[HomeWizardAuto] deterministic Escape hold injected before opening wizard");
                }
                _homeWizardAutoPoint = new Vector2(homeBtn.X, homeBtn.Y);
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, false);
                _homeWizardAutoPhase = 1;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine($"[HomeWizardAuto] hover Home 新建项目 center=({homeBtn.X:0},{homeBtn.Y:0})");
                break;
            case 1:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, true);
                _homeWizardAutoPhase = 2;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine("[HomeWizardAuto] Home button mouse down");
                break;
            case 2:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, false);
                _homeWizardAutoPhase = 3;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine("[HomeWizardAuto] Home button mouse up");
                break;
            case 3:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = null;
                _homeWizardAutoPhase = 4;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine($"[HomeWizardAuto] after Home click: {StepLabel()}");
                break;
            case 4:
                if (!_ui!.NewProjectWizardOpen)
                {
                    if (RenderedFrameCount > _homeWizardAutoMark + 60) Fail("Home 新建项目点击后向导未打开");
                    return;
                }
                if (!NewProjectWizardDialog.TryGetSelfCheckPrimaryButtonCenter(out System.Numerics.Vector2 primaryInfo))
                    return;
                if (string.IsNullOrEmpty(_homeWizardAutoRoot))
                    _homeWizardAutoRoot = Path.Combine(Path.GetTempPath(), "StoneHomeWizardAuto_" + Guid.NewGuid().ToString("N")[..8]);
                _ui.WizardDialog.Draft.Name = "HomeWizardAutoGame";
                _ui.WizardDialog.Draft.RootPath = _homeWizardAutoRoot;
                _ui.WizardDialog.Draft.ClearMessages();
                _homeWizardAutoPoint = new Vector2(primaryInfo.X, primaryInfo.Y);
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, false);
                _homeWizardAutoPhase = 5;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine($"[HomeWizardAuto] wizard open; fill name/path root={_homeWizardAutoRoot}; hover 下一步 center=({primaryInfo.X:0},{primaryInfo.Y:0})");
                break;
            case 5:
                if (!TwoDrawsSinceMark()) return;
                if (_ui.NewProjectWizardStep != 0 || !_ui.NewProjectWizardNextEnabled)
                {
                    Fail("Info 步的下一步按钮不可用（名称/路径校验未通过？）");
                    return;
                }
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, true);
                _homeWizardAutoPhase = 6;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine("[HomeWizardAuto] Info 下一步 mouse down");
                break;
            case 6:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, false);
                _homeWizardAutoPhase = 7;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine("[HomeWizardAuto] Info 下一步 mouse up");
                break;
            case 7:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = null;
                _homeWizardAutoPhase = 8;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine($"[HomeWizardAuto] after Info next: {StepLabel()}");
                break;
            case 8:
                if (_ui.NewProjectWizardStep != 1 || !NewProjectWizardDialog.TryGetSelfCheckPrimaryButtonCenter(out System.Numerics.Vector2 primaryModules))
                {
                    if (RenderedFrameCount > _homeWizardAutoMark + 60) Fail("Info 下一步后未进入 Modules 步");
                    return;
                }
                _homeWizardAutoPoint = new Vector2(primaryModules.X, primaryModules.Y);
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, false);
                _homeWizardAutoPhase = 9;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine($"[HomeWizardAuto] Modules step; hover 下一步 center=({primaryModules.X:0},{primaryModules.Y:0}) {StepLabel()}");
                break;
            case 9:
                if (!TwoDrawsSinceMark()) return;
                if (!_ui.NewProjectWizardNextEnabled) { Fail("Modules 步的下一步按钮不可用"); return; }
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, true);
                _homeWizardAutoPhase = 10;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine("[HomeWizardAuto] Modules 下一步 mouse down");
                break;
            case 10:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, false);
                _homeWizardAutoPhase = 11;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine("[HomeWizardAuto] Modules 下一步 mouse up");
                break;
            case 11:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = null;
                _homeWizardAutoPhase = 12;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine($"[HomeWizardAuto] after Modules next: {StepLabel()}");
                break;
            case 12:
                if (_ui.NewProjectWizardStep != 2 || !_ui.NewProjectWizardCreateEnabled
                    || !NewProjectWizardDialog.TryGetSelfCheckPrimaryButtonCenter(out System.Numerics.Vector2 primaryConfirm))
                {
                    if (RenderedFrameCount > _homeWizardAutoMark + 60) Fail("Modules 下一步后未进入 Confirm 步或创建按钮不可用");
                    return;
                }
                _homeWizardAutoPoint = new Vector2(primaryConfirm.X, primaryConfirm.Y);
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, false);
                _homeWizardAutoPhase = 13;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine($"[HomeWizardAuto] Confirm step; hover 创建项目 center=({primaryConfirm.X:0},{primaryConfirm.Y:0}) {StepLabel()}");
                break;
            case 13:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, true);
                _homeWizardAutoPhase = 14;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine("[HomeWizardAuto] 创建项目 mouse down");
                break;
            case 14:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_homeWizardAutoPoint, false);
                _homeWizardAutoPhase = 15;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine("[HomeWizardAuto] 创建项目 mouse up");
                break;
            case 15:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = null;
                _homeWizardAutoPhase = 16;
                _homeWizardAutoMark = RenderedFrameCount;
                Console.WriteLine($"[HomeWizardAuto] after 创建项目: {StepLabel()}");
                break;
            case 16:
                if (!TwoDrawsSinceMark()) return;
                bool created = Project != null && Project.Name == "HomeWizardAutoGame"
                    && !string.IsNullOrEmpty(_homeWizardAutoRoot)
                    && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Project.RootPath)),
                        Path.TrimEndingDirectorySeparator(Path.GetFullPath(_homeWizardAutoRoot)), StringComparison.OrdinalIgnoreCase);
                bool ok = created && !ShowHomePage && !_ui.NewProjectWizardOpen;
                if (!ok)
                {
                    Fail($"创建项目后未进入编辑器（created={created} showHome={ShowHomePage} wizardOpen={_ui.NewProjectWizardOpen}）");
                    return;
                }
                _homeWizardAutoCreated = true;
                Console.WriteLine($"[HomeWizardAuto] PASS: created Project={Project!.Name} root={Project.RootPath} ShowHome={ShowHomePage} wizardOpen={_ui.NewProjectWizardOpen} files={Directory.GetFiles(_homeWizardAutoRoot, "*", SearchOption.AllDirectories).Length}");
                CleanupHomeWizardAuto();
                _homeWizardAutoPhase = 20;
                break;
            case 20:
                // 清理后多留几帧，确认仍稳定停留在编辑器（不回到主页）。
                if (!_homeWizardAutoLogged && TwoDrawsSinceMark())
                {
                    _homeWizardAutoLogged = true;
                    bool stable = Project != null && !ShowHomePage && !_ui.NewProjectWizardOpen;
                    Console.WriteLine($"[HomeWizardAuto] stable after cleanup: {(stable ? "PASS" : "FAIL")} home={ShowHomePage} project={Project?.Name ?? "-"} wizardOpen={_ui.NewProjectWizardOpen}");
                    if (!stable) { Environment.ExitCode = 9; }
                }
                break;
        }
    }

    private void CleanupHomeWizardAuto()
    {
        ImGuiSystem.SelfCheckMouseOverride = null;
        if (_homeWizardAutoHeldEscape)
        {
            ImGuiNET.ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape, false);
            _homeWizardAutoHeldEscape = false;
        }
        if (string.IsNullOrEmpty(_homeWizardAutoRoot)) return;
        try { RemoveRecentProject(Path.Combine(_homeWizardAutoRoot, "HomeWizardAutoGame.smgproj")); } catch { }
        try { if (Directory.Exists(_homeWizardAutoRoot)) Directory.Delete(_homeWizardAutoRoot, true); } catch { }
    }
}
