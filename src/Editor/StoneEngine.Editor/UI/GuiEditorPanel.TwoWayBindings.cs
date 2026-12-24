using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// 控件「双向数据源绑定」编辑面板（独立新功能）。
    /// <para>只读写 <see cref="GuiNodeData.TwoWayBindings"/>，绝不触碰旧「数据绑定」（<see cref="GuiNodeData.Bindings"/>）；
    /// 通过 <see cref="GuiEditSession.EditTwoWayBindings"/> 入独立撤销栈。</para>
    /// </summary>
    public sealed partial class GuiEditorPanel
    {
        private static readonly System.Numerics.Vector4 TwWarnColor = new(1f, 0.45f, 0.35f, 1f);
        private static readonly System.Numerics.Vector4 TwOkColor = new(0.55f, 0.85f, 0.55f, 1f);

        private bool _twPickerOpen;
        private GuiNodeData? _twPickerNode;
        private int _twPickerIndex = -1;
        private string _twPickerSearch = string.Empty;

        private static readonly string[] TwModeLabels = { "单向：源 → 控件", "双向：源 ↔ 控件", "反向：控件 → 源" };
        private static readonly string[] TwTriggerLabels = { "默认触发", "即时变更", "失焦/提交" };

        /// <summary>双向数据源绑定折叠区内容。</summary>
        private void DrawTwoWayBindings(GuiNodeData node)
        {
            IReadOnlyList<TwoWayTargetAdapter> targets = TwoWayTargets.For(node.Type);
            if (targets.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("该控件类型暂不支持双向数据源绑定（支持：文本 / 当前值 / 勾选 / 选中索引）。");
                return;
            }

            if (ImGuiNET.ImGui.Button("添加双向绑定…", new System.Numerics.Vector2(-1f, 0f)))
            {
                string free = string.Empty;
                foreach (TwoWayTargetAdapter candidate in targets)
                {
                    bool used = false;
                    if (node.TwoWayBindings != null)
                    {
                        foreach (TwoWayDataBinding b in node.TwoWayBindings)
                            if (string.Equals(b.Target, candidate.Key, StringComparison.OrdinalIgnoreCase))
                                used = true;
                    }
                    if (!used) { free = candidate.Key; break; }
                }
                if (free.Length == 0)
                {
                    _session.Status = "该控件的可绑定目标都已添加了双向绑定。";
                }
                else
                {
                    _session.EditTwoWayBindings(node, list => list.Add(new TwoWayDataBinding
                    {
                        Target = free,
                        Mode = TwoWayBindingMode.TwoWay,
                        Trigger = TwoWayUpdateTrigger.Default,
                    }), "添加双向数据源绑定");
                }
            }

            List<TwoWayDataBinding> list = node.TwoWayBindings ?? new List<TwoWayDataBinding>();
            if (list.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("无双向绑定");
                return;
            }

            Node? owner = _app.GuiPreview.EventOwner?.Invoke();
            for (int i = 0; i < list.Count; i++)
            {
                List<TwoWayDataBinding> current = node.TwoWayBindings ?? new List<TwoWayDataBinding>();
                if (i >= current.Count) break;
                TwoWayDataBinding binding = current[i];
                ImGuiNET.ImGui.PushID("tw_binding_" + i);
                try
                {
                    DrawTwoWayBindingRow(node, binding, i, targets, owner);
                }
                finally
                {
                    ImGuiNET.ImGui.PopID();
                }
            }
        }

        private void DrawTwoWayBindingRow(GuiNodeData node, TwoWayDataBinding binding, int index,
            IReadOnlyList<TwoWayTargetAdapter> targets, Node? owner)
        {
            TwoWayTargetAdapter? adapter = TwoWayTargets.Find(node.Type, binding.Target);
            string targetLabel = adapter?.Label ?? (binding.Target.Length == 0 ? "（未选目标）" : binding.Target);
            ImGuiNET.ImGui.SetNextItemWidth(-92f);
            if (ImGuiNET.ImGui.BeginCombo("##tw_target", targetLabel))
            {
                foreach (TwoWayTargetAdapter candidate in targets)
                {
                    bool used = false;
                    if (node.TwoWayBindings != null)
                    {
                        for (int j = 0; j < node.TwoWayBindings.Count; j++)
                        {
                            if (j == index) continue;
                            if (string.Equals(node.TwoWayBindings[j]?.Target, candidate.Key,
                                    StringComparison.OrdinalIgnoreCase)) used = true;
                        }
                    }
                    bool selected = string.Equals(candidate.Key, binding.Target, StringComparison.OrdinalIgnoreCase);
                    if (ImGuiNET.ImGui.Selectable(candidate.Label + (used ? "（已占用）" : string.Empty) + "###twt_" + candidate.Key,
                            selected) && !used)
                    {
                        int at = index;
                        string key = candidate.Key;
                        _session.EditTwoWayBindings(node, l => { if (at < l.Count) l[at].Target = key; }, "修改双向绑定目标");
                    }
                }
                ImGuiNET.ImGui.EndCombo();
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("选择源…"))
            {
                _twPickerOpen = true;
                _twPickerNode = node;
                _twPickerIndex = index;
                _twPickerSearch = string.Empty;
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("✕"))
            {
                int at = index;
                _session.EditTwoWayBindings(node, l => { if (at < l.Count) l.RemoveAt(at); }, "删除双向数据源绑定");
                return;
            }

            // 方向模式与触发时机
            int modeIndex = (int)binding.Mode;
            ImGuiNET.ImGui.SetNextItemWidth(170f);
            if (ImGuiNET.ImGui.BeginCombo("##tw_mode", TwModeLabels[Math.Clamp(modeIndex, 0, TwModeLabels.Length - 1)]))
            {
                for (int m = 0; m < TwModeLabels.Length; m++)
                {
                    if (ImGuiNET.ImGui.Selectable(TwModeLabels[m] + "###twm_" + m, m == modeIndex))
                    {
                        int at = index;
                        TwoWayBindingMode newMode = (TwoWayBindingMode)m;
                        _session.EditTwoWayBindings(node, l => { if (at < l.Count) l[at].Mode = newMode; }, "修改绑定方向");
                    }
                }
                ImGuiNET.ImGui.EndCombo();
            }
            if (binding.Mode != TwoWayBindingMode.OneWay)
            {
                ImGuiNET.ImGui.SameLine();
                int trigIndex = (int)binding.Trigger;
                ImGuiNET.ImGui.SetNextItemWidth(120f);
                if (ImGuiNET.ImGui.BeginCombo("##tw_trigger",
                        TwTriggerLabels[Math.Clamp(trigIndex, 0, TwTriggerLabels.Length - 1)]))
                {
                    for (int t = 0; t < TwTriggerLabels.Length; t++)
                    {
                        if (ImGuiNET.ImGui.Selectable(TwTriggerLabels[t] + "###twtr_" + t, t == trigIndex))
                        {
                            int at = index;
                            TwoWayUpdateTrigger nt = (TwoWayUpdateTrigger)t;
                            _session.EditTwoWayBindings(node, l => { if (at < l.Count) l[at].Trigger = nt; }, "修改回写触发时机");
                        }
                    }
                    ImGuiNET.ImGui.EndCombo();
                }
            }

            // 线性映射 Scale / Offset（数值目标）
            if (adapter != null && TwoWayValueConverter.IsNumericType(adapter.ValueType))
            {
                double scale = binding.Scale ?? 1.0;
                double offset = binding.Offset ?? 0.0;
                ImGuiNET.ImGui.SetNextItemWidth(100f);
                if (ImGuiNET.ImGui.InputDouble("##tw_scale", ref scale, 0f, 0f, "Scale %.3f"))
                {
                    double v = scale;
                    _session.EditTwoWayBindings(node, l => { if (index < l.Count) l[index].Scale = Math.Abs(v - 1.0) < 1e-12 ? null : v; },
                        "修改映射比例");
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("控件值 = 源值 × Scale + Offset（例：源 0~2.0 流速映射到滑块 0~100，设 Scale=50）");
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(100f);
                if (ImGuiNET.ImGui.InputDouble("##tw_offset", ref offset, 0f, 0f, "Offset %.3f"))
                {
                    double v = offset;
                    _session.EditTwoWayBindings(node, l => { if (index < l.Count) l[index].Offset = Math.Abs(v) < 1e-12 ? null : v; },
                        "修改映射偏移");
                }
            }

            // 源摘要与实时求值预览
            if (string.IsNullOrWhiteSpace(binding.SourceKey) || string.IsNullOrWhiteSpace(binding.Member))
            {
                ImGuiNET.ImGui.TextDisabled("    （未选择源）");
                return;
            }
            ImGuiNET.ImGui.TextDisabled("    " + binding.DescribeSource());

            bool ok = TwoWayDataSources.TryRead(owner, binding, out object? value, out _, out _, out string? error);
            if (!ok)
            {
                ImGuiNET.ImGui.TextColored(TwWarnColor, "    ⚠ " + (error ?? "源不可用"));
                return;
            }
            if (binding.Mode != TwoWayBindingMode.OneWay
                && binding.SourceKind is TwoWaySourceKind.ComponentProperty or TwoWaySourceKind.NodeScriptField
                && TwoWayDataSources.IsDesignTime(owner))
            {
                ImGuiNET.ImGui.TextDisabled("    （场景编辑态仅预览；进入运行态后双向回写生效）");
            }
            if (value == null)
            {
                ImGuiNET.ImGui.TextDisabled("    （源暂无值）");
                return;
            }
            Type targetValueType = adapter?.ValueType ?? value.GetType();
            if (TwoWayValueConverter.TryConvertFromSource(value, targetValueType, binding,
                    out object? converted, out string? convErr) && converted != null)
            {
                string text = converted is IFormattable f
                    ? f.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty
                    : converted.ToString() ?? string.Empty;
                ImGuiNET.ImGui.TextColored(TwOkColor, "    → " + text);
            }
            else if (!string.IsNullOrEmpty(convErr))
            {
                ImGuiNET.ImGui.TextColored(TwWarnColor, "    ⚠ " + convErr);
            }
        }

        // ------------------------------------------------------------------
        // 双向数据源选择器（独立窗口，与旧绑定源选择器完全隔离）
        // ------------------------------------------------------------------
        private void DrawTwoWaySourcePicker()
        {
            if (!_twPickerOpen || _twPickerNode == null) return;
            bool open = _twPickerOpen;
            ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(580f, 620f), ImGuiNET.ImGuiCond.FirstUseEver);
            if (!ImGuiNET.ImGui.Begin("选择双向数据源###gui_two_way_source_picker", ref open))
            {
                _twPickerOpen = open;
                ImGuiNET.ImGui.End();
                return;
            }
            try
            {
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                ImGuiNET.ImGui.InputTextWithHint("##tw_src_search", "搜索 数据源/脚本/字段/属性…",
                    ref _twPickerSearch, 128);
                ImGuiNET.ImGui.Separator();

                DrawTwNamedSources();
                DrawTwGlobalScripts();
                DrawTwSceneSources();
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) _twPickerOpen = false;
            }
        }

        private void DrawTwNamedSources()
        {
            string search = _twPickerSearch.Trim();
            IReadOnlyList<string> names = TwoWayDataSources.RegisteredNames;
            if (names.Count == 0) return;

            if (!ImGuiNET.ImGui.TreeNodeEx($"代码数据源 ({names.Count})###tw_named_root",
                    ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen))
                return;
            try
            {
                foreach (string name in names)
                {
                    if (!TwoWayDataSources.TryGetRegistered(name, out object? inst) || inst == null) continue;
                    IReadOnlyList<TwoWayMemberAccessor> members = FilterTwMembers(
                        TwoWayDataSources.GetObjectMembers(inst.GetType()), search);
                    bool nameHit = name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                        || inst.GetType().Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (search.Length > 0 && members.Count == 0 && !nameHit) continue;
                    if (nameHit && search.Length > 0) members = TwoWayDataSources.GetObjectMembers(inst.GetType());

                    if (!ImGuiNET.ImGui.TreeNodeEx(name + "###tw_named_" + name)) continue;
                    try
                    {
                        if (members.Count == 0) ImGuiNET.ImGui.TextDisabled("（无可读公共成员）");
                        foreach (TwoWayMemberAccessor m in members)
                        {
                            string label = m.Name + "  (" + m.MemberType.Name + (m.CanWrite ? "" : "，只读") + ")";
                            if (!ImGuiNET.ImGui.Selectable(label + "###tw_nm_" + name + "_" + m.Name)) continue;
                            string capturedName = name;
                            string memberName = m.Name;
                            PickTwoWaySource(b =>
                            {
                                b.SourceKind = TwoWaySourceKind.NamedObject;
                                b.SourceKey = capturedName;
                                b.Member = memberName;
                                b.NodePath = string.Empty;
                            });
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

        private void DrawTwGlobalScripts()
        {
            string search = _twPickerSearch.Trim();
            var types = new List<Type>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Type t in Scripts.GlobalScriptTypes)
                if (t?.FullName != null && seen.Add(t.FullName)) types.Add(t);
            foreach (StoneEngine.Script.API.Script script in Scripts.GlobalScripts)
            {
                Type t = script.GetType();
                if (t.FullName != null && seen.Add(t.FullName)) types.Add(t);
            }
            types.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));

            var matched = new List<(Type Type, IReadOnlyList<TwoWayMemberAccessor> Members)>();
            foreach (Type t in types)
            {
                var all = TwoWayDataSources.GetScriptFieldMembers(t);
                IReadOnlyList<TwoWayMemberAccessor> members = FilterTwMembers(all, search);
                bool typeHit = t.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || (t.FullName?.IndexOf(search, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;
                if (search.Length > 0 && members.Count == 0 && !typeHit) continue;
                matched.Add((t, search.Length > 0 && typeHit && members.Count == 0 ? all : members));
            }
            if (matched.Count == 0) return;

            if (!ImGuiNET.ImGui.TreeNodeEx($"全局脚本 ({matched.Count})###tw_global_root",
                    ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen))
                return;
            try
            {
                foreach ((Type type, IReadOnlyList<TwoWayMemberAccessor> members) in matched)
                {
                    string fullName = type.FullName ?? type.Name;
                    if (!ImGuiNET.ImGui.TreeNodeEx(type.Name + "###tw_gs_" + fullName)) continue;
                    try
                    {
                        if (members.Count == 0) ImGuiNET.ImGui.TextDisabled("（无 public [ScriptField] 字段）");
                        foreach (TwoWayMemberAccessor m in members)
                        {
                            string label = m.Name + "  (" + m.MemberType.Name + (m.CanWrite ? "" : "，只读") + ")";
                            if (!ImGuiNET.ImGui.Selectable(label + "###tw_gf_" + fullName + "_" + m.Name)) continue;
                            string capturedType = fullName;
                            string fieldName = m.Name;
                            PickTwoWaySource(b =>
                            {
                                b.SourceKind = TwoWaySourceKind.GlobalScriptField;
                                b.SourceKey = capturedType;
                                b.Member = fieldName;
                                b.NodePath = string.Empty;
                            });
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

        private void DrawTwSceneSources()
        {
            Node? owner = _app.GuiPreview.EventOwner?.Invoke();
            ImGuiNET.ImGui.Separator();
            if (owner == null)
            {
                ImGuiNET.ImGui.TextDisabled("无场景上下文（全局脚本与代码数据源仍可直接绑定）");
                return;
            }
            Node root = owner;
            while (root.Parent != null) root = root.Parent;
            DrawTwoWaySourceNode(root, root, 0, _twPickerSearch.Trim());
        }

        private void DrawTwoWaySourceNode(Node node, Node root, int depth, string search)
        {
            if (search.Length > 0 && !TwNodeSubtreeMatches(node, search)) return;

            string label = node.Name + "  (" + node.GetType().Name + ")";
            bool open = ImGuiNET.ImGui.TreeNodeEx(label + "###tw_node_" + node.Guid,
                depth == 0 ? ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen : ImGuiNET.ImGuiTreeNodeFlags.None);
            if (!open) return;
            try
            {
                for (int i = 0; i < node.Components.Count; i++)
                {
                    IComponent component = node.Components[i];
                    Type type = component.GetType();
                    if (component is ScriptComponent sc)
                    {
                        if (!ImGuiNET.ImGui.TreeNodeEx("ScriptComponent###tw_sc_" + node.Guid + "_" + i)) continue;
                        try
                        {
                            string scriptTypeName = sc.ScriptTypeFullName ?? string.Empty;
                            Type? scriptType = null;
                            foreach (Type bt in Scripts.BehaviourTypes)
                                if (string.Equals(bt.FullName, scriptTypeName, StringComparison.Ordinal))
                                    scriptType = bt;
                            if (scriptType != null)
                            {
                                IReadOnlyList<TwoWayMemberAccessor> fields =
                                    FilterTwMembers(TwoWayDataSources.GetScriptFieldMembers(scriptType), search);
                                foreach (TwoWayMemberAccessor f in fields)
                                {
                                    if (!ImGuiNET.ImGui.Selectable(
                                            f.Name + "  (" + f.MemberType.Name + ")###tw_sf_" + node.Guid + "_" + i + "_" + f.Name))
                                        continue;
                                    List<string> segments = TwNodeSegments(node, root);
                                    PickTwoWaySource(b =>
                                    {
                                        b.SourceKind = TwoWaySourceKind.NodeScriptField;
                                        b.SourceKey = scriptTypeName;
                                        b.Member = f.Name;
                                        b.NodePath = TwoWayNodePath.Format(true, segments);
                                    });
                                }
                                if (fields.Count == 0) ImGuiNET.ImGui.TextDisabled("  （无匹配的 public [ScriptField] 字段）");
                            }
                            else
                            {
                                ImGuiNET.ImGui.TextDisabled(string.IsNullOrEmpty(scriptTypeName)
                                    ? "  （未选择脚本）" : "  （脚本未编译）");
                            }
                        }
                        finally
                        {
                            ImGuiNET.ImGui.TreePop();
                        }
                        continue; // ScriptComponent 自身的属性（Enabled/脚本名）不列为组件值源，避免误绑类名字符串
                    }

                    IReadOnlyList<TwoWayMemberAccessor> props =
                        FilterTwMembers(TwoWayDataSources.GetComponentPropertyMembers(type), search);
                    if (props.Count == 0 && search.Length > 0
                        && type.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0
                        && node.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    if (!ImGuiNET.ImGui.TreeNodeEx(type.Name + "###tw_comp_" + node.Guid + "_" + i)) continue;
                    try
                    {
                        foreach (TwoWayMemberAccessor m in props)
                        {
                            string propText = m.Name + "  (" + m.MemberType.Name + (m.CanWrite ? "" : "，只读") + ")";
                            if (!ImGuiNET.ImGui.Selectable(propText + "###tw_cp_" + node.Guid + "_" + i + "_" + m.Name))
                                continue;
                            List<string> segments = TwNodeSegments(node, root);
                            string fullName = type.FullName ?? type.Name;
                            string propName = m.Name;
                            PickTwoWaySource(b =>
                            {
                                b.SourceKind = TwoWaySourceKind.ComponentProperty;
                                b.SourceKey = fullName;
                                b.Member = propName;
                                b.NodePath = TwoWayNodePath.Format(true, segments);
                            });
                        }
                    }
                    finally
                    {
                        ImGuiNET.ImGui.TreePop();
                    }
                }
                foreach (Node child in node.Children) DrawTwoWaySourceNode(child, root, depth + 1, search);
            }
            finally
            {
                ImGuiNET.ImGui.TreePop();
            }
        }

        private static IReadOnlyList<TwoWayMemberAccessor> FilterTwMembers(
            IReadOnlyList<TwoWayMemberAccessor> all, string search)
        {
            if (search.Length == 0) return all;
            var list = new List<TwoWayMemberAccessor>();
            foreach (TwoWayMemberAccessor m in all)
                if (m.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) list.Add(m);
            return list;
        }

        private static bool TwNodeSubtreeMatches(Node node, string search)
        {
            if (node.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            for (int i = 0; i < node.Components.Count; i++)
            {
                IComponent comp = node.Components[i];
                Type type = comp.GetType();
                if (type.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (TwoWayDataSources.GetComponentPropertyMembers(type).Count > 0)
                {
                    foreach (TwoWayMemberAccessor m in TwoWayDataSources.GetComponentPropertyMembers(type))
                        if (m.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
                if (comp is ScriptComponent sc && !string.IsNullOrEmpty(sc.ScriptTypeFullName))
                {
                    if (sc.ScriptTypeFullName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    foreach (Type bt in Scripts.BehaviourTypes)
                    {
                        if (!string.Equals(bt.FullName, sc.ScriptTypeFullName, StringComparison.Ordinal)) continue;
                        foreach (TwoWayMemberAccessor f in TwoWayDataSources.GetScriptFieldMembers(bt))
                            if (f.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    }
                }
            }
            foreach (Node child in node.Children)
                if (TwNodeSubtreeMatches(child, search)) return true;
            return false;
        }

        private static List<string> TwNodeSegments(Node node, Node root)
        {
            var segments = new List<string>();
            Node? cursor = node;
            while (cursor != null && !ReferenceEquals(cursor, root))
            {
                segments.Add(cursor.Name);
                cursor = cursor.Parent;
            }
            segments.Reverse();
            return segments;
        }

        private void PickTwoWaySource(Action<TwoWayDataBinding> apply)
        {
            GuiNodeData? node = _twPickerNode;
            int index = _twPickerIndex;
            _twPickerOpen = false;
            _twPickerNode = null;
            _twPickerIndex = -1;
            if (node == null || index < 0) return;
            _session.EditTwoWayBindings(node, list =>
            {
                if (index < list.Count) apply(list[index]);
            }, "选择双向数据源");
        }
    }
}
