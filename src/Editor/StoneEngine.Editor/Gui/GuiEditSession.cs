using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StoneEngine.Editor.Commands;
using StoneEngine.GUI;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Editor.Gui
{
    /// <summary>
    /// GUI 控件树编辑会话：一份资产 + 选中集 + 脏标记 + 撤销栈 + 变更事件。
    /// <para>
    /// ★ 面板（<c>GuiEditorPanel</c>）与视口（<c>GuiViewportController</c>/<c>EditorOverlay</c>）<b>共用同一个会话</b>，
    /// 不要再各存一份 <c>_asset/_selected/_dirty</c> —— 那是"面板改了视口不知道"的根因。
    /// </para>
    /// <para>
    /// 结构性命令（增删/重排/粘贴）用<b>对象保留</b>的插入/移除实现，不做整树快照替换，
    /// 因此选中引用与外部映射表在撤销/重做后依然有效。
    /// </para>
    /// </summary>
    public sealed class GuiEditSession
    {
        /// <summary>无标题会话的临时名计数。</summary>
        private static int _untitledCounter;

        private string? _clipboardJson = string.Empty;
        private int _clipboardCount;

        /// <summary>资产文件绝对路径（未落盘的新资产为 null）。</summary>
        public string? Uri { get; private set; }

        /// <summary>当前资产。</summary>
        public GuiTreeAsset? Asset { get; private set; }

        /// <summary>根控件。</summary>
        public GuiNodeData? Root => Asset?.Root;

        /// <summary>窗口标题用的显示名。</summary>
        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrEmpty(Uri)) return Path.GetFileName(Uri);
                return Asset?.Name ?? "(未加载)";
            }
        }

        /// <summary>是否有未保存改动。</summary>
        public bool Dirty { get; private set; }

        /// <summary>是否已加载出控件树。</summary>
        public bool IsLoaded => Asset?.Root != null;

        /// <summary>撤销/重做栈（仅本资产的 GUI 命令）。</summary>
        public CommandStack Commands { get; } = new();

        /// <summary>选中集（顺序 = 加入顺序，最后一个是主选中）。</summary>
        public List<GuiNodeData> Selection { get; } = new();

        /// <summary>主选中控件（没有则 null）。</summary>
        public GuiNodeData? Primary => Selection.Count == 0 ? null : Selection[Selection.Count - 1];

        /// <summary>状态栏提示。</summary>
        public string Status { get; set; } = string.Empty;

        /// <summary>变更通知（Selection = 只变选中；其余需要刷新活预览/面板）。</summary>
        public event Action<GuiChangeKind>? Changed;

        /// <summary>下一次变更是否强制要求重建控件树（活预览用）。</summary>
        public bool StructureDirty { get; private set; } = true;

        /// <summary>
        /// 个别节点的绝对设计矩形覆盖（编辑器注入）。
        /// <para>用于 TabPage：页面区域由运行时 TabControl 的页条高度决定，资产里的 x/y/w/h 只是占位。</para>
        /// </summary>
        public Func<GuiNodeData, Rectangle?>? RectOverride { get; set; }

        /// <summary>可见性覆盖（编辑器注入）：TabPage 只显示当前选中的页，未选中页的内容不参与绘制/拾取。</summary>
        public Func<GuiNodeData, bool>? VisibleOverride { get; set; }

        /// <summary>取某控件的绝对设计矩形（含 TabPage 覆盖）。</summary>
        public Rectangle AbsoluteRectOf(GuiNodeData? node)
            => Root == null || node == null ? Rectangle.Empty : GuiTreeLayout.AbsoluteRect(Root, node, RectOverride);

        /// <summary>展开整棵树（含 TabPage 覆盖），供视口/叠加层使用。</summary>
        public List<GuiLayoutEntry> FlattenEntries()
            => GuiTreeLayout.Flatten(Root, RectOverride, VisibleOverride);

        /// <summary>是否存在可撤销命令。</summary>
        public bool CanUndo => Commands.CanUndo;

        /// <summary>是否存在可重做命令。</summary>
        public bool CanRedo => Commands.CanRedo;

        /// <summary>内部剪贴板是否有可粘贴内容。</summary>
        public bool HasClipboard => !string.IsNullOrEmpty(_clipboardJson);

        /// <summary>下一条撤销命令名。</summary>
        public string UndoName => Commands.NextUndo?.Name ?? string.Empty;

        /// <summary>下一条重做命令名。</summary>
        public string RedoName => Commands.NextRedo?.Name ?? string.Empty;

        /// <summary>打开/切换到资产文件。</summary>
        public bool Open(string uri)
        {
            Uri = string.IsNullOrWhiteSpace(uri) ? null : Path.GetFullPath(uri);
            Reload();
            return IsLoaded;
        }

        /// <summary>新建一个未落盘的空控件树（保存时写 <paramref name="uri"/>）。</summary>
        public void CreateNew(GuiTreeAsset asset, string? uri = null)
        {
            Uri = string.IsNullOrWhiteSpace(uri) ? null : Path.GetFullPath(uri);
            Asset = asset;
            Asset.Root ??= GuiNodeData.Create("Panel", 0, 0, Asset.DesignWidth, Asset.DesignHeight);
            Selection.Clear();
            Selection.Add(Asset.Root);
            Commands.Clear();
            Dirty = true;
            StructureDirty = true;
            Status = uri == null ? "新控件树（未保存）" : $"已创建：{Path.GetFileName(uri)}";
            Changed?.Invoke(GuiChangeKind.Reload);
        }

        /// <summary>从磁盘重新加载（丢弃未保存改动与撤销栈）。</summary>
        public void Reload()
        {
            var warnings = new List<string>();
            Asset = Uri == null ? null : GuiTreeSerializer.LoadFromFile(Uri, warnings);
            foreach (string warning in warnings) StoneEngine.Core.DebugLog.Warn(warning);
            Selection.Clear();
            if (Asset?.Root != null) Selection.Add(Asset.Root);
            Commands.Clear();
            Dirty = false;
            StructureDirty = true;
            Status = Asset == null
                ? "加载失败：" + (warnings.FirstOrDefault() ?? "未知错误")
                : $"已加载：{Path.GetFileName(Uri)}";
            Changed?.Invoke(GuiChangeKind.Reload);
        }

        /// <summary>保存到 <see cref="Uri"/>；无路径返回 false。</summary>
        /// <summary>资产保存成功后触发（参数 = 资产文件绝对路径）；供宿主失效资源缓存。</summary>
        public event Action<string>? Saved;

        public bool Save()
        {
            if (Asset == null || Uri == null)
            {
                Status = "没有文件路径，无法保存（请先另存）。";
                return false;
            }
            try
            {
                Asset.Name = Path.GetFileNameWithoutExtension(Uri);
                GuiTreeSerializer.SaveToFile(Asset, Uri);
                Dirty = false;
                Status = $"已保存：{Path.GetFileName(Uri)}";
                // ★ 必须失效资源缓存：活预览用内存资产，而 F6/Player 用 IResourceManager.Load<string>
                //   读磁盘；不失效会拿到旧字符串 → 新加的控件在预览里"消失"。
                Saved?.Invoke(Uri);
                Changed?.Invoke(GuiChangeKind.Selection);
                return true;
            }
            catch (Exception ex)
            {
                Status = $"保存失败：{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        /// <summary>脏时保存（F5 前调用）。</summary>
        public bool SaveIfDirty(bool force = false)
        {
            if (!force && !Dirty) return true;
            if (Asset == null || Uri == null) return true;
            return Save();
        }

        /// <summary>标记脏并广播变更。</summary>
        public void Notify(GuiChangeKind kind, bool markDirty = true, string? status = null)
        {
            if (markDirty) Dirty = true;
            if (!string.IsNullOrEmpty(status)) Status = status!;
            // Reload = 整份外观/资产级设置变了（主题/字体/缩放模式）：必须重建，不能只就地写属性。
            if (kind is GuiChangeKind.Structure or GuiChangeKind.Reload) StructureDirty = true;
            Changed?.Invoke(kind);
        }

        /// <summary>属性编辑后调用（就地同步活预览 + 脏标记）。</summary>
        public void NotifyProperties(string? status = null) => Notify(GuiChangeKind.Properties, true, status);

        /// <summary>布局拖拽中调用（不入撤销栈，松手时才入栈）。</summary>
        public void NotifyLayout(string? status = null) => Notify(GuiChangeKind.Properties, true, status);

        /// <summary>清掉“需要重建”标记（活预览重建后调用）。</summary>
        public void ClearStructureDirty() => StructureDirty = false;

        /// <summary>控件是否在选中集里。</summary>
        public bool IsSelected(GuiNodeData? node)
            => node != null && Selection.Any(n => ReferenceEquals(n, node));

        /// <summary>整组替换选中集。</summary>
        public void SetSelection(IEnumerable<GuiNodeData>? nodes)
        {
            Selection.Clear();
            if (nodes != null)
            {
                foreach (GuiNodeData node in nodes)
                {
                    if (node != null && !Selection.Any(n => ReferenceEquals(n, node))) Selection.Add(node);
                }
            }
            Changed?.Invoke(GuiChangeKind.Selection);
        }

        /// <summary>选中一个控件（<paramref name="additive"/> = Ctrl 追加/切换）。</summary>
        public void Select(GuiNodeData? node, bool additive = false)
        {
            if (node == null)
            {
                if (Selection.Count == 0) return;
                Selection.Clear();
                Changed?.Invoke(GuiChangeKind.Selection);
                return;
            }
            if (!additive)
            {
                if (Selection.Count == 1 && ReferenceEquals(Selection[0], node)) return;
                Selection.Clear();
                Selection.Add(node);
            }
            else if (!IsSelected(node))
            {
                Selection.Add(node);
            }
            else if (Selection.Count > 1)
            {
                Selection.RemoveAll(n => ReferenceEquals(n, node));
            }
            Changed?.Invoke(GuiChangeKind.Selection);
        }

        /// <summary>清空选中集。</summary>
        public void ClearSelection() => Select(null);

        /// <summary>选中整棵树（根 + 所有后代）。</summary>
        public void SelectAll()
        {
            if (Root == null) return;
            Selection.Clear();
            foreach (GuiLayoutEntry entry in GuiTreeLayout.Flatten(Root)) Selection.Add(entry.Node);
            Changed?.Invoke(GuiChangeKind.Selection);
        }

        /// <summary>把选中集收缩到仍存在于树中的控件（撤销/重做后调用）。</summary>
        public void PruneSelection()
        {
            if (Root == null)
            {
                Selection.Clear();
                return;
            }
            var alive = new HashSet<GuiNodeData>(GuiTreeLayout.Flatten(Root).Select(e => e.Node));
            int removed = Selection.RemoveAll(n => !alive.Contains(n));
            if (removed > 0) Changed?.Invoke(GuiChangeKind.Selection);
        }

        /// <summary>取父容器（根返回 null）。</summary>
        public GuiNodeData? ParentOf(GuiNodeData? node)
            => Root == null || node == null || ReferenceEquals(node, Root) ? null : GuiTreeLayout.FindParent(Root, node);

        /// <summary>控件在父容器里的索引（根返回 -1）。</summary>
        public int IndexOf(GuiNodeData? node)
            => Root == null || node == null ? -1 : GuiTreeLayout.IndexInParent(Root, node);

        /// <summary>是否根控件。</summary>
        public bool IsRoot(GuiNodeData? node) => node != null && ReferenceEquals(node, Root);

        /// <summary>
        /// 添加控件：容器选中 → 落在容器内；普通控件选中 → 落在它下方；否则落在根内。
        /// 位置按容器居中/避让计算，并保证不超出父容器（父容器尺寸无效时退回 (8,8)）。
        /// </summary>
        public GuiNodeData? AddControl(string type, GuiNodeData? parent = null, int? x = null, int? y = null)
        {
            if (Asset?.Root == null) return null;
            if (string.Equals(type, GuiComposite.NodeType, StringComparison.Ordinal))
            {
                Status = "组合控件请从 Toolbox 的 .comc 列表添加（需要 properties.template）。";
                return null;
            }
            if (!GuiControlFactory.AddableTypes.Contains(type)) return null;
            Microsoft.Xna.Framework.Point size = GuiControlFactory.DefaultSize(type);
            return InsertNode(type, size.X, size.Y, parent, x, y, null, type);
        }

        /// <summary>
        /// 添加组合控件实例：位置/尺寸/落点规则与 <see cref="AddControl"/> 相同，
        /// 但尺寸取 .comc 设计尺寸，并写入 <c>properties.template</c>。
        /// </summary>
        /// <param name="templateName">组合控件 canonical 名（Content 资产名，去 .comc）。</param>
        /// <param name="designWidth">组合控件设计宽（实例默认宽）。</param>
        /// <param name="designHeight">组合控件设计高（实例默认高）。</param>
        public GuiNodeData? AddComposite(string templateName, int designWidth, int designHeight,
            GuiNodeData? parent = null, int? x = null, int? y = null)
        {
            if (Asset?.Root == null) return null;
            string canonical = GuiComposite.NormalizeTemplateName(templateName);
            if (canonical.Length == 0)
            {
                Status = "未指定组合控件。";
                return null;
            }
            string baseName = canonical;
            int slash = baseName.LastIndexOf('/');
            if (slash >= 0) baseName = baseName[(slash + 1)..];
            if (string.IsNullOrWhiteSpace(baseName)) baseName = GuiComposite.NodeType;
            int width = Math.Max(1, designWidth);
            int height = Math.Max(1, designHeight);
            return InsertNode(GuiComposite.NodeType, width, height, parent, x, y,
                node => GuiComposite.SetTemplateName(node, canonical), baseName);
        }

        /// <summary>共享插入逻辑：容器/TabControl 页/非视觉根层/居中避让/唯一名/一条撤销。</summary>
        private GuiNodeData? InsertNode(string type, int width, int height, GuiNodeData? parent,
            int? x, int? y, Action<GuiNodeData>? configure, string nameBase)
        {
            GuiNodeData? anchor = Primary;
            parent ??= anchor != null && GuiControlFactory.IsContainer(anchor.Type)
                ? anchor
                : ParentOf(anchor) ?? Root;
            if (parent == null) return null;

            // ToolTip 是非视觉覆盖层：始终挂根面板下（与根同级），不进入视口容器。
            if (GuiControlFactory.IsNonVisual(type))
            {
                parent = Root;
                x ??= 0;
                y ??= 0;
            }

            // 选中 TabControl 时，新控件落到它当前（最后一个）页；没有页就顺带建一页（同一条撤销）。
            var commands = new List<IGuiCommand>();
            if (string.Equals(parent.Type, "TabControl", StringComparison.Ordinal))
            {
                GuiNodeData? page = parent.Children?.LastOrDefault(c => GuiControlFactory.IsTabPage(c.Type));
                if (page == null)
                {
                    page = CreatePageNode(parent, NextPageNumber(parent));
                    commands.Add(new GuiInsertNodeCommand("添加页 " + page.Name, parent, page, 0));
                }
                parent = page;
            }

            width = Math.Max(1, width);
            height = Math.Max(1, height);
            int px = x ?? 8;
            int py = y ?? 8;
            if (x == null || y == null)
            {
                if (anchor != null && !ReferenceEquals(anchor, parent) && !ReferenceEquals(anchor, Root))
                {
                    px = anchor.X + 8;
                    py = anchor.Y + anchor.Height + 8;
                }
                else
                {
                    // 页面/TabControl 的内容区按父容器尺寸居中（TabPage 尺寸是自动的，用 TabControl 的尺寸估算）。
                    int parentW = parent.Type == "TabPage" ? ParentOf(parent)?.Width ?? parent.Width : parent.Width;
                    int parentH = parent.Type == "TabPage" ? ParentOf(parent)?.Height ?? parent.Height : parent.Height;
                    px = Math.Max(0, (parentW - width) / 2);
                    py = Math.Max(0, (parentH - height) / 2);
                }
                // ★ 不按父容器尺寸钳制：控件允许超出容器边界（否则永远测不出 Panel.AutoScroll / 溢出裁剪）。
            }

            var node = GuiNodeData.Create(type, px, py, width, height);
            node.Name = MakeUniqueName(nameBase);
            configure?.Invoke(node);
            if (string.Equals(type, "TabControl", StringComparison.Ordinal))
            {
                // 新 TabControl 默认带一页，避免“空控件什么也放不进去”。
                var page = CreatePageNode(node, 1);
                node.Children.Add(page);
            }
            string action = string.Equals(type, GuiComposite.NodeType, StringComparison.Ordinal)
                ? "添加组合控件 " + type
                : "添加控件 " + type;
            commands.Add(new GuiInsertNodeCommand(action, parent, node, parent.Children?.Count ?? 0));
            Commands.Execute(commands.Count == 1
                ? commands[0]
                : new GuiCompositeCommand(action, commands));
            Select(node);
            string suffix = GuiComposite.IsTemplateInstance(node)
                ? "组合控件：" + (GuiComposite.GetTemplateName(node) ?? "（未设置）")
                : type;
            Notify(GuiChangeKind.Structure, true, $"已添加：{node.Name}（{suffix}）");
            return node;
        }

        /// <summary>
        /// 修改组合实例引用的组合控件（已应用 + 入撤销栈；Change=Structure 让撤销/重做也重建预览）。
        /// </summary>
        public bool SetCompositeTemplate(GuiNodeData? node, string? templateName)
        {
            if (node == null || !GuiComposite.IsTemplateInstance(node)) return false;
            string before = GuiComposite.GetTemplateName(node) ?? string.Empty;
            string after = GuiComposite.NormalizeTemplateName(templateName);
            if (string.Equals(before, after, StringComparison.OrdinalIgnoreCase)) return false;
            GuiComposite.SetTemplateName(node, after);
            Commands.Push(new GuiValueCommand<string>("修改组合控件", before, after,
                value => GuiComposite.SetTemplateName(node, value), GuiChangeKind.Structure));
            Notify(GuiChangeKind.Structure, true,
                after.Length == 0 ? "组合控件：未设置" : "组合控件：" + after);
            return true;
        }

        /// <summary>把实例宽高改成组合控件设计尺寸（一条布局撤销）。</summary>
        public bool FitCompositeToControl(GuiNodeData? node, int width, int height)
        {
            if (node == null || !GuiComposite.IsTemplateInstance(node)) return false;
            width = Math.Max(1, width);
            height = Math.Max(1, height);
            if (node.Width == width && node.Height == height) return false;
            var before = new GuiLayoutState(node);
            node.Width = width;
            node.Height = height;
            var after = new GuiLayoutState(node);
            Commands.Push(new GuiLayoutCommand("按组合控件设计尺寸",
                new List<(GuiLayoutState Before, GuiLayoutState After)> { (before, after) }));
            NotifyProperties($"实例尺寸：{width}×{height}（按组合控件）");
            return true;
        }

        /// <summary>
        /// 就地修改组合实例的覆盖表：<paramref name="mutate"/> 拿到的是**副本**，改完整体写回并入栈
        /// （一条命令 = 一次编辑）。空表归 null；无实际变化不入栈。
        /// </summary>
        public bool EditOverrides(GuiNodeData? node, Action<List<GuiNodeOverride>> mutate, string name,
            string? status = null)
        {
            if (node == null || mutate == null || !GuiComposite.IsTemplateInstance(node)) return false;
            List<GuiNodeOverride>? before = GuiOverrideCommand.Clone(node.Overrides);
            var list = GuiOverrideCommand.Clone(node.Overrides) ?? new List<GuiNodeOverride>();
            mutate(list);
            node.Overrides = list.Count == 0 ? null : list;
            return CommitOverrides(node, before, name, status);
        }

        /// <summary>把「编辑中已实时写入」的覆盖表补成一条撤销命令（文本输入失焦时调用）。</summary>
        public bool CommitOverrides(GuiNodeData? node, List<GuiNodeOverride>? before, string name,
            string? status = null)
        {
            if (node == null) return false;
            List<GuiNodeOverride>? after = GuiOverrideCommand.Clone(node.Overrides);
            if (SameOverrides(before, after)) return false;
            Commands.Push(new GuiOverrideCommand(name, node, before, after));
            Notify(GuiChangeKind.Structure, true, status ?? name);
            return true;
        }

        /// <summary>
        /// 编辑数据绑定表（照 <see cref="EditOverrides"/> 的模子）：先克隆 before → mutate → 提交一条命令。
        /// <para>绑定只影响「运行时写入」，不改变控件树结构 ⇒ <see cref="GuiChangeKind.Properties"/>。</para>
        /// </summary>
        public bool EditBindings(GuiNodeData? node, Action<List<GuiBinding>> mutate, string name,
            string? status = null)
        {
            if (node == null || mutate == null) return false;
            List<GuiBinding>? before = GuiBindingCommand.Clone(node.Bindings);
            List<GuiBinding> list = GuiBindingCommand.Clone(node.Bindings) ?? new List<GuiBinding>();
            mutate(list);
            node.Bindings = list.Count == 0 ? null : list;
            return CommitBindings(node, before, name, status);
        }

        /// <summary>把「编辑中已实时写入」的绑定表补成一条撤销命令。</summary>
        public bool CommitBindings(GuiNodeData? node, List<GuiBinding>? before, string name,
            string? status = null)
        {
            if (node == null) return false;
            List<GuiBinding>? after = GuiBindingCommand.Clone(node.Bindings);
            if (SameBindings(before, after)) return false;
            Commands.Push(new GuiBindingCommand(name, node, before, after));
            Notify(GuiChangeKind.Properties, true, status ?? name);
            return true;
        }

        /// <summary>两份绑定表是否等价（逐项比较 目标/路径/格式；空表与 null 等价）。</summary>
        public static bool SameBindings(List<GuiBinding>? a, List<GuiBinding>? b)
        {
            int countA = a?.Count ?? 0;
            int countB = b?.Count ?? 0;
            if (countA != countB) return false;
            for (int i = 0; i < countA; i++)
            {
                GuiBinding? left = a![i];
                GuiBinding? right = b![i];
                if (left == null || right == null)
                {
                    if (left != right) return false;
                    continue;
                }
                if (!left.SameAs(right)) return false;
            }
            return true;
        }

        /// <summary>编辑「双向数据源绑定」独立表（深拷贝入撤销栈，并标脏触发就地活预览同步）。</summary>
        public bool EditTwoWayBindings(GuiNodeData? node, Action<List<TwoWayDataBinding>> mutate, string name,
            string? status = null)
        {
            if (node == null || mutate == null) return false;
            List<TwoWayDataBinding>? before = GuiTwoWayBindingCommand.Clone(node.TwoWayBindings);
            List<TwoWayDataBinding> list = GuiTwoWayBindingCommand.Clone(node.TwoWayBindings) ?? new List<TwoWayDataBinding>();
            mutate(list);
            node.TwoWayBindings = list.Count == 0 ? null : list;
            List<TwoWayDataBinding>? after = GuiTwoWayBindingCommand.Clone(node.TwoWayBindings);
            if (SameTwoWayBindings(before, after)) return false;
            Commands.Push(new GuiTwoWayBindingCommand(name, node, before, after));
            Notify(GuiChangeKind.Properties, true, status ?? name);
            return true;
        }

        /// <summary>两份双向数据源绑定表是否等价。</summary>
        public static bool SameTwoWayBindings(List<TwoWayDataBinding>? a, List<TwoWayDataBinding>? b)
        {
            int countA = a?.Count ?? 0;
            int countB = b?.Count ?? 0;
            if (countA != countB) return false;
            for (int i = 0; i < countA; i++)
            {
                TwoWayDataBinding? left = a![i];
                TwoWayDataBinding? right = b![i];
                if (left == null || right == null)
                {
                    if (left != right) return false;
                    continue;
                }
                if (!left.SameAs(right)) return false;
            }
            return true;
        }

        /// <summary>两份覆盖表是否等价（内容指纹 + 条数，避免逐字段手写比较）。</summary>
        public static bool SameOverrides(List<GuiNodeOverride>? a, List<GuiNodeOverride>? b)
            => (a?.Count ?? 0) == (b?.Count ?? 0)
               && GuiComposite.OverridesSignature(new GuiNodeData { Overrides = a })
                  == GuiComposite.OverridesSignature(new GuiNodeData { Overrides = b });

        /// <summary>在选中（或指定）的 TabControl 里新增一页。</summary>
        public GuiNodeData? AddTabPage(GuiNodeData? tabControl = null)
        {
            if (Root == null) return null;
            tabControl ??= string.Equals(Primary?.Type, "TabControl", StringComparison.Ordinal)
                ? Primary
                : string.Equals(ParentOf(Primary)?.Type, "TabControl", StringComparison.Ordinal)
                    ? ParentOf(Primary)
                    : null;
            if (tabControl == null)
            {
                Status = "先选中 TabControl 或它的页，再添加页。";
                return null;
            }
            var page = CreatePageNode(tabControl, NextPageNumber(tabControl));
            Commands.Execute(new GuiInsertNodeCommand("添加页 " + page.Name, tabControl, page,
                tabControl.Children?.Count ?? 0));
            Select(page);
            Notify(GuiChangeKind.Structure, true, "已添加页：" + page.Name);
            return page;
        }

        private static GuiNodeData CreatePageNode(GuiNodeData tabControl, int number)
        {
            string name = "Page" + Math.Max(1, number);
            return new GuiNodeData
            {
                Type = "TabPage",
                Name = name,
                Text = name,
                Width = Math.Max(1, tabControl.Width),
                Height = Math.Max(1, tabControl.Height - 36),
            };
        }

        private static int NextPageNumber(GuiNodeData tabControl)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int count = 0;
            foreach (GuiNodeData child in tabControl.Children ?? new List<GuiNodeData>())
            {
                if (!GuiControlFactory.IsTabPage(child.Type)) continue;
                count++;
                if (!string.IsNullOrEmpty(child.Name)) used.Add(child.Name);
            }
            for (int i = count + 1; i < count + 1000; i++)
            {
                if (!used.Contains("Page" + i)) return i;
            }
            return count + 1;
        }

        /// <summary>生成树内唯一控件名（Button、Button2、Button3…）。</summary>
        public string MakeUniqueName(string type)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Root != null)
            {
                foreach (GuiLayoutEntry entry in GuiTreeLayout.Flatten(Root))
                {
                    if (!string.IsNullOrEmpty(entry.Node.Name)) names.Add(entry.Node.Name);
                }
            }
            if (!names.Contains(type)) return type;
            for (int i = 2; i < 10000; i++)
            {
                string candidate = type + i;
                if (!names.Contains(candidate)) return candidate;
            }
            return type + "_" + Guid.NewGuid().ToString("N")[..4];
        }

        /// <summary>删除选中控件（根不可删；TabControl 至少保留一页；多选一次命令）。</summary>
        public bool DeleteSelected()
        {
            if (Root == null || Selection.Count == 0) return false;
            var commands = new List<IGuiCommand>();
            var parents = new List<GuiNodeData>();
            bool keptLastPage = false;
            foreach (GuiNodeData node in Selection.ToList())
            {
                if (IsRoot(node)) continue;
                GuiNodeData? parent = ParentOf(node);
                if (parent == null) continue;
                if (GuiControlFactory.IsTabPage(node.Type)
                    && (parent.Children?.Count(c => GuiControlFactory.IsTabPage(c.Type)) ?? 0) <= 1)
                {
                    keptLastPage = true;
                    continue;
                }
                int index = parent.Children.IndexOf(node);
                if (index < 0) continue;
                commands.Add(new GuiRemoveNodeCommand("删除控件 " + node.Name, parent, node, index));
                parents.Add(parent);
            }
            if (commands.Count == 0)
            {
                Status = keptLastPage
                    ? "TabControl 至少要保留一页。"
                    : "根控件不能删除（可删除其子控件）。";
                return false;
            }
            var composite = new GuiCompositeCommand("删除控件", commands);
            Commands.Execute(composite);
            Selection.Clear();
            if (parents.Count > 0) Selection.Add(parents[0]);
            Notify(GuiChangeKind.Structure, true, $"已删除 {commands.Count} 个控件");
            return true;
        }

        /// <summary>同级重排（delta = -1 上移/更靠后绘制；+1 下移/更靠前）。</summary>
        public bool MoveSelected(int delta)
        {
            GuiNodeData? node = Primary;
            if (node == null || Root == null) return false;
            GuiNodeData? parent = ParentOf(node);
            if (parent?.Children == null) return false;
            int index = parent.Children.IndexOf(node);
            int target = index + delta;
            if (index < 0 || target < 0 || target >= parent.Children.Count) return false;
            Commands.Execute(new GuiReorderNodeCommand(delta < 0 ? "控件上移" : "控件下移",
                parent, node, index, target));
            Notify(GuiChangeKind.Structure, true, delta < 0 ? "已上移（更靠后绘制）" : "已下移（更靠前绘制）");
            return true;
        }

        /// <summary>把选中控件移到同级最前/最后（alpha = +1 置顶、-1 置底）。</summary>
        public bool MoveSelectedToEnd(int alpha)
        {
            GuiNodeData? node = Primary;
            if (node == null || Root == null) return false;
            GuiNodeData? parent = ParentOf(node);
            if (parent?.Children == null) return false;
            int index = parent.Children.IndexOf(node);
            int target = alpha > 0 ? parent.Children.Count - 1 : 0;
            if (index < 0 || target == index) return false;
            Commands.Execute(new GuiReorderNodeCommand(alpha > 0 ? "控件置顶" : "控件置底",
                parent, node, index, target));
            Notify(GuiChangeKind.Structure, true, alpha > 0 ? "已置顶" : "已置底");
            return true;
        }

        /// <summary>复制选中控件（含子树）到内部剪贴板。</summary>
        public bool CopySelection()
        {
            var nodes = Selection.Where(n => !IsRoot(n)).ToList();
            if (nodes.Count == 0)
            {
                Status = "没有可复制的控件（根控件请用子控件）。";
                return false;
            }
            _clipboardJson = GuiTreeSerializer.NodesToJson(nodes.Select(n => n.Clone()));
            _clipboardCount = nodes.Count;
            Status = $"已复制 {nodes.Count} 个控件";
            return true;
        }

        /// <summary>剪切：复制到内部剪贴板 + 删除（删除一条撤销；复制不入栈）。</summary>
        public bool CutSelection()
        {
            if (!CopySelection()) return false;
            return DeleteSelected();
        }

        /// <summary>粘贴内部剪贴板内容（粘到主选中容器内；否则同级）。</summary>
        public bool Paste()        {
            if (Root == null || string.IsNullOrEmpty(_clipboardJson)) return false;
            List<GuiNodeData> clones = GuiTreeSerializer.NodesFromJson(_clipboardJson);
            if (clones.Count == 0) return false;
            GuiNodeData? anchor = Primary;
            GuiNodeData parent = anchor != null && GuiControlFactory.IsContainer(anchor.Type)
                ? anchor
                : ParentOf(anchor) ?? Root;
            parent.Children ??= new List<GuiNodeData>();
            var commands = new List<IGuiCommand>();
            var pasted = new List<GuiNodeData>();
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Root != null)
            {
                foreach (GuiLayoutEntry entry in GuiTreeLayout.Flatten(Root))
                {
                    if (!string.IsNullOrEmpty(entry.Node.Name)) usedNames.Add(entry.Node.Name);
                }
            }
            foreach (GuiNodeData clone in clones)
            {
                clone.X += 8;
                clone.Y += 8;
                RenameRecursive(clone, usedNames);
                commands.Add(new GuiInsertNodeCommand("粘贴控件 " + clone.Name, parent, clone, parent.Children.Count));
                pasted.Add(clone);
            }
            Commands.Execute(new GuiCompositeCommand("粘贴控件", commands));
            Selection.Clear();
            Selection.AddRange(pasted);
            Notify(GuiChangeKind.Structure, true, $"已粘贴 {pasted.Count} 个控件");
            return true;
        }

        private static void RenameRecursive(GuiNodeData node, HashSet<string> usedNames)
        {
            node.Name = UniqueName(node.Type, node.Name, usedNames);
            if (node.Children == null) return;
            foreach (GuiNodeData child in node.Children) RenameRecursive(child, usedNames);
        }

        private static string UniqueName(string type, string? preferred, HashSet<string> usedNames)
        {
            string baseName = string.IsNullOrWhiteSpace(preferred) ? type : preferred!;
            if (usedNames.Add(baseName)) return baseName;
            for (int i = 2; i < 10000; i++)
            {
                string candidate = baseName + i;
                if (usedNames.Add(candidate)) return candidate;
            }
            string fallback = baseName + "_" + Guid.NewGuid().ToString("N")[..4];
            usedNames.Add(fallback);
            return fallback;
        }

        /// <summary>撤销一步（按命令类别刷新活预览）。</summary>
        public void Undo()
        {
            if (Commands.NextUndo is not IGuiCommand cmd) return;
            Commands.Undo();
            PruneSelection();
            Notify(cmd.Change, true, "已撤销：" + cmd.Name);
        }

        /// <summary>重做一步。</summary>
        public void Redo()
        {
            if (Commands.NextRedo is not IGuiCommand cmd) return;
            Commands.Redo();
            PruneSelection();
            Notify(cmd.Change, true, "已重做：" + cmd.Name);
        }

        /// <summary>
        /// 多选对齐：按选中集自己的外接框对齐（≥2 个控件），一条撤销命令。
        /// </summary>
        public bool AlignSelection(GuiTreeLayout.GuiAlignKind kind)
        {
            if (Root == null || Selection.Count < 2) return false;
            var abs = Selection.Select(AbsoluteRectOf).ToList();
            var changes = ApplyAbsoluteRects(GuiTreeLayout.AlignRects(abs, kind));
            if (changes.Count == 0) return false;
            Commands.Push(new GuiLayoutCommand("对齐控件", changes));
            NotifyProperties("对齐：" + KindLabel(kind));
            return true;
        }

        /// <summary>多选等间距分布（≥3 个控件），一条撤销命令。</summary>
        public bool DistributeSelection(bool horizontal)
        {
            if (Root == null || Selection.Count < 3) return false;
            var abs = Selection.Select(AbsoluteRectOf).ToList();
            var changes = ApplyAbsoluteRects(GuiTreeLayout.DistributeRects(abs, horizontal));
            if (changes.Count == 0) return false;
            Commands.Push(new GuiLayoutCommand(horizontal ? "水平等间距" : "垂直等间距", changes));
            NotifyProperties(horizontal ? "水平等间距分布" : "垂直等间距分布");
            return true;
        }

        /// <summary>把一组绝对矩形写回对应控件，返回实际发生变化的布局项。</summary>
        private List<(GuiLayoutState Before, GuiLayoutState After)> ApplyAbsoluteRects(
            IReadOnlyList<Rectangle> absoluteRects)
        {
            var changes = new List<(GuiLayoutState, GuiLayoutState)>();
            int count = Math.Min(Selection.Count, absoluteRects.Count);
            for (int i = 0; i < count; i++)
            {
                GuiNodeData node = Selection[i];
                var before = new GuiLayoutState(node);
                Rectangle local = AbsoluteToLocal(node, absoluteRects[i]);
                node.X = local.X;
                node.Y = local.Y;
                node.Width = Math.Max(1, local.Width);
                node.Height = Math.Max(1, local.Height);
                var after = new GuiLayoutState(node);
                if (after.X == before.X && after.Y == before.Y
                    && after.Width == before.Width && after.Height == before.Height)
                    continue;
                changes.Add((before, after));
            }
            return changes;
        }

        private Rectangle AbsoluteToLocal(GuiNodeData node, Rectangle absolute)
        {
            GuiNodeData? parent = ParentOf(node);
            Rectangle origin = parent == null ? new Rectangle(0, 0, 0, 0) : AbsoluteRectOf(parent);
            return GuiTreeLayout.ToLocal(absolute, origin);
        }

        private static string KindLabel(GuiTreeLayout.GuiAlignKind kind) => kind switch
        {
            GuiTreeLayout.GuiAlignKind.Left => "左",
            GuiTreeLayout.GuiAlignKind.CenterX => "水平居中",
            GuiTreeLayout.GuiAlignKind.Right => "右",
            GuiTreeLayout.GuiAlignKind.Top => "上",
            GuiTreeLayout.GuiAlignKind.CenterY => "垂直居中",
            _ => "下",
        };

        /// <summary>把一次属性编辑入栈（值已先行改好）。</summary>
        public void PushCommand(IEditorCommand command)
        {
            Commands.Push(command);
            NotifyProperties();
        }
    }
}
