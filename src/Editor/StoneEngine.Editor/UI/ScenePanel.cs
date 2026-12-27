using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using StoneEngine.Editor.Scenes;
using StoneEngine.SceneAssets;
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 场景面板：组合场景的**管理**入口（层级面板里的场景列表只做切换与状态展示）。
    /// <para>
    /// 可做：新建子场景 / 添加已有场景 / 移除引用 / 上下调整装配顺序 / 启用禁用 / 各场景清屏色覆盖 /
    /// 设为活动场景。
    /// </para>
    /// <para>
    /// 布局用 <see cref="ImGuiNET.ImGui.BeginTable"/> 的列来排，<b>不要用 SameLine/Indent 手工对位</b> ——
    /// 多列内容会互相叠到一起。
    /// </para>
    /// <para>
    /// 注意：增删/排序/启用都会触发图重建（<c>Workspace.RebuildFromMemory</c>）——
    /// 节点实例会换，编辑器会一并清空选择与撤销栈。
    /// </para>
    /// </summary>
    public sealed class ScenePanel
    {
        /// <summary>
        /// 统一的最小行高。表格行默认按内容自适应 —— 只有勾选框的行会比带按钮的行矮，
        /// 斑马纹下高低不齐很明显。给所有行一个统一下限即可拉平（行内按钮用 SmallButton）。
        /// </summary>
        private const float RowHeight = 28f;

        private readonly EditorApp _app;

        /// <summary>清屏色的本地编辑缓冲（避免拖动 ColorEdit 时每帧都重建场景树）。</summary>
        private readonly Dictionary<string, System.Numerics.Vector3> _colorDraft = new();

        /// <summary>上一次绘制时的工作区实例 —— 换了实例说明图重建过，草稿缓存要一并清掉。</summary>
        private object? _lastWorkspace;

        /// <summary>工程场景树里选中的行（路径）。</summary>
        private string? _selectedProjectScene;

        // 右键菜单 / 弹窗的状态已移到 EditorApp（PendingRenameScene 等）与 SceneContextMenu，
        // 因为场景面板与层级面板要共用同一份实现。

        public ScenePanel(EditorApp app)
        {
            _app = app;
        }

        public void Draw()
        {
            // 默认位置：左侧靠上（仅首次生效，用户拖动后写入 imgui.ini 不再覆盖）
            var vp = ImGuiNET.ImGui.GetMainViewport();

            bool open = _app.Flags.ShowScenePanel;
            if (!ImGuiNET.ImGui.Begin("场景", ref open))
            {
                if (!open) _app.Flags.ShowScenePanel = false;
                ImGuiNET.ImGui.End();
                return;
            }

            _app.ScenePanelFocused |= ImGuiNET.ImGui.IsWindowFocused(
                ImGuiFocusedFlags.RootAndChildWindows)
                || (ImGuiNET.ImGui.IsWindowHovered()
                    && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left));
            try
            {
                DrawContent();
            }
            finally
            {
                // 异常安全：无论正文是否抛异常都配对 End（防止 cimgui "Missing End()" 断言崩溃）
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowScenePanel = false;
            }
        }

        private void DrawContent()
        {
            // ① 当前外壳场景的关卡槽（按需挂载；放最上面，面板较矮时也先看到它）
            if (_app.Workspace != null) DrawLevelSlotSection(_app.Workspace);
            ImGuiNET.ImGui.Separator();

            // ② 工程级场景树（全部 .scene.json，按 SubScenes 引用的父子关系排列）
            DrawProjectSection();
            ImGuiNET.ImGui.Separator();

            // ② 当前标签的组合装配编辑（原有能力）
            var workspace = _app.Workspace;
            if (workspace == null)
            {
                ImGuiNET.ImGui.TextDisabled("未打开标签");
                return;
            }

            if (!ReferenceEquals(_lastWorkspace, workspace))
            {
                _lastWorkspace = workspace;
                _colorDraft.Clear(); // 图重建后草稿失效（PathLabel 可能指向新节点）
            }

            DrawToolbar(workspace);
            ImGuiNET.ImGui.Separator();
            DrawSceneTable(workspace);
            DrawFooter(workspace);
            // 弹窗（重命名/属性）由 EditorUi 统一在面板级 ID 栈打开 —— 见 SceneContextMenu.DrawPopups
        }

        // ==================== 工程场景树（全部场景） ====================

        /// <summary>
        /// 工程场景树：工程清单 + 各场景 SubScenes 引用 + 标签状态合成的一棵只读树。
        /// <para>
        /// ★ 这是"从面板把别的场景开成标签"的唯一入口 —— 旧面板只列当前标签的组合图，
        /// 每行都已在当前标签内，所以「在标签页打开」永远只是聚焦自己（用户实测"点了没反应"）。
        /// </para>
        /// </summary>
        private void DrawProjectSection()
        {
            if (_app.Project == null)
            {
                ImGuiNET.ImGui.TextDisabled("未打开工程");
                return;
            }

            if (ImGuiNET.ImGui.Button("新建场景…"))
                _app.NewProjectScene();
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("创建一个独立的 .scene.json 并登记进工程；\n在后台标签打开，不切换当前视图");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("导入场景…"))
                _app.ImportProjectScene();
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("把已有 .scene.json 登记进工程（只入库，不挂到当前场景）；\n它自带的子场景会按引用关系排到它下面");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("刷新"))
                _app.RefreshProjectScenes();

            var entries = _app.ProjectScenes.Entries;
            ImGuiNET.ImGui.TextDisabled($"工程场景  {entries.Count}");
            if (entries.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("暂无场景");
                return;
            }

            const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders |
                                          ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY;
            float tableHeight = MathF.Min(260f, 26f + entries.Count * 24f);
            if (!ImGuiNET.ImGui.BeginTable("##project_scene_table", 3, flags,
                    new System.Numerics.Vector2(0f, tableHeight))) return;
            try
            {
                ImGuiNET.ImGui.TableSetupColumn("场景", ImGuiTableColumnFlags.WidthStretch, 1.6f);
                ImGuiNET.ImGui.TableSetupColumn("状态", ImGuiTableColumnFlags.WidthFixed, 120f);
                ImGuiNET.ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 64f);
                ImGuiNET.ImGui.TableHeadersRow();

                foreach (var entry in entries)
                {
                    ImGuiNET.ImGui.TableNextRow(ImGuiTableRowFlags.None, 24f);
                    ImGuiNET.ImGui.PushID(entry.Path);

                    ImGuiNET.ImGui.TableSetColumnIndex(0);
                    string indent = entry.Depth > 0 ? new string(' ', entry.Depth * 4) : string.Empty;
                    string label = indent + entry.Name + (entry.ChildCount > 0 ? "  +" + entry.ChildCount : "");
                    bool selected = string.Equals(_selectedProjectScene, entry.Path, StringComparison.OrdinalIgnoreCase);
                    if (ImGuiNET.ImGui.Selectable(label, selected))
                    {
                        _selectedProjectScene = entry.Path;
                        // ★ 单击即打开/定位（不再要求双击）：
                        //   已独立打开 → 聚焦；在当前标签里 → 定位到该层；在别的标签里当子场景 → 独立开标签。
                        OpenProjectSceneRow(entry.Path);
                    }
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip(entry.Path + (entry.Exists ? "" : "\n文件缺失"));
                    // 拖到视口/标签栏 = 以标签页打开（工程场景拖拽源）
                    if (ImGuiNET.ImGui.BeginDragDropSource())
                    {
                        StoneEngine.Editor.Scenes.SceneTabDragDrop.SetSource(entry.Path);
                        ImGuiNET.ImGui.EndDragDropSource();
                    }
                    if (ImGuiNET.ImGui.BeginPopupContextItem("##project_scene_ctx"))
                    {
                        if (ImGuiNET.ImGui.MenuItem("在标签页打开"))
                            _app.OpenProjectScene(entry.Path, focus: true);
                        bool alreadyStandalone = _app.FindTabByPath(entry.Path) != null;
                        SceneTab? ownerTab = _app.FindTabContainingScene(entry.Path, out _);
                        if (ImGuiNET.ImGui.MenuItem("在独立标签中查看", "", false, !alreadyStandalone && entry.Exists))
                            _app.OpenSceneTabStandalone(entry.Path, focus: true);
                        if (ImGuiNET.ImGui.IsItemHovered())
                            ImGuiNET.ImGui.SetTooltip("若该场景是某个组合里的子场景：新标签与父标签共享同一份数据（同一工作区）");
                        if (ImGuiNET.ImGui.MenuItem("定位到所属标签", "", false, ownerTab != null))
                            _app.LocateSceneInTabs(entry.Path);
                        if (ImGuiNET.ImGui.MenuItem("设为启动场景", "", false, entry.Exists && !entry.IsEntry))
                            _app.SetEntrySceneByPath(entry.Path);
                        ImGuiNET.ImGui.Separator();
                        if (ImGuiNET.ImGui.MenuItem("在此场景下新建子场景…"))
                            _app.CreateSubSceneUnder(entry.Path);
                        if (ImGuiNET.ImGui.MenuItem("在此场景下添加已有场景…"))
                            _app.AddExistingSubSceneUnder(entry.Path);
                        ImGuiNET.ImGui.Separator();
                        if (ImGuiNET.ImGui.MenuItem("从工程移除", "", false, entry.InProjectList))
                            _app.RemoveProjectSceneFromList(entry.Path);
                        ImGuiNET.ImGui.EndPopup();
                    }

                    ImGuiNET.ImGui.TableSetColumnIndex(1);
                    ImGuiNET.ImGui.TextDisabled(ProjectSceneStatus(entry));

                    ImGuiNET.ImGui.TableSetColumnIndex(2);
                    bool isActiveTab = entry.InActiveTab;
                    if (ImGuiNET.ImGui.SmallButton(isActiveTab ? "定位" : "打开"))
                        _app.OpenProjectScene(entry.Path, focus: true);

                    ImGuiNET.ImGui.PopID();
                }
            }
            finally
            {
                ImGuiNET.ImGui.EndTable();
            }

            if (_app.LastScenePanelMessage.Length > 0)
                ImGuiNET.ImGui.TextDisabled(_app.LastScenePanelMessage);
        }

        /// <summary>工程场景行的单击行为（三级：已开标签 → 当前标签定位 → 独立开标签/普通打开）。</summary>
        private void OpenProjectSceneRow(string path)
        {
            if (_app.FindTabByPath(path) is { } openTab)
            {
                _app.ActivateTab(openTab);
                return;
            }
            if (_app.Workspace?.Graph.FindByFilePath(path) is { } activeNode)
            {
                _app.SetActiveScene(activeNode);
                return;
            }
            // 别的标签把它当子场景装载着：这里按"独立打开"处理（用户明确要求子场景也能单独编辑）
            if (_app.FindTabContainingScene(path, out _) != null)
                _app.OpenSceneTabStandalone(path, focus: true);
            else
                _app.OpenSceneTab(path, focus: true);
        }

        private static string ProjectSceneStatus(StoneEngine.Editor.Data.ProjectSceneEntry entry)
        {
            if (!entry.Exists) return "文件缺失";
            if (entry.IsEntry) return "[入口] 启动场景";
            if (entry.InActiveTab) return "当前标签";
            if (entry.IsOpenTab) return "已打开";
            if (!entry.InProjectList) return "未入库";
            return "";
        }

        /// <summary>
        /// 关卡槽区：外壳场景按需挂载一关（不是 SubScenes 的全量装配）。
        /// 只展示/切换"预览关卡"；其它候选关卡不产生场景实例。
        /// </summary>
        private void DrawLevelSlotSection(SceneWorkspace workspace)
        {
            if (_app.ActiveTab is { IsSharedSubSceneTab: true }) return;
            ImGuiNET.ImGui.TextDisabled("关卡槽");
            if (!_app.HasLevelSlot)
            {
                if (ImGuiNET.ImGui.Button("新建关卡目录…")) _app.CreateLevelCatalogAsset();
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("选择已有目录…")) _app.PickLevelCatalogAsset();
                return;
            }

            string catalogName = workspace.Root.Document.LevelSlotCatalog ?? string.Empty;
            ImGuiNET.ImGui.TextUnformatted(catalogName);
            EditorUiKit.TopTip("关卡目录");
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("更换…")) _app.PickLevelCatalogAsset();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("清除")) _app.SetLevelSlotCatalog(null);

            if (!_app.TryLoadActiveLevelCatalog(out StoneEngine.SceneAssets.LevelCatalogAsset? catalog, out string error)
                || catalog == null)
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.95f, 0.55f, 0.35f, 1f), error);
                return;
            }

            string previewId = _app.ActivePreviewLevelId ?? string.Empty;
            string previewLabel = catalog.Find(previewId)?.DisplayName ?? previewId;
            ImGuiNET.ImGui.SetNextItemWidth(220f);
            if (ImGuiNET.ImGui.BeginCombo("##level_preview", string.IsNullOrEmpty(previewLabel) ? "选择关卡" : previewLabel))
            {
                try
                {
                    foreach (var level in catalog.Levels)
                    {
                        bool selected = string.Equals(level.Id, previewId, StringComparison.OrdinalIgnoreCase);
                        string label = (level.Additive ? "[叠加] " : "") + (level.DisplayName ?? level.Id);
                        if (ImGuiNET.ImGui.Selectable(label, selected))
                        {
                            if (_app.AdditivePreviewEnabled && level.Additive)
                                _app.MountAdditivePreview(level.Id);
                            else
                                _app.SetPreviewLevel(level.Id);
                        }
                        if (selected) ImGuiNET.ImGui.SetItemDefaultFocus();
                    }
                }
                finally { ImGuiNET.ImGui.EndCombo(); }
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("切换预览会卸载当前关卡场景、只装载选中的这一关\n（其它关卡不产生场景实例）");
            ImGuiNET.ImGui.SameLine();
            bool additive = _app.AdditivePreviewEnabled;
            if (ImGuiNET.ImGui.Checkbox("叠加预览", ref additive))
                _app.AdditivePreviewEnabled = additive;
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("勾选后选择「[叠加]」关卡会叠在当前预览上（不卸载基础关）");
            if (_app.EditorAdditivePreviewScenes.Count > 0)
            {
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton($"清空叠加（{_app.EditorAdditivePreviewScenes.Count}）"))
                    _app.ClearAdditivePreviews();
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("设为默认") && !string.IsNullOrEmpty(previewId))
                _app.SetLevelSlotDefault(previewId);
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("打开关卡标签") && !string.IsNullOrEmpty(previewId))
                _app.OpenLevelSceneTab(previewId);
            int mountedCount = 1 + _app.EditorAdditivePreviewScenes.Count;
            ImGuiNET.ImGui.TextDisabled($"{previewLabel}  {mountedCount}/{catalog.Levels.Count}");
            EditorUiKit.TopTip("已装配 / 关卡总数");
        }

        private void DrawToolbar(SceneWorkspace workspace)
        {
            if (ImGuiNET.ImGui.Button("新建子场景…"))
                _app.CreateAndAddSubScene();
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("在当前活动场景下新建一个空场景文件并挂为子场景");

            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("添加已有场景…"))
                _app.AddExistingSubScene();
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("把一个已存在的 .scene.json 挂为当前活动场景的子场景\n（同一文件可被多处引用，各处为独立实例）");

            ImGuiNET.ImGui.SameLine();
            // 运行期锁定保存（视口预览/独立运行不写盘）。
            if (_app.IsPlaying) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button("保存全部"))
                _app.SaveAllScenes();
            if (_app.IsPlaying) ImGuiNET.ImGui.EndDisabled();

            // 右侧只保留紧凑计数；说明走 TopTip。
            ImGuiNET.ImGui.SameLine(0f, 14f);
            ImGuiNET.ImGui.TextDisabled($"{workspace.EnumerateEnabled().Count()}/{workspace.Graph.Count}");
            EditorUiKit.TopTip("参与装配 / 场景总数");
        }

        // ==================== 场景表 ====================

        private void DrawSceneTable(SceneWorkspace workspace)
        {
            const ImGuiTableFlags tableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders |
                                               ImGuiTableFlags.SizingStretchProp;

            if (!ImGuiNET.ImGui.BeginTable("##scenetable", 5, tableFlags)) return;
            try
            {
                ImGuiNET.ImGui.TableSetupColumn("场景", ImGuiTableColumnFlags.WidthStretch, 1.8f);
                ImGuiNET.ImGui.TableSetupColumn("启用", ImGuiTableColumnFlags.WidthFixed, 48f);
                ImGuiNET.ImGui.TableSetupColumn("顺序", ImGuiTableColumnFlags.WidthFixed, 100f);
                ImGuiNET.ImGui.TableSetupColumn("清屏色", ImGuiTableColumnFlags.WidthFixed, 340f);
                ImGuiNET.ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 66f);

                // 手写表头行（而非 TableHeadersRow）以便给「清屏色」挂 tooltip ——
                // 这一列的语义（可空 + 继承）不解释清楚就不自明。
                ImGuiNET.ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
                ImGuiNET.ImGui.TableSetColumnIndex(0); ImGuiNET.ImGui.TableHeader("场景");
                ImGuiNET.ImGui.TableSetColumnIndex(1); ImGuiNET.ImGui.TableHeader("启用");
                ImGuiNET.ImGui.TableSetColumnIndex(2); ImGuiNET.ImGui.TableHeader("顺序");
                ImGuiNET.ImGui.TableSetColumnIndex(3); ImGuiNET.ImGui.TableHeader("清屏色");
                if (ImGuiNET.ImGui.IsItemHovered())
                {
                    ImGuiNET.ImGui.SetTooltip(
                        "每个场景可单独指定屏幕清屏色。\n" +
                        "勾「继承上层」= 本场景不指定，让上层决定；取消勾选 = 本场景显式指定。\n" +
                        "解析规则：沿子场景链取「最深」的显式值，都没有则为黑。\n" +
                        "注意：运行时沿「可见子场景链」解析 —— 不在最后一个分支上的值可能不参与最终画面。");
                }
                ImGuiNET.ImGui.TableSetColumnIndex(4); ImGuiNET.ImGui.TableHeader("操作");

                foreach (var node in _app.ViewNodes())
                    DrawSceneRow(workspace, node);
            }
            finally
            {
                ImGuiNET.ImGui.EndTable();
            }
        }

        private void DrawSceneRow(SceneWorkspace workspace, SceneGraphNode node)
        {
            ImGuiNET.ImGui.TableNextRow(ImGuiTableRowFlags.None, RowHeight);
            ImGuiNET.ImGui.PushID("scenerow_" + node.PathLabel + "_" + node.Depth);
            try
            {
                bool isRoot = node.IsRoot;
                bool active = ReferenceEquals(workspace.ActiveNode, node);

                // ★ 用「整行背景」表示当前编辑场景，而不是靠 Selectable 的选中态 ——
                //   Selectable 只在第一列内绘制，蓝色高亮会被列边界硬切断，看起来像渲染错误。
                //   取主题色而非硬编码，保证随主题一致。
                if (active)
                {
                    ImGuiNET.ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0,
                        ImGuiNET.ImGui.GetColorU32(ImGuiCol.HeaderActive, 0.45f));
                }

                DrawNameCell(workspace, node, isRoot);
                DrawEnabledCell(workspace, node, isRoot);
                DrawOrderCell(workspace, node, isRoot);
                DrawClearColorCell(node, isRoot);
                DrawActionCell(node, isRoot);
            }
            finally
            {
                ImGuiNET.ImGui.PopID();
            }
        }

        /// <summary>列 0：场景名（缩进体现层级）+ 点击设为活动场景；状态用独立的暗色文本跟在后面。</summary>
        private void DrawNameCell(SceneWorkspace workspace, SceneGraphNode node, bool isRoot)
        {
            ImGuiNET.ImGui.TableSetColumnIndex(0);

            float indent = node.Depth * 12f;
            if (indent > 0f) ImGuiNET.ImGui.Indent(indent);
            try
            {
                // 名字里只放名字：状态/脏标记另起暗色文本，避免把 Selectable 的点击区撑得很长
                string label = node.DisplayName;
                if (_app.IsEntryScene(node)) label = "[入口] " + label;
                if (workspace.IsDirty(node)) label += " " + EditorGlyphs.Dirty;

                // selected=false：当前编辑由整行背景表达，这里只保留 hover/点击反馈
                ImGuiNET.ImGui.Selectable(label, false);

                if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Left))
                    _app.SetActiveScene(node);

                if (ImGuiNET.ImGui.IsItemHovered())
                {
                    string path = node.FilePath ?? node.ReferencedPath ?? "尚未落盘";
                    string extra = node.IsMissing
                        ? "\n文件缺失：该子场景不参与装配（可用「另存为」修正路径）"
                        : (isRoot ? "\n根场景（不可移除，唯一持有编辑器自由相机）" : "");
                    if (_app.IsEntryScene(node)) extra += "\n★ 启动场景（F5 独立运行从这里开始）";
                    ImGuiNET.ImGui.SetTooltip($"{node.PathLabel}\n{path}\nOrder={node.Order}{extra}");
                }

                // 拖拽场景行 → 视口标签栏（按该场景文件新建/聚焦标签；拖拽不改当前编辑场景）
                if (node.FilePath != null && ImGuiNET.ImGui.BeginDragDropSource())
                {
                    StoneEngine.Editor.Scenes.SceneTabDragDrop.SetSource(node.FilePath);
                    ImGuiNET.ImGui.EndDragDropSource();
                }

                // 自检钩子：让首行（根场景）的右键菜单保持展开，供第 30 帧截帧复核排版。
                // 必须在同一 ID 栈（行内）OpenPopup，才能与下面的 BeginPopupContextItem 对齐。
                if (_app.ForceSceneMenuPopupOnce && isRoot)
				{
                    ImGuiNET.ImGui.OpenPopup("##scene_row_ctx");
					_app.ForceSceneMenuPopupOnce = false; // 一次性：打开后不再每帧重开（避免阻塞其它模态/关闭失效）
				}

                // ★ 行右键菜单：场景级操作（重命名 / 冻结 / 属性 / 另存为 / 移除引用…）。
                //   挂在 Selectable 上（BeginPopupContextItem 用"上一个 item"的矩形，
                //   且它不产生 item —— 所以后面的 SameLine 状态文本仍接在 Selectable 之后）。
                if (ImGuiNET.ImGui.BeginPopupContextItem("##scene_row_ctx"))
                {
                    // 与层级面板共用同一份菜单定义（SceneContextMenu）—— 场景操作只写一遍
                    SceneContextMenu.DrawMenu(_app, workspace, node);
                    ImGuiNET.ImGui.EndPopup();
                }

                // 状态后缀：独立的暗色文本，不参与点击区
                var dim = new System.Numerics.Vector4(0.62f, 0.62f, 0.62f, 1f);
                if (ReferenceEquals(workspace.ActiveNode, node))
                {
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.TextDisabled("当前");
                }
                if (node.IsMissing)
                {
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.90f, 0.55f, 0.35f, 1f), "文件缺失");
                }
                else if (!node.Enabled)
                {
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.TextColored(dim, "已禁用");
                }
            }
            finally
            {
                if (indent > 0f) ImGuiNET.ImGui.Unindent(indent);
            }
        }

        /// <summary>列 1：启用勾选（根场景恒定参与，本列留空）。</summary>
        private void DrawEnabledCell(SceneWorkspace workspace, SceneGraphNode node, bool isRoot)
        {
            ImGuiNET.ImGui.TableSetColumnIndex(1);
            if (isRoot) return;

            bool enabled = node.Enabled;
            if (ImGuiNET.ImGui.Checkbox("##enabled", ref enabled))
                _app.SetSubSceneEnabled(node, enabled);
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("禁用后本场景及其子场景都不参与装配（编辑与运行都不加载）");
        }

        /// <summary>列 2：装配顺序调整（首/末位按钮自动禁用；根场景本列留空）。</summary>
        private void DrawOrderCell(SceneWorkspace workspace, SceneGraphNode node, bool isRoot)
        {
            ImGuiNET.ImGui.TableSetColumnIndex(2);
            if (isRoot) return;

            var siblings = workspace.SiblingsOf(node).OrderBy(c => c.Order).ToList();
            int index = siblings.IndexOf(node);
            int last = siblings.Count - 1;
            bool canUp = index > 0;
            bool canDown = index >= 0 && index < last;

            if (!canUp) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.SmallButton(EditorGlyphs.MoveUp)) _app.MoveSubScene(node, -1);
            if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip("上移装配顺序");
            if (!canUp) ImGuiNET.ImGui.EndDisabled();

            ImGuiNET.ImGui.SameLine();
            if (!canDown) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.SmallButton(EditorGlyphs.MoveDown)) _app.MoveSubScene(node, +1);
            if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip("下移装配顺序");
            if (!canDown) ImGuiNET.ImGui.EndDisabled();
        }

        /// <summary>
        /// 列 3：清屏色。
        /// <para>
        /// 语义：本场景的 <see cref="SceneDocument.ClearColor"/> 是<b>可空</b>的 ——
        /// <c>null</c> 表示「本场景不指定，让上层决定」（勾选「继承上层」）。
        /// </para>
        /// <para>
        /// 交互设计（★ 修过一个会让整列失效的 bug）：
        /// <list type="bullet">
        /// <item>继承时色块<b>只读</b>，但显示的是<b>会继承到的那个颜色</b>（不是空黑色块）—— 让「从哪来」可见；</item>
        /// <item>取消「继承上层」时把该颜色<b>固化成显式值</b>，画面不跳，色块随即转为可编辑；</item>
        /// <item>拖动过程中只改本地草稿，<b>松手/失焦后才</b>写回并重建场景树（否则每帧重建整棵树）。</item>
        /// </list>
        /// 早先的写法是「无论勾选与否都写 <c>null</c>」，于是复选框<b>取消不掉</b>，
        /// 加上继承时色块被禁用 —— 结果继承着的场景根本无法设置显式清屏色，整列是死的。
        /// </para>
        /// <para>
        /// 根场景<b>没有上层</b>，给它写「继承上层」是误导 —— 根场景该开关改称「不指定」，
        /// 不指定时按引擎默认黑处理。
        /// </para>
        /// </summary>
        private void DrawClearColorCell(SceneGraphNode node, bool isRoot)
        {
            ImGuiNET.ImGui.TableSetColumnIndex(3);

            string key = node.PathLabel + "@" + node.Depth;
            bool inherit = node.Document.ClearColor == null;
            Color? inherited = ResolveInheritedColor(node);
            Color shown = inherit ? inherited ?? Color.Black : ParseColor(node.Document.ClearColor);

            if (!_colorDraft.TryGetValue(key, out var draft))
            {
                draft = new System.Numerics.Vector3(shown.R / 255f, shown.G / 255f, shown.B / 255f);
                _colorDraft[key] = draft;
            }

            // 根场景没有可继承的对象，色块始终可编辑；子场景在「继承」时为只读预览
            bool swatchReadOnly = inherit && !isRoot;
            if (swatchReadOnly) ImGuiNET.ImGui.BeginDisabled();
            ImGuiNET.ImGui.SetNextItemWidth(70f);
            if (ImGuiNET.ImGui.ColorEdit3("##clearcolor", ref draft,
                    ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel))
            {
                _colorDraft[key] = draft;
            }
            if (ImGuiNET.ImGui.IsItemDeactivatedAfterEdit())
            {
                _app.SetSceneClearColor(node, ToColor(draft));
                _colorDraft.Remove(key);
            }
            if (swatchReadOnly) ImGuiNET.ImGui.EndDisabled();
            if (ImGuiNET.ImGui.IsItemHovered())
            {
                ImGuiNET.ImGui.SetTooltip(swatchReadOnly
                    ? "只读预览：本场景未指定清屏色，显示的是会从上层继承到的颜色。\n要自定义请取消右侧的继承开关"
                    : "拖动修改本场景的清屏色（松手生效）");
            }

            ImGuiNET.ImGui.SameLine();
            bool inheritChecked = inherit;
            // 「继承上层」对根场景不成立（它没有上层）—— 用「不指定」表述，语义才对
            string toggleLabel = isRoot ? "不指定" : "继承上层";
            if (ImGuiNET.ImGui.Checkbox(toggleLabel, ref inheritChecked))
            {
                _app.SetSceneClearColor(node, NextClearColorForInheritToggle(inheritChecked, inherited));
                _colorDraft.Remove(key);
            }
            if (ImGuiNET.ImGui.IsItemHovered())
            {
                ImGuiNET.ImGui.SetTooltip(isRoot
                    ? "根场景没有上层。勾选「不指定」= 不写显式清屏色，引擎按默认黑处理"
                    : "勾选「继承上层」= 本场景不指定清屏色，让上层决定\n" +
                      "取消勾选 = 改为本场景显式指定（沿用当前预览色，之后可拖动色块修改）");
            }

            // 状态文字：把「这个颜色从哪来」直接写在行里，不靠 tooltip 才能看懂。
            // 继承时把继承到的十六进制也显示出来 —— 只读色块会被 DisabledAlpha 压暗，
            // 只写「来自上层」容易被误读成「会变黑」。
            ImGuiNET.ImGui.SameLine();
            if (inherit)
            {
                string? inheritedHex = SceneWorkspace.ResolveInheritedClearColorHex(node);
                if (inheritedHex != null)
                {
                    ImGuiNET.ImGui.TextDisabled(inheritedHex);
                    EditorUiKit.TopTip("继承自上层");
                }
                else
                {
                    ImGuiNET.ImGui.TextDisabled("黑");
                    EditorUiKit.TopTip(isRoot ? "默认黑" : "继承结果");
                }
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled(node.Document.ClearColor ?? "");
                EditorUiKit.TopTip("本场景显式清屏色");
            }
        }

        /// <summary>
        /// 用户切换「继承上层」时应当写入的清屏色：
        /// 勾选 → <c>null</c>（本场景不指定）；取消 → <b>固化为当前会继承到的颜色</b>
        /// （父链上也没有则黑），这样画面不会跳变、色块随即转为可编辑。
        /// </summary>
        /// <remarks>
        /// 抽成纯函数是为了可被自检断言 —— 早先的实现在这里写死"无论如何都传 null"，
        /// 导致复选框取消不掉、继承中的场景再也设不了显式清屏色（整列失效）。
        /// </remarks>
        internal static Color? NextClearColorForInheritToggle(bool inheritChecked, Color? inherited)
            => inheritChecked ? null : inherited ?? Color.Black;

        /// <summary>
        /// 沿<b>父链</b>取最深的显式清屏色 —— 即本场景取消「继承」时应当固化的颜色。
        /// 语义实现在 <see cref="SceneWorkspace.ResolveInheritedClearColorHex"/>（可脱离 UI 回归）。
        /// </summary>
        private static Color? ResolveInheritedColor(SceneGraphNode node)
        {
            string? hex = SceneWorkspace.ResolveInheritedClearColorHex(node);
            return string.IsNullOrEmpty(hex) ? null : ParseColor(hex);
        }

        private static Color ToColor(System.Numerics.Vector3 v) => new(
            (byte)Math.Clamp(v.X * 255f, 0f, 255f),
            (byte)Math.Clamp(v.Y * 255f, 0f, 255f),
            (byte)Math.Clamp(v.Z * 255f, 0f, 255f));

        /// <summary>列 4：移除引用（不删磁盘文件；根场景本列留空）。</summary>
        private void DrawActionCell(SceneGraphNode node, bool isRoot)
        {
            ImGuiNET.ImGui.TableSetColumnIndex(4);
            if (isRoot) return;

            if (ImGuiNET.ImGui.SmallButton("移除引用"))
                _app.RemoveSubSceneReference(node);
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("只移除父场景里的引用，不删除磁盘文件");
        }

        // 场景行的右键菜单与弹窗已收敛到 SceneContextMenu（与层级面板共用同一份定义）——
        // 见 DrawNameCell 的调用点。此处不再保留第二份实现（两份实现 = 改一处漏一处）。

        // ==================== 页脚 ====================

        private void DrawFooter(SceneWorkspace workspace)
        {
            if (!workspace.HasUnsavedChanges && !workspace.HasMissingFiles
                && _app.SceneGraphWarnings.Count == 0) return;
            ImGuiNET.ImGui.Separator();
            if (workspace.HasUnsavedChanges)
            {
                ImGuiNET.ImGui.TextColored(EditorUiTheme.Warning, $"未保存  {workspace.DirtyCount}");
                EditorUiKit.TopTip("未保存改动的场景数  Ctrl+Alt+S 保存全部");
                if (workspace.HasMissingFiles || _app.SceneGraphWarnings.Count > 0)
                    ImGuiNET.ImGui.SameLine(0f, 12f);
            }
            if (workspace.HasMissingFiles || _app.SceneGraphWarnings.Count > 0)
            {
                string warnings = _app.SceneGraphWarnings.Count > 0
                    ? string.Join("\n", _app.SceneGraphWarnings)
                    : "存在缺失的场景文件";
                ImGuiNET.ImGui.TextColored(EditorUiTheme.Warning,
                    workspace.HasMissingFiles ? "文件缺失" : $"警告 {_app.SceneGraphWarnings.Count}");
                EditorUiKit.TopTip(warnings);
            }
        }

        private static Color ParseColor(string? hex)
        {
            if (string.IsNullOrEmpty(hex)) return Color.Black;
            try
            {
                var el = System.Text.Json.JsonSerializer.SerializeToElement(hex);
                return SceneAssetSerializer.ValueToClr(el, typeof(Color)) as Color? ?? Color.Black;
            }
            catch { return Color.Black; }
        }
    }
}
