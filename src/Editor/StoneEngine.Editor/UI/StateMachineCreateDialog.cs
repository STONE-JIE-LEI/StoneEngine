using System;
using System.IO;
using ImGuiNET;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 「新建动画状态机」对话框（<b>名义 modal</b>：独立普通窗口，不锁 ImGui 输入）。
    /// <para>
    /// 询问两件事：<b>名称</b>（不含扩展名）与<b>目录</b>（Content 相对，默认 <c>statemachines</c>），
    /// 并实时预览最终路径与冲突校验。
    /// </para>
    /// <para>
    /// ★ <b>首次保存才真正落盘</b>：本对话框只解析路径并把内存文档交给编辑器；
    /// 用户第一次点「保存」时才写入 <c>.asm</c>——因此"建了又取消"不会在工程里留下空资产。
    /// </para>
    /// <para>
    /// 路径解析（<see cref="TryResolvePath"/> / <see cref="SuggestName"/>）是<b>纯函数</b>，
    /// 刻意保持 <c>public</c> 以便无窗口验证（<c>tools/StoneEngine.ConsoleVerify</c>）。
    /// </para>
    /// </summary>
    public static class StateMachineCreateDialog
    {
        /// <summary>默认目录（Content 相对）。</summary>
        public const string DefaultDirectory = "statemachines";

        /// <summary>资产扩展名。</summary>
        public const string Extension = ".asm";

        private const string WindowTitle = "新建动画状态机";

        /// <summary>请求打开对话框（菜单入口调用；行内只置请求，窗口由 <c>EditorUi.Draw</c> 末尾统一绘制）。</summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="contentDir">当前工程 Content 目录（用于建议名去重；可为空）。</param>
        public static void Request(EditorApp app, string? contentDir)
        {
            app.NewStateMachineNameBuffer = SuggestName(contentDir, DefaultDirectory);
            app.NewStateMachineDirBuffer = DefaultDirectory;
            app.ShowNewStateMachineDialog = true;
        }

        /// <summary>
        /// 建议名：<c>StateMachine1</c> / <c>2</c> / …（跳过目录中已存在的 <c>.asm</c>）。
        /// </summary>
        /// <param name="contentDir">Content 目录（可为空 ⇒ 恒返回 1）。</param>
        /// <param name="directory">Content 相对目录。</param>
        public static string SuggestName(string? contentDir, string directory)
        {
            const string prefix = "StateMachine";
            if (string.IsNullOrWhiteSpace(contentDir)) return prefix + "1";
            string dir = Path.Combine(contentDir, NormalizeDirectory(directory));
            for (int n = 1; n < 10000; n++)
            {
                if (!File.Exists(Path.Combine(dir, prefix + n + Extension))) return prefix + n.ToString();
            }
            return prefix + "1";
        }

        /// <summary>目录文本规范化：统一分隔符、去首尾斜杠、去空白。</summary>
        /// <param name="directory">原始文本（可为空 ⇒ 空串 = Content 根）。</param>
        public static string NormalizeDirectory(string? directory)
            => (directory ?? string.Empty).Replace('\\', '/').Trim().Trim('/');

        /// <summary>
        /// <b>解析最终路径（纯函数）</b>：校验名称 / 目录合法性 + 目标文件是否已存在。
        /// </summary>
        /// <param name="contentDir">Content 目录（绝对路径）。</param>
        /// <param name="directory">Content 相对目录（可为空 = 根）。</param>
        /// <param name="name">资产名（不含扩展名）。</param>
        /// <param name="path">最终 .asm 绝对路径。</param>
        /// <param name="error">失败原因（成功时为空）。</param>
        /// <returns>合法返回 true。</returns>
        public static bool TryResolvePath(string? contentDir, string? directory, string? name,
            out string path, out string error)
        {
            path = string.Empty;
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(contentDir))
            {
                error = "尚未打开工程（没有 Content 目录）";
                return false;
            }

            string trimmed = (name ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                error = "请填写名称";
                return false;
            }
            if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || trimmed.Contains('/') || trimmed.Contains('\\'))
            {
                error = "名称不能包含路径分隔符或非法字符";
                return false;
            }
            if (trimmed is "." or "..")
            {
                error = "名称不能是 . 或 ..";
                return false;
            }

            string dir = NormalizeDirectory(directory);
            string root = Path.GetFullPath(contentDir);
            string full = Path.GetFullPath(Path.Combine(root, dir, trimmed + Extension));

            // 目录不得逃出 Content（"../../" 之类）
            string rootWithSep = root.EndsWith(Path.DirectorySeparatorChar)
                ? root : root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                error = "目录不能超出工程 Content 范围";
                return false;
            }
            if (File.Exists(full))
            {
                error = "同名文件已存在（换一个名称，或从「内容」面板打开它）";
                return false;
            }

            path = full;
            return true;
        }

        /// <summary>对话框绘制（由 <c>EditorUi</c> 在 Draw 末尾调用一次；普通窗口，非 ImGui modal）。</summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="create">创建回调（参数：名称、Content 相对目录）。</param>
        public static void Draw(EditorApp app, Action<string, string> create)
        {
            if (!app.ShowNewStateMachineDialog) return;

            const ImGuiWindowFlags flags = ImGuiWindowFlags.AlwaysAutoResize
                                         | ImGuiWindowFlags.NoDocking
                                         | ImGuiWindowFlags.NoCollapse;
            bool open = true;
            if (!ImGuiNET.ImGui.Begin(WindowTitle, ref open, flags))
            {
                ImGuiNET.ImGui.End();                        // 折叠时 Begin 返回 false，仍需配对 End
                if (!open) app.ShowNewStateMachineDialog = false;
                return;
            }

            try
            {
                string? contentDir = app.Project?.ContentDir;
                ImGuiNET.ImGui.TextDisabled($"保存到：{contentDir ?? "（未打开工程）"}");
                ImGuiNET.ImGui.Separator();

                ImGuiNET.ImGui.TextUnformatted("名称");
                ImGuiNET.ImGui.SetNextItemWidth(340f);
                bool submit = ImGuiNET.ImGui.InputTextWithHint("##sm_name", "StateMachine1",
                    ref app.NewStateMachineNameBuffer, 128, ImGuiInputTextFlags.EnterReturnsTrue);

                ImGuiNET.ImGui.TextUnformatted("目录（Content 相对）");
                ImGuiNET.ImGui.SetNextItemWidth(340f);
                ImGuiNET.ImGui.InputTextWithHint("##sm_dir", DefaultDirectory,
                    ref app.NewStateMachineDirBuffer, 256);
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip($"相对工程 Content 目录；留空 = 放在 Content 根。默认 {DefaultDirectory}");

                ImGuiNET.ImGui.Spacing();

                bool valid = TryResolvePath(contentDir, app.NewStateMachineDirBuffer,
                    app.NewStateMachineNameBuffer, out string path, out string error);

                // 路径预览 / 校验提示（先算后画，避免"按钮能点但路径非法"）
                if (valid)
                {
                    ImGuiNET.ImGui.TextDisabled($"将创建（首次保存时写入）：");
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.6f, 0.85f, 0.6f, 1f));
                    ImGuiNET.ImGui.TextWrapped(path);
                    ImGuiNET.ImGui.PopStyleColor();
                    ImGuiNET.ImGui.TextDisabled("提示：点「保存」后才真正生成文件；未保存关闭不会留下空资产");
                }
                else
                {
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.95f, 0.6f, 0.4f, 1f));
                    ImGuiNET.ImGui.TextWrapped(error);
                    ImGuiNET.ImGui.PopStyleColor();
                }

                ImGuiNET.ImGui.Spacing();
                bool confirmed = false;
                ImGuiNET.ImGui.BeginDisabled(!valid);
                if (ImGuiNET.ImGui.Button("确定") || (submit && valid)) confirmed = true;
                ImGuiNET.ImGui.EndDisabled();
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("取消")) app.ShowNewStateMachineDialog = false;

                if (confirmed)
                {
                    string name = app.NewStateMachineNameBuffer.Trim();
                    string dir = NormalizeDirectory(app.NewStateMachineDirBuffer);
                    app.ShowNewStateMachineDialog = false;
                    create(name, dir);
                    return;
                }
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) app.ShowNewStateMachineDialog = false;   // × 关闭 → 同步开关
            }
        }
    }
}
