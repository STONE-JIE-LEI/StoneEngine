using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Editor.Scenes;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>编辑器选择/选择穿透列表的顺序方向。</summary>
    public enum SelectionOrderDirection
    {
        /// <summary>倒序：先按图层绘制顺序从高到低，再按对象 Order 从高到低（与画面"谁在最上面"一致，默认）。</summary>
        Descending = 0,
        /// <summary>正序：先按图层绘制顺序从低到高，再按对象 Order 从低到高。</summary>
        Ascending = 1,
    }

    /// <summary>一次命中的候选节点，以及用于排序的图层 / 对象 Order 键。</summary>
    public sealed class ScenePickerHit
    {
        public ScenePickerHit(EditorScene scene, Node node, RenderLayer layer, int objectOrder)
        {
            Scene = scene;
            Node = node;
            Layer = layer ?? RenderLayer.Default;
            ObjectOrder = objectOrder;
        }

        /// <summary>命中节点所属的编辑场景。</summary>
        public EditorScene Scene { get; }

        public Node Node { get; }

        /// <summary>节点最上层可渲染项所属图层（无渲染项时回退 Default）。</summary>
        public RenderLayer Layer { get; }

        /// <summary>节点最上层可渲染项的对象 Order（无渲染项时为 0）。</summary>
        public int ObjectOrder { get; }

        public int LayerOrder => Layer.Order;

        public string LayerName => Layer.Name;
    }

    /// <summary>
    /// 场景拾取器：屏幕坐标 → 世界坐标 → 命中节点。
    /// <para>
    /// 候选规则：Sprite 世界包围盒包含光标（优先）或变换世界位置距光标 ≤ 阈值；
    /// 同一位置的多个命中用 <see cref="PickAll"/> 全部返回，并由编辑器按「图层 → 对象 Order」排序。
    /// </para>
    /// <para>
    /// <b>2026-12-27 起：选择顺序与左侧层级面板的节点树顺序无关。</b>
    /// 排序键 = 节点最上层可渲染项的 <see cref="RenderLayer.Order"/> → 该项的 <see cref="IRenderable{T}.Order"/> →
    /// 节点名 → Guid（后两键仅作确定性兜底，不使用父/子/兄弟次序）。方向由
    /// <see cref="SelectionOrderDirection"/> 控制；默认倒序 = 画面最上层优先。
    /// </para>
    /// </summary>
    public static class ScenePicker
    {
        /// <summary>
        /// 跨场景拾取全部命中节点，按「图层 Order → 对象 Order」排序后返回（传入方向决定正/倒序）。
        /// 传入的场景集合全部参与候选，不再因场景列表先后而提前返回。
        /// </summary>
        /// <param name="scenesTopFirst">参与拾取的编辑场景（保留旧参数名以兼容调用方；顺序不再决定命中优先级）。</param>
        /// <param name="camera">视口相机（根编辑场景的自由相机）。</param>
        /// <param name="screenPos">屏幕坐标（视口局部像素）。</param>
        /// <param name="direction">正序/倒序。</param>
        public static IReadOnlyList<ScenePickerHit> PickAll(
            IReadOnlyList<EditorScene>? scenesTopFirst,
            Camera2D? camera,
            Vector2 screenPos,
            SelectionOrderDirection direction = SelectionOrderDirection.Descending)
        {
            if (scenesTopFirst == null || camera == null) return Array.Empty<ScenePickerHit>();
            var hits = new List<ScenePickerHit>();
            foreach (var scene in scenesTopFirst)
            {
                if (scene == null) continue;
                CollectHits(scene, camera, screenPos, hits);
            }
            SortHits(hits, direction);
            return hits;
        }

        /// <summary>单场景拾取全部命中节点（按图层 → 对象 Order 排序）。</summary>
        public static IReadOnlyList<ScenePickerHit> PickAll(
            EditorScene? scene,
            Camera2D? camera,
            Vector2 screenPos,
            SelectionOrderDirection direction = SelectionOrderDirection.Descending)
        {
            if (scene == null || camera == null) return Array.Empty<ScenePickerHit>();
            var hits = new List<ScenePickerHit>();
            CollectHits(scene, camera, screenPos, hits);
            SortHits(hits, direction);
            return hits;
        }

        /// <summary>跨场景选取第一个命中（按图层 → 对象 Order，默认倒序 = 最上层优先）。</summary>
        public static Node? Pick(
            IReadOnlyList<EditorScene> scenesTopFirst,
            Camera2D camera,
            Vector2 screenPos,
            SelectionOrderDirection direction = SelectionOrderDirection.Descending)
        {
            var hits = PickAll(scenesTopFirst, camera, screenPos, direction);
            return hits.Count > 0 ? hits[0].Node : null;
        }

        /// <summary>单场景选取第一个命中（按图层 → 对象 Order，默认倒序 = 最上层优先）。</summary>
        public static Node? Pick(
            EditorScene scene,
            Camera2D camera,
            Vector2 screenPos,
            SelectionOrderDirection direction = SelectionOrderDirection.Descending)
        {
            var hits = PickAll(scene, camera, screenPos, direction);
            return hits.Count > 0 ? hits[0].Node : null;
        }

        /// <summary>单场景拾取（相机取自该场景自身的自由相机；子场景没有相机时返回 null）。</summary>
        public static Node? Pick(EditorScene scene, Vector2 screenPos)
            => scene?.EditorCamera is Camera2D camera ? Pick(scene, camera, screenPos) : null;

        private static void CollectHits(EditorScene scene, Camera2D camera, Vector2 screenPos, List<ScenePickerHit> hits)
        {
            Vector2 world = camera.ScreenToWorld(screenPos);
            float tol = camera.ScreenLengthToWorld(10f); // 10 屏幕像素容差（含 presentScale）

            // ★ 编辑器自己的视口相机**不是场景内容**：它坐在原点，而"无 Sprite 节点"的 10px 兜底判据
            //   会让原点附近任意点击/拖拽都命中它 —— 实测表现为"拖画布图元时把视口相机拖走、画面跟着鼠标跑"。
            //   需要调相机请从层级面板选中（或用相机叠加层）。只排除这一台，用户自己的 Camera 节点照常可拾取。
            Node? editorCameraNode = scene.EditorCamera?.MountNode;

            var snapshot = scene.NodesSnapshot;
            for (int i = 0; i < snapshot.Count; i++)
            {
                var node = snapshot[i];
                if (!node.Enabled) continue;
                if (ReferenceEquals(node, editorCameraNode)) continue;
                var transform = node.Transform;
                if (transform == null) continue;

                Vector2 center = transform.GetWorldPosition2D();
                Vector2 half = Vector2.Zero;
                var sprite = node.Components.Get<Sprite>();
                if (sprite != null)
                {
                    center += sprite.Position;
                    // 与选中框/实际渲染同源：逻辑绘制尺寸 + WorldScale（含 Sprite.Scale）。
                    var size = sprite.LocalDrawSize;
                    Vector2 worldScale = sprite.WorldScale;
                    half = new Vector2(size.Width * Math.Abs(worldScale.X) * 0.5f, size.Height * Math.Abs(worldScale.Y) * 0.5f);
                }

                bool hit = false;

                // ★ Screen 模式画布：内容画在<b>视口像素空间</b>（不乘相机），拾取必须直接用屏幕坐标比对。
                //   走下面的世界坐标分支会永远不命中 —— GetLocalPickBounds 在 Screen 模式刻意返回空，
                //   而"到原点 10px"兜底比较的是 world（经相机反算），两者基准不同。
                if (node is StoneEngine.Rendering.Canvas.CanvasNode screenCanvas
                    && screenCanvas.Mode == StoneEngine.Rendering.Canvas.CanvasSpaceMode.Screen
                    && screenCanvas.TryGetContentBounds(out var screenLocal))
                {
                    Vector2 nodeScreenPos = transform.GetWorldPosition2D();
                    var screenBounds = new StoneEngine.Core.RectangleF(
                        nodeScreenPos.X + screenLocal.X, nodeScreenPos.Y + screenLocal.Y,
                        screenLocal.Width, screenLocal.Height);
                    // 只判包围盒、不再做"图元级"二次过滤：
                    // 画布是一整块内容区，点图元之间的空白也应该能选中节点
                    // （World 模式对 TileMap 做精确过滤是为了"置空格子不吃点击"，画布不适用）。
                    hit = screenBounds.Contains(screenPos.X, screenPos.Y);
                }
                else if (half != Vector2.Zero)
                {
                    hit = world.X >= center.X - half.X && world.X <= center.X + half.X &&
                          world.Y >= center.Y - half.Y && world.Y <= center.Y + half.Y;
                }
                // ★ 没有 Sprite 但"视觉上占一大片"的节点（TileMap 等）：用节点自己报的世界包围盒。
                //   否则只剩"到 Transform 原点的距离 ≤ 10px"这条判据 —— 用户必须精确点中原点才能选中整张地图
                //   （实测反馈：瓦片地图在视图中选中困难）。包围盒是**节点本地**空间（含渲染器偏移），这里按节点世界位置与缩放换算。
                else if (node is StoneEngine.Core.IWorldBoundsProvider boundsProvider
                         && boundsProvider.GetLocalContentBounds() is { IsEmpty: false } bounds)
                {
                    var nodeScale = transform.GetWorldScale2D();
                    float sx = Math.Abs(nodeScale.X), sy = Math.Abs(nodeScale.Y);
                    float x0 = center.X + bounds.X * sx;
                    float y0 = center.Y + bounds.Y * sy;
                    float x1 = x0 + bounds.Width * sx;
                    float y1 = y0 + bounds.Height * sy;
                    hit = world.X >= x0 && world.X <= x1 && world.Y >= y0 && world.Y <= y1;
                    if (hit)
                    {
                        // ★ 精确判据：TileMap 这类节点按"该格是否真的有瓦片"再筛一次
                        //   （包围盒内的置空区域不该吃点击 —— 用户实测反馈）
                        var localPoint = new Vector2((world.X - center.X) / (sx == 0f ? 1f : sx),
                                                     (world.Y - center.Y) / (sy == 0f ? 1f : sy));
                        hit = boundsProvider.ContainsLocalPoint(localPoint);
                    }
                }
                else if (node.GetComponent<StoneEngine.Skeletal.SkeletonRenderer>() is { } skeleton
                         && skeleton.TryGetWorldPickBounds(out Vector2 skMin, out Vector2 skMax))
                {
                    // 骨骼动画没有 Sprite：用**当前姿态可绘制内容的世界包围盒**（已含 Anchor/Pivot、Flip、节点世界矩阵）。
                    // 以前会落到“到 Transform 原点 ≤10px”兜底 → 必须点中脚底中心附近才能选中整个角色。
                    hit = world.X >= skMin.X && world.X <= skMax.X && world.Y >= skMin.Y && world.Y <= skMax.Y;
                }
                else
                {
                    hit = Vector2.Distance(world, center) <= tol;
                }

                if (!hit) continue;
                (RenderLayer layer, int objectOrder) = SelectionKeyOf(node);
                hits.Add(new ScenePickerHit(scene, node, layer, objectOrder));
            }
        }

        /// <summary>
        /// 节点的选择排序键：取节点最上层可渲染项（节点自身或启用的可渲染组件，优先 Visible）的
        /// (图层绘制顺序, 层内 Order)。无任何可渲染项时回退 (Default, 0)。
        /// </summary>
        private static (RenderLayer Layer, int Order) SelectionKeyOf(Node node)
        {
            bool hasVisible = false, hasAny = false;
            RenderLayer visibleLayer = RenderLayer.Default, anyLayer = RenderLayer.Default;
            int visibleOrder = 0, anyOrder = 0;

            static bool Higher(RenderLayer layer, int order, bool have, RenderLayer bestLayer, int bestOrder)
                => !have || layer.Order > bestLayer.Order || (layer.Order == bestLayer.Order && order > bestOrder);

            void Consider(IRenderable<IRenderer> r)
            {
                RenderLayer layer = r.Layer ?? RenderLayer.Default;
                int order = r.Order;
                if (Higher(layer, order, hasAny, anyLayer, anyOrder))
                {
                    anyLayer = layer;
                    anyOrder = order;
                    hasAny = true;
                }
                if (r.Visible && Higher(layer, order, hasVisible, visibleLayer, visibleOrder))
                {
                    visibleLayer = layer;
                    visibleOrder = order;
                    hasVisible = true;
                }
            }

            if (node is IRenderable<IRenderer> self) Consider(self);
            foreach (var comp in node.Components)
            {
                if (comp is Component component && !component.Enabled) continue;
                if (comp is IRenderable<IRenderer> renderable) Consider(renderable);
            }

            if (hasVisible) return (visibleLayer, visibleOrder);
            if (hasAny) return (anyLayer, anyOrder);
            return (RenderLayer.Default, 0);
        }

        private static void SortHits(List<ScenePickerHit> hits, SelectionOrderDirection direction)
        {
            if (hits.Count < 2) return;
            hits.Sort((a, b) => CompareSelectionKeys(
                a.LayerOrder, a.ObjectOrder, a.Node.Name, a.Node.Guid,
                b.LayerOrder, b.ObjectOrder, b.Node.Name, b.Node.Guid,
                direction));
        }

        /// <summary>
        /// 纯排序比较（便于无头回归）：先图层绘制顺序，再对象 Order；仅在后两者完全相等时用
        /// 节点名 / Guid 做确定性兜底。<b>不使用父子/兄弟/场景顺序。</b>
        /// 返回值 &lt; 0 表示 A 排在 B 前面（先被选中/列在更上方）。
        /// </summary>
        public static int CompareSelectionKeys(
            int layerOrderA, int objectOrderA, string? nameA, Guid guidA,
            int layerOrderB, int objectOrderB, string? nameB, Guid guidB,
            SelectionOrderDirection direction = SelectionOrderDirection.Descending)
        {
            int cmp = layerOrderA.CompareTo(layerOrderB);
            if (cmp == 0) cmp = objectOrderA.CompareTo(objectOrderB);
            if (cmp == 0) cmp = string.CompareOrdinal(nameA ?? string.Empty, nameB ?? string.Empty);
            if (cmp == 0) cmp = guidA.CompareTo(guidB);
            // 升序键（层低→高）在 Ascending 时直接保留；Descending 时整体反转（层高→低）。
            return direction == SelectionOrderDirection.Descending ? -cmp : cmp;
        }
    }
}
