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
    /// <summary>
    /// 场景拾取器：屏幕坐标 → 世界坐标 → 命中节点。
    /// 候选规则：Sprite 世界包围盒包含光标（优先）或变换世界位置距光标 ≤ 阈值；
    /// 「最上层」= <b>场景列表靠前者优先</b>（列表应为「最上层子场景在前」的顺序），
    /// 同一场景内则快照后序（绘制次序更靠后）优先。
    /// </summary>
    public static class ScenePicker
    {
        /// <summary>
        /// 跨场景拾取。传入的场景列表应为<b>最上层在前</b>（请把子场景列表反转后传）
        /// 与一个共享的相机 —— 组合场景里所有场景共用同一世界坐标系与同一个视口相机。
        /// </summary>
        /// <param name="scenesTopFirst">待拾取的场景，最上层在前。</param>
        /// <param name="camera">视口相机（根编辑场景的自由相机）。</param>
        /// <param name="screenPos">屏幕坐标。</param>
        /// <returns>命中的节点；无命中返回 null。</returns>
        public static Node? Pick(IReadOnlyList<EditorScene> scenesTopFirst, Camera2D camera, Vector2 screenPos)
        {
            if (camera == null) return null;
            foreach (var scene in scenesTopFirst)
            {
                var hit = Pick(scene, camera, screenPos);
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>单场景拾取（使用给定相机）。</summary>
        public static Node? Pick(EditorScene scene, Camera2D camera, Vector2 screenPos)
        {
            if (scene == null || camera == null) return null;

            Vector2 world = camera.ScreenToWorld(screenPos);
            float tol = camera.ScreenLengthToWorld(10f); // 10 屏幕像素容差（含 presentScale）

            // ★ 编辑器自己的视口相机**不是场景内容**：它坐在原点，而"无 Sprite 节点"的 10px 兜底判据
            //   会让原点附近任意点击/拖拽都命中它 —— 实测表现为"拖画布图元时把视口相机拖走、画面跟着鼠标跑"。
            //   需要调相机请从层级面板选中（或用相机叠加层）。只排除这一台，用户自己的 Camera 节点照常可拾取。
            Node? editorCameraNode = scene.EditorCamera?.MountNode;

            Node? best = null;
            int bestIndex = -1;
            int[] bestOrderPath = Array.Empty<int>();   // 叠放次序路径（根 → 节点，逐级排序值）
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
                //   否则只剩"到 Transform 原点的距离 ≤ 10px"这条判据 —— 用户必须精确点中原点才能选中整张地图\r\n                //   （实测反馈：瓦片地图在视图中选中困难）。包围盒是**节点本地**空间（含渲染器偏移），这里按节点世界位置与缩放换算。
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

                // ★ 叠放次序优先：谁"在上面"由 (逐级排序值) 决定，键相等时再看节点树前序下标。
                //   逐级比较 ⇒ **子节点永远待在父节点的槽位内**（盖不过父节点更靠前的兄弟）——
                //   这正是层级面板里看到的叠放关系；旧实现是"快照下标最大者赢"，完全忽略「排序」值。
                var orderPath = OrderPathOf(scene, node);
                int cmp = StoneEngine.Editor.NodeOrdering.ComparePaths(orderPath, bestOrderPath);
                if (hit && (best == null || cmp > 0 || (cmp == 0 && i > bestIndex)))
                {
                    best = node;
                    bestIndex = i;
                    bestOrderPath = orderPath;
                }
            }
            return best;
        }

        /// <summary>节点的层级次序路径（根 → 该节点；每级 = 该节点在其兄弟中的叠放次序）。</summary>
        private static int[] OrderPathOf(EditorScene scene, Node node)
        {
            var levels = new List<int>();
            for (var n = node; n != null && !ReferenceEquals(n, scene.Nodes.Root); n = n.Parent)
            {
                int order = 0;
                bool any = false;
                foreach (var comp in n.Components)
                {
                    if (comp is StoneEngine.Rendering.IRenderable<StoneEngine.Rendering.IRenderer> r && r.Visible)
                    {
                        if (!any) { order = r.Order; any = true; }
                        else if (r.Order > order) order = r.Order;
                    }
                }
                levels.Add(order);
            }
            levels.Reverse();
            return levels.ToArray();
        }

        /// <summary>单场景拾取（相机取自该场景自身的自由相机；子场景没有相机时返回 null）。</summary>
        public static Node? Pick(EditorScene scene, Vector2 screenPos)
            => scene?.EditorCamera is Camera2D camera ? Pick(scene, camera, screenPos) : null;
    }
}
