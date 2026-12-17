using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.AI;
using StoneEngine.AI.Components;
using StoneEngine.AI.Navigation;
using StoneEngine.AI.Steering;
using StoneEngine.Core;
using StoneEngine.Editor.Scenes;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Text;
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>
    /// AI 调试叠加层（<c>视图 → 视口叠加 → AI 调试</c>，由 <see cref="EditorOverlay.Draw"/> 在开关打开时调用）。
    /// <para>
    /// 只对<b>当前选中节点</b>绘制，且节点挂了 AI 组件时才产生图形；未选中 / 无 AI 组件时直接返回（零像素影响，保证原有画面不变）：
    /// </para>
    /// <list type="bullet">
    /// <item><description><b>ChaseAgentComponent</b>：导航网格（阻挡格红填充 + 可走淡线 + 边框）、当前路径折线、agent（含速度箭头）、目标/最近已知目标；</description></item>
    /// <item><description><b>AIPerceptionComponent</b>：视锥（总视锥角，朝 <c>FacingDirection</c>）、听觉圈、最近已知/检测目标标记；Grid 存在时用其网格（与追击同一个网格不重复画）；</description></item>
    /// <item><description><b>AIStateMachineComponent</b>：节点上方状态牌（形状 + 当前状态文字；字体不可用时退化为纯形状，不抛异常）。</description></item>
    /// </list>
    /// <para>
    /// 健壮性：各段独立 <c>try/catch</c>（同一作用域只警告一次），任何绘制异常都不影响场景/其它叠加层。
    /// 所有世界空间绘制经 <see cref="DebugDraw.World"/> 作用域，严格配对 SpriteBatch.Begin/End。
    /// </para>
    /// </summary>
    public static class AIOverlay
    {
        /// <summary>已警告过的作用域（避免每帧刷日志）。</summary>
        private static readonly HashSet<string> WarnedScopes = new(StringComparer.Ordinal);
        /// <summary>状态牌文字字体（惰性加载；不可用时为 null ⇒ 只画形状）。</summary>
        private static IFont? _labelFont;
        private static bool _labelFontTried;

        // 编辑态预览路径缓存（仅 AIOverlay 使用；同网格版本 + 起终点相同时复用，避免每帧重复 A*）
        private static NavGrid? _previewGrid;
        private static int _previewGridVersion;
        private static Vector2 _previewStart;
        private static Vector2 _previewTarget;
        private static NavPath? _previewPath;

        /// <summary>绘制 AI 叠加层（在 <c>EditorOverlay.Draw</c> 中、选中框之前调用；关闭时不应调用）。</summary>
        /// <param name="app">编辑器宿主。</param>
        /// <param name="spriteBatch">场景已渲染后的 SpriteBatch（<c>RenderManager.Rendered</c> 的批次）。</param>
        /// <param name="scene">当前编辑场景。</param>
        /// <param name="selected">当前选中节点（null = 直接返回）。</param>
        public static void Draw(EditorApp app, SpriteBatch spriteBatch, EditorScene? scene, Node? selected)
        {
            if (scene?.EditorCamera == null || selected == null) return;
            Camera2D cam = scene.EditorCamera;
            NavGrid? gridDrawn = null;
            try
            {
                DrawChase(spriteBatch, cam, scene, selected, ref gridDrawn);
            }
            catch (Exception ex)
            {
                WarnOnce("追击", ex);
            }
            try
            {
                DrawPerception(spriteBatch, cam, scene, selected, ref gridDrawn);
            }
            catch (Exception ex)
            {
                WarnOnce("感知", ex);
            }
            try
            {
                DrawStateMachine(spriteBatch, cam, selected);
            }
            catch (Exception ex)
            {
                WarnOnce("状态机", ex);
            }
        }

        /// <summary>追击组件：网格 + 路径 + agent + 目标（agent 位置/路径直接读真实 <see cref="ChaseAgent"/>）。</summary>
        private static void DrawChase(SpriteBatch spriteBatch, Camera2D cam, EditorScene scene, Node selected, ref NavGrid? gridDrawn)
        {
            ChaseAgentComponent? chase = selected.GetComponent<ChaseAgentComponent>();
            if (chase == null) return;
            ChaseAgent? agent = chase.Agent;
            NavGrid? grid = chase.Grid;
            Vector2 nodePos = selected.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            using var g = DebugDraw.World(spriteBatch, cam);
            float thick = MathF.Max(1.2f, cam.ScreenLengthToWorld(1.6f));
            if (grid != null)
            {
                DrawGrid(g, grid, cam, faint: false);
                gridDrawn = grid;
            }
            Vector2 agentPos = agent != null ? agent.Position : nodePos;
            if (agentPos == Vector2.Zero && nodePos != Vector2.Zero) agentPos = nodePos;
            Vector2 targetPos = Vector2.Zero;
            bool hasTarget = false;
            if (chase.ResolvedTarget?.Transform is { } resolvedTransform)
            {
                targetPos = resolvedTransform.GetWorldPosition2D();
                hasTarget = true;
            }
            else if (chase.TargetNode?.Transform is { } targetTransform)
            {
                targetPos = targetTransform.GetWorldPosition2D();
                hasTarget = true;
            }
            else if (agent != null && agent.LastKnownTargetPosition != Vector2.Zero)
            {
                targetPos = agent.LastKnownTargetPosition;
                hasTarget = true;
            }
            else if (ResolveTargetNode(scene, selected, null, chase.TargetNodeName, chase.TargetTag) is { } resolved
                     && resolved.Transform != null)
            {
                // 编辑期组件未 Update：按 TargetNodeName/TargetTag 解析目标节点（与运行时同规则：多候选取最近），
                // 让“目标环 + 连线”在编辑器里也可见。
                targetPos = resolved.Transform.GetWorldPosition2D();
                hasTarget = true;
            }
            // 路径：优先真实寻路结果（ChaseAgent.CurrentPath）；编辑态组件不 Update（IsEditorScene）时 CurrentPath 恒为 null，
            // 用当前网格现算一条只用于绘制的 A* 预览路径（带单条目缓存，不改变组件状态；网格/起终点变化才重算）。
            NavPath? path = chase.CurrentPath ?? agent?.CurrentPath;
            if ((path == null || !path.Success || path.Points.Count == 0) && grid != null && hasTarget)
                path = GetPreviewPath(grid, agentPos, targetPos);
            if (path != null && path.Success && path.Points.Count > 0)
                DrawPath(g, path.Points, new Color(80, 220, 255, 235), MathF.Max(1.6f, cam.ScreenLengthToWorld(2.2f)));
            // agent → 目标连线（细虚线感：仅一条淡线，避免遮挡）
            if (hasTarget)
            {
                g.DrawLine(agentPos, targetPos, new Color(255, 255, 255, 46), MathF.Max(1f, cam.ScreenLengthToWorld(1.1f)));
                DrawRing(g, targetPos, MathF.Max(4f, cam.ScreenLengthToWorld(7f)), new Color(255, 170, 60, 240), thick);
            }
            // agent：实心圆 + 速度箭头（长度按速度比例，最多约 40 屏幕像素）
            float agentRadius = MathF.Max(4f, cam.ScreenLengthToWorld(7f));
            g.FillCircle(agentPos, agentRadius, new Color(90, 220, 255, 235));
            g.DrawCircle(agentPos, agentRadius, new Color(255, 255, 255, 230), thick, 24);
            bool drewVelocity = false;
            if (agent != null)
            {
                Vector2 velocity = agent.Velocity;
                if (velocity.LengthSquared() > 1f)
                {
                    float maxArrow = MathF.Max(18f, cam.ScreenLengthToWorld(40f));
                    float arrowLen = MathF.Min(maxArrow, velocity.Length() * 0.35f);
                    Vector2 dir = Vector2.Normalize(velocity);
                    Vector2 tip = agentPos + dir * arrowLen;
                    g.DrawLine(agentPos, tip, new Color(90, 220, 255, 240), MathF.Max(1.4f, cam.ScreenLengthToWorld(2f)));
                    g.FillCircle(tip, MathF.Max(1.8f, cam.ScreenLengthToWorld(3f)), new Color(90, 220, 255, 240));
                    drewVelocity = true;
                }
            }
            if (!drewVelocity && selected.Transform != null)
            {
                // 编辑期 agent 未移动（速度为 0）：用节点朝向画一支短箭头，保证“agent 标记 + 方向箭头”始终可见。
                float rotation = selected.Transform.GetWorldRotation2D();
                var heading = new Vector2(MathF.Cos(rotation), MathF.Sin(rotation));
                float arrowLen = MathF.Max(16f, cam.ScreenLengthToWorld(26f));
                Vector2 tip = agentPos + heading * arrowLen;
                var headingColor = new Color(90, 220, 255, 170);
                float arrowThick = MathF.Max(1.4f, cam.ScreenLengthToWorld(2f));
                g.DrawLine(agentPos, tip, headingColor, arrowThick);
                g.FillCircle(tip, MathF.Max(1.6f, cam.ScreenLengthToWorld(2.6f)), headingColor);
            }
        }

        /// <summary>感知组件：视锥 + 听觉圈 + 最近已知/检测目标标记（Grid 存在时补画网格）。</summary>
        private static void DrawPerception(SpriteBatch spriteBatch, Camera2D cam, EditorScene scene, Node selected, ref NavGrid? gridDrawn)
        {
            AIPerceptionComponent? perception = selected.GetComponent<AIPerceptionComponent>();
            if (perception == null) return;
            using var g = DebugDraw.World(spriteBatch, cam);
            float thick = MathF.Max(1.2f, cam.ScreenLengthToWorld(1.6f));
            NavGrid? grid = perception.Grid;
            if (grid != null && !ReferenceEquals(grid, gridDrawn))
            {
                DrawGrid(g, grid, cam, faint: true);
                gridDrawn = grid;
            }
            Vector2 origin = selected.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            Vector2 facing = perception.FacingDirection;
            if (facing.LengthSquared() < 1e-6f) facing = Vector2.UnitX;
            else facing.Normalize();
            float visionRange = MathF.Max(0f, perception.VisionRange);
            float totalAngle = Math.Clamp(perception.VisionAngleDegrees, 0f, 360f);
            Color coneColor = perception.CanSeeTarget
                ? new Color(255, 200, 70, 225)
                : perception.HasTarget ? new Color(255, 160, 80, 200) : new Color(120, 220, 255, 180);
            if (visionRange > 0.01f && totalAngle > 0.01f)
            {
                float baseAngle = MathF.Atan2(facing.Y, facing.X);
                if (totalAngle >= 359.5f)
                {
                    g.DrawCircle(origin, visionRange, coneColor, thick, 48);
                }
                else
                {
                    float half = totalAngle * 0.5f * MathF.PI / 180f;
                    Vector2 left = origin + new Vector2(MathF.Cos(baseAngle - half), MathF.Sin(baseAngle - half)) * visionRange;
                    Vector2 right = origin + new Vector2(MathF.Cos(baseAngle + half), MathF.Sin(baseAngle + half)) * visionRange;
                    g.DrawLine(origin, left, coneColor, thick);
                    g.DrawLine(origin, right, coneColor, thick);
                    int segments = Math.Clamp((int)MathF.Ceiling(totalAngle / 10f), 2, 48);
                    Vector2 prev = left;
                    for (int i = 1; i <= segments; i++)
                    {
                        float angle = baseAngle - half + 2f * half * i / segments;
                        Vector2 point = origin + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * visionRange;
                        g.DrawLine(prev, point, coneColor, thick);
                        prev = point;
                    }
                }
            }
            float hearingRange = MathF.Max(0f, perception.HearingRange);
            if (hearingRange > 0.01f)
            {
                Color hearColor = perception.CanHearTarget
                    ? new Color(255, 170, 80, 200)
                    : new Color(150, 190, 255, 120);
                g.DrawCircle(origin, hearingRange, hearColor, thick, 48);
            }
            // 朝向箭头 + 中心点
            float arrowLen = MathF.Max(18f, MathF.Min(visionRange > 0.01f ? visionRange : 60f, cam.ScreenLengthToWorld(36f)));
            g.DrawLine(origin, origin + facing * arrowLen, coneColor, MathF.Max(1.4f, cam.ScreenLengthToWorld(2f)));
            g.FillCircle(origin, MathF.Max(2.5f, cam.ScreenLengthToWorld(4f)), coneColor);
            // 检测到的目标 / 最近已知目标位置
            Vector2 lastKnown = perception.LastKnownTargetPosition;
            if (perception.HasTarget && perception.DetectedTarget?.Transform is { } detectedTransform)
                lastKnown = detectedTransform.GetWorldPosition2D();
            if (lastKnown == Vector2.Zero && !perception.HasTarget
                && ResolveTargetNode(scene, selected, perception.TargetNode, perception.TargetNodeName, perception.TargetTag) is { } perceptionTarget
                && perceptionTarget.Transform != null)
            {
                // 编辑期未 Update：目标节点存在但尚未感知 —— 用淡色小标记提示目标位置（不表示已发现）。
                lastKnown = perceptionTarget.Transform.GetWorldPosition2D();
            }
            if (lastKnown != Vector2.Zero)
            {
                Color markColor = perception.CanSeeTarget ? new Color(255, 210, 80, 240) : new Color(255, 160, 80, 210);
                DrawRing(g, lastKnown, MathF.Max(4f, cam.ScreenLengthToWorld(7f)), markColor, thick);
                g.DrawLine(lastKnown + new Vector2(-1f, 0f) * 8f, lastKnown + new Vector2(1f, 0f) * 8f, markColor, thick);
                g.DrawLine(lastKnown + new Vector2(0f, -1f) * 8f, lastKnown + new Vector2(0f, 1f) * 8f, markColor, thick);
            }
        }

        /// <summary>状态机组件：节点上方状态牌（形状始终绘制；字体可用时叠加当前状态文字）。</summary>
        private static void DrawStateMachine(SpriteBatch spriteBatch, Camera2D cam, Node selected)
        {
            AIStateMachineComponent? fsm = selected.GetComponent<AIStateMachineComponent>();
            if (fsm == null) return;
            using var g = DebugDraw.World(spriteBatch, cam);
            float thick = MathF.Max(1.2f, cam.ScreenLengthToWorld(1.6f));
            Vector2 pos = selected.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            float onePx = MathF.Max(1e-4f, cam.ScreenLengthToWorld(1f));
            string stateName = fsm.CurrentState;
            string text = string.IsNullOrEmpty(stateName) ? "AI 状态机：无状态" : $"AI 状态机：{stateName}";
            var accent = new Color(110, 200, 255, 235);
            // 状态牌（世界空间尺寸按屏幕像素换算，缩放相机时观感稳定）
            IFont? font = GetLabelFont();
            // ★ 字号按屏幕像素恒定：世界空间字体在相机缩小时会小到不可读（实测 0.37 倍缩放时仅 ~5px 高）。
            //   LabelScale 放大绘制倍率，使文字在屏幕高度约 11px；badge 尺寸同步放大。
            const float LabelScale = 2.0f;
            float textW = 84f * onePx * LabelScale;
            float textH = 16f * onePx * LabelScale;
            if (font != null)
            {
                try
                {
                    Vector2 measured = font.MeasureString(text);
                    if (measured.X > 1f && measured.Y > 1f)
                    {
                        textW = measured.X * onePx * LabelScale;
                        textH = measured.Y * onePx * LabelScale;
                    }
                }
                catch (Exception ex)
                {
                    WarnOnce("状态牌字体", ex);
                }
            }
            float padX = 7f * onePx;
            float padY = 4f * onePx;
            Vector2 badgeSize = new(textW + padX * 2f, textH + padY * 2f);
            Vector2 badgeMin = new(pos.X - badgeSize.X * 0.5f, pos.Y - 26f * onePx - badgeSize.Y);
            g.FillRectangle(badgeMin, badgeSize, new Color(16, 20, 28, 215));
            g.DrawRectangle(badgeMin, badgeSize, accent, thick);
            // 指向节点的连接线 + 节点中心点
            g.DrawLine(new Vector2(pos.X, badgeMin.Y + badgeSize.Y), pos, accent, thick);
            g.FillCircle(pos, MathF.Max(2.5f, cam.ScreenLengthToWorld(4f)), accent);
            if (font != null)
            {
                g.DrawString(font, text, new Vector2(badgeMin.X + padX, badgeMin.Y + padY), new Color(232, 242, 255, 255),
                    0f, Vector2.Zero, new Vector2(LabelScale, LabelScale), SpriteEffects.None, 0f);
            }
            else
            {
                // 字体不可用：只画形状（牌内两条短横线示意有文本），不抛异常
                float lineY = badgeMin.Y + badgeSize.Y * 0.5f;
                g.DrawLine(new Vector2(badgeMin.X + padX, lineY), new Vector2(badgeMin.X + badgeSize.X - padX, lineY), accent, thick);
            }
        }

        /// <summary>绘制网格：阻挡格红填充 + 可走淡线（格太小时只画外框）+ 边框（世界坐标）。</summary>
        private static void DrawGrid(DebugDraw g, NavGrid grid, Camera2D cam, bool faint)
        {
            if (grid.Width <= 0 || grid.Height <= 0 || grid.CellSize <= 0f) return;
            float cell = grid.CellSize;
            float originX = grid.Origin.X;
            float originY = grid.Origin.Y;
            float worldW = grid.Width * cell;
            float worldH = grid.Height * cell;
            var blockColor = new Color(255, 70, 70, faint ? 36 : 66);
            for (int y = 0; y < grid.Height; y++)
            {
                float py = originY + y * cell;
                for (int x = 0; x < grid.Width; x++)
                {
                    if (grid.IsWalkable(x, y)) continue;
                    g.FillRectangle(new Vector2(originX + x * cell, py), new Vector2(cell, cell), blockColor);
                }
            }
            float thick = MathF.Max(1f, cam.ScreenLengthToWorld(faint ? 1.0f : 1.3f));
            float onePx = MathF.Max(1e-4f, cam.ScreenLengthToWorld(1f));
            var lineColor = faint ? new Color(130, 200, 255, 34) : new Color(130, 200, 255, 72);
            if (cell >= onePx * 5f)
            {
                for (int x = 0; x <= grid.Width; x++)
                {
                    float px = originX + x * cell;
                    g.DrawLine(px, originY, px, originY + worldH, lineColor, thick);
                }
                for (int y = 0; y <= grid.Height; y++)
                {
                    float py = originY + y * cell;
                    g.DrawLine(originX, py, originX + worldW, py, lineColor, thick);
                }
            }
            g.DrawRectangle(new Vector2(originX, originY), new Vector2(worldW, worldH),
                new Color(130, 200, 255, faint ? 100 : 165), thick);
        }

        /// <summary>
        /// 编辑态预览路径：用当前网格从起点到目标现算一条 A* 路径（仅用于叠加层绘制，不写入组件/文档）。
        /// 参数与 <c>ChaseAgent</c> 默认一致（AllowPartialPath=true, SmoothPath=true）；失败返回 null（不抛异常）。
        /// 单条目缓存：网格实例/版本、起点、目标都不变时直接复用上次结果。
        /// </summary>
        private static NavPath? GetPreviewPath(NavGrid grid, Vector2 start, Vector2 goal)
        {
            if (ReferenceEquals(_previewGrid, grid) && _previewGridVersion == grid.Version
                && _previewStart == start && _previewTarget == goal)
            {
                return _previewPath;
            }
            _previewGrid = grid;
            _previewGridVersion = grid.Version;
            _previewStart = start;
            _previewTarget = goal;
            try
            {
                _previewPath = AStarPathfinder.FindPath(grid, start, goal, PreviewPathOptions);
            }
            catch (Exception ex)
            {
                WarnOnce("预览路径", ex);
                _previewPath = null;
            }
            return _previewPath;
        }

        /// <summary>预览路径寻路选项（只读使用，等价 ChaseAgent 默认：允许部分路径 + 平滑）。</summary>
        private static readonly PathfindingOptions PreviewPathOptions = new()
        {
            AllowPartialPath = true,
            SmoothPath = true,
        };

        /// <summary>绘制路径折线 + 路点圆点（世界坐标）。</summary>
        private static void DrawPath(DebugDraw g, IReadOnlyList<Vector2> points, Color color, float thickness)
        {
            if (points == null || points.Count == 0) return;
            if (points.Count == 1)
            {
                g.FillCircle(points[0], thickness * 1.3f, color);
                return;
            }
            for (int i = 1; i < points.Count; i++)
                g.DrawLine(points[i - 1], points[i], color, thickness);
            float dotRadius = thickness * 1.25f;
            for (int i = 0; i < points.Count; i++)
                g.FillCircle(points[i], dotRadius, color);
        }

        /// <summary>圆环标记（外环 + 中心实心点）。</summary>
        private static void DrawRing(DebugDraw g, Vector2 center, float radius, Color color, float thickness)
        {
            g.DrawCircle(center, radius, color, thickness, 24);
            g.FillCircle(center, MathF.Max(1.6f, radius * 0.34f), color);
        }

        /// <summary>
        /// 编辑期目标解析（与运行时同规则）：显式 <paramref name="explicitTarget"/> 优先；否则按
        /// <paramref name="targetName"/>（节点 Name）或 <paramref name="targetTag"/>（Node.Tag）匹配当前场景节点，多个候选取离自身最近者。
        /// </summary>
        private static Node? ResolveTargetNode(EditorScene scene, Node self, Node? explicitTarget, string? targetName, string? targetTag)
        {
            if (explicitTarget != null) return explicitTarget;
            bool hasName = !string.IsNullOrEmpty(targetName);
            bool hasTag = !string.IsNullOrEmpty(targetTag);
            if (!hasName && !hasTag) return null;
            Vector2 selfPos = self.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            Node? best = null;
            float bestDistSq = float.MaxValue;
            foreach (Node node in StoneEngine.Scene.EnumerateAllNodesRecursive(scene))
            {
                if (ReferenceEquals(node, self)) continue;
                bool nameMatch = hasName && string.Equals(node.Name, targetName, StringComparison.Ordinal);
                bool tagMatch = !nameMatch && hasTag && string.Equals(node.Tag?.ToString(), targetTag, StringComparison.Ordinal);
                if (!nameMatch && !tagMatch) continue;
                Vector2 pos = node.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
                float distSq = Vector2.DistanceSquared(selfPos, pos);
                if (best == null || distSq < bestDistSq)
                {
                    best = node;
                    bestDistSq = distSq;
                }
            }
            return best;
        }

        /// <summary>状态牌字体（惰性加载内置思源黑体；失败返回 null ⇒ 退化为纯形状，不抛异常）。</summary>
        private static IFont? GetLabelFont()
        {
            if (_labelFontTried) return _labelFont;
            _labelFontTried = true;
            try
            {
                _labelFont = FontLoader.GetSharedBuiltinFont(14f);
            }
            catch (Exception ex)
            {
                WarnOnce("状态牌字体加载", ex);
                _labelFont = null;
            }
            return _labelFont;
        }

        // ==================== 运行时 AI 调试叠加实现（见上方 DrawRuntime / 诊断属性） ====================

        // ==================== F6 运行时 AI 调试叠加（T13） ====================
        // 与编辑态 Draw 分离：编辑态读组件 + 预览 A*（只读）；运行期这里只读组件「真实运行状态」：
        //   ChaseAgentComponent.CurrentPath / Mode / Agent、AIPerceptionComponent.CanSeeTarget / CanHearTarget /
        //   DetectedTarget / LastKnownTargetPosition、AIStateMachineComponent.CurrentState / Blackboard。
        // 不写入任何组件、不触发寻路/预览 A*、不修改场景；绘制仍在视口 RT 内（EditorApp 的 Rendered 播放分支调用）。

        /// <summary>状态牌最多显示的黑板参数项数（Bool/数值；按黑板内部顺序取）。</summary>
        private const int RuntimeMaxBlackboardItems = 3;

        // ---- 诊断（供 editor-qa 自检断言；语义见各属性注释）----
        private static int _runtimeDrawFrames;
        private static int _runtimeNodesDrawn;
        private static bool _runtimeAutoAll;
        private static string? _runtimeSelectedNodeName;
        private static string? _lastRuntimeStateBadge;
        private static string? _lastRuntimeChaseBadge;
        private static string[] _runtimeDrawnNodeNames = Array.Empty<string>();
        private static int _runtimePathsDrawn;
        private static int _runtimeChaseDrawn;
        private static int _runtimePerceptionDrawn;
        private static int _runtimeStateMachineDrawn;
        private static int _runtimeCanSeeCount;
        private static int _runtimeCanHearCount;
        private static int _runtimeGridsDrawn;

        // ---- 每帧复用缓冲（避免每帧分配；仅运行时叠加使用）----
        private static readonly List<string> RuntimeNodeNamesBuffer = new();
        private static readonly HashSet<Guid> RuntimeNodeGuidsSeen = new();
        private static readonly HashSet<string> RuntimeGridKeysSeen = new(StringComparer.Ordinal);
        private static int RuntimeGridDrawCount;
        private static readonly List<string> RuntimeBadgeText = new();
        private static readonly List<Color> RuntimeBadgeColors = new();
        private static readonly float[] RuntimeBadgeWidths = new float[8];
        private static readonly float[] RuntimeBadgeHeights = new float[8];

        /// <summary>本次 F6 播放会话中运行时 AI 叠加实际执行绘制的帧数（有活动相机且 <c>Flags.ShowAIDebug=true</c> 才自增）。</summary>
        public static int RuntimeDrawFrames => _runtimeDrawFrames;

        /// <summary>最近一帧绘制的 AI 节点数（至少绘制了一个「启用」AI 组件的节点）。关闭开关/无相机/无 AI 节点时为 0。</summary>
        public static int RuntimeNodesDrawn => _runtimeNodesDrawn;

        /// <summary>最近一帧是否走「全量回退」（未选中 / 选中非 AI / 选中 Guid 在运行场景映射失败）；仅选中 AI 节点或未绘制时为 false。</summary>
        public static bool RuntimeAutoAll => _runtimeAutoAll;

        /// <summary>最近一帧按「仅选中」绘制时的运行时节点名（映射命中且带 AI 组件）；全量回退/未绘制为 null。</summary>
        public static string? RuntimeSelectedNodeName => _runtimeSelectedNodeName;

        /// <summary>最近一帧绘制的节点名（前序、按 Guid 去重；数组快照，每帧替换引用）。</summary>
        public static IReadOnlyList<string> RuntimeDrawnNodeNames => _runtimeDrawnNodeNames;

        /// <summary>最近一帧最后一个状态牌的单行文本（<c>状态: X | 键=值; 键=值 | 追击: Mode 距离 N</c>，段间 <c>" | "</c>、黑板项间 <c>"; "</c>；无则 null）。</summary>
        public static string? LastRuntimeStateBadge => _lastRuntimeStateBadge;

        /// <summary>最近一帧最后一个追击行文本（<c>追击: Mode 距离 N</c>；无则 null）。</summary>
        public static string? LastRuntimeChaseBadge => _lastRuntimeChaseBadge;

        /// <summary>最近一帧绘制的真实路径数（<c>ChaseAgent.CurrentPath</c> 成功且至少 1 个点）。</summary>
        public static int RuntimePathsDrawn => _runtimePathsDrawn;

        /// <summary>最近一帧绘制了启用 <see cref="ChaseAgentComponent"/> 的节点数。</summary>
        public static int RuntimeChaseDrawn => _runtimeChaseDrawn;

        /// <summary>最近一帧绘制了启用 <see cref="AIPerceptionComponent"/> 的节点数。</summary>
        public static int RuntimePerceptionDrawn => _runtimePerceptionDrawn;

        /// <summary>最近一帧绘制了启用 <see cref="AIStateMachineComponent"/> 的节点数。</summary>
        public static int RuntimeStateMachineDrawn => _runtimeStateMachineDrawn;

        /// <summary>最近一帧绘制节点中 <c>CanSeeTarget == true</c> 的节点数。</summary>
        public static int RuntimeCanSeeCount => _runtimeCanSeeCount;

        /// <summary>最近一帧绘制节点中 <c>CanHearTarget == true</c> 的节点数。</summary>
        public static int RuntimeCanHearCount => _runtimeCanHearCount;

        /// <summary>最近一帧实际画过的不同 <see cref="NavGrid"/> 数（同帧同一网格只画一次）。</summary>
        public static int RuntimeGridsDrawn => _runtimeGridsDrawn;

        /// <summary>运行时 AI 叠加诊断快照（不可变值拷贝，供自检一次性断言）。</summary>
        public sealed class RuntimeAIDebugStats
        {
            /// <summary>本次播放会话累计绘制帧数（同 <see cref="RuntimeDrawFrames"/>）。</summary>
            public int DrawFrames { get; init; }
            /// <summary>最近一帧绘制节点数（同 <see cref="RuntimeNodesDrawn"/>）。</summary>
            public int NodesDrawn { get; init; }
            /// <summary>最近一帧是否全量回退（同 <see cref="RuntimeAutoAll"/>）。</summary>
            public bool AutoAll { get; init; }
            /// <summary>最近一帧仅选中绘制时的节点名（同 <see cref="RuntimeSelectedNodeName"/>）。</summary>
            public string? SelectedNodeName { get; init; }
            /// <summary>最近一帧绘制节点名快照。</summary>
            public IReadOnlyList<string> DrawnNodeNames { get; init; } = Array.Empty<string>();
            /// <summary>最近一帧最后一个状态牌文本（同 <see cref="LastRuntimeStateBadge"/>）。</summary>
            public string? StateBadge { get; init; }
            /// <summary>最近一帧最后一个追击行文本（同 <see cref="LastRuntimeChaseBadge"/>）。</summary>
            public string? ChaseBadge { get; init; }
            /// <summary>最近一帧真实路径绘制数。</summary>
            public int PathsDrawn { get; init; }
            /// <summary>最近一帧追击节点数。</summary>
            public int ChaseDrawn { get; init; }
            /// <summary>最近一帧感知节点数。</summary>
            public int PerceptionDrawn { get; init; }
            /// <summary>最近一帧状态机节点数。</summary>
            public int StateMachineDrawn { get; init; }
            /// <summary>最近一帧看见目标的节点数。</summary>
            public int CanSeeCount { get; init; }
            /// <summary>最近一帧听见目标的节点数。</summary>
            public int CanHearCount { get; init; }
            /// <summary>最近一帧不同网格绘制数。</summary>
            public int GridsDrawn { get; init; }
        }

        /// <summary>当前运行时 AI 叠加诊断快照（每次访问生成新对象；<see cref="RuntimeAIDebugStats.DrawnNodeNames"/> 为数组快照）。</summary>
        public static RuntimeAIDebugStats RuntimeStats => new()
        {
            DrawFrames = _runtimeDrawFrames,
            NodesDrawn = _runtimeNodesDrawn,
            AutoAll = _runtimeAutoAll,
            SelectedNodeName = _runtimeSelectedNodeName,
            DrawnNodeNames = _runtimeDrawnNodeNames,
            StateBadge = _lastRuntimeStateBadge,
            ChaseBadge = _lastRuntimeChaseBadge,
            PathsDrawn = _runtimePathsDrawn,
            ChaseDrawn = _runtimeChaseDrawn,
            PerceptionDrawn = _runtimePerceptionDrawn,
            StateMachineDrawn = _runtimeStateMachineDrawn,
            CanSeeCount = _runtimeCanSeeCount,
            CanHearCount = _runtimeCanHearCount,
            GridsDrawn = _runtimeGridsDrawn,
        };

        /// <summary>
        /// 清零全部运行时叠加诊断（含 <see cref="RuntimeDrawFrames"/> 与「最近一帧」字段）。
        /// <c>StartPlay()</c> 成功进入播放时自动调用一次；自检也可在 StartPlay 前手动调用。
        /// </summary>
        public static void ResetRuntimeStats()
        {
            _runtimeDrawFrames = 0;
            MarkRuntimeOverlayInactive();
        }

        /// <summary>
        /// 清零「最近一帧」诊断（节点数/选中名/徽标/各分项计数），保留累计 <see cref="RuntimeDrawFrames"/>。
        /// 用于关闭 <c>ShowAIDebug</c>、无活动相机等「本帧未绘制」的情况，便于自检断言「关掉后不再绘制」。
        /// </summary>
        private static void MarkRuntimeOverlayInactive()
        {
            _runtimeNodesDrawn = 0;
            _runtimeAutoAll = false;
            _runtimeSelectedNodeName = null;
            _lastRuntimeStateBadge = null;
            _lastRuntimeChaseBadge = null;
            _runtimeDrawnNodeNames = Array.Empty<string>();
            _runtimePathsDrawn = 0;
            _runtimeChaseDrawn = 0;
            _runtimePerceptionDrawn = 0;
            _runtimeStateMachineDrawn = 0;
            _runtimeCanSeeCount = 0;
            _runtimeCanHearCount = 0;
            _runtimeGridsDrawn = 0;
        }

        /// <summary>
        /// F6 视口预览（<c>IsPlaying</c>）运行时 AI 调试叠加：由 <c>EditorApp</c> 的 <c>Rendered</c> 播放分支
        /// 在视口 RT 内、viewport-shot 保存之前每帧调用；本方法永不抛出（异常按作用域只警告一次）。
        /// <para>
        /// 节点选择：编辑选中节点（<see cref="EditorApp.SelectedNodeGuid"/>）按 <b>Guid</b> 映射到运行节点；
        /// 映射命中且该节点带 AI 组件 ⇒ 只画该节点；未选中 / 选中非 AI / 映射失败 ⇒ 自动画全部带 AI 组件的运行节点
        /// （遍历 <see cref="EditorApp.EnumerateRuntimeScenes"/>，子场景按 Guid 去重；同帧同一网格只画一次）。
        /// </para>
        /// <para>
        /// 关闭 <c>Flags.ShowAIDebug</c> 或无运行活动相机时不画任何图形、不抛异常，只清零「最近一帧」诊断
        /// （<see cref="RuntimeDrawFrames"/> 不增且保留）。编辑态行为不受影响（仍走 <see cref="Draw"/> 的只读预览路径）。
        /// </para>
        /// </summary>
        public static void DrawRuntime(EditorApp app, SpriteBatch spriteBatch)
        {
            if (app == null) return;
            // 关闭开关：不画任何图形；清零「最近一帧」诊断（RuntimeDrawFrames 不增、保留）。
            if (!app.Flags.ShowAIDebug)
            {
                MarkRuntimeOverlayInactive();
                return;
            }
            // 活动相机 = 运行期相机栈当前相机（F6 时 Scenes 指向播放栈）；无相机不画不崩。
            Camera2D? cam = app.Scenes?.ActiveCamera as Camera2D;
            if (cam == null)
            {
                MarkRuntimeOverlayInactive();
                return;
            }

            RuntimeNodeNamesBuffer.Clear();
            RuntimeNodeGuidsSeen.Clear();
            RuntimeGridKeysSeen.Clear();
            RuntimeGridDrawCount = 0;
            int nodesDrawn = 0, pathsDrawn = 0, chaseDrawn = 0, perceptionDrawn = 0, stateMachineDrawn = 0;
            int canSee = 0, canHear = 0;
            string? lastBadge = null, lastChaseBadge = null;
            Node? selected = null;
            bool autoAll = false;
            try
            {
                if (app.SelectedNodeGuid is Guid selectedGuid && selectedGuid != Guid.Empty)
                {
                    Node? mapped = app.FindRuntimeNode(selectedGuid);
                    if (mapped != null && EditorApp.HasAIComponent(mapped)) selected = mapped;
                }
                autoAll = selected == null;
                if (selected != null)
                {
                    // 仅选中：编辑选中节点按 Guid 映射到带 AI 组件的运行节点。
                    if (DrawRuntimeNode(spriteBatch, cam, selected, ref lastBadge, ref lastChaseBadge,
                            ref pathsDrawn, ref chaseDrawn, ref perceptionDrawn, ref stateMachineDrawn, ref canSee, ref canHear))
                    {
                        nodesDrawn++;
                        RuntimeNodeNamesBuffer.Add(selected.Name);
                    }
                }
                else
                {
                    // 全量回退：所有带 AI 组件的运行节点（遍历全部已装配场景；子场景节点按 Guid 去重）。
                    foreach (Scene scene in app.EnumerateRuntimeScenes())
                    {
                        if (scene == null) continue;
                        foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
                        {
                            if (node == null || node.IsNodeDisposed || !EditorApp.HasAIComponent(node)) continue;
                            if (!RuntimeNodeGuidsSeen.Add(node.Guid)) continue;
                            if (DrawRuntimeNode(spriteBatch, cam, node, ref lastBadge, ref lastChaseBadge,
                                    ref pathsDrawn, ref chaseDrawn, ref perceptionDrawn, ref stateMachineDrawn, ref canSee, ref canHear))
                            {
                                nodesDrawn++;
                                RuntimeNodeNamesBuffer.Add(node.Name);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                WarnOnce("运行期叠加", ex);
            }

            _runtimeDrawFrames++;
            _runtimeNodesDrawn = nodesDrawn;
            _runtimeAutoAll = autoAll;
            _runtimeSelectedNodeName = selected?.Name;
            _runtimeDrawnNodeNames = RuntimeNodeNamesBuffer.Count == 0 ? Array.Empty<string>() : RuntimeNodeNamesBuffer.ToArray();
            _lastRuntimeStateBadge = lastBadge;
            _lastRuntimeChaseBadge = lastChaseBadge;
            _runtimePathsDrawn = pathsDrawn;
            _runtimeChaseDrawn = chaseDrawn;
            _runtimePerceptionDrawn = perceptionDrawn;
            _runtimeStateMachineDrawn = stateMachineDrawn;
            _runtimeCanSeeCount = canSee;
            _runtimeCanHearCount = canHear;
            _runtimeGridsDrawn = RuntimeGridDrawCount;
        }

        /// <summary>
        /// 绘制单个运行节点的 AI 叠加（按启用的组件分别绘制）：追击（网格/真实路径/agent/目标）、
        /// 感知（视锥/听觉圈/检测目标）、状态机（状态牌 + 关键黑板值 + 追击模式/距离）。
        /// 返回是否至少绘制了一个组件；分项计数经 ref 累加。
        /// </summary>
        private static bool DrawRuntimeNode(
            SpriteBatch spriteBatch, Camera2D cam, Node node,
            ref string? lastBadge, ref string? lastChaseBadge,
            ref int pathsDrawn, ref int chaseDrawn, ref int perceptionDrawn, ref int stateMachineDrawn,
            ref int canSee, ref int canHear)
        {
            if (node == null || node.IsNodeDisposed) return false;
            ChaseAgentComponent? chase = node.GetComponent<ChaseAgentComponent>();
            AIPerceptionComponent? perception = node.GetComponent<AIPerceptionComponent>();
            AIStateMachineComponent? fsm = node.GetComponent<AIStateMachineComponent>();
            Vector2 nodePos = node.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            bool drewAny = false;
            string? chaseLine = null;
            string? stateLine = null;
            string? bbLine = null;

            // —— 追击：网格（同帧同网格只画一次）+ 真实路径 + agent（真实位置/速度）+ 目标 + 模式/距离 ——
            if (chase != null && chase.Enabled)
            {
                try
                {
                    chaseLine = DrawRuntimeChase(spriteBatch, cam, node, nodePos, chase, ref pathsDrawn);
                    chaseDrawn++;
                    drewAny = true;
                    lastChaseBadge = chaseLine;
                }
                catch (Exception ex)
                {
                    WarnOnce("运行期追击", ex);
                }
            }

            // —— 感知：视锥 + 听觉圈 + 真实检测/最近已知目标（运行期不回退编辑态目标解析）——
            if (perception != null && perception.Enabled)
            {
                try
                {
                    DrawRuntimePerception(spriteBatch, cam, nodePos, perception);
                    perceptionDrawn++;
                    if (perception.CanSeeTarget) canSee++;
                    if (perception.CanHearTarget) canHear++;
                    drewAny = true;
                }
                catch (Exception ex)
                {
                    WarnOnce("运行期感知", ex);
                }
            }

            // —— 状态机：当前状态 + 关键黑板值（≤3 项 Bool/数值）——
            if (fsm != null && fsm.Enabled)
            {
                try
                {
                    string state = fsm.CurrentState;
                    stateLine = string.IsNullOrEmpty(state) ? "状态: 无状态" : $"状态: {state}";
                    bbLine = BuildBlackboardSummary(fsm.Blackboard);
                    stateMachineDrawn++;
                    drewAny = true;
                }
                catch (Exception ex)
                {
                    WarnOnce("运行期状态机", ex);
                }
            }

            // —— 状态牌（合并：状态 / 黑板值 / 追击模式与距离；画在节点上方）——
            if (stateLine != null || bbLine != null || chaseLine != null)
            {
                try
                {
                    Color accent = stateLine != null
                        ? new Color(110, 200, 255, 235)
                        : chaseLine != null ? new Color(90, 220, 255, 235) : new Color(255, 190, 80, 235);
                    lastBadge = DrawRuntimeBadge(spriteBatch, cam, nodePos, stateLine, bbLine, chaseLine, accent);
                }
                catch (Exception ex)
                {
                    WarnOnce("运行期状态牌", ex);
                }
            }
            return drewAny;
        }

        /// <summary>
        /// 运行期追击绘制：网格（同帧同网格只画一次）+ 真实路径（<see cref="ChaseAgentComponent.CurrentPath"/>，部分路径用橙色）+
        /// agent（真实 <see cref="ChaseAgent.Position"/> + 速度箭头）+ 目标环/连线 + 到目标距离。
        /// 返回追击诊断行（<c>追击: Mode 距离 N</c>）；不修改任何组件/Agent 状态。
        /// </summary>
        private static string DrawRuntimeChase(SpriteBatch spriteBatch, Camera2D cam, Node node, Vector2 nodePos,
            ChaseAgentComponent chase, ref int pathsDrawn)
        {
            ChaseAgent? agent = chase.Agent;
            NavGrid? grid = chase.Grid;
            Vector2 agentPos = agent != null ? agent.Position : nodePos;
            // 组件首帧尚未 Update 时 Agent.Position 可能仍为默认零值（节点世界坐标非零）⇒ 回退节点位置。
            if (agentPos == Vector2.Zero && nodePos != Vector2.Zero) agentPos = nodePos;
            Vector2 targetPos = Vector2.Zero;
            bool hasTarget = false;
            if (chase.ResolvedTarget?.Transform is { } resolvedTransform)
            {
                targetPos = resolvedTransform.GetWorldPosition2D();
                hasTarget = true;
            }
            else if (chase.TargetNode?.Transform is { } explicitTransform)
            {
                targetPos = explicitTransform.GetWorldPosition2D();
                hasTarget = true;
            }
            else if (agent != null && agent.LastKnownTargetPosition != Vector2.Zero)
            {
                targetPos = agent.LastKnownTargetPosition;
                hasTarget = true;
            }
            float distance = hasTarget ? Vector2.Distance(agentPos, targetPos) : chase.LastStep.DistanceToTarget;
            ChaseMode mode = chase.Mode;
            // 真实路径：Agent.CurrentPath（直接追击/到点/空闲/无路时为 null）；不回退编辑期预览 A*。
            NavPath? path = chase.CurrentPath;

            using var g = DebugDraw.World(spriteBatch, cam);
            float thick = MathF.Max(1.2f, cam.ScreenLengthToWorld(1.6f));
            if (grid != null && TryMarkGridDrawn(chase.NavGridAsset, grid))
                DrawGrid(g, grid, cam, faint: false);
            if (path != null && path.Success && path.Points.Count > 0)
            {
                bool partial = path.IsPartial || path.Status == NavPathStatus.Partial;
                Color pathColor = partial ? new Color(255, 190, 80, 235) : new Color(80, 220, 255, 235);
                DrawPath(g, path.Points, pathColor, MathF.Max(1.6f, cam.ScreenLengthToWorld(2.2f)));
                pathsDrawn++;
            }
            if (hasTarget)
            {
                g.DrawLine(agentPos, targetPos, new Color(255, 255, 255, 46), MathF.Max(1f, cam.ScreenLengthToWorld(1.1f)));
                DrawRing(g, targetPos, MathF.Max(4f, cam.ScreenLengthToWorld(7f)), new Color(255, 170, 60, 240), thick);
            }
            // agent：实心圆 + 速度箭头（长度按真实速度比例，最多约 40 屏幕像素）
            float agentRadius = MathF.Max(4f, cam.ScreenLengthToWorld(7f));
            g.FillCircle(agentPos, agentRadius, new Color(90, 220, 255, 235));
            g.DrawCircle(agentPos, agentRadius, new Color(255, 255, 255, 230), thick, 24);
            bool drewVelocity = false;
            if (agent != null)
            {
                Vector2 velocity = agent.Velocity;
                if (velocity.LengthSquared() > 1f)
                {
                    float maxArrow = MathF.Max(18f, cam.ScreenLengthToWorld(40f));
                    float arrowLen = MathF.Min(maxArrow, velocity.Length() * 0.35f);
                    Vector2 dir = Vector2.Normalize(velocity);
                    Vector2 tip = agentPos + dir * arrowLen;
                    g.DrawLine(agentPos, tip, new Color(90, 220, 255, 240), MathF.Max(1.4f, cam.ScreenLengthToWorld(2f)));
                    g.FillCircle(tip, MathF.Max(1.8f, cam.ScreenLengthToWorld(3f)), new Color(90, 220, 255, 240));
                    drewVelocity = true;
                }
            }
            if (!drewVelocity && node.Transform != null)
            {
                // 速度≈0（到点 / 尚未起步 / NoPath 停住）：用节点朝向画短箭头，保证 agent 标记可辨。
                float rotation = node.Transform.GetWorldRotation2D();
                var heading = new Vector2(MathF.Cos(rotation), MathF.Sin(rotation));
                float arrowLen = MathF.Max(16f, cam.ScreenLengthToWorld(26f));
                Vector2 tip = agentPos + heading * arrowLen;
                var headingColor = new Color(90, 220, 255, 170);
                float arrowThick = MathF.Max(1.4f, cam.ScreenLengthToWorld(2f));
                g.DrawLine(agentPos, tip, headingColor, arrowThick);
                g.FillCircle(tip, MathF.Max(1.6f, cam.ScreenLengthToWorld(2.6f)), headingColor);
            }
            return FormattableString.Invariant($"追击: {mode} 距离 {distance:0.0}");
        }

        /// <summary>
        /// 运行期感知绘制：视锥（总视锥角，朝真实 <see cref="AIPerceptionComponent.FacingDirection"/>）、听觉圈、
        /// 检测/最近已知目标标记；网格同帧只画一次。颜色按真实 <c>CanSeeTarget</c> / <c>CanHearTarget</c> / <c>HasTarget</c>。
        /// </summary>
        private static void DrawRuntimePerception(SpriteBatch spriteBatch, Camera2D cam, Vector2 origin, AIPerceptionComponent perception)
        {
            using var g = DebugDraw.World(spriteBatch, cam);
            float thick = MathF.Max(1.2f, cam.ScreenLengthToWorld(1.6f));
            NavGrid? grid = perception.Grid;
            if (grid != null && TryMarkGridDrawn(perception.NavGridAsset, grid))
                DrawGrid(g, grid, cam, faint: true);
            Vector2 facing = perception.FacingDirection;
            if (facing.LengthSquared() < 1e-6f) facing = Vector2.UnitX;
            else facing.Normalize();
            float visionRange = MathF.Max(0f, perception.VisionRange);
            float totalAngle = Math.Clamp(perception.VisionAngleDegrees, 0f, 360f);
            Color coneColor = perception.CanSeeTarget
                ? new Color(255, 200, 70, 225)
                : perception.HasTarget ? new Color(255, 160, 80, 200) : new Color(120, 220, 255, 180);
            if (visionRange > 0.01f && totalAngle > 0.01f)
            {
                float baseAngle = MathF.Atan2(facing.Y, facing.X);
                if (totalAngle >= 359.5f)
                {
                    g.DrawCircle(origin, visionRange, coneColor, thick, 48);
                }
                else
                {
                    float half = totalAngle * 0.5f * MathF.PI / 180f;
                    Vector2 left = origin + new Vector2(MathF.Cos(baseAngle - half), MathF.Sin(baseAngle - half)) * visionRange;
                    Vector2 right = origin + new Vector2(MathF.Cos(baseAngle + half), MathF.Sin(baseAngle + half)) * visionRange;
                    g.DrawLine(origin, left, coneColor, thick);
                    g.DrawLine(origin, right, coneColor, thick);
                    int segments = Math.Clamp((int)MathF.Ceiling(totalAngle / 10f), 2, 48);
                    Vector2 prev = left;
                    for (int i = 1; i <= segments; i++)
                    {
                        float angle = baseAngle - half + 2f * half * i / segments;
                        Vector2 point = origin + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * visionRange;
                        g.DrawLine(prev, point, coneColor, thick);
                        prev = point;
                    }
                }
            }
            float hearingRange = MathF.Max(0f, perception.HearingRange);
            if (hearingRange > 0.01f)
            {
                Color hearColor = perception.CanHearTarget
                    ? new Color(255, 170, 80, 200)
                    : new Color(150, 190, 255, 120);
                g.DrawCircle(origin, hearingRange, hearColor, thick, 48);
            }
            // 朝向箭头 + 中心点
            float arrowLen = MathF.Max(18f, MathF.Min(visionRange > 0.01f ? visionRange : 60f, cam.ScreenLengthToWorld(36f)));
            g.DrawLine(origin, origin + facing * arrowLen, coneColor, MathF.Max(1.4f, cam.ScreenLengthToWorld(2f)));
            g.FillCircle(origin, MathF.Max(2.5f, cam.ScreenLengthToWorld(4f)), coneColor);
            // 检测到的目标 / 最近已知目标（只用组件真实结果）
            Vector2 lastKnown = perception.LastKnownTargetPosition;
            if (perception.HasTarget && perception.DetectedTarget?.Transform is { } detectedTransform)
                lastKnown = detectedTransform.GetWorldPosition2D();
            if (lastKnown != Vector2.Zero)
            {
                Color markColor = perception.CanSeeTarget ? new Color(255, 210, 80, 240) : new Color(255, 160, 80, 210);
                DrawRing(g, lastKnown, MathF.Max(4f, cam.ScreenLengthToWorld(7f)), markColor, thick);
                g.DrawLine(lastKnown + new Vector2(-8f, 0f), lastKnown + new Vector2(8f, 0f), markColor, thick);
                g.DrawLine(lastKnown + new Vector2(0f, -8f), lastKnown + new Vector2(0f, 8f), markColor, thick);
            }
        }

        /// <summary>
        /// 同帧网格去重：同一 NavGrid 实例或同一资产名（chase/perception 各自从同一 .ainav 装载会得到不同实例）只画一次。
        /// 返回 true = 本帧首次遇到该网格，调用方应绘制。
        /// </summary>
        private static bool TryMarkGridDrawn(string? assetName, NavGrid grid)
        {
            string refKey = "ref:" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(grid).ToString(CultureInfo.InvariantCulture);
            if (RuntimeGridKeysSeen.Contains(refKey)) return false;
            string? assetKey = string.IsNullOrEmpty(assetName) ? null : "asset:" + assetName;
            if (assetKey != null && RuntimeGridKeysSeen.Contains(assetKey)) return false;
            RuntimeGridKeysSeen.Add(refKey);
            if (assetKey != null) RuntimeGridKeysSeen.Add(assetKey);
            RuntimeGridDrawCount++;
            return true;
        }

        /// <summary>
        /// 从运行时黑板提取最多 <see cref="RuntimeMaxBlackboardItems"/> 个 Bool/数值项，组成状态牌第二行
        /// （如 <c>targetVisible=true; targetDistance=2.35</c>，项间以 <c>"; "</c> 分隔）。按黑板内部顺序（= 参数声明/写入顺序）取，
        /// 字符串/对象等非 Bool/数值项跳过；无可用项返回 null。
        /// </summary>
        private static string? BuildBlackboardSummary(Blackboard? board)
        {
            if (board == null || board.Values.Count == 0) return null;
            var items = new List<string>(RuntimeMaxBlackboardItems);
            foreach (KeyValuePair<string, object?> pair in board.Values)
            {
                string? text = FormatBlackboardValue(pair.Value);
                if (text == null) continue;
                items.Add(pair.Key + "=" + text);
                if (items.Count >= RuntimeMaxBlackboardItems) break;
            }
            return items.Count == 0 ? null : string.Join("; ", items);
        }

        /// <summary>黑板值 → 状态牌显示文本（Bool 用 true/false；浮点保留最多 2 位小数；其余数值 InvariantCulture）；非 Bool/数值返回 null。</summary>
        private static string? FormatBlackboardValue(object? value)
        {
            switch (value)
            {
                case bool b: return b ? "true" : "false";
                case float f: return float.IsFinite(f) ? f.ToString("0.##", CultureInfo.InvariantCulture) : null;
                case double d: return double.IsFinite(d) ? d.ToString("0.##", CultureInfo.InvariantCulture) : null;
                case decimal m: return m.ToString("0.##", CultureInfo.InvariantCulture);
                case int i: return i.ToString(CultureInfo.InvariantCulture);
                case long l: return l.ToString(CultureInfo.InvariantCulture);
                case short s: return s.ToString(CultureInfo.InvariantCulture);
                case byte by: return by.ToString(CultureInfo.InvariantCulture);
                case sbyte sb: return sb.ToString(CultureInfo.InvariantCulture);
                case uint ui: return ui.ToString(CultureInfo.InvariantCulture);
                case ulong ul: return ul.ToString(CultureInfo.InvariantCulture);
                case ushort us: return us.ToString(CultureInfo.InvariantCulture);
                default: return null;
            }
        }

        /// <summary>
        /// 运行时状态牌：把 状态 / 关键黑板值 / 追击模式与距离 合并成一个多行徽标（节点上方，世界空间尺寸按屏幕像素恒定）。
        /// 返回单行诊断文本（<c>" | "</c> 连接，供自检断言）；字体不可用时每行退化为短横线，不抛异常。
        /// </summary>
        private static string? DrawRuntimeBadge(SpriteBatch spriteBatch, Camera2D cam, Vector2 nodePos,
            string? stateLine, string? bbLine, string? chaseLine, Color accent)
        {
            RuntimeBadgeText.Clear();
            RuntimeBadgeColors.Clear();
            if (!string.IsNullOrEmpty(stateLine))
            {
                RuntimeBadgeText.Add(stateLine!);
                RuntimeBadgeColors.Add(new Color(232, 242, 255, 255));
            }
            if (!string.IsNullOrEmpty(bbLine))
            {
                RuntimeBadgeText.Add(bbLine!);
                RuntimeBadgeColors.Add(new Color(255, 230, 150, 255));
            }
            if (!string.IsNullOrEmpty(chaseLine))
            {
                RuntimeBadgeText.Add(chaseLine!);
                RuntimeBadgeColors.Add(new Color(150, 232, 255, 255));
            }
            int lineCount = RuntimeBadgeText.Count;
            if (lineCount == 0) return null;
            if (lineCount > RuntimeBadgeWidths.Length) lineCount = RuntimeBadgeWidths.Length;
            string singleLine = string.Join(" | ", RuntimeBadgeText);

            using var g = DebugDraw.World(spriteBatch, cam);
            float onePx = MathF.Max(1e-4f, cam.ScreenLengthToWorld(1f));
            float thick = MathF.Max(1.2f, cam.ScreenLengthToWorld(1.6f));
            const float LabelScale = 2.0f;
            float padX = 7f * onePx;
            float padY = 4f * onePx;
            float lineGap = 3f * onePx;
            IFont? font = GetLabelFont();
            float textW = 0f;
            for (int i = 0; i < lineCount; i++)
            {
                float w = 84f, h = 16f;
                if (font != null)
                {
                    try
                    {
                        Vector2 measured = font.MeasureString(RuntimeBadgeText[i]);
                        if (measured.X > 1f) w = measured.X;
                        if (measured.Y > 1f) h = measured.Y;
                    }
                    catch (Exception ex)
                    {
                        WarnOnce("状态牌字体", ex);
                    }
                }
                RuntimeBadgeWidths[i] = w * onePx * LabelScale;
                RuntimeBadgeHeights[i] = h * onePx * LabelScale;
                if (RuntimeBadgeWidths[i] > textW) textW = RuntimeBadgeWidths[i];
            }
            float textH = 0f;
            for (int i = 0; i < lineCount; i++)
            {
                textH += RuntimeBadgeHeights[i];
                if (i > 0) textH += lineGap;
            }
            Vector2 badgeSize = new(textW + padX * 2f, textH + padY * 2f);
            Vector2 badgeMin = new(nodePos.X - badgeSize.X * 0.5f, nodePos.Y - 26f * onePx - badgeSize.Y);
            g.FillRectangle(badgeMin, badgeSize, new Color(16, 20, 28, 220));
            g.DrawRectangle(badgeMin, badgeSize, accent, thick);
            // 指向节点的连接线 + 节点中心点
            g.DrawLine(new Vector2(nodePos.X, badgeMin.Y + badgeSize.Y), nodePos, accent, thick);
            g.FillCircle(nodePos, MathF.Max(2.5f, cam.ScreenLengthToWorld(4f)), accent);
            float cursorY = badgeMin.Y + padY;
            for (int i = 0; i < lineCount; i++)
            {
                if (font != null)
                {
                    try
                    {
                        g.DrawString(font, RuntimeBadgeText[i], new Vector2(badgeMin.X + padX, cursorY), RuntimeBadgeColors[i],
                            0f, Vector2.Zero, new Vector2(LabelScale, LabelScale), SpriteEffects.None, 0f);
                    }
                    catch (Exception ex)
                    {
                        WarnOnce("状态牌字体", ex);
                    }
                }
                else
                {
                    // 字体不可用：每行画一条短横线示意有文本，不抛异常
                    float lineY = cursorY + RuntimeBadgeHeights[i] * 0.5f;
                    g.DrawLine(new Vector2(badgeMin.X + padX, lineY), new Vector2(badgeMin.X + badgeSize.X - padX, lineY), RuntimeBadgeColors[i], thick);
                }
                cursorY += RuntimeBadgeHeights[i] + lineGap;
            }
            return singleLine;
        }

        /// <summary>同作用域只警告一次（叠加层绝不因绘制失败刷屏或抛异常）。</summary>
        private static void WarnOnce(string scope, Exception ex)
        {
            if (!WarnedScopes.Add(scope)) return;
            try
            {
                DebugLog.Warn($"[AI 叠加] {scope} 绘制异常（已忽略）：{ex.GetType().Name}: {ex.Message}");
            }
            catch
            {
                // 日志系统不可用时静默
            }
        }
    }
}
