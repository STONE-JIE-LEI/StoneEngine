using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Windows.Forms;
using ImGuiNET;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 多步「新建项目」向导（Step1 项目信息 → Step2 引擎功能模块 → Step3 确认创建）。
    /// <para>
    /// 形态：独立 ImGui 窗口（稳定 ID <see cref="WindowId"/>，不是 popup）；由 <c>EditorUi.Draw</c>
    /// 最前做排他绘制（全屏暗底 + 居中窗口后 <c>return</c>），因此打开时不绘制 Home/编辑器，
    /// 自然屏蔽底层菜单、面板与快捷键，也不占 ImGui popup 栈。
    /// </para>
    /// <para>
    /// 不写盘约束：校验/浏览/切步只改 <see cref="Draft"/>；点 Step3「创建项目」才调用
    /// <see cref="EditorApp.CreateProjectFromWizard"/>（复用旧创建管线，写 EnabledModules 后 Save）。
    /// 取消/关闭/X/Esc 不改 Project、标签、最近列表或磁盘。
    /// </para>
    /// </summary>
    public sealed class NewProjectWizardDialog
    {
        public const string WindowId = "新建项目###new_project_wizard";

        private const float WindowWidth = 780f;
        private const float WindowHeight = 640f;
        private const float FooterButtonHeight = 0f;

        private bool _open;
        private bool _browseRequested;
        private bool _browseInProgress;
        private int _drawnFrames;
        private readonly int[] _drawnFramesByStep = new int[NewProjectWizardRules.StepCount];
        private int _lastDrawnStep = -1;
        private static Vector2? s_selfCheckPrimaryCenter;

        /// <summary>[取证/自检] 最近一帧向导主按钮（下一步/创建项目）中心（屏幕像素）；用于真实 ImGui 点击链路。</summary>
        public static bool TryGetSelfCheckPrimaryButtonCenter(out Vector2 center)
        {
            center = s_selfCheckPrimaryCenter ?? default;
            return s_selfCheckPrimaryCenter.HasValue;
        }

        /// <summary>向导草稿（纯状态机；自检/外部可直接读取，切换用其 TryNext/TryBack/Modules）。</summary>
        public NewProjectWizardDraft Draft { get; } = new();

        /// <summary>窗口当前是否打开。</summary>
        public bool IsOpen => _open;

        /// <summary>窗口累计真实开始绘制帧数（Begin 返回 true 的帧数；自检访问器）。</summary>
        public int DrawnFrames => _drawnFrames;

        /// <summary>各步骤实际被绘制的帧数（自检可分别验证 Info/Modules/Confirm 都真帧画到）。</summary>
        public IReadOnlyList<int> DrawnFramesByStep => _drawnFramesByStep;

        /// <summary>本帧实际绘制的步骤索引（帧内点 Next 后 Step 已是下一步，但本帧画的仍是旧步）。</summary>
        public int LastDrawnStepIndex => _lastDrawnStep;

        /// <summary>当前「下一步」是否可用（纯校验；自检访问器）。</summary>
        public bool CanGoNext => Draft.CanGoNext;

        /// <summary>当前「创建项目」是否可用（纯校验；不含 app 运行态，自检访问器）。</summary>
        public bool CanCreate => Draft.CanCreate;

        /// <summary>打开向导并重置草稿（名称/路径清空、模块回到仅必要默认、Step=Info）。</summary>
        public void Open()
        {
            Draft.Reset();
            _browseRequested = false;
            _open = true;
        }

        /// <summary>
        /// 自检用：打开并预填名称/路径/模块（不写盘、不打开 FolderBrowserDialog）。
        /// 模块为 null 时使用默认仅必要集合；非 null 时按依赖闭包载入。<c>Step</c> 仍从 Info 开始。
        /// </summary>
        public void OpenForSelfCheck(string? name = null, string? rootPath = null, IEnumerable<string>? enabledModules = null)
        {
            Open();
            Draft.Name = name ?? string.Empty;
            Draft.RootPath = rootPath ?? string.Empty;
            if (enabledModules != null) Draft.Modules.Load(enabledModules);
            Draft.ClearMessages();
        }

        /// <summary>取消/关闭向导（不写盘；草稿内容保留供诊断，下一次 <see cref="Open"/> 重置）。</summary>
        public void Close()
        {
            _open = false;
            _browseRequested = false;
            _browseInProgress = false;
            Draft.IsCreating = false;
        }

        /// <summary>自检用：等价于点击「下一步」（内部走 TryNext 的同一校验；不可用返回 false）。</summary>
        public bool SelfCheckNext() => Draft.TryNext(out _);

        /// <summary>自检用：等价于点击「上一步」。</summary>
        public bool SelfCheckBack() => Draft.TryBack();

        /// <summary>自检用：等价于点击「取消」/X。</summary>
        public void SelfCheckClose() => Close();

        /// <summary>
        /// 自检/外部调用：按当前草稿走与点击「创建项目」完全相同的创建路径
        /// （TryCreateRequest → EditorApp.CreateProjectFromWizard）。成功会关闭向导；
        /// 用户取消（确认框取消）会保留向导并写 InfoMessage；失败写 Draft.Error。
        /// </summary>
        public ProjectCreateOutcome SelfCheckCreate(EditorApp app, out string error)
            => CreateCore(app, out error);

        /// <summary>每帧绘制（由 EditorUi.Draw 最前排他调用）。</summary>
        public void Draw(EditorApp app)
        {
            s_selfCheckPrimaryCenter = null;
            if (!_open) return;

            // 浏览按钮只置请求；在下一帧进入任何 ImGui Begin/End 之前（仍在 UI 线程）弹出系统对话框。
            if (_browseRequested)
            {
                _browseRequested = false;
                BrowseFolder();
            }

            var vp = ImGuiNET.ImGui.GetMainViewport();
            uint backdrop = ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(0.03f, 0.035f, 0.05f, 0.80f));
            ImGuiNET.ImGui.GetBackgroundDrawList().AddRectFilled(vp.WorkPos, vp.WorkPos + vp.WorkSize, backdrop);

            float width = MathF.Min(WindowWidth, MathF.Max(520f, vp.WorkSize.X - 48f));
            float height = MathF.Min(WindowHeight, MathF.Max(420f, vp.WorkSize.Y - 48f));
            ImGuiNET.ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);
            ImGuiNET.ImGui.SetNextWindowPos(vp.WorkPos + vp.WorkSize * 0.5f, ImGuiCond.Always, new Vector2(0.5f, 0.5f));

            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize
                | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings;
            bool open = true;
            if (!ImGuiNET.ImGui.Begin(WindowId, ref open, flags))
            {
                ImGuiNET.ImGui.End();
                if (!open) Close();
                return;
            }

            NewProjectWizardStep drawnStep = Draft.Step;
            _lastDrawnStep = (int)drawnStep;
            _drawnFrames++;
            if ((int)drawnStep >= 0 && (int)drawnStep < _drawnFramesByStep.Length)
                _drawnFramesByStep[(int)drawnStep]++;

            bool nextRequested = false;
            bool backRequested = false;
            bool cancelRequested = false;
            bool createRequested = false;
            try
            {
                DrawHeader(drawnStep);

                float footerReserve = ImGuiNET.ImGui.GetFrameHeight()
                    + 2f * ImGuiNET.ImGui.GetTextLineHeightWithSpacing() + 24f;
                float bodyHeight = MathF.Max(120f, ImGuiNET.ImGui.GetContentRegionAvail().Y - footerReserve);
                ImGuiNET.ImGui.BeginChild("##new_project_wizard_body", new Vector2(0f, bodyHeight),
                    ImGuiChildFlags.None, ImGuiWindowFlags.None);
                switch (drawnStep)
                {
                    case NewProjectWizardStep.Info:
                        DrawInfoStep();
                        break;
                    case NewProjectWizardStep.Modules:
                        DrawModulesStep();
                        break;
                    case NewProjectWizardStep.Confirm:
                        DrawConfirmStep(app);
                        break;
                }
                ImGuiNET.ImGui.EndChild();

                // Esc = 取消（文本输入中/创建中不抢；中文 IME 的 Esc 由 InputText 优先消费）。
                // ★ repeat=false：长按/系统残留的 Esc 不应在几百毫秒后反复触发 IsKeyPressed（默认 repeat=true），
                //   否则用户点「下一步/创建项目」的同一帧会被 Esc 重复事件取消 → 向导关闭、弹回主页。
                if (!Draft.IsCreating
                    && !ImGuiNET.ImGui.GetIO().WantTextInput
                    && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Escape, false))
                {
                    cancelRequested = true;
                }

                DrawFooter(app, drawnStep, ref nextRequested, ref backRequested, ref cancelRequested, ref createRequested);
            }
            finally
            {
                ImGuiNET.ImGui.End();
            }

            if (cancelRequested || !open)
            {
                Close();
                return;
            }
            if (backRequested)
            {
                Draft.TryBack();
                return;
            }
            if (nextRequested)
            {
                Draft.TryNext(out _);
                return;
            }
            if (createRequested)
            {
                ExecuteCreate(app);
            }
        }

        // ==================== 头部 / 步骤条 ====================

        private static void DrawHeader(NewProjectWizardStep step)
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.Accent);
            ImGuiNET.ImGui.SetWindowFontScale(1.25f);
            ImGuiNET.ImGui.TextUnformatted("新建项目");
            ImGuiNET.ImGui.SetWindowFontScale(1.0f);
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.AlignTextToFramePadding();
            ImGuiNET.ImGui.TextDisabled($"第 {(int)step + 1} 步 / 共 {NewProjectWizardRules.StepCount} 步");
            ImGuiNET.ImGui.Spacing();

            for (int i = 0; i < NewProjectWizardRules.StepCount; i++)
            {
                bool current = i == (int)step;
                bool done = i < (int)step;
                if (i > 0)
                {
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.TextDisabled("  |  ");
                    ImGuiNET.ImGui.SameLine();
                }
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text,
                    current ? ModuleSelectionUi.Accent : done ? ModuleSelectionUi.SuccessColor : ModuleSelectionUi.Muted);
                ImGuiNET.ImGui.TextUnformatted($"{i + 1}. {NewProjectWizardRules.StepDisplayName((NewProjectWizardStep)i)}");
                ImGuiNET.ImGui.PopStyleColor();
            }
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
        }

        // ==================== Step 1：项目信息 ====================

        private void DrawInfoStep()
        {
            ImGuiNET.ImGui.TextWrapped("为工程起一个名称，并选择一个空文件夹作为工程根目录。"
                + "名称用于 .smgproj 文件名、脚本命名空间与脚本工程文件名；根目录必须是空文件夹，或一个尚不存在的新目录（创建时自动新建）。");
            ImGuiNET.ImGui.Spacing();

            // —— 名称 ——
            ImGuiNET.ImGui.TextUnformatted("项目名称");
            string name = Draft.Name;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.InputTextWithHint("##new_project_name",
                    "例如 MyGame（字母或下划线开头，仅字母、数字、下划线）", ref name, NewProjectWizardRules.NameMaxLength))
            {
                Draft.Name = name;
                Draft.ClearMessages();
            }
            bool nameValid = NewProjectWizardRules.TryValidateProjectName(Draft.Name, out string normalizedName, out string nameError);
            if (!nameValid)
            {
                if (!string.IsNullOrWhiteSpace(Draft.Name))
                {
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.ErrorColor);
                    ImGuiNET.ImGui.TextWrapped(nameError);
                    ImGuiNET.ImGui.PopStyleColor();
                }
                else
                {
                    ImGuiNET.ImGui.TextDisabled("必填：合法 C# 标识符（不能是 C# 关键字或 Windows 设备名）。");
                }
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled($"脚本命名空间：{normalizedName}.Scripts   ·   工程文件：{normalizedName}.smgproj");
            }

            ImGuiNET.ImGui.Spacing();

            // —— 根目录 ——
            ImGuiNET.ImGui.TextUnformatted("工程根目录");
            const float browseWidth = 96f;
            float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            float inputWidth = MathF.Max(120f, avail - browseWidth - ImGuiNET.ImGui.GetStyle().ItemSpacing.X);
            string root = Draft.RootPath;
            ImGuiNET.ImGui.SetNextItemWidth(inputWidth);
            if (ImGuiNET.ImGui.InputTextWithHint("##new_project_root",
                    "例如 D:\\Games\\MyGame（空文件夹，或尚未创建的新目录）", ref root, 1024))
            {
                Draft.RootPath = root;
                Draft.ClearMessages();
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("浏览…##new_project_browse", new Vector2(browseWidth, 0f)))
                _browseRequested = true;
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("打开系统文件夹选择器（只返回已存在的文件夹；新目录可直接在上方输入完整路径）。");

            bool rootValid = NewProjectWizardRules.TryValidateProjectRoot(Draft.RootPath, out string fullRoot, out string rootError);
            if (!rootValid)
            {
                if (!string.IsNullOrWhiteSpace(Draft.RootPath))
                {
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.ErrorColor);
                    ImGuiNET.ImGui.TextWrapped(rootError);
                    ImGuiNET.ImGui.PopStyleColor();
                }
                else
                {
                    ImGuiNET.ImGui.TextDisabled("必填：完整路径；只能选择空文件夹，或输入一个尚不存在、父目录存在的新目录。");
                }
            }
            else
            {
                bool exists = Directory.Exists(fullRoot);
                ImGuiNET.ImGui.TextDisabled(exists
                    ? "目录为空，可用。"
                    : "目录尚不存在，将在创建时自动新建。");
                if (nameValid)
                    ImGuiNET.ImGui.TextDisabled("将创建工程文件：" + NewProjectWizardRules.ProjectFilePath(fullRoot, normalizedName));
            }

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.TextDisabled("下一步将配置引擎功能模块（至少包含渲染、脚本、资源管理；其余可选）。");
        }

        // ==================== Step 2：引擎功能模块 ====================

        private void DrawModulesStep()
        {
            ImGuiNET.ImGui.TextWrapped("选择要接入的引擎模块；必要模块固定启用，可选模块按需启用。");
            ImGuiNET.ImGui.Spacing();
            ModuleSelectionUi.DrawSelection(Draft.Modules);
        }

        // ==================== Step 3：确认创建 ====================

        private void DrawConfirmStep(EditorApp app)
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.Accent);
            ImGuiNET.ImGui.TextUnformatted("确认创建项目");
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.Spacing();

            bool infoValid = Draft.ValidateInfo(out string projectName, out string fullRoot, out string infoError);
            if (!infoValid)
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.ErrorColor);
                ImGuiNET.ImGui.TextWrapped(infoError);
                ImGuiNET.ImGui.PopStyleColor();
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.TextDisabled("请先修正项目信息");
            }
            else
            {
                ImGuiNET.ImGui.BulletText("项目名称：" + projectName);
                ImGuiNET.ImGui.TextWrapped("工程根目录：" + fullRoot);
                ImGuiNET.ImGui.TextWrapped("工程文件：" + NewProjectWizardRules.ProjectFilePath(fullRoot, projectName));
            }

            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextUnformatted("将创建：");
            ImGuiNET.ImGui.BulletText("Data/Scenes（默认场景 MainScene 与主相机）");
            ImGuiNET.ImGui.BulletText("Data/Content（含 assets.json 与 EngineContent 默认目录）");
            ImGuiNET.ImGui.BulletText("CSharpProject-NET8.0/Scripts（脚本工程与脚本源码目录）");
            ImGuiNET.ImGui.BulletText((infoValid ? projectName : "项目名") + ".smgproj（工程配置，内含启用的模块列表）");

            ImGuiNET.ImGui.Separator();
            IReadOnlyList<string> enabled = Draft.Modules.EnabledModules;
            List<string> required = enabled.Where(id => EngineModuleCatalog.Find(id)?.Required == true).ToList();
            List<string> optional = enabled.Where(id => EngineModuleCatalog.Find(id)?.Required != true).ToList();
            ImGuiNET.ImGui.TextUnformatted($"启用模块（共 {enabled.Count} 个）：");
            ImGuiNET.ImGui.TextWrapped("  · 必要：" + NewProjectWizardRules.JoinModuleNames(required));
            ImGuiNET.ImGui.TextWrapped(optional.Count > 0
                ? "  · 可选：" + NewProjectWizardRules.JoinModuleNames(optional)
                : "  · 可选：未启用任何可选功能模块。");
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.Muted);
            ImGuiNET.ImGui.TextWrapped("未启用的可选模块不进入脚本引用与构建输出");
            ImGuiNET.ImGui.PopStyleColor();

            ImGuiNET.ImGui.Separator();
            if (app.Project != null && app.Tabs.Any(t => t.IsDirty))
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.WarnColor);
                ImGuiNET.ImGui.TextWrapped("当前工程有未保存改动");
                ImGuiNET.ImGui.PopStyleColor();
            }
            if (app.Project != null)
                ImGuiNET.ImGui.TextDisabled("当前工程将被新工程替换；创建成功后会进入新工程。");
            ImGuiNET.ImGui.TextDisabled("当前输入与磁盘状态会在点击创建时重新校验（例如目录在向导期间被写入内容将无法创建）。");
            if (app.IsPlaying || app.IsPlayBuilding)
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, ModuleSelectionUi.ErrorColor);
                ImGuiNET.ImGui.TextWrapped("正在运行/预览：请先结束运行后再创建新工程。");
                ImGuiNET.ImGui.PopStyleColor();
            }
        }

        // ==================== 底部按钮 / 消息 ====================

        private void DrawFooter(EditorApp app, NewProjectWizardStep step,
            ref bool nextRequested, ref bool backRequested, ref bool cancelRequested, ref bool createRequested)
        {
            // 状态行（错误优先，其次中性提示）；字段级错误另在 Step1 字段下展示。
            string status = string.Empty;
            bool isError = false;
            if (!string.IsNullOrEmpty(Draft.Error))
            {
                status = Draft.Error;
                isError = true;
            }
            else if (step == NewProjectWizardStep.Modules && !string.IsNullOrEmpty(Draft.Modules.Error))
            {
                status = Draft.Modules.Error;
                isError = true;
            }
            else if (step == NewProjectWizardStep.Modules && !Draft.ValidateModules(out string moduleError))
            {
                status = "模块配置错误：" + moduleError;
                isError = true;
            }
            else if (step == NewProjectWizardStep.Confirm && !Draft.ValidateInfo(out _, out _, out string confirmInfoError))
            {
                status = confirmInfoError;
                isError = true;
            }
            else if (step == NewProjectWizardStep.Confirm && !Draft.ValidateModules(out string confirmModuleError))
            {
                status = "模块配置错误：" + confirmModuleError;
                isError = true;
            }
            else if (!string.IsNullOrEmpty(Draft.InfoMessage))
            {
                status = Draft.InfoMessage;
            }

            if (status.Length > 0)
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, isError ? ModuleSelectionUi.ErrorColor : ModuleSelectionUi.SuccessColor);
                ImGuiNET.ImGui.TextWrapped(status);
                ImGuiNET.ImGui.PopStyleColor();
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled(" ");
            }
            ImGuiNET.ImGui.Separator();

            float startX = ImGuiNET.ImGui.GetCursorPosX();
            float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            float spacing = ImGuiNET.ImGui.GetStyle().ItemSpacing.X;
            const float cancelWidth = 96f;
            const float backWidth = 96f;
            const float primaryWidth = 132f;

            bool cancelPressed = ImGuiNET.ImGui.Button("取消##new_project_wizard_cancel", new Vector2(cancelWidth, FooterButtonHeight));
            if (cancelPressed)
                cancelRequested = true;

            bool isConfirm = step == NewProjectWizardStep.Confirm;
            bool canPrimary = isConfirm
                ? Draft.CanCreate && !app.IsPlaying && !app.IsPlayBuilding
                : Draft.CanGoNext;
            float rightWidth = (step == NewProjectWizardStep.Info ? 0f : backWidth + spacing) + primaryWidth;
            float rightX = startX + avail - rightWidth;
            float minRightX = startX + cancelWidth + spacing;
            if (rightX < minRightX) rightX = minRightX;
            ImGuiNET.ImGui.SameLine(rightX);

            if (step != NewProjectWizardStep.Info)
            {
                if (ImGuiNET.ImGui.Button("上一步##new_project_wizard_back", new Vector2(backWidth, FooterButtonHeight)))
                    backRequested = true;
                ImGuiNET.ImGui.SameLine();
            }

            string primaryLabel = isConfirm ? "创建项目" : "下一步";
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Button, ModuleSelectionUi.PrimaryButton);
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ModuleSelectionUi.PrimaryButtonHovered);
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonActive, ModuleSelectionUi.PrimaryButtonActive);
            ImGuiNET.ImGui.BeginDisabled(!canPrimary);
            bool primaryPressed = ImGuiNET.ImGui.Button(primaryLabel + "##new_project_wizard_primary", new Vector2(primaryWidth, FooterButtonHeight));
            if (primaryPressed && canPrimary)
            {
                if (isConfirm) createRequested = true;
                else nextRequested = true;
            }
            {
                Vector2 mn = ImGuiNET.ImGui.GetItemRectMin();
                Vector2 mx = ImGuiNET.ImGui.GetItemRectMax();
                s_selfCheckPrimaryCenter = (mn + mx) * 0.5f;
            }
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.PopStyleColor(3);
        }

        // ==================== 浏览 / 创建 ====================

        /// <summary>系统文件夹选择器：仅 UI 线程调用（由 _browseRequested 在下一帧、窗口 Begin 之前触发）。</summary>
        private void BrowseFolder()
        {
            if (_browseInProgress) return;
            _browseInProgress = true;
            try
            {
                using var dlg = new FolderBrowserDialog
                {
                    Description = "选择空文件夹作为工程根目录（新目录可直接在向导中手动输入完整路径）",
                    ShowNewFolderButton = true,
                    UseDescriptionForTitle = true,
                };
                if (Directory.Exists(Draft.RootPath))
                    dlg.SelectedPath = Draft.RootPath;
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    Draft.RootPath = dlg.SelectedPath;
                    Draft.ClearMessages();
                    if (string.IsNullOrWhiteSpace(Draft.Name))
                    {
                        string baseName = Path.GetFileName(
                            dlg.SelectedPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        if (NewProjectWizardRules.TryValidateProjectName(baseName, out string autoName, out _))
                            Draft.Name = autoName;
                    }
                }
            }
            catch (Exception ex)
            {
                Draft.ReportError("无法打开文件夹选择器：" + ex.Message);
            }
            finally
            {
                _browseInProgress = false;
            }
        }

        /// <summary>点击 Step3「创建项目」后执行（在向导窗口 End 之后调用，允许 ConfirmDiscard 的 WinForms 询问）。</summary>
        private void ExecuteCreate(EditorApp app) => CreateCore(app, out _);

        private ProjectCreateOutcome CreateCore(EditorApp app, out string error)
        {
            error = string.Empty;
            if (!_open)
            {
                error = "新建项目向导未打开。";
                return ProjectCreateOutcome.Failed;
            }
            if (!Draft.TryCreateRequest(out NewProjectWizardRequest? request, out error) || request == null)
                return ProjectCreateOutcome.Failed; // TryCreateRequest 已写 Draft.Error

            if (app.IsPlaying || app.IsPlayBuilding)
            {
                error = "请先结束运行/视口预览，再创建新工程。";
                Draft.ReportError(error);
                return ProjectCreateOutcome.Failed;
            }

            Draft.IsCreating = true;
            Draft.ClearMessages();
            ProjectCreateOutcome outcome = ProjectCreateOutcome.Failed;
            try
            {
                outcome = app.CreateProjectFromWizard(request, out error);
            }
            catch (Exception ex)
            {
                error = "创建失败：" + ex.Message;
                DebugLog.Error("[工程] 新建项目向导创建工程异常", ex);
            }
            finally
            {
                Draft.IsCreating = false;
            }

            if (outcome == ProjectCreateOutcome.Created)
            {
                Close();
                return ProjectCreateOutcome.Created;
            }
            if (outcome == ProjectCreateOutcome.Cancelled)
            {
                Draft.ReportInfo("已取消创建；当前工程与向导设置均保留。");
                return ProjectCreateOutcome.Cancelled;
            }
            if (string.IsNullOrEmpty(error)) error = "创建工程失败。";
            Draft.ReportError(error);
            return ProjectCreateOutcome.Failed;
        }
    }
}
