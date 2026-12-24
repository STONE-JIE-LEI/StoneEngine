using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.GUI;
using StoneEngine.Nodes;
using GuiControl = StoneEngine.GUI.Control;

namespace StoneEngine.Editor.Gui
{
    /// <summary>
    /// 编辑期“活预览”：把 <see cref="GuiEditSession"/> 里的资产<b>实时</b>同步到场景里 GUIDesktop
    /// 的运行时 <see cref="Desktop"/>，让视口里看到的就是正在编辑的界面。
    /// <para>
    /// ★ 结构性变更（增删/重排）→ 重建控件树；属性/布局变更 → 就地写回（拖拽 60fps 也便宜）。
    /// 重建会记录 <see cref="GuiNodeData"/> → <see cref="GuiControl"/> 映射，供就地写回使用。
    /// </para>
    /// </summary>
    public sealed class GuiLivePreview
    {
        private readonly Dictionary<GuiNodeData, GuiControl> _map = new();
        private readonly List<string> _warnings = new();
        private readonly Dictionary<GuiNodeData, (string Name, int Width, int Height, string Template,
            string ScalePolicy, string Appearance, int OverridesSignature)> _builtComposites = new();
        private Desktop? _desktop;
        private GuiTreeAsset? _asset;
        private GuiTextureResolver? _resolver;
        private GuiDesignTransform _transform = GuiDesignTransform.Identity;
        private bool _inputEnabled = true;

        /// <summary>当前绑定的资产类型（屏幕 .gui / 组合控件 .comc；决定根面板构建语义）。</summary>
        public GuiAssetKind Kind { get; private set; } = GuiAssetKind.Screen;

        /// <summary>当前绑定的桌面（未绑定 null）。</summary>
        public Desktop? Desktop => _desktop;

        /// <summary>当前使用的设计变换（设计坐标 → 桌面像素）。</summary>
        public GuiDesignTransform Transform => _transform;

        /// <summary>控件事件宿主（GUIDesktop 实况节点；编辑器预览用）。</summary>
        public Func<Node?>? EventOwner { get; set; }

        /// <summary>控件事件分发器（空 = <see cref="UIDesktop.DefaultEventDispatcher"/>）。</summary>
        public IGuiEventDispatcher? EventDispatcher { get; set; }

        /// <summary>
        /// 组合控件文本提供者（编辑器读 Catalog/.comc 会话；空 = Composite 实例只警告不展开）。
        /// <para>每次 Rebuild 新建解析器，.comc 保存后自然读到新内容。</para>
        /// </summary>
        public GuiTemplateTextProvider? TemplateTextProvider { get; set; }

        /// <summary>是否让绑定桌面处理输入（GUI 编辑模式 = false：只渲染，不触发控件事件）。</summary>
        public bool InputEnabled
        {
            get => _inputEnabled;
            set
            {
                _inputEnabled = value;
                if (_desktop != null) _desktop.InputEnabled = value;
            }
        }

        /// <summary>映射到的控件数量（= 树里成功构建的控件数）。</summary>
        public int MappedCount => _map.Count;

        /// <summary>已绑定的资产。</summary>
        public GuiTreeAsset? Asset => _asset;

        /// <summary>是否已绑定某个桌面。</summary>
        public bool IsBound => _desktop != null;

        /// <summary>绑定桌面与资产（首次进入 GUI 模式/组合控件编辑器时调用；不重建树）。</summary>
        public void Bind(Desktop? desktop, GuiTreeAsset? asset, GuiTextureResolver? resolver,
            GuiDesignTransform? transform = null, GuiAssetKind kind = GuiAssetKind.Screen)
        {
            _desktop = desktop;
            _asset = asset;
            _resolver = resolver;
            _transform = transform ?? GuiDesignTransform.Identity;
            Kind = kind;
            _map.Clear();
            _builtComposites.Clear();
            // 绑定新桌面时继承编辑态输入开关（重载资产可能换 Desktop 实例）。
            if (_desktop != null) _desktop.InputEnabled = _inputEnabled;
        }

        /// <summary>
        /// 更换设计变换（视口尺寸/缩放模式变化）。
        /// <paramref name="rebuild"/> = true 时整树重建（缩放变化需要重捕获锚点边距），否则就地重写。
        /// </summary>
        public void SetTransform(GuiDesignTransform transform, bool rebuild = false)
        {
            if (_transform.NearlyEquals(transform)) return;
            _transform = transform;
            if (rebuild) Rebuild();
            else Apply();
        }

