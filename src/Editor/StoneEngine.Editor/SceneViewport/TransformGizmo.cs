using System;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Editor.Scenes;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using Color = Microsoft.Xna.Framework.Color;
using RectangleF = StoneEngine.Core.RectangleF;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>变换手柄拖拽模式。</summary>
    internal enum GizmoMode
    {
        None,
        MoveX,
        MoveY,
        MoveXY,
        Rotate,
        ScaleX,
        ScaleY,
    }

    /// <summary>
    /// Transform 组件的编辑器适配器（首个 IComponentGizmo Provider）：
    /// 绘制移动/旋转/缩放手柄、拾取、拖拽实时改 Transform、提交入命令栈。
    /// 手柄屏幕尺寸固定（不随相机缩放变化）。
    /// </summary>
    public sealed class TransformGizmo : IComponentGizmo
    {
        private readonly EditorApp _app;

        private GizmoMode _mode = GizmoMode.None;
        private Vector2 _dragStartWorld;   // 拖拽起始世界坐标
        private Vector2 _startWorldPos;    // 拖拽起始「节点世界位置」（子节点必须经父变换反解）
        private Vector3 _startPos;         // 拖拽起始位置
        private float _startRot;           // 拖拽起始旋转（弧度）
        private Vector3 _startScale;       // 拖拽起始缩放

        /// <summary>Gizmo 尺寸恒定（屏幕像素）。</summary>
        private const float AxisLength = 110f;
        private const float AxisThickness = 4f;
        private const float RotateRadius = 130f;
        private const float ArrowBoxSize = 16f;
        private const float ScaleBoxSize = 14f;
        private const float ScaleBoxPos = 60f;
        private const float HitTolerance = 12f;

        public TransformGizmo(EditorApp app) { _app = app; }

        /// <summary>
        /// 当前是否按<b>屏幕空间</b>工作（由 <see cref="GizmoController"/> 每帧按选中节点设置）。
        /// <para>
        /// 为什么需要：<c>CanvasNode</c> 的 Screen 模式内容画在视口像素空间（不乘相机），
        /// 若 Gizmo 仍用世界坐标，手柄会与内容错位、拖拽量也被相机缩放扭曲。
        /// 屏幕空间下：位置直接当像素、长度 1:1、不做 World↔Screen 反算。
        /// </para>
        /// </summary>
        private bool _screenSpace;

        /// <summary>2026-12-22：中心移动专用实例（只画/只拾取节点原点处的小矩形，绝不叠加完整 Transform 三轴 Gizmo）。</summary>
        private bool _centerOnly;

        private const float CenterHandleSize = 14f; // 独立中心小矩形（屏幕像素）

        /// <summary>切换为“仅中心小矩形移动手柄”。GizmoController 用独立实例，避免把整套 Transform Gizmo 叠加到组件 Gizmo 上。</summary>
        public void SetCenterOnly(bool enabled) => _centerOnly = enabled;

        /// <summary>设置坐标系（每个节点前由 <see cref="GizmoController"/> 调用一次）。</summary>
        public void SetScreenSpace(bool enabled) => _screenSpace = enabled;

        /// <summary>"Gizmo 坐标" → 屏幕像素。</summary>
        private Vector2 ToScreenPoint(Camera2D cam, Vector2 gizmoPoint)
            => _screenSpace ? gizmoPoint : cam.WorldToScreen(gizmoPoint);

        /// <summary>屏幕像素 → "Gizmo 坐标"。</summary>
        private Vector2 ToGizmoPoint(Camera2D cam, Vector2 screenPoint)
            => _screenSpace ? screenPoint : cam.ScreenToWorld(screenPoint);

        /// <summary>屏幕像素长度 → "Gizmo 坐标"长度。</summary>
        private float ToGizmoLength(Camera2D cam, float screenLength)
            => _screenSpace ? screenLength : cam.ScreenLengthToWorld(screenLength);

        public bool CanEdit(IComponent component) => component is Transform;

        /// <summary>命中检测（无状态）：返回鼠标命中的手柄模式。供 Pick / 自检 / 绘制高亮共用。</summary>
        internal GizmoMode HitTestMode(Node selected, Camera2D cam, Vector2 mouseScreen)
        {
            var t = selected.Transform;
            if (t == null) return GizmoMode.None;

            Vector2 worldPos = t.GetWorldPosition2D();
            Vector2 screenPos = ToScreenPoint(cam, worldPos);

            float dx = mouseScreen.X - screenPos.X;
            float dy = mouseScreen.Y - screenPos.Y;

            // 0) 独立中心小矩形（仅移动，不含三轴/旋转/缩放）；其他组件 Gizmo 选中时专用。
            if (_centerOnly)
                return Math.Abs(dx) <= CenterHandleSize * 0.5f + 5f && Math.Abs(dy) <= CenterHandleSize * 0.5f + 5f
                    ? GizmoMode.MoveXY : GizmoMode.None;

            // 1) 中心方块（自由移动）
            if (Math.Abs(dx) <= ScaleBoxSize * 0.7f && Math.Abs(dy) <= ScaleBoxSize * 0.7f)
                return GizmoMode.MoveXY;

            // 2) 缩放方块（轴中部，优先于轴线）
            float boxHit = ScaleBoxSize * 0.5f + 6f;
            var xBoxScreen = ToScreenPoint(cam, worldPos + new Vector2(ToGizmoLength(cam, ScaleBoxPos), 0f));
            var yBoxScreen = ToScreenPoint(cam, worldPos + new Vector2(0f, ToGizmoLength(cam, ScaleBoxPos)));
            if (Vector2.Distance(mouseScreen, xBoxScreen) <= boxHit)
                return GizmoMode.ScaleX;
            if (Vector2.Distance(mouseScreen, yBoxScreen) <= boxHit)
                return GizmoMode.ScaleY;

            // 3) 旋转手柄：外圈圆环
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            if (Math.Abs(dist - RotateRadius) <= HitTolerance + 12f)
                return GizmoMode.Rotate;

            // 4) X 轴（世界 X 与屏幕 X 同向）
            float axisInner = ScaleBoxPos + boxHit + 2f;
            float axisOuter = RotateRadius - 24f;
            if (Math.Abs(dy) <= HitTolerance && dx > axisInner && dx <= axisOuter)
                return GizmoMode.MoveX;

            // 5) Y 轴（屏幕 Y 向下，手柄在中心下方 dy>0）
            if (Math.Abs(dx) <= HitTolerance && dy > axisInner && dy <= axisOuter)
                return GizmoMode.MoveY;

            return GizmoMode.None;
        }

        public bool Pick(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen)
            => HitTestMode(node, cam, mouseScreen) != GizmoMode.None;

        public void BeginDrag(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen)
        {
            _mode = HitTestMode(node, cam, mouseScreen);
            if (_mode == GizmoMode.None) return;
            _dragStartWorld = ToGizmoPoint(cam, mouseScreen);
            var t = node.Transform;
            _startWorldPos = t.GetWorldPosition2D();
            _startPos = t.Position;
            _startRot = t.GetRotation2D();
            _startScale = t.Scale;
        }

        public void UpdateDrag(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen)
        {
            var t = node.Transform;
            if (t == null || _mode == GizmoMode.None) return;

            Vector2 worldMouse = ToGizmoPoint(cam, mouseScreen);
            Vector2 delta = worldMouse - _dragStartWorld;

            switch (_mode)
            {
                case GizmoMode.MoveX:
                    ApplyWorldMove(node, _startWorldPos + new Vector2(delta.X, 0f));
                    break;
                case GizmoMode.MoveY:
                    ApplyWorldMove(node, _startWorldPos + new Vector2(0f, delta.Y));
                    break;
                case GizmoMode.MoveXY:
                    ApplyWorldMove(node, _startWorldPos + delta);
                    break;
                case GizmoMode.Rotate:
                {
                    Vector2 nodeWorld = t.GetWorldPosition2D();
                    float startAngle = (float)Math.Atan2(_dragStartWorld.Y - nodeWorld.Y, _dragStartWorld.X - nodeWorld.X);
                    float curAngle = (float)Math.Atan2(worldMouse.Y - nodeWorld.Y, worldMouse.X - nodeWorld.X);
                    float deltaAngle = curAngle - startAngle;
                    while (deltaAngle > MathHelper.Pi) deltaAngle -= MathHelper.TwoPi;
                    while (deltaAngle < -MathHelper.Pi) deltaAngle += MathHelper.TwoPi;
                    t.SetRotation2D(_startRot + deltaAngle);
                    break;
                }
                case GizmoMode.ScaleX:
                {
                    float factor = Math.Clamp(1f + delta.X / 50f, 0.05f, 10f);
                    t.Scale = new Vector3(_startScale.X * factor, _startScale.Y, _startScale.Z);
                    break;
                }
                case GizmoMode.ScaleY:
                {
                    float factor = Math.Clamp(1f - delta.Y / 50f, 0.05f, 10f);
                    t.Scale = new Vector3(_startScale.X, _startScale.Y * factor, _startScale.Z);
                    break;
                }
            }
        }

        /// <summary>
        /// 把「目标世界位置」写回节点本地 <see cref="Transform.Position"/>。
        /// <para>
        /// ★ 子节点必须经父节点世界矩阵反解：Gizmo 轴线跟随的是<b>世界</b>位移，
        /// 而 <c>Transform.Position</c> 是父局部坐标。父级有缩放/旋转（例如 P1 scale=2）时，
        /// 直接把世界 delta 加到本地坐标会让节点移动速度与鼠标不一致（本轮用户报障）。
        /// </para>
        /// </summary>
        private void ApplyWorldMove(Node node, Vector2 targetWorld)
        {
            var t = node.Transform;
            if (t == null) return;
            t.Position = WorldToLocalPosition(node, targetWorld, _startPos.Z);
        }

        /// <summary>
        /// 世界位置 → 节点本地 <see cref="Transform.Position"/>（纯函数，自检可直接断言）。
        /// <para>
        /// 父级无 Transform 时直通；父级缩放为 0（矩阵不可逆）时也直通，避免 NaN 把节点弄丢。
        /// </para>
        /// </summary>
        /// <param name="node">目标节点（读 Parent）。</param>
        /// <param name="targetWorld">目标世界位置。</param>
        /// <param name="localZ">保留的本地 Z。</param>
        /// <returns>新的本地 Position。</returns>
        public static Vector3 WorldToLocalPosition(Node node, Vector2 targetWorld, float localZ)
        {
            Vector2 local = targetWorld;
            var parent = node?.Parent;
            if (parent?.Transform != null)
            {
                var ws = parent.Transform.GetWorldScale2D();
                if (Math.Abs(ws.X) > 1e-4f && Math.Abs(ws.Y) > 1e-4f)
                    local = parent.Transform.World2DToLocal2D(targetWorld);
            }
            return new Vector3(local.X, local.Y, localZ);
        }

        /// <summary>
        /// 取消拖拽：把位置/旋转/缩放还原到 <see cref="BeginDrag"/> 的初值，<b>不写文档、不进撤销栈</b>。
        /// </summary>
        public void CancelDrag(Node node, IComponent component)
        {
            var t = node.Transform;
            if (t == null || _mode == GizmoMode.None) { _mode = GizmoMode.None; return; }

            t.Position = _startPos;
            t.SetRotation2D(_startRot);
            t.Scale = _startScale;
            _mode = GizmoMode.None;
        }

        public void CommitDrag(Node node, IComponent component)
        {
            var t = node.Transform;
            if (t == null || _mode == GizmoMode.None) return;

            string action = _mode switch
            {
                GizmoMode.MoveX or GizmoMode.MoveY or GizmoMode.MoveXY => "移动节点",
                GizmoMode.Rotate => "旋转节点",
                GizmoMode.ScaleX or GizmoMode.ScaleY => "缩放节点",
                _ => "变换节点"
            };
            var oldPos = _startPos;
            var oldRot = _startRot;
            var oldScale = _startScale;
            var newPos = t.Position;
            var newRot = t.GetRotation2D();
            var newScale = t.Scale;

            _app.Commands.Execute(new StoneEngine.Editor.Commands.ChangePropertyCommand(
                action,
                (oldPos, oldRot, oldScale),
                (newPos, newRot, newScale),
                v =>
                {
                    var tuple = ((Vector3 pos, float rot, Vector3 scale))v!;
                    var n = _app.EditScene?.FindNode(node.Guid);
                    if (n?.Transform != null)
                    {
                        n.Transform.Position = tuple.pos;
                        n.Transform.SetRotation2D(tuple.rot);
                        n.Transform.Scale = tuple.scale;
                    }
                    _app.SyncTransformToDocument(node.Guid, tuple.pos, tuple.rot, tuple.scale);
                }));
            _mode = GizmoMode.None;
        }

        public void Draw(DebugDraw g, EditorScene scene, Node node, IComponent component, bool active)
        {
            var t = node.Transform;
            var cam = scene.EditorCamera;
            if (t == null || cam == null) return;

            Vector2 worldPos = t.GetWorldPosition2D();
            // Screen 模式下 g 是"屏幕坐标系"，长度按 1:1；World 模式按相机缩放换算
            float worldAxisLen = ToGizmoLength(cam, AxisLength);
            if (_centerOnly)
            {
                float cw = ToGizmoLength(cam, CenterHandleSize);
                var cbox = new RectangleF(worldPos.X - cw * 0.5f, worldPos.Y - cw * 0.5f, cw, cw);
                g.DrawRectangle(cbox, _mode == GizmoMode.MoveXY ? Color.Yellow : new Color(120, 210, 255), ToGizmoLength(cam, 2.5f));
                return;
            }

            float worldThick = ToGizmoLength(cam, AxisThickness);
            float worldRotRadius = ToGizmoLength(cam, RotateRadius);
            float worldBox = ToGizmoLength(cam, ScaleBoxSize);
            float worldArrowBox = ToGizmoLength(cam, ArrowBoxSize);
            float worldScalePos = ToGizmoLength(cam, ScaleBoxPos);

            var dirX = new Vector2(1f, 0f);
            var dirY = new Vector2(0f, 1f);
            var xEnd = worldPos + dirX * worldAxisLen;
            var yEnd = worldPos + dirY * worldAxisLen;

            Color xCol = _mode == GizmoMode.MoveX ? Color.Yellow : Color.Red;
            Color yCol = _mode == GizmoMode.MoveY ? Color.Yellow : Color.Lime;

            g.DrawLine(worldPos, xEnd, xCol, worldThick);
            g.DrawLine(worldPos, yEnd, yCol, worldThick);

            var exBox = new RectangleF(xEnd.X - worldArrowBox * 0.5f, xEnd.Y - worldArrowBox * 0.5f, worldArrowBox, worldArrowBox);
            var eyBox = new RectangleF(yEnd.X - worldArrowBox * 0.5f, yEnd.Y - worldArrowBox * 0.5f, worldArrowBox, worldArrowBox);
            g.DrawRectangle(exBox, xCol, worldThick * 1.25f);
            g.DrawRectangle(eyBox, yCol, worldThick * 1.25f);

            var box = new RectangleF(worldPos.X - worldBox * 0.5f, worldPos.Y - worldBox * 0.5f, worldBox, worldBox);
            g.DrawRectangle(box, _mode == GizmoMode.MoveXY ? Color.Yellow : Color.White, worldThick);

            g.DrawCircle(worldPos, worldRotRadius, _mode == GizmoMode.Rotate ? Color.Yellow : Color.Cyan, worldThick * 0.5f, 96);

            var sxPos = worldPos + dirX * worldScalePos;
            var syPos = worldPos + dirY * worldScalePos;
            var sxBox = new RectangleF(sxPos.X - worldBox * 0.5f, sxPos.Y - worldBox * 0.5f, worldBox, worldBox);
            var syBox = new RectangleF(syPos.X - worldBox * 0.5f, syPos.Y - worldBox * 0.5f, worldBox, worldBox);
            g.DrawRectangle(sxBox, _mode == GizmoMode.ScaleX ? Color.Yellow : Color.Orange, worldThick);
            g.DrawRectangle(syBox, _mode == GizmoMode.ScaleY ? Color.Yellow : Color.Orange, worldThick);
        }
    }
}