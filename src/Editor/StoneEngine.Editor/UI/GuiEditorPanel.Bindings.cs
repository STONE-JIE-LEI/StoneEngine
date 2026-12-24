using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Gui;
using StoneEngine.GUI;
using StoneEngine.Nodes;
using StoneEngine.Script;
using StoneEngine.Script.API;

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

            if (!hasContext)
                ImGuiNET.ImGui.TextDisabled("无场景上下文，无法绑定");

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
                ImGuiNET.ImGui.TextDisabled("无绑定");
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
            if (!GuiBindingPath.TryParse(binding.Path, out GuiBindingPath? path, out string? pathError)
                || path == null)
            {
                ImGuiNET.ImGui.TextColored(BindingWarnColor, "    ⚠ " + (pathError ?? "路径非法"));
                return;
            }
            if (!hasContext && path.Kind != GuiBindingSourceKind.GlobalScriptField) return;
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
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                ImGuiNET.ImGui.InputTextWithHint("##binding_src_search", "搜索 节点/组件/属性/脚本/字段…",
                    ref _bindingPickerSearch, 128);
                ImGuiNET.ImGui.Separator();

                // 全局脚本不依赖场景节点，直接列在列表顶部；节点组件属性 / ScriptComponent 变量在下方场景树中展开。
                DrawGlobalScriptBindingSources();

                Node? owner = _app.GuiPreview.EventOwner?.Invoke();
                if (owner == null)
                {
                    ImGuiNET.ImGui.TextColored(BindingWarnColor, "无场景上下文（仅全局脚本可绑定）");
                    return;
                }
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

        /// <summary>选择器顶部：全局脚本 → [ScriptField] 变量列表（点击即绑定到当前目标）。</summary>
        private void DrawGlobalScriptBindingSources()
        {
            string search = _bindingPickerSearch.Trim();
            var types = new List<Type>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Type type in Scripts.GlobalScriptTypes)
            {
                if (type?.FullName != null && seen.Add(type.FullName)) types.Add(type);
            }
            // 兜底：程序集尚未就绪但宿主仍有活实例的过渡期，也能列出实例上的字段。
            foreach (StoneEngine.Script.API.Script script in Scripts.GlobalScripts)
            {
                Type type = script.GetType();
                if (type.FullName != null && seen.Add(type.FullName)) types.Add(type);
            }
            types.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));

            var matched = new List<(Type Type, List<FieldInfo> Fields)>();
            foreach (Type type in types)
            {
                List<FieldInfo> fields = FilterScriptFields(type, search);
                if (search.Length > 0 && fields.Count == 0) continue;
                matched.Add((type, fields));
            }
            if (matched.Count == 0) return;

            if (!ImGuiNET.ImGui.TreeNodeEx($"全局脚本 ({matched.Count})###bind_global_scripts",
                    ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen))
                return;
            try
            {
                foreach ((Type type, List<FieldInfo> fields) in matched)
                {
                    string fullName = type.FullName ?? type.Name;
                    bool scriptOpen = ImGuiNET.ImGui.TreeNodeEx(type.Name + "###bind_gscript_" + fullName);
                    if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip(fullName);
                    if (!scriptOpen) continue;
                    try
                    {
                        if (fields.Count == 0)
                            ImGuiNET.ImGui.TextDisabled("（该全局脚本没有 public [ScriptField] 字段）");
                        foreach (FieldInfo field in fields)
                        {
                            if (!ImGuiNET.ImGui.Selectable(
                                    FormatScriptFieldLabel(field) + "###bind_gfield_" + fullName + "_" + field.Name))
                                continue;
                            PickBindingSource(GuiBindingPath.FormatGlobalScript(fullName, field.Name));
                        }
                    }
                    finally
                    {
                        ImGuiNET.ImGui.TreePop();
                    }
                }
            }
            finally
            {
                ImGuiNET.ImGui.TreePop();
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
                // 组件 → 属性；ScriptComponent 额外展开对应脚本的 [ScriptField] 变量列表
                for (int i = 0; i < node.Components.Count; i++)
                {
                    IComponent component = node.Components[i];
                    Type type = component.GetType();
                    string compLabel = type.Name;
                    string scriptTypeName = (component as ScriptComponent)?.ScriptTypeFullName ?? string.Empty;
                    if (search.Length > 0
                        && compLabel.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0
                        && node.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0
                        && !AnyPropertyMatches(type, search)
                        && !ScriptTypeNameMatches(scriptTypeName, search)
                        && !ScriptFieldsMatch(scriptTypeName, search))
                    {
                        continue;
                    }
                    if (!ImGuiNET.ImGui.TreeNodeEx(compLabel + "###bindcomp_" + node.Guid + "_" + i))
                        continue;
                    try
                    {
                        bool hasScriptFields = false;
                        if (component is ScriptComponent scriptComp)
                            hasScriptFields = DrawNodeScriptFields(scriptComp, node, root, i, search);

                        bool headerWritten = !hasScriptFields;
                        foreach (ScenePropertyInfo info in ScenePropertyReflection.GetProperties(type))
                        {
                            if (!info.CanReadEffective) continue;
                            string propLabel = info.Label ?? info.Name;
                            if (search.Length > 0
                                && propLabel.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0
                                && info.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                                continue;
                            if (!headerWritten)
                            {
                                ImGuiNET.ImGui.TextDisabled("  组件属性：");
                                headerWritten = true;
                            }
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

        /// <summary>在节点 <c>ScriptComponent</c> 节点下展开脚本 [ScriptField] 变量；返回是否画出了变量列表。</summary>
        private bool DrawNodeScriptFields(ScriptComponent scriptComp, Node node, Node root, int compIndex,
            string search)
        {
            string scriptName = scriptComp.ScriptTypeFullName ?? string.Empty;
            if (scriptName.Length == 0)
            {
                if (search.Length == 0) ImGuiNET.ImGui.TextDisabled("  （未选择脚本）");
                return false;
            }

            Type? scriptType = null;
            foreach (Type t in Scripts.BehaviourTypes)
            {
                if (string.Equals(t.FullName, scriptName, StringComparison.Ordinal))
                {
                    scriptType = t;
                    break;
                }
            }
            if (scriptType == null)
            {
                if (search.Length == 0)
                    ImGuiNET.ImGui.TextColored(BindingWarnColor, "  （所选脚本未编译或不存在）");
                return false;
            }

            List<FieldInfo> fields = FilterScriptFields(scriptType, search);
            if (fields.Count == 0)
            {
                if (search.Length == 0) ImGuiNET.ImGui.TextDisabled("  （该脚本没有 public [ScriptField] 字段）");
                return false;
            }

            ImGuiNET.ImGui.TextDisabled("  脚本变量：");
            foreach (FieldInfo field in fields)
            {
                if (!ImGuiNET.ImGui.Selectable(
                        FormatScriptFieldLabel(field) + $"###bind_sfield_{node.Guid}_{compIndex}_{field.Name}"))
                    continue;
                List<string> segments = BuildNodeSegments(node, root);
                PickBindingSource(GuiBindingPath.FormatNodeScript(true, segments, scriptName, field.Name));
            }
            return true;
        }

        private static string FormatScriptFieldLabel(FieldInfo field)
            => $"{field.Name}  ({FriendlyFieldTypeName(field.FieldType)})";

        private static string FriendlyFieldTypeName(Type type)
        {
            Type? underlying = Nullable.GetUnderlyingType(type);
            if (underlying != null) return FriendlyFieldTypeName(underlying) + "?";
            if (type == typeof(float)) return "float";
            if (type == typeof(int)) return "int";
            if (type == typeof(bool)) return "bool";
            if (type == typeof(string)) return "string";
            if (type == typeof(double)) return "double";
            return type.Name;
        }

        private static List<FieldInfo> FilterScriptFields(Type scriptType, string search)
        {
            IReadOnlyList<FieldInfo> all = ScriptFieldReflection.GetFields(scriptType);
            if (search.Length == 0) return all.ToList();
            var result = new List<FieldInfo>();
            foreach (FieldInfo field in all)
            {
                if (field.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                    result.Add(field);
            }
            // 命中脚本类名本身时列出全部变量，便于按脚本名查找后挑选。
            if (result.Count == 0
                && (scriptType.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || (scriptType.FullName?.IndexOf(search, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0))
            {
                result.AddRange(all);
            }
            return result;
        }

        private static bool ScriptTypeNameMatches(string scriptTypeFullName, string search)
            => scriptTypeFullName.Length > 0
               && scriptTypeFullName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool ScriptFieldsMatch(string scriptTypeFullName, string search)
        {
            if (scriptTypeFullName.Length == 0 || search.Length == 0) return false;
            foreach (Type t in Scripts.BehaviourTypes)
            {
                if (string.Equals(t.FullName, scriptTypeFullName, StringComparison.Ordinal))
                    return FilterScriptFields(t, search).Count > 0;
            }
            return false;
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
                if (node.Components[i] is ScriptComponent sc)
                {
                    string scriptName = sc.ScriptTypeFullName ?? string.Empty;
                    if (ScriptTypeNameMatches(scriptName, search) || ScriptFieldsMatch(scriptName, search))
                        return true;
                }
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
