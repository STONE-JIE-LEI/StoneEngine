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

        internal enum DragKind { None, Offset, Size }

        private DragKind _dragKind;
        private Vector2 _startOffset;   // 起始偏移
        private Vector2 _startSize;     // 起始尺寸（Box）
        private float _startRadius;     // 起始半径（Circle）
        private Vector2 _grabWorld;     // 按下时世界坐标
        private Vector2 _centerWorld;   // 形状中心世界坐标

        private const float HitTolerance = 10f;   // 命中容差（屏幕像素）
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
                    // ① 四角句柄 → 改大小
                    Vector2 half = rb.BoxSize * 0.5f;
                    foreach (var corner in new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) })
                    {
                        Vector2 cScreen = cam.WorldToScreen(_centerWorld + corner * half);
                        if (Vector2.Distance(mouseScreen, cScreen) <= HitTolerance + 4f)
                        {
                            _dragKind = DragKind.Size;
                            return true;
                        }
                    }
                    // ② 形状内部 → 移动偏移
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
                    if (rb.ColliderShape == ColliderShapeType.Box)
                    {
                        // 对称放大/缩小：半宽 = |鼠标 - 中心|
                        float halfX = Math.Max(1f, Math.Abs(worldMouse.X - _centerWorld.X));
                        float halfY = Math.Max(1f, Math.Abs(worldMouse.Y - _centerWorld.Y));
                        rb.BoxSize = new Vector2(halfX * 2f, halfY * 2f);
                    }
                    else if (rb.ColliderShape == ColliderShapeType.Circle)
                    {
                        rb.CircleRadius = Math.Max(1f, Vector2.Distance(worldMouse, _centerWorld));
                    }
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
                    if (rb.ColliderShape == ColliderShapeType.Box)
                        _app.SetProperty(node.Guid, typeKey, "BoxSize", rb.BoxSize);
                    else if (rb.ColliderShape == ColliderShapeType.Circle)
                        _app.SetProperty(node.Guid, typeKey, "CircleRadius", rb.CircleRadius);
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
                    // 四角大小句柄
                    foreach (var corner in new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) })
                    {
                        var h = new RectangleF(centerWorld.X + corner.X * half.X - handle * 0.5f,
                            centerWorld.Y + corner.Y * half.Y - handle * 0.5f, handle, handle);
                        g.DrawRectangle(h, Color.White, thick * 0.6f);
                    }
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

        private static void DrawCenterDot(DebugDraw g, Vector2 centerWorld, float thick, Camera2D cam)
        {
            float dot = cam.ScreenLengthToWorld(6f);
            g.DrawRectangle(new RectangleF(centerWorld.X - dot * 0.5f, centerWorld.Y - dot * 0.5f, dot, dot),
                Color.White, thick * 0.6f);
        }
    }
}