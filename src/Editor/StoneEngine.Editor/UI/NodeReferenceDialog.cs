using System;
using ImGuiNET;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 「引用父场景节点」对话框：列出<b>直接父场景</b>里的节点，选一个建引用。
    /// <para>
    /// 引用只在本子场景生效（装载时把目标子树克隆进本场景）；父场景与其它子场景零影响。
    /// </para>
    /// </summary>
    internal static class NodeReferenceDialog
    {
        private const string WindowTitle = "引用父场景节点";

        /// <summary>绘制对话框。由 <see cref="EditorUi"/> 在 Draw 末尾调用一次。</summary>
        public static void Draw(EditorApp app)
        {
            if (!app.ShowNodeReferenceDialog) return;

            var flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse;
            if (app.IsSelfCheck)
            {
                ImGuiNET.ImGui.SetNextWindowDockID(0, ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowPos(new System.Numerics.Vector2(360f, 140f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(420f, 320f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowFocus();
            }
            else
            {
                flags |= ImGuiWindowFlags.AlwaysAutoResize;
            }

            bool open = true;
            if (!ImGuiNET.ImGui.Begin(WindowTitle, ref open, flags))
            {
                ImGuiNET.ImGui.End();
                if (!open) app.ShowNodeReferenceDialog = false;
                return;
            }
            try
            {
                ImGuiNET.ImGui.TextDisabled("引用的是直接父场景里的节点；只在本子场景生效。");
                string filter = app.NodeReferenceFilter;
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                if (ImGuiNET.ImGui.InputTextWithHint("##nrf", "筛选节点名…", ref filter, 120))
                    app.NodeReferenceFilter = filter;
                ImGuiNET.ImGui.Separator();

                var candidates = app.EnumerateNodeReferenceCandidates();
                if (candidates.Count == 0)
                    ImGuiNET.ImGui.TextDisabled("（父场景里没有可引用的节点）");

                float listHeight = MathF.Max(80f, ImGuiNET.ImGui.GetContentRegionAvail().Y - 46f);
                ImGuiNET.ImGui.BeginChild("##nrf_list", new System.Numerics.Vector2(0f, listHeight));
                try
                {
                    foreach (var candidate in candidates)
                    {
                        if (filter.Length > 0
                            && candidate.Label.IndexOf(filter.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        string label = candidate.Label + (candidate.IsTemplateInstance ? "  [模板]" : "");
                        if (ImGuiNET.ImGui.Selectable(label))
                        {
                            app.CreateNodeReference(candidate.Guid);
                            app.ShowNodeReferenceDialog = false;
                        }
                        if (ImGuiNET.ImGui.IsItemHovered())
                            ImGuiNET.ImGui.SetTooltip("Guid " + candidate.Guid.ToString()[..8]);
                    }
                }
                finally
                {
                    ImGuiNET.ImGui.EndChild();
                }

                if (ImGuiNET.ImGui.Button("取消", new System.Numerics.Vector2(90f, 0f)))
                    app.ShowNodeReferenceDialog = false;
            }
            finally
            {
                ImGuiNET.ImGui.End();
            }
        }
    }
}
