using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;
using StoneEngine.GUI.Controls;
using StoneEngine.Rendering.Text;

namespace StoneEngine.GUI
{
    /// <summary>
    /// GUI 控件树资产类型：<c>.gui</c> 屏幕界面 vs <c>.comc</c> 组合控件。
    /// <para>两者共用 <see cref="GuiNodeData"/> 控件树，但根面板语义不同：
    /// 屏幕根固定透明/穿透/铺满设计画布；组合控件根是用户控件表面，允许背景色/输入穿透，
    /// 尺寸 = 设计尺寸，可被实例 Stretch。</para>
    /// </summary>
    public enum GuiAssetKind
    {
        /// <summary>普通界面资产（.gui）。</summary>
        Screen,
        /// <summary>组合控件资产（.comc）。</summary>
        CompositeControl,
    }

    /// <summary>
    /// GUI 控件树资产（<c>.gui</c> / <c>.comc</c>）的根模型。
    /// <para>
    /// 与场景资产分开 schema：这里是“界面树”，只描述控件类型、常用属性与父子关系；
    /// 不包含脚本绑定、主题对象或运行时 Desktop 引用。
    /// </para>
    /// </summary>
    public sealed class GuiTreeAsset
    {
        /// <summary>
        /// 当前格式版本。
        /// <para>v1 = 公共属性；v2 = 类型专属属性表；v3 = 设计分辨率适配 + 锚点；
        /// v4 = 主题/字体资产 + 控件事件绑定；v5 = <c>.comc</c> 组合控件资产 + Composite 实例节点；
        /// v6 = 组合实例缩放策略（<c>properties.scalePolicy</c>）+ 实例覆盖（<c>overrides</c>）+
        /// 外观自持（<c>properties.appearance</c>）。</para>
        /// </summary>
        public const int CurrentVersion = 6;

        /// <summary>可读取的最低版本。</summary>
        public const int MinimumVersion = 1;

        /// <summary>格式版本。</summary>
        public int Version { get; set; } = CurrentVersion;

        /// <summary>界面名（仅编辑器/诊断用）。</summary>
        public string Name { get; set; } = "GUI";

        /// <summary>设计宽度（<see cref="ScaleMode"/> 非 None 时参与运行时缩放）。</summary>
        public int DesignWidth { get; set; } = 1280;

        /// <summary>设计高度。</summary>
        public int DesignHeight { get; set; } = 720;

        /// <summary>
        /// 设计分辨率适配模式：空/null = <c>None</c>（1:1 像素，旧行为）；
        /// <c>Fit</c> = 等比缩放居中；<c>Stretch</c> = 拉伸铺满。
        /// </summary>
        public string? ScaleMode { get; set; }

        /// <summary>界面主题（<see cref="GuiThemes.Builtins"/> 的名称）；空 = 跟随全局。</summary>
        public string? Theme { get; set; }

        /// <summary>整棵界面的默认字体资产名（Content 下 .ttf/.otf）；空 = 引擎内置字体。</summary>
        public string? Font { get; set; }

        /// <summary>默认字号（像素；&lt;=0 = 16）。仅在 <see cref="Font"/> 生效时作为基础字号。</summary>
        public float FontSize { get; set; }

        /// <summary>根控件。</summary>
        public GuiNodeData? Root { get; set; }

        /// <summary>深拷贝。</summary>
        public GuiTreeAsset Clone() => new()
        {
            Version = Version,
            Name = Name,
            DesignWidth = DesignWidth,
            DesignHeight = DesignHeight,
            ScaleMode = ScaleMode,
            Theme = Theme,
            Font = Font,
            FontSize = FontSize,
            Root = Root?.Clone(),
        };
    }

    /// <summary>控件树节点：类型名 + 常用布局/文本属性 + 子控件。</summary>
    public sealed class GuiNodeData
    {
        /// <summary>控件类型（<see cref="GuiControlFactory.SupportedTypes"/>）。</summary>
        public string Type { get; set; } = "Panel";

        /// <summary>控件名（运行时 FindControl 用）。</summary>
        public string Name { get; set; } = "Control";

        /// <summary>左上角 X（设计像素）。</summary>
        public int X { get; set; }

        /// <summary>左上角 Y。</summary>
        public int Y { get; set; }

        /// <summary>宽。</summary>
        public int Width { get; set; } = 160;

        /// <summary>高。</summary>
        public int Height { get; set; } = 40;

        /// <summary>文本（实现 ITextControl 的控件；GroupBox 标题也用它）。</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>
        /// 悬停提示文本（由树中的 <c>ToolTip</c> 控件弹出；空 = 无提示）。
        /// 只存字符串，运行时写入 <see cref="Control.ToolTipText"/>。
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(
            Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public string ToolTip { get; set; } = string.Empty;

        /// <summary>是否可见。</summary>
        public bool Visible { get; set; } = true;

        /// <summary>是否启用。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>字号；0 = 使用桌面/父容器默认字体。</summary>
        public float FontSize { get; set; }

        /// <summary>是否输入穿透（容器不接收自己的鼠标命中，但子控件仍可命中）；null = 根 Panel 默认穿透。</summary>
        public bool? InputTransparent { get; set; }

        /// <summary>背景色，格式 <c>#RRGGBB</c> / <c>#RRGGBBAA</c>；空 = 控件默认，根 Panel 默认透明。</summary>
        public string BackgroundColor { get; set; } = string.Empty;

        /// <summary>
        /// 锚点（<see cref="AnchorStyles"/> 文本，如 <c>TopLeft</c>/<c>Right</c>/<c>All</c>/<c>Center</c>）。
        /// 空/null = 控件默认（左上，位置固定）。容器尺寸变化时按锚定规则调整位置/尺寸。
        /// </summary>
        public string? Anchor { get; set; }

        /// <summary>控件专属字体资产名（覆盖资产级默认字体）；空/null = 继承。</summary>
        public string? Font { get; set; }

        /// <summary>
        /// 控件事件绑定：事件键（<see cref="GuiEventKeys"/>）→ <c>[EventCallback]</c> 方法名。
        /// 只存方法名；运行时事件发生点重新解析（脚本热重载友好）。
        /// </summary>
        public Dictionary<string, string>? Events { get; set; }

        /// <summary>子控件（仅 Panel/GroupBox 容器有效）。</summary>
        public List<GuiNodeData> Children { get; set; } = new();

        /// <summary>
        /// 组合实例的 per-instance 覆盖补丁（<c>overrides[]</c>）；仅 <c>Composite</c> 节点有意义，其它类型忽略。
        /// <para>★ 只描述差异，不复制模板：模板更新对未覆盖项自动生效。
        /// 应用时机 = 克隆之后、烘焙之前（<see cref="GuiComposite.ApplyOverrides"/>）。</para>
        /// </summary>
        public List<GuiNodeOverride>? Overrides { get; set; }

        /// <summary>
        /// 数据绑定（单向：场景组件 <c>[SceneProperty]</c> → 控件）。空 = 无绑定。
        /// <para>只存「目标键 + 源路径 + 格式」，**值不落盘**；运行时每帧解析（见 <see cref="GuiBindings"/>）。</para>
        /// </summary>
        public List<GuiBinding>? Bindings { get; set; }

        /// <summary>
        /// 双向数据源绑定（独立新功能：脚本 [ScriptField] / 组件 [SceneProperty] / 命名代码对象 ↔ 控件）。
        /// 与上方 <see cref="Bindings"/>（旧单向数据绑定）互不影响；空 = 无绑定。
        /// </summary>
        public List<TwoWayDataBinding>? TwoWayBindings { get; set; }

        /// <summary>
        /// 类型专属属性（键 = <see cref="GuiPropertyDef.Key"/>，值 = 不变文化字符串）。
        /// 空/缺键 = 用控件或主题默认值（不要把默认值写进资产）。
        /// v1 旧档没有这个字段，读入后为 null；为 null/空时序列化器不写该键。
        /// </summary>
        public Dictionary<string, string>? Properties { get; set; }

        /// <summary>深拷贝。</summary>
        public GuiNodeData Clone()
        {
            var copy = new GuiNodeData
            {
                Type = Type,
                Name = Name,
                X = X,
                Y = Y,
                Width = Width,
                Height = Height,
                Text = Text,
                ToolTip = ToolTip,
                Visible = Visible,
                Enabled = Enabled,
                FontSize = FontSize,
                InputTransparent = InputTransparent,
                BackgroundColor = BackgroundColor,
                Anchor = Anchor,
                Font = Font,
                Events = Events == null
                    ? null
                    : new Dictionary<string, string>(Events, StringComparer.Ordinal),
                Properties = Properties == null
                    ? null
                    : new Dictionary<string, string>(Properties, StringComparer.OrdinalIgnoreCase),
            };
            // 绑定同样逐项深拷贝（浅拷会让撤销命令与活树共享同一个 GuiBinding 对象）。
            if (Bindings != null)
            {
                copy.Bindings = new List<GuiBinding>(Bindings.Count);
                foreach (GuiBinding binding in Bindings) copy.Bindings.Add(binding.Clone());
            }
            if (TwoWayBindings != null)
            {
                copy.TwoWayBindings = new List<TwoWayDataBinding>(TwoWayBindings.Count);
                foreach (TwoWayDataBinding tw in TwoWayBindings) copy.TwoWayBindings.Add(tw.Clone());
            }
            // 覆盖补丁也要深拷贝：克隆树被就地烘焙/打补丁，共享字典会污染模板与其它实例。
            if (Overrides != null)
            {
                copy.Overrides = new List<GuiNodeOverride>(Overrides.Count);
                foreach (GuiNodeOverride patch in Overrides) copy.Overrides.Add(patch.Clone());
            }
            foreach (var child in Children ?? new List<GuiNodeData>()) copy.Children.Add(child.Clone());
            return copy;
        }

        /// <summary>创建默认节点。</summary>
        public static GuiNodeData Create(string type, int x = 0, int y = 0, int width = 160, int height = 40)
            => new()
            {
                Type = type,
                Name = type,
                X = x,
                Y = y,
                Width = width,
                Height = height,
                Text = type is "Button" or "Label" or "CheckBox" or "GroupBox" ? type : string.Empty,
            };
    }

