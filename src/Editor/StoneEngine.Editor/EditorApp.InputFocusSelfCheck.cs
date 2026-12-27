using System;
using Microsoft.Xna.Framework;
using StoneEngine.Editor.UI;
using StoneEngine.ImGui;

namespace StoneEngine.Editor;

public sealed partial class EditorApp
{
    private int _inputFocusProbePhase;
    private int _inputFocusProbeMark;
    private Vector2 _inputFocusProbePoint;
    private bool _inputFocusProbeTyped;

    /// <summary>
    /// 取证（<c>STONE_ADDNODE_INPUT_PROBE=1</c>，需带 <c>--project</c>）：
    /// 打开「添加节点」对话框 → 用真实 ImGui 鼠标点击名称输入框 → 连续等待若干帧（含 Esc key-repeat 区间）
    /// 检查输入框仍保持 Active，并向 ImGui 注入字符验证文本确实进入缓冲区。
    /// 用于回归：系统 Esc 残留/长按时，ImGui InputText 内部响应重复 Esc 导致输入框“一点就失焦、无法输入”。
    /// </summary>
    private void StepAddNodeInputFocusProbe()
    {
        bool TwoDrawsSinceMark() => RenderedFrameCount >= _inputFocusProbeMark + 2;
        void Fail(string why)
        {
            ImGuiSystem.SelfCheckMouseOverride = null;
            ShowAddNodeDialog = false;
            _inputFocusProbePhase = 99;
            Console.WriteLine($"[InputFocusProbe] FAIL: {why}");
            Environment.ExitCode = 11;
        }

        switch (_inputFocusProbePhase)
        {
            case 0:
                if (Project == null || _frameCount < 25) return;
                PendingAddNodeParent = null;
                PendingAddNodeParentLabel = "Root";
                AddNodeNameBuffer = "TileMap";
                AddNodeTypeIndex = 0;
                var types = NodeTypes;
                for (int i = 0; i < types.Count; i++)
                {
                    if (types[i].FullName == "StoneEngine.Tilemap.TileMap") { AddNodeTypeIndex = i; break; }
                }
                ShowAddNodeDialog = true;
                _inputFocusProbePhase = 1;
                _inputFocusProbeMark = RenderedFrameCount;
                Console.WriteLine("[InputFocusProbe] opened 添加节点 dialog; waiting for the name input rect");
                break;
            case 1:
                if (!NodeCreateDialog.TryGetSelfCheckNameInputState(out System.Numerics.Vector2 inputCenter, out _))
                {
                    if (RenderedFrameCount > _inputFocusProbeMark + 60) Fail("名称输入框未绘制");
                    return;
                }
                _inputFocusProbePoint = new Vector2(inputCenter.X, inputCenter.Y);
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_inputFocusProbePoint, false);
                _inputFocusProbePhase = 2;
                _inputFocusProbeMark = RenderedFrameCount;
                Console.WriteLine($"[InputFocusProbe] hover name input center=({inputCenter.X:0},{inputCenter.Y:0})");
                break;
            case 2:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_inputFocusProbePoint, true);
                _inputFocusProbePhase = 3;
                _inputFocusProbeMark = RenderedFrameCount;
                Console.WriteLine("[InputFocusProbe] name input mouse down");
                break;
            case 3:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = HomeWizardAutoMouse(_inputFocusProbePoint, false);
                _inputFocusProbePhase = 4;
                _inputFocusProbeMark = RenderedFrameCount;
                Console.WriteLine("[InputFocusProbe] name input mouse up");
                break;
            case 4:
                if (!TwoDrawsSinceMark()) return;
                ImGuiSystem.SelfCheckMouseOverride = null;
                _inputFocusProbePhase = 5;
                _inputFocusProbeMark = RenderedFrameCount;
                NodeCreateDialog.TryGetSelfCheckNameInputState(out _, out bool activeNow);
                Console.WriteLine($"[InputFocusProbe] focus after click: active={activeNow} buffer='{AddNodeNameBuffer}'");
                break;
            case 5:
                // 等待 20 帧（活跃窗口约 0.3s；失焦窗口约 2s）：足够跨过 Esc 的 key-repeat 间隔。
                if (RenderedFrameCount < _inputFocusProbeMark + 20) return;
                NodeCreateDialog.TryGetSelfCheckNameInputState(out _, out bool activeAfterWait);
                Console.WriteLine($"[InputFocusProbe] focus after {RenderedFrameCount - _inputFocusProbeMark} draws: active={activeAfterWait} buffer='{AddNodeNameBuffer}'");
                if (!activeAfterWait)
                {
                    Fail("点击输入框后焦点丢失（active=false）——可能被重复 Esc 取消");
                    return;
                }
                if (!_inputFocusProbeTyped)
                {
                    ImGuiNET.ImGui.GetIO().AddInputCharacter('Z');
                    _inputFocusProbeTyped = true;
                }
                _inputFocusProbePhase = 6;
                _inputFocusProbeMark = RenderedFrameCount;
                break;
            case 6:
                if (!TwoDrawsSinceMark()) return;
                NodeCreateDialog.TryGetSelfCheckNameInputState(out _, out bool activeFinal);
                bool typed = AddNodeNameBuffer.EndsWith("Z", StringComparison.Ordinal);
                Console.WriteLine($"[InputFocusProbe] after char injection: active={activeFinal} buffer='{AddNodeNameBuffer}' typed={typed}");
                ShowAddNodeDialog = false;
                if (!activeFinal || !typed)
                {
                    Fail($"输入框未保持焦点或字符未写入（active={activeFinal} typed={typed} buffer='{AddNodeNameBuffer}'）");
                    return;
                }
                Console.WriteLine("[InputFocusProbe] PASS: name input stayed focused across Esc repeat window and accepted injected character");
                _inputFocusProbePhase = 20;
                break;
        }
    }
}
