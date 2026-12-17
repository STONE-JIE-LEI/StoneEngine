using System;
using System.Collections.Generic;
using System.Globalization;
using ImGuiNET;
using Microsoft.Xna.Framework;
using StoneEngine.AI.Navigation;
using StoneEngine.AI.Steering;
using StoneEngine.Editor.UI;
using StoneEngine.Nodes;
using NumVec2 = System.Numerics.Vector2;
using NumVec4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.AI
{
    // 别名必须放 namespace 声明内：外层 StoneEngine.ImGui 命名空间会遮蔽 ImGuiNET.ImGui 类型。
    using ImGui = ImGuiNET.ImGui;

    /// <summary>AI 工作台：追击预览页（真实 <see cref="ChaseAgent"/> 按 1/60 固定步长确定性推进 + 可点击移动目标）。</summary>
    public sealed partial class AIWorkbenchPanel
    {
        // 追击预览的无网格默认世界范围（仅当未加载 .ainav 时用于直接追击演示）
        private const float ChaseFreeWorldWidth = 640f;
        private const float ChaseFreeWorldHeight = 400f;
        private static readonly Vector2 ChaseFreeStart = new(80f, 240f);
        private static readonly Vector2 ChaseFreeGoal = new(480f, 240f);

        /// <summary>
        /// 确保追击预览实例可用：已有 agent 时同步参数；否则按当前导航网格的默认起终点（起点/第一个可走格 → 终点/最后一个可走格）
        /// 创建真实 <see cref="ChaseAgent"/>；无网格时退化为 640x400 的自由演示区域（直接追击）。
        /// </summary>
        /// <param name="reset">为 true 时强制重建并重置到默认起点/终点。</param>
        private void EnsureChasePreview(bool reset = false)
        {
            if (_chaseAgent != null && !reset)
            {
                _chaseAgent.Settings = _chaseSettings;
                return;
            }
            Vector2 startPos;
            Vector2 goalPos;
            if (_grid != null)
            {
                EnsureNavEndpoints();
                if (_navStartSet) startPos = _navStart;
                else if (TryFirstWalkableCenter(out Vector2 first)) startPos = first;
                else startPos = ChaseFreeStart;
                if (_navGoalSet) goalPos = _navGoal;
                else if (TryLastWalkableCenter(out Vector2 last)) goalPos = last;
                else goalPos = ChaseFreeGoal;
            }
            else
            {
                startPos = ChaseFreeStart;
                goalPos = ChaseFreeGoal;
            }
            _chaseTarget = goalPos;
            _chaseAgent = new ChaseAgent(startPos, _chaseSettings);
            _chaseAgent.Reset(startPos);
            _chaseLastStep = null;
            _chasePlaying = false;
            // 首次打开（非重置）：只做一次「决策不移动」的 Update(0)，让路径/模式立即可见；
            // 重置（reset=true）保持干净状态（无路径、RepathCount=0、Mode=Idle），由播放/单步推进。
            if (!reset)
                _chaseLastStep = _chaseAgent.Update(0f, _chaseTarget, Vector2.Zero, _grid, _pathOptions);
        }

        /// <summary>重置追击预览：agent 回到默认起点、目标回到默认终点、清空路径与速度，并停止播放。</summary>
        public void ResetChasePreview()
        {
            _chasePlaying = false;
            EnsureChasePreview(reset: true);
        }

        /// <summary>
        /// 确定性推进追击预览：按 1/60 秒固定步长循环调用真实 <see cref="ChaseAgent.Update"/> 累计 <paramref name="seconds"/>。
        /// <para>使用当前导航网格与 A* 选项（允许部分路径 / 平滑）；暂停状态不影响本方法（自检与“单步”按钮直接调用）。</para>
        /// </summary>
        /// <param name="seconds">推进时长（秒）；&lt;= 0 时只确保预览实例存在，不推进。</param>
        public void StepChasePreview(float seconds)
        {
            EnsureChasePreview();
            ChaseAgent? agent = _chaseAgent;
            if (agent == null || seconds <= 0f || float.IsNaN(seconds)) return;
            agent.Settings = _chaseSettings;
            NavGrid? grid = _grid;
            float remaining = seconds;
            int guard = 0;
            const float maxStep = 1f / 60f;
            while (remaining > 1e-6f && guard++ < 200000)
            {
                float dt = MathF.Min(remaining, maxStep);
                _chaseLastStep = agent.Update(dt, _chaseTarget, Vector2.Zero, grid, _pathOptions);
                remaining -= dt;
            }
        }

        /// <summary>追击预览页正文：资产行 + 左参数/右画布 + 状态提示。</summary>
        private void DrawChaseTab()
        {
            EnsureChasePreview();
            // 播放：按真实 ImGui 帧 delta 推进（暂停时不推进；单帧夹取 0.1s 防止卡顿后跳变）
            if (_chasePlaying)
            {
                float dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
                if (dt > 0f) StepChasePreview(dt);
            }

            // —— 资产行 + 播放控制 ——
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("导航网格");
            ImGui.SameLine();
            DrawAssetSelector("##chase_asset", ".ainav", _navUri, LoadNavGridAsset);
            ImGui.SameLine();
            if (ImGui.Button("新建")) NewNavGridAsset();
            ImGui.SameLine();
            if (ImGui.Button(_chasePlaying ? "暂停" : "播放", new NumVec2(64f, 0f))) _chasePlaying = !_chasePlaying;
            ImGui.SameLine();
            if (ImGui.Button("重置")) ResetChasePreview();
            ImGui.SameLine();
            ImGui.TextDisabled("点击/拖动画布移动目标；播放时按真实帧步长推进");

            float spacing = ImGui.GetStyle().ItemSpacing.X;
            float availW = ImGui.GetContentRegionAvail().X;
            float availY = ImGui.GetContentRegionAvail().Y;
            float statusH = ImGui.GetTextLineHeightWithSpacing() * 2f + 10f;
            float bodyH = MathF.Max(220f, availY - statusH);
            float leftW = Math.Clamp(availW * 0.30f, 250f, 330f);
            float rightW = MathF.Max(120f, availW - leftW - spacing);

            ImGui.BeginChild("##chase_params", new NumVec2(leftW, bodyH), ImGuiChildFlags.Borders, ImGuiWindowFlags.None);
            try
            {
                DrawChaseParams();
            }
            finally
            {
                ImGui.EndChild();
            }
            ImGui.SameLine(0f, spacing);
            ImGui.BeginChild("##chase_canvas_host", new NumVec2(rightW, bodyH), ImGuiChildFlags.Borders,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            try
            {
                DrawChaseCanvas();
            }
            finally
            {
                ImGui.EndChild();
            }

            // 底部提示
            if (_grid == null)
            {
                ImGui.TextColored(new NumVec4(0.95f, 0.72f, 0.35f, 1f),
                    "当前未加载导航网格：预览按无网格直接追击运行（导航网格页可新建/打开 .ainav）");
            }
            else if (!string.IsNullOrEmpty(_navMessage))
            {
                EditorUiKit.StatusLine(_navMessage, _navMessageOk);
            }
            else
            {
                ImGui.TextDisabled($"网格 {_grid.Width}x{_grid.Height} | 起点/终点来自导航网格页 | {( _chasePlaying ? "播放中" : "已暂停" )}（「重置」回到默认起点/终点）");
            }
            ImGui.TextDisabled(_chasePlayerHint());
        }

        /// <summary>底部第二行提示（随状态变化；避免过长）。</summary>
        private string _chasePlayerHint()
        {
            ChaseAgent? agent = _chaseAgent;
            if (agent == null) return "预览尚未初始化";
            float dist = Vector2.Distance(agent.Position, _chaseTarget);
            string mode = ChaseModeLabel(agent.Mode);
            return $"模式：{mode} | 距离：{dist.ToString("0.0", CultureInfo.InvariantCulture)} | 重寻路：{agent.RepathCount} 次 | 路径：{PathSummary(agent)}";
        }

        /// <summary>路径摘要（状态/点数；无路径显示「无」）。</summary>
        private static string PathSummary(ChaseAgent agent)
        {
            NavPath? path = agent.CurrentPath;
            if (path == null) return "无";
            return $"{path.Status}（{path.Points.Count} 点）";
        }

        /// <summary>追击参数区（左栏）：真实 <see cref="ChaseSettings"/> 字段 + 实时状态摘要。</summary>
        private void DrawChaseParams()
        {
            ImGui.TextDisabled("追击参数（直接写入 ChaseAgent.Settings）");
            ImGui.Separator();
            DrawFloatRow("移动速度", "##chase_maxspeed", _chaseSettings.MaxSpeed, 5f, 10f, 600f, "%.0f", v => _chaseSettings.MaxSpeed = v);
            DrawFloatRow("加速度", "##chase_accel", _chaseSettings.Acceleration, 25f, 50f, 3000f, "%.0f", v => _chaseSettings.Acceleration = v);
            DrawFloatRow("停止距离", "##chase_stop", _chaseSettings.StopDistance, 0.5f, 1f, 64f, "%.1f", v => _chaseSettings.StopDistance = v);
            DrawFloatRow("到达减速半径", "##chase_slow", _chaseSettings.ArriveSlowRadius, 4f, 4f, 400f, "%.0f", v => _chaseSettings.ArriveSlowRadius = v);
            DrawFloatRow("直接追击距离", "##chase_direct", _chaseSettings.DirectChaseRange, 10f, 0f, 1000f, "%.0f", v => _chaseSettings.DirectChaseRange = v);
            DrawFloatRow("重寻路间隔", "##chase_repath", _chaseSettings.RepathInterval, 0.05f, 0f, 3f, "%.2f", v => _chaseSettings.RepathInterval = v);
            DrawFloatRow("目标移动容差", "##chase_tolerance", _chaseSettings.TargetMoveTolerance, 2f, 0f, 200f, "%.0f", v => _chaseSettings.TargetMoveTolerance = v);
            DrawFloatRow("卡住恢复窗口", "##chase_stuck", _chaseSettings.StuckRecoverySeconds, 0.1f, 0f, 5f, "%.2f", v => _chaseSettings.StuckRecoverySeconds = v);
            bool requireLos = _chaseSettings.RequireLineOfSightForDirect;
            if (ImGui.Checkbox("直接追击要求视线", ref requireLos)) _chaseSettings.RequireLineOfSightForDirect = requireLos;
            bool useDirect = _chaseSettings.UseDirectChase;
            if (ImGui.Checkbox("允许直接追击", ref useDirect)) _chaseSettings.UseDirectChase = useDirect;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("关闭后：有网格时一律走 A* 寻路跟随（用于对比路径跟随与直接追击）。");
            ImGui.Separator();
            ChaseAgent? agent = _chaseAgent;
            if (agent == null || _grid == null)
            {
                ImGui.TextDisabled("（未加载导航网格：无网格直接追击）");
            }
            if (agent != null)
            {
                ImGui.TextDisabled($"模式：{ChaseModeLabel(agent.Mode)}");
                ImGui.TextDisabled($"位置：({agent.Position.X.ToString("0.0", CultureInfo.InvariantCulture)}, {agent.Position.Y.ToString("0.0", CultureInfo.InvariantCulture)})");
                ImGui.TextDisabled($"目标：({_chaseTarget.X.ToString("0.0", CultureInfo.InvariantCulture)}, {_chaseTarget.Y.ToString("0.0", CultureInfo.InvariantCulture)})");
                ImGui.TextDisabled($"距离：{Vector2.Distance(agent.Position, _chaseTarget).ToString("0.0", CultureInfo.InvariantCulture)}");
                ImGui.TextDisabled($"速度：{agent.Velocity.Length().ToString("0.0", CultureInfo.InvariantCulture)}");
                ImGui.TextDisabled($"重寻路：{agent.RepathCount} 次");
                ImGui.TextDisabled($"路径：{PathSummary(agent)}");
                if (_chaseLastStep is { } step)
                {
                    ImGui.TextDisabled($"最近一步：{ChaseModeLabel(step.Mode)} | 视线 {(step.HasLineOfSight ? "通" : "阻")}");
                }
            }
        }

        /// <summary>参数行：标签 + DragFloat（标签左对齐到 104px，控件铺满剩余宽度）。</summary>
        private static void DrawFloatRow(string label, string id, float value, float speed, float min, float max, string format, Action<float> apply)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(label);
            ImGui.SameLine(104f);
            ImGui.SetNextItemWidth(MathF.Max(60f, ImGui.GetContentRegionAvail().X));
            if (ImGui.DragFloat(id, ref value, speed, min, max, format)) apply(value);
        }

        /// <summary>追击画布：网格 + 路径 + agent/目标 + 点击/拖动移动目标 + 状态信息框。</summary>
        private void DrawChaseCanvas()
        {
            _chaseCanvasDrawn = true;
            NumVec2 canvasMin = ImGui.GetCursorScreenPos();
            NumVec2 canvasSize = ImGui.GetContentRegionAvail();
            if (canvasSize.X < 24f || canvasSize.Y < 24f)
            {
                ImGui.Dummy(new NumVec2(24f, 24f));
                return;
            }
            ImGui.InvisibleButton("##chase_canvas_btn", canvasSize);
            bool hovered = ImGui.IsItemHovered();
            bool clicked = ImGui.IsItemClicked(ImGuiMouseButton.Left);
            bool mouseDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
            NumVec2 mouse = ImGui.GetIO().MousePos;
            var dl = ImGui.GetWindowDrawList();
            NavGrid? grid = _grid;
            GridCanvasView view = grid != null
                ? ComputeGridView(canvasMin, canvasSize, grid.Origin, grid.Width * grid.CellSize, grid.Height * grid.CellSize)
                : ComputeGridView(canvasMin, canvasSize, Vector2.Zero, ChaseFreeWorldWidth, ChaseFreeWorldHeight);

            // 点击/拖动画布移动目标（落在阻挡格时吸附到最近可走格中心，保证能真正“到点”）
            if (hovered && (clicked || mouseDown))
            {
                Vector2 world = ClampChaseTarget(view.PxToWorld(mouse));
                if (Vector2.DistanceSquared(world, _chaseTarget) > 1e-4f) _chaseTarget = world;
            }

            DrawGridCells(dl, view, grid, drawCosts: false);
            ChaseAgent? agent = _chaseAgent;
            if (agent != null)
            {
                NavPath? path = agent.CurrentPath;
                if (path != null && path.Success) DrawPathPolyline(dl, view, path.Points, PathColor, 2.4f);
                NumVec2 agentPx = view.WorldToPx(agent.Position);
                NumVec2 targetPx = view.WorldToPx(_chaseTarget);
                if (agent.Mode == ChaseMode.Direct)
                    dl.AddLine(agentPx, targetPx, 0x60FFFFFF, 1.2f);
                // 速度/朝向箭头（世界速度换算到像素）
                Vector2 velocity = agent.Velocity;
                if (velocity.LengthSquared() > 1f)
                {
                    float len = MathF.Min(48f, velocity.Length() * 0.3f);
                    Vector2 dir = Vector2.Normalize(velocity);
                    NumVec2 tip = new(agentPx.X + dir.X * len, agentPx.Y + dir.Y * len);
                    dl.AddLine(agentPx, tip, 0xFF5ADCFF, 2.4f);
                    dl.AddCircleFilled(tip, 3f, 0xFF5ADCFF, 12);
                }
                DrawMarker(dl, view, _chaseTarget, 0xFF3CAAFF, "标");
                DrawMarker(dl, view, agent.Position, 0xFF5ADCFF, "追");
            }

            var lines = new List<string>(5);
            if (agent != null)
            {
                lines.Add($"模式：{ChaseModeLabel(agent.Mode)}");
                lines.Add($"距离：{Vector2.Distance(agent.Position, _chaseTarget).ToString("0.0", CultureInfo.InvariantCulture)}");
                lines.Add($"速度：{agent.Velocity.Length().ToString("0.0", CultureInfo.InvariantCulture)}");
                lines.Add($"路径：{PathSummary(agent)}");
                lines.Add($"重寻路：{agent.RepathCount} 次");
                if (_chaseLastStep is { } step) lines.Add($"视线：{(step.HasLineOfSight ? "通" : "阻")}");
            }
            else
            {
                lines.Add("（预览未初始化）");
            }
            if (grid == null) lines.Add("无导航网格：直接追击");
            // 信息框放右上角：默认 agent 起点在网格左上、目标在右下，右上角最不容易遮住标记/路径。
            DrawCanvasInfoBox(dl, new NumVec2(canvasMin.X + canvasSize.X - 10f, canvasMin.Y + 8f), lines, alignRight: true);
            string hint = _chasePlaying ? "播放中" : "已暂停（点「播放」按真实帧推进）";
            NumVec2 hintSize = ImGui.CalcTextSize(hint);
            dl.AddText(new NumVec2(canvasMin.X + canvasSize.X - hintSize.X - 12f, canvasMin.Y + canvasSize.Y - hintSize.Y - 8f), 0xFFB0B0B0, hint);
        }

        /// <summary>把目标点夹到可视世界范围内；落在阻挡格时吸附到最近可走格中心（找不到则保持夹取后的世界点）。</summary>
        private Vector2 ClampChaseTarget(Vector2 world)
        {
            NavGrid? grid = _grid;
            if (grid == null)
            {
                return new Vector2(Math.Clamp(world.X, 8f, ChaseFreeWorldWidth - 8f), Math.Clamp(world.Y, 8f, ChaseFreeWorldHeight - 8f));
            }
            float minX = grid.Origin.X;
            float minY = grid.Origin.Y;
            float maxX = minX + grid.Width * grid.CellSize;
            float maxY = minY + grid.Height * grid.CellSize;
            world.X = Math.Clamp(world.X, minX + 0.5f, maxX - 0.5f);
            world.Y = Math.Clamp(world.Y, minY + 0.5f, maxY - 0.5f);
            if (!grid.IsWalkableWorld(world) && grid.TryFindNearestWalkable(world, 12, out int x, out int y))
                world = grid.CellCenter(x, y);
            return world;
        }

        /// <summary>追击模式中文标签。</summary>
        private static string ChaseModeLabel(ChaseMode mode) => mode switch
        {
            ChaseMode.Idle => "待机",
            ChaseMode.Direct => "直接追击",
            ChaseMode.PathFollowing => "寻路跟随",
            ChaseMode.Arrived => "已到达",
            ChaseMode.NoPath => "无路径",
            _ => mode.ToString(),
        };
    }
}