    /// <summary><c>.gui</c> / <c>.comc</c> 序列化与控件树构建。</summary>
    public static class GuiTreeSerializer
    {
        /// <summary>GUI 控件树文件扩展名（内容仍是 JSON，但独立于普通 .json）。</summary>
        public const string FileExtension = ".gui";

        /// <summary>组合控件资产扩展名（内容 JSON，根面板可作为用户控件表面）。</summary>
        public const string CompositeFileExtension = ".comc";

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        /// <summary>按文件扩展名推断资产类型（.comc = 组合控件，其余 = 屏幕界面）。</summary>
        public static GuiAssetKind InferKind(string? path)
            => !string.IsNullOrWhiteSpace(path)
               && path!.EndsWith(CompositeFileExtension, StringComparison.OrdinalIgnoreCase)
                ? GuiAssetKind.CompositeControl
                : GuiAssetKind.Screen;

        /// <summary>序列化为 JSON 文本（保存时根面板按资产类型归一，旧档自动迁移）。</summary>
        public static string ToJson(GuiTreeAsset asset, GuiAssetKind kind = GuiAssetKind.Screen)
        {
            if (asset == null) throw new ArgumentNullException(nameof(asset));
            asset.Version = GuiTreeAsset.CurrentVersion;
            // 屏幕界面只有一种适配模式（= GuiDesignTransform.RuntimeMode）；组合控件尺寸由实例/编辑器决定，不写无意义的 scaleMode。
            // ★ 模式为 None（1:1）时 FormatMode 返回空串 ⇒ 归一成 null，不往资产里写空字段。
            asset.ScaleMode = kind == GuiAssetKind.Screen
                ? NullIfEmpty(GuiDesignTransform.FormatMode(GuiDesignTransform.RuntimeMode)) : null;
            Normalize(asset.Root);
            NormalizeRoot(asset, kind);
            return JsonSerializer.Serialize(asset, Options);
        }

        /// <summary>空串 → null（序列化时省略无意义字段）。</summary>
        private static string? NullIfEmpty(string? text)
            => string.IsNullOrEmpty(text) ? null : text;

        /// <summary>从 JSON 文本解析；失败返回 null 并写警告。</summary>
        public static GuiTreeAsset? FromJson(string json, List<string>? warnings = null,
            GuiAssetKind kind = GuiAssetKind.Screen)
        {
            warnings ??= new List<string>();
            if (string.IsNullOrWhiteSpace(json))
            {
                warnings.Add("[GUI] 资产内容为空。");
                return null;
            }
            // 兼容带 UTF-8 BOM 的文本（手工编辑/旧工具保存）。
            json = json.TrimStart('\uFEFF');
            try
            {
                GuiTreeAsset? asset = JsonSerializer.Deserialize<GuiTreeAsset>(json, Options);
                if (asset == null)
                {
                    warnings.Add("[GUI] 资产解析为 null。");
                    return null;
                }
                if (asset.Version > GuiTreeAsset.CurrentVersion)
                {
                    warnings.Add($"[GUI] 版本 {asset.Version} 高于当前 {GuiTreeAsset.CurrentVersion}。");
                    return null;
                }
                if (asset.Version < GuiTreeAsset.MinimumVersion) asset.Version = GuiTreeAsset.MinimumVersion;
                asset.Root ??= GuiNodeData.Create("Panel", 0, 0, asset.DesignWidth, asset.DesignHeight);
                if (asset.DesignWidth < 1) asset.DesignWidth = kind == GuiAssetKind.CompositeControl ? 320 : 1280;
                if (asset.DesignHeight < 1) asset.DesignHeight = kind == GuiAssetKind.CompositeControl ? 200 : 720;
                if (string.IsNullOrWhiteSpace(asset.Name))
                    asset.Name = kind == GuiAssetKind.CompositeControl ? "CompositeControl" : "GUI";
                if (kind == GuiAssetKind.CompositeControl
                    && !GuiControlFactory.CanBeCompositeRoot(asset.Root.Type))
                {
                    // 允许 Panel / GroupBox / TabControl / GameForm / Composite；其它类型没有「承载子控件」语义，
                    // 静默当 Panel 会让"存得进、展开不了"，所以明确告警并回退。
                    warnings.Add($"[COMC] 组合控件根容器只能是 Panel/GroupBox/TabControl/GameForm/Composite" +
                                 $"（{asset.Root.Type} → Panel）。");
                    asset.Root.Type = "Panel";
                }
                // ★ 屏幕界面只有一种适配模式（GuiDesignTransform.RuntimeMode）；组合控件不写 scaleMode。
                if (kind == GuiAssetKind.Screen)
                {
                    string? rawScaleMode = asset.ScaleMode;
                    string canonical = GuiDesignTransform.FormatMode(GuiDesignTransform.RuntimeMode);
                    // ★ None（1:1）= 不写 scaleMode：字段归一为 null，避免资产里出现 "scaleMode": ""。
                    asset.ScaleMode = NullIfEmpty(canonical);
                    if (!string.IsNullOrWhiteSpace(rawScaleMode)
                        && !rawScaleMode.Equals(canonical, StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add($"[GUI] scaleMode「{rawScaleMode}」已统一迁移为" +
                                     $"「{(canonical.Length == 0 ? "None（1:1）" : canonical)}」（唯一模式）。");
                    }
                }
                else
                {
                    asset.ScaleMode = null;
                }
                asset.Theme = string.IsNullOrWhiteSpace(asset.Theme) ? null : asset.Theme!.Trim();
                if (asset.Theme != null && GuiThemes.ThemeTextProvider == null && !GuiThemes.IsKnown(asset.Theme))
                    warnings.Add($"[GUI] 主题「{asset.Theme}」既不是内置主题也不是可解析的主题资产。");
                asset.Font = string.IsNullOrWhiteSpace(asset.Font) ? null : asset.Font!.Trim();
                if (asset.FontSize < 0f) asset.FontSize = 0f;
                if (asset.FontSize > 400f) asset.FontSize = 400f;
                Normalize(asset.Root);
                NormalizeRoot(asset, kind);
                return asset;
            }
            catch (Exception ex)
            {
                warnings.Add($"[GUI] 解析失败：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 根面板归一：位置 = 设计原点、大小 = 设计尺寸、左上锚定、始终可见/启用。
        /// <para>★ 屏幕界面（.gui）额外强制输入穿透 + 透明背景 + 无边框；
        /// 组合控件（.comc）根面板是用户控件表面，**保留用户设置的背景色与输入穿透**，
        /// 默认背景仍由 Panel/主题决定（空值 = 主题表面色）。</para>
        /// </summary>
        private static void NormalizeRoot(GuiTreeAsset asset, GuiAssetKind kind)
        {
            GuiNodeData? root = asset.Root;
            if (root == null) return;
            root.X = 0;
            root.Y = 0;
            root.Width = Math.Max(1, asset.DesignWidth);
            root.Height = Math.Max(1, asset.DesignHeight);
            root.Anchor = null;
            root.Visible = true;
            root.Enabled = true;
            if (kind == GuiAssetKind.Screen)
            {
                root.InputTransparent = true;
                root.BackgroundColor = string.Empty;
                return;
            }
            // 组合控件根：只保留显式背景；空字符串仍表示“用主题默认”。
            if (root.BackgroundColor == null) root.BackgroundColor = string.Empty;
        }

        private static void Normalize(GuiNodeData node)
        {
            node.Children ??= new List<GuiNodeData>();
            if (string.IsNullOrWhiteSpace(node.Type)) node.Type = "Panel";
            if (string.IsNullOrWhiteSpace(node.Name)) node.Name = node.Type;
            if (node.Width < 1) node.Width = 1;
            if (node.Height < 1) node.Height = 1;
            if (node.BackgroundColor == null) node.BackgroundColor = string.Empty;
            if (node.Text == null) node.Text = string.Empty;
            if (node.Anchor != null)
            {
                node.Anchor = node.Anchor.Trim();
                if (node.Anchor.Length == 0) node.Anchor = null;
            }
            if (node.Font != null)
            {
                node.Font = node.Font.Trim();
                if (node.Font.Length == 0) node.Font = null;
            }
            if (node.Events != null)
            {
                var cleanedEvents = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, string> pair in node.Events)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value)) continue;
                    cleanedEvents[pair.Key.Trim()] = pair.Value.Trim();
                }
                node.Events = cleanedEvents.Count == 0 ? null : cleanedEvents;
            }
            if (node.Properties != null)
            {
                // 丢掉空值（空 = 用默认，不应该占资产空间）；键名保持 schema 原样。
                var cleaned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in node.Properties)
                {
                    if (string.IsNullOrEmpty(pair.Key) || string.IsNullOrEmpty(pair.Value)) continue;
                    cleaned[pair.Key] = pair.Value;
                }
                node.Properties = cleaned.Count == 0 ? null : cleaned;
            }
            // 组合实例：组合控件资产名统一成 canonical（去 .comc、反斜杠、空白）。
            if (GuiComposite.IsTemplateInstance(node))
            {
                string? template = GuiComposite.GetTemplateName(node);
                if (!string.IsNullOrEmpty(template)) GuiComposite.SetTemplateName(node, template);
            }
            // 覆盖补丁：目标路径归一 + 丢弃空壳（保留同一 target 的多条，按顺序叠加）。
            if (node.Overrides != null)
            {
                var patches = new List<GuiNodeOverride>();
                foreach (GuiNodeOverride patch in node.Overrides)
                {
                    if (patch == null) continue;
                    string target = GuiComposite.NormalizeOverridePath(patch.Target);
                    if (target.Length == 0) continue;
                    patch.Target = target;
                    // Removed=false 与「没写」等价（bool? 的 default 是 null，WhenWritingDefault 不会抑制 false）。
                    if (patch.Removed == false) patch.Removed = null;
                    if (patch.IsEmpty) continue;
                    patches.Add(patch);
                }
                node.Overrides = patches.Count == 0 ? null : patches;
            }
            // 数据绑定：目标去空白、路径归一（解析失败保留原串，交给运行时报失效）、格式空转 null、
            // 同一目标只保留第一条（写入顺序不确定 ⇒ 结果不可测，直接拒绝一对多）。
            if (node.Bindings != null)
            {
                var bindings = new List<GuiBinding>();
                var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (GuiBinding binding in node.Bindings)
                {
                    if (binding == null) continue;
                    binding.Target = (binding.Target ?? string.Empty).Trim();
                    if (binding.Target.Length == 0) continue;
                    if (!targets.Add(binding.Target)) continue;
                    binding.Path = GuiBindingPath.Normalize(binding.Path);
                    if (binding.Path.Length == 0) continue;
                    binding.Format = string.IsNullOrWhiteSpace(binding.Format) ? null : binding.Format!.Trim();
                    bindings.Add(binding);
                }
                node.Bindings = bindings.Count == 0 ? null : bindings;
            }
            // 双向数据源绑定（独立字段）：同目标只保留第一条；空列表转 null，不升资产版本。
            if (node.TwoWayBindings != null)
            {
                var twList = new List<TwoWayDataBinding>();
                var twTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (TwoWayDataBinding tw in node.TwoWayBindings)
                {
                    if (tw == null) continue;
                    tw.Target = (tw.Target ?? string.Empty).Trim();
                    if (tw.Target.Length == 0 || !twTargets.Add(tw.Target)) continue;
                    tw.SourceKey = (tw.SourceKey ?? string.Empty).Trim();
                    tw.Member = (tw.Member ?? string.Empty).Trim();
                    tw.NodePath = TwoWayNodePath.TryParse(tw.NodePath, out TwoWayNodePath? np, out _) && np != null
                        ? np.ToText()
                        : (tw.NodePath ?? string.Empty).Trim();
                    tw.Format = string.IsNullOrWhiteSpace(tw.Format) ? null : tw.Format.Trim();
                    twList.Add(tw);
                }
                node.TwoWayBindings = twList.Count == 0 ? null : twList;
            }
            foreach (var child in node.Children) Normalize(child);
        }