        /// <summary>
        /// 跟踪会话换了资产对象（重新加载/另存为）：映射表立刻作废，下次 Rebuild/Apply 重建。
        /// <para>★ 不更新这里的话，“重载后继续拖动/缩放”会改到旧对象，运行时控件看着不动。</para>
        /// </summary>
        public void Rebind(GuiTreeAsset? asset)
        {
            if (ReferenceEquals(_asset, asset)) return;
            _asset = asset;
            _map.Clear();
            _builtComposites.Clear();
        }

        /// <summary>
        /// 结构自愈：把 TabControl 下**非 TabPage** 的子节点移入最后一张页（没有页就先建一张）。
        /// <para>TabControl 的构建只接受 TabPage 子节点，其余会被 <c>continue</c> 掉 ——
        /// 结果是"控件树里看得见、视口里没有控件、属性面板改了完全没反应"。
        /// 移到页内容区后，数据树与运行时控件树一致，布局/映射/属性写回同时恢复正常。</para>
        /// </summary>
        internal static void NormalizeTabControlChildren(GuiNodeData root)
        {
            if (root == null) return;
            var stack = new Stack<GuiNodeData>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                GuiNodeData node = stack.Pop();
                if (node.Children == null || node.Children.Count == 0) continue;
                if (string.Equals(node.Type, "TabControl", StringComparison.Ordinal))
                {
                    List<GuiNodeData> pages = node.Children
                        .Where(c => GuiControlFactory.IsTabPage(c.Type)).ToList();
                    List<GuiNodeData> strays = node.Children
                        .Where(c => !GuiControlFactory.IsTabPage(c.Type)).ToList();
                    if (strays.Count > 0)
                    {
                        if (pages.Count == 0)
                        {
                            var page = new GuiNodeData
                            {
                                Type = "TabPage",
                                Name = "Page1",
                                Text = "Page1",
                                Width = Math.Max(1, node.Width),
                                Height = Math.Max(1, node.Height),
                            };
                            node.Children.Add(page);
                            pages.Add(page);
                        }
                        GuiNodeData target = pages[^1];
                        target.Children ??= new List<GuiNodeData>();
                        foreach (GuiNodeData stray in strays)
                        {
                            node.Children.Remove(stray);
                            target.Children.Add(stray);
                        }
                        StoneEngine.Core.DebugLog.Warn(
                            $"[GUI] TabControl「{node.Name}」下有 {strays.Count} 个非 TabPage 子节点，" +
                            $"已移入页「{target.Name}」（TabControl 只承载 TabPage）。");
                    }
                }
                foreach (GuiNodeData child in node.Children) stack.Push(child);
            }
        }

        /// <summary>按当前资产重建整棵运行时控件树（并重建映射）。</summary>
        public bool Rebuild()
        {
            if (_desktop == null || _asset?.Root == null) return false;
            // ★ 结构自愈：TabControl 只认 TabPage 子节点，误放的控件会被构建器忽略
            //   （树上看得见、视口里没有对应控件 ⇒ 属性面板改了"没反应"）。重建前把它们归入末页。
            NormalizeTabControlChildren(_asset.Root);
            foreach (GuiControl control in new List<GuiControl>(_desktop.Controls))
                _desktop.RemoveControl(control);
            _map.Clear();
            _warnings.Clear();
            _builtComposites.Clear();
            GuiTemplateResolver? templates = TemplateTextProvider == null
                ? null
                : new GuiTemplateResolver(TemplateTextProvider);
            GuiControl? root = Kind == GuiAssetKind.CompositeControl
                ? GuiTreeBuilder.BuildComposite(_desktop, _asset, _warnings, _resolver, _map, _transform, templates)
                : GuiTreeBuilder.Build(_desktop, _asset, _warnings, _resolver, _map, _transform, templates);
            foreach (string warning in _warnings) StoneEngine.Core.DebugLog.Warn(warning);
            if (root == null) return false;
            // 记录实例的构建快照：尺寸/名称/comc 变化时必须重建（烘焙坐标与前缀会过期）。
            foreach (GuiLayoutEntry entry in GuiTreeLayout.Flatten(_asset.Root))
            {
                if (!GuiComposite.IsTemplateInstance(entry.Node)) continue;
                _builtComposites[entry.Node] = (entry.Node.Name, entry.Node.Width, entry.Node.Height,
                    GuiComposite.GetTemplateName(entry.Node) ?? string.Empty,
                    GuiComposite.GetScalePolicy(entry.Node).ToString(),
                    GuiComposite.GetAppearance(entry.Node),
                    GuiComposite.OverridesSignature(entry.Node));
            }
            // 事件绑定：与运行时同一套（改方法名不需要重建；重建后重新挂接新控件）。
            GuiControlEvents.AttachAll(_map, EventOwner, EventDispatcher ?? UIDesktop.DefaultEventDispatcher);
            // 数据绑定：就地 Apply 时也要同步一次（编辑器里「刚加的绑定」不会重建控件树）。
            GuiBindings.AttachAll(_desktop, _map, EventOwner, _resolver);
            GuiBindings.AttachAll(_desktop, _map, EventOwner, _resolver);
            TwoWayDataBindingEngine.AttachAll(_desktop, _map, EventOwner);
            // 资产里的根尺寸可能大于桌面：桌面按 1:1 设计像素绘制，不额外缩放。
            return true;
        }

