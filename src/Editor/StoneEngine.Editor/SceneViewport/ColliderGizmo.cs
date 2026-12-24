using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Editor.Scenes;
using StoneEngine.Nodes;
using StoneEngine.Physics;
using StoneEngine.Rendering;
using StoneEngine.SceneAssets;
using Color = Microsoft.Xna.Framework.Color;
using RectangleF = StoneEngine.Core.RectangleF;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>
    /// RigidBody2D 碰撞形状的编辑器适配器（范式验证）：
    /// 读取组件声明的 [SceneProperty] 镜像属性（ColliderShape/Box*/Circle*/Polygon*/Loop*）在世界空间绘制形状；
    /// 中心拖拽移动偏移（BoxOffset/CircleOffset/PolygonOffset/LoopOffset），角点/边缘句柄拖拽修改大小（BoxSize/CircleRadius）。
    /// 提交统一经 EditorApp.SetProperty 走文档/撤销/存档。编辑器不感知物理实现（Aether）。
    /// <para>
    /// ★ 多边形 / 闭环链只做<b>只读可视化 + 整体偏移拖拽</b>：顶点经镜像属性（<c>PolygonVertices</c> /
    /// <c>LoopVertices</c>）绘制、顶点拖拽本期不做（顶点来源是「生成碰撞体」对话框 / 瓦片地图生成器，
    /// 手工微调顶点的收益低于误操作风险）。
    /// </para>
    /// </summary>
    public sealed class ColliderGizmo : IComponentGizmo
    {
        private readonly EditorApp _app;

        internal enum DragKind { None, Offset, Size, EdgeLeft, EdgeRight, EdgeTop, EdgeBottom }

        private DragKind _dragKind;
        private Vector2 _startOffset;   // 起始偏移
        private Vector2 _startSize;     // 起始尺寸（Box）
        private float _startRadius;     // 起始半径（Circle）
        private Vector2 _grabWorld;     // 按下时世界坐标
        private Vector2 _centerWorld;   // 形状中心世界坐标
        private Vector2 _nodeWorldAtStart;      // 拖拽开始时节点世界位置
        private float _edgeLeft, _edgeRight, _edgeTop, _edgeBottom; // 拖拽开始时的矩形四边世界坐标

        private const float HitTolerance = 10f;   // 命中容差（屏幕像素）
        private const float MinBoxSide = 2f;      // 矩形最小边（像素）
        private const int LoopHandleLimit = 16;   // 闭环链顶点数 ≤ 此值才逐个画句柄（瓦片大多边形避免刷屏）

        public ColliderGizmo(EditorApp app) { _app = app; }

        public bool CanEdit(IComponent component) => component is RigidBody2D;

        private static string KeyOf(RigidBody2D rb) =>
            SceneComponentRegistry.DefaultKey(typeof(RigidBody2D));

        private static Vector2 CurrentOffset(RigidBody2D rb) => rb.ColliderShape switch
        {
            ColliderShapeType.Circle => rb.CircleOffset,
            ColliderShapeType.Polygon => rb.PolygonOffset,
            ColliderShapeType.Loop => rb.LoopOffset,
            _ => rb.BoxOffset,
        };

        /// <summary>按形状种类写回偏移（四种形状各有一个 [SceneProperty] 镜像槽）。</summary>
        private static void SetOffset(RigidBody2D rb, Vector2 offset)
        {
            switch (rb.ColliderShape)
            {
                case ColliderShapeType.Circle: rb.CircleOffset = offset; break;
                case ColliderShapeType.Polygon: rb.PolygonOffset = offset; break;
                case ColliderShapeType.Loop: rb.LoopOffset = offset; break;
                default: rb.BoxOffset = offset; break;
            }
        }

        /// <summary>偏移对应的属性名（提交时用）。</summary>
        private static string OffsetPropName(ColliderShapeType kind) => kind switch
        {
            ColliderShapeType.Circle => "CircleOffset",
            ColliderShapeType.Polygon => "PolygonOffset",
            ColliderShapeType.Loop => "LoopOffset",
            _ => "BoxOffset",
        };

        /// <summary>顶点表的世界坐标（顶点以图形原点为参照 ⇒ 世界 = 节点世界位置 + 形状偏移 + 顶点）。</summary>
        private static Vector2[] WorldVertices(Node node, IReadOnlyList<Vector2> source, Vector2 offset)
        {
            if (source == null || source.Count < 3) return Array.Empty<Vector2>();
            var origin = node.Transform.GetWorldPosition2D() + offset;
            var result = new Vector2[source.Count];
            for (int i = 0; i < source.Count; i++) result[i] = origin + source[i];
            return result;
        }

        /// <summary>多边形顶点的世界坐标（顶点以图形原点为中心 ⇒ 世界 = 节点世界位置 + PolygonOffset + 顶点）。</summary>
        private static Vector2[] WorldPolygon(Node node, RigidBody2D rb)
            => WorldVertices(node, rb.PolygonVertices, rb.PolygonOffset);

        /// <summary>闭环链顶点的世界坐标（同上，偏移取 <c>LoopOffset</c>）。</summary>
        private static Vector2[] WorldLoop(Node node, RigidBody2D rb)
            => WorldVertices(node, rb.LoopVertices, rb.LoopOffset);

        private static Vector2 ShapeCenterWorld(Node node, RigidBody2D rb)
        {
            // 编辑器简化：中心 = 节点世界位置 + 组件偏移（未计节点旋转/缩放导致的形状变形）
            return node.Transform.GetWorldPosition2D() + CurrentOffset(rb);
        }

        public bool Pick(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen)
        {
            if (component is not RigidBody2D rb) return false;
            _centerWorld = ShapeCenterWorld(node, rb);
            Vector2 centerScreen = cam.WorldToScreen(_centerWorld);
            _grabWorld = cam.ScreenToWorld(mouseScreen);

            switch (rb.ColliderShape)
            {
                case ColliderShapeType.Box:
                {
                    // 2026-12-22：矩形改为**每条边独立调整**（左/右/上/下边中点手柄，或直接抓边）。
                    // 不再用四角对称缩放（那样一次会同时改两条边，全部顶点跟着动）。
                    Vector2 half = rb.BoxSize * 0.5f;
                    float left = _centerWorld.X - half.X, right = _centerWorld.X + half.X;
                    float top = _centerWorld.Y - half.Y, bottom = _centerWorld.Y + half.Y;
                    Vector2 sL = cam.WorldToScreen(new Vector2(left, top)), sR = cam.WorldToScreen(new Vector2(right, bottom));
                    // 四条边的屏幕线段（上/下 = 水平，左/右 = 垂直）
                    float dl = DistanceToSegment(mouseScreen, new Vector2(sL.X, sL.Y), new Vector2(sL.X, sR.Y));
                    float dr = DistanceToSegment(mouseScreen, new Vector2(sR.X, sL.Y), new Vector2(sR.X, sR.Y));
                    float dt = DistanceToSegment(mouseScreen, new Vector2(sL.X, sL.Y), new Vector2(sR.X, sL.Y));
                    float db = DistanceToSegment(mouseScreen, new Vector2(sL.X, sR.Y), new Vector2(sR.X, sR.Y));
                    float best = Math.Min(Math.Min(dl, dr), Math.Min(dt, db));
                    if (best <= HitTolerance)
                    {
                        if (best == dl) _dragKind = DragKind.EdgeLeft;
                        else if (best == dr) _dragKind = DragKind.EdgeRight;
                        else if (best == dt) _dragKind = DragKind.EdgeTop;
                        else _dragKind = DragKind.EdgeBottom;
                        return true;
                    }
                    // 形状内部 → 移动碰撞体偏移（注意：节点原点的中心小矩形由 GizmoController 优先拾取=移动节点）
                    float sx = Math.Abs(mouseScreen.X - centerScreen.X);
                    float sy = Math.Abs(mouseScreen.Y - centerScreen.Y);
                    if (sx <= half.X && sy <= half.Y)
                    {
                        _dragKind = DragKind.Offset;
                        return true;
                    }
                    return false;
                }
                case ColliderShapeType.Circle:
                {
                    float radiusScreen = cam.WorldLengthToScreen(rb.CircleRadius);
                    float dist = Vector2.Distance(mouseScreen, centerScreen);
                    // ① 边缘 → 改半径
                    if (Math.Abs(dist - radiusScreen) <= HitTolerance)
                    {
                        _dragKind = DragKind.Size;
                        return true;
                    }
                    // ② 形内 → 移动偏移
                    if (dist <= radiusScreen)
                    {
                        _dragKind = DragKind.Offset;
                        return true;
                    }
                    return false;
                }
                case ColliderShapeType.Polygon:
                {
                    // 只读可视化 + 整体偏移拖拽：形内命中 ⇒ 拖偏移；顶点拖拽本期不做
                    var world = WorldPolygon(node, rb);
                    if (world.Length >= 3
                        && StoneEngine.Core.ColliderOutline.PointInPolygon(_grabWorld, world))
                    {
                        _dragKind = DragKind.Offset;
                        return true;
                    }
                    return false;
                }
                case ColliderShapeType.Loop:
                {
                    // 同 Polygon：只读可视化 + 整体偏移拖拽（局部 X 光：凹形/洞环都是纯粹只读边界）
                    var world = WorldLoop(node, rb);
                    if (world.Length >= 3
                        && StoneEngine.Core.ColliderOutline.PointInPolygon(_grabWorld, world))
                    {
                        _dragKind = DragKind.Offset;
                        return true;
                    }
                    return false;
                }
                default:
                    return false;
            }
        }

        public void BeginDrag(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen)
        {
            if (component is not RigidBody2D rb) return;
            _startOffset = CurrentOffset(rb);
            _startSize = rb.BoxSize;
            _startRadius = rb.CircleRadius;
            _nodeWorldAtStart = node.Transform.GetWorldPosition2D();
            _centerWorld = ShapeCenterWorld(node, rb);
            Vector2 half = rb.BoxSize * 0.5f;
            _edgeLeft = _centerWorld.X - half.X; _edgeRight = _centerWorld.X + half.X;
            _edgeTop = _centerWorld.Y - half.Y; _edgeBottom = _centerWorld.Y + half.Y;
        }

        public void UpdateDrag(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen)
        {
            if (component is not RigidBody2D rb) return;
            Vector2 worldMouse = cam.ScreenToWorld(mouseScreen);

            switch (_dragKind)
            {
                case DragKind.Offset:
                {
                    SetOffset(rb, _startOffset + (worldMouse - _grabWorld));
                    break;
                }
                case DragKind.Size:
                {
                    if (rb.ColliderShape == ColliderShapeType.Circle)
                        rb.CircleRadius = Math.Max(1f, Vector2.Distance(worldMouse, _centerWorld));
                    break;
                }
                case DragKind.EdgeLeft:
                case DragKind.EdgeRight:
                case DragKind.EdgeTop:
                case DragKind.EdgeBottom:
                {
                    // 每条边只改自己；对边固定 ⇒ 中心随大小变化（BoxOffset 同步移动）。
                    float left = _edgeLeft, right = _edgeRight, top = _edgeTop, bottom = _edgeBottom;
                    switch (_dragKind)
                    {
                        case DragKind.EdgeLeft: left = Math.Min(worldMouse.X, right - MinBoxSide); break;
                        case DragKind.EdgeRight: right = Math.Max(worldMouse.X, left + MinBoxSide); break;
                        case DragKind.EdgeTop: top = Math.Min(worldMouse.Y, bottom - MinBoxSide); break;
                        case DragKind.EdgeBottom: bottom = Math.Max(worldMouse.Y, top + MinBoxSide); break;
                    }
                    rb.BoxSize = new Vector2(right - left, bottom - top);
                    rb.BoxOffset = new Vector2((left + right) * 0.5f - _nodeWorldAtStart.X, (top + bottom) * 0.5f - _nodeWorldAtStart.Y);
                    break;
                }
            }
        }

        public void CommitDrag(Node node, IComponent component)
        {
            if (component is not RigidBody2D rb || rb.ColliderShape == ColliderShapeType.None) return;
            string typeKey = KeyOf(rb);
            switch (_dragKind)
            {
                case DragKind.Offset:
                    _app.SetProperty(node.Guid, typeKey, OffsetPropName(rb.ColliderShape), CurrentOffset(rb));
                    break;
                case DragKind.Size:
                    if (rb.ColliderShape == ColliderShapeType.Circle)
                        _app.SetProperty(node.Guid, typeKey, "CircleRadius", rb.CircleRadius);
                    break;
                case DragKind.EdgeLeft:
                case DragKind.EdgeRight:
                case DragKind.EdgeTop:
                case DragKind.EdgeBottom:
                    if (rb.ColliderShape == ColliderShapeType.Box)
                        _app.SetProperties(node.Guid, typeKey, ("BoxSize", rb.BoxSize), ("BoxOffset", rb.BoxOffset));
                    break;
            }
            _dragKind = DragKind.None;
        }

        public void Draw(DebugDraw g, EditorScene scene, Node node, IComponent component, bool active)
        {
            if (component is not RigidBody2D rb || rb.ColliderShape == ColliderShapeType.None) return;
            var cam = scene.EditorCamera;
            if (cam == null) return;

            Vector2 centerWorld = ShapeCenterWorld(node, rb);
            float thick = cam.ScreenLengthToWorld(3f);
            float handle = cam.ScreenLengthToWorld(10f);
            Color shapeColor = active ? new Color(255, 200, 60, 220) : new Color(64, 220, 220, 190);

            switch (rb.ColliderShape)
            {
                case ColliderShapeType.Box:
                {
                    Vector2 half = rb.BoxSize * 0.5f;
                    var rect = new RectangleF(centerWorld.X - half.X, centerWorld.Y - half.Y,
                        rb.BoxSize.X, rb.BoxSize.Y);
                    g.DrawRectangle(rect, shapeColor, thick);
                    // 2026-12-22：四条边各自一个中点手柄（只改该边）；不再画四角对称缩放柄。
                    var handles = new[]
                    {
                        new RectangleF(centerWorld.X - half.X - handle * 0.5f, centerWorld.Y - handle * 0.5f, handle, handle), // 左边
                        new RectangleF(centerWorld.X + half.X - handle * 0.5f, centerWorld.Y - handle * 0.5f, handle, handle), // 右边
                        new RectangleF(centerWorld.X - handle * 0.5f, centerWorld.Y - half.Y - handle * 0.5f, handle, handle), // 上边
                        new RectangleF(centerWorld.X - handle * 0.5f, centerWorld.Y + half.Y - handle * 0.5f, handle, handle), // 下边
                    };
                    foreach (var h in handles) g.DrawRectangle(h, Color.White, thick * 0.6f);
                    DrawCenterDot(g, centerWorld, thick, cam);
                    break;
                }
                case ColliderShapeType.Circle:
                {
                    float radius = cam.WorldLengthToScreen(rb.CircleRadius);
                    g.DrawCircle(centerWorld, radius, shapeColor, thick, 48);
                    // 边缘大小句柄（右侧）+ 半径引导线
                    var edge = centerWorld + new Vector2(radius, 0f);
                    g.DrawLine(centerWorld, edge, new Color(255, 255, 255, 90), thick * 0.4f);
                    var h = new RectangleF(edge.X - handle * 0.5f, edge.Y - handle * 0.5f, handle, handle);
                    g.DrawRectangle(h, Color.White, thick * 0.6f);
                    DrawCenterDot(g, centerWorld, thick, cam);
                    break;
                }
                case ColliderShapeType.Polygon:
                {
                    var world = WorldPolygon(node, rb);
                    if (world.Length < 3) break;
                    g.DrawPolygon(world, shapeColor, thick);
                    // 顶点句柄（只读标记：顶点由「生成碰撞体」对话框产出，这里不做拖拽）
                    foreach (var v in world)
                    {
                        var h = new RectangleF(v.X - handle * 0.5f, v.Y - handle * 0.5f, handle, handle);
                        g.DrawRectangle(h, Color.White, thick * 0.6f);
                    }
                    DrawCenterDot(g, centerWorld, thick, cam);
                    break;
                }
                case ColliderShapeType.Loop:
                {
                    var world = WorldLoop(node, rb);
                    if (world.Length < 3) break;
                    g.DrawPolygon(world, shapeColor, thick);
                    // ★ 顶点句柄只在段数少时逐个标记：瓦片图层合并出的"大多边形"动辄上百顶点，
                    //   逐个画句柄会糊成一片（且本期顶点本就不可拖拽）。
                    if (world.Length <= LoopHandleLimit)
                    {
                        foreach (var v in world)
                        {
                            var h = new RectangleF(v.X - handle * 0.5f, v.Y - handle * 0.5f, handle, handle);
                            g.DrawRectangle(h, Color.White, thick * 0.6f);
                        }
                    }
                    DrawCenterDot(g, centerWorld, thick, cam);
                    break;
                }
            }
        }

        /// <summary>点 p 到屏幕线段 a-b 的最短距离（像素）。</summary>
        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len2 = ab.X * ab.X + ab.Y * ab.Y;
            if (len2 < 1e-6f) return Vector2.Distance(p, a);
            float t = Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / len2, 0f, 1f);
            return Vector2.Distance(p, a + ab * t);
        }

        private static void DrawCenterDot(DebugDraw g, Vector2 centerWorld, float thick, Camera2D cam)
        {
            float dot = cam.ScreenLengthToWorld(6f);
            g.DrawRectangle(new RectangleF(centerWorld.X - dot * 0.5f, centerWorld.Y - dot * 0.5f, dot, dot),
                Color.White, thick * 0.6f);
        }
    }
}