        /// <summary>从文件读取；.comc 按组合控件根语义解析。</summary>
        public static GuiTreeAsset? LoadFromFile(string path, List<string>? warnings = null)
        {
            try
            {
                if (!File.Exists(path))
                {
                    (warnings ??= new List<string>()).Add($"[GUI] 文件不存在：{path}");
                    return null;
                }
                return FromJson(File.ReadAllText(path), warnings, InferKind(path));
            }
            catch (Exception ex)
            {
                (warnings ??= new List<string>()).Add($"[GUI] 读取失败：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>保存到文件（UTF-8 无 BOM；扩展名决定根语义）。</summary>
        public static void SaveToFile(GuiTreeAsset asset, string path)
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, ToJson(asset, InferKind(path)), new System.Text.UTF8Encoding(false));
        }

        /// <summary>单个控件节点 → JSON（编辑器复制/粘贴用；与资产同一套命名策略）。</summary>
        public static string NodeToJson(GuiNodeData node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            return JsonSerializer.Serialize(node, Options);
        }

        /// <summary>JSON → 单个控件节点（失败返回 null）。</summary>
        public static GuiNodeData? NodeFromJson(string json, List<string>? warnings = null)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                GuiNodeData? node = JsonSerializer.Deserialize<GuiNodeData>(json, Options);
                if (node != null) Normalize(node);
                return node;
            }
            catch (Exception ex)
            {
                (warnings ??= new List<string>()).Add($"[GUI] 复制内容解析失败：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>多个控件节点 → JSON（多选复制）。</summary>
        public static string NodesToJson(IEnumerable<GuiNodeData> nodes)
            => JsonSerializer.Serialize(new List<GuiNodeData>(nodes), Options);

        /// <summary>JSON → 多个控件节点（失败返回空表）。</summary>
        public static List<GuiNodeData> NodesFromJson(string json, List<string>? warnings = null)
        {
            var result = new List<GuiNodeData>();
            if (string.IsNullOrWhiteSpace(json)) return result;
            try
            {
                List<GuiNodeData>? nodes = JsonSerializer.Deserialize<List<GuiNodeData>>(json, Options);
                if (nodes == null) return result;
                foreach (GuiNodeData node in nodes)
                {
                    Normalize(node);
                    result.Add(node);
                }
            }
            catch (Exception ex)
            {
                (warnings ??= new List<string>()).Add($"[GUI] 复制内容解析失败：{ex.GetType().Name}: {ex.Message}");
            }
            return result;
        }
    }

    /// <summary>控件树构建：白名单类型 + 常用属性 + 容器递归。</summary>
    public static class GuiTreeBuilder
    {
        /// <summary>把 JSON 资产构建进 Desktop；返回根控件（失败 null）。</summary>
        public static Control? Build(Desktop desktop, string json, List<string>? warnings = null)
            => Build(desktop, json, warnings, null, null);

        /// <summary>
        /// 把 JSON 资产构建进 Desktop（可带纹理解析器与“数据节点 → 控件”映射表）。
        /// <para>★ 运行时按资产的 <c>scaleMode</c> 与当前 Desktop 尺寸自动适配设计分辨率。</para>
        /// </summary>
        /// <param name="desktop">目标桌面。</param>
        /// <param name="json">资产 JSON。</param>
        /// <param name="warnings">警告收集器。</param>
        /// <param name="textureResolver">资源名 → 纹理（PictureBox 用；可空）。</param>
        /// <param name="map">数据节点 → 控件映射（编辑器活预览用；可空）。</param>
        /// <param name="templates">组合控件解析器（可空；为空时 Composite 实例只警告不展开）。</param>
        public static Control? Build(Desktop desktop, string json, List<string>? warnings,
            GuiTextureResolver? textureResolver, IDictionary<GuiNodeData, Control>? map,
            GuiTemplateResolver? templates = null)
        {
            var w = warnings ?? new List<string>();
            GuiTreeAsset? asset = GuiTreeSerializer.FromJson(json, w);
            return asset == null ? null : Build(desktop, asset, w, textureResolver, map, templates);
        }

        /// <summary>
        /// 计算资产在目标桌面上的默认设计变换。
        /// <para>★ 唯一模式（<see cref="GuiDesignTransform.RuntimeMode"/>）＝ None（1:1）：
        /// UI 是「呈现后叠加」的，设计坐标直接等于呈现表面像素，运行时永不缩放。</para>
        /// </summary>
        public static GuiDesignTransform DefaultTransform(Desktop? desktop, GuiTreeAsset? asset)
        {
            if (desktop == null || asset == null) return GuiDesignTransform.Identity;
            // ★ 2026-12-12 深夜（UI 统一绘制模型）：构建期只能用**布局变换**。
            //   历史实现把 desktop.Width/Height（= 呈现表面）当 TargetWidth ⇒ 构建时"根面板 = 表面"、
            //   锚定也按表面映射；随后必须靠一次 RefitToTargetSize 才能纠正 —— 只要那次重排没跑到
            //   （或跑到时表面还是过渡尺寸），Right/Bottom 锚定的控件（按钮）就整体偏移，
            //   而位置接近的控件看着没事 ⇒ 典型症状"标题对、按钮错"。
            //   现在布局空间恒为设计画布，表面缩放由 Desktop 的呈现变换负责。
            return new GuiDesignTransform(1f, 1f, 0f, 0f,
                Math.Max(1, asset.DesignWidth), Math.Max(1, asset.DesignHeight));
        }

        /// <summary>
        /// <b>锚定映射（纯函数）</b>：把「设计布局下的矩形」按 anchor 规则映射到「实际父级尺寸」。
        /// <para>
        /// ★ 这是「窗口缩放时 UI 跟随」的唯一实现口径：边距取<b>设计布局</b>的边距（不是上一次生效后的边距），
        /// 再套到实际父级上 —— 于是右对齐控件永远贴右边距、底部控件永远贴下边距，
        /// 而无锚定控件保持设计像素不动。
        /// </para>
        /// <para>
        /// 历史故障：旧实现靠「构建/重适配时捕获边距」+ <c>RecaptureAnchors</c>，
        /// 但重适配先用设计坐标重写位置、再按<b>新</b>父级尺寸重新捕获 ⇒ 边距把尺寸变化吸收掉，
        /// 锚定等于失效（表现：窗口放大后控件留在原处，看起来"被挤到左上角"）。
        /// </para>
        /// </summary>
        /// <param name="want">设计布局下的矩形（父级相对坐标）。</param>
        /// <param name="designParent">设计布局下的父级尺寸（根控件的父级 = 设计画布）。</param>
        /// <param name="actualParent">当前实际父级尺寸。</param>
        /// <param name="anchor">锚定标志。</param>
        public static Rectangle MapAnchor(Rectangle want, Point designParent, Point actualParent,
            AnchorStyles anchor)
        {
            if (anchor == AnchorStyles.None) return want;
            int pw = Math.Max(1, actualParent.X);
            int ph = Math.Max(1, actualParent.Y);
            int rightDist = Math.Max(0, Math.Max(1, designParent.X) - want.Right);
            int bottomDist = Math.Max(0, Math.Max(1, designParent.Y) - want.Bottom);

            bool centerX = (anchor & (AnchorStyles.Center | AnchorStyles.CenterHorizontal)) != 0;
            bool centerY = (anchor & (AnchorStyles.Center | AnchorStyles.CenterVertical)) != 0;
            bool hasL = (anchor & AnchorStyles.Left) != 0;
            bool hasR = (anchor & AnchorStyles.Right) != 0;
            bool hasT = (anchor & AnchorStyles.Top) != 0;
            bool hasB = (anchor & AnchorStyles.Bottom) != 0;

            int x = want.X, y = want.Y, w = want.Width, h = want.Height;

            if (centerX) x = (pw - w) / 2;
            else if (hasL && hasR) w = Math.Max(0, pw - x - rightDist);
            else if (hasR && !hasL) x = pw - rightDist - w;

            if (centerY) y = (ph - h) / 2;
            else if (hasT && hasB) h = Math.Max(0, ph - y - bottomDist);
            else if (hasB && !hasT) y = ph - bottomDist - h;

            return new Rectangle(x, y, Math.Max(1, w), Math.Max(1, h));
        }

        /// <summary>
        /// 把资产对象构建进 Desktop（不经过 JSON 往返；编辑器活预览用）。
        /// </summary>
        public static Control? Build(Desktop desktop, GuiTreeAsset asset, List<string>? warnings,
            GuiTextureResolver? textureResolver, IDictionary<GuiNodeData, Control>? map,
            GuiTemplateResolver? templates = null)
            => Build(desktop, asset, warnings, textureResolver, map,
                DefaultTransform(desktop, asset), templates);

        /// <summary>把资产对象按指定设计变换构建进 Desktop（编辑器用视口尺寸换算后传入）。</summary>
        public static Control? Build(Desktop desktop, GuiTreeAsset asset, List<string>? warnings,
            GuiTextureResolver? textureResolver, IDictionary<GuiNodeData, Control>? map,
            GuiDesignTransform transform, GuiTemplateResolver? templates = null)
        {
            var w = warnings ?? new List<string>();
            if (asset?.Root == null) return null;
            ApplyAssetAppearance(desktop, asset);
            var overlays = new List<Control>();
            Control? root = BuildNode(asset.Root, w, isRoot: true, textureResolver, map, transform, overlays,
                templates);
            if (root == null) return null;
            desktop.AddControl(root);
            // ★ 构建期补一遍布局：子控件是"先建后挂"，构建时 Parent 还不存在，锚定映射无法生效；
            //   挂好之后按设计布局重放一次（含锚定映射 + 重新捕获边距），
            //   保证首帧就与运行时一致（旧实现首帧按设计坐标、窗口变化后才跳一次）。
            if (map != null && map.Count > 0)
                ApplyTree(map, asset, transform, textureResolver, recaptureAnchors: true, layoutOnly: true);
            // ToolTip 等非视觉覆盖层：不进入容器，必须挂 Desktop 顶层才能 Update/Draw。
            foreach (Control overlay in overlays)
                desktop.AddControl(overlay);
            return root;
        }

        /// <summary>
        /// 把 <c>.comc</c> 组合控件资产构建进独立 Desktop（组合控件编辑器预览用）。
        /// <para>★ 根面板以 <c>isRoot:false</c> 构建：保留组合控件根自己的背景色/输入穿透，
        /// 不套用屏幕根 Panel 的强制透明/穿透语义。</para>
        /// </summary>
        public static Control? BuildComposite(Desktop desktop, GuiTreeAsset asset, List<string>? warnings,
            GuiTextureResolver? textureResolver, IDictionary<GuiNodeData, Control>? map,
            GuiDesignTransform transform, GuiTemplateResolver? templates = null)
        {
            var w = warnings ?? new List<string>();
            if (asset?.Root == null) return null;
            ApplyAssetAppearance(desktop, asset);
            var overlays = new List<Control>();
            Control? root = BuildNodeCore(asset.Root, w, isRoot: false, textureResolver, map, transform,
                overlays, templates, depth: 0, templateStack: new List<string>());
            if (root == null) return null;
            // isRoot:false 不会加根偏移；组合控件预览仍要按设计变换落到目标矩形（独立预览为 0,0）。
            root.Location = new Point((int)MathF.Round(transform.OffsetX),
                (int)MathF.Round(transform.OffsetY));
            desktop.AddControl(root);
            foreach (Control overlay in overlays)
                desktop.AddControl(overlay);
            return root;
        }

        /// <summary>
        /// 应用资产级外观：主题（<see cref="GuiTreeAsset.Theme"/>）与默认字体（<see cref="GuiTreeAsset.Font"/>/<see cref="GuiTreeAsset.FontSize"/>）。
        /// <para>★ 必须在构建控件之前调用：控件挂载时按 Desktop.DefaultFont 继承字体（并各自克隆实例）。</para>
        /// </summary>
        public static void ApplyAssetAppearance(Desktop? desktop, GuiTreeAsset? asset)
        {
            if (desktop == null || asset == null) return;
            UIThemeData? theme = GuiThemes.Resolve(asset.Theme);
            if (!string.IsNullOrWhiteSpace(asset.Theme) && theme == null)
            {
                StoneEngine.Core.DebugLog.Warn(
                    $"[GUI] 主题「{asset.Theme}」无法解析（内置名/主题资产 .uith 都未命中），按跟随全局处理。");
            }
            desktop.Theme = theme; // null = 跟随全局
            float size = asset.FontSize > 0f ? asset.FontSize : 16f;
            if (string.IsNullOrWhiteSpace(asset.Font))
            {
                desktop.DefaultFont = GuiFonts.Builtin(size);
                return;
            }
            IFont? font = GuiFonts.ResolveBase(asset.Font, size);
            if (font == null)
            {
                StoneEngine.Core.DebugLog.Warn($"[GUI] 字体资产《{asset.Font}》无法解析，回退内置字体。");
                font = GuiFonts.Builtin(size);
            }
            desktop.DefaultFont = font;
        }

        /// <summary>递归构建单个节点。</summary>
        public static Control? BuildNode(GuiNodeData data, List<string>? warnings = null, bool isRoot = false)
            => BuildNode(data, warnings, isRoot, null, null, GuiDesignTransform.Identity);

        /// <summary>递归构建单个节点（带纹理解析器与映射表）。</summary>
        public static Control? BuildNode(GuiNodeData data, List<string>? warnings, bool isRoot,
            GuiTextureResolver? textureResolver, IDictionary<GuiNodeData, Control>? map)
            => BuildNode(data, warnings, isRoot, textureResolver, map, GuiDesignTransform.Identity);

        /// <summary>递归构建单个节点（带设计变换与可选组合控件解析器）。</summary>
        public static Control? BuildNode(GuiNodeData data, List<string>? warnings, bool isRoot,
            GuiTextureResolver? textureResolver, IDictionary<GuiNodeData, Control>? map,
            GuiDesignTransform transform, List<Control>? overlays = null,
            GuiTemplateResolver? templates = null)
        {
            var w = warnings ?? new List<string>();
            return BuildNodeCore(data, w, isRoot, textureResolver, map, transform, overlays,
                templates, depth: 0, templateStack: new List<string>());
        }

        /// <summary>构建核心：普通节点递归 + Composite 模板解析/深拷贝/烘焙/环检测。</summary>
        private static Control? BuildNodeCore(GuiNodeData? data, List<string> w, bool isRoot,
            GuiTextureResolver? textureResolver, IDictionary<GuiNodeData, Control>? map,
            GuiDesignTransform transform, List<Control>? overlays,
            GuiTemplateResolver? templates, int depth, List<string> templateStack)
        {
            Control? control = GuiControlFactory.Create(data?.Type);
            if (control == null || data == null)
            {
                w.Add($"[GUI] 未知控件类型：{data?.Type}（节点 {data?.Name}）");
                return null;
            }

            // ★ 资产里的 GameForm 用「整窗尺寸」语义：设计矩形就是屏幕上的矩形（编辑器叠加层/命中与渲染一致），
            //   程序化 new 出来的窗体仍保持旧的「Size=内容区」语义。
            if (control is GameForm formControl) formControl.SizeIncludesTitleBar = true;
            if (map != null) map[data] = control;
            ApplyToControl(control, data, isRoot, textureResolver, transform);

            if (GuiComposite.IsTemplateInstance(data))
            {
                BuildCompositeContent(control, data, w, textureResolver, map, transform, overlays,
                    templates, depth, templateStack);
                return control;
            }

            if (data.Children is { Count: > 0 })
            {
                if (control is TabControl tabControl)
                {
                    // ★ TabControl 的子节点只能是 TabPage：每页一个 TabPage 控件，
                    //   页内容（孙子节点）挂到对应 TabPage 上（坐标相对页内容区）。
                    foreach (var pageData in data.Children)
                    {
                        if (!GuiControlFactory.IsTabPage(pageData.Type))
                        {
                            w.Add($"[GUI] TabControl「{data.Name}」的子节点必须是 TabPage" +
                                  $"（忽略 {pageData.Type}「{pageData.Name}」）。");
                            continue;
                        }
                        string label = !string.IsNullOrWhiteSpace(pageData.Text)
                            ? pageData.Text
                            : string.IsNullOrWhiteSpace(pageData.Name) ? "Page" : pageData.Name;
                        var page = new TabPage(tabControl, label);
                        tabControl.AddTabPage(page);
                        if (map != null) map[pageData] = page;
                        ApplyToControl(page, pageData, isRoot: false, textureResolver, transform);
                        pageData.Children ??= new List<GuiNodeData>();
                        foreach (var grandChild in pageData.Children)
                        {
                            Control? grandControl = BuildNodeCore(grandChild, w, isRoot: false,
                                textureResolver, map, transform, overlays, templates, depth, templateStack);
                            if (grandControl == null) continue;
                            if (overlays != null && GuiControlFactory.IsNonVisual(grandChild.Type))
                                overlays.Add(grandControl);
                            else
                                page.AddControl(grandControl);
                        }
                    }
                    // 页就位后重放一次 TabControl 的专属属性：SelectedIndex 需要页已存在才能生效。
                    GuiPropertySchema.ApplyAll(tabControl, data, textureResolver);
                }
                else if (control is Panel panel)
                {
                    foreach (var child in data.Children)
                    {
                        Control? childControl = BuildNodeCore(child, w, isRoot: false, textureResolver, map,
                            transform, overlays, templates, depth, templateStack);
                        if (childControl == null) continue;
                        if (overlays != null && GuiControlFactory.IsNonVisual(child.Type))
                            overlays.Add(childControl);
                        else
                            panel.AddControl(childControl);
                    }
                }
                else
                {
                    w.Add($"[GUI] 控件 {data.Name}（{data.Type}）不是容器，子控件被忽略。");
                }
            }
            return control;
        }

        /// <summary>
        /// 构建组合实例内容：解析模板 → 每实例深拷贝 → 坐标烘焙 → 递归构建。
        /// <para>★ 模板内部节点只存在于本次构建的克隆里，不会写回场景资产/会话。</para>
        /// </summary>
        private static void BuildCompositeContent(Control control, GuiNodeData data, List<string> w,
            GuiTextureResolver? textureResolver, IDictionary<GuiNodeData, Control>? map,
            GuiDesignTransform transform, List<Control>? overlays,
            GuiTemplateResolver? templates, int depth, List<string> templateStack)
        {
            if (control is not GuiCompositeInstance instance)
            {
                w.Add($"[GUI] Composite 节点「{data.Name}」的控件不是 GuiCompositeInstance（已跳过模板展开）。");
                return;
            }
            if (data.Children is { Count: > 0 })
            {
                w.Add($"[GUI] 组合实例「{data.Name}」的 children 被忽略；" +
                      $"模板内部控件请在 .comc 编辑器中修改，实例差异请用 overrides。");
            }

            string? templateName = GuiComposite.GetTemplateName(data);
            if (string.IsNullOrEmpty(templateName))
            {
                w.Add($"[GUI] 组合实例「{data.Name}」未设置模板（properties.template）。");
                return;
            }
            if (templates == null)
            {
                w.Add($"[GUI] 组合实例「{data.Name}」无法展开模板《{templateName}》：没有模板解析器。");
                return;
            }
            if (depth >= GuiComposite.MaxDepth)
            {
                w.Add($"[GUI] 组合控件嵌套超过 {GuiComposite.MaxDepth} 层：" +
                      FormatTemplateChain(templateStack, templateName) + $"（实例「{data.Name}」已跳过）。");
                return;
            }
            foreach (string stacked in templateStack)
            {
                if (!string.Equals(stacked, templateName, StringComparison.OrdinalIgnoreCase)) continue;
                w.Add($"[GUI] 组合控件循环引用：{FormatTemplateChain(templateStack, templateName)}" +
                      $"（实例「{data.Name}」已跳过）。");
                return;
            }

            GuiTreeAsset? asset = templates.Resolve(templateName, w);
            if (asset?.Root == null)
            {
                w.Add($"[GUI] 组合实例「{data.Name}」的模板《{templateName}》无法解析（按空容器处理）。");
                return;
            }
            if (!CanContainTemplateRoot(asset.Root))
            {
                w.Add($"[GUI] 组合控件《{templateName}》的根控件 {asset.Root.Type} 不是容器" +
                      $"（实例「{data.Name}」按空容器处理）。");
                return;
            }

            GuiNodeData clone = asset.Root.Clone();
            // ★ 覆盖必须在烘焙之前：此刻名字还没加「实例名/」前缀，补丁值是模板设计坐标，随实例比例缩放。
            GuiComposite.ApplyOverrides(clone, data.Overrides, data.Name, templateName, w);
            BakeCompositeClone(clone, asset.DesignWidth, asset.DesignHeight, data);
            templateStack.Add(templateName);
            try
            {
                Control? content = BuildNodeCore(clone, w, isRoot: false, textureResolver, map, transform,
                    overlays, templates, depth + 1, templateStack);
                if (content == null) return;
                instance.ContentRoot = content;
                instance.AddControl(content);
                instance.ScalePolicy = GuiComposite.GetScalePolicy(data).ToString();
                instance.Appearance = GuiComposite.GetAppearance(data);
                // 外观自持（opt-in）：.comc 的资产级 theme/font 落到内容根（默认 Inherit = 完全跟随宿主）。
                ApplyInstanceAppearance(instance, content, asset, data, w);
                // ★ 模板根未显式设字号 ⇒ 挂载时按实例比例重放；显式字号已在烘焙里乘过，再乘会二次缩放。
                instance.ContentFontScale = clone.FontSize > 0f
                    ? 1f
                    : GuiComposite.ComputeInstanceTransform(data, asset.DesignWidth, asset.DesignHeight)
                        .UniformScale;
            }
            finally
            {
                templateStack.RemoveAt(templateStack.Count - 1);
            }
        }

        /// <summary>
        /// 实例外观自持（<c>properties.appearance = Own</c>）：把 <c>.comc</c> 资产级 <c>theme</c>/<c>font</c>
        /// 落到**内容根**上。
        /// <para>
        /// ★ 主题走 <see cref="Control.ThemeOverride"/>（逐帧解析，per-子树换肤，不需要重建）；
        /// 字体走 <see cref="Control.Font"/>（挂载时向子控件继承，子控件自己设了字体则以子控件为准）。
        /// </para>
        /// <para>★ 默认 <c>Inherit</c> 时本方法直接返回：实例完全跟随宿主，行为与第二十轮一致。</para>
        /// </summary>
        private static void ApplyInstanceAppearance(GuiCompositeInstance instance, Control content,
            GuiTreeAsset asset, GuiNodeData data, List<string> w)
        {
            if (!GuiComposite.IsOwnAppearance(data)) return;
            if (!string.IsNullOrWhiteSpace(asset.Theme))
            {
                UIThemeData? theme = GuiThemes.Resolve(asset.Theme);
                if (theme != null) content.ThemeOverride = theme;
                else
                {
                    w.Add($"[GUI] 组合实例「{data.Name}」外观自持：主题「{asset.Theme}」无法解析" +
                          "（按宿主主题渲染）。");
                }
            }
            if (!string.IsNullOrWhiteSpace(asset.Font))
            {
                // 设计字号（实例比例由字体大小重放负责，别在这里重复乘）。
                float size = asset.FontSize > 0f ? asset.FontSize : 16f;
                Rendering.Text.IFont? font = GuiFonts.ResolveFor(content, asset.Font, size);
                if (font != null) content.Font = font;
                else
                {
                    w.Add($"[GUI] 组合实例「{data.Name}」外观自持：字体《{asset.Font}》无法解析" +
                          "（按继承字体渲染）。");
                }
            }
        }

        /// <summary>模板根必须是可容纳子控件的类型（TabControl 的页仍由构建器特殊处理）。</summary>
        private static bool CanContainTemplateRoot(GuiNodeData root)
            => GuiControlFactory.CanBeCompositeRoot(root.Type);

        private static string FormatTemplateChain(List<string> stack, string current)
            => stack.Count == 0 ? current : string.Join(" → ", stack) + " → " + current;

        /// <summary>
        /// 把模板克隆树烘焙到实例设计坐标：根偏移/尺寸按实例缩放策略，子孙坐标/尺寸/显式字号按比例缩放，
        /// 像素型专属属性（边框/内边距/基准字号）按等比比例缩放，名字统一加 <c>实例名/</c> 前缀。
        /// 之后仍只走一层全局设计变换。
        /// </summary>
        private static void BakeCompositeClone(GuiNodeData root, int templateWidth, int templateHeight,
            GuiNodeData instance)
        {
            int instanceWidth = Math.Max(1, instance.Width);
            int instanceHeight = Math.Max(1, instance.Height);
            int sourceWidth = Math.Max(1, templateWidth);
            int sourceHeight = Math.Max(1, templateHeight);
            // ★ 实例缩放策略：Stretch（默认，两轴拉伸）/ Fit（等比居中）/ None（1:1 贴左上）。
            GuiDesignTransform fit = GuiComposite.ComputeInstanceTransform(instance, sourceWidth, sourceHeight);
            float sx = fit.ScaleX;
            float sy = fit.ScaleY;
            float fontScale = fit.UniformScale;
            bool scaled = Math.Abs(sx - 1f) > 1e-4f || Math.Abs(sy - 1f) > 1e-4f;
            string prefix = string.IsNullOrWhiteSpace(instance.Name)
                ? GuiComposite.NodeType
                : instance.Name.Trim();

            root.X = (int)MathF.Round(fit.OffsetX);
            root.Y = (int)MathF.Round(fit.OffsetY);
            if (GuiComposite.GetScalePolicy(instance) == GuiScaleMode.Stretch)
            {
                // Stretch：内容根恒等于实例矩形（保持第二十轮精确行为，不受取整误差影响）。
                root.Width = instanceWidth;
                root.Height = instanceHeight;
            }
            else
            {
                // Fit/None：内容根跟随缩放后的模板尺寸，多余空间留白（Fit 已由 transform 居中）。
                root.Width = Math.Max(1, (int)MathF.Round(sourceWidth * sx));
                root.Height = Math.Max(1, (int)MathF.Round(sourceHeight * sy));
            }
            root.Anchor = null;
            root.Visible = true;
            root.Enabled = true;
            // ★ .comc 模板内不支持绑定：克隆节点的绑定清空（否则每个实例都会按同一条绝对路径重复求值，
            //   多个实例写同一个源/目标会互相打脸）。实例节点自身的 Bindings 不受影响。
            root.Bindings = null;
            root.TwoWayBindings = null;
            root.Name = QualifiedCompositeName(prefix, root);
            if (root.FontSize > 0f) root.FontSize = Math.Max(1f, root.FontSize * fontScale);
            // ★ 保留组合控件根自己的 BackgroundColor / InputTransparent / autoScroll：
            //   它是用户控件表面，不是屏幕根 Panel；空背景由 Panel 主题默认值填充。
            if (scaled) ScaleSchemaProperties(root, fontScale);
            ScaleCompositeChildren(root, sx, sy, fontScale, prefix, scaled);
        }

        private static void ScaleCompositeChildren(GuiNodeData node, float sx, float sy, float fontScale,
            string prefix, bool scaled)
        {
            foreach (GuiNodeData child in node.Children ?? new List<GuiNodeData>())
            {
                child.Bindings = null; // 同上：模板内绑定不随克隆生效
                child.TwoWayBindings = null;
                child.X = (int)MathF.Round(child.X * sx);
                child.Y = (int)MathF.Round(child.Y * sy);
                child.Width = Math.Max(1, (int)MathF.Round(child.Width * sx));
                child.Height = Math.Max(1, (int)MathF.Round(child.Height * sy));
                if (child.FontSize > 0f) child.FontSize = Math.Max(1f, child.FontSize * fontScale);
                child.Name = QualifiedCompositeName(prefix, child);
                if (scaled) ScaleSchemaProperties(child, fontScale);
                ScaleCompositeChildren(child, sx, sy, fontScale, prefix, scaled);
            }
        }

        /// <summary>
        /// 按等比比例缩放**像素型**专属属性（<see cref="GuiPropertyDef.ScalesWithDesign"/>）：
        /// 边框粗细/内边距/间距/基准字号。只改本次构建的克隆，不写回资产。
        /// <para>★ 用统一比例（<c>min(sx,sy)</c>）而不是各轴比例：边框按 X 拉长、按 Y 不动会很怪；
        /// 非等比拉伸时取"较小者"，语义与字号缩放一致。</para>
        /// </summary>
        private static void ScaleSchemaProperties(GuiNodeData node, float uniform)
        {
            if (node.Properties == null || node.Properties.Count == 0) return;
            foreach (GuiPropertyDef def in GuiPropertySchema.For(node.Type))
            {
                if (!def.ScalesWithDesign) continue;
                if (!node.Properties.TryGetValue(def.Key, out string? raw) || string.IsNullOrEmpty(raw)) continue;
                switch (def.Kind)
                {
                    case GuiPropertyKind.Int:
                        int intValue = GuiPropertySchema.ParseInt(raw);
                        node.Properties[def.Key] = GuiPropertySchema.FormatInt(
                            Math.Max(0, (int)MathF.Round(intValue * uniform)));
                        break;
                    case GuiPropertyKind.Float:
                        float floatValue = GuiPropertySchema.ParseFloat(raw);
                        node.Properties[def.Key] = GuiPropertySchema.FormatFloat(
                            MathF.Max(0f, floatValue * uniform));
                        break;
                }
            }
        }

        private static string QualifiedCompositeName(string prefix, GuiNodeData node)
        {
            string name = string.IsNullOrWhiteSpace(node.Name) ? node.Type : node.Name.Trim();
            return prefix + "/" + name;
        }

        /// <summary>
        /// 把资产里所有节点的属性/布局按指定设计变换**就地**写回已构建的控件（不重建树）。
        /// <para>★ 设计分辨率重新适配（窗口 resize）与编辑器活预览共用这一段：改一处，两处一致。</para>
        /// </summary>
        /// <param name="map">数据节点 → 控件映射（<see cref="Build(Desktop, GuiTreeAsset, List{string}?, GuiTextureResolver?, IDictionary{GuiNodeData, Control}?, GuiDesignTransform)"/> 产出）。</param>
        /// <param name="asset">资产（提供根节点判定）。</param>
        /// <param name="transform">新的设计变换。</param>
        /// <param name="textureResolver">纹理解析器（PictureBox）。</param>
        /// <param name="recaptureAnchors">是否在写完布局后重新捕获锚定边距（重新适配时必须 true）。</param>
        /// <param name="layoutOnly">
        /// true = 只重放布局/字号/锚点，不重放可见/启用/文本/背景/专属属性。
        /// <para>★ 含组合实例的界面必须用 true：map 里有模板克隆节点，重放 Enabled/Visible
        /// 会把实例级级联覆盖回模板默认值。普通界面保持 false（旧行为不变）。</para>
        /// </param>
        public static void ApplyTree(IDictionary<GuiNodeData, Control>? map, GuiTreeAsset? asset,
            GuiDesignTransform transform, GuiTextureResolver? textureResolver = null,
            bool recaptureAnchors = false, bool layoutOnly = false)
        {
            if (map == null || asset?.Root == null || map.Count == 0) return;
            List<KeyValuePair<GuiNodeData, Control>> pairs = new(map);
            // ★ 锚定基准 = 设计布局的父级尺寸（根 = 设计画布）。组合实例克隆节点不在数据树里 ⇒ 查不到，
            //   走旧行为（它们的坐标由模板烘焙决定，不参与 Screen 的锚定映射）。
            Dictionary<GuiNodeData, Point> designParents = BuildDesignParentMap(asset);
            // 先根后子：父级尺寸必须先落到实际值，子控件的锚定映射才有正确的"实际父级"。
            pairs.Sort((a, b) =>
                (ReferenceEquals(a.Key, asset.Root) ? 0 : 1).CompareTo(ReferenceEquals(b.Key, asset.Root) ? 0 : 1));
            foreach (KeyValuePair<GuiNodeData, Control> pair in pairs)
            {
                bool isRoot = ReferenceEquals(pair.Key, asset.Root);
                Point? designParent = designParents.TryGetValue(pair.Key, out Point dp) ? dp : null;
                if (layoutOnly)
                    ApplyLayoutToControl(pair.Value, pair.Key, isRoot, transform, designParent);
                else
                    ApplyToControl(pair.Value, pair.Key, isRoot, textureResolver, transform, designParent);
            }
            if (recaptureAnchors)
            {
                foreach (KeyValuePair<GuiNodeData, Control> pair in pairs)
                    pair.Value?.RecaptureAnchors();
            }
        }

        /// <summary>
        /// 为整棵资产按<b>设计布局</b>算出每个节点的"父级尺寸"（根 = 设计画布）。
        /// <para>锚定映射的基准必须是设计布局，不能是当前生效尺寸 —— 否则尺寸变化会被边距吸收。</para>
        /// </summary>
        public static Dictionary<GuiNodeData, Point> BuildDesignParentMap(GuiTreeAsset? asset)
        {
            var map = new Dictionary<GuiNodeData, Point>();
            if (asset?.Root == null) return map;
            void Walk(GuiNodeData node, Point parentSize)
            {
                map[node] = parentSize;
                var selfSize = new Point(Math.Max(1, node.Width), Math.Max(1, node.Height));
                if (node.Children == null) return;
                foreach (GuiNodeData child in node.Children) Walk(child, selfSize);
            }
            Walk(asset.Root, new Point(Math.Max(1, asset.DesignWidth), Math.Max(1, asset.DesignHeight)));
            return map;
        }

        /// <summary>
        /// 只写布局（Location/Size/字号/自定义字体/锚点），不碰可见性/文本/背景/专属属性。
        /// <para>窗口 resize 重适配用；组合控件克隆节点也能安全重放。</para>
        /// </summary>
        private static void ApplyLayoutToControl(Control control, GuiNodeData data, bool isRoot,
            GuiDesignTransform t, Point? designParent = null)
        {
            if (control == null || data == null) return;
            if (control is TabPage tabPage)
            {
                if (data.FontSize > 0f) tabPage.FontSize = data.FontSize * t.UniformScale;
                return;
            }
            int x = (int)MathF.Round(data.X * t.ScaleX);
            int y = (int)MathF.Round(data.Y * t.ScaleY);
            if (isRoot)
            {
                x += (int)MathF.Round(t.OffsetX);
                y += (int)MathF.Round(t.OffsetY);
            }
            control.Location = new Point(x, y);
            control.Size = isRoot
                ? t.RootSize(data.Width, data.Height)
                : new Point(
                    Math.Max(1, (int)MathF.Round(data.Width * t.ScaleX)),
                    Math.Max(1, (int)MathF.Round(data.Height * t.ScaleY)));
            if (data.FontSize > 0f) control.FontSize = data.FontSize * t.UniformScale;
            if (!string.IsNullOrWhiteSpace(data.Font))
            {
                float fontPixels = (data.FontSize > 0f ? data.FontSize : 16f) * t.UniformScale;
                IFont? customFont = GuiFonts.ResolveFor(control, data.Font, fontPixels);
                if (customFont != null && !ReferenceEquals(control.Font, customFont)) control.Font = customFont;
            }
            if (!string.IsNullOrWhiteSpace(data.Anchor) && GuiAnchors.TryParse(data.Anchor, out AnchorStyles anchor))
            {
                ApplyAnchorMapping(control, anchor, isRoot, designParent);
                control.Anchor = anchor;
            }
        }

        /// <summary>
        /// 把控件按其 anchor 映射到<b>实际父级尺寸</b>（根控件跳过：它永远铺满呈现表面）。
        /// <para>
        /// 需要的三份信息：当前已写好的设计布局矩形、<paramref name="designParent"/>（设计布局下的父级尺寸）、
        /// 父控件的实际尺寸。缺任一项就退回"位置固定"（旧行为），不猜。
        /// </para>
        /// </summary>
        private static void ApplyAnchorMapping(Control control, AnchorStyles anchor, bool isRoot,
            Point? designParent)
        {
            if (isRoot || anchor == AnchorStyles.None || designParent is not { } dp) return;
            Control? parent = control.Parent;
            if (parent == null) return;
            Rectangle mapped = MapAnchor(new Rectangle(control.Location, control.Size), dp, parent.Size, anchor);
            control.Location = mapped.Location;
            control.Size = mapped.Size;
        }

        /// <summary>
        /// 把一条数据节点的属性写进已存在的控件（不重建树）。
        /// <para>★ 这是“活预览”的唯一入口：构建与逐帧同步共用同一段代码，避免属性只在一处生效。</para>
        /// <para>★ 设计变换也在这里施加：根加居中偏移，子控件按父链相对坐标缩放（与运行时 <c>Control.Location</c> 语义一致）。</para>
        /// </summary>
        public static void ApplyToControl(Control control, GuiNodeData data, bool isRoot,
            GuiTextureResolver? textureResolver = null, GuiDesignTransform? transform = null,
            Point? designParent = null)
        {
            if (control == null || data == null) return;
            GuiDesignTransform t = transform ?? GuiDesignTransform.Identity;
            control.Name = string.IsNullOrWhiteSpace(data.Name) ? data.Type : data.Name;
            data.Children ??= new List<GuiNodeData>();

            // TabPage 的位置/尺寸/启用由 TabControl 接管（TabPage 的 Location/Size 是只读覆盖），
            // 这里只写标签文本与样式，避免把整页摆到设计坐标上。
            if (control is TabPage tabPage)
            {
                string label = string.IsNullOrWhiteSpace(data.Text) ? data.Name : data.Text;
                if (!string.IsNullOrWhiteSpace(label) && !GuiBindings.IsTargetBound(data, GuiBindableTargets.TextKey)
                    && !TwoWayDataBindingEngine.IsTargetBound(data, GuiBindableTargets.TextKey))
                    tabPage.Text = label;
                if (data.FontSize > 0f) tabPage.FontSize = data.FontSize * t.UniformScale;
                if (!string.IsNullOrWhiteSpace(data.BackgroundColor)
                    && GuiColors.TryParse(data.BackgroundColor, out Color pageBackground))
                {
                    tabPage.BackgroundColor = pageBackground;
                }
                GuiPropertySchema.ApplyAll(tabPage, data, textureResolver);
                return;
            }

            int x = (int)MathF.Round(data.X * t.ScaleX);
            int y = (int)MathF.Round(data.Y * t.ScaleY);
            if (isRoot)
            {
                x += (int)MathF.Round(t.OffsetX);
                y += (int)MathF.Round(t.OffsetY);
            }
            control.Location = new Point(x, y);
            control.Size = new Point(
                Math.Max(1, (int)MathF.Round(data.Width * t.ScaleX)),
                Math.Max(1, (int)MathF.Round(data.Height * t.ScaleY)));
            // 非视觉控件的 Visible 由自身管理（ToolTip 仅在弹出时可见），资产里的 visible 不覆盖它。
            if (!GuiControlFactory.IsNonVisual(data.Type)) control.Visible = data.Visible;
            control.Enabled = data.Enabled;
            bool rootContainer = isRoot && control is Panel;
            // 组合实例默认“透明 + 输入穿透”（组合体语义）；显式值仍可覆盖。
            bool compositeInstance = GuiComposite.IsTemplateInstance(data);
            control.InputTransparent = data.InputTransparent ?? (rootContainer || compositeInstance);
            if (!string.IsNullOrWhiteSpace(data.BackgroundColor)
                && GuiColors.TryParse(data.BackgroundColor, out Color background))
            {
                control.BackgroundColor = background;
            }
            else if (rootContainer || compositeInstance)
            {
                // 根布局容器/组合实例默认透明；否则全屏 Panel 或透明卡片会盖住游戏画面。
                control.BackgroundColor = Color.Transparent;
            }
            if (data.FontSize > 0f) control.FontSize = data.FontSize * t.UniformScale;
            // 专属字体（覆盖资产级默认字体）：按控件缓存克隆实例，避免共享字号互相影响。
            if (!string.IsNullOrWhiteSpace(data.Font))
            {
                float fontPixels = (data.FontSize > 0f ? data.FontSize : 16f) * t.UniformScale;
                IFont? customFont = GuiFonts.ResolveFor(control, data.Font, fontPixels);
                if (customFont != null && !ReferenceEquals(control.Font, customFont)) control.Font = customFont;
            }
            // 锚点在布局之后应用：先把「设计布局矩形」按 anchor 映射到实际父级尺寸（窗口缩放跟随），
            // 再写 Anchor —— 此时 Anchor setter 捕获的边距与映射结果一致，后续容器 resize 也正确。
            // ★ 顺序不能反：先映射后捕获，边距才是"设计边距"；先捕获后映射会被尺寸变化吸收掉。
            if (!string.IsNullOrWhiteSpace(data.Anchor) && GuiAnchors.TryParse(data.Anchor, out AnchorStyles anchor))
            {
                ApplyAnchorMapping(control, anchor, isRoot, designParent);
                control.Anchor = anchor;
            }

            // 文本写入被绑定接管时不写资产值（否则每次 Apply 都会把绑定值冲掉）。
            bool textBound = GuiBindings.IsTargetBound(data, GuiBindableTargets.TextKey)
                             || TwoWayDataBindingEngine.IsTargetBound(data, GuiBindableTargets.TextKey);
            // 文本写入：按控件语义分派（顺序重要，见下）。
            if (textBound)
            {
                // 让位给绑定：本轮不写 text（GameForm/TabControl/ITextControl 全跳过）。
            }
            else if (control is GameForm gameForm)
            {
                // 窗口标题：**空串也要写回**（编辑器里要能清空标题）；GameForm.Text 是独立属性，不波及子控件。
                gameForm.Text = data.Text ?? string.Empty;
            }
            else if (control is TabControl)
            {
                // ★ TabControl.Text 的 setter 会改写**当前选中页**的标签 ⇒ 资产里的 text 绝不能写到 TabControl。
                //   页标签属于 TabPage 节点，这里显式短路（此前只靠 data.Text 恒空侥幸安全）。
            }
            else if (control is ITextControl textControl && !string.IsNullOrEmpty(data.Text))
            {
                textControl.Text = data.Text;
            }
            else if (control is RichTextBox richTextBox && !string.IsNullOrEmpty(data.Text))
            {
                richTextBox.Text = data.Text; // RichTextBox 不实现 ITextControl，但 Text 就是 BBCode 源
            }
            else if (control is GroupBox groupBox && !string.IsNullOrEmpty(data.Text))
            {
                groupBox.Text = data.Text;
            }
            // 悬停提示：树里放一个 ToolTip 控件即生效（空字符串也写回，支持在编辑器里清空）。
            control.ToolTipText = data.ToolTip ?? string.Empty;

            GuiPropertySchema.ApplyAll(control, data, textureResolver);

            // 根面板固定语义（最后强制，覆盖 schema/资产里可能残留的旧值）：
            // 输入穿透 + 透明背景 + 无边框 + 左上锚定 + 始终可见/启用，
            // 位置/大小 = 铺满目标呈现表面（设计画布尺寸 == 窗口尺寸）。
            if (isRoot)
            {
                control.InputTransparent = true;
                control.Visible = true;
                control.Enabled = true;
                control.BackgroundColor = Color.Transparent;
                control.BorderStyle = BorderStyle.None;
                control.Anchor = AnchorStyles.TopLeft;
                Point rootSize = t.RootSize(data.Width, data.Height);
                control.Location = new Point((int)MathF.Round(t.OffsetX), (int)MathF.Round(t.OffsetY));
                control.Size = new Point(rootSize.X, rootSize.Y);
            }
        }
    }

    /// <summary>可序列化控件类型白名单。</summary>
    public static class GuiControlFactory
    {
        /// <summary>
        /// 支持的控件类型（资产可序列化白名单；TabPage 只能由 TabControl 派生，不在此列表）。
        /// <para>★ 含 <c>Composite</c>（组合控件实例），但它不能像普通控件一样裸添加；
        /// UI 的“添加控件”列表用 <see cref="AddableTypes"/>。</para>
        /// </summary>
        public static readonly string[] SupportedTypes =
        {
            "Panel", "GroupBox", "Button", "Label", "CheckBox",
            "TextBox", "InputBox", "TextArea", "NumericUpDown", "TrackBar",
            "ComboBox", "ListBox", "PictureBox", "HorizontalProgressBar",
            "TabControl", "RichTextBox", "ToolTip", "GameForm", "Composite",
        };

        /// <summary>
        /// 可直接“添加控件”的类型（= <see cref="SupportedTypes"/> 去掉 Composite）。
        /// <para>Composite 必须从 Toolbox 的模板列表添加（带 <c>properties.template</c>），
        /// 不能从普通添加菜单生成裸实例。</para>
        /// </summary>
        public static readonly string[] AddableTypes =
            Array.FindAll(SupportedTypes, type => !string.Equals(type, GuiComposite.NodeType, StringComparison.Ordinal));

        /// <summary>创建控件；未知类型返回 null（TabPage 由构建器在 TabControl 内创建）。</summary>
        public static Control? Create(string? type)
        {
            return type switch
            {
                "Panel" => new Panel(),
                "GroupBox" => new GroupBox(),
                "Button" => new Button(),
                "Label" => new Label(),
                "CheckBox" => new CheckBox(),
                "TextBox" => new TextBox(),
                "InputBox" => new InputBox(),
                "TextArea" => new TextArea(),
                "NumericUpDown" => new NumericUpDown(),
                "TrackBar" => new TrackBar(),
                "ComboBox" => new ComboBox(),
                "ListBox" => new ListBox(),
                "PictureBox" => new PictureBox(),
                "HorizontalProgressBar" => new HorizontalProgressBar(),
                "TabControl" => new TabControl(),
                "RichTextBox" => new RichTextBox(),
                "ToolTip" => new ToolTip(),
                // GameForm 是「窗口控件」（Panel 派生，自带标题栏/关闭按钮），
                // 既能当组合控件根容器，也能当普通子控件嵌进面板。
                "GameForm" => new GameForm(),
                "Composite" => new GuiCompositeInstance(),
                _ => null,
            };
        }

        private static readonly Dictionary<string, ControlType?> DeclaredTypes =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 读取某控件类型**自身声明**的 <see cref="Control.ControlType"/> 位组合（每类型只实例化一次并缓存）。
        /// <para>★ 分类的唯一真源是控件的 <c>ControlType</c> 属性：编辑器不再维护第二份「类型 → 分类」映射表，
        /// 新增控件只要写对属性，Toolbox 分组自动跟随。</para>
        /// <para>未知类型返回 <see cref="ControlType.None"/>。</para>
        /// </summary>
        public static ControlType GetDeclaredControlType(string? type)
        {
            if (string.IsNullOrWhiteSpace(type)) return ControlType.None;
            if (DeclaredTypes.TryGetValue(type!, out ControlType? cached) && cached.HasValue)
                return cached.Value;
            Control? probe = Create(type);
            ControlType flags = probe?.ControlType ?? ControlType.None;
            DeclaredTypes[type!] = flags;
            return flags;
        }

        /// <summary>
        /// 能否作为 <c>.comc</c> 组合控件的**根容器**：必须是能承载子控件的容器。
        /// <para>★ 序列化（读档校验）与构建（展开实例）共用这一份判定，避免"存得进、展开不了"。</para>
        /// </summary>
        public static bool CanBeCompositeRoot(string? type)
            => type is "Panel" or "GroupBox" or "TabControl" or "GameForm" or "Composite";

        /// <summary>是否容器类型（Panel/GroupBox/TabPage/GameForm 可挂子控件）。</summary>
        public static bool IsContainer(string? type)
            => type is "Panel" or "GroupBox" or "TabPage" or "GameForm";

        /// <summary>是否选项卡页（只作为 TabControl 的子节点存在）。</summary>
        public static bool IsTabPage(string? type) => type == "TabPage";

        /// <summary>
        /// 非视觉控件（不参与布局/绘制，如 ToolTip）：构建时挂到 Desktop 顶层，
        /// 编辑器不画选框、不参与命中/对齐。
        /// </summary>
        public static bool IsNonVisual(string? type) => type == "ToolTip";

        /// <summary>
        /// 尺寸由文本自动计算的控件（Label / CheckBox）：运行时 Size 恒等于文本/字体度量，
        /// 资产里的宽高只作参考；编辑器不提供宽高编辑、不允许手柄缩放。
        /// </summary>
        public static bool IsAutoSized(string? type) => type is "Label" or "CheckBox";

        /// <summary>新建控件时的默认尺寸（编辑器“添加控件”与视口拖放共用）。</summary>
        public static Point DefaultSize(string? type) => type switch
        {
            "Panel" => new Point(240, 160),
            "GroupBox" => new Point(240, 160),
            "Button" => new Point(160, 44),
            "Label" => new Point(200, 28),
            "CheckBox" => new Point(160, 28),
            "TextBox" => new Point(200, 32),
            "InputBox" => new Point(200, 32),
            "TextArea" => new Point(240, 120),
            "NumericUpDown" => new Point(160, 32),
            "TrackBar" => new Point(200, 32),
            "ComboBox" => new Point(200, 40),
            "ListBox" => new Point(200, 140),
            "PictureBox" => new Point(160, 160),
            "HorizontalProgressBar" => new Point(240, 24),
            "TabControl" => new Point(320, 220),
            "TabPage" => new Point(280, 160),
            "RichTextBox" => new Point(420, 260),
            "ToolTip" => new Point(240, 32),
            "GameForm" => new Point(360, 240),
            // 真正添加 Composite 时用模板设计尺寸；这个只是极端兜底。
            "Composite" => new Point(240, 160),
            _ => new Point(160, 40),
        };
    }
}
