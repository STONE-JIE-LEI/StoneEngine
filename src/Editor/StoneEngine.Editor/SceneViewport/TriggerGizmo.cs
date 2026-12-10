using System;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Scenes;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.SceneAssets;
using StoneEngine.Triggers;
using Color = Microsoft.Xna.Framework.Color;
using RectangleF = StoneEngine.Core.RectangleF;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>
    /// Trigger 判定框的编辑期 Gizmo：矩形/圆/多边形可视化 + 中心偏移拖拽 + 尺寸/半径拖拽。
    /// 所有写回都走 EditorApp.SetProperty（文档/撤销/存档），与 ColliderGizmo 同一语义。
    /// </summary>
    public sealed class TriggerGizmo : IComponentGizmo
    {
        private enum DragKind { None, Offset, Size }

        private readonly EditorApp _app;
        private DragKind _dragKind;
        private Vector2 _startOffset;
        private Vector2 _startSize;
        private float _startRadius;
        private Vector2 _grabWorld;
        private Vector2 _centerWorld;

        private const float HitTolerance = 10f;

        public TriggerGizmo(EditorApp app) => _app = app;

        public bool CanEdit(IComponent component) => component is Trigger;

        private static string KeyOf(Trigger trigger) =>
            SceneComponentRegistry.DefaultKey(typeof(Trigger));

        private static Vector2 CenterWorld(Node node, Trigger trigger)
            => node.Transform.GetWorldPosition2D() + trigger.ShapeOffset;

        private static Vector2[] PolygonWorld(Node node, Trigger trigger)
        {
            var verts = trigger.ShapeVertices;
            if (verts == null || verts.Count < 3) return Array.Empty<Vector2>();
            var origin = node.Transform.GetWorldPosition2D() + trigger.ShapeOffset;
            var result = new Vector2[verts.Count];
            for (int i = 0; i < verts.Count; i++) result[i] = origin + verts[i];
            return result;
        }

        public bool Pick(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen)
        {
            if (component is not Trigger trigger) return false;
            _centerWorld = CenterWorld(node, trigger);
            _grabWorld = cam.ScreenToWorld(mouseScreen);
            Vector2 centerScreen = cam.WorldToScreen(_centerWorld);

            switch (trigger.ShapeKind)
            {
                case TriggerShapeKind.Rectangle:
                {
                    Vector2 half = trigger.ShapeSize * 0.5f;
                    foreach (var corner in new[]
                             {
                                 new Vector2(-1, -1), new Vector2(1, -1),
                                 new Vector2(1, 1), new Vector2(-1, 1),
                             })
                    {
                        Vector2 c = cam.WorldToScreen(_centerWorld + corner * half);
                        if (Vector2.Distance(mouseScreen, c) <= HitTolerance + 4f)
                        {
                            _dragKind = DragKind.Size;
                            return true;
                        }
                    }
                    if (Math.Abs(mouseScreen.X - centerScreen.X) <= half.X
                        && Math.Abs(mouseScreen.Y - centerScreen.Y) <= half.Y)
                    {
                        _dragKind = DragKind.Offset;
                        return true;
                    }
                    return false;
                }
                case TriggerShapeKind.Circle:
                {
                    float radiusScreen = cam.WorldLengthToScreen(trigger.ShapeRadius);
                    float dist = Vector2.Distance(mouseScreen, centerScreen);
                    if (Math.Abs(dist - radiusScreen) <= HitTolerance)
                    {
                        _dragKind = DragKind.Size;
                        return true;
                    }
                    if (dist <= radiusScreen)
                    {
                        _dragKind = DragKind.Offset;
                        return true;
                    }
                    return false;
                }
                case TriggerShapeKind.Polygon:
                {
                    var world = PolygonWorld(node, trigger);
                    if (world.Length >= 3 && ColliderOutline.PointInPolygon(_grabWorld, world))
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
            if (component is not Trigger trigger) return;
            _startOffset = trigger.ShapeOffset;
            _startSize = trigger.ShapeSize;
            _startRadius = trigger.ShapeRadius;
        }

        public void UpdateDrag(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen)
        {
            if (component is not Trigger trigger) return;
            Vector2 worldMouse = cam.ScreenToWorld(mouseScreen);
            switch (_dragKind)
            {
                case DragKind.Offset:
                    trigger.ShapeOffset = _startOffset + (worldMouse - _grabWorld);
                    break;
                case DragKind.Size:
                    if (trigger.ShapeKind == TriggerShapeKind.Rectangle)
                    {
                        float halfX = Math.Max(1f, Math.Abs(worldMouse.X - _centerWorld.X));
                        float halfY = Math.Max(1f, Math.Abs(worldMouse.Y - _centerWorld.Y));
                        trigger.ShapeSize = new Vector2(halfX * 2f, halfY * 2f);
                    }
                    else if (trigger.ShapeKind == TriggerShapeKind.Circle)
                    {
                        trigger.ShapeRadius = Math.Max(0.01f, Vector2.Distance(worldMouse, _centerWorld));
                    }
                    break;
            }
        }

        public void CommitDrag(Node node, IComponent component)
        {
            if (component is not Trigger trigger) return;
            string key = KeyOf(trigger);
            switch (_dragKind)
            {
                case DragKind.Offset:
                    _app.SetProperty(node.Guid, key, nameof(Trigger.ShapeOffset), trigger.ShapeOffset);
                    break;
                case DragKind.Size:
                    if (trigger.ShapeKind == TriggerShapeKind.Rectangle)
                        _app.SetProperty(node.Guid, key, nameof(Trigger.ShapeSize), trigger.ShapeSize);
                    else if (trigger.ShapeKind == TriggerShapeKind.Circle)
                        _app.SetProperty(node.Guid, key, nameof(Trigger.ShapeRadius), trigger.ShapeRadius);
                    break;
            }
            _dragKind = DragKind.None;
        }

        public void Draw(DebugDraw g, EditorScene scene, Node node, IComponent component, bool active)
        {
            if (component is not Trigger trigger) return;
            var cam = scene.EditorCamera;
            if (cam == null) return;

            Vector2 center = CenterWorld(node, trigger);
            float thick = cam.ScreenLengthToWorld(3f);
            float handle = cam.ScreenLengthToWorld(10f);
            Color color = active ? new Color(255, 200, 60, 220) : new Color(90, 220, 140, 200);

            switch (trigger.ShapeKind)
            {
                case TriggerShapeKind.Rectangle:
                {
                    Vector2 half = trigger.ShapeSize * 0.5f;
                    var rect = new RectangleF(center.X - half.X, center.Y - half.Y,
                        trigger.ShapeSize.X, trigger.ShapeSize.Y);
                    g.DrawRectangle(rect, color, thick);
                    foreach (var corner in new[]
                             {
                                 new Vector2(-1, -1), new Vector2(1, -1),
                                 new Vector2(1, 1), new Vector2(-1, 1),
                             })
                    {
                        var h = new RectangleF(center.X + corner.X * half.X - handle * 0.5f,
                            center.Y + corner.Y * half.Y - handle * 0.5f, handle, handle);
                        g.DrawRectangle(h, Color.White, thick * 0.6f);
                    }
                    break;
                }
                case TriggerShapeKind.Circle:
                {
                    float radius = trigger.ShapeRadius;
                    g.DrawCircle(center, radius, color, thick, 48);
                    var edge = center + new Vector2(radius, 0f);
                    g.DrawLine(center, edge, new Color(255, 255, 255, 90), thick * 0.4f);
                    var h = new RectangleF(edge.X - handle * 0.5f, edge.Y - handle * 0.5f, handle, handle);
                    g.DrawRectangle(h, Color.White, thick * 0.6f);
                    break;
                }
                case TriggerShapeKind.Polygon:
                {
                    var world = PolygonWorld(node, trigger);
                    if (world.Length < 3) break;
                    g.DrawPolygon(world, color, thick);
                    foreach (var v in world)
                    {
                        var h = new RectangleF(v.X - handle * 0.5f, v.Y - handle * 0.5f, handle, handle);
                        g.DrawRectangle(h, Color.White, thick * 0.6f);
                    }
                    break;
                }
            }
        }
    }
}
