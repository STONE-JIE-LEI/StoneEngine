using System;
using System.Collections.Generic;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 自定义组合控件（<c>.comc</c> 资产 + 场景 <c>Composite</c> 实例）的共享约定。
    /// <para>
    /// ★ 实例节点只存 <c>properties.template</c> = Content 资产名（canonical，去 .comc）；
    /// 组合内部控件由运行时每实例深拷贝后构建，不写回场景资产。
    /// </para>
    /// <para>
    /// 本类只做名称/属性约定，不依赖编辑器或资源管理器；模板文本由宿主注入
    /// <see cref="GuiTemplateResolver"/>。
    /// </para>
    /// </summary>
    public static class GuiComposite
    {
        /// <summary>实例节点类型名（<see cref="GuiControlFactory.SupportedTypes"/>）。</summary>
        public const string NodeType = "Composite";

        /// <summary>实例节点 <see cref="GuiNodeData.Properties"/> 里的组合控件名键。</summary>
        public const string TemplateProperty = "template";

        /// <summary>组合控件最大嵌套层数（含最外层实例）。超过只警告并停止展开。</summary>
        public const int MaxDepth = 16;

        /// <summary>覆盖目标里表示「模板根自己」的特殊路径（模板根不能被删除，但可改背景/字号等）。</summary>
        public const string RootOverrideTarget = ".";

        /// <summary>
        /// 实例缩放策略键（<see cref="GuiNodeData.Properties"/>）：内容按实例尺寸如何缩放。
        /// <para>取值 = <see cref="GuiScaleMode"/> 的 <c>Stretch</c>/<c>Fit</c>/<c>None</c>；
        /// 缺键/<c>Stretch</c> = 第二十轮行为（两轴拉伸，不写盘）。</para>
        /// </summary>
        public const string ScalePolicyProperty = "scalePolicy";

        /// <summary>默认缩放策略（= 两轴拉伸，与第二十轮一致）。</summary>
        public const string DefaultScalePolicy = "Stretch";

        /// <summary>
        /// 实例外观来源键（<see cref="GuiNodeData.Properties"/>）：
        /// <c>Inherit</c>（默认，跟随宿主主题/字体）或 <c>Own</c>（自持 <c>.comc</c> 资产级 theme/font）。
        /// </summary>
        public const string AppearanceProperty = "appearance";

        /// <summary>默认外观来源（= 跟随宿主，与第二十轮一致）。</summary>
        public const string DefaultAppearance = "Inherit";

        /// <summary>外观来源候选（schema 下拉与构建共用同一份）。</summary>
        public static readonly string[] Appearances = { "Inherit", "Own" };

        /// <summary>
        /// 读取实例外观来源：缺键/空/非法一律回退 <c>Inherit</c>
        /// （★ 与 <see cref="GetScalePolicy"/> 同样的理由：非法值不能静默变成另一种语义）。
        /// </summary>
        public static string GetAppearance(GuiNodeData? node)
        {
            if (node?.Properties == null) return DefaultAppearance;
            if (!node.Properties.TryGetValue(AppearanceProperty, out string? value)
                || string.IsNullOrWhiteSpace(value))
            {
                return DefaultAppearance;
            }
            return string.Equals(value, "Own", StringComparison.OrdinalIgnoreCase) ? "Own" : DefaultAppearance;
        }

        /// <summary>实例是否选择「外观自持」（<c>.comc</c> 的 theme/font 在实例内生效）。</summary>
        public static bool IsOwnAppearance(GuiNodeData? node)
            => string.Equals(GetAppearance(node), "Own", StringComparison.OrdinalIgnoreCase);

        /// <summary>写入实例外观来源；空/<c>Inherit</c>/非法值 = 删除键（默认值不进资产）。</summary>
        public static void SetAppearance(GuiNodeData node, string? value)
        {
            if (node == null) return;
            bool own = string.Equals(value, "Own", StringComparison.OrdinalIgnoreCase);
            if (!own)
            {
                node.Properties?.Remove(AppearanceProperty);
                if (node.Properties != null && node.Properties.Count == 0) node.Properties = null;
                return;
            }
            node.Properties ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            node.Properties[AppearanceProperty] = "Own";
        }

        /// <summary>缩放策略候选（schema 下拉与构建共用同一份）。</summary>
        public static readonly string[] ScalePolicies =
        {
            nameof(GuiScaleMode.Stretch), nameof(GuiScaleMode.Fit), nameof(GuiScaleMode.None),
        };

        /// <summary>
        /// 读取实例缩放策略：缺键/空/非法一律回退 <see cref="GuiScaleMode.Stretch"/>
        /// （★ 不能用 <see cref="GuiDesignTransform.ParseMode"/>：它对非法值返回 None，
        /// 会把坏数据静默变成「1:1 不缩放」）。
        /// </summary>
        public static GuiScaleMode GetScalePolicy(GuiNodeData? node)
        {
            if (node?.Properties == null) return GuiScaleMode.Stretch;
            if (!node.Properties.TryGetValue(ScalePolicyProperty, out string? value)
                || string.IsNullOrWhiteSpace(value))
            {
                return GuiScaleMode.Stretch;
            }
            return Enum.TryParse(value, ignoreCase: true, out GuiScaleMode policy)
                   && Enum.IsDefined(typeof(GuiScaleMode), policy)
                ? policy
                : GuiScaleMode.Stretch;
        }

        /// <summary>写入实例缩放策略；空/<c>Stretch</c>/非法值 = 删除键（默认值不进资产）。</summary>
        public static void SetScalePolicy(GuiNodeData node, string? policy)
        {
            if (node == null) return;
            // ★ 与 GetScalePolicy 对称：非法值归一为 Stretch，不能用 ParseMode（它把非法值当 None）。
            GuiScaleMode parsed = Enum.TryParse(policy, ignoreCase: true, out GuiScaleMode mode)
                                  && Enum.IsDefined(typeof(GuiScaleMode), mode)
                ? mode
                : GuiScaleMode.Stretch;
            bool isDefault = string.IsNullOrWhiteSpace(policy) || parsed == GuiScaleMode.Stretch;
            if (isDefault)
            {
                node.Properties?.Remove(ScalePolicyProperty);
                if (node.Properties != null && node.Properties.Count == 0) node.Properties = null;
                return;
            }
            node.Properties ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            node.Properties[ScalePolicyProperty] = parsed.ToString();
        }

        /// <summary>
        /// 实例内容缩放变换（实例设计空间内：模板设计尺寸 → 实例矩形）。
        /// <list type="bullet">
        /// <item><c>Stretch</c>：两轴各自缩放，无偏移（默认）；</item>
        /// <item><c>Fit</c>：等比缩放取 min，再在实例矩形内居中（保宽高比）；</item>
        /// <item><c>None</c>：1:1，内容贴实例左上角（可溢出，交给实例容器裁剪）。</item>
        /// </list>
        /// <para>★ 纯函数（不碰控件/设备），ConsoleVerify 可直接断言。</para>
        /// </summary>
        public static GuiDesignTransform ComputeInstanceTransform(GuiNodeData? instance,
            int templateWidth, int templateHeight)
        {
            if (instance == null) return GuiDesignTransform.Identity;
            int instanceWidth = Math.Max(1, instance.Width);
            int instanceHeight = Math.Max(1, instance.Height);
            int width = Math.Max(1, templateWidth);
            int height = Math.Max(1, templateHeight);
            GuiScaleMode policy = GetScalePolicy(instance);
            if (policy == GuiScaleMode.None) return GuiDesignTransform.Identity;
            if (policy == GuiScaleMode.Fit)
            {
                float scale = MathF.Min(instanceWidth / (float)width, instanceHeight / (float)height);
                return new GuiDesignTransform(scale, scale,
                    (instanceWidth - width * scale) * 0.5f,
                    (instanceHeight - height * scale) * 0.5f);
            }
            return new GuiDesignTransform(instanceWidth / (float)width, instanceHeight / (float)height);
        }

        /// <summary>是否组合控件实例节点。</summary>
        public static bool IsTemplateInstance(GuiNodeData? node)
            => node != null && string.Equals(node.Type, NodeType, StringComparison.Ordinal);

        /// <summary>读取实例引用的组合控件名（已 canonical；未设置返回 null）。</summary>
        public static string? GetTemplateName(GuiNodeData? node)
        {
            if (node?.Properties == null) return null;
            if (!node.Properties.TryGetValue(TemplateProperty, out string? value)) return null;
            string normalized = NormalizeTemplateName(value);
            return normalized.Length == 0 ? null : normalized;
        }

        /// <summary>写入组合控件名；空值 = 删除属性（空实例）。</summary>
        public static void SetTemplateName(GuiNodeData node, string? templateName)
        {
            if (node == null) return;
            string normalized = NormalizeTemplateName(templateName);
            if (normalized.Length == 0)
            {
                node.Properties?.Remove(TemplateProperty);
                if (node.Properties != null && node.Properties.Count == 0) node.Properties = null;
                return;
            }
            node.Properties ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            node.Properties[TemplateProperty] = normalized;
        }

        /// <summary>
        /// 组合控件资产名 canonical 化：去空白、<c>\</c>→<c>/</c>、去前导 <c>./</c>/<c>/</c>、
        /// 去尾部 <c>.comc</c>；旧 <c>.gui</c>/<c>.gui.json</c> 引用也归一化以便迁移。
        /// </summary>
        public static string NormalizeTemplateName(string? templateName)
        {
            if (string.IsNullOrWhiteSpace(templateName)) return string.Empty;
            string value = templateName.Trim().Replace('\\', '/');
            while (value.StartsWith("./", StringComparison.Ordinal)) value = value[2..];
            value = value.TrimStart('/');
            if (value.EndsWith(GuiTreeSerializer.CompositeFileExtension, StringComparison.OrdinalIgnoreCase))
                value = value[..^GuiTreeSerializer.CompositeFileExtension.Length];
            else if (value.EndsWith(".gui.json", StringComparison.OrdinalIgnoreCase))
                value = value[..^9]; // 旧档引用迁移：.gui 模板名 → canonical
            else if (value.EndsWith(".gui", StringComparison.OrdinalIgnoreCase))
                value = value[..^4];
            return value.TrimEnd('/');
        }

        /// <summary>
        /// 组合控件查找候选：canonical → canonical.comc。
        /// 资产名（Content 相对路径去扩展名）是首选；.comc 后缀仅作容错。
        /// </summary>
        public static IReadOnlyList<string> NameCandidates(string? templateName)
        {
            string canonical = NormalizeTemplateName(templateName);
            if (canonical.Length == 0) return Array.Empty<string>();
            return new[] { canonical, canonical + GuiTreeSerializer.CompositeFileExtension };
        }

        /// <summary>
        /// 把实例覆盖补丁应用到**模板克隆树**（必须在 <c>BakeCompositeClone</c> 之前调用：
        /// 此时名字还没有 <c>实例名/</c> 前缀，补丁值是模板设计坐标，会随实例比例一起缩放）。
        /// <para>同一 target 允许多条，按顺序叠加（后写覆盖同字段）。</para>
        /// <para>★ 只改克隆，绝不写回 <c>.comc</c> 资产。</para>
        /// </summary>
        public static void ApplyOverrides(GuiNodeData? templateRoot, IReadOnlyList<GuiNodeOverride>? overrides,
            string? instanceName, string templateName, List<string>? warnings)
        {
            if (templateRoot == null || overrides == null || overrides.Count == 0) return;
            var index = new Dictionary<string, GuiNodeData>(StringComparer.Ordinal);
            var parents = new Dictionary<GuiNodeData, GuiNodeData?>();
            index[RootOverrideTarget] = templateRoot;
            parents[templateRoot] = null;
            IndexOverrideTargets(templateRoot, string.Empty, index, parents);

            foreach (GuiNodeOverride patch in overrides)
            {
                if (patch == null) continue;
                string path = NormalizeOverridePath(patch.Target);
                if (path.Length == 0) continue;
                if (!index.TryGetValue(path, out GuiNodeData? node))
                {
                    warnings?.Add($"[GUI] 组合实例「{instanceName}」的覆盖目标「{path}」" +
                                  $"在模板《{templateName}》中不存在（已忽略）。");
                    continue;
                }
                if (patch.Removed == true)
                {
                    GuiNodeData? parent = parents[node];
                    if (parent == null)
                    {
                        warnings?.Add($"[GUI] 组合实例「{instanceName}」的覆盖不能删除模板根" +
                                      $"（模板《{templateName}》，已忽略）。");
                        continue;
                    }
                    parent.Children?.Remove(node);
                    continue;
                }
                ApplyOverrideFields(node, patch);
            }
        }

        /// <summary>
        /// 覆盖补丁的内容指纹（活预览/编辑器判断「要不要重建」）。
        /// <para>★ 只比较条数会漏掉「改文本/改坐标但条数不变」；这里把每个字段都混进哈希，
        /// 代价是几十次整数运算（无分配），每帧调用也没有压力。</para>
        /// </summary>
        public static int OverridesSignature(GuiNodeData? node)
        {
            if (node?.Overrides == null || node.Overrides.Count == 0) return 0;
            unchecked
            {
                int hash = 17;
                foreach (GuiNodeOverride patch in node.Overrides)
                {
                    if (patch == null) continue;
                    hash = Mix(hash, patch.Target);
                    hash = Mix(hash, patch.Removed == true ? 1 : 0);
                    hash = Mix(hash, patch.X?.GetHashCode() ?? 0);
                    hash = Mix(hash, patch.Y?.GetHashCode() ?? 0);
                    hash = Mix(hash, patch.Width?.GetHashCode() ?? 0);
                    hash = Mix(hash, patch.Height?.GetHashCode() ?? 0);
                    hash = Mix(hash, patch.Visible.HasValue ? (patch.Visible.Value ? 2 : 3) : 0);
                    hash = Mix(hash, patch.Enabled.HasValue ? (patch.Enabled.Value ? 2 : 3) : 0);
                    hash = Mix(hash,
                        patch.InputTransparent.HasValue ? (patch.InputTransparent.Value ? 2 : 3) : 0);
                    hash = Mix(hash, patch.FontSize?.GetHashCode() ?? 0);
                    hash = Mix(hash, patch.Text);
                    hash = Mix(hash, patch.ToolTip);
                    hash = Mix(hash, patch.BackgroundColor);
                    hash = Mix(hash, patch.Anchor);
                    hash = Mix(hash, patch.Font);
                    hash = MixDictionary(hash, patch.Properties);
                    hash = MixDictionary(hash, patch.Events);
                }
                return hash;
            }
        }

        private static int Mix(int hash, string? value)
            => value == null ? Mix(hash, 0) : Mix(hash, value.GetHashCode(StringComparison.Ordinal));

        private static int Mix(int hash, int value) => unchecked(hash * 31 + value);

        private static int MixDictionary(int hash, Dictionary<string, string>? map)
        {
            if (map == null || map.Count == 0) return Mix(hash, 0);
            int result = Mix(hash, map.Count);
            foreach (KeyValuePair<string, string> pair in map)
            {
                result = Mix(result, pair.Key);
                result = Mix(result, pair.Value);
            }
            return result;
        }

        /// <summary>
        /// 按覆盖路径在模板里找节点（<c>.</c> = 根；其余按 <see cref="GuiNodeData.Name"/> 逐段匹配，先序第一处）。
        /// <para>与 <see cref="ApplyOverrides"/> 同一套路径语义：编辑器目标选择器、失效扫描、构建都读这一份。</para>
        /// </summary>
        public static GuiNodeData? FindTemplateNode(GuiNodeData? templateRoot, string? path)
        {
            if (templateRoot == null) return null;
            string normalized = NormalizeOverridePath(path);
            if (normalized.Length == 0) return null;
            if (normalized == RootOverrideTarget) return templateRoot;
            GuiNodeData? node = templateRoot;
            foreach (string segment in normalized.Split('/'))
            {
                if (segment.Length == 0) continue;
                GuiNodeData? next = null;
                foreach (GuiNodeData child in node.Children ?? new List<GuiNodeData>())
                {
                    if (!string.Equals(child.Name, segment, StringComparison.Ordinal)) continue;
                    next = child;
                    break;
                }
                node = next;
                if (node == null) return null;
            }
            return node;
        }

        /// <summary>归一化覆盖目标：去空白、<c>\</c>→<c>/</c>、折叠重复分隔符、去首尾 <c>/</c>。</summary>
        public static string NormalizeOverridePath(string? target)
        {
            if (string.IsNullOrWhiteSpace(target)) return string.Empty;
            string value = target!.Trim().Replace('\\', '/');
            if (value == RootOverrideTarget) return value;
            var segments = new List<string>();
            foreach (string raw in value.Split('/'))
            {
                string segment = raw.Trim();
                if (segment.Length > 0) segments.Add(segment);
            }
            return string.Join("/", segments);
        }

        private static void IndexOverrideTargets(GuiNodeData node, string prefix,
            Dictionary<string, GuiNodeData> index, Dictionary<GuiNodeData, GuiNodeData?> parents)
        {
            foreach (GuiNodeData child in node.Children ?? new List<GuiNodeData>())
            {
                string path = prefix.Length == 0 ? child.Name : prefix + "/" + child.Name;
                // 同名节点只在首个出现处登记（手改资产可能出现重名，按前序第一处匹配最可预期）。
                index.TryAdd(path, child);
                parents[child] = node;
                IndexOverrideTargets(child, path, index, parents);
            }
        }

        private static void ApplyOverrideFields(GuiNodeData node, GuiNodeOverride patch)
        {
            if (patch.X.HasValue) node.X = patch.X.Value;
            if (patch.Y.HasValue) node.Y = patch.Y.Value;
            if (patch.Width.HasValue) node.Width = Math.Max(1, patch.Width.Value);
            if (patch.Height.HasValue) node.Height = Math.Max(1, patch.Height.Value);
            if (patch.Visible.HasValue) node.Visible = patch.Visible.Value;
            if (patch.Enabled.HasValue) node.Enabled = patch.Enabled.Value;
            if (patch.InputTransparent.HasValue) node.InputTransparent = patch.InputTransparent.Value;
            if (patch.FontSize.HasValue) node.FontSize = MathF.Max(0f, patch.FontSize.Value);
            if (patch.Text != null) node.Text = patch.Text;
            if (patch.ToolTip != null) node.ToolTip = patch.ToolTip;
            if (patch.BackgroundColor != null) node.BackgroundColor = patch.BackgroundColor;
            if (patch.Anchor != null)
                node.Anchor = string.IsNullOrWhiteSpace(patch.Anchor) ? null : patch.Anchor.Trim();
            if (patch.Font != null)
                node.Font = string.IsNullOrWhiteSpace(patch.Font) ? null : patch.Font.Trim();
            node.Properties = PatchDictionary(node.Properties, patch.Properties, StringComparer.OrdinalIgnoreCase);
            node.Events = PatchDictionary(node.Events, patch.Events, StringComparer.Ordinal);
        }

        /// <summary>字典补丁：非空值写入、空串删键；结果为空表时置 null（不写空对象）。</summary>
        private static Dictionary<string, string>? PatchDictionary(Dictionary<string, string>? current,
            Dictionary<string, string>? patch, StringComparer comparer)
        {
            if (patch == null || patch.Count == 0) return current;
            var next = current == null
                ? new Dictionary<string, string>(comparer)
                : new Dictionary<string, string>(current, comparer);
            foreach (KeyValuePair<string, string> pair in patch)
            {
                if (string.IsNullOrWhiteSpace(pair.Key)) continue;
                if (string.IsNullOrEmpty(pair.Value)) next.Remove(pair.Key);
                else next[pair.Key] = pair.Value;
            }
            return next.Count == 0 ? null : next;
        }
    }

    /// <summary>组合控件文本提供者：按候选名返回 <c>.comc</c> JSON；找不到/读取失败返回 null。</summary>
    public delegate string? GuiTemplateTextProvider(string templateName);

    /// <summary>
    /// 组合控件解析器：canonical 名 → <see cref="GuiTreeAsset"/>；同一次构建内缓存。
    /// <para>
    /// ★ 每次活预览/运行时构建都新建一个解析器（.comc 保存后下一次重建自然读到新文件），
    /// 不做进程级静态缓存，避免「保存了组合控件但实例还是旧的」。
    /// </para>
    /// </summary>
    public sealed class GuiTemplateResolver
    {
        private readonly GuiTemplateTextProvider _provider;
        private readonly Dictionary<string, GuiTreeAsset?> _cache =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>创建解析器。</summary>
        public GuiTemplateResolver(GuiTemplateTextProvider provider)
            => _provider = provider ?? throw new ArgumentNullException(nameof(provider));

        /// <summary>
        /// 解析模板；失败返回 null 并写警告（缓存失败结果，避免同一次构建反复 IO）。
        /// </summary>
        public GuiTreeAsset? Resolve(string? templateName, List<string>? warnings = null)
        {
            string canonical = GuiComposite.NormalizeTemplateName(templateName);
            if (canonical.Length == 0) return null;
            if (_cache.TryGetValue(canonical, out GuiTreeAsset? cached)) return cached;

            string? text = null;
            Exception? lastError = null;
            foreach (string candidate in GuiComposite.NameCandidates(canonical))
            {
                try
                {
                    text = _provider(candidate);
                    if (!string.IsNullOrWhiteSpace(text)) break;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                _cache[canonical] = null;
                string reason = lastError == null ? "不存在" : $"{lastError.GetType().Name}: {lastError.Message}";
                warnings?.Add($"[GUI] 组合控件《{canonical}》{reason}。");
                return null;
            }

            var localWarnings = new List<string>();
            GuiTreeAsset? asset = GuiTreeSerializer.FromJson(text!, localWarnings,
                GuiAssetKind.CompositeControl);
            _cache[canonical] = asset;
            if (asset == null)
            {
                string detail = localWarnings.Count > 0 ? localWarnings[0] : "解析失败";
                warnings?.Add($"[GUI] 组合控件《{canonical}》解析失败：{detail}");
            }
            return asset;
        }

        /// <summary>清空缓存（运行时热重载/编辑器显式刷新用）。</summary>
        public void Clear() => _cache.Clear();
    }
}
