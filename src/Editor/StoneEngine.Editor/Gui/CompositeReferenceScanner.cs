using System;
using System.Collections.Generic;
using StoneEngine.GUI;

namespace StoneEngine.Editor.Gui
{
    /// <summary>组合控件引用问题类型。</summary>
    public enum CompositeReferenceIssueKind
    {
        /// <summary>实例引用的 <c>.comc</c> 不存在，或实例根本没设置模板。</summary>
        MissingTemplate,
        /// <summary>覆盖目标在模板里找不到（模板改了控件名或删了控件，旧补丁成了死路径）。</summary>
        StaleOverrideTarget,
    }

    /// <summary>
    /// 一处组合控件引用问题（只描述事实，不含修复动作）。
    /// </summary>
    /// <param name="Kind">问题类型。</param>
    /// <param name="AssetName">资产名（Catalog 名，如 <c>ui/Main</c>）。</param>
    /// <param name="AssetUri">资产文件绝对路径。</param>
    /// <param name="NodePath">实例在资产树里的路径（用于人工定位）。</param>
    /// <param name="InstanceName">实例节点名。</param>
    /// <param name="Template">实例引用的模板 canonical 名（缺失时即缺的那个；未设置时为空串）。</param>
    /// <param name="OverrideTarget">失效覆盖的目标路径（仅 <see cref="CompositeReferenceIssueKind.StaleOverrideTarget"/>）。</param>
    /// <param name="Detail">中文说明。</param>
    public sealed record CompositeReferenceIssue(
        CompositeReferenceIssueKind Kind,
        string AssetName,
        string AssetUri,
        string NodePath,
        string InstanceName,
        string Template,
        string? OverrideTarget,
        string Detail);

    /// <summary>
    /// 组合控件引用扫描（纯函数：只吃资产树 + 模板解析委托，不碰文件/目录，供 CV 直接断言）。
    /// <para>
    /// 两类问题：① <c>properties.template</c> 解析不到（模板被改名/删除，或压根没设置）；
    /// ② <c>overrides[].target</c> 在模板里不存在（模板内控件改名后，补丁成了死路径）。
    /// </para>
    /// <para>★ 只扫描**同一份资产内**的实例；嵌套 `.comc` 里的实例由它自己的那次扫描负责。</para>
    /// </summary>
    public static class CompositeReferenceScanner
    {
        /// <summary>扫描一份资产的全部实例引用问题。</summary>
        /// <param name="asset">资产（null/无根返回空）。</param>
        /// <param name="assetName">Catalog 资产名。</param>
        /// <param name="assetUri">资产文件路径。</param>
        /// <param name="resolveTemplate">模板名 → 模板资产（找不到返回 null）。</param>
        public static List<CompositeReferenceIssue> Scan(GuiTreeAsset? asset, string assetName, string assetUri,
            Func<string, GuiTreeAsset?>? resolveTemplate)
        {
            var issues = new List<CompositeReferenceIssue>();
            if (asset?.Root == null) return issues;
            Walk(asset.Root, string.Empty, assetName, assetUri, resolveTemplate, issues);
            return issues;
        }

        private static void Walk(GuiNodeData node, string parentPath, string assetName, string assetUri,
            Func<string, GuiTreeAsset?>? resolveTemplate, List<CompositeReferenceIssue> issues)
        {
            string path = parentPath.Length == 0 ? node.Name : parentPath + "/" + node.Name;
            if (GuiComposite.IsTemplateInstance(node))
            {
                string? template = GuiComposite.GetTemplateName(node);
                if (template == null)
                {
                    issues.Add(new CompositeReferenceIssue(CompositeReferenceIssueKind.MissingTemplate,
                        assetName, assetUri, path, node.Name, string.Empty, null,
                        "实例未设置模板（properties.template 为空）"));
                }
                else
                {
                    GuiTreeAsset? resolved = resolveTemplate?.Invoke(template);
                    if (resolved?.Root == null)
                    {
                        issues.Add(new CompositeReferenceIssue(CompositeReferenceIssueKind.MissingTemplate,
                            assetName, assetUri, path, node.Name, template, null,
                            "模板不存在：" + template));
                    }
                    else if (node.Overrides is { Count: > 0 })
                    {
                        foreach (GuiNodeOverride patch in node.Overrides)
                        {
                            if (patch == null) continue;
                            if (GuiComposite.FindTemplateNode(resolved.Root, patch.Target) != null) continue;
                            issues.Add(new CompositeReferenceIssue(
                                CompositeReferenceIssueKind.StaleOverrideTarget,
                                assetName, assetUri, path, node.Name, template, patch.Target,
                                $"覆盖目标在模板《{template}》里不存在：{patch.Target}"));
                        }
                    }
                }
            }
            foreach (GuiNodeData child in node.Children ?? new List<GuiNodeData>())
            {
                Walk(child, path, assetName, assetUri, resolveTemplate, issues);
            }
        }

        /// <summary>把问题按「类型 + 模板」聚合成组（对话框按组显示，一条替换动作修一组）。</summary>
        public static List<(CompositeReferenceIssueKind Kind, string Template, List<CompositeReferenceIssue> Items)>
            Group(IEnumerable<CompositeReferenceIssue> issues)
        {
            var order = new List<(CompositeReferenceIssueKind, string)>();
            var map = new Dictionary<(CompositeReferenceIssueKind, string), List<CompositeReferenceIssue>>();
            foreach (CompositeReferenceIssue issue in issues)
            {
                var key = (issue.Kind, issue.Template ?? string.Empty);
                if (!map.TryGetValue(key, out List<CompositeReferenceIssue>? list))
                {
                    map[key] = list = new List<CompositeReferenceIssue>();
                    order.Add(key);
                }
                list.Add(issue);
            }
            var groups = new List<(CompositeReferenceIssueKind, string, List<CompositeReferenceIssue>)>();
            foreach ((CompositeReferenceIssueKind kind, string template) in order)
                groups.Add((kind, template, map[(kind, template)]));
            return groups;
        }
    }
}
