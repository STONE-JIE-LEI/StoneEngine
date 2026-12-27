using System;
using System.Collections.Generic;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 一个「属性列表面板」的注册定义：把同一语义组（如灯光的所有阴影参数）收进可折叠面板。
    /// 面板由 <see cref="PropertyGroupRegistry"/> 统一规划，Inspector 等面板只负责按计划渲染；
    /// 新增分组只需注册定义，不再在各组件面板里写专属折叠区块。
    /// </summary>
    public sealed class PropertyGroupDefinition
    {
        private readonly Func<Type?, string, ScenePropertyInfo, bool> _match;

        public PropertyGroupDefinition(
            string key,
            string title,
            Func<Type?, string, ScenePropertyInfo, bool> match,
            bool defaultOpen = false,
            int minCount = 2)
        {
            Key = string.IsNullOrWhiteSpace(key) ? throw new ArgumentException("key required", nameof(key)) : key;
            Title = string.IsNullOrWhiteSpace(title) ? throw new ArgumentException("title required", nameof(title)) : title;
            _match = match ?? throw new ArgumentNullException(nameof(match));
            DefaultOpen = defaultOpen;
            MinCount = Math.Max(1, minCount);
        }

        public string Key { get; }
        public string Title { get; }
        public bool DefaultOpen { get; }
        /// <summary>至少匹配到这么多属性才组面板；不足时按普通属性行展开。</summary>
        public int MinCount { get; }

        public bool Matches(Type? componentType, string componentTypeKey, ScenePropertyInfo info)
            => _match(componentType, componentTypeKey, info);

        /// <summary>按 SceneProperty 的 Category 分组；alsoPropertyNames 可纳入尚未标注 Category 的同类属性。</summary>
        public static PropertyGroupDefinition ByCategory(
            string key, string title, string category, bool defaultOpen = false, int minCount = 2,
            params string[] alsoPropertyNames)
        {
            var extras = new HashSet<string>(alsoPropertyNames ?? Array.Empty<string>(), StringComparer.Ordinal);
            return new PropertyGroupDefinition(
                key, title,
                (_, _, info) => string.Equals(info.Category, category, StringComparison.Ordinal)
                                || extras.Contains(info.Name),
                defaultOpen, minCount);
        }
    }

    /// <summary>已匹配到的一组属性（保持传入属性列表中的原始顺序）。</summary>
    public sealed record PropertyGroupSection(
        PropertyGroupDefinition Definition,
        IReadOnlyList<ScenePropertyInfo> Properties);

    /// <summary>渲染计划项：要么是一个普通属性，要么是一个已注册的属性面板。</summary>
    public readonly record struct PropertyGroupPlanItem(
        ScenePropertyInfo? Single,
        PropertyGroupSection? Group)
    {
        public static PropertyGroupPlanItem OfProperty(ScenePropertyInfo info) => new(info, null);
        public static PropertyGroupPlanItem OfGroup(PropertyGroupSection group) => new(null, group);
    }

    /// <summary>
    /// 属性面板注册表。默认注册「阴影参数」（Category=阴影，或名为 CastsShadow 的同类属性）；
    /// 其它面板可按需 <see cref="Register"/>，规划逻辑与 UI 渲染分离。
    /// </summary>
    public sealed class PropertyGroupRegistry
    {
        private readonly List<PropertyGroupDefinition> _definitions = new();

        public static PropertyGroupRegistry CreateDefault()
        {
            var registry = new PropertyGroupRegistry();
            registry.Register(PropertyGroupDefinition.ByCategory(
                "shadow", "阴影参数", "阴影", defaultOpen: false, minCount: 2,
                alsoPropertyNames: new[] { "CastsShadow" }));
            return registry;
        }

        public void Register(PropertyGroupDefinition definition)
            => _definitions.Add(definition ?? throw new ArgumentNullException(nameof(definition)));

        public IReadOnlyList<PropertyGroupDefinition> Definitions => _definitions;

        /// <summary>
        /// 把已过滤的属性列表排成渲染计划：命中分组且数量达到 MinCount 的属性收进组，
        /// 其余保持原顺序；组面板出现在该组第一个属性原本的位置，不会重复显示组内属性。
        /// </summary>
        public IReadOnlyList<PropertyGroupPlanItem> BuildPlan(
            IReadOnlyList<ScenePropertyInfo> properties, Type? componentType, string componentTypeKey)
        {
            if (properties == null || properties.Count == 0)
                return Array.Empty<PropertyGroupPlanItem>();

            int defCount = _definitions.Count;
            var assigned = new int[properties.Count];
            var counts = new int[defCount];
            for (int i = 0; i < properties.Count; i++)
            {
                assigned[i] = -1;
                for (int d = 0; d < defCount; d++)
                {
                    if (!_definitions[d].Matches(componentType, componentTypeKey, properties[i])) continue;
                    assigned[i] = d;
                    counts[d]++;
                    break;
                }
            }

            var emitted = new bool[defCount];
            var plan = new List<PropertyGroupPlanItem>(properties.Count);
            for (int i = 0; i < properties.Count; i++)
            {
                int d = assigned[i];
                if (d < 0 || counts[d] < _definitions[d].MinCount)
                {
                    plan.Add(PropertyGroupPlanItem.OfProperty(properties[i]));
                    continue;
                }
                if (emitted[d]) continue;
                emitted[d] = true;
                var grouped = new List<ScenePropertyInfo>(counts[d]);
                for (int j = 0; j < properties.Count; j++)
                    if (assigned[j] == d) grouped.Add(properties[j]);
                plan.Add(PropertyGroupPlanItem.OfGroup(
                    new PropertyGroupSection(_definitions[d], grouped)));
            }
            return plan;
        }
    }
}
