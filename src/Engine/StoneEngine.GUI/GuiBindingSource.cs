using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Components;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 绑定源解析器：把 <see cref="GuiBindingPath"/> 变成值。
    /// <para>★ 宿主可替换实现（<see cref="GuiBindingSources.Provider"/>），形态对齐
    /// <c>GuiThemes.ThemeTextProvider</c> / <c>GuiFonts.FontBytesProvider</c>；
    /// 默认实现是 <see cref="DefaultGuiBindingSource"/>（组件 <c>[SceneProperty]</c> + 脚本 <c>[ScriptField]</c>）。</para>
    /// </summary>
    public interface IGuiBindingSourceProvider
    {
        /// <summary>解析路径 → 值对象；失败返回 false 并给中文原因（**不允许抛**）。</summary>
        /// <param name="owner">挂载节点（<c>UIDesktop</c> 所在节点）；相对路径以它为基准。</param>
        /// <param name="path">已解析的路径。</param>
        /// <param name="value">源值（可能是 null —— 表示"暂无值"，调用方应跳过写入）。</param>
        /// <param name="error">失败原因（成功时为 null）。</param>
        bool TryResolve(Node? owner, GuiBindingPath path, out object? value, out string? error);
    }

    /// <summary>绑定源解析器的全局注入点。</summary>
    public static class GuiBindingSources
    {
        /// <summary>可替换解析器；null = 用内置组合解析器（组件属性 + 脚本 [ScriptField] 字段）。</summary>
        public static IGuiBindingSourceProvider? Provider { get; set; }

        /// <summary>当前生效的解析器。</summary>
        public static IGuiBindingSourceProvider Current => Provider ?? DefaultGuiBindingSource.Instance;
    }

    /// <summary>
    /// 内置默认组合解析器：按 <see cref="GuiBindingPath.Kind"/> 把组件属性路径交给
    /// <see cref="SceneComponentBindingSource"/>，脚本字段路径交给 <see cref="ScriptBindingSource"/>。
    /// </summary>
    public sealed class DefaultGuiBindingSource : IGuiBindingSourceProvider
    {
        /// <summary>进程级单例。</summary>
        public static readonly DefaultGuiBindingSource Instance = new();

        private readonly ScriptBindingSource _scripts;

        /// <summary>使用默认脚本解析器。</summary>
        public DefaultGuiBindingSource() : this(null) { }

        internal DefaultGuiBindingSource(ScriptBindingSource? scripts)
            => _scripts = scripts ?? ScriptBindingSource.Instance;

        /// <inheritdoc/>
        public bool TryResolve(Node? owner, GuiBindingPath path, out object? value, out string? error)
        {
            if (path == null)
            {
                value = null;
                error = "路径为空";
                return false;
            }
            if (path.Kind != GuiBindingSourceKind.ComponentProperty)
                return _scripts.TryResolve(owner, path, out value, out error);
            return SceneComponentBindingSource.Instance.TryResolve(owner, path, out value, out error);
        }
    }

    /// <summary>
    /// 默认解析器：<b>场景节点的组件 <c>[SceneProperty]</c> 属性</b>。
    /// <para>
    /// 路径规则见 <see cref="GuiBindingPath"/>；组件键先按 <c>Type.FullName</c> 精确匹配，
    /// 再按 <c>Type.Name</c>（忽略大小写，多命中视为歧义并要求写全名）。
    /// </para>
    /// <para>
    /// ★ 编辑期也成立：组件在 <c>EditorScene</c> 里是装配的（脚本才不装配），所以编辑器视口能实时求值。
    /// </para>
    /// </summary>
    public sealed class SceneComponentBindingSource : IGuiBindingSourceProvider
    {
        /// <summary>进程级单例（无状态，只读反射缓存）。</summary>
        public static readonly SceneComponentBindingSource Instance = new();

        /// <inheritdoc/>
        public bool TryResolve(Node? owner, GuiBindingPath path, out object? value, out string? error)
        {
            value = null;
            error = null;
            if (path.Kind != GuiBindingSourceKind.ComponentProperty)
            {
                error = "非组件属性路径（请通过 GuiBindingSources.Current 解析）";
                return false;
            }
            if (owner == null)
            {
                error = "没有挂载节点（无场景上下文）";
                return false;
            }

            Node? node = path.Absolute ? TopRoot(owner) : owner;
            if (node == null)
            {
                error = "找不到场景根节点";
                return false;
            }
            foreach (string segment in path.Nodes)
            {
                Node? child = FindChild(node, segment);
                if (child == null)
                {
                    error = $"节点不存在：{segment}";
                    return false;
                }
                node = child;
            }

            if (!TryFindComponent(node, path.ComponentKey, out IComponent? component, out error)) return false;

            ScenePropertyInfo? info = GuiBindingReflection.Find(component!.GetType(), path.PropertyName);
            if (info == null)
            {
                error = $"属性不存在或不可读：{path.PropertyName}";
                return false;
            }
            value = ScenePropertyReflection.GetValue(component, info);
            return true;
        }

        internal static Node? TopRoot(Node node)
        {
            Node current = node;
            while (current.Parent != null) current = current.Parent;
            return current;
        }

        internal static Node? FindChild(Node parent, string name)
        {
            NodeCollection children = parent.Children;
            for (int i = 0; i < children.Count; i++)
            {
                Node child = children[i];
                if (string.Equals(child.Name, name, StringComparison.Ordinal)) return child;
            }
            return null;
        }

        /// <summary>组件查找：全名精确优先；短名多命中视为歧义。</summary>
        private static bool TryFindComponent(Node node, string key, out IComponent? component, out string? error)
        {
            component = null;
            error = null;
            IComponent? shortMatch = null;
            int shortMatches = 0;
            ComponentCollection all = node.Components;
            // ★ 索引遍历（不用 foreach）：集合在遍历期变更会抛。
            for (int i = 0; i < all.Count; i++)
            {
                IComponent candidate = all[i];
                Type type = candidate.GetType();
                if (string.Equals(type.FullName, key, StringComparison.Ordinal))
                {
                    component = candidate;
                    return true;
                }
                if (!string.Equals(type.Name, key, StringComparison.OrdinalIgnoreCase)) continue;
                shortMatch = candidate;
                shortMatches++;
            }
            if (shortMatches == 1 && shortMatch != null)
            {
                component = shortMatch;
                return true;
            }
            if (shortMatches > 1)
            {
                error = $"组件名不唯一：{key}（请写全名）";
                return false;
            }
            error = $"组件不存在：{key}";
            return false;
        }
    }

    /// <summary>
    /// 组件属性反射缓存：<c>(组件类型, 属性名)</c> → <see cref="ScenePropertyInfo"/>。
    /// <para>
    /// ★ 只缓存**元数据**，不缓存值、也不缓存组件实例：热重载会换程序集与实例，
    /// 每帧仍按当前实例的类型重新查表；<see cref="Clear"/> 由构建入口调用以防膨胀。
    /// </para>
    /// </summary>
    public static class GuiBindingReflection
    {
        private static readonly Dictionary<Type, Dictionary<string, ScenePropertyInfo>> Cache = new();

        /// <summary>查属性元数据（只返回可读的；找不到返回 null）。</summary>
        public static ScenePropertyInfo? Find(Type? componentType, string? propertyName)
        {
            if (componentType == null || string.IsNullOrWhiteSpace(propertyName)) return null;
            if (!Cache.TryGetValue(componentType, out Dictionary<string, ScenePropertyInfo>? map))
            {
                map = new Dictionary<string, ScenePropertyInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (ScenePropertyInfo info in ScenePropertyReflection.GetProperties(componentType))
                {
                    if (!info.CanReadEffective) continue;
                    map[info.Name] = info;
                }
                Cache[componentType] = map;
            }
            return map.TryGetValue(propertyName!, out ScenePropertyInfo? found) ? found : null;
        }

        /// <summary>清空缓存（场景重建/热重载后调用，防旧程序集的 Type 身份滞留）。</summary>
        public static void Clear() => Cache.Clear();
    }

    /// <summary>
    /// 源值 → 目标字符串（与 <see cref="GuiPropertySchema"/> 的字符串协议对齐）。
    /// <para>★ 全程 <see cref="CultureInfo.InvariantCulture"/>：资产值语义不能随系统区域变化
    /// （德语区的小数点是逗号，会直接把 "12.5" 写成 "12,5"）。</para>
    /// </summary>
    public static class GuiBindingValueFormat
    {
        /// <summary>
        /// 格式化。返回 false 时：<paramref name="error"/> 为 null = **值为空，静默跳过**；
        /// 非 null = 真正失败（类型不支持/格式串非法）。
        /// </summary>
        public static bool TryFormat(object? value, string? format, out string text, out string? error)
        {
            text = string.Empty;
            error = null;
            if (value == null) return false; // 暂无值：不写、不算错

            string raw;
            switch (value)
            {
                case string s:
                    raw = s;
                    break;
                case bool b:
                    raw = b ? "true" : "false";
                    break;
                case int or uint or long or ulong or short or ushort or byte or sbyte:
                    raw = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
                    break;
                case float f:
                    raw = GuiPropertySchema.FormatFloat(f);
                    break;
                case double d:
                    raw = ((float)d).ToString("0.###", CultureInfo.InvariantCulture);
                    break;
                case decimal m:
                    raw = ((float)m).ToString("0.###", CultureInfo.InvariantCulture);
                    break;
                case Enum e:
                    raw = e.ToString();
                    break;
                case Color color:
                    raw = GuiColors.Format(color);
                    break;
                case Vector2 v2:
                    raw = Inv(v2.X) + "," + Inv(v2.Y);
                    break;
                case Vector3 v3:
                    raw = Inv(v3.X) + "," + Inv(v3.Y) + "," + Inv(v3.Z);
                    break;
                case Point point:
                    raw = point.X.ToString(CultureInfo.InvariantCulture) + "," +
                          point.Y.ToString(CultureInfo.InvariantCulture);
                    break;
                case Rectangle rect:
                    raw = rect.X.ToString(CultureInfo.InvariantCulture) + "," +
                          rect.Y.ToString(CultureInfo.InvariantCulture) + "," +
                          rect.Width.ToString(CultureInfo.InvariantCulture) + "," +
                          rect.Height.ToString(CultureInfo.InvariantCulture);
                    break;
                default:
                    error = $"不支持的源类型：{value.GetType().Name}";
                    return false;
            }

            if (string.IsNullOrEmpty(format))
            {
                text = raw;
                return true;
            }
            try
            {
                // ★ 格式串要拿**原始值**（数值才是 IFormattable）；否则 {0:0.##} 作用在字符串上等于没格式化。
                object argument = value is IFormattable ? value : raw;
                text = string.Format(CultureInfo.InvariantCulture, format, argument);
                return true;
            }
            catch (FormatException ex)
            {
                error = $"格式串非法：{ex.Message}";
                return false;
            }
        }

        private static string Inv(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
