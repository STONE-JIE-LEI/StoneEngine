using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Editor.Gui;
using StoneEngine.GUI;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Text;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaPoint = Microsoft.Xna.Framework.Point;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using GuiTextRenderer = StoneEngine.Rendering.Text.TextRenderer;
using NumVec2 = System.Numerics.Vector2;
using NumVec4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 独立组合控件预览面板（<c>.comc</c>）：工具栏 + 可滚动画布。
    /// <para>
    /// ★ 控件树/检查器不嵌在这里：控件树用全局 <see cref="GuiEditorPanel"/> 窗口，
    /// 属性用共享 <see cref="InspectorPanel"/>（按活动组合控件会话路由），避免重复面板占用主编辑界面。
    /// 本面板自带 <see cref="Desktop"/> + RenderTarget 预览，不借用场景 GUIDesktop 的 Desktop；
    /// 根面板固定左上角，画布 1:1；超出可视区由 Child 滚动条查看。
    /// </para>
    /// </summary>
    public sealed class CompositeControlEditorPanel : IDisposable
    {
        /// <summary>预览纹理单边上限（超过则等比缩小；避免超大设计尺寸撑爆显存）。</summary>
        private const int MaxPreviewTexture = 2048;

        private readonly EditorApp _app;
        private readonly GuiEditSession _session;
        private readonly GuiLivePreview _preview = new();
        private readonly Action<CompositeControlEditorPanel>? _onFocused;

        private bool _open = true;
        private bool _focusRequested = true;
        private bool _wasFocused;
        private Desktop? _desktop;
        private RenderTarget2D? _target;
        private nint _textureId;
        private GuiTreeAsset? _boundAsset;
        private GuiDesignTransform _transform = GuiDesignTransform.Identity;
        private int _rtWidth = 560;
        private int _rtHeight = 420;
        private int _designWidth;
        private int _designHeight;
        /// <summary>画布尺寸（= 设计矩形 ∪ 内容包围盒；控件允许拖到面板外，画布必须跟着长大）。</summary>
        private int _canvasWidth;
        private int _canvasHeight;
        private float _canvasScale = 1f;

        // 视口缩放/平移（S4）：100% 且 pan=0 时走旧路径（RT=设计尺寸 + 滚动条）；
        // 其它情况切「视口模式」（RT=可视区尺寸，缩放/平移全在 _transform 里，无滚动条）。
        private float _viewZoom = 1f;
        private float _viewPanX;
        private float _viewPanY;
        private int _viewAvailWidth;
        private int _viewAvailHeight;
        private bool _viewMode;

        // 视口交互（单选手柄/拖动；根面板拖拽 = 改设计尺寸）
        private GuiNodeData? _dragNode;
        private GuiNodeData? _hover;
        private bool _dragResize;
        private GuiHandleKind _dragHandle;
        private XnaRectangle _dragStartAbs;
        private XnaVector2 _dragStartDesign;
        private GuiLayoutState _dragBeforeLayout;
        private int _dragBeforeDesignW;
        private int _dragBeforeDesignH;
        private bool _dragMoved;
        private bool _previewHovered;

        // 框选（多选）与页条拖拽（与场景 GUI 编辑一致的交互）
        private bool _marqueeActive;
        private XnaVector2 _marqueeStart;
        private XnaVector2 _marqueeEnd;
        private bool _marqueeAdditive;
        private GuiNodeData? _pageTabDragNode;
        private GuiNodeData? _pageTabDragPage;
        private int _pageTabDragFrom;
        private int _pageTabDragTarget;

        /// <summary>创建面板。</summary>
        public CompositeControlEditorPanel(EditorApp app, GuiEditSession session,
            Action<CompositeControlEditorPanel>? onFocused = null)
        {
            _app = app;
            _session = session;
            _onFocused = onFocused;
            _preview.TemplateTextProvider = app.ResolveCompositeControlText;
            _preview.EventOwner = null;
            _preview.EventDispatcher = null;
            // 独立预览没有场景 GUIDesktop：TabPage 实际页面区/自动尺寸矩形用本面板的预览与变换解析。
            _session.RectOverride = LocalRectOverride;
            _session.VisibleOverride = LocalVisibleOverride;
            // 打开即选中根面板：右侧直接显示背景色/输入穿透/字号，也能看到根尺寸手柄。
            if (_session.Root != null && _session.Primary == null) _session.Select(_session.Root);
            _session.Changed += OnSessionChanged;
        }

        /// <summary>面板是否打开。</summary>
        public bool IsOpen => _open;

        /// <summary>编辑会话。</summary>
        public GuiEditSession Session => _session;

        /// <summary>本面板的活预览（共享控件树/检查器读属性时需要）。</summary>
        public GuiLivePreview Preview => _preview;

        /// <summary>组合控件 canonical 名（Content 相对路径去 .comc；与 Catalog/Toolbox 一致）。</summary>
        public string? ControlName
        {
            get
            {
                if (_session.Uri != null && _app.Project != null)
                {
                    string rel = System.IO.Path.GetRelativePath(_app.Project.ContentDir, _session.Uri)
                        .Replace('\\', '/');
                    string canonical = GuiComposite.NormalizeTemplateName(rel);
                    if (canonical.Length > 0) return canonical;
                }
                return _session.Asset?.Name;
            }
        }

        /// <summary>预览图当前是否被鼠标悬停（Toolbox 拖放路由用）。</summary>
        public bool IsPreviewHovered => _previewHovered;

        /// <summary>请求关闭（下一帧释放 Desktop/RT）。</summary>
        public void RequestClose() => _open = false;

        /// <summary>下一帧把焦点给预览窗口（打开/重新激活组合控件时让检查器切过来）。</summary>
        public void RequestFocus() => _focusRequested = true;

        /// <summary>自检：预览 RT/纹理是否已创建。</summary>
        public bool SelfCheckPreviewTextureReady => _textureId != 0;

        /// <summary>自检：预览 Desktop 是否至少成功绘制过一帧。</summary>
        public bool SelfCheckPreviewRendered { get; private set; }

        /// <summary>自检：根面板是否固定在画布左上角（不居中）。</summary>
        public bool SelfCheckRootAtTopLeft()
        {
            if (!_preview.TryGetControl(_session.Root, out StoneEngine.GUI.Control? root) || root == null)
                return false;
            return root.Location.X == 0 && root.Location.Y == 0
                   && Math.Abs(_transform.OffsetX) < 0.01f && Math.Abs(_transform.OffsetY) < 0.01f;
        }

        /// <summary>自检：画布是否超出可视区（应出现滚动条）。</summary>
        public bool SelfCheckCanvasNeededScroll { get; private set; }

        /// <summary>自检：实例缩放在真实 Desktop 上的判定详情（失败时看这里）。</summary>
        public string SelfCheckInstanceScaleDetail { get; private set; } = string.Empty;

        /// <summary>
        /// 自检：把当前 <c>.comc</c> 当作模板，在一个**真实 Desktop** 里构建 2 倍 Fit 实例，
        /// 断言「内容根居中偏移 + 尺寸=模板×比例 + 字号按实例比例重放」。
        /// <para>★ 这条只能在有 GraphicsDevice 的宿主里跑：字号重放依赖挂载时序
        /// （实例先解析字体 → 写内容根期望字号 → 内容根挂载时覆盖继承值），纯逻辑侧验不了。</para>
        /// </summary>
        public bool SelfCheckInstanceScale()
        {
            SelfCheckInstanceScaleDetail = string.Empty;
            if (_app.GraphicsDevice == null || _session.Asset == null) return false;
            Desktop? probe = null;
            try
            {
                string? templateName = ControlName;
                if (string.IsNullOrEmpty(templateName)) return false;
                probe = new Desktop(_app) { Name = "组合缩放自检", ImeHookEnabled = false };
                probe.SurfaceSizeOverride = new XnaPoint(1200, 800);

                GuiNodeData hostRoot = GuiNodeData.Create("Panel", 0, 0, 1200, 800);
                var instance = new GuiNodeData
                {
                    Type = GuiComposite.NodeType,
                    Name = "ScaleProbe",
                    X = 0,
                    Y = 0,
                    Width = 2400,
                    Height = 2000, // 模板 1200×800 ⇒ Fit=2，纵向留白 (2000-1600)/2 = 200
                };
                GuiComposite.SetTemplateName(instance, templateName);
                GuiComposite.SetScalePolicy(instance, nameof(GuiScaleMode.Fit));
                hostRoot.Children.Add(instance);
                var host = new GuiTreeAsset
                {
                    DesignWidth = 1200,
                    DesignHeight = 800,
                    Root = hostRoot,
                };
                var map = new Dictionary<GuiNodeData, StoneEngine.GUI.Control>();
                var warnings = new List<string>();
                var templates = new GuiTemplateResolver(_app.ResolveCompositeControlText);
                GuiTreeBuilder.Build(probe, host, warnings, null, map, GuiDesignTransform.Identity, templates);
                if (!map.TryGetValue(instance, out StoneEngine.GUI.Control? raw)
                    || raw is not GuiCompositeInstance instanceControl
                    || instanceControl.ContentRoot == null)
                {
                    SelfCheckInstanceScaleDetail = "实例/内容根未构建";
                    return false;
                }
                StoneEngine.GUI.Control content = instanceControl.ContentRoot;
                float expectedFont = instanceControl.Font.FontSize * 2f;
                bool ok = content.Location == new XnaPoint(0, 200)
                          && content.Size == new XnaPoint(2400, 1600)
                          && Math.Abs(content.FontSize - expectedFont) < 0.6f;
                SelfCheckInstanceScaleDetail =
                    $"content={content.Location}/{content.Size} font={content.FontSize:0.#} " +
                    $"expect={expectedFont:0.#} policy={instanceControl.ScalePolicy} warn={warnings.Count}";
                return ok;
            }
            catch (Exception ex)
            {
                SelfCheckInstanceScaleDetail = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
            finally
            {
                probe?.Dispose();
            }
        }

        /// <summary>自检：Child 当前是否确实有可滚动范围。</summary>
        public bool SelfCheckCanvasScrollable { get; private set; }

        /// <summary>自检：根面板右侧拖 13px，开启 8px 网格后宽度必须落到 8 的倍数（并撤销还原）。</summary>
        public bool SelfCheckGridSnap()
        {
            GuiTreeAsset? asset = _session.Asset;
            GuiNodeData? root = _session.Root;
            if (asset == null || root == null) return false;
            bool beforeEnabled = _app.Flags.GuiSnapEnabled;
            int beforeStep = _app.Flags.GuiSnapStep;
            int beforeWidth = asset.DesignWidth;
            try
            {
                _app.Flags.GuiSnapEnabled = true;
                _app.Flags.GuiSnapStep = 8;
                var start = new XnaVector2(asset.DesignWidth, asset.DesignHeight);
                BeginDrag(root, resize: true, GuiHandleKind.Right, start);
                UpdateDrag(start + new XnaVector2(13f, 0f));
                EndDrag();
                bool snapped = asset.DesignWidth % 8 == 0;
                _session.Undo();
                return snapped && asset.DesignWidth == beforeWidth;
            }
            finally
            {
                _app.Flags.GuiSnapEnabled = beforeEnabled;
                _app.Flags.GuiSnapStep = beforeStep;
            }
        }

        /// <summary>确保预览 Desktop/RT 就绪（共享检查器首帧读属性前调用）。</summary>
        public void EnsurePreviewReady()
        {
            EnsurePreview();
            EnsureTarget();
        }

        /// <summary>自检：同步构建 Desktop/RT 并渲染一帧（不依赖 ImGui 帧）。</summary>
        public bool SelfCheckRenderNow()
        {
            EnsurePreview();
            EnsureTarget();
            RenderPreview();
            return SelfCheckPreviewTextureReady && SelfCheckPreviewRendered;
        }

        /// <summary>把已知控件加到根面板/当前选中容器中心。</summary>
        public bool TryAddControlAtCenter(string type)
        {
            if (!GuiControlFactory.AddableTypes.Contains(type)) return false;
            XnaPoint size = GuiControlFactory.DefaultSize(type);
            GuiNodeData? parent = ContainerForAdd();
            if (parent == null) return false;
            if (string.Equals(parent.Type, "TabControl", StringComparison.Ordinal))
                return _session.AddControl(type, parent) != null;
            int px = Math.Max(0, (parent.Width - size.X) / 2);
            int py = Math.Max(0, (parent.Height - size.Y) / 2);
            return _session.AddControl(type, parent, px, py) != null;
        }

        /// <summary>把 .comc 实例加到根面板/当前选中容器中心。</summary>
        public bool TryAddCompositeAtCenter(string controlName)
        {
            CompositeControlInfo? info = _app.FindCompositeControl(controlName);
            if (info == null) return false;
            GuiNodeData? parent = ContainerForAdd();
            if (parent == null) return false;
            if (string.Equals(parent.Type, "TabControl", StringComparison.Ordinal))
                return _session.AddComposite(info.Name, info.DesignWidth, info.DesignHeight, parent) != null;
            int px = Math.Max(0, (parent.Width - info.DesignWidth) / 2);
            int py = Math.Max(0, (parent.Height - info.DesignHeight) / 2);
            return _session.AddComposite(info.Name, info.DesignWidth, info.DesignHeight, parent, px, py) != null;
        }

        private GuiNodeData? ContainerForAdd()
        {
            GuiNodeData? primary = _session.Primary;
            if (primary != null && GuiControlFactory.IsContainer(primary.Type)) return primary;
            return _session.Root;
        }

        /// <summary>保存 .comc，并刷新 Content 资产目录（新文件才会出现在 Toolbox）。</summary>
        public bool Save()
        {
            if (!_session.SaveIfDirty(force: true))
            {
                _session.Status = "保存失败：" + _session.Status;
                return false;
            }
            _app.RefreshCatalog();
            return true;
        }

        private void OnSessionChanged(GuiChangeKind kind)
        {
            if (kind == GuiChangeKind.Selection) return;
            if (!ReferenceEquals(_session.Asset, _boundAsset) || kind is GuiChangeKind.Structure or GuiChangeKind.Reload)
                RebuildPreview();
            else
                ApplyPreview();
        }

        private void EnsurePreview()
        {
            if (_desktop != null) return;
            UpdateCanvasMetrics(force: true);
            _desktop = new Desktop(_app) { Name = "组合控件预览", ImeHookEnabled = false };
            _desktop.InputEnabled = false;
            _desktop.SurfaceSizeOverride = new XnaPoint(_rtWidth, _rtHeight);
            RenderManager? renderManager = _app.GetRenderManager<RenderManager>();
            _desktop.AttachTextRenderer(renderManager?.Renderers.OfType<GuiTextRenderer>().FirstOrDefault());
            _preview.Bind(_desktop, _session.Asset, _app.ResolveGuiTexture, _transform,
                GuiAssetKind.CompositeControl);
            _preview.InputEnabled = false;
            _boundAsset = _session.Asset;
            RebuildPreview();
        }

        /// <summary>
        /// 预览画布 = 设计尺寸（1:1），超过 <see cref="MaxPreviewTexture"/> 才等比缩小；
        /// 根面板固定左上角 (0,0)，画布大于可视区时由外层 Child 的滚动条查看。
        /// </summary>
        private bool UpdateCanvasMetrics(bool force)
        {
            GuiTreeAsset? asset = _session.Asset;
            if (asset == null) return false;
            // 拖根面板改变设计尺寸时先保持旧画布，松手后再重建 RT/变换，避免每帧重建纹理。
            if (!force && _dragNode != null && _dragResize && ReferenceEquals(_dragNode, _session.Root))
                return false;
            int designW = Math.Max(1, asset.DesignWidth);
            int designH = Math.Max(1, asset.DesignHeight);
            // ★ 画布 = 设计矩形 ∪ 内容包围盒：控件允许拖到面板外（测 AutoScroll/溢出裁剪），
            //   画布不跟着长大就会被 RT 边缘裁掉，看起来像"控件不见了"。
            int contentLeft = 0;
            int contentTop = 0;
            int contentRight = designW;
            int contentBottom = designH;
            if (!_viewMode)
            {
                foreach (GuiLayoutEntry entry in _session.FlattenEntries())
                {
                    if (ReferenceEquals(entry.Node, _session.Root)) continue;
                    if (GuiControlFactory.IsNonVisual(entry.Node.Type)) continue;
                    contentLeft = Math.Min(contentLeft, entry.Rect.Left);
                    contentTop = Math.Min(contentTop, entry.Rect.Top);
                    contentRight = Math.Max(contentRight, entry.Rect.Right + 16);
                    contentBottom = Math.Max(contentBottom, entry.Rect.Bottom + 16);
                }
            }
            int canvasW = Math.Max(1, contentRight - contentLeft);
            int canvasH = Math.Max(1, contentBottom - contentTop);
            if (!force && designW == _designWidth && designH == _designHeight
                && canvasW == _canvasWidth && canvasH == _canvasHeight && _target != null)
                return false;

            _designWidth = designW;
            _designHeight = designH;
            _canvasWidth = canvasW;
            _canvasHeight = canvasH;
            float canvasScale = MathF.Min(1f, MathF.Min(MaxPreviewTexture / (float)canvasW,
                MaxPreviewTexture / (float)canvasH));
            _canvasScale = canvasScale;
            _viewMode = Math.Abs(_viewZoom - 1f) > 1e-3f
                        || Math.Abs(_viewPanX) > 0.5f || Math.Abs(_viewPanY) > 0.5f;
            int width;
            int height;
            if (_viewMode)
            {
                // 视口模式：RT = 可视区（没有滚动条，超出部分靠 RT 裁剪）。
                width = Math.Clamp(_viewAvailWidth > 0 ? _viewAvailWidth : designW, 64, MaxPreviewTexture);
                height = Math.Clamp(_viewAvailHeight > 0 ? _viewAvailHeight : designH, 64, MaxPreviewTexture);
                float viewScale = canvasScale * _viewZoom;
                _transform = new GuiDesignTransform(viewScale, viewScale,
                    -_viewPanX * viewScale, -_viewPanY * viewScale);
            }
            else
            {
                // 旧路径（100% + 无平移）：RT = 画布（≥ 设计尺寸、覆盖内容），超出由滚动条查看。
                // 内容跑到设计矩形左侧/上方时整体平移画布（contentLeft/Top 为负）。
                width = Math.Clamp((int)MathF.Round(canvasW * canvasScale), 64, MaxPreviewTexture);
                height = Math.Clamp((int)MathF.Round(canvasH * canvasScale), 64, MaxPreviewTexture);
                _transform = new GuiDesignTransform(canvasScale, canvasScale,
                    -contentLeft * canvasScale, -contentTop * canvasScale);
            }
            bool sizeChanged = width != _rtWidth || height != _rtHeight;
            _rtWidth = width;
            _rtHeight = height;
            if (_desktop != null && sizeChanged)
                _desktop.SurfaceSizeOverride = new XnaPoint(_rtWidth, _rtHeight);
            return true;
        }

        /// <summary>改设计尺寸并作为一条撤销命令（预设/适配共用）。</summary>
        private void SetDesignSizeFromUi(int width, int height)
        {
            GuiTreeAsset? asset = _session.Asset;
            if (asset == null) return;
            width = Math.Clamp(width, 16, 16384);
            height = Math.Clamp(height, 16, 16384);
            if (asset.DesignWidth == width && asset.DesignHeight == height) return;
            int beforeW = asset.DesignWidth;
            int beforeH = asset.DesignHeight;
            asset.DesignWidth = width;
            asset.DesignHeight = height;
            if (asset.Root != null)
            {
                asset.Root.X = 0;
                asset.Root.Y = 0;
                asset.Root.Width = width;
                asset.Root.Height = height;
            }
            _session.Commands.Push(new GuiCompositeDesignSizeCommand(asset, beforeW, beforeH, width, height,
                "设计尺寸"));
            _session.NotifyProperties($"设计尺寸：{width}×{height}");
        }

        /// <summary>按子树内容包围盒（不含根、不含非视觉层）收设计尺寸，留 8px。</summary>
        private void FitDesignSizeToContent()
        {
            GuiTreeAsset? asset = _session.Asset;
            if (asset?.Root == null) return;
            int maxRight = 32;
            int maxBottom = 32;
            foreach (GuiLayoutEntry entry in _session.FlattenEntries())
            {
                if (ReferenceEquals(entry.Node, asset.Root)) continue;
                if (GuiControlFactory.IsNonVisual(entry.Node.Type)) continue;
                maxRight = Math.Max(maxRight, entry.Rect.Right);
                maxBottom = Math.Max(maxBottom, entry.Rect.Bottom);
            }
            SetDesignSizeFromUi(Math.Max(32, maxRight + 8), Math.Max(32, maxBottom + 8));
        }

        /// <summary>自检：缩放到指定倍率后的判定详情（失败时看这里）。</summary>
        public string SelfCheckZoomDetail { get; private set; } = string.Empty;

        /// <summary>当前是否处于「视口模式」（缩放≠100% 或有平移；否则走 RT=设计尺寸 + 滚动条）。</summary>
        public bool SelfCheckViewMode => _viewMode;

        /// <summary>
        /// 设置缩放；<paramref name="focusLocal"/> = 图像内像素坐标（null = 以当前左上角为锚点）。
        /// <para>缩放后 100% 且 pan=0 会自动回到旧路径（滚动条模式）。</para>
        /// </summary>
        private void SetZoom(float zoom, NumVec2? focusLocal)
        {
            zoom = Math.Clamp(zoom, 0.25f, 4f);
            XnaVector2 anchor = focusLocal.HasValue
                ? _transform.ToDesign(new XnaVector2(focusLocal.Value.X, focusLocal.Value.Y))
                : new XnaVector2(_viewPanX, _viewPanY);
            _viewZoom = zoom;
            if (focusLocal.HasValue)
            {
                float scale = MathF.Max(0.01f, _canvasScale * zoom);
                _viewPanX = anchor.X - focusLocal.Value.X / scale;
                _viewPanY = anchor.Y - focusLocal.Value.Y / scale;
            }
            ClampViewPan();
            ApplyViewMetrics();
        }

        /// <summary>回到 100% + 无平移（= 旧路径：RT=设计尺寸、滚动条、根贴左上）。</summary>
        private void ResetView()
        {
            _viewZoom = 1f;
            _viewPanX = 0f;
            _viewPanY = 0f;
            ApplyViewMetrics();
        }

        /// <summary>缩放到「整块设计尺寸刚好放进可视区」（左上角对齐，不居中）。</summary>
        private void FitView()
        {
            GuiTreeAsset? asset = _session.Asset;
            if (asset == null) return;
            int availW = _viewAvailWidth > 0 ? _viewAvailWidth : _rtWidth;
            int availH = _viewAvailHeight > 0 ? _viewAvailHeight : _rtHeight;
            if (availW <= 0 || availH <= 0) return;
            float fit = MathF.Min(availW / (float)Math.Max(1, asset.DesignWidth),
                availH / (float)Math.Max(1, asset.DesignHeight));
            _viewZoom = Math.Clamp(fit / MathF.Max(0.0001f, _canvasScale), 0.25f, 4f);
            _viewPanX = 0f;
            _viewPanY = 0f;
            ApplyViewMetrics();
        }

        /// <summary>平移范围钳制：不把内容整体拖出视口（至少留 32px 可见）。</summary>
        private void ClampViewPan()
        {
            GuiTreeAsset? asset = _session.Asset;
            if (asset == null) return;
            float scale = MathF.Max(0.01f, _canvasScale * _viewZoom);
            float maxX = MathF.Max(0f, asset.DesignWidth - 32f / scale);
            float maxY = MathF.Max(0f, asset.DesignHeight - 32f / scale);
            _viewPanX = Math.Clamp(_viewPanX, 0f, maxX);
            _viewPanY = Math.Clamp(_viewPanY, 0f, maxY);
        }

        /// <summary>重算变换/RT 并让预览跟上（缩放/平移/复位后统一走这里）。</summary>
        private void ApplyViewMetrics()
        {
            if (!UpdateCanvasMetrics(force: true)) return;
            EnsureTarget();
            RebuildPreview();
        }

        /// <summary>
        /// 自检：缩放到指定倍率后断言「变换比例 = canvasScale×zoom、RT = 可视区、坐标往返一致、
        /// 根仍在 (0,0) 可见」，然后复位到 100%（旧路径）。
        /// </summary>
        public bool SelfCheckZoom(float zoom)
        {
            SelfCheckZoomDetail = string.Empty;
            if (_desktop == null || _session.Asset == null) return false;
            bool ok = false;
            bool restored = false;
            try
            {
                // 刻意用一个和设计尺寸明显不同的可视区：RT 若仍等于设计尺寸，就说明没进视口模式。
                _viewAvailWidth = 640;
                _viewAvailHeight = 420;
                SetZoom(zoom, null);
                float expected = _canvasScale * Math.Clamp(zoom, 0.25f, 4f);
                bool scaleOk = Math.Abs(_transform.ScaleX - expected) < 1e-3f;
                bool modeOk = _viewMode;
                bool rtOk = _rtWidth == 640 && _rtHeight == 420
                            && (_rtWidth != _session.Asset.DesignWidth
                                || _rtHeight != _session.Asset.DesignHeight);
                var probe = new XnaVector2(37f, 23f);
                XnaVector2 back = _transform.ToDesign(_transform.ToTarget(probe));
                bool roundTrip = Math.Abs(back.X - probe.X) < 1.5f && Math.Abs(back.Y - probe.Y) < 1.5f;
                XnaVector2 origin = _transform.ToTarget(XnaVector2.Zero);
                bool originOk = Math.Abs(origin.X) < 0.5f && Math.Abs(origin.Y) < 0.5f;
                ok = scaleOk && modeOk && rtOk && roundTrip && originOk;
                SelfCheckZoomDetail = $"zoom={zoom:0.##} scale={_transform.ScaleX:0.###} " +
                                      $"canvas={_canvasScale:0.###} rt={_rtWidth}x{_rtHeight} " +
                                      $"mode={_viewMode} origin=({origin.X:0.#},{origin.Y:0.#}) " +
                                      $"back=({back.X:0.#},{back.Y:0.#})";

                // 复位必须回到旧路径（RT = 设计尺寸、滚动条模式），否则「100%」按钮等于没用。
                ResetView();
                int expectW = Math.Clamp((int)MathF.Round(_canvasWidth * _canvasScale), 64, MaxPreviewTexture);
                int expectH = Math.Clamp((int)MathF.Round(_canvasHeight * _canvasScale), 64, MaxPreviewTexture);
                restored = !_viewMode && _rtWidth == expectW && _rtHeight == expectH;
                SelfCheckZoomDetail += $" restored={restored} rtAfter={_rtWidth}x{_rtHeight}";
                return ok && restored;
            }
            finally
            {
                if (_viewMode) ResetView();
            }
        }

        private void RebuildPreview()
        {
            if (_desktop == null || _session.Asset?.Root == null) return;
            _preview.Rebind(_session.Asset);
            // 同一变换也要显式重建：根尺寸/嵌套 .comc/结构变化后 map 必须刷新。
            _preview.SetTransform(_transform, rebuild: true);
            _preview.Rebuild();
        }

        private void ApplyPreview()
        {
            if (_desktop == null) return;
            _preview.Apply();
        }

        private void EnsureTarget()
        {
            if (_desktop == null) return;
            if (UpdateCanvasMetrics(force: false))
            {
                _preview.SetTransform(_transform, rebuild: true);
                _preview.Rebuild();
            }
            GraphicsDevice? gd = _app.GraphicsDevice;
            if (gd == null) return;
            if (_target != null && _target.Width == _rtWidth && _target.Height == _rtHeight)
            {
                if (_textureId == 0 && _app.ImGui != null)
                    _textureId = _app.ImGui.RegisterTexture(_target);
                return;
            }
            RecreateTarget(gd);
        }

        private void RecreateTarget(GraphicsDevice gd)
        {
            if (_textureId != 0) _app.ImGui?.UnregisterTexture(_textureId);
            _textureId = 0;
            _target?.Dispose();
            _target = new RenderTarget2D(gd, _rtWidth, _rtHeight, false,
                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
            _textureId = _app.ImGui?.RegisterTexture(_target) ?? 0;
        }

        /// <summary>每帧绘制（EditorUi 调用）。</summary>
        public void Draw()
        {
            if (!_open)
            {
                Dispose();
                return;
            }
            EnsurePreview();
            EnsureTarget();
            bool open = _open;
            string title = "组合控件预览 - " + (_session.DisplayName ?? "未命名")
                           + (_session.Dirty ? " *" : string.Empty)
                           + "###composite_editor_" + (_session.Uri ?? _session.DisplayName);
            if (_focusRequested)
            {
                ImGuiNET.ImGui.SetNextWindowFocus();
                _focusRequested = false;
            }
            ImGuiNET.ImGui.SetNextWindowSize(new NumVec2(900f, 650f), ImGuiCond.FirstUseEver);
            ImGuiNET.ImGui.SetNextWindowSizeConstraints(new NumVec2(400f, 300f),
                new NumVec2(float.MaxValue, float.MaxValue));
            if (!ImGuiNET.ImGui.Begin(title, ref open, ImGuiWindowFlags.HorizontalScrollbar))
            {
                _open = open;
                ImGuiNET.ImGui.End();
                return;
            }
            try
            {
                bool focused = ImGuiNET.ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)
                               || (ImGuiNET.ImGui.IsWindowHovered()
                                   && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left));
                if (focused) _app.CompositePreviewFocused = true;
                if (focused && !_wasFocused) _onFocused?.Invoke(this);
                _wasFocused = focused;
                DrawToolbar();
                DrawContent();
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) _open = false;
            }
        }

        private void DrawToolbar()
        {
            if (ImGuiNET.ImGui.Button("保存")) Save();
            ImGuiNET.ImGui.SameLine();
            // ★ 禁用块用「BeginDisabled(cond) + 无条件 EndDisabled()」：按钮会在本帧内改状态
            //   （撤销到栈空 ⇒ CanUndo 变 false），旧写法「前后各判一次」就会出现
            //   「开头没 Begin、结尾却 End」⇒ ImGui 断言 "Calling EndDisabled() too many times"
            //   （实测：连续撤销两次即崩）。带参形式结构上不可能不配对。
            bool canUndo = _session.CanUndo;
            ImGuiNET.ImGui.BeginDisabled(!canUndo);
            bool undoRequested = ImGuiNET.ImGui.Button("撤销");
            ImGuiNET.ImGui.EndDisabled();
            if (undoRequested) _session.Undo();
            if (canUndo && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("撤销：" + _session.UndoName);
            ImGuiNET.ImGui.SameLine();
            bool canRedo = _session.CanRedo;
            ImGuiNET.ImGui.BeginDisabled(!canRedo);
            bool redoRequested = ImGuiNET.ImGui.Button("重做");
            ImGuiNET.ImGui.EndDisabled();
            if (redoRequested) _session.Redo();
            if (canRedo && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("重做：" + _session.RedoName);
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("控件树")) _app.OpenCompositeControlEditor(ControlName);
            ImGuiNET.ImGui.SameLine();
            GuiTreeAsset? asset = _session.Asset;
            if (asset != null)
            {
                ImGuiNET.ImGui.TextDisabled($"设计尺寸 {asset.DesignWidth}×{asset.DesignHeight}  ·  " +
                    (_viewMode ? $"缩放 {_viewZoom * 100f:0}%" : $"画布 {_canvasScale:0.##}×"));
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("-##zoom_out")) SetZoom(_viewZoom / 1.25f, null);
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("+##zoom_in")) SetZoom(_viewZoom * 1.25f, null);
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("100%##zoom_reset")) ResetView();
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("适应##zoom_fit")) FitView();
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("Ctrl+滚轮：以光标为中心缩放；中键拖动：平移画布。");
                // 设计尺寸属于「画布/视图操作」，放这里而不是检查器。
                ImGuiNET.ImGui.TextDisabled("设计尺寸：");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("320×200##design_preset_1")) SetDesignSizeFromUi(320, 200);
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("640×480##design_preset_2")) SetDesignSizeFromUi(640, 480);
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("1280×720##design_preset_3")) SetDesignSizeFromUi(1280, 720);
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("按内容适配##design_fit")) FitDesignSizeToContent();
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("把设计尺寸收到「最右/最下的控件边缘 + 8px」；控件坐标不变。");
            }
            if (_session.Dirty) ImGuiNET.ImGui.SameLine();
            if (_session.Dirty)
                ImGuiNET.ImGui.TextColored(new NumVec4(1f, 0.75f, 0.3f, 1f), "未保存");
            ImGuiNET.ImGui.Separator();
        }

        private void DrawContent()
        {
            // 画布 1:1（超大才缩小）；超出窗口时由 Child 的滚动条查看，根面板始终贴左上角。
            NumVec2 avail = ImGuiNET.ImGui.GetContentRegionAvail();
            if (_viewMode)
            {
                // 视口模式：RT = 可视区；缩放/平移都在 _transform 里，没有滚动条。
                int aw = Math.Max(64, (int)avail.X);
                int ah = Math.Max(64, (int)avail.Y);
                if (aw != _viewAvailWidth || ah != _viewAvailHeight)
                {
                    _viewAvailWidth = aw;
                    _viewAvailHeight = ah;
                    if (UpdateCanvasMetrics(force: true))
                    {
                        EnsureTarget();
                        RebuildPreview();
                    }
                }
                SelfCheckCanvasNeededScroll = false;
                SelfCheckCanvasScrollable = false;
                ImGuiNET.ImGui.BeginChild("##composite_canvas", new NumVec2(0f, 0f),
                    ImGuiChildFlags.Borders,
                    ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
                DrawPreview();
                ImGuiNET.ImGui.EndChild();
                return;
            }
            SelfCheckCanvasNeededScroll = _rtWidth > avail.X || _rtHeight > avail.Y;
            ImGuiWindowFlags flags = SelfCheckCanvasNeededScroll
                ? ImGuiWindowFlags.HorizontalScrollbar | ImGuiWindowFlags.AlwaysVerticalScrollbar
                : ImGuiWindowFlags.None;
            // 显式声明内容尺寸：仅靠 Image item 时部分 ImGui 版本不会把 Child 的滚动范围撑开。
            ImGuiNET.ImGui.SetNextWindowContentSize(new NumVec2(_rtWidth, _rtHeight));
            ImGuiNET.ImGui.BeginChild("##composite_canvas", new NumVec2(0f, 0f),
                ImGuiChildFlags.Borders, flags);
            DrawPreview();
            SelfCheckCanvasScrollable = ImGuiNET.ImGui.GetScrollMaxY() > 0f
                                        || ImGuiNET.ImGui.GetScrollMaxX() > 0f;
            ImGuiNET.ImGui.EndChild();
        }

        private void DrawPreview()
        {
            RenderPreview();
            if (_textureId == 0) return;
            ImGuiNET.ImGui.Image(_textureId, new NumVec2(_rtWidth, _rtHeight));
            _previewHovered = ImGuiNET.ImGui.IsItemHovered();
            NumVec2 min = ImGuiNET.ImGui.GetItemRectMin();
            // Ctrl+滚轮：以光标为中心缩放（下一帧出画面，ImGui 立即模式常态）。
            if (_previewHovered && ImGuiNET.ImGui.GetIO().KeyCtrl)
            {
                float wheel = ImGuiNET.ImGui.GetIO().MouseWheel;
                if (Math.Abs(wheel) > 0.01f)
                    SetZoom(_viewZoom * (wheel > 0f ? 1.1f : 1f / 1.1f),
                        ImGuiNET.ImGui.GetMousePos() - min);
            }
            DrawOverlay(min);
            HandleMouse(min);
            HandleToolboxDrop(min);
        }

        private void RenderPreview()
        {
            GraphicsDevice? gd = _app.GraphicsDevice;
            if (gd == null || _target == null || _desktop == null) return;
            var previousTargets = gd.GetRenderTargets();
            try
            {
                gd.SetRenderTarget(_target);
                gd.Clear(new XnaColor(22, 24, 30, 255));
                _desktop.Draw(new GameTime());
                SelfCheckPreviewRendered = true;
            }
            catch (Exception ex)
            {
                StoneEngine.Core.DebugLog.Warn("[组合控件] 预览渲染失败：" + ex.Message);
            }
            finally
            {
                if (previousTargets.Length == 0) gd.SetRenderTarget(null);
                else gd.SetRenderTargets(previousTargets);
            }
        }

        private void DrawOverlay(NumVec2 origin)
        {
            GuiNodeData? root = _session.Root;
            if (root == null) return;
            var drawList = ImGuiNET.ImGui.GetWindowDrawList();
            drawList.PushClipRect(origin, origin + new NumVec2(_rtWidth, _rtHeight), true);
            try
            {
                foreach (GuiLayoutEntry entry in _session.FlattenEntries())
                {
                    if (GuiControlFactory.IsNonVisual(entry.Node.Type)) continue;
                    XnaRectangle target = _transform.ToTarget(entry.Rect);
                    NumVec2 a = origin + new NumVec2(target.X, target.Y);
                    NumVec2 b = origin + new NumVec2(target.Right, target.Bottom);
                    bool selected = _session.IsSelected(entry.Node);
                    bool hovered = ReferenceEquals(_hover, entry.Node);
                    bool clipped = IsClipped(entry.Node, entry.Rect);
                    // 平时不画边框；只在选中/悬停/超出父容器裁剪区时提示。
                    if (!selected && !hovered && !clipped) continue;
                    uint color = selected ? Pack(0.30f, 0.72f, 1f, 1f)
                        : clipped ? Pack(1f, 0.55f, 0.22f, 0.95f)
                        : Pack(0.45f, 0.75f, 0.95f, 0.9f);
                    drawList.AddRect(a, b, color, 0f, ImDrawFlags.None, selected ? 2f : 1f);
                }
                GuiNodeData? primary = _session.Primary;
                if (primary != null)
                {
                    XnaRectangle target = _transform.ToTarget(_session.AbsoluteRectOf(primary));
                    int hs = Math.Max(4, _transform.ToTargetLength(6));
                    bool rootPrimary = ReferenceEquals(primary, _session.Root);
                    foreach (GuiHandleKind kind in rootPrimary
                                 ? new[] { GuiHandleKind.BottomRight, GuiHandleKind.Right, GuiHandleKind.Bottom }
                                 : new[]
                                 {
                                     GuiHandleKind.TopLeft, GuiHandleKind.TopRight,
                                     GuiHandleKind.BottomLeft, GuiHandleKind.BottomRight,
                                     GuiHandleKind.Top, GuiHandleKind.Bottom,
                                     GuiHandleKind.Left, GuiHandleKind.Right,
                                 })
                    {
                        XnaRectangle h = GuiTreeLayout.HandleRect(target, kind, hs);
                        NumVec2 ha = origin + new NumVec2(h.X, h.Y);
                        NumVec2 hb = origin + new NumVec2(h.Right, h.Bottom);
                        drawList.AddRectFilled(ha, hb, Pack(0.30f, 0.72f, 1f, 1f));
                    }
                }
            }
            finally
            {
                drawList.PopClipRect();
            }
            // 框选矩形：画在裁剪之外（允许拖出画布范围）
            if (_marqueeActive)
            {
                XnaRectangle design = GuiTreeLayout.Normalize(_marqueeStart, _marqueeEnd);
                XnaRectangle screen = _transform.ToTarget(design);
                NumVec2 topLeft = origin + new NumVec2(screen.Left, screen.Top);
                NumVec2 bottomRight = origin + new NumVec2(screen.Right, screen.Bottom);
                drawList.AddRectFilled(topLeft, bottomRight, 0x2A5B8DEFu);
                drawList.AddRect(topLeft, bottomRight, 0xFF5B8DEFu);
            }
        }

        /// <summary>控件是否超出父容器裁剪区域（根面板不算；用于按需画橙色边框）。</summary>
        private bool IsClipped(GuiNodeData node, XnaRectangle rect)
        {
            GuiNodeData? root = _session.Root;
            if (root == null || ReferenceEquals(node, root)) return false;
            GuiNodeData? parent = _session.ParentOf(node);
            if (parent == null) return false;
            XnaRectangle parentRect = _session.AbsoluteRectOf(parent);
            return rect.Left < parentRect.Left || rect.Top < parentRect.Top
                   || rect.Right > parentRect.Right || rect.Bottom > parentRect.Bottom;
        }

        private static uint Pack(float r, float g, float b, float a)
            => ImGuiNET.ImGui.ColorConvertFloat4ToU32(new NumVec4(r, g, b, a));

        private void HandleMouse(NumVec2 origin)
        {
            GuiNodeData? root = _session.Root;
            if (root == null) return;
            NumVec2 mouse = ImGuiNET.ImGui.GetMousePos();
            XnaVector2 design = _transform.ToDesign(new XnaVector2(mouse.X - origin.X, mouse.Y - origin.Y));
            _hover = _previewHovered
                ? GuiTreeLayout.HitTest(root, design, _session.RectOverride, _session.VisibleOverride)
                : null;

            // 中键拖动 = 平移画布（进入视口模式；100% + pan=0 时自动回滚动条模式）。
            if (_previewHovered && ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Middle))
            {
                NumVec2 delta = ImGuiNET.ImGui.GetIO().MouseDelta;
                if (Math.Abs(delta.X) > 0.01f || Math.Abs(delta.Y) > 0.01f)
                {
                    float scale = MathF.Max(0.01f, _canvasScale * _viewZoom);
                    _viewPanX -= delta.X / scale;
                    _viewPanY -= delta.Y / scale;
                    ClampViewPan();
                    ApplyViewMetrics();
                }
                return;
            }

            // 页条拖拽中：实时重排（松手入一条撤销）
            if (_pageTabDragNode != null)
            {
                if (ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    UpdatePageTabDrag(design);
                    return;
                }
                EndPageTabDrag();
                return;
            }
            // 框选中：只更新矩形，松手才落选择
            if (_marqueeActive)
            {
                if (ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    _marqueeEnd = design;
                    return;
                }
                EndMarquee(root);
                return;
            }

            if (_dragNode != null)
            {
                if (ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    UpdateDrag(design);
                    return;
                }
                EndDrag();
                return;
            }

            if (!_previewHovered || !ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left)) return;
            // 页标签按下 = 切页 + 开始页条拖拽排序（优先于普通选中/框选）
            if (TryBeginPageTabDrag(design)) return;
            GuiNodeData? primary = _session.Primary;
            if (primary != null)
            {
                XnaRectangle primaryAbs = _session.AbsoluteRectOf(primary);
                GuiHandleKind handle = GuiTreeLayout.HandleAt(primaryAbs, design,
                    _transform.ToDesignLength(8));
                // 根面板位置固定 (0,0)：只允许右/下/右下改设计尺寸，左侧/上方手柄会视觉反向。
                if (ReferenceEquals(primary, root) && handle != GuiHandleKind.None
                    && handle is not (GuiHandleKind.Right or GuiHandleKind.Bottom
                        or GuiHandleKind.BottomRight))
                {
                    handle = GuiHandleKind.None;
                }
                if (handle != GuiHandleKind.None)
                {
                    BeginDrag(primary, resize: true, handle, design);
                    return;
                }
            }
            GuiNodeData? hit = GuiTreeLayout.HitTest(root, design,
                _session.RectOverride, _session.VisibleOverride);
            if (hit == null)
            {
                BeginMarquee(design);
                return;
            }
            _session.Select(hit);
            // 根面板只允许手柄改设计尺寸，不允许整体拖动；子控件可拖动。
            if (!ReferenceEquals(hit, root)) BeginDrag(hit, resize: false, GuiHandleKind.None, design);
        }

        private void BeginDrag(GuiNodeData node, bool resize, GuiHandleKind handle, XnaVector2 design)
        {
            _dragNode = node;
            _dragResize = resize;
            _dragHandle = handle;
            _dragStartDesign = design;
            _dragStartAbs = _session.AbsoluteRectOf(node);
            _dragBeforeLayout = new GuiLayoutState(node);
            _dragBeforeDesignW = _session.Asset?.DesignWidth ?? node.Width;
            _dragBeforeDesignH = _session.Asset?.DesignHeight ?? node.Height;
            _dragMoved = false;
        }

        private void UpdateDrag(XnaVector2 design)
        {
            if (_dragNode == null) return;
            XnaVector2 delta = new(design.X - _dragStartDesign.X, design.Y - _dragStartDesign.Y);
            if (Math.Abs(delta.X) >= 1f || Math.Abs(delta.Y) >= 1f) _dragMoved = true;
            GuiNodeData? root = _session.Root;
            if (root == null) return;
            int snapStep = Math.Max(1, _app.Flags.GuiSnapStep);
            bool snapGrid = _app.Flags.GuiSnapEnabled;
            if (_dragResize)
            {
                XnaRectangle proposed = GuiTreeLayout.ApplyResize(_dragStartAbs, _dragHandle, delta, 8);
                XnaRectangle next = ReferenceEquals(_dragNode, root)
                    ? GuiTreeLayout.SnapResize(proposed, _dragHandle, Array.Empty<XnaRectangle>(),
                        snapStep, snapGrid, GuiTreeLayout.DefaultSnapThreshold, out _)
                    : GuiTreeLayout.SnapResize(proposed, _dragHandle, SnapTargets(_dragNode),
                        snapStep, snapGrid, GuiTreeLayout.DefaultSnapThreshold, out _);
                if (ReferenceEquals(_dragNode, root))
                {
                    int width = Math.Clamp(next.Width, 32, 16384);
                    int height = Math.Clamp(next.Height, 32, 16384);
                    GuiTreeAsset? asset = _session.Asset;
                    if (asset == null) return;
                    asset.DesignWidth = width;
                    asset.DesignHeight = height;
                    root.X = 0;
                    root.Y = 0;
                    root.Width = width;
                    root.Height = height;
                }
                else
                {
                    // ★ 不按父容器边界钳制：控件允许越界（这样才能测 Panel.AutoScroll / 溢出裁剪）。
                    XnaRectangle parentAbs = ParentBounds(_dragNode);
                    _dragNode.X = next.X - parentAbs.Left;
                    _dragNode.Y = next.Y - parentAbs.Top;
                    _dragNode.Width = Math.Max(8, next.Width);
                    _dragNode.Height = Math.Max(8, next.Height);
                }
            }
            else
            {
                XnaRectangle proposed = GuiTreeLayout.ApplyMove(_dragStartAbs, delta);
                XnaRectangle parentAbs = ParentBounds(_dragNode);
                XnaRectangle next = GuiTreeLayout.SnapRect(proposed, SnapTargets(_dragNode),
                    XnaRectangle.Empty, snapStep, snapGrid, GuiTreeLayout.DefaultSnapThreshold, out _);
                // 允许左/右/下越界；只禁止穿过工作区顶部。
                _dragNode.X = next.X - parentAbs.Left;
                _dragNode.Y = Math.Max(parentAbs.Top, next.Y) - parentAbs.Top;
            }
            _session.NotifyProperties("拖动组合控件");
        }

        private void EndDrag()
        {
            if (_dragNode == null) return;
            GuiNodeData node = _dragNode;
            bool resize = _dragResize;
            bool moved = _dragMoved;
            int beforeW = _dragBeforeDesignW;
            int beforeH = _dragBeforeDesignH;
            GuiLayoutState before = _dragBeforeLayout;
            _dragNode = null;
            _dragMoved = false;
            if (!moved) return;
            if (resize && ReferenceEquals(node, _session.Root) && _session.Asset != null)
            {
                _session.Commands.Push(new GuiCompositeDesignSizeCommand(_session.Asset,
                    beforeW, beforeH, _session.Asset.DesignWidth, _session.Asset.DesignHeight));
            }
            else
            {
                var after = new GuiLayoutState(node);
                _session.Commands.Push(new GuiLayoutCommand("拖动控件",
                    new List<(GuiLayoutState Before, GuiLayoutState After)> { (before, after) }));
            }
            _session.NotifyProperties("组合控件布局");
        }

        /// <summary>页标签矩形（设计坐标；来自运行时 TabPage.PageBounds）。</summary>
        private List<XnaRectangle> PageTabRects(GuiNodeData? tabNode)
        {
            var rects = new List<XnaRectangle>();
            if (tabNode == null) return rects;
            if (!_preview.TryGetControl(tabNode, out StoneEngine.GUI.Control? control)
                || control is not StoneEngine.GUI.Controls.TabControl tab)
                return rects;
            foreach (StoneEngine.GUI.Controls.TabPage page in tab.TabPageCollection)
                rects.Add(_transform.ToDesign(new XnaRectangle(page.PageBounds.Left, page.PageBounds.Top,
                    page.PageBounds.Width, page.PageBounds.Height)));
            return rects;
        }

        /// <summary>页条按下：切到该页并进入拖拽排序；返回是否已接管本次按下。</summary>
        private bool TryBeginPageTabDrag(XnaVector2 design)
        {
            var point = new XnaPoint((int)design.X, (int)design.Y);
            foreach (GuiLayoutEntry entry in _session.FlattenEntries())
            {
                if (!entry.Visible) continue;
                if (!string.Equals(entry.Node.Type, "TabControl", StringComparison.Ordinal)) continue;
                if (!entry.Rect.Contains(point)) continue;
                List<XnaRectangle> rects = PageTabRects(entry.Node);
                for (int i = 0; i < rects.Count; i++)
                {
                    if (!rects[i].Contains(point)) continue;
                    GuiNodeData? page = entry.Node.Children?
                        .Where(c => GuiControlFactory.IsTabPage(c.Type)).ElementAtOrDefault(i);
                    if (page == null) return false;
                    _session.Select(page);
                    SetTabPageIndex(entry.Node, i);
                    _pageTabDragNode = entry.Node;
                    _pageTabDragPage = page;
                    _pageTabDragFrom = i;
                    _pageTabDragTarget = i;
                    return true;
                }
            }
            return false;
        }

        /// <summary>页条拖拽中：按落点换位（数据层实时重排，预览随结构重建）。</summary>
        private void UpdatePageTabDrag(XnaVector2 design)
        {
            if (_pageTabDragNode == null || _pageTabDragPage == null) return;
            List<XnaRectangle> rects = PageTabRects(_pageTabDragNode);
            if (rects.Count == 0) return;
            int x = (int)design.X;
            int target = -1;
            for (int i = 0; i < rects.Count; i++)
            {
                if (x >= rects[i].Left && x <= rects[i].Right)
                {
                    target = i;
                    break;
                }
            }
            if (target < 0) target = x < rects[0].Left ? 0 : rects.Count - 1;
            _pageTabDragTarget = target;
            List<GuiNodeData>? children = _pageTabDragNode.Children;
            if (children == null) return;
            int current = children.IndexOf(_pageTabDragPage);
            if (current < 0 || target == current) return;
            children.RemoveAt(current);
            children.Insert(target, _pageTabDragPage);
            SetTabPageIndex(_pageTabDragNode, target);
            _session.Notify(GuiChangeKind.Structure, true, $"页顺序：{target + 1}/{rects.Count}");
        }

        private void EndPageTabDrag()
        {
            if (_pageTabDragNode == null) return;
            GuiNodeData tab = _pageTabDragNode;
            GuiNodeData? page = _pageTabDragPage;
            int from = _pageTabDragFrom;
            int to = _pageTabDragTarget;
            _pageTabDragNode = null;
            _pageTabDragPage = null;
            if (page == null || from == to) return;
            _session.Commands.Push(new GuiReorderNodeCommand("调整页顺序", tab, page, from, to));
            _session.Notify(GuiChangeKind.Structure, true, "调整页顺序");
        }

        /// <summary>把 TabControl 的当前页切到 index（写 selectedIndex，可撤销）。</summary>
        private void SetTabPageIndex(GuiNodeData tab, int index)
        {
            StoneEngine.GUI.GuiPropertyDef? def =
                StoneEngine.GUI.GuiPropertySchema.Find("TabControl", "selectedIndex");
            if (def == null) return;
            if (_preview.TryGetControl(tab, out StoneEngine.GUI.Control? control)
                && control is StoneEngine.GUI.Controls.TabControl runtime)
            {
                StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(tab, def, index.ToString(), runtime);
            }
            else
            {
                StoneEngine.GUI.GuiPropertySchema.SetValue(tab, def, index.ToString());
            }
        }

        private void BeginMarquee(XnaVector2 design)
        {
            _marqueeActive = true;
            _marqueeStart = design;
            _marqueeEnd = design;
            _marqueeAdditive = ImGuiNET.ImGui.GetIO().KeyCtrl;
            if (!_marqueeAdditive) _session.ClearSelection();
        }

        private void EndMarquee(GuiNodeData root)
        {
            _marqueeActive = false;
            XnaRectangle rect = GuiTreeLayout.Normalize(_marqueeStart, _marqueeEnd);
            int count = ApplyMarquee(root, rect, _marqueeAdditive);
            _session.Notify(GuiChangeKind.Selection, false, count == 0 ? "框选：无命中" : $"框选：选中 {count} 个控件");
        }

        /// <summary>把矩形内（与其相交）的可见控件加入选中；返回命中数（自检也走这条路径）。</summary>
        private int ApplyMarquee(GuiNodeData root, XnaRectangle rect, bool additive)
        {
            int count = 0;
            foreach (GuiLayoutEntry entry in _session.FlattenEntries())
            {
                if (ReferenceEquals(entry.Node, root)) continue;
                if (!entry.Visible) continue;
                if (!GuiTreeLayout.Intersects(rect, entry.Rect)) continue;
                _session.Select(entry.Node, additive: additive || count > 0);
                count++;
            }
            return count;
        }

        /// <summary>自检：用两个设计坐标角点框选，返回命中数（与拖拽共用 ApplyMarquee）。</summary>
        internal int SelfCheckMarqueeSelect(XnaVector2 start, XnaVector2 end)
        {
            GuiNodeData? root = _session.Root;
            if (root == null) return 0;
            _session.ClearSelection();
            return ApplyMarquee(root, GuiTreeLayout.Normalize(start, end), false);
        }

        /// <summary>自检：把第 from 页移到 to，返回是否成功（与拖拽共用 ReorderPage 语义）。</summary>
        internal bool SelfCheckReorderPage(GuiNodeData tab, int from, int to)
        {
            List<GuiNodeData>? children = tab.Children;
            if (children == null || from < 0 || from >= children.Count) return false;
            GuiNodeData page = children[from];
            if (to < 0 || to >= children.Count) return false;
            children.RemoveAt(from);
            children.Insert(to, page);
            _session.Commands.Push(new GuiReorderNodeCommand("调整页顺序", tab, page, from, to));
            _session.Notify(GuiChangeKind.Structure, true, "调整页顺序");
            return true;
        }

        /// <summary>吸附参考：被拖控件同级的兄弟 + 父容器矩形（与场景 GUI 编辑一致）。</summary>
        private List<XnaRectangle> SnapTargets(GuiNodeData moving)
        {
            var targets = new List<XnaRectangle>();
            GuiNodeData? parent = _session.ParentOf(moving);
            if (parent == null) return targets;
            targets.Add(_session.AbsoluteRectOf(parent));
            foreach (GuiNodeData sibling in parent.Children ?? new List<GuiNodeData>())
            {
                if (ReferenceEquals(sibling, moving)) continue;
                targets.Add(_session.AbsoluteRectOf(sibling));
            }
            return targets;
        }

        private XnaRectangle ParentBounds(GuiNodeData node)
        {
            GuiNodeData? root = _session.Root;
            if (root == null) return XnaRectangle.Empty;
            if (ReferenceEquals(node, root)) return GuiTreeLayout.DesignFrame(_session.Asset);
            GuiNodeData? parent = _session.ParentOf(node);
            return parent == null ? GuiTreeLayout.DesignFrame(_session.Asset) : _session.AbsoluteRectOf(parent);
        }

        /// <summary>独立预览的 TabPage 页面区 / 自动尺寸矩形（运行时控件 → 设计坐标）。</summary>
        private XnaRectangle? LocalRectOverride(GuiNodeData node)
        {
            if (!GuiControlFactory.IsTabPage(node.Type) && !GuiControlFactory.IsAutoSized(node.Type))
                return null;
            if (!_preview.TryGetControl(node, out StoneEngine.GUI.Control? control) || control == null)
                return null;
            return _transform.ToDesign(new XnaRectangle(control.AbsoluteLocation, control.Size));
        }

        /// <summary>独立预览只显示 TabControl 当前选中页（与场景编辑器一致）。</summary>
        private bool LocalVisibleOverride(GuiNodeData node)
        {
            if (!GuiControlFactory.IsTabPage(node.Type)) return true;
            GuiNodeData? tab = _session.ParentOf(node);
            if (tab == null) return true;
            int pageIndex = GuiPageLayout.PageIndex(tab, node);
            if (pageIndex < 0) return true;
            if (!_preview.TryGetControl(tab, out StoneEngine.GUI.Control? control)
                || control is not StoneEngine.GUI.Controls.TabControl tabControl)
                return pageIndex == 0;
            return tabControl.SelectedIndex == pageIndex;
        }

        private void HandleToolboxDrop(NumVec2 origin)
        {
            if (_app.GuiToolboxDragType == null && _app.GuiToolboxDragTemplate == null) return;
            if (!ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left)) return;
            // 未悬停在预览上：交给场景视口/EditorUi 统一清理（多面板时不要抢先清掉）。
            if (!_previewHovered) return;
            NumVec2 mouse = ImGuiNET.ImGui.GetMousePos();
            XnaVector2 design = _transform.ToDesign(new XnaVector2(mouse.X - origin.X, mouse.Y - origin.Y));
            string? type = _app.GuiToolboxDragType;
            string? composite = _app.GuiToolboxDragTemplate;
            _app.ClearGuiToolboxDrag();
            if (!string.IsNullOrEmpty(composite)) AddCompositeAt(composite, design);
            else if (!string.IsNullOrEmpty(type)) AddControlAt(type, design);
        }

        private void AddControlAt(string type, XnaVector2 design)
        {
            if (!GuiControlFactory.AddableTypes.Contains(type)) return;
            GuiNodeData? root = _session.Root;
            if (root == null) return;
            GuiNodeData? hit = GuiTreeLayout.HitTest(root, design,
                _session.RectOverride, _session.VisibleOverride);
            GuiNodeData parent = hit != null && GuiControlFactory.IsContainer(hit.Type)
                ? hit
                : _session.ParentOf(hit) ?? root;
            if (string.Equals(parent.Type, "TabControl", StringComparison.Ordinal))
            {
                _session.AddControl(type, parent);
                return;
            }
            XnaPoint size = GuiControlFactory.DefaultSize(type);
            XnaRectangle parentAbs = _session.AbsoluteRectOf(parent);
            // 允许负坐标：拖到容器左/上边界外也能落点（便于制造溢出/滚动场景）。
            int x = (int)design.X - parentAbs.X - size.X / 2;
            int y = (int)design.Y - parentAbs.Y - size.Y / 2;
            _session.AddControl(type, parent, x, y);
        }

        private void AddCompositeAt(string controlName, XnaVector2 design)
        {
            CompositeControlInfo? info = _app.FindCompositeControl(controlName);
            if (info == null) return;
            GuiNodeData? root = _session.Root;
            if (root == null) return;
            GuiNodeData? hit = GuiTreeLayout.HitTest(root, design,
                _session.RectOverride, _session.VisibleOverride);
            GuiNodeData parent = hit != null && GuiControlFactory.IsContainer(hit.Type)
                ? hit
                : _session.ParentOf(hit) ?? root;
            if (string.Equals(parent.Type, "TabControl", StringComparison.Ordinal))
            {
                _session.AddComposite(info.Name, info.DesignWidth, info.DesignHeight, parent);
                return;
            }
            XnaRectangle parentAbs = _session.AbsoluteRectOf(parent);
            int x = (int)design.X - parentAbs.X - info.DesignWidth / 2;
            int y = (int)design.Y - parentAbs.Y - info.DesignHeight / 2;
            _session.AddComposite(info.Name, info.DesignWidth, info.DesignHeight, parent, x, y);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_session != null)
            {
                _session.Changed -= OnSessionChanged;
                if (_session.RectOverride == LocalRectOverride) _session.RectOverride = null;
                if (_session.VisibleOverride == LocalVisibleOverride) _session.VisibleOverride = null;
            }
            if (_textureId != 0)
            {
                _app.ImGui?.UnregisterTexture(_textureId);
                _textureId = 0;
            }
            _target?.Dispose();
            _target = null;
            _preview.Clear();
            _desktop?.Dispose();
            _desktop = null;
        }
    }
}