        /// <summary>
        /// 把资产里所有节点的属性/布局就地写回运行时控件。
        /// <para>★ 只遍历会话资产树：组合控件克隆节点不在会话里，不能把它们的默认
        /// Visible/Enabled 重放回实例级级联结果。</para>
        /// </summary>
        public void Apply()
        {
            if (_desktop == null || _asset?.Root == null) return;
            if (_map.Count == 0)
            {
                Rebuild();
                return;
            }
            if (NeedsCompositeRebuild())
            {
                Rebuild();
                return;
            }
            foreach (GuiLayoutEntry entry in GuiTreeLayout.Flatten(_asset.Root))
            {
                if (!_map.TryGetValue(entry.Node, out GuiControl? control)) continue;
                bool isRoot = Kind == GuiAssetKind.Screen && ReferenceEquals(entry.Node, _asset.Root);
                GuiTreeBuilder.ApplyToControl(control, entry.Node, isRoot, _resolver, _transform);
                // 组合控件预览的根面板按变换偏移放置（独立预览为 0,0）；ApplyToControl(isRoot:false) 不写偏移。
                if (Kind == GuiAssetKind.CompositeControl && ReferenceEquals(entry.Node, _asset.Root))
                {
                    control.Location = new Microsoft.Xna.Framework.Point(
                        (int)MathF.Round(_transform.OffsetX),
                        (int)MathF.Round(_transform.OffsetY));
                }
            }
            // 数据绑定：就地 Apply 也要同步（编辑器里「刚加的绑定」不会触发重建，光靠 Rebuild 挂接会漏）。
            GuiBindings.AttachAll(_desktop, _map, EventOwner, _resolver);
            TwoWayDataBindingEngine.AttachAll(_desktop, _map, EventOwner);
        }

        /// <summary>实例名/宽高/组合控件名/缩放策略/外观来源/覆盖内容变化 → 内容与前缀必须重新烘焙。</summary>
        private bool NeedsCompositeRebuild()
        {
            if (_builtComposites.Count == 0) return false;
            foreach (KeyValuePair<GuiNodeData, (string Name, int Width, int Height, string Template,
                         string ScalePolicy, string Appearance, int OverridesSignature)> pair
                     in _builtComposites)
            {
                GuiNodeData node = pair.Key;
                if (!GuiComposite.IsTemplateInstance(node)) return true;
                string template = GuiComposite.GetTemplateName(node) ?? string.Empty;
                string policy = GuiComposite.GetScalePolicy(node).ToString();
                if (!string.Equals(pair.Value.Name, node.Name, StringComparison.Ordinal)
                    || pair.Value.Width != node.Width
                    || pair.Value.Height != node.Height
                    || !string.Equals(pair.Value.Template, template, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(pair.Value.ScalePolicy, policy, StringComparison.Ordinal)
                    // 外观自持只影响「构建期落 ThemeOverride/Font」⇒ 切 Inherit/Own 必须重建。
                    || !string.Equals(pair.Value.Appearance, GuiComposite.GetAppearance(node),
                        StringComparison.Ordinal)
                    || pair.Value.OverridesSignature != GuiComposite.OverridesSignature(node))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>取控件 （用于自检/定位）。</summary>
        public bool TryGetControl(GuiNodeData? node, out GuiControl? control)
        {
            control = null;
            return node != null && _map.TryGetValue(node, out control);
        }

        /// <summary>解绑并清空。</summary>
        public void Clear()
        {
            // 退出 GUI 编辑：恢复桌面输入，避免场景里的 UI 永远不响应鼠标。
            GuiBindings.DetachAll(_desktop);
            TwoWayDataBindingEngine.DetachAll(_desktop);
            if (_desktop != null) _desktop.InputEnabled = true;
            _inputEnabled = true;
            _desktop = null;
            _asset = null;
            _transform = GuiDesignTransform.Identity;
            Kind = GuiAssetKind.Screen;
            _map.Clear();
            _builtComposites.Clear();
            TemplateTextProvider = null;
        }
    }
}
