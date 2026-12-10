using System;
using ImGuiNET;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 「另存为模板」对话框（普通窗口，不锁 ImGui 输入 —— 与「添加节点」同款）。
    /// <para>
    /// 只收集三件事：资产名（相对 Content，默认 <c>Templates/&lt;节点名&gt;</c>）、描述、
    /// 是否用实例替换原节点。真正的写盘/替换在 <see cref="EditorApp.SaveNodeAsTemplate"/>。
    /// </para>
    /// </summary>
    internal static class NodeTemplateDialog
    {
        private const string WindowTitle = "另存为模板";

        /// <summary>绘制对话框。由 <c>EditorUi</c> 在 Draw 末尾调用一次。</summary>
        public static void Draw(EditorApp app)
        {
            if (!app.ShowSaveTemplateDialog) return;

            var flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse;
            if (app.IsSelfCheck)
            {
                ImGuiNET.ImGui.SetNextWindowDockID(0, ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowPos(new System.Numerics.Vector2(336f, 108f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(460f, 240f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowFocus();
            }
            else
            {
                flags |= ImGuiWindowFlags.AlwaysAutoResize;
            }

            bool open = true;
            if (!ImGuiNET.ImGui.Begin(WindowTitle, ref open, flags))
            {
                ImGuiNET.ImGui.End();   // Begin 已提交，提前 return 必须配对 End
                if (!open) app.ShowSaveTemplateDialog = false;
                return;
            }
            try
            {
                ImGuiNET.ImGui.TextDisabled("模板保存在工程 Content 下；实例可在多个场景重复使用。");
                ImGuiNET.ImGui.Separator();

                string assetName = app.TemplateDialogAssetName;
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                if (ImGuiNET.ImGui.InputText("##tplName", ref assetName, 200))
                    app.TemplateDialogAssetName = assetName;
                ImGuiNET.ImGui.TextDisabled("资产名（相对 Content，自动补 .sntpl）");

                string description = app.TemplateDialogDescription;
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                if (ImGuiNET.ImGui.InputTextMultiline("##tplDesc", ref description, 400,
                        new System.Numerics.Vector2(0f, 54f)))
                    app.TemplateDialogDescription = description;

                bool replace = app.TemplateDialogReplaceOriginal;
                if (ImGuiNET.ImGui.Checkbox("保存后用模板实例替换原节点（可撤销）", ref replace))
                    app.TemplateDialogReplaceOriginal = replace;
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("替换会把原节点的位置/旋转/缩放写成实例覆盖，视觉上不跳动。\n不勾选则原节点保持不变，模板只是被保存下来。");

                if (app.TemplateDialogError.Length > 0)
                {
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.95f, 0.45f, 0.35f, 1f),
                        app.TemplateDialogError);
                }

                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.Button("保存模板", new System.Numerics.Vector2(120f, 0f)))
                {
                    string? saved = app.SaveNodeAsTemplate(app.TemplateDialogNodeGuid,
                        app.TemplateDialogAssetName, app.TemplateDialogDescription,
                        app.TemplateDialogReplaceOriginal);
                    if (saved != null)
                    {
                        app.ShowSaveTemplateDialog = false;
                        app.TemplateDialogError = string.Empty;
                    }
                    else
                    {
                        app.TemplateDialogError = "保存失败：" + app.LastTemplateMessage;
                    }
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("取消", new System.Numerics.Vector2(80f, 0f)))
                {
                    app.ShowSaveTemplateDialog = false;
                    app.TemplateDialogError = string.Empty;
                }
            }
            finally
            {
                ImGuiNET.ImGui.End();
            }
        }
    }
}
