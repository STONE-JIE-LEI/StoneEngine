using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ImGuiNET;
using StoneEngine.AI;
using StoneEngine.Core;
using StoneEngine.Editor.UI;
using StoneEngine.Editor.UI.Graph;
using NumVec2 = System.Numerics.Vector2;
using NumVec4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.AI
{
    // 别名必须放 namespace 声明内：外层 StoneEngine.ImGui 命名空间会遮蔽 ImGuiNET.ImGui 类型。
    using ImGui = ImGuiNET.ImGui;

    /// <summary>
    /// AI 工作台：状态机页（T18 第三轮重排）—— <b>上：嵌入的节点图（行为编辑）；下：精简状态/测试区</b>。
    /// 图编辑复用通用节点图模块（<see cref="GraphEditorPanel.DrawEmbedded"/> + <see cref="AIStateMachineGraphHost"/>），
    /// 直接嵌在「状态机」页签内，不再是独立浮窗；布局读写 <see cref="AIStateMachine.Layout"/>，保存回 <c>.aifsm</c>。
    /// <para>
    /// 数据流：图是编辑态权威来源。图内容签名（不含 X/Y 布局）变化时 <c>SyncToMachine</c> 同步回模型并重建测试预览；
    /// 只拖动节点（布局）不重建预览、保存时写回 Layout。若图干净而直接改了 <c>CurrentStateMachine</c>（脚本/自检），
    /// 保存直接写模型并据模型刷新图（不丢直接改动）。
    /// </para>
    /// </summary>
    public sealed partial class AIWorkbenchPanel
    {
        // ==================== 图编辑状态（嵌入 FSM 页签，非独立窗口） ====================

        /// <summary>图编辑器宿主（无状态，可复用）。</summary>
        private AIStateMachineGraphHost? _fsmGraphHost;
        /// <summary>当前状态机图文档（图编辑权威文档；打开/新建/保存后刷新）。</summary>
        private GraphDocument? _fsmGraph;
        /// <summary>当前嵌入图面板（<see cref="GraphEditorPanel.DrawEmbedded"/> 画在 FSM 页上部；不创建独立窗口）。</summary>
        private GraphEditorPanel? _fsmGraphPanel;
        /// <summary>图是否有未保存改动（切页/重建面板后仍保留；保存/加载/新建后清零）。</summary>
        private bool _fsmGraphDirty;
        /// <summary>是否展开嵌入图（默认 true；<see cref="CloseStateMachineGraph"/> 可收起为「展开节点图」按钮；切回 FSM 页自动恢复）。</summary>
        private bool _fsmGraphWanted = true;
        /// <summary>上次「图 → 模型」同步时的图内容签名（节点 Id/Kind/Title/Payload + 连线 + 参数表；不含 X/Y）。</summary>
        private string _fsmGraphSignature = string.Empty;
        /// <summary>最近一次「图 → 模型」同步的告警（如悬空连线跳过、状态重名跳过）。</summary>
        private List<string> _fsmSyncWarnings = new();
        /// <summary>嵌入图真实绘制（已完成适配）的帧数（自检诊断；仅 FSM 页绘制时递增）。</summary>
        private int _fsmGraphDrawnFrames;
        /// <summary>嵌图区域屏幕几何（x/y/w/h；FSM 页真实绘制时记录）。</summary>
        private (float X, float Y, float Width, float Height)? _fsmGraphRegion;
        /// <summary>精简状态区屏幕几何（x/y/w/h；FSM 页真实绘制时记录）。</summary>
        private (float X, float Y, float Width, float Height)? _fsmStatusRegion;
        /// <summary>精简状态区本帧是否已真实绘制（自检诊断）。</summary>
        private bool _fsmCompactStatusDrawn;
        /// <summary>本次进入状态机页是否已做过「浮动窄窗自动加宽」（一次性；切走/重开重置；docked 不处理）。</summary>
        private bool _fsmAutoWidenChecked;

        // ==================== 图生命周期 ====================

        /// <summary>确保图宿主实例存在。</summary>
        private void EnsureStateMachineGraphHost()
        {
            _fsmGraphHost ??= new AIStateMachineGraphHost();
        }

        /// <summary>按当前模型重建图文档（打开/新建/直接改模型保存后调用）：关闭旧嵌入面板，下次 FSM 页绘制按新文档重建面板。</summary>
        private void RebuildStateMachineGraphFromMachine()
        {
            EnsureStateMachineGraphHost();
            CloseStateMachineGraphPanel();
            _fsmGraphDirty = false;
            _fsmGraphSignature = string.Empty;
            _fsmSyncWarnings = new List<string>();
            if (_machine == null)
            {
                _fsmGraph = null;
                return;
            }
            var document = new GraphDocument();
            AIStateMachineGraphHost.SyncFromMachine(_machine, document);
            _fsmGraph = document;
            _fsmGraphSignature = ComputeGraphSignature(document);
        }

        /// <summary>清理嵌入图面板（不丢弃图文档与未保存标记；工作台关闭/切换资产时用）。</summary>
        private void CloseStateMachineGraphPanel()
        {
            _fsmGraphPanel?.RequestClose();
            _fsmGraphPanel = null;
            _fsmGraphDrawnFrames = 0;
            _fsmGraphRegion = null;
            _fsmStatusRegion = null;
            _fsmCompactStatusDrawn = false;
        }

        /// <summary>创建嵌入图面板（纯托管对象，不依赖 ImGui 帧；由 FSM 页在帧内调用 <c>DrawEmbedded</c> 绘制）。</summary>
        private void EnsureStateMachineGraphPanel()
        {
            if (_fsmGraph == null || _machine == null) return;
            EnsureStateMachineGraphHost();
            if (_fsmGraphPanel is { IsOpen: true }) return;
            var panel = new GraphEditorPanel(_app, _fsmGraphHost!, _fsmGraph, _fsmUri ?? string.Empty,
                saveRequested: () => { SaveStateMachine(); });
            if (_fsmGraphDirty) panel.MarkDirty();
            _fsmGraphPanel = panel;
            _fsmGraphDrawnFrames = 0;
            _fsmGraphRegion = null;
        }

        /// <summary>
        /// 展开（或重新创建）状态机页内嵌的节点图（默认打开；<see cref="CloseStateMachineGraph"/> 收起后用它恢复）。
        /// 可在无 ImGui 帧的自检代码里安全调用。
        /// </summary>
        public void OpenStateMachineGraph()
        {
            _fsmGraphWanted = true;
            if (_fsmGraph == null && _machine != null) RebuildStateMachineGraphFromMachine();
            if (_machine != null) EnsureStateMachineGraphPanel();
        }

        /// <summary>
        /// 收起状态机页内嵌的节点图（图文档、图面板与未保存改动保留；FSM 页显示「展开节点图」按钮；切回状态机页会自动恢复）。
        /// </summary>
        public void CloseStateMachineGraph()
        {
            _fsmGraphWanted = false;
        }

        /// <summary>
        /// 图内容签名（不含节点 X/Y 布局）：参数表 + 节点 Id/Kind/Title/Payload + 连线端点/Payload。
        /// 用于判断「图 → 模型」是否需要同步并重建预览（只拖动节点不触发）。
        /// </summary>
        private static string ComputeGraphSignature(GraphDocument document)
        {
            var sb = new StringBuilder(256);
            sb.Append("D:").Append(document.DomainPayload ?? string.Empty).Append('\n');
            foreach (GraphNode n in document.Nodes)
                sb.Append("N:").Append(n.Id).Append('|').Append(n.Kind).Append('|').Append(n.Title).Append('|').Append(n.Payload).Append('\n');
            foreach (GraphEdge e in document.Edges)
                sb.Append("E:").Append(e.FromNode).Append('>').Append(e.ToNode).Append('|').Append(e.Payload).Append('\n');
            return sb.ToString();
        }

        /// <summary>
        /// 把图同步回模型（<paramref name="force"/> 为 true 时无条件同步，否则仅当图内容签名变化时）。
        /// 同步成功且内容变化时标记预览/校验待重建（只移动节点布局不重建预览）。
        /// </summary>
        /// <returns>本次是否执行了同步。</returns>
        private bool SyncModelFromGraph(bool force = false)
        {
            if (_fsmGraph == null || _machine == null) return false;
            string signature = ComputeGraphSignature(_fsmGraph);
            if (!force && string.Equals(signature, _fsmGraphSignature, StringComparison.Ordinal)) return false;
            var warnings = new List<string>();
            try
            {
                AIStateMachineGraphHost.SyncToMachine(_fsmGraph, _machine, warnings);
            }
            catch (Exception ex)
            {
                warnings.Add($"[AI 工作台] 图→模型同步异常：{ex.GetType().Name}: {ex.Message}");
            }
            bool contentChanged = !string.Equals(signature, _fsmGraphSignature, StringComparison.Ordinal);
            _fsmSyncWarnings = warnings;
            _fsmGraphSignature = signature;
            if (contentChanged)
            {
                _fsmPreviewDirty = true;
                _fsmValidationDirty = true;
            }
            foreach (string warning in warnings) DebugLog.Warn(warning);
            return true;
        }

        /// <summary>图内容有变化时同步回模型（CurrentStateMachine / 测试 / 绘制前调用；未变化零开销）。</summary>
        private void SyncModelFromGraphIfChanged() => SyncModelFromGraph(force: false);

        /// <summary>
        /// 显式把当前图同步回 <see cref="CurrentStateMachine"/>（含布局坐标），并标记预览/校验待重建、返回同步告警。
        /// 正常流程无需手动调用：读取 <see cref="CurrentStateMachine"/>、步进/重置预览、保存都会按需自动同步。
        /// </summary>
        /// <param name="warnings">告警收集（可为 null；返回本次同步产生的告警）。</param>
        /// <returns>图/模型存在并执行了同步返回 true；否则 false。</returns>
        public bool SyncStateMachineFromGraph(List<string>? warnings = null)
        {
            if (_fsmGraph == null || _machine == null) return false;
            bool synced = SyncModelFromGraph(force: true);
            if (warnings != null) warnings.AddRange(_fsmSyncWarnings);
            return synced;
        }

        // ==================== 状态机页正文（上：嵌入图；下：精简状态区） ====================

        /// <summary>状态机页：资产行 / 校验行 → 上：嵌入节点图（行为编辑）；下：精简状态与测试区。</summary>
        private void DrawFsmTab()
        {
            // 1) 图内容变化 → 同步回模型 → 按需重建预览（仅内容变化；只移动节点不重建）
            SyncModelFromGraphIfChanged();
            EnsureStateMachinePreview();
            if (_fsmPlaying && _fsmPreview != null)
            {
                float dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
                if (dt > 0f) StepStateMachinePreview(dt);
            }

            // 1.5) 首次进入状态机页：若工作台为「浮动且偏窄」（如旧 imgui.ini 残留的 539 宽窗），自动加宽/夹回视口一次。
            //      docked 模式不改尺寸；用户之后手动拖窄也不会再被强制（一次性标记，切走/重开重置）。
            if (!_fsmAutoWidenChecked)
            {
                _fsmAutoWidenChecked = true;
                if (!ImGui.IsWindowDocked() && ImGui.GetWindowWidth() < 860f)
                {
                    var vp = ImGui.GetMainViewport();
                    float targetW = Math.Clamp(vp.WorkSize.X - 380f, 900f, 1040f);
                    float targetH = MathF.Max(ImGui.GetWindowHeight(), Math.Clamp(vp.WorkSize.Y - 140f, 620f, 760f));
                    NumVec2 wpos = ImGui.GetWindowPos();
                    float targetX = Math.Clamp(wpos.X, vp.WorkPos.X + 8f, MathF.Max(vp.WorkPos.X + 8f, vp.WorkPos.X + vp.WorkSize.X - targetW - 8f));
                    float targetY = Math.Clamp(wpos.Y, vp.WorkPos.Y + 8f, MathF.Max(vp.WorkPos.Y + 8f, vp.WorkPos.Y + vp.WorkSize.Y - targetH - 8f));
                    ImGui.SetWindowSize(new NumVec2(targetW, targetH));
                    ImGui.SetWindowPos(new NumVec2(targetX, targetY));
                }
            }

            // 2) 嵌入图面板：默认展开（切到导航/追击页时不绘制但面板/文档保留；切回自动恢复）
            if (_fsmGraphWanted && _machine != null) EnsureStateMachineGraphPanel();
            if (_fsmGraphPanel is { IsOpen: true } && _fsmGraphPanel.IsDirty) _fsmGraphDirty = true;

            // —— 资产行 ——
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("资产");
            ImGui.SameLine();
            DrawAssetSelector("##fsm_asset", ".aifsm", _fsmUri, LoadStateMachineAsset);
            ImGui.SameLine();
            if (ImGui.Button("新建")) NewStateMachineAsset();
            ImGui.SameLine();
            ImGui.BeginDisabled(_machine == null);
            if (ImGui.Button("保存")) SaveStateMachine();
            ImGui.EndDisabled();
            ImGui.SameLine();
            bool dirty = _fsmDirty || _fsmGraphDirty || _fsmGraphPanel is { IsDirty: true };
            if (dirty) ImGui.TextColored(new NumVec4(1f, 0.72f, 0.3f, 1f), "未保存 *");
            else if (_machine != null) ImGui.TextDisabled("已保存");

            _fsmCompactStatusDrawn = false;
            _fsmEditorDrawn = false;
            if (_machine == null)
            {
                ImGui.Spacing();
                ImGui.TextDisabled("（还没有打开的 .aifsm 状态机资产）");
                ImGui.TextWrapped("点上方「新建」创建带 Idle/Chase 示例的状态机，或在「内容」面板双击 .aifsm / 检查器资源下拉的「编辑」按钮打开。");
                if (!string.IsNullOrEmpty(_fsmMessage))
                {
                    ImGui.Spacing();
                    EditorUiKit.StatusLine(_fsmMessage, _fsmMessageOk);
                }
                return;
            }

            AIStateMachine machine = _machine;
            EnsureFsmValidation();
            if (_fsmValidation.Count > 0)
            {
                ImGui.TextColored(new NumVec4(0.95f, 0.72f, 0.35f, 1f), $"校验：{_fsmValidation.Count} 个问题");
                ImGui.SameLine();
                ImGui.TextDisabled(_fsmValidation[0]);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(string.Join("\n", _fsmValidation));
            }
            else
            {
                ImGui.TextColored(new NumVec4(0.45f, 0.85f, 0.5f, 1f), "校验通过");
                ImGui.SameLine();
                ImGui.TextDisabled($"{machine.States.Count} 状态 / {machine.Transitions.Count} 过渡 / {machine.Parameters.Count} 参数");
            }
            if (_fsmSyncWarnings.Count > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(new NumVec4(0.95f, 0.72f, 0.35f, 1f), $"同步提示：{_fsmSyncWarnings[0]}");
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(string.Join("\n", _fsmSyncWarnings));
            }
            if (!string.IsNullOrEmpty(_fsmMessage))
            {
                ImGui.SameLine();
                ImGui.TextDisabled("|");
                ImGui.SameLine();
                EditorUiKit.StatusLine(_fsmMessage, _fsmMessageOk);
            }

            // —— 上：嵌入图（行为编辑，占主体高度）；下：精简状态/测试区（140~190）——
            float spacingY = ImGui.GetStyle().ItemSpacing.Y;
            float availW = ImGui.GetContentRegionAvail().X;
            float availH = ImGui.GetContentRegionAvail().Y;
            // 精简状态区：宽栏 3 行（约 90px）；窄栏（宽度 < 600）按钮/参数换行后最多 4 行 → 自动加高 34px，
            // 保证「重置」与切换日志行都可见（宽栏/停靠常规宽度仍为 128~190，且始终远小于图区；自检断言 ≤ 220）。
            float statusH = Math.Clamp(availH * 0.24f, 128f, 190f);
            if (availW < 600f) statusH = MathF.Min(190f, statusH + 34f);
            float graphH = MathF.Max(200f, availH - statusH - spacingY);

            ImGui.BeginChild("##fsm_graph", new NumVec2(availW, graphH), ImGuiChildFlags.Borders, ImGuiWindowFlags.None);
            try
            {
                if (_fsmGraphWanted && _fsmGraphPanel is { IsOpen: true } embedded)
                {
                    // 嵌入绘制：不创建窗口；画布/侧栏按本子区域可用尺寸自适应
                    embedded.DrawEmbedded();
                    if (embedded.SelfCheckFittedZoom != null) _fsmGraphDrawnFrames++;
                    if (embedded.IsDirty) _fsmGraphDirty = true;
                }
                else
                {
                    ImGui.Spacing();
                    ImGui.TextDisabled("节点图已收起（图文档与未保存改动保留）。");
                    if (ImGui.Button("展开节点图")) OpenStateMachineGraph();
                }
                var gp = ImGui.GetWindowPos();
                var gs = ImGui.GetWindowSize();
                _fsmGraphRegion = (gp.X, gp.Y, gs.X, gs.Y);
            }
            finally
            {
                ImGui.EndChild();
            }

            ImGui.BeginChild("##fsm_status_compact", new NumVec2(availW, statusH), ImGuiChildFlags.Borders, ImGuiWindowFlags.None);
            try
            {
                DrawFsmCompactStatusPane();
                _fsmCompactStatusDrawn = _machine != null && _fsmPreview != null;
                var sp = ImGui.GetWindowPos();
                var ss = ImGui.GetWindowSize();
                _fsmStatusRegion = (sp.X, sp.Y, ss.X, ss.Y);
            }
            finally
            {
                ImGui.EndChild();
            }

            // 真实绘制完成（嵌入图已确保 + 精简状态区已画）
            _fsmEditorDrawn = true;
        }

        // ==================== 下：精简状态 / 测试区 ====================

        /// <summary>
        /// 精简状态/测试区（3 行以内，高 140~190）：
        /// ① 当前/上一状态 + 停留/总时长/切换 + 播放·单步·重置；
        /// ② 参数紧凑行（Bool 勾选 / Float·Int 小输入 / String 小输入，超宽自动换行）+ 非参数黑板键摘要；
        /// ③ 切换日志最近 1~2 条（单行）。
        /// </summary>
        private void DrawFsmCompactStatusPane()
        {
            AIStateMachine? machine = _machine;
            AIStateMachineInstance? instance = _fsmPreview;
            if (machine == null || instance == null)
            {
                ImGui.TextDisabled("（无预览实例：先加载或新建 .aifsm）");
                return;
            }

            // —— 行 1：当前/上一状态 + 时间 + 控制按钮（宽度不足自动换行，窄窗也能看到「重置」）——
            float row1W = ImGui.GetContentRegionAvail().X;
            float row1Used = 0f;
            void Flow(float w)
            {
                if (row1Used > 0f && row1Used + w > row1W) { ImGui.NewLine(); row1Used = 0f; }
                else if (row1Used > 0f) ImGui.SameLine();
                row1Used += w;
            }
            string curLabel = StateLabel(instance.CurrentState);
            string prevLabel = $"上一 {StateLabel(instance.PreviousState)}";
            string timeLabel = $"停留 {instance.StateTime.ToString("0.00", CultureInfo.InvariantCulture)}s / 总 {instance.TotalTime.ToString("0.00", CultureInfo.InvariantCulture)}s / 切换 {instance.TransitionCount} 次";
            Flow(ImGui.CalcTextSize("当前状态").X + 8f + ImGui.CalcTextSize(curLabel).X + 12f);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("当前状态");
            ImGui.SameLine();
            ImGui.TextColored(new NumVec4(0.45f, 0.92f, 0.58f, 1f), curLabel);
            Flow(ImGui.CalcTextSize(prevLabel).X + 12f);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(prevLabel);
            Flow(ImGui.CalcTextSize(timeLabel).X + 12f);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(timeLabel);
            Flow(52f + 8f);
            if (ImGui.Button(_fsmPlaying ? "暂停" : "播放", new NumVec2(52f, 0f))) _fsmPlaying = !_fsmPlaying;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("按真实帧推进预览（播放/暂停）");
            Flow(76f + 8f);
            if (ImGui.Button("单步 0.1s", new NumVec2(76f, 0f)))
            {
                _fsmPlaying = false;
                StepStateMachinePreview(0.1f);
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("推进 0.1s 并判定过渡");
            Flow(48f + 8f);
            if (ImGui.Button("重置", new NumVec2(48f, 0f))) ResetStateMachinePreview();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("重建预览：回初始状态、参数回默认值、清空切换日志");

            // —— 行 2：参数紧凑行 + 非参数黑板键摘要 ——
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("参数");
            ImGui.SameLine();
            float availW = ImGui.GetContentRegionAvail().X;
            float usedW = 0f;
            int shownParams = 0;
            foreach (AIParameterDefinition param in machine.Parameters)
            {
                if (string.IsNullOrEmpty(param.Name)) continue;
                DrawFsmCompactParamInput(instance, param, ref usedW, availW);
                shownParams++;
            }
            if (shownParams == 0)
            {
                ImGui.TextDisabled("（无参数：可在图侧栏「参数（参数表）」新建）");
                usedW = 120f;
            }
            // 非参数黑板键（脚本写入的额外键）：紧凑摘要，最多 6 个
            var declared = new HashSet<string>(StringComparer.Ordinal);
            foreach (AIParameterDefinition param in machine.Parameters)
            {
                if (!string.IsNullOrEmpty(param.Name)) declared.Add(param.Name);
            }
            var extras = new List<string>();
            foreach (KeyValuePair<string, object?> pair in instance.Blackboard.Values)
            {
                if (declared.Contains(pair.Key)) continue;
                extras.Add($"{pair.Key}={FormatBlackboardValue(pair.Value)}");
                if (extras.Count >= 6) break;
            }
            if (extras.Count > 0)
            {
                string summary = "黑板：" + string.Join("; ", extras);
                float w = ImGui.CalcTextSize(summary).X + 16f;
                if (usedW > 0f && usedW + w > availW) { ImGui.NewLine(); usedW = 0f; }
                else if (usedW > 0f) ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled(summary);
            }

            // —— 行 3：切换日志最近 1~2 条（单行；完整日志悬停看）——
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("切换日志");
            ImGui.SameLine();
            if (_fsmLog.Count == 0)
            {
                ImGui.TextDisabled("（暂无）");
            }
            else
            {
                int start = Math.Max(0, _fsmLog.Count - 2);
                var recent = new List<string>(2);
                for (int i = start; i < _fsmLog.Count; i++) recent.Add(_fsmLog[i]);
                ImGui.TextUnformatted(string.Join("    ", recent));
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(string.Join("\n", _fsmLog));
            }
        }

        /// <summary>
        /// 单个参数的紧凑控件（Bool 勾选 / Float·Int 小输入 / String 小输入；修改立即写黑板并 Tick(0) 判定一次过渡）。
        /// 行宽不足时自动换行（<paramref name="usedW"/> 记录当前行已用宽度）。
        /// </summary>
        private static void DrawFsmCompactParamInput(AIStateMachineInstance instance, AIParameterDefinition param,
            ref float usedW, float availW)
        {
            if (string.IsNullOrEmpty(param.Name)) return;
            float ctrlW = param.Type switch
            {
                AIParameterType.Bool => 22f,
                AIParameterType.Float => 72f,
                AIParameterType.Int => 60f,
                _ => 92f,
            };
            float nameW = MathF.Min(150f, ImGui.CalcTextSize(param.Name).X + 6f);
            float needW = nameW + ctrlW + 14f;
            if (usedW > 0f && usedW + needW > availW) { ImGui.NewLine(); usedW = 0f; }
            else if (usedW > 0f) ImGui.SameLine();
            ImGui.PushID("fsm_c_" + param.Name);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(param.Name);
            ImGui.SameLine();
            switch (param.Type)
            {
                case AIParameterType.Bool:
                {
                    bool value = instance.Blackboard.GetBool(param.Name, false);
                    if (ImGui.Checkbox("##v", ref value)) ApplyFsmParameter(instance, param.Name, value);
                    break;
                }
                case AIParameterType.Float:
                {
                    float value = instance.Blackboard.GetFloat(param.Name, 0f);
                    ImGui.SetNextItemWidth(ctrlW);
                    if (ImGui.InputFloat("##v", ref value, 0f, 0f, "%.3f")) ApplyFsmParameter(instance, param.Name, value);
                    break;
                }
                case AIParameterType.Int:
                {
                    int value = instance.Blackboard.GetInt(param.Name, 0);
                    ImGui.SetNextItemWidth(ctrlW);
                    if (ImGui.InputInt("##v", ref value, 0, 0)) ApplyFsmParameter(instance, param.Name, value);
                    break;
                }
                default:
                {
                    string value = instance.Blackboard.GetString(param.Name, param.DefaultValue ?? string.Empty);
                    ImGui.SetNextItemWidth(ctrlW);
                    if (ImGui.InputText("##v", ref value, 128)) ApplyFsmParameter(instance, param.Name, value);
                    break;
                }
            }
            ImGui.PopID();
            usedW += needW;
        }

        /// <summary>重算模型校验结果（仅编辑后/加载后需要；Draw 前调用）。</summary>
        private void EnsureFsmValidation()
        {
            if (!_fsmValidationDirty || _machine == null) return;
            try { _fsmValidation = _machine.Validate(); }
            catch { _fsmValidation = new List<string>(); }
            _fsmValidationDirty = false;
        }

        // ==================== 参数输入（写黑板 + 立即判定） ====================

        /// <summary>
        /// 参数输入变更：写入黑板后立刻做一次「不推进时间」的 Tick(0) 判定，使勾选/改值后当前状态与切换日志
        /// 立即反映（最短停留仍需靠单步/播放累计 StateTime；每次 Tick 至多触发一条过渡）。
        /// </summary>
        private static void ApplyFsmParameter(AIStateMachineInstance instance, string name, bool value)
        {
            instance.SetParameter(name, value);
            instance.Tick(0f);
        }

        /// <summary>参数输入变更（Float）：写黑板 + Tick(0) 立即判定过渡。</summary>
        private static void ApplyFsmParameter(AIStateMachineInstance instance, string name, float value)
        {
            instance.SetParameter(name, value);
            instance.Tick(0f);
        }

        /// <summary>参数输入变更（Int）：写黑板 + Tick(0) 立即判定过渡。</summary>
        private static void ApplyFsmParameter(AIStateMachineInstance instance, string name, int value)
        {
            instance.SetParameter(name, value);
            instance.Tick(0f);
        }

        /// <summary>参数输入变更（String）：写黑板 + Tick(0) 立即判定过渡。</summary>
        private static void ApplyFsmParameter(AIStateMachineInstance instance, string name, string value)
        {
            instance.SetParameter(name, value);
            instance.Tick(0f);
        }

        /// <summary>黑板值显示格式（bool → true/false；float 保留 3 位；string 加引号）。</summary>
        private static string FormatBlackboardValue(object? value) => value switch
        {
            null => "(null)",
            bool b => b ? "true" : "false",
            float f => f.ToString("0.###", CultureInfo.InvariantCulture),
            double d => d.ToString("0.###", CultureInfo.InvariantCulture),
            int i => i.ToString(CultureInfo.InvariantCulture),
            string s => $"\"{s}\"",
            _ => value.ToString() ?? string.Empty,
        };

        // ==================== 保存 ====================

        /// <summary>
        /// 保存当前状态机：<b>图脏</b> → 先 <c>SyncToMachine(图→模型)</c>（含布局）再写 <c>.aifsm</c>；
        /// <b>图干净</b> → 直接写 <see cref="CurrentStateMachine"/>（保留直接改模型的改动），随后按模型重建图。
        /// 成功后 RefreshCatalog + <c>IResourceManager.Invalidate</c>。
        /// </summary>
        private bool SaveStateMachine()
        {
            AIStateMachine? machine = _machine;
            if (machine == null)
            {
                SetFsmMessage("没有可保存的状态机（请先打开或新建 .aifsm）", false);
                return false;
            }
            bool graphDirty = _fsmGraphDirty || _fsmGraphPanel is { IsDirty: true };
            if (_fsmGraph != null && graphDirty)
            {
                // 图是编辑态权威：保存前同步图 → 模型（状态/过渡/条件/参数/初始/布局）
                string signature = ComputeGraphSignature(_fsmGraph);
                bool contentChanged = !string.Equals(signature, _fsmGraphSignature, StringComparison.Ordinal);
                var warnings = new List<string>();
                try
                {
                    AIStateMachineGraphHost.SyncToMachine(_fsmGraph, machine, warnings);
                }
                catch (Exception ex)
                {
                    warnings.Add($"[AI 工作台] 图→模型同步异常：{ex.GetType().Name}: {ex.Message}");
                }
                _fsmSyncWarnings = warnings;
                _fsmGraphSignature = signature;
                foreach (string warning in warnings) DebugLog.Warn(warning);
                if (contentChanged)
                {
                    _fsmPreviewDirty = true;
                    _fsmValidationDirty = true;
                }
                _fsmGraphDirty = false;
                _fsmGraphPanel?.MarkSaved();
            }

            string? uri = _fsmUri;
            if (string.IsNullOrEmpty(uri))
            {
                if (_app.Project == null)
                {
                    SetFsmMessage("需要先创建或打开工程才能保存状态机", false);
                    return false;
                }
                uri = AllocateAssetPath("StateMachine", ".aifsm");
                _fsmUri = uri;
            }
            string assetName = AssetNameFromUri(uri);
            try
            {
                string? dir = Path.GetDirectoryName(uri);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                AIStateMachineAssetIO.SaveToFile(uri, machine, assetName);
            }
            catch (Exception ex)
            {
                SetFsmMessage($"保存失败：{ex.GetType().Name}: {ex.Message}", false);
                DebugLog.Error("[AI 工作台] 保存状态机失败", ex);
                return false;
            }
            _fsmDirty = false;
            try
            {
                _app.RefreshCatalog();
                _app.GetService<IResourceManager>()?.Invalidate(assetName);
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[AI 工作台] 保存后刷新目录/缓存失败：{ex.Message}");
            }
            if (_fsmGraph != null && !graphDirty)
            {
                // 图干净（直接改模型后保存）：按模型刷新图（状态/布局以写盘内容为准）；嵌入面板下次 FSM 页绘制重建。
                RebuildStateMachineGraphFromMachine();
                _fsmGraphWanted = true;
            }
            _lastError = null;
            SetFsmMessage($"已保存 {assetName}（{machine.States.Count} 状态 / {machine.Transitions.Count} 过渡 / {machine.Parameters.Count} 参数 / 布局 {machine.Layout.Count} 项）", true);
            return true;
        }
    }
}
