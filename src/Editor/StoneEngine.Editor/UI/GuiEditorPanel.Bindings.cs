using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Gui;
using StoneEngine.GUI;
using StoneEngine.Nodes;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 控件「数据绑定」编辑（单向：场景组件 <c>[SceneProperty]</c> → <c>text</c>/schema 属性）。
    /// <para>
    /// ★ 只编辑 <see cref="GuiNodeData.Bindings"/>；整张表通过
    /// <see cref="GuiEditSession.EditBindings"/> 入撤销栈（一条命令 = 一次增删改，Do/Undo 各存深拷贝）。
    /// </para>
    /// <para>
    /// ★ 源选择器是**独立窗口**（本项目铁律：非阻塞对话框禁用 <c>BeginPopupModal</c>，会锁死 ImGui 输入）。
    /// </para>
    /// </summary>
    public sealed partial class GuiEditorPanel
    {
        private static readonly System.Numerics.Vector4 BindingWarnColor = new(1f, 0.45f, 0.35f, 1f);
        private static readonly System.Numerics.Vector4 BindingOkColor = new(0.55f, 0.85f, 0.55f, 1f);

        // 源选择器状态（窗口跨帧存活，所以要记「给哪个节点的第几条」）。
        private bool _bindingPickerOpen;
        private GuiNodeData? _bindingPickerNode;
        private int _bindingPickerIndex = -1;
        private string _bindingPickerSearch = string.Empty;

        /// <summary>绑定栏（检查器第四个折叠区）。</summary>
        private void DrawBindings(GuiNodeData node)
        {
            List<GuiBinding> bindings = node.Bindings ?? new List<GuiBinding>();
            Node? owner = _app.GuiPreview.EventOwner?.Invoke();
            bool hasContext = owner != null;

            ImGuiNET.ImGui.TextDisabled("单向：场景组件属性 → 控件。值不落盘，运行时每帧解析。");
            if (!hasContext)
            {
                ImGuiNET.ImGui.TextDisabled("无场景上下文：组合控件/独立资产编辑器不能选择绑定源；");
                ImGuiNET.ImGui.TextDisabled("请在场景里选中挂载界面的节点，进入「编辑界面」后再绑定。");
            }

            IReadOnlyList<(string Key, string Label, bool IsText)> targets =
                GuiBindableTargets.For(node.Type);
            if (targets.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("该控件类型没有可绑定目标。");
                return;
            }

            if (hasContext)
            {
                if (ImGuiNET.ImGui.Button("添加绑定…", new System.Numerics.Vector2(-1f, 0f)))
                {
                    string defaultTarget = PickFreeTarget(node, targets);
                    if (defaultTarget.Length == 0)
                    {
                        _session.Status = "该控件的可绑定目标都已被占用。";
                    }
                    else
                    {
                        _session.EditBindings(node, list => list.Add(new GuiBinding
                        {
                            Target = defaultTarget,
                            Path = string.Empty,
                        }), "添加数据绑定");
                    }
                }
            }

            if (bindings.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("还没有绑定。点「添加绑定…」，再给该行选源。");
                return;
            }

            for (int i = 0; i < bindings.Count; i++)
            {
                // 列表在编辑中可能被替换（EditBindings 会克隆），所以每轮重新取。
                List<GuiBinding> current = node.Bindings ?? new List<GuiBinding>();
                if (i >= current.Count) break;
                GuiBinding binding = current[i];
                ImGuiNET.ImGui.PushID("gui_binding_" + i);
                try
                {
                    DrawBindingRow(node, binding, i, targets, owner, hasContext);
                }
                finally
                {
                    ImGuiNET.ImGui.PopID();
                }
            }
        }

        private void DrawBindingRow(GuiNodeData node, GuiBinding binding, int index,
            IReadOnlyList<(string Key, string Label, bool IsText)> targets, Node? owner, bool hasContext)
        {
            // ① 目标
            string targetLabel = binding.Target.Length == 0
                ? "（未选目标）"
                : GuiBindableTargets.Label(node.Type, binding.Target);
            ImGuiNET.ImGui.SetNextItemWidth(-92f);
            if (ImGuiNET.ImGui.BeginCombo("##binding_target", targetLabel))
            {
                foreach ((string key, string label, bool _) in targets)
                {
                    bool used = IsTargetUsedElsewhere(node, key, index);
                    bool selected = string.Equals(key, binding.Target, StringComparison.OrdinalIgnoreCase);
                    if (ImGuiNET.ImGui.Selectable(label + (used ? "（已被占用）" : string.Empty) + "###bt_" + key,
                            selected) && !used)
                    {
                        int at = index;
                        _session.EditBindings(node, list =>
                        {
                            if (at < list.Count) list[at].Target = key;
                        }, "修改绑定目标");
                    }
                }
                ImGuiNET.ImGui.EndCombo();
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("选择源…"))
            {
                if (!hasContext)
                {
                    _session.Status = "无场景上下文，不能选择绑定源。";
                }
                else
                {
                    _bindingPickerOpen = true;
                    _bindingPickerNode = node;
                    _bindingPickerIndex = index;
                    _bindingPickerSearch = string.Empty;
                }
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("✕"))
            {
                int at = index;
                _session.EditBindings(node, list =>
                {
                    if (at < list.Count) list.RemoveAt(at);
                }, "删除数据绑定");
                return;
            }

            // ② 源 + 现场解析状态
            if (string.IsNullOrWhiteSpace(binding.Path))
            {
                ImGuiNET.ImGui.TextDisabled("    （未选择源）");
                return;
            }
            ImGuiNET.ImGui.TextDisabled("    " + binding.Path);
            if (!hasContext) return;
            if (!GuiBindingPath.TryParse(binding.Path, out GuiBindingPath? path, out string? pathError)
                || path == null)
            {
                ImGuiNET.ImGui.TextColored(BindingWarnColor, "    ⚠ " + (pathError ?? "路径非法"));
                return;
            }
            if (!GuiBindingSources.Current.TryResolve(owner, path, out object? value, out string? error))
            {
                ImGuiNET.ImGui.TextColored(BindingWarnColor, "    ⚠ " + (error ?? "源不可用"));
                return;
            }
            if (!GuiBindingValueFormat.TryFormat(value, binding.Format, out string text, out string? formatError))
            {
                if (formatError != null) ImGuiNET.ImGui.TextColored(BindingWarnColor, "    ⚠ " + formatError);
                else ImGuiNET.ImGui.TextDisabled("    （源暂无值）");
                return;
            }
            ImGuiNET.ImGui.TextColored(BindingOkColor, "    → " + text);
            ImGuiNET.ImGui.Spacing();
        }

        private static bool IsTargetUsedElsewhere(GuiNodeData node, string target, int selfIndex)
        {
            List<GuiBinding>? list = node.Bindings;
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (i == selfIndex) continue;
                if (string.Equals(list[i]?.Target, target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string PickFreeTarget(GuiNodeData node,
            IReadOnlyList<(string Key, string Label, bool IsText)> targets)
        {
            foreach ((string key, _, _) in targets)
            {
                if (!GuiBindings.IsTargetBound(node, key)) return key;
            }
            return string.Empty;
        }

        // ------------------------------------------------------------------
        // 源选择器（独立窗口）
        // ------------------------------------------------------------------
        private void DrawBindingSourcePicker()
        {
            if (!_bindingPickerOpen || _bindingPickerNode == null) return;
            bool open = _bindingPickerOpen;
            ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(540f, 580f),
                ImGuiNET.ImGuiCond.FirstUseEver);
            if (!ImGuiNET.ImGui.Begin("选择绑定源###gui_binding_source_picker", ref open))
            {
                _bindingPickerOpen = open;
                ImGuiNET.ImGui.End();
                return;
            }
            try
            {
                Node? owner = _app.GuiPreview.EventOwner?.Invoke();
                if (owner == null)
                {
                    ImGuiNET.ImGui.TextColored(BindingWarnColor, "无场景上下文：先选中挂载界面的节点并进入编辑界面。");
                    return;
                }
                ImGuiNET.ImGui.TextDisabled("源：场景节点的组件 [SceneProperty] 属性（绝对路径）。");
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                ImGuiNET.ImGui.InputTextWithHint("##binding_src_search", "搜索 节点/组件/属性…",
                    ref _bindingPickerSearch, 64);
                ImGuiNET.ImGui.Separator();
                Node root = owner;
                while (root.Parent != null) root = root.Parent;
                DrawBindingSourceNode(root, root, 0);
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) _bindingPickerOpen = false;
            }
        }

        private void DrawBindingSourceNode(Node node, Node root, int depth)
        {
            string search = _bindingPickerSearch.Trim();
            bool subtreeHit = NodeSubtreeMatches(node, search);
            if (search.Length > 0 && !subtreeHit) return;

            string label = node.Name + "  (" + node.GetType().Name + ")";
            bool open = ImGuiNET.ImGui.TreeNodeEx(label + "###bindnode_" + node.Guid,
                depth == 0 ? ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen : ImGuiNET.ImGuiTreeNodeFlags.None);
            if (!open) return;
            try
            {
                // 组件 → 属性
                for (int i = 0; i < node.Components.Count; i++)
                {
                    IComponent component = node.Components[i];
                    Type type = component.GetType();
                    string compLabel = type.Name;
                    if (search.Length > 0
                        && compLabel.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0
                        && node.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0
                        && !AnyPropertyMatches(type, search))
                    {
                        continue;
                    }
                    if (!ImGuiNET.ImGui.TreeNodeEx(compLabel + "###bindcomp_" + node.Guid + "_" + i))
                        continue;
                    try
                    {
                        foreach (ScenePropertyInfo info in ScenePropertyReflection.GetProperties(type))
                        {
                            if (!info.CanReadEffective) continue;
                            string propLabel = info.Label ?? info.Name;
                            if (search.Length > 0
                                && propLabel.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0
                                && info.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                                continue;
                            string text = propLabel;
                            if (!string.Equals(propLabel, info.Name, StringComparison.Ordinal))
                                text += "  (" + info.Name + ")";
                            if (!ImGuiNET.ImGui.Selectable(text + "###bindprop_" + node.Guid + "_" + i + "_" + info.Name))
                                continue;
                            List<string> segments = BuildNodeSegments(node, root);
                            PickBindingSource(GuiBindingPath.Format(true, segments, type.FullName!, info.Name));
                        }
                    }
                    finally
                    {
                        ImGuiNET.ImGui.TreePop();
                    }
                }
                foreach (Node child in node.Children) DrawBindingSourceNode(child, root, depth + 1);
            }
            finally
            {
                ImGuiNET.ImGui.TreePop();
            }
        }

        private static bool AnyPropertyMatches(Type type, string search)
        {
            foreach (ScenePropertyInfo info in ScenePropertyReflection.GetProperties(type))
            {
                if (!info.CanReadEffective) continue;
                if ((info.Label ?? string.Empty).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || info.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool NodeSubtreeMatches(Node node, string search)
        {
            if (search.Length == 0) return true;
            if (node.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            for (int i = 0; i < node.Components.Count; i++)
            {
                Type type = node.Components[i].GetType();
                if (type.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (AnyPropertyMatches(type, search)) return true;
            }
            foreach (Node child in node.Children)
            {
                if (NodeSubtreeMatches(child, search)) return true;
            }
            return false;
        }

        /// <summary>从根到该节点的名字段（根自己不带 —— 与 <c>Node.GetPath()</c> 语义一致）。</summary>
        private static List<string> BuildNodeSegments(Node node, Node root)
        {
            var segments = new List<string>();
            Node? current = node;
            while (current != null && !ReferenceEquals(current, root))
            {
                segments.Add(current.Name);
                current = current.Parent;
            }
            segments.Reverse();
            return segments;
        }

        private void PickBindingSource(string path)
        {
            GuiNodeData? node = _bindingPickerNode;
            int index = _bindingPickerIndex;
            _bindingPickerOpen = false;
            _bindingPickerNode = null;
            _bindingPickerIndex = -1;
            if (node == null || index < 0) return;
            _session.EditBindings(node, list =>
            {
                if (index < list.Count) list[index].Path = path;
            }, "修改绑定源");
            _session.Status = "绑定源：" + path;
        }
    }
}
