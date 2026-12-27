using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Audio;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Gui;
using StoneEngine.Editor.Scenes;
using StoneEngine.GUI;
using StoneEngine.Nodes;
using GuiControl = StoneEngine.GUI.Control;
using StoneEngine.Particles;
using StoneEngine.Physics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Lighting;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Triggers;
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;
using RectangleF = StoneEngine.Core.RectangleF;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>
    /// 编辑器视口叠层：挂 RenderManager.Rendered（场景已渲染进窗口）之后，
    /// 用 DebugDraw 绘制网格背景 + 选中节点高亮框。
    /// </summary>
    public static class EditorOverlay
    {
        private const float BaseGridStep = 128f;

        /// <summary>网格 + 选中框（在 Rendered 事件中调用）。</summary>
        public static void Draw(EngineGame app, SpriteBatch spriteBatch, EditorScene? scene, Node? selected)
        {
            if (scene?.EditorCamera == null) return;

            // ★ 网格改在「呈现目标像素空间」绘制（而不是世界空间交给相机矩阵）：
            //   视口化后世界→目标是非整数缩放，极淡（alpha 14）的细线在亚像素位置上会被
            //   采样淡化甚至抹掉 ⇒ 表现为"某些行/列消失、像合并成 2×1 大格"，且随缩放变化。
            //   自己用相机矩阵换算端点 + 取整 + 1px 线宽，即可完全免疫。
            // ★ 背景网格：可开关 + 可换色（视图菜单），且**瓦片编辑模式下自动隐藏** ——
            //   否则 128px 的参考网格会和瓦片格子的网格叠在一起，视觉完全乱掉（用户明确反馈过）。
            bool showGrid = true, tileEditMode = false, showPhysics = false;
            bool showTriggers = false, showLights = false, showParticles = false;
            bool showCameras = false, showAudioListener = false, showAllCameras = false;
            Camera2D? gizmoCamera = null;
            bool hideGridForGui = false;
            bool showAIDebug = false;
            EditorApp? aiEditorApp = null;
            uint gridRgb = 0xFFFFFF;
            if (app is EditorApp editorAppForGrid)
            {
                aiEditorApp = editorAppForGrid;
                showGrid = editorAppForGrid.Flags.ShowGrid;
                gridRgb = editorAppForGrid.Flags.GridColorRgb;
                tileEditMode = editorAppForGrid.TileEditMode;
                hideGridForGui = editorAppForGrid.GuiEditMode && editorAppForGrid.Flags.GuiHideGridOnGui;
                showPhysics = editorAppForGrid.Flags.ShowPhysicsDebug;
                showTriggers = editorAppForGrid.Flags.ShowTriggerOverlay;
                showLights = editorAppForGrid.Flags.ShowLightOverlay;
                showParticles = editorAppForGrid.Flags.ShowParticleBounds;
                // ★ 2026-12-18 用户定调：相机取景框**只由 CameraGizmo 在选中 Camera2D 组件时绘制**
                //   （带角点手柄的那套为最终样式）。仅选中相机节点时不再叠加另一套视锥框，
                //   否则选中组件时两套取景框会重叠。调试开关「所有相机视锥」仍可强制全显，
                //   但会跳过当前由 CameraGizmo 绘制的那台，避免再次叠框。
                showAllCameras = editorAppForGrid.Flags.ShowCameraFrustum;
                gizmoCamera = editorAppForGrid.EditComponentType == typeof(Camera2D)
                    ? selected?.GetComponent<Camera2D>()
                    : null;
                showCameras = showAllCameras;
                showAudioListener = editorAppForGrid.Flags.ShowAudioListener;
                showAIDebug = editorAppForGrid.Flags.ShowAIDebug;
            }
            if (showGrid && !tileEditMode && !hideGridForGui)
            {
                using var grid = DebugDraw.Screen(spriteBatch);
                DrawGrid(grid, scene.EditorCamera, new Color((byte)((gridRgb >> 16) & 0xFF),
                    (byte)((gridRgb >> 8) & 0xFF), (byte)(gridRgb & 0xFF)));
            }

            // 物理调试先画，选中框/瓦片碰撞轮廓后画：否则选中 TileMap 的橙色轮廓会被
            // “所有刚体”调试层的青色覆盖（自检 4.6AN 的紧橙像素会变成 0）。
            if (showLights)
                DrawLightOverlay(spriteBatch, scene, selected);
            if (showPhysics)
                DrawPhysicsDebug(spriteBatch, scene, selected);
            if (showTriggers)
                DrawTriggerOverlay(spriteBatch, scene, selected);
            if (showParticles)
                DrawParticleBoundsOverlay(spriteBatch, scene, selected);
            if (showCameras)
                DrawCameraFrustumOverlay(spriteBatch, scene, showAllCameras, gizmoCamera);
            if (showAudioListener)
                DrawAudioListenerOverlay(spriteBatch, scene, selected);
            // AI 调试叠加（视图 → 视口叠加 → AI 调试）：仅当前选中节点挂了 AI 组件时产生图形，
            // 未选中/无 AI 组件/开关关闭时零影响；画在选中框之前，保证原有选中框仍在最上层。
            if (showAIDebug && aiEditorApp != null)
                AIOverlay.Draw(aiEditorApp, spriteBatch, scene, selected);

            // P4 骨骼调试叠加（SkeletalDebugDraw）：视图 → 视口叠加 → 骨骼调试（总开关，默认关）；
            // 仅选中节点 / 全部骨架 + 图层位掩码；用现有 DebugDraw.World + 编辑器相机；画在选中框之前。
            // 关时 DrawForEditor 首行快路径返回 0（不枚举场景/不建 DebugDraw 作用域）。
            if (app is EditorApp skeletonDebugApp)
                SkeletalDebugOverlay.DrawForEditor(skeletonDebugApp, spriteBatch, scene, selected);

            if (selected != null
                && !(selected is IEditorNodePolicy policy && policy.IsTransformLocked))
            {
                DrawSelection(spriteBatch, scene, selected);
            }

            // 瓦片编辑叠加层（非瓦片模式时内部直接返回）：与选中框同处世界空间、最后画（在最上层）
            if (app is EditorApp editorApp)
            {
                Tilemap.TilemapOverlay.Draw(editorApp, spriteBatch, scene!);
                // 画布叠加层：让 CanvasNode（资产边界/设计尺寸/选中角标）在视口里可见
                CanvasEdit.CanvasOverlay.Draw(editorApp, spriteBatch, scene, selected);
                if (editorApp.GuiEditMode && !editorApp.IsPlaying && selected != null)
                    DrawGuiOverlay(editorApp, selected, spriteBatch);
            }
        }

        /// <summary>
        /// GUI 功能节点编辑模式：在屏幕（视口 RT 像素）空间画控件设计框 + 选中高亮 + 缩放手柄 +
        /// 对齐参考线 + 框选矩形。
        /// <para>
        /// ★ 有会话时以<b>资产的设计矩形</b>为准（这才是正在编辑的东西；Label 这类运行时自适应尺寸的
        /// 控件不会让选中框跟着文本跑）；只有资产缺失时才退回运行时控件的实际布局。
        /// </para>
        /// <para>
        /// ★ 工作区轮廓默认只在<b>选中</b>（或鼠标悬停）时出现：未选中控件不描边，避免满屏框线压住预览。
        /// 需要看全部控件边界时走视图菜单的「GUI 编辑 → 显示控件轮廓」（GuiShowControlOutlines）。
        /// </para>
        /// </summary>
        private static void DrawGuiOverlay(EditorApp app, Node selected, SpriteBatch spriteBatch)
        {
            using var g = DebugDraw.Screen(spriteBatch);
            GuiEditSession? session = app.ActiveGuiSession;
            GuiDesignTransform transform = app.GuiViewTransform;
            var rootColor = new Color(80, 190, 255, 210);
            var childColor = new Color(255, 190, 70, 150);
            var hiddenColor = new Color(150, 150, 160, 70);
            var hoverColor = new Color(140, 255, 180, 230);
            var selectedColor = new Color(255, 120, 40, 255);
            var handleFill = new Color(255, 255, 255, 255);

            if (session?.Root != null)
            {
                // 设计框（designWidth×designHeight：Fit 模式下会带居中偏移）
                if (app.Flags.GuiShowDesignFrame && session.Asset != null)
                {
                    Rectangle frame = transform.ToTarget(GuiTreeLayout.DesignFrame(session.Asset));
                    g.DrawRectangle(new Vector2(frame.X, frame.Y), new Vector2(frame.Width, frame.Height),
                        new Color(120, 120, 140, 160), 1f);
                }

                GuiNodeData? hover = app.GuiViewport?.Hover;
                // ★ 默认只画「选中控件」的工作区轮廓：未选中控件一律不描边，否则整屏框线会压住界面预览
                //   （与组合控件编辑面板 DrawOverlay 的策略一致）。
                //   - 需要一次看清所有控件边界时，视图菜单「GUI 编辑 → 显示控件轮廓」可打开（GuiShowControlOutlines）；
                //   - 悬停提示不受该开关影响：鼠标指向哪个控件就淡描一个框，密集布局里靠它确认目标；
                //   - 选中框不再按「后绘控件遮挡」收起：选中的东西必须看得见，遮挡时宁可框线压在覆盖控件上。
                bool showAllOutlines = app.Flags.GuiShowControlOutlines;
                var overlayEntries = session.FlattenEntries()
                    .Where(e => !GuiControlFactory.IsNonVisual(e.Node.Type)
                                && !IsInHiddenTabPage(session, e.Node))
                    .ToList();
                foreach (GuiLayoutEntry entry in overlayEntries)
                {
                    // 设计坐标 → 视口像素（缩放模式 None 时是恒等变换，行为与上一轮一致）
                    Rectangle rect = transform.ToTarget(entry.Rect);
                    if (session.IsSelected(entry.Node))
                    {
                        // 根面板选中：只画边框，不铺选中色（整屏高亮会挡住画面）。
                        if (!session.IsRoot(entry.Node))
                        {
                            g.FillRectangle(new Vector2(rect.X, rect.Y), new Vector2(rect.Width, rect.Height),
                                new Color(255, 120, 40, 26));
                        }
                        g.DrawRectangle(new Vector2(rect.X, rect.Y), new Vector2(rect.Width, rect.Height),
                            selectedColor, 2f);
                        continue;
                    }
                    bool isHover = ReferenceEquals(entry.Node, hover);
                    if (!isHover && !showAllOutlines) continue;
                    Color color = !entry.Visible ? hiddenColor
                        : isHover ? hoverColor
                        : entry.Depth == 0 ? rootColor : childColor;
                    g.DrawRectangle(new Vector2(rect.X, rect.Y), new Vector2(rect.Width, rect.Height),
                        color, entry.Depth == 0 ? 2f : 1f);
                }

                // 手柄：单选 = 控件框；多选 = 选中集外接框（整体缩放）。TabPage 无手柄（位置由 TabControl 决定）；
                // 根面板固定，选中根面板（或包含根面板）时不提供手柄。
                // 选中框/手柄都不再按后绘遮挡收起，只要求主选中项本身在叠加层内（非提示层、非隐藏页）。
                bool primaryInOverlay = session.Primary != null
                                        && overlayEntries.Any(e => ReferenceEquals(e.Node, session.Primary));
                bool handleEligible = session.Selection.Count >= 1 && session.Primary != null
                                      && primaryInOverlay
                                      && !GuiControlFactory.IsTabPage(session.Primary.Type)
                                      && !GuiControlFactory.IsNonVisual(session.Primary.Type)
                                      && !session.Selection.Any(n => session.IsRoot(n)
                                          || GuiControlFactory.IsNonVisual(n.Type))
                                      && !(session.Selection.Count == 1
                                           && GuiControlFactory.IsAutoSized(session.Primary.Type));
                if (handleEligible)
                {
                    Rectangle designRect = session.Selection.Count == 1
                        ? session.AbsoluteRectOf(session.Primary)
                        : GuiTreeLayout.UnionRect(
                            session.FlattenEntries()
                                .Where(e => session.IsSelected(e.Node)
                                            && !GuiControlFactory.IsTabPage(e.Node.Type)
                                            && !GuiControlFactory.IsNonVisual(e.Node.Type))
                                .Select(e => e.Rect).ToList());
                    Rectangle rect = transform.ToTarget(designRect);
                    GuiHandleKind[] handles =
                    {
                        GuiHandleKind.TopLeft, GuiHandleKind.Top, GuiHandleKind.TopRight,
                        GuiHandleKind.Right, GuiHandleKind.BottomRight, GuiHandleKind.Bottom,
                        GuiHandleKind.BottomLeft, GuiHandleKind.Left,
                    };
                    foreach (GuiHandleKind kind in handles)
                    {
                        Rectangle handle = GuiTreeLayout.HandleRect(rect, kind, GuiViewportController.HandleSize);
                        if (handle.Width <= 0 || handle.Height <= 0) continue;
                        g.FillRectangle(new Vector2(handle.X, handle.Y), new Vector2(handle.Width, handle.Height),
                            handleFill);
                        g.DrawRectangle(new Vector2(handle.X, handle.Y), new Vector2(handle.Width, handle.Height),
                            selectedColor, 1f);
                    }
                }

                // 页条拖拽：高亮所有页标签 + 落点页
                GuiViewportController? pageTabDrag = app.GuiViewport;
                if (pageTabDrag is { IsPageTabDragging: true, PageTabDragControl: not null })
                {
                    IReadOnlyList<Rectangle> tabRects = GuiPageLayout.TryGetPageTabRects(
                        app, pageTabDrag.PageTabDragControl);
                    for (int i = 0; i < tabRects.Count; i++)
                    {
                        Rectangle tabRect = transform.ToTarget(tabRects[i]);
                        bool isTarget = i == pageTabDrag.PageTabTargetIndex;
                        g.FillRectangle(new Vector2(tabRect.X, tabRect.Y),
                            new Vector2(tabRect.Width, tabRect.Height),
                            isTarget ? new Color(255, 120, 40, 64) : new Color(80, 190, 255, 26));
                        g.DrawRectangle(new Vector2(tabRect.X, tabRect.Y),
                            new Vector2(tabRect.Width, tabRect.Height),
                            isTarget ? selectedColor : new Color(80, 190, 255, 170), isTarget ? 2f : 1f);
                    }
                }
            }
            else
            {
                // 资产缺失：退回运行时控件实际布局（用 AbsoluteLocation，父容器偏移不会错位）
                var ui = selected.GetComponent<UIDesktop>();
                if (ui?.Desktop == null) return;
                foreach (GuiControl control in ui.Desktop.Controls)
                    DrawGuiControlRect(g, control, 0, rootColor, childColor);
            }

            // 拖拽对齐参考线 / 框选（设计坐标 → 视口像素）
            GuiViewportController? controller = app.GuiViewport;
            if (controller != null)
            {
                var guideColor = new Color(255, 90, 200, 230);
                foreach (GuiGuide guide in controller.Guides)
                {
                    if (guide.Vertical)
                    {
                        Vector2 from = transform.ToTarget(new Vector2(guide.Position, guide.From));
                        Vector2 to = transform.ToTarget(new Vector2(guide.Position, guide.To));
                        g.DrawLine(from, to, guideColor, 1f);
                    }
                    else
                    {
                        Vector2 from = transform.ToTarget(new Vector2(guide.From, guide.Position));
                        Vector2 to = transform.ToTarget(new Vector2(guide.To, guide.Position));
                        g.DrawLine(from, to, guideColor, 1f);
                    }
                }
                // 拖拽换父：目标容器高亮框（青色实线 + 名称），提示这次松手会把控件移进哪个容器
                Rectangle dropFrame = controller.DropTargetFrame;
                if (dropFrame.Width > 0 || dropFrame.Height > 0)
                {
                    Rectangle target = transform.ToTarget(dropFrame);
                    g.DrawRectangle(new Vector2(target.X, target.Y), new Vector2(target.Width, target.Height),
                        new Color(90, 220, 255, 240), 2f);
                    // 容器名不做文字绘制：叠加层没有可用 IFont（传 null 会在 DebugDraw 里 NRE）。
                    // 需要名字时用四角加重描边区分，或后续接入编辑器字体再补。
                }
                Rectangle marqueeDesign = controller.Marquee;
                if (marqueeDesign.Width > 0 || marqueeDesign.Height > 0)
                {
                    Rectangle marquee = transform.ToTarget(marqueeDesign);
                    var marqueeColor = new Color(120, 200, 255, 210);
                    g.FillRectangle(new Vector2(marquee.X, marquee.Y), new Vector2(marquee.Width, marquee.Height),
                        new Color(120, 200, 255, 28));
                    g.DrawRectangle(new Vector2(marquee.X, marquee.Y), new Vector2(marquee.Width, marquee.Height),
                        marqueeColor, 1f);
                }
            }
        }

        /// <summary>该节点是否位于一个「未选中」的 TabPage 里（这类节点不进叠加层，避免多页重叠绘制）。</summary>
        private static bool IsInHiddenTabPage(GuiEditSession session, GuiNodeData node)
        {
            GuiNodeData? current = node;
            while (current != null)
            {
                if (GuiControlFactory.IsTabPage(current.Type)
                    && session.VisibleOverride?.Invoke(current) == false)
                    return true;
                current = session.ParentOf(current);
            }
            return false;
        }

        private static void DrawGuiControlRect(DebugDraw g, GuiControl control, int depth,
            Color rootColor, Color childColor)
        {
            // 子控件的 Location 相对父容器 ⇒ 必须用绝对位置，否则嵌套容器里的控件框会全部错位。
            var bounds = new Rectangle(control.AbsoluteLocation, control.Size);
            g.DrawRectangle(new Vector2(bounds.X, bounds.Y),
                new Vector2(bounds.Width, bounds.Height),
                depth == 0 ? rootColor : childColor, depth == 0 ? 2f : 1f);
            foreach (GuiControl child in control.Controls)
                DrawGuiControlRect(g, child, depth + 1, rootColor, childColor);
        }

        /// <summary>
        /// 自适应网格：根据相机缩放动态调整网格间距，保证缩小时不错乱、放大时不过密。
        /// 网格步长按 2 的幂次缩放，始终对齐到 BaseGridStep 的整数倍。
        /// </summary>
        private static void DrawGrid(DebugDraw g, Camera2D cam, Color rgb)
        {
            // 调用方传入的是「屏幕（呈现目标像素）空间」的 DebugDraw；这里自己换算端点并取整。
            var toPixels = cam.GetViewToScreenMatrix();
            float zoom = Math.Max(0.001f, cam.Zoom);
            float viewW = cam.Bounds.Width / zoom;
            float viewH = cam.Bounds.Height / zoom;

            // 目标屏幕间距约 128px，反推世界步长，再按 2 的幂次对齐到 BaseGridStep
            float desiredWorldStep = BaseGridStep / zoom;
            float factor = (float)Math.Pow(2.0, Math.Round(Math.Log(desiredWorldStep / BaseGridStep, 2.0)));
            float step = BaseGridStep * Math.Max(0.0625f, factor);

            // 可见世界范围（含一圈边距，避免边缘线条闪烁）
            float left = cam.Position.X - viewW * 0.5f - step;
            float right = cam.Position.X + viewW * 0.5f + step;
            float top = cam.Position.Y - viewH * 0.5f - step;
            float bottom = cam.Position.Y + viewH * 0.5f + step;

            // 对齐到步长整数倍
            float startX = (float)Math.Floor(left / step) * step;
            float endX = (float)Math.Ceiling(right / step) * step;
            float startY = (float)Math.Floor(top / step) * step;
            float endY = (float)Math.Ceiling(bottom / step) * step;

            var minor = new Color((int)rgb.R, (int)rgb.G, (int)rgb.B, 14);
            // 每 4 条线画一条稍亮的主网格线
            var major = new Color((int)rgb.R, (int)rgb.G, (int)rgb.B, 30);
            _ = zoom; // 线宽改由目标像素空间的 1px 表达（见下方循环）

            for (float x = startX; x <= endX; x += step)
            {
                bool isMajor = Math.Abs(Math.Round(x / (step * 4)) - x / (step * 4)) < 0.001f;
                var p0 = Vector2.Transform(new Vector2(x, top), toPixels);
                var p1 = Vector2.Transform(new Vector2(x, bottom), toPixels);
                float px = MathF.Round(p0.X); // 整数对齐：避免亚像素淡化
                g.DrawLine(px, MathF.Round(p0.Y), px, MathF.Round(p1.Y), isMajor ? major : minor, 1f);
            }
            for (float y = startY; y <= endY; y += step)
            {
                bool isMajor = Math.Abs(Math.Round(y / (step * 4)) - y / (step * 4)) < 0.001f;
                var p0 = Vector2.Transform(new Vector2(left, y), toPixels);
                var p1 = Vector2.Transform(new Vector2(right, y), toPixels);
                float py = MathF.Round(p0.Y);
                g.DrawLine(MathF.Round(p0.X), py, MathF.Round(p1.X), py, isMajor ? major : minor, 1f);
            }
        }

        private static void DrawSelection(SpriteBatch sb, EditorScene scene, Node selected)
        {
            var cam = scene.EditorCamera!;
            var transform = selected.Transform;
            if (transform == null) return;

            // 默认标记方框也走节点世界矩阵（含旋转）→ 无 Sprite/无本地包围盒的节点旋转 45° 时 AABB 同样变化。
            WorldAabb marker = NodeWorldBounds.FallbackMarker(selected);
            Vector2 center = marker.Center;
            Vector2 half = marker.Half;
            var sprite = selected.Components.Get<Sprite>();
            if (sprite != null && NodeWorldBounds.TryGetSpriteAabb(selected, sprite, out WorldAabb spriteAabb))
            {
                // ★ 旋转纳入包围盒：逻辑绘制矩形按 Pivot/Sprite.Position/Sprite.Rotation/Sprite.Scale 与
                //   节点世界旋转/缩放变换四角后取 AABB；不能用未旋转的 half（旋转后四角变化，AABB 随之变化）。
                //   仍用 LocalDrawSize（SizeMode/SizeAbsolute），不能用贴图 SourceSize（8× 贴图会放大 8 倍）。
                center = spriteAabb.Center;
                half = spriteAabb.Half;
            }
            // ★ 碰撞体调试轮廓：TileMapCollision2D 的产物是**运行期节点**（不进文档层级面板），
            //   所以在这里直接把它生成的所有碰撞体画出来 —— 这是"单独调试碰撞"的入口。
            //   ★★ 判据/遍历必须用**全集口径**（AllArtifactCount / AllArtifacts）：
            //     分块图层（Chunking 默认开 ⇒ 编辑器里是常态）的产物归档在"块注册表"里，
            //     旧的 Artifacts（仅稠密图层）在分块地图上恒为空 ⇒ 整段被跳过、轮廓永不显示
            //     （用户报障根因：TileMapCollision2D 已生效但视口无橙色轮廓、检查器恒"0 个"）。
            // ★★ 橙色（碰撞体）与蓝色（非碰撞层内容轮廓）必须**并存**：历史缺陷（用户报障
            //   "没有碰撞体的层为什么不用蓝色轮廓描边了"）里本段与下面的"内容轮廓"分支是
            //   if / else-if 互斥 ⇒ 地图一旦挂了碰撞组件并产出碰撞体，蓝色分支整段被跳过。
            //   （AllArtifactCount 不再作为进入条件：无产物时下面的循环自然空转，蓝轮廓仍要画）
            if (selected is StoneEngine.Tilemap.TileMap collisionMap
                && collisionMap.GetComponent<StoneEngine.Tilemap.Functional.TileMapCollision2D>() is { } colliderComp)
            {
                // ★★ 橙色碰撞体轮廓必须收进**独立作用域**：DebugDraw.World 内部是
                //   SpriteBatch.Begin/End，嵌套 Begin 会抛 "Begin cannot be called again until
                //   End has been successfully called"（异常被 Overlay 的 try/catch 吞掉 ⇒ 蓝轮廓静默不画，
                //   2026-10-16 实测踩过）—— `using var` 的作用域终点就是这里的大括号。
                {
                    var colScale = transform.GetWorldScale2D();
                    float colSx = Math.Abs(colScale.X), colSy = Math.Abs(colScale.Y);
                    using var gCol = DebugDraw.World(sb, cam);
                    float colThick = Math.Max(1f, cam.ScreenLengthToWorld(1.5f));
                    var colColor = new Color(255, 140, 60, 235);   // 橙：碰撞体（与选中框青色区分）
                    foreach (var artifact in colliderComp.AllArtifacts)
                    {
                        var rb = artifact.GetComponent<StoneEngine.Physics.RigidBody2D>();
                        if (rb == null) continue;
                        var c = artifact.Transform.GetWorldPosition2D();   // 已含节点变换（含缩放）
                        // 盒：四边（数据驱动判断，不依赖枚举名）
                        if (rb.BoxSize.X > 0f && rb.BoxSize.Y > 0f)
                        {
                            float hw = Math.Abs(rb.BoxSize.X * colSx) * 0.5f;
                            float hh = Math.Abs(rb.BoxSize.Y * colSy) * 0.5f;
                            var a = new Vector2(c.X - hw, c.Y - hh);
                            var b = new Vector2(c.X + hw, c.Y - hh);
                            var d = new Vector2(c.X + hw, c.Y + hh);
                            var e = new Vector2(c.X - hw, c.Y + hh);
                            gCol.DrawLine(a, b, colColor, colThick);
                            gCol.DrawLine(b, d, colColor, colThick);
                            gCol.DrawLine(d, e, colColor, colThick);
                            gCol.DrawLine(e, a, colColor, colThick);
                        }
                        // 多边形（斜坡/自定义形状）：闭合折线
                        var verts = rb.PolygonVertices;
                        if (verts != null && verts.Count >= 3)
                        {
                            for (int i = 0; i < verts.Count; i++)
                            {
                                var p0 = verts[i];
                                var p1 = verts[(i + 1) % verts.Count];
                                gCol.DrawLine(
                                    new Vector2(c.X + p0.X * colSx, c.Y + p0.Y * colSy),
                                    new Vector2(c.X + p1.X * colSx, c.Y + p1.Y * colSy),
                                    colColor, colThick);
                            }
                        }
                        // ★ 闭环链（Union 模式的大多边形）：顶点在 LoopVertices（BoxSize=0、PolygonVertices 空）
                        //   —— 不补这段，Union（组件默认）下橙色轮廓会整体消失：与"碰撞体不显示"同类静默回归。
                        //   数据驱动判断（不依赖枚举名），顶点相对节点、可凹、自动闭合；行数 = 顶点数（长边界可上千条）。
                        var loopVerts = rb.LoopVertices;
                        if (loopVerts != null && loopVerts.Count >= 3)
                        {
                            for (int i = 0; i < loopVerts.Count; i++)
                            {
                                var p0 = loopVerts[i];
                                var p1 = loopVerts[(i + 1) % loopVerts.Count];
                                gCol.DrawLine(
                                    new Vector2(c.X + p0.X * colSx, c.Y + p0.Y * colSy),
                                    new Vector2(c.X + p1.X * colSx, c.Y + p1.Y * colSy),
                                    colColor, colThick);
                            }
                        }
                    }
                }

                // ★ 蓝：**非碰撞层**的内容轮廓 —— 与橙色碰撞盒同帧并存（用户报障的诉求）。
                //   排除掩码用 colliderComp.EffectiveMask（★ 不是 HandledMask）：回退模式下
                //   后者不含 Render ⇒ 排除不掉任何层；EffectiveMask 此时并入 Render ⇒ 排除后
                //   为空，语义正好是"看得见的瓦片都参与碰撞 ⇒ 没有非碰撞层"。
                var nonCollisionOutline = collisionMap.GetLocalContentOutlineExcluding(colliderComp.EffectiveMask);
                if (nonCollisionOutline.Count > 0)
                    DrawTileMapOutline(sb, selected, cam, nonCollisionOutline);
                return;   // 已画真实轮廓（橙/蓝其一或两者）⇒ 不再画末尾的兜底小方框
            }
            // ★ TileMap 这类功能性节点：优先画**非空瓦片的阶梯轮廓**（贴合实际形状），拿不到轮廓才退回矩形
            else if (selected is StoneEngine.Tilemap.TileMap tileMapSel
                     && tileMapSel.GetLocalContentOutline() is { Count: > 0 } outline)
            {
                DrawTileMapOutline(sb, selected, cam, outline);
                return;
            }
            else if (selected is StoneEngine.Core.IWorldBoundsProvider boundsProvider
                     && boundsProvider.GetLocalContentBounds() is { IsEmpty: false } bounds)
            {
                // ★ 与拾取同源、但用**内容轮廓**：TileMap 是功能性特殊节点，选中框必须贴合"实际有瓦片的区域"，
                //   否则整张网格里成片空白会让框看起来比内容大得多（用户明确要求）。
                //   （否则选中框只有原点周围 48×48，看不出"整张地图被选中了"）
                // 本地内容包围盒 → 节点世界矩阵（含旋转/缩放/父级）四角的世界 AABB。
                WorldAabb contentAabb = NodeWorldBounds.TransformLocalBounds(transform, bounds);
                center = contentAabb.Center;
                half = contentAabb.Half;
            }
            else if (selected.GetComponent<StoneEngine.Skeletal.SkeletonRenderer>() is { } skeletonSel
                     && skeletonSel.TryGetWorldPickBounds(out Vector2 skMin, out Vector2 skMax))
            {
                // 骨骼动画：选中框 = 当前姿态内容的真实世界 AABB（与 ScenePicker 同一判据，含 Anchor/Flip/旋转缩放）
                center = (skMin + skMax) * 0.5f;
                half = new Vector2(Math.Max(8f, (skMax.X - skMin.X) * 0.5f), Math.Max(8f, (skMax.Y - skMin.Y) * 0.5f));
            }
            half = new Vector2(Math.Max(NodeWorldBounds.SelectionMinHalf, half.X),
                               Math.Max(NodeWorldBounds.SelectionMinHalf, half.Y));

            using var g = DebugDraw.World(sb, cam);
            var min = center - half;
            var max = center + half;
            var accent = new Color(88, 200, 255, 230);
            // 线宽随相机缩放反比 → 屏幕恒定约 2px（zoom 放大/缩小时边缘线不再因亚像素消失）
            float thick = Math.Max(1f, cam.ScreenLengthToWorld(2f));
            g.DrawLine(min, new Vector2(max.X, min.Y), accent, thick);
            g.DrawLine(new Vector2(max.X, min.Y), max, accent, thick);
            g.DrawLine(max, new Vector2(min.X, max.Y), accent, thick);
            g.DrawLine(new Vector2(min.X, max.Y), min, accent, thick);
        }

        /// <summary>
        /// 物理调试叠加：绘制当前编辑场景中所有 <see cref="RigidBody2D"/> 的碰撞体镜像。
        /// 选中节点用橙色，其余用青色；默认关闭，避免干扰正常编辑。
        /// </summary>
        private static void DrawPhysicsDebug(SpriteBatch sb, EditorScene scene, Node? selected)
        {
            var cam = scene.EditorCamera;
            if (cam == null) return;

            using var g = DebugDraw.World(sb, cam);
            float thick = Math.Max(1f, cam.ScreenLengthToWorld(1.5f));
            var normal = new Color(80, 210, 255, 190);
            var focus = new Color(255, 145, 40, 220);

            foreach (var node in StoneEngine.Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node.Transform == null) continue;
                foreach (var body in node.Components.GetAll<RigidBody2D>())
                {
                    if (body.ColliderShape == ColliderShapeType.None) continue;
                    var color = ReferenceEquals(node, selected) ? focus : normal;

                    // 与 RigidBody2D.SyncNodeToBody / Body 的真实约定对齐：
                    //   body.Position = node.Transform.world + Offset（Offset 不随缩放/旋转再乘一次）；
                    //   body.Rotation = node.Transform.worldRotation；
                    //   形状 Offset/顶点是 body 局部像素，随 body 旋转；物理 Body 不应用 Transform.Scale。
                    // 之前这里把 body.Offset 加进每个形状点、又乘 Transform.Scale，导致调试轮廓
                    // 与实际 Fixture 差距巨大（尤其 TileMap 大形状/缩放节点）。
                    // 编辑态以节点 Transform 为位置真相源：拖节点时碰撞体轮廓必须跟着走。
                    // body.Position 在编辑态可能停留在上一次 SyncNodeToBody 的旧值（物理未 Step），
                    // 用它会让轮廓“留在原地”。运行时真正同步由 PhysicsController 的 SyncNodeToBody 负责；
                    // 这里画的是“按当前节点变换应处的位置”。
                    Vector2 bodyCenter = node.Transform.GetWorldPosition2D() + body.Offset;
                    float rot = node.Transform.GetWorldRotation2D();
                    Matrix rotation = Matrix.CreateRotationZ(rot);

                    Vector2 ToWorld(Vector2 bodyLocal)
                        => bodyCenter + Vector2.Transform(bodyLocal, rotation);

                    if (body.ColliderShape == ColliderShapeType.Box)
                    {
                        var half = new Vector2(Math.Abs(body.BoxSize.X) * 0.5f,
                                               Math.Abs(body.BoxSize.Y) * 0.5f);
                        var offset = body.BoxOffset;
                        var pts = new[]
                        {
                            ToWorld(offset + new Vector2(-half.X, -half.Y)),
                            ToWorld(offset + new Vector2(half.X, -half.Y)),
                            ToWorld(offset + new Vector2(half.X, half.Y)),
                            ToWorld(offset + new Vector2(-half.X, half.Y)),
                        };
                        g.DrawPolygon(pts, color, thick);
                    }
                    else if (body.ColliderShape == ColliderShapeType.Circle)
                    {
                        float r = Math.Max(0f, body.CircleRadius);
                        if (r > 0f)
                            g.DrawCircle(ToWorld(body.CircleOffset), r, color, thick);
                    }
                    else
                    {
                        var vertices = body.ColliderShape == ColliderShapeType.Loop
                            ? body.LoopVertices
                            : body.PolygonVertices;
                        var offset = body.ColliderShape == ColliderShapeType.Loop
                            ? body.LoopOffset
                            : body.PolygonOffset;
                        if (vertices == null || vertices.Count < 3) continue;
                        var pts = new Vector2[vertices.Count];
                        for (int i = 0; i < vertices.Count; i++)
                            pts[i] = ToWorld(vertices[i] + offset);
                        g.DrawPolygon(pts, color, thick);
                    }
                }
            }
        }

        /// <summary>
        /// 光照范围叠加：点光/聚光的外轮廓（半透明，避免遮挡场景）。
        /// 仅编辑期显示，不写文档；开关在视图 → 视口叠加。
        /// </summary>
        private static void DrawLightOverlay(SpriteBatch sb, EditorScene scene, Node? selected)
        {
            var cam = scene.EditorCamera;
            if (cam == null) return;
            using var g = DebugDraw.World(sb, cam);
            float thick = Math.Max(1f, cam.ScreenLengthToWorld(1.2f));

            foreach (var light in LightRegistry.Entries.OfType<Light2DComponent<Light2DRenderer>>())
            {
                if (light.MountNode == null || !ReferenceEquals(light.MountNode.OwnerScene, scene)) continue;
                Color c = light.FinalColor;
                var color = new Color(c.R, c.G, c.B, (byte)95);
                Vector2 center = light.WorldPosition;
                Vector2 scale = light.WorldScale;
                float radius = Math.Max(Math.Abs(scale.X), Math.Abs(scale.Y));
                if (radius <= 0.01f) continue;

                if (light is SpotLight spot)
                {
                    float half = Math.Clamp(Math.Abs(spot.OuterAngle) * 0.5f, 0.01f, MathF.PI);
                    Vector2 dir = new(MathF.Cos(spot.WorldRotation), MathF.Sin(spot.WorldRotation));
                    float baseAngle = MathF.Atan2(dir.Y, dir.X);
                    Vector2 prev = center + new Vector2(MathF.Cos(baseAngle - half), MathF.Sin(baseAngle - half)) * radius;
                    g.DrawLine(center, prev, color, thick);
                    const int steps = 16;
                    for (int i = 1; i <= steps; i++)
                    {
                        float a = baseAngle - half + half * 2f * i / steps;
                        Vector2 next = center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
                        g.DrawLine(prev, next, color, thick);
                        prev = next;
                    }
                    g.DrawLine(center, prev, color, thick);
                    // 内角线（更亮一点，帮助判断内/外角）
                    float innerHalf = Math.Clamp(Math.Abs(spot.InnerAngle) * 0.5f, 0f, half);
                    var inner = new Color(c.R, c.G, c.B, (byte)140);
                    if (innerHalf > 0.001f)
                    {
                        Vector2 i0 = center + new Vector2(MathF.Cos(baseAngle - innerHalf), MathF.Sin(baseAngle - innerHalf)) * radius;
                        Vector2 i1 = center + new Vector2(MathF.Cos(baseAngle + innerHalf), MathF.Sin(baseAngle + innerHalf)) * radius;
                        g.DrawLine(center, i0, inner, thick * 0.7f);
                        g.DrawLine(center, i1, inner, thick * 0.7f);
                    }
                }
                else
                {
                    g.DrawCircle(center, radius, color, thick, 40);
                    if (Math.Abs(scale.X - scale.Y) > 0.5f)
                    {
                        float ex = Math.Abs(scale.X), ey = Math.Abs(scale.Y);
                        g.DrawLine(center + new Vector2(-ex, 0f), center + new Vector2(ex, 0f), color, thick * 0.5f);
                        g.DrawLine(center + new Vector2(0f, -ey), center + new Vector2(0f, ey), color, thick * 0.5f);
                    }
                }

                var centerColor = ReferenceEquals(light.MountNode, selected)
                    ? new Color(255, 210, 80, 220)
                    : new Color(255, 255, 255, 150);
                float dot = Math.Max(2f, cam.ScreenLengthToWorld(4f));
                g.DrawRectangle(new RectangleF(center.X - dot, center.Y - dot, dot * 2f, dot * 2f),
                    centerColor, thick);
            }
        }

        /// <summary>触发器范围叠加：矩形/圆/多边形，与 TriggerGizmo 的几何口径一致。</summary>
        private static void DrawTriggerOverlay(SpriteBatch sb, EditorScene scene, Node? selected)
        {
            var cam = scene.EditorCamera;
            if (cam == null) return;
            using var g = DebugDraw.World(sb, cam);
            float thick = Math.Max(1f, cam.ScreenLengthToWorld(1.5f));

            foreach (var node in StoneEngine.Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node.Transform == null) continue;
                foreach (var trigger in node.Components.GetAll<Trigger>())
                {
                    var color = ReferenceEquals(node, selected)
                        ? new Color(255, 200, 60, 220)
                        : new Color(90, 220, 140, 190);
                    Vector2 center = node.Transform.GetWorldPosition2D() + trigger.ShapeOffset;
                    switch (trigger.ShapeKind)
                    {
                        case TriggerShapeKind.Rectangle:
                        {
                            Vector2 half = trigger.ShapeSize * 0.5f;
                            g.DrawRectangle(new RectangleF(center.X - half.X, center.Y - half.Y,
                                trigger.ShapeSize.X, trigger.ShapeSize.Y), color, thick);
                            break;
                        }
                        case TriggerShapeKind.Circle:
                            g.DrawCircle(center, Math.Max(0.01f, trigger.ShapeRadius), color, thick, 40);
                            break;
                        case TriggerShapeKind.Polygon:
                        {
                            var verts = trigger.ShapeVertices;
                            if (verts == null || verts.Count < 3) break;
                            var pts = new Vector2[verts.Count];
                            for (int i = 0; i < verts.Count; i++) pts[i] = center + verts[i];
                            g.DrawPolygon(pts, color, thick);
                            break;
                        }
                    }
                }
            }
        }

        /// <summary>粒子发射器边界叠加：出生形状 + 原点（不显示每颗粒子）。</summary>
        private static void DrawParticleBoundsOverlay(SpriteBatch sb, EditorScene scene, Node? selected)
        {
            var cam = scene.EditorCamera;
            if (cam == null) return;
            using var g = DebugDraw.World(sb, cam);
            float thick = Math.Max(1f, cam.ScreenLengthToWorld(1.2f));

            foreach (var node in StoneEngine.Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node.Transform == null) continue;
                foreach (var system in node.Components.GetAll<ParticleSystem>())
                {
                    Vector2 origin = system.Position ?? node.Transform.GetWorldPosition2D();
                    var color = ReferenceEquals(node, selected)
                        ? new Color(255, 190, 80, 220)
                        : new Color(190, 120, 255, 190);
                    foreach (var emitter in system.Emitters)
                    {
                        ParticleEmitterData d = emitter.Data;
                        switch (d.Shape)
                        {
                            case EmissionShape.Rect:
                                g.DrawRectangle(new RectangleF(
                                    origin.X + d.Offset.X - Math.Abs(d.Offset.X),
                                    origin.Y + d.Offset.Y - Math.Abs(d.Offset.Y),
                                    Math.Abs(d.Offset.X) * 2f, Math.Abs(d.Offset.Y) * 2f), color, thick);
                                break;
                            case EmissionShape.Ellipse:
                                g.DrawCircle(origin, Math.Max(0.01f, d.Radius), color, thick, 40);
                                break;
                            case EmissionShape.Ring:
                                g.DrawCircle(origin, Math.Max(0.01f, d.Radius), color, thick, 40);
                                float inner = d.Radius * Math.Clamp(d.RingInnerRatio, 0f, 1f);
                                if (inner > 0.01f) g.DrawCircle(origin, inner, color, thick * 0.6f, 32);
                                break;
                            case EmissionShape.Cone:
                            {
                                float half = Math.Clamp(d.SpreadDeg * 0.5f, 0f, 180f) * MathF.PI / 180f;
                                float baseAngle = MathF.Atan2(d.Direction.Y, d.Direction.X);
                                float len = Math.Clamp(Math.Max(48f, d.SpeedMax * d.LifeMax * 0.35f), 48f, 360f);
                                g.DrawLine(origin,
                                    origin + new Vector2(MathF.Cos(baseAngle - half), MathF.Sin(baseAngle - half)) * len,
                                    color, thick);
                                g.DrawLine(origin,
                                    origin + new Vector2(MathF.Cos(baseAngle + half), MathF.Sin(baseAngle + half)) * len,
                                    color, thick);
                                break;
                            }
                        }
                    }
                    // 系统原点十字：没有发射器时也能看到组件位置
                    float cross = Math.Max(4f, cam.ScreenLengthToWorld(6f));
                    g.DrawLine(origin + new Vector2(-cross, 0f), origin + new Vector2(cross, 0f), color, thick);
                    g.DrawLine(origin + new Vector2(0f, -cross), origin + new Vector2(0f, cross), color, thick);
                }
            }
        }

        /// <summary>
        /// 相机视锥叠加（仅「所有相机视锥」调试开关调用；选中 Camera2D 组件的取景框由
        /// <see cref="CameraGizmo"/> 负责，这里通过 <paramref name="skipCamera"/> 跳过它避免重框）。
        /// ★ 只跳过编辑器自由相机（它与视口边界重合，画了没意义）；游戏主相机即使正被视口使用也要画。
        /// </summary>
        private static void DrawCameraFrustumOverlay(SpriteBatch sb, EditorScene scene, bool showAll, Camera2D? skipCamera)
        {
            var cam = scene.EditorCamera;
            if (cam == null) return;
            using var g = DebugDraw.World(sb, cam);
            float thick = Math.Max(1f, cam.ScreenLengthToWorld(1.2f));

            foreach (var node in StoneEngine.Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node.Transform == null) continue;
                foreach (var camera in node.Components.GetAll<Camera2D>())
                {
                    if (scene.IsFreeCamera(camera)) continue;
                    if (ReferenceEquals(camera, skipCamera)) continue;
                    if (!showAll) continue;
                    Vector2[] corners;
                    try { corners = CameraGizmo.ComputeViewportCorners(camera); }
                    catch { continue; }
                    var color = new Color(90, 210, 255, 135);
                    for (int i = 0; i < 4; i++)
                        g.DrawLine(corners[i], corners[(i + 1) & 3], color, thick);
                    Vector2 center = camera.Position;
                    float dot = Math.Max(2f, cam.ScreenLengthToWorld(4f));
                    g.DrawRectangle(new RectangleF(center.X - dot, center.Y - dot, dot * 2f, dot * 2f),
                        new Color(255, 255, 255, 170), thick);
                }
            }
        }

        /// <summary>音频监听器叠加：位置 + 朝向箭头（FollowNodeTransform 时跟随节点）。</summary>
        private static void DrawAudioListenerOverlay(SpriteBatch sb, EditorScene scene, Node? selected)
        {
            var cam = scene.EditorCamera;
            if (cam == null) return;
            using var g = DebugDraw.World(sb, cam);
            float thick = Math.Max(1f, cam.ScreenLengthToWorld(1.5f));

            foreach (var node in StoneEngine.Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node.Transform == null) continue;
                foreach (var listener in node.Components.GetAll<AudioListener>())
                {
                    Vector2 pos = listener.FollowNodeTransform
                        ? node.Transform.GetWorldPosition2D()
                        : listener.Position;
                    Vector2 forward = listener.Forward;
                    if (forward.LengthSquared() < 1e-6f) forward = Vector2.UnitX;
                    forward.Normalize();
                    var color = ReferenceEquals(node, selected)
                        ? new Color(255, 220, 90, 230)
                        : new Color(120, 230, 255, 200);
                    float len = Math.Max(30f, cam.ScreenLengthToWorld(38f));
                    Vector2 tip = pos + forward * len;
                    Vector2 left = pos + new Vector2(-forward.Y, forward.X) * len * 0.3f;
                    Vector2 right = pos + new Vector2(forward.Y, -forward.X) * len * 0.3f;
                    g.DrawLine(pos, tip, color, thick);
                    g.DrawLine(tip, left, color, thick);
                    g.DrawLine(tip, right, color, thick);
                    g.DrawCircle(pos, Math.Max(3f, cam.ScreenLengthToWorld(5f)), color, thick, 20);
                }
            }
        }

        /// <summary>
        /// 画 TileMap 的<b>非空瓦片阶梯轮廓</b>（蓝，与通用选中框同色）：节点世界位置/缩放/旋转
        /// 与渲染/拾取同一约定（<see cref="StoneEngine.Tilemap.TileProjection.NodeLocalToWorld"/>）。
        /// <para>调用方保证 <paramref name="outline"/> 非空（空集合画不出东西，且会影响"是否跳过兜底方框"的语义）。</para>
        /// </summary>
        private static void DrawTileMapOutline(SpriteBatch sb, Node selected, Camera2D cam,
            List<(Vector2 A, Vector2 B)> outline)
        {
            var transform = selected.Transform;
            if (transform == null) return;
            var nodeWorldPos = transform.GetWorldPosition2D();
            var nodeScale = transform.GetWorldScale2D();
            float sx = Math.Abs(nodeScale.X), sy = Math.Abs(nodeScale.Y);
            // ★ 节点旋转：轮廓必须跟画面一起转（渲染支持旋转后，这里的漏转就是
            //   "画面转了、选中轮廓没转"）。绕节点世界原点旋转，与渲染/拾取同一约定。
            float rot = transform.GetWorldRotation2D();
            Vector2 OutlinePoint(Vector2 local)
                => StoneEngine.Tilemap.TileProjection.NodeLocalToWorld(
                    new Vector2(nodeWorldPos.X + local.X * sx, nodeWorldPos.Y + local.Y * sy),
                    nodeWorldPos, rot, Vector2.One);
            using var gOutline = DebugDraw.World(sb, cam);
            float lineThick = Math.Max(1f, cam.ScreenLengthToWorld(2f));
            foreach (var (a, b) in outline)
            {
                gOutline.DrawLine(OutlinePoint(a), OutlinePoint(b), new Color(88, 200, 255, 230), lineThick);
            }
        }
    }
}
