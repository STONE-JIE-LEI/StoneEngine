using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Editor.Gui;
using StoneEngine.GUI;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 「修复组合控件引用」对话框（普通窗口 = 名义 modal，**不锁 ImGui 输入**，也不阻塞主循环）。
    /// <para>
    /// 处理两类问题：模板缺失（改名/删除/未设置）→ 选一个新模板「全部改为」；
    /// 覆盖目标失效（模板内控件改名）→ 只列出位置 + 一键打开资产，**不自动改写**
    /// （目标路径没有可靠的自动映射，硬猜会改错）。
    /// </para>
    /// <para>★ 改写走每个资产自己的 <see cref="GuiEditSession"/>：与手工编辑同源，可撤销、会落盘。</para>
    /// </summary>
    internal static class CompositeReferenceDialog
    {
        private static bool _open;
        private static List<CompositeReferenceIssue> _issues = new();
        private static readonly Dictionary<string, string> Replacements = new(StringComparer.OrdinalIgnoreCase);
        private static string _status = string.Empty;

        /// <summary>对话框是否打开（自检用）。</summary>
        public static bool IsOpen => _open;

        /// <summary>最近一次扫描到的问题（自检用）。</summary>
        public static IReadOnlyList<CompositeReferenceIssue> Issues => _issues;

        /// <summary>打开对话框并立即扫描一次。</summary>
        public static void Request(EditorApp app)
        {
            _issues = app.ScanCompositeReferences().ToList();
            Replacements.Clear();
            _status = _issues.Count == 0 ? "没有发现引用问题。" : string.Empty;
            _open = true;
        }

        /// <summary>重扫（修完一轮后刷新列表）。</summary>
        public static void Rescan(EditorApp app)
        {
            _issues = app.ScanCompositeReferences().ToList();
            _status = _issues.Count == 0 ? "没有发现引用问题。" : string.Empty;
        }

        /// <summary>
        /// 自检：灌两条**假**问题（不碰任何资产），让后续真帧把「缺失模板」与「覆盖失效」两组行都画一遍
        /// —— ImGui 的 ID 栈/Begin-End 配对只有真画一次才暴露。
        /// </summary>
        public static void SelfCheckSeed(string template, string staleTarget)
        {
            _issues = new List<CompositeReferenceIssue>
            {
                new(CompositeReferenceIssueKind.MissingTemplate, "自检/ui/Probe", string.Empty,
                    "Root/Probe", "Probe", template, null, "自检假数据（不写盘）"),
                new(CompositeReferenceIssueKind.StaleOverrideTarget, "自检/ui/Probe", string.Empty,
                    "Root/Probe2", "Probe2", template, staleTarget, "自检假数据（不写盘）"),
            };
            Replacements.Clear();
            _status = "自检假数据（不写盘）";
            _open = true;
        }

        /// <summary>每帧绘制（由 <see cref="EditorUi"/> 调一次）。</summary>
        public static void Draw(EditorApp app)
        {
            if (!_open) return;
            bool open = _open;
            ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(600f, 480f),
                ImGuiNET.ImGuiCond.FirstUseEver);
            if (!ImGuiNET.ImGui.Begin("修复组合控件引用###composite_ref_dialog", ref open,
                    ImGuiNET.ImGuiWindowFlags.NoDocking | ImGuiNET.ImGuiWindowFlags.NoCollapse))
            {
                _open = open;
                ImGuiNET.ImGui.End();
                return;
            }
            try
            {
                int missing = _issues.Count(i => i.Kind == CompositeReferenceIssueKind.MissingTemplate);
                int stale = _issues.Count - missing;
                ImGuiNET.ImGui.TextUnformatted($"扫描到 {_issues.Count} 处问题（模板缺失 {missing} · 覆盖目标失效 {stale}）");
                ImGuiNET.ImGui.TextDisabled("改写在每个资产自己的编辑会话里完成：可撤销、会保存。");
                ImGuiNET.ImGui.Separator();

                var groups = CompositeReferenceScanner.Group(_issues);
                int missingGroupIndex = 0;
                foreach ((CompositeReferenceIssueKind kind, string template, List<CompositeReferenceIssue> items)
                         in groups)
                {
                    if (kind == CompositeReferenceIssueKind.MissingTemplate)
                    {
                        DrawMissingGroup(app, template, items, missingGroupIndex++);
                    }
                    else
                    {
                        DrawStaleGroup(app, template, items);
                    }
                }

                if (_issues.Count == 0)
                    ImGuiNET.ImGui.TextDisabled("没有问题需要处理。");

                ImGuiNET.ImGui.Separator();
                float half = Math.Max(120f, (ImGuiNET.ImGui.GetContentRegionAvail().X - 8f) * 0.5f);
                if (ImGuiNET.ImGui.Button("重新扫描", new System.Numerics.Vector2(half, 0f)))
                {
                    Rescan(app);
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("关闭", new System.Numerics.Vector2(half, 0f))) _open = false;
                if (!string.IsNullOrEmpty(_status))
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.55f, 0.85f, 0.55f, 1f), _status);
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) _open = false;
            }
        }

        private static void DrawMissingGroup(EditorApp app, string template,
            List<CompositeReferenceIssue> items, int index)
        {
            string display = template.Length == 0 ? "（未设置模板）" : template;
            ImGuiNET.ImGui.PushID("miss_" + index);
            ImGuiNET.ImGui.TextUnformatted($"缺失模板：{display}   ·   {items.Count} 处引用");
            foreach (CompositeReferenceIssue issue in items.Take(6))
            {
                ImGuiNET.ImGui.TextDisabled($"    {issue.AssetName} · {issue.NodePath}");
            }
            if (items.Count > 6)
                ImGuiNET.ImGui.TextDisabled($"    …另有 {items.Count - 6} 处");

            IReadOnlyList<CompositeControlInfo> controls = app.CompositeControls;
            Replacements.TryGetValue(template, out string? selected);
            selected ??= string.Empty;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.BeginCombo("##replacement", selected.Length == 0 ? "选择替换目标…" : selected))
            {
                foreach (CompositeControlInfo info in controls)
                {
                    bool isSelected = string.Equals(info.Name, selected, StringComparison.OrdinalIgnoreCase);
                    if (!ImGuiNET.ImGui.Selectable(info.DisplayName + "###rep_" + info.Name, isSelected)) continue;
                    Replacements[template] = info.Name;
                    selected = info.Name;
                }
                if (controls.Count == 0)
                    ImGuiNET.ImGui.TextDisabled("Content 下还没有 .comc 组合控件");
                ImGuiNET.ImGui.EndCombo();
            }
            bool canApply = selected.Length > 0;
            if (!canApply) ImGuiNET.ImGui.BeginDisabled();
            float full = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (ImGuiNET.ImGui.Button("全部改为该目标", new System.Numerics.Vector2(full, 0f)))
            {
                int changed = app.ApplyCompositeReferenceRepair(template, selected, out string message);
                _status = message;
                if (changed > 0) Rescan(app);
            }
            if (!canApply) ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.PopID();
        }

        private static void DrawStaleGroup(EditorApp app, string template, List<CompositeReferenceIssue> items)
        {
            ImGuiNET.ImGui.TextUnformatted($"覆盖目标失效（模板《{template}》）：{items.Count} 处");
            ImGuiNET.ImGui.TextDisabled("模板里已没有该控件名：请到实例检查器的「实例覆盖」里改目标或移除。");
            foreach (CompositeReferenceIssue issue in items.Take(8))
            {
                ImGuiNET.ImGui.PushID("stale_" + issue.AssetUri + "_" + issue.NodePath + "_" + issue.OverrideTarget);
                ImGuiNET.ImGui.TextDisabled(
                    $"    {issue.AssetName} · {issue.InstanceName} · 覆盖 {issue.OverrideTarget}");
                if (ImGuiNET.ImGui.SmallButton("打开该资产"))
                    app.OpenGuiAssetForEdit(issue.AssetUri);
                ImGuiNET.ImGui.PopID();
            }
            if (items.Count > 8)
                ImGuiNET.ImGui.TextDisabled($"    …另有 {items.Count - 8} 处");
            ImGuiNET.ImGui.Separator();
        }
    }
}
