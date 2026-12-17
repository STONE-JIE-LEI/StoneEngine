using System;
using System.Collections.Generic;
using System.IO;
using ImGuiNET;
using StoneEngine.Editor.Data;
using NumVec2 = System.Numerics.Vector2;
using NumVec4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 编辑器启动入口主页（无工程时占满整窗）：最近项目列表 + 新建/打开工程入口。
    /// <para>
    /// 主页只负责展示与发起动作；实际的新建/打开仍走 <see cref="EditorApp.NewProject"/> /
    /// <see cref="EditorApp.OpenProject"/> / <see cref="EditorApp.OpenRecentProject"/>，
    /// 与菜单入口共用同一套工程加载与最近列表逻辑。
    /// </para>
    /// </summary>
    internal sealed class HomePanel
    {
        private readonly EditorApp _app;

        private static readonly NumVec4 HeaderBg = new(0.095f, 0.105f, 0.125f, 1f);
        private static readonly NumVec4 PanelBg = new(0.085f, 0.095f, 0.115f, 1f);
        private static readonly NumVec4 TitleText = new(0.96f, 0.97f, 0.99f, 1f);
        private static readonly NumVec4 MutedText = new(0.60f, 0.65f, 0.74f, 1f);
        private static readonly NumVec4 AccentText = new(0.45f, 0.72f, 1.0f, 1f);
        private static readonly NumVec4 ErrorText = new(0.95f, 0.45f, 0.40f, 1f);

        private const float HeaderHeight = 112f;
        private const float FooterHeight = 34f;

        public HomePanel(EditorApp app)
        {
            _app = app;
        }

        /// <summary>绘制主页整窗（每帧在 ImGui 帧内调用）。</summary>
        public void Draw()
        {
            bool newRequested = false;
            bool openRequested = false;
            bool clearRequested = false;
            RecentProjectEntry? openRecent = null;
            string? removeRecent = null;

            var io = ImGuiNET.ImGui.GetIO();
            if (!io.WantTextInput)
            {
                if (io.KeyCtrl && !io.KeyAlt && !io.KeyShift && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.O))
                    openRequested = true;
                if (io.KeyCtrl && io.KeyShift && !io.KeyAlt && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.N))
                    newRequested = true;
            }

            NumVec2 display = io.DisplaySize;
            float width = MathF.Max(1f, display.X);
            float height = MathF.Max(1f, display.Y);
            float margin = Math.Clamp(width * 0.04f, 20f, 56f);
            float bodyTop = HeaderHeight + 22f;
            float bodyHeight = MathF.Max(160f, height - bodyTop - FooterHeight);
            float contentWidth = MathF.Max(200f, width - margin * 2f);
            const float gap = 20f;
            float leftWidth = Math.Clamp(contentWidth * 0.32f, 260f, 360f);
            if (leftWidth > contentWidth * 0.5f) leftWidth = contentWidth * 0.5f;
            float rightWidth = MathF.Max(160f, contentWidth - leftWidth - gap);

            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new NumVec2(0f, 0f));
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.WindowBg, new NumVec4(0.072f, 0.080f, 0.098f, 1f));
            ImGuiNET.ImGui.SetNextWindowPos(new NumVec2(0f, 0f), ImGuiCond.Always);
            ImGuiNET.ImGui.SetNextWindowSize(display, ImGuiCond.Always);

            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar
                | ImGuiWindowFlags.NoCollapse
                | ImGuiWindowFlags.NoResize
                | ImGuiWindowFlags.NoMove
                | ImGuiWindowFlags.NoSavedSettings
                | ImGuiWindowFlags.NoBringToFrontOnFocus
                | ImGuiWindowFlags.NoNavFocus
                | ImGuiWindowFlags.NoScrollbar
                | ImGuiWindowFlags.NoScrollWithMouse;

            if (ImGuiNET.ImGui.Begin("##StoneEngineHome", flags))
            {
                DrawHeader(width, margin);

                // —— 左侧：快速开始 ——
                ImGuiNET.ImGui.SetCursorPos(new NumVec2(margin, bodyTop));
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, PanelBg);
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new NumVec2(22f, 20f));
                ImGuiNET.ImGui.BeginChild("##home_actions", new NumVec2(leftWidth, bodyHeight),
                    ImGuiChildFlags.Borders, ImGuiWindowFlags.NoScrollbar);
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, AccentText);
                ImGuiNET.ImGui.TextUnformatted("快速开始");
                ImGuiNET.ImGui.PopStyleColor();
                ImGuiNET.ImGui.Spacing();
                if (EditorUiKit.PrimaryButton("新建项目"))
                    newRequested = true;
                ImGuiNET.ImGui.Spacing();
                if (EditorUiKit.FullWidthButton("打开项目…"))
                    openRequested = true;
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.Spacing();
                MutedWrapped("新建项目：三步设置（项目信息、引擎功能模块、确认创建）");
                MutedWrapped("根目录：选择空文件夹，或输入一个尚不存在的新目录");
                MutedWrapped("打开项目：选择 .smgproj 工程文件");
                ImGuiNET.ImGui.Spacing();
                MutedWrapped("快捷键");
                MutedWrapped("Ctrl+Shift+N  新建项目");
                MutedWrapped("Ctrl+O  打开项目");
                ImGuiNET.ImGui.EndChild();
                ImGuiNET.ImGui.PopStyleVar();
                ImGuiNET.ImGui.PopStyleColor();

                // —— 右侧：最近的项目 ——
                ImGuiNET.ImGui.SetCursorPos(new NumVec2(margin + leftWidth + gap, bodyTop));
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, PanelBg);
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new NumVec2(22f, 20f));
                ImGuiNET.ImGui.BeginChild("##home_recents", new NumVec2(rightWidth, bodyHeight),
                    ImGuiChildFlags.Borders, ImGuiWindowFlags.None);
                DrawRecents(ref openRecent, ref removeRecent, ref clearRequested);
                ImGuiNET.ImGui.EndChild();
                ImGuiNET.ImGui.PopStyleVar();
                ImGuiNET.ImGui.PopStyleColor();

                DrawFooter(width, height, margin);
            }
            ImGuiNET.ImGui.End();
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.PopStyleVar(2);

            // 动作在窗口结束后统一发起（其中一个会切换工程状态并离开主页）。
            if (newRequested)
                _app.NewProject();
            else if (openRequested)
                _app.OpenProject();
            else if (openRecent != null)
                _app.OpenRecentProject(openRecent);
            else if (removeRecent != null)
                _app.RemoveRecentProject(removeRecent);
            else if (clearRequested)
                _app.ClearRecentProjects();
        }

        private static void DrawHeader(float width, float margin)
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, HeaderBg);
            ImGuiNET.ImGui.BeginChild("##home_header", new NumVec2(width, HeaderHeight),
                ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar);

            ImGuiNET.ImGui.SetWindowFontScale(1.6f);
            ImGuiNET.ImGui.SetCursorPos(new NumVec2(margin, 20f));
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, TitleText);
            ImGuiNET.ImGui.TextUnformatted("StoneEngine Editor");
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.SetWindowFontScale(1.0f);

            ImGuiNET.ImGui.SetCursorPos(new NumVec2(margin, 64f));
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, MutedText);
            ImGuiNET.ImGui.TextUnformatted("2D 游戏引擎编辑器  ·  选择最近的项目，或新建 / 打开一个工程");
            ImGuiNET.ImGui.PopStyleColor();

            ImGuiNET.ImGui.EndChild();
            ImGuiNET.ImGui.PopStyleColor();

            ImGuiNET.ImGui.GetWindowDrawList().AddLine(
                new NumVec2(0f, HeaderHeight - 1f), new NumVec2(width, HeaderHeight - 1f),
                ImGuiNET.ImGui.GetColorU32(ImGuiCol.Separator), 1f);
        }

        private static void DrawFooter(float width, float height, float margin)
        {
            ImGuiNET.ImGui.SetCursorPos(new NumVec2(margin, MathF.Max(0f, height - FooterHeight + 4f)));
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, MutedText);
            ImGuiNET.ImGui.TextUnformatted("工程文件扩展名：.smgproj  ·  最近项目列表保存在本机用户配置中");
            ImGuiNET.ImGui.PopStyleColor();
        }

        private void DrawRecents(ref RecentProjectEntry? openRecent, ref string? removeRecent, ref bool clearRequested)
        {
            IReadOnlyList<RecentProjectEntry> recents = _app.RecentProjects;

            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, AccentText);
            ImGuiNET.ImGui.TextUnformatted("最近的项目");
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled($"（{recents.Count}）");
            if (recents.Count > 0)
            {
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("清空列表"))
                    clearRequested = true;
            }
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();

            if (recents.Count == 0)
            {
                MutedWrapped("还没有最近打开的项目。点击左侧的「新建项目」或「打开项目…」开始。");
                return;
            }

            ImGuiNET.ImGui.BeginChild("##home_recent_list", new NumVec2(0f, 0f),
                ImGuiChildFlags.None, ImGuiWindowFlags.None);
            for (int i = 0; i < recents.Count; i++)
            {
                RecentProjectEntry entry = recents[i];
                ImGuiNET.ImGui.PushID(i);

                string filePath = entry.FilePath ?? string.Empty;
                bool missing = !File.Exists(filePath);
                string name = string.IsNullOrWhiteSpace(entry.Name)
                    ? Path.GetFileNameWithoutExtension(filePath)
                    : entry.Name;
                if (string.IsNullOrWhiteSpace(name)) name = filePath;

                if (ImGuiNET.ImGui.Selectable(name + "##open", false,
                        ImGuiSelectableFlags.AllowDoubleClick, new NumVec2(0f, 28f)))
                {
                    if (!missing) openRecent = entry;
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                {
                    ImGuiNET.ImGui.SetTooltip(missing
                        ? "工程文件不存在\n" + filePath
                        : "点击打开工程\n" + filePath);
                }

                if (missing)
                {
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ErrorText);
                    ImGuiNET.ImGui.TextWrapped("文件不存在：" + Ellipsize(filePath, 90));
                    ImGuiNET.ImGui.PopStyleColor();
                }
                else
                {
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, MutedText);
                    ImGuiNET.ImGui.TextWrapped(Ellipsize(filePath, 90));
                    ImGuiNET.ImGui.PopStyleColor();
                }

                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, MutedText);
                ImGuiNET.ImGui.TextUnformatted("上次打开：" + FormatTime(entry.LastOpenedUtc));
                ImGuiNET.ImGui.PopStyleColor();
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("移除"))
                    removeRecent = filePath;

                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.PopID();
            }
            ImGuiNET.ImGui.EndChild();
        }

        private static void MutedWrapped(string text)
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, MutedText);
            ImGuiNET.ImGui.TextWrapped(text);
            ImGuiNET.ImGui.PopStyleColor();
        }

        private static string FormatTime(DateTime utc)
        {
            if (utc == default) return "未知";
            return utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        }

        /// <summary>路径过长时截断显示（完整路径仍在悬停提示里）。</summary>
        private static string Ellipsize(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text;
            int keep = Math.Max(1, maxChars - 3);
            return text.Substring(0, keep) + "...";
        }
    }
}
