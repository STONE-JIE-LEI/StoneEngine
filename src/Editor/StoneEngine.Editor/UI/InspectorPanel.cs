using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Animation;
using StoneEngine.Core;
using StoneEngine.Editor.Gui;
using StoneEngine.Editor.UI.PropertyEditors;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Shader;
using StoneEngine.Rendering.Sprites;
using StoneEngine.SceneAssets;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using Quaternion = Microsoft.Xna.Framework.Quaternion;
using MathHelper = Microsoft.Xna.Framework.MathHelper;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 检查器面板：按 [SceneProperty] 元数据渲染选中节点的组件与属性编辑器。
    /// 属性变更走 _app.SetProperty（文档 + 实况组件 + 撤销命令）。
    /// </summary>
    public sealed class InspectorPanel
    {
        private readonly EditorApp _app;
        private readonly PropertyFieldHost _propertyFields;
        private readonly PropertyGroupRegistry _propertyGroups;

        // TrackPlayer 自带轨道的编辑选择（同一时间只编辑一条轨道/一个关键帧）
        private Guid _trackPlayerOwnerGuid;
        private int _trackPlayerTrackIndex = -1;
        private Guid _tweenSpecOwnerGuid;
        private int _tweenSpecIndex = -1;
        private int _trackPlayerKeyIndex = -1;

        public InspectorPanel(EditorApp app)
        {
            _app = app;
            _propertyFields = new PropertyFieldHost(
                "Inspector",
                PropertyDrawerRegistry.CreateDefault(),
                new EditorPropertyEditorServices(app));
            _propertyGroups = PropertyGroupRegistry.CreateDefault();
        }

        public void Draw()
        {
            // 默认布局：停靠在视口右侧（仅首次生效，用户拖动后写入 imgui.ini 不再覆盖）
            var vp = ImGuiNET.ImGui.GetMainViewport();
            float sideW = vp.WorkSize.X * 0.25f;
            // 高度排除底部状态栏，避免面板延伸到状态栏下方
            float panelH = vp.WorkSize.Y - 24f;

            bool open = _app.Flags.ShowInspector;
            if (!ImGuiNET.ImGui.Begin("检查器", ref open))
            {
                if (!open) _app.Flags.ShowInspector = false; // × 关闭 → 同步视图标志
                ImGuiNET.ImGui.End();
                return;
            }

            try
            {
            // GUI 编辑模式：检查器切换为「界面资产 + 控件专属属性/事件」专属面板。
            // 组合控件编辑：检查器复用同一 GUI 会话专属面板（根面板颜色/控件属性/事件）。
            // 但焦点一旦到游戏视口/层级/场景，立即让位给节点检查器。
            GuiEditSession? guiSession = _app.ShowCompositeInspector
                ? _app.ActiveCompositeSession
                : (_app.GuiEditMode ? _app.ActiveGuiSession : null);
            GuiEditorPanel? guiPanel = guiSession == null ? null : _app.GuiEditorPanelResolver?.Invoke(guiSession);
            if (guiPanel != null)
            {
                guiPanel.DrawInspector();
                return;
            }
            var node = _app.FindSelectedDocNode();
            if (node == null)
            {
                // 未选中节点：直接返回（窗口的 End 由方法尾部 finally 兜底，保证异常/正常路径都配对）
                ImGuiNET.ImGui.TextDisabled("未选择节点");
                return;
            }

            // —— 节点名 / 启用 ——
            string name = _app.RenameBuffer;
            bool nameEnter = ImGuiNET.ImGui.InputTextWithHint("##node_name", "名称", ref name, 128,
                ImGuiInputTextFlags.EnterReturnsTrue);
            EditorUiKit.TopTip("节点名称");
            // 2026-12-22：节点重命名不再只认回车——失焦（点别处/切面板）时也要提交；
            // Enter 与失焦可能同帧都成立，RenameNode 内部 oldName==name 幂等，不会产生双撤销。
            bool nameDeactivated = ImGuiNET.ImGui.IsItemDeactivatedAfterEdit();
            if (nameEnter || nameDeactivated)
                _app.RenameNode(name);
            _app.RenameBuffer = name;

            bool enabled = node.Enabled;
            if (ImGuiNET.ImGui.Checkbox("启用", ref enabled) && enabled != node.Enabled)
                _app.SetNodeEnabled(enabled);

            // 只读标识（普通节点不可修改，仅展示）：与启用同一行，标签不占右侧说明位。
            ImGuiNET.ImGui.SameLine(0f, 14f);
            ImGuiNET.ImGui.BeginDisabled();
            bool readOnly = node.IsReadOnly;
            ImGuiNET.ImGui.Checkbox("只读", ref readOnly);
            ImGuiNET.ImGui.EndDisabled();
            EditorUiKit.TopTip("只读节点");

            // —— 时间缩放 ——
            var tsMode = node.TimeScaleMode;
            var tsModeNames = System.Enum.GetNames(typeof(TimeScaleMode));
            int tsSel = (int)tsMode;
            ImGuiNET.ImGui.TextDisabled("时间缩放");
            float tsAvail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            ImGuiNET.ImGui.SetNextItemWidth(MathF.Max(96f, tsAvail * 0.42f));
            if (ImGuiNET.ImGui.Combo("##ts_mode", ref tsSel, tsModeNames, tsModeNames.Length))
                _app.SetNodeTimeScaleMode((TimeScaleMode)tsSel);
            EditorUiKit.TopTip("时间缩放模式");
            ImGuiNET.ImGui.SameLine(0f, 6f);

            float tsVal = node.TimeScale;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.DragFloat("##ts_val", ref tsVal, 0.05f, 0f, 10f, "%.2f"))
                _app.SetNodeTimeScale(tsVal);
            EditorUiKit.TopTip("时间缩放");

            // —— 身份信息（只读） ——
            ImGuiNET.ImGui.Separator();

            // —— 节点自身的可检查属性 / 操作 / 方法（与组件检查器同一套渲染）——
            //    普通 Node 没有 [SceneProperty]/[SceneAction]/[SceneMethod] ⇒ 整个区块不显示
            //    （这正是"大多数节点看起来没有属性"的原因；TileMap 这类特殊节点则会有）。
            // ★ 检查器正文全局换行（0 = 面板右边界）：属性名/说明/告警等长文本一律换行，不再被裁掉
            ImGuiNET.ImGui.PushTextWrapPos(0f);   // ★ 检查器正文全局换行
            DrawNodeSection(node);

            // —— 节点专属区块（特殊节点的属性/数据编辑，如 TileMap 的图层/瓦片集/地图信息）——
            //    由模块自查注册（NodeInspectorSections.Register），检查器不硬编码任何节点类型。
            NodeInspectorSections.DrawAll(_app, _app.LiveNodeOf(node.Guid));

            ImGuiNET.ImGui.SeparatorText("组件");

            foreach (var comp in node.Components.ToList())
                DrawComponent(node, comp);

            // —— 添加组件：等宽按钮，点击弹出选择面板 ——
            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.Button("+ 添加组件", new Vector2(ImGuiNET.ImGui.GetContentRegionAvail().X, 0)))
                ImGuiNET.ImGui.OpenPopup("##addcomp_popup");

            // 自检：强制打开菜单并保持（该菜单只在点击时出现，不给钩子就没法用截帧复核它的排版）。
            // 注意不要在这里清标志 —— 只开一帧的话，弹窗在下一帧就被关掉，截帧（第 30 帧）看不到。
            if (_app.ForceAddComponentPopupOnce)
                ImGuiNET.ImGui.OpenPopup("##addcomp_popup");

            if (ImGuiNET.ImGui.BeginPopup("##addcomp_popup"))
            {
                DrawAddComponentMenu(node);
                ImGuiNET.ImGui.EndPopup();
            }
            }
            finally
            {
                // 异常安全：无论正文是否抛异常都配对 End（防止 cimgui "Missing End()" 断言崩溃）
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowInspector = false; // × 关闭 → 同步视图标志
            }
        }

        /// <summary>「添加组件」菜单的搜索过滤串（跨帧保留，清空即显示全部）。</summary>
        private string _addComponentFilter = string.Empty;

        /// <summary>
        /// 「添加组件」菜单：<b>按模块分组 + 搜索过滤</b>。
        /// <para>
        /// 引擎接入后组件总数已达数十个，平铺一列无法使用；分组名取自组件类型的命名空间前缀
        /// （见 <see cref="ModuleGroupOf"/>），与「引擎有哪些模块」一一对应。
        /// </para>
        /// </summary>
        private void DrawAddComponentMenu(SceneNodeData node)
        {
            ImGuiNET.ImGui.TextDisabled("选择要添加的组件");
            ImGuiNET.ImGui.SetNextItemWidth(280f);
            ImGuiNET.ImGui.InputTextWithHint("##addcomp_filter", "搜索组件名…", ref _addComponentFilter, 64);
            ImGuiNET.ImGui.Separator();

            // 先物化成候选列表：后面要在循环里 AddComponent（会重建文档），不能边枚举边改
            var candidates = new List<(string Key, Type Type, string Group)>();
            Type? nodeType = StoneEngine.SceneAssets.SceneBuilder.ResolveNodeType(node.NodeType)
                             ?? typeof(StoneEngine.Nodes.Node);
            foreach (var (key, type) in _app.Registry.Enumerate())
            {
                // 排除 Required 组件（如 Transform，已由系统自动添加）
                if (EditorApp.IsRequiredComponent(type)) continue;
                // 只允许功能节点专属组件出现在其对应节点上（普通节点不列 UIDesktop/TileMapCollision2D 等）
                if (!SceneComponentRegistry.IsAllowedForNodeType(type, nodeType)) continue;
                // 排除已存在的组件（避免重复）
                if (node.Components.Any(c => c.Type == key)) continue;
                // 搜索过滤
                if (!string.IsNullOrEmpty(_addComponentFilter) &&
                    type.Name.IndexOf(_addComponentFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                candidates.Add((key, type, ModuleGroupOf(type)));
            }

            if (candidates.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled(string.IsNullOrEmpty(_addComponentFilter)
                    ? "无可用组件"
                    : $"无匹配组件：{_addComponentFilter}");
                return;
            }

            if (!ImGuiNET.ImGui.BeginChild("##addcomp_scroll", new Vector2(300f, 340f)))
            {
                ImGuiNET.ImGui.EndChild();
                return;
            }
            try
            {
                foreach (var group in candidates.GroupBy(c => c.Group).OrderBy(g => EditorApp.ModuleGroupSortKey(g.Key)))
                {
                    ImGuiNET.ImGui.PushID("grp_" + group.Key);
                    bool open = ImGuiNET.ImGui.CollapsingHeader($"{group.Key}（{group.Count()}）",
                        ImGuiTreeNodeFlags.DefaultOpen);
                    ImGuiNET.ImGui.PopID();
                    if (!open) continue;

                    foreach (var (key, type, _) in group.OrderBy(c => c.Type.Name, StringComparer.Ordinal))
                    {
                        if (ImGuiNET.ImGui.Selectable(type.Name))
                        {
                            _app.AddComponent(node.Guid, key);
                            ImGuiNET.ImGui.CloseCurrentPopup();
                            return;
                        }
                    }
                }
            }
            finally
            {
                ImGuiNET.ImGui.EndChild();
            }
        }

        /// <summary>按命名空间前缀把组件归类到「模块」分组（映射表在 EditorApp，供菜单与自检共用）。</summary>
        private static string ModuleGroupOf(Type type) => EditorApp.ModuleGroupNameOf(type);

        /// <summary>
        /// <b>「节点属性」区块</b>：把节点自身声明的 <c>[SceneProperty]</c>（属性）、<c>[SceneAction]</c>（操作）、
        /// <c>[SceneMethod]</c>（方法）<b>原封不动</b>地暴露出来，渲染路径与组件检查器<b>同一套</b>
        /// （复用 <see cref="DrawComponent"/>：同样的行控件、同样的资源下拉、同样的撤销/落盘）。
        /// <para>
        /// ★ 设计原则：<b>节点自己的属性就该长在节点上</b> —— 例如"地图数据"是 TileMap 节点的固有属性，
        /// 塞进 <c>TileMapRenderer</c> 会让节点语义漏进组件。绝大多数节点<b>没有</b>可编辑属性是因为
        /// 基类 <see cref="StoneEngine.Nodes.Node"/> 本身就没有（而非"节点不能有属性"）；
        /// TileMap 这类"特殊节点"（对标 Godot 的专用节点）会比普通节点复杂得多。
        /// </para>
        /// </summary>
        private void DrawNodeSection(SceneNodeData node)
        {
            string typeKey = EditorApp.NodePropertyKeyFor(node) ?? typeof(StoneEngine.Nodes.Node).FullName!;
            var type = _app.ResolvePropertyHostType(node.Guid, typeKey);
            if (type == null) return;

            bool hasProps = ScenePropertyReflection.GetProperties(type).Count > 0;
            bool hasActions = StoneEngine.Core.SceneActionReflection.GetActions(type).Count > 0;
            bool hasMethods = StoneEngine.Core.SceneMethodReflection.GetMethods(type).Count > 0;
            if (!hasProps && !hasActions && !hasMethods) return;   // 普通节点：不显示

            ImGuiNET.ImGui.Text("节点属性");
            // 合成宿主：Properties 直接指向 node.Properties（写入即落文档），Type = 节点类型全名
            var host = new SceneComponentData { Type = typeKey, Properties = node.Properties };
            DrawComponent(node, host, nodeSection: true);

            // 烘焙入口只在「矢量内容」区块（导出/预览/命名）—— 此处不再重复一个"烘焙预览"按钮
            ImGuiNET.ImGui.Separator();
        }

        /// <param name="nodeSection">
        /// 该区块是否代表<b>节点自身</b>（而不是节点上的组件）：为真时不渲染"× 删除组件"按钮
        /// （节点不能删自己），其余渲染完全一致。
        /// </param>
        private void DrawComponent(SceneNodeData node, SceneComponentData comp, bool nodeSection = false)
        {
            var type = _app.ResolvePropertyHostType(node.Guid, comp.Type);
            bool isRequired = nodeSection || EditorApp.IsRequiredComponent(type);
            // 组件标题只显示类名；命名空间+类名留在底部类型注释。
            // 注意：label 必须恒定（不随焦点变化），否则 ImGui 树节点 ID 改变 → 展开状态丢失/错位。
            // 焦点高亮改用 Header 背景色，不改变文本。
            string displayName = type?.Name ?? comp.Type;

            // 自检模式下强制展开所有组件，便于捕获属性渲染异常
            if (_app.IsSelfCheck)
            {
                ImGuiNET.ImGui.SetNextItemOpen(true, ImGuiCond.Always);
            }

            ImGuiNET.ImGui.PushID(comp.Type);

            float btnW = ImGuiNET.ImGui.GetFrameHeight();

            // 删除按钮在行首（先渲染按钮，Tab 栏紧随其后占满剩余宽度——按顺序布局，物理上不可能重叠）
            if (!isRequired)
            {
                if (ImGuiNET.ImGui.Button("×", new Vector2(btnW, btnW)))
                {
                    ImGuiNET.ImGui.PopID();
                    _app.RemoveComponent(node.Guid, comp.Type);
                    return;
                }
                ImGuiNET.ImGui.SameLine();
            }

            // 焦点组件：Header 高亮（仅改颜色，不改 label / 树 ID）
            bool isFocused = _app.EditComponentKey == comp.Type;
            if (isFocused)
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.27f, 0.5f, 0.82f, 0.75f));

            // 组件头部 Tab：占当前剩余全部宽度；点击整行 → 设为视口编辑焦点（只调度该组件的 Provider）
            ImGuiNET.ImGui.SetNextItemWidth(ImGuiNET.ImGui.GetContentRegionAvail().X);
            // ★ 有实例覆盖的组件默认展开：否则 [覆盖] 标记藏在折叠头里，用户根本发现不了
            // 与 Unity / Godot 一致：选中节点后组件默认展开，属性立即可见；可手动折叠。
            ImGuiTreeNodeFlags compFlags = ImGuiTreeNodeFlags.Framed | ImGuiTreeNodeFlags.NoTreePushOnOpen
                                          | ImGuiTreeNodeFlags.DefaultOpen;
            if (_app.IsSelfCheck) compFlags |= ImGuiTreeNodeFlags.DefaultOpen;
            if (_app.HasTemplateOverrideForHost(node, comp.Type)) compFlags |= ImGuiTreeNodeFlags.DefaultOpen;
            bool open = ImGuiNET.ImGui.TreeNodeEx(displayName, compFlags);
            if (isFocused)
                ImGuiNET.ImGui.PopStyleColor();
            if (ImGuiNET.ImGui.IsItemClicked())
                _app.EditComponentKey = comp.Type;

            ImGuiNET.ImGui.PopID();

            if (!open) return;

            if (type == null)
            {
                ImGuiNET.ImGui.TextColored(new Vector4(1f, 0.6f, 0.2f, 1f), $"未知组件类型：{comp.Type}");
                return;
            }

            var infos = ScenePropertyReflection.GetProperties(type);
            bool isSprite = type == typeof(Sprite);
            bool isText = type == typeof(StoneEngine.Rendering.Text.Text);

            // ★ 编辑功能区块（[SceneAction]）：依赖不满足时**不渲染入口**，改为在属性区顶部给灰字 + 一键补齐。
            DrawActionDependencyHint(node, comp, type);

            // 先按既有规则过滤出本组件真正要画的属性，再交给共享分组注册表规划。
            // 这样阴影参数等语义面板与材质/轨道等专用区块各司其职，不会重复渲染。
            var renderInfos = new List<ScenePropertyInfo>(infos.Count);
            foreach (var info in infos)
            {
                // ★ 材质相关属性统一收进组件的「材质」子面板（Sprite/Text 共用 DrawMaterialSection）：
                //   避免"没加材质也占 N 行"，也把材质参数与它的着色器放在一起。
                if (isSprite && SpriteMaterialPropNames.Contains(info.Name)) continue;
                if (isText && TextMaterialPropNames.Contains(info.Name)) continue;
                // TrackPlayer 的轨道列表由下方专属「轨道」区编辑（需要节点/属性/关键帧三段 UI，
                // 通用容器编辑器只能显示类型名，放这里会重复且不可用）。
                if (type == typeof(TrackPlayer) && info.Name == nameof(TrackPlayer.Tracks)) continue;
                // TweenComponent 的补间列表由专属「补间」区编辑（通道类型决定起点/终点用 float 还是 Vector2）。
                if (type == typeof(TweenComponent) && info.Name == nameof(TweenComponent.TweenSpecs)) continue;
                renderInfos.Add(info);
            }

            IReadOnlyList<PropertyGroupPlanItem> plan =
                _propertyGroups.BuildPlan(renderInfos, type, comp.Type);
            foreach (PropertyGroupPlanItem item in plan)
            {
                if (item.Group != null)
                {
                    DrawPropertyGroup(node, comp, item.Group);
                }
                else if (item.Single != null)
                {
                    DrawInspectorPropertyRow(node, comp, item.Single);
                }
            }

            if (isSprite)
                DrawSpriteNineSliceEditor(node, comp);
            if (isSprite)
                DrawSpriteMaterialSection(node, comp, infos);
            if (isText)
                DrawTextMaterialSection(node, comp, infos);

            // 脚本组件：追加 [ScriptField] 字段编辑区（按所选脚本类反射）
            if (type == typeof(StoneEngine.Script.API.ScriptComponent))
                DrawScriptFields(node, comp);

            // TrackPlayer 轨道编辑（紧跟组件属性；方法/操作按钮排在后面）
            if (type == typeof(TrackPlayer))
                DrawTrackPlayerSection(node, comp);

            if (type == typeof(TweenComponent))
                DrawTweenComponentSection(node, comp);

            // 场景方法：至少一个 [SceneMethod] 才创建「方法」面板（按钮列表，点击执行一次）
            DrawSceneMethods(node, comp, type);

            // 编辑功能：至少一个 [SceneAction] 才创建「操作」面板（依赖满足才显示入口）
            DrawSceneActions(node, comp, type);
        }

        /// <summary>绘制单条 Inspector 属性行（读数 / 锁定判定 / 异常隔离集中在此，供普通行与分组面板复用）。</summary>
        private void DrawInspectorPropertyRow(SceneNodeData node, SceneComponentData comp, ScenePropertyInfo info)
        {
            try
            {
                object? current = _app.GetProperty(node.Guid, comp.Type, info.Name);
                if (current == null && info.PropertyType == typeof(string)) current = string.Empty;
                bool locked = _app.IsComponentPropertyLocked(node.Guid, comp.Type, info.Name);
                DrawProperty(node, comp, info, current, locked);
            }
            catch (Exception ex)
            {
                System.Console.WriteLine($"[ERR] DrawProperty '{info.Name}' ({info.PropertyType}): {ex}");
                ImGuiNET.ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), $"{info.Label}: 渲染异常");
            }
        }

        /// <summary>
        /// 渲染注册表规划出的属性列表面板（如「阴影参数」）。与材质区块一致：
        /// 默认折叠、展开后缩进绘制组内全部属性；自检强制展开便于截帧。
        /// </summary>
        private void DrawPropertyGroup(SceneNodeData node, SceneComponentData comp, PropertyGroupSection group)
        {
            ImGuiNET.ImGui.PushID("propgroup_" + group.Definition.Key);
            try
            {
                if (_app.IsSelfCheck) ImGuiNET.ImGui.SetNextItemOpen(true, ImGuiCond.Always);
                ImGuiTreeNodeFlags flags = group.Definition.DefaultOpen
                    ? ImGuiTreeNodeFlags.DefaultOpen
                    : ImGuiTreeNodeFlags.None;
                bool open = ImGuiNET.ImGui.CollapsingHeader(group.Definition.Title, flags);
                if (!open) return;
                ImGuiNET.ImGui.Indent(14f);
                try
                {
                    foreach (ScenePropertyInfo info in group.Properties)
                        DrawInspectorPropertyRow(node, comp, info);
                }
                finally { ImGuiNET.ImGui.Unindent(14f); }
            }
            finally { ImGuiNET.ImGui.PopID(); }
        }

        // ==================== 编辑功能（SceneAction）区块 ====================

        /// <summary>
        /// <b>依赖提示</b>：组件声明了 <c>[SceneAction]</c> 但依赖组件缺失时，
        /// 在属性区顶部显示一行灰字说明，并提供「一键补齐」按钮；<b>入口按钮本身不渲染</b>。
        /// <para>判据与提示文案都来自 <c>[SceneAction]</c> 元数据（<see cref="SceneActionReflection.EvaluateDependencies"/>）。</para>
        /// </summary>
        private void DrawActionDependencyHint(SceneNodeData node, SceneComponentData comp, Type type)
        {
            var actions = StoneEngine.Core.SceneActionReflection.GetActions(type);
            if (actions.Count == 0) return;

            foreach (var info in actions)
            {
                var dep = EvaluateActionDependency(node, info);
                if (dep.Satisfied || dep.Hint.Length == 0) continue;

                ImGuiNET.ImGui.TextColored(new Vector4(0.85f, 0.75f, 0.45f, 1f), "缺少依赖");
                if (dep.CanFix)
                {
                    ImGuiNET.ImGui.SameLine();
                    string fixKey = dep.MissingTypeName!;
                    var fixType = _app.Registry.Resolve(fixKey);
                    bool alreadyThere = fixType != null && node.Components.Any(c => c.Type == fixKey);
                    ImGuiNET.ImGui.PushID($"action_fix_{comp.Type}_{info.Name}");
                    ImGuiNET.ImGui.BeginDisabled(alreadyThere);
                    if (ImGuiNET.ImGui.SmallButton(dep.FixLabel!))
                    {
                        if (!_app.AddComponent(node.Guid, fixKey))
                            StoneEngine.Core.DebugLog.Warn($"[编辑功能] 添加依赖组件失败：{fixKey}");
                        else
                            StoneEngine.Core.DebugLog.Info($"[编辑功能] 已为节点「{node.Name}」添加依赖组件 {fixKey}");
                    }
                    ImGuiNET.ImGui.EndDisabled();
                    ImGuiNET.ImGui.PopID();
                }
                break;
            }
        }

        /// <summary>
        /// 「操作」面板：列举组件声明的 <c>[SceneAction]</c>。
        /// <c>Kind=Invoke</c> 点击即反射执行；<c>Kind=OpenDialog</c> 交给 <see cref="SceneActionRegistry"/> 分派到对话框。
        /// <b>依赖不满足的入口不渲染</b>（提示见 <see cref="DrawActionDependencyHint"/>）。
        /// </summary>
        private void DrawSceneActions(SceneNodeData node, SceneComponentData comp, Type type)
        {
            var actions = CollectVisibleActions(node, type);
            if (actions.Count == 0) return;

            ImGuiNET.ImGui.Separator();
            if (!ImGuiNET.ImGui.CollapsingHeader($"操作 ({actions.Count})##sceneactions_{comp.Type}"))
                return;

            foreach (var info in actions)
            {
                if (ImGuiNET.ImGui.Button(info.DisplayLabel, new Vector2(-1f, 0f)))
                {
                    // 实况宿主：节点属性/操作 ⇒ 节点本身；组件 ⇒ 同型组件（统一走 FindLivePropertyHost）
                    object? instance = _app.FindLivePropertyHost(node.Guid, comp.Type);
                    var ctx = new SceneActionContext(_app, node.Guid, comp.Type, instance, info);
                    if (!SceneActionRegistry.Dispatch(ctx, out string? error))
                    {
                        _methodStatusMsg = $"失败：{error}";
                        _methodStatusOk = false;
                        _methodStatusUntil = ImGuiNET.ImGui.GetTime() + 2.5;
                    }
                }
            }
        }

        /// <summary>依赖判定（唯一接触文档组件列表的地方；类型键 = <c>type.FullName</c>）。</summary>
        private static SceneActionDependencyResult EvaluateActionDependency(SceneNodeData node, SceneActionInfo info)
            => SceneActionReflection.EvaluateDependencies(info,
                typeName => node.Components.Any(c => string.Equals(c.Type, typeName, StringComparison.Ordinal)));

        /// <summary>收集"依赖已满足"的编辑功能（无依赖的恒满足 ⇒ 总是显示）。</summary>
        private static List<SceneActionInfo> CollectVisibleActions(SceneNodeData node, Type type)
            => SceneActionReflection.GetActions(type)
                .Where(a => SceneActionReflection.EvaluateDependencies(a,
                    typeName => node.Components.Any(c => string.Equals(c.Type, typeName, StringComparison.Ordinal))).Satisfied)
                .ToList();

        // ==================== 场景方法（SceneMethod）面板 ====================

        /// <summary>方法面板的瞬态反馈（2.5s 渐隐；与 AtlasSplitPanel.FlashStatus 同款面板内反馈模式）。</summary>
        private string? _methodStatusMsg;
        private bool _methodStatusOk;
        private double _methodStatusUntil;

        /// <summary>
        /// 「方法」面板：列举组件声明的 <c>[SceneMethod]</c> 方法（仅无参），按钮点击执行一次。
        /// 调用经 <see cref="EditorApp.InvokeSceneMethod"/> 统一入口（异常吞成反馈，不崩编辑器）。
        /// </summary>
        private void DrawSceneMethods(SceneNodeData node, SceneComponentData comp, Type type)
        {
            var methods = SceneMethodReflection.GetMethods(type);
            if (methods.Count == 0) return;   // 未声明任何 SceneMethod ⇒ 不创建面板

            ImGuiNET.ImGui.Separator();
            // label 恒定（含稳定 ID 后缀），避免展开状态错位
            if (!ImGuiNET.ImGui.CollapsingHeader($"方法 ({methods.Count})##scenemethods_{comp.Type}"))
                return;

            var live = _app.FindLiveNode(node.Guid);
            if (live == null)
            {
                ImGuiNET.ImGui.TextDisabled("场景未装载");
                return;
            }

            foreach (var mi in methods)
            {
                if (ImGuiNET.ImGui.Button(mi.DisplayLabel, new Vector2(-1f, 0f)))
                {
                    bool ok = _app.InvokeSceneMethod(live, comp.Type, mi, out var error);
                    _methodStatusMsg = ok ? $"已执行：{mi.DisplayLabel}" : $"失败：{error}";
                    _methodStatusOk = ok;
                    _methodStatusUntil = ImGuiNET.ImGui.GetTime() + 2.5;
                }
            }

            if (_methodStatusMsg != null)
            {
                double now = ImGuiNET.ImGui.GetTime();
                if (now >= _methodStatusUntil)
                {
                    _methodStatusMsg = null;
                }
                else
                {
                    float alpha = (float)Math.Clamp((_methodStatusUntil - now) / 0.6, 0.0, 1.0);
                    ImGuiNET.ImGui.TextColored(
                        _methodStatusOk ? new Vector4(0.3f, 1f, 0.4f, alpha) : new Vector4(1f, 0.4f, 0.4f, alpha),
                        _methodStatusMsg);
                }
            }
        }

        /// <summary>
        /// 绘制 ScriptComponent 引用的 [ScriptField] 字段编辑区：
        /// 按脚本类（来自运行时编译程序集）反射字段并读写文档中 Properties["ScriptFields"]。
        /// </summary>
        private void DrawScriptFields(SceneNodeData node, SceneComponentData comp)
        {
            string scriptName = comp.Properties.TryGetValue("ScriptTypeFullName", out var el)
                && el is System.Text.Json.JsonElement e && e.ValueKind == System.Text.Json.JsonValueKind.String
                ? e.GetString() ?? string.Empty
                : string.Empty;
            if (string.IsNullOrEmpty(scriptName)) return;

            var behType = StoneEngine.Script.Scripts.BehaviourTypes.FirstOrDefault(t => t.FullName == scriptName);
            if (behType == null)
            {
                ImGuiNET.ImGui.TextColored(new Vector4(1f, 0.6f, 0.2f, 1f), "脚本未编译或不存在");
                return;
            }

            var fields = StoneEngine.Script.ScriptFieldReflection.GetFields(behType);
            if (fields.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("无脚本字段");
                return;
            }

            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextDisabled("脚本字段");
            foreach (var field in fields)
            {
                // 首期只切旧分支已支持的 6 类；Color/Vector3/Quaternion/Size 等保持原「暂不支持」提示。
                if (!ScriptFieldBinding.IsSupported(field))
                {
                    RowLabel(field.Name);
                    ImGuiNET.ImGui.TextDisabled($"不支持的类型  {field.FieldType.Name}");
                    continue;
                }
                var binding = new ScriptFieldBinding(_app, node, scriptName, field);
                _propertyFields.Draw(binding, ScriptFieldBinding.BuildOptions(field));
            }
        }

        // ==================== Sprite「材质」子面板 ====================

        /// <summary>材质的全部属性名（统一收进「材质」子面板，不再零散排在组件属性里）。</summary>
        private static readonly HashSet<string> SpriteMaterialPropNames = new(StringComparer.Ordinal)
        {
            nameof(Sprite.MaterialEnabled),
            nameof(Sprite.MaterialMainTextureName),
            nameof(Sprite.MaterialNormalMapName),
            nameof(Sprite.MaterialEmissiveMapName),
            nameof(Sprite.MaterialShaderName),
            nameof(Sprite.MaterialParams),
        };

        /// <summary>
        /// Text 的材质属性名（收进 Text 的「材质」子面板）。
        /// ★ 无 Normal/Emissive 槽 —— Text 不参与法线/自发光烘焙管线，没有消费方的属性就是静默失效属性。
        /// </summary>
        private static readonly HashSet<string> TextMaterialPropNames = new(StringComparer.Ordinal)
        {
            nameof(StoneEngine.Rendering.Text.Text.MaterialEnabled),
            nameof(StoneEngine.Rendering.Text.Text.MaterialMainTextureName),
            nameof(StoneEngine.Rendering.Text.Text.MaterialShaderName),
            nameof(StoneEngine.Rendering.Text.Text.MaterialParams),
        };

        private bool _spriteSliceOpen;
        private int _spriteSliceDrag = -1;

        /// <summary>
        /// Sprite 的自定义九宫格切分：复用 <see cref="NineSliceEditor"/>，
        /// 与画布纹理、GUI 背景共用同一套切分交互。
        /// </summary>
        private void DrawSpriteNineSliceEditor(SceneNodeData node, SceneComponentData comp)
        {
            ImGuiNET.ImGui.SeparatorText("九宫格切分");

            object? rawName = _app.GetProperty(node.Guid, comp.Type, "TextureName");
            string? textureName = rawName as string;
            var texture = string.IsNullOrEmpty(textureName)
                ? null
                : _app.GetService<StoneEngine.Core.IResourceManager>()?.Load<Microsoft.Xna.Framework.Graphics.Texture2D>(textureName!);

            int texW = texture?.Width ?? 0;
            int texH = texture?.Height ?? 0;
            if (texW <= 0 || texH <= 0)
            {
                ImGuiNET.ImGui.TextDisabled("纹理未装载");
                return;
            }

            float width = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (ImGuiNET.ImGui.Button(_spriteSliceOpen ? "收起切分面板" : "自定义切分…",
                    new System.Numerics.Vector2(width, 0f)))
                _spriteSliceOpen = !_spriteSliceOpen;
            if (!_spriteSliceOpen) return;

            int l = ToInt(_app.GetProperty(node.Guid, comp.Type, nameof(Sprite.NineSliceLeft)));
            int t = ToInt(_app.GetProperty(node.Guid, comp.Type, nameof(Sprite.NineSliceTop)));
            int r = ToInt(_app.GetProperty(node.Guid, comp.Type, nameof(Sprite.NineSliceRight)));
            int b = ToInt(_app.GetProperty(node.Guid, comp.Type, nameof(Sprite.NineSliceBottom)));
            var border = new StoneEngine.Rendering.NineSliceBorder(l, t, r, b);

            if (!NineSliceEditor.Draw("sprite_" + node.Guid.ToString("N").Substring(0, 6),
                    _app.GetTextureHandle(textureName), texW, texH, ref border, ref _spriteSliceDrag))
                return;

            _app.SetProperty(node.Guid, comp.Type, nameof(Sprite.NineSliceLeft), border.Left);
            _app.SetProperty(node.Guid, comp.Type, nameof(Sprite.NineSliceTop), border.Top);
            _app.SetProperty(node.Guid, comp.Type, nameof(Sprite.NineSliceRight), border.Right);
            _app.SetProperty(node.Guid, comp.Type, nameof(Sprite.NineSliceBottom), border.Bottom);
        }

        /// <summary>属性值转 int（GetProperty 返回 object；null/类型不符按 0）。</summary>
        private static int ToInt(object? value)
            => value switch
            {
                int i => i,
                float f => (int)MathF.Round(f),
                _ => 0,
            };

        private void DrawSpriteMaterialSection(SceneNodeData node, SceneComponentData comp,
            IReadOnlyList<ScenePropertyInfo> infos)
            => DrawMaterialSection(node, comp, infos, SpriteMaterialPropNames,
                nameof(Sprite.MaterialEnabled), nameof(Sprite.MaterialParams),
                new[]
                {
                    nameof(Sprite.MaterialMainTextureName),
                    nameof(Sprite.MaterialNormalMapName),
                    nameof(Sprite.MaterialEmissiveMapName),
                    nameof(Sprite.MaterialShaderName),
                    nameof(Sprite.MaterialParams),
                },
                "##sprite_material");

        private void DrawTextMaterialSection(SceneNodeData node, SceneComponentData comp,
            IReadOnlyList<ScenePropertyInfo> infos)
            => DrawMaterialSection(node, comp, infos, TextMaterialPropNames,
                nameof(StoneEngine.Rendering.Text.Text.MaterialEnabled), nameof(StoneEngine.Rendering.Text.Text.MaterialParams),
                new[]
                {
                    nameof(StoneEngine.Rendering.Text.Text.MaterialMainTextureName),
                    nameof(StoneEngine.Rendering.Text.Text.MaterialShaderName),
                    nameof(StoneEngine.Rendering.Text.Text.MaterialParams),
                },
                "##text_material");

        /// <summary>
        /// 组件「材质」子面板通用骨架（Sprite/Text 共用；行为与原 Sprite 版逐位一致）：
        /// <b>只有添加过材质才出现</b>（未添加时只给一个「＋ 添加材质」按钮）。
        /// <para>
        /// "已添加"判据 = <c>MaterialEnabled</c> 为真，<b>或</b>任一材质引用非空 ——
        /// 后者兼容没有该字段的<b>旧场景</b>（旧档材质字段有值、新开关缺省即 false）。
        /// </para>
        /// </summary>
        private void DrawMaterialSection(SceneNodeData node, SceneComponentData comp,
            IReadOnlyList<ScenePropertyInfo> infos, HashSet<string> propNames,
            string enabledProp, string paramsProp, string[] drawOrder, string headerId)
        {
            bool added = _app.GetProperty(node.Guid, comp.Type, enabledProp) is bool b && b;
            if (!added)
            {
                foreach (var n in propNames)
                {
                    if (n == enabledProp) continue;
                    var v = _app.GetProperty(node.Guid, comp.Type, n);
                    bool nonEmpty = v switch
                    {
                        string s => !string.IsNullOrEmpty(s),
                        System.Collections.ICollection c => c.Count > 0,
                        null => false,
                        _ => true,
                    };
                    if (nonEmpty) { added = true; break; }
                }
            }

            if (!added)
            {
                RowLabel("材质");
                if (ImGuiNET.ImGui.Button("＋ 添加材质"))
                    _app.SetProperty(node.Guid, comp.Type, enabledProp, true);
                return;
            }

            if (_app.IsSelfCheck)
                ImGuiNET.ImGui.SetNextItemOpen(true, ImGuiCond.Always);   // 截帧要看到内容

            // ★ 按钮画在<b>行首</b>、折叠头紧随其后 —— 按顺序布局，物理上不可能重叠。
            //   之前用 `SameLine(可用宽 - 按钮宽)` 把按钮甩到右边，会与折叠栏叠在一起
            //   （同类错误在组件行已经踩过一次：见 DrawComponent 的"删除按钮在行首"）。
            bool removeRequested = ImGuiNET.ImGui.Button("移除");
            ImGuiNET.ImGui.SameLine();
            bool open = ImGuiNET.ImGui.CollapsingHeader("材质" + headerId);

            if (removeRequested)
            {
                // 一次撤销整体恢复：开关置 false + 全部材质引用/参数清空
                var resets = new List<(string, object?)> { (enabledProp, (object?)false) };
                foreach (var n in drawOrder) resets.Add((n, null));
                _app.SetProperties(node.Guid, comp.Type, resets.ToArray());
                return;
            }

            if (!open) return;
            ImGuiNET.ImGui.Indent(14f);
            try
            {
                // 顺序由调用方给定：纹理槽 → 着色器 → 参数（参数依赖着色器，放最后）
                foreach (var n in drawOrder)
                    DrawMaterialProp(node, comp, infos, n, paramsProp);
            }
            finally { ImGuiNET.ImGui.Unindent(14f); }
        }

        /// <summary>按名画一个材质属性（元数据缺失则跳过；参数列表走专用编辑器）。</summary>
        private void DrawMaterialProp(SceneNodeData node, SceneComponentData comp,
            IReadOnlyList<ScenePropertyInfo> infos, string propName, string paramsProp)
        {
            var info = infos.FirstOrDefault(p => p.Name == propName);
            if (info == null) return;
            object? current = _app.GetProperty(node.Guid, comp.Type, info.Name);
            if (current == null && info.PropertyType == typeof(string)) current = string.Empty;
            if (info.Name == paramsProp)
                DrawMaterialParams(node, comp, info, current as List<string>);
            else
                DrawProperty(node, comp, info, current);
        }

        /// <summary>
        /// Sprite 的「材质·参数」编辑器：以<b>已绑定 shader 的实际参数表</b>为准列控件。
        /// <para>
        /// 值仍写回 <see cref="Sprite.MaterialParams"/>（<c>name=value</c>，序列化链路不变）；
        /// 条目可带<b>可选类型声明</b> <c>name(Type)=value</c> —— 声明把 shader 的标量类型细化成
        /// 更合手的 Xna 原生类型（<c>float4 → Vector4 或 Color</c>，Color 用取色器）。
        /// 不声明即沿用按参数表自动推断的格式。详见 <see cref="ShaderParamTypeDecl"/>。
        /// </para>
        /// </summary>
        private void DrawMaterialParams(SceneNodeData node, SceneComponentData comp,
            ScenePropertyInfo info, List<string>? current)
        {
            var entries = current ?? new List<string>();

            // 已有项 → name → (声明, 值文本)；顺序仍由 entries 保留，map 只做查找
            var map = new Dictionary<string, (string? Decl, string Value)>(StringComparer.Ordinal);
            foreach (var e in entries)
                if (Sprite.TryParseParamEntry(e, out string n, out string? d, out string v)) map[n] = (d, v);

            // ★ 编辑模式也要能拿到 shader：走 FindLiveNode（编辑场景可用），
            //   不能用 FindLiveComponent（那个只在 Play 返回）。
            //   live shader 按组件类型分流（Sprite/Text 共用本参数编辑器）。
            var liveNode = _app.FindLiveNode(node.Guid);
            Shader? shader = null;
            string? shaderRef = null;
            // comp.Type 是注册键字符串（非 Type 对象），按注册键分流
            if (comp.Type == SceneComponentRegistry.DefaultKey(typeof(Sprite)))
            {
                var sprite = liveNode?.Components.GetAll<Sprite>().FirstOrDefault();
                shader = sprite?.Material?.Shader;
                shaderRef = sprite?.MaterialShaderName;
            }
            else if (comp.Type == SceneComponentRegistry.DefaultKey(typeof(StoneEngine.Rendering.Text.Text)))
            {
                var text = liveNode?.Components.GetAll<StoneEngine.Rendering.Text.Text>().FirstOrDefault();
                shader = text?.Material?.Shader;
                shaderRef = text?.MaterialShaderName;
            }

            if (shader == null)
            {
                ImGuiNET.ImGui.TextDisabled(string.IsNullOrEmpty(shaderRef)
                    ? "未指定着色器"
                    : $"着色器 {shaderRef} 未加载");
                return;
            }

            var editable = ShaderParameterReflection.Describe(shader).Where(p => p.IsEditable).ToList();
            if (editable.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("无可编辑参数");
                return;
            }

            float spacing = ImGuiNET.ImGui.GetStyle().ItemSpacing.X;
            float btnW = ImGuiNET.ImGui.GetFrameHeight();       // 行尾「×」
            bool dirty = false;
            foreach (var p in editable)
            {
                ImGuiNET.ImGui.PushID("mp_" + p.Name);
                try
                {
                    bool isSet = map.TryGetValue(p.Name, out var entry);
                    string? decl = isSet ? entry.Decl : null;
                    // 声明只「细化」：不相容（如把 float 声成 Vector3）则忽略，并在标题上说明，避免"声明了没反应"
                    var declaredKind = ShaderParamTypeDecl.Resolve(decl, p.Kind);
                    bool declRejected = !string.IsNullOrEmpty(decl) && declaredKind == null;
                    ShaderParameterKind kind = declaredKind ?? p.Kind;
                    int components = p.Components;

                    object? val = isSet
                        ? Sprite.ParseParamValue(entry.Value, p.Type, components)
                        : ReadEffectParamValue(shader, p);
                    object effValue = val ?? DefaultParamValueFor(kind, components);

                    string title = isSet ? p.Name : p.Name + "未设置";
                    if (declRejected) title += $"已忽略声明  {decl}";

                    // ★ 响应式布局：**先算宽度再画**，永不裁剪。
                    //   以前给向量分量设了 `Max(50f, …)` 下限 ⇒ 窄面板里 4 个分量撑爆预留宽度，
                    //   把行尾的「×」和类型下拉顶出可视区（用户实测"容易被裁剪"）。
                    //   现在：一行放得下「值 + × + 类型下拉」就一行；放不下就把类型下拉挪到下一行。
                    float avail = GetAvailWidth();
                    float valueMin = MinValueWidth(kind, components);
                    bool oneRow = avail - btnW - ParamTypeComboWidth - spacing * 2f >= valueMin;
                    float valueW = oneRow
                        ? avail - btnW - ParamTypeComboWidth - spacing * 2f
                        : MathF.Max(40f, avail - btnW - spacing);
                    RowLabel(title);

                    if (EditMaterialParamValue(kind, components, effValue, valueW, out object? newVal))
                    {
                        map[p.Name] = (decl, Sprite.FormatParamValue(newVal));
                        dirty = true;
                    }

                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton("×"))
                    {
                        map.Remove(p.Name);
                        dirty = true;
                    }

                    // 类型下拉：一行放得下就接在「×」之后，否则换行独占一行（顺序布局，永不重叠/裁剪）
                    if (DrawParamTypeCombo(p, decl, oneRow, out string? newDecl))
                    {
                        map[p.Name] = (newDecl, Sprite.FormatParamValue(effValue));
                        dirty = true;
                    }
                }
                finally { ImGuiNET.ImGui.PopID(); }
            }

            if (!dirty) return;

            // 重建条目：保留原顺序，被清除的丢弃，新加入的按 shader 参数表顺序追加（顺序确定）
            var newList = new List<string>();
            var emitted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in entries)
            {
                if (!Sprite.TryParseParamEntry(e, out string n, out _, out _)) { newList.Add(e); continue; }
                if (map.TryGetValue(n, out var nv)) { newList.Add(Sprite.FormatParamEntry(n, nv.Decl, nv.Value)); emitted.Add(n); }
            }
            foreach (var p in editable)
                if (map.TryGetValue(p.Name, out var nv) && emitted.Add(p.Name))
                    newList.Add(Sprite.FormatParamEntry(p.Name, nv.Decl, nv.Value));

            _app.SetProperty(node.Guid, comp.Type, info.Name, newList);
        }

        /// <summary>参数类型下拉的宽度（值控件预留宽度时也要用到）。够放 <c>Vector4</c> + 箭头即可，不宜过大。</summary>
        private const float ParamTypeComboWidth = 72f;

        /// <summary>
        /// 参数行的「类型声明」下拉（<b>顺序布局</b>：调用方已画完值控件与「×」）。
        /// <paramref name="sameLine"/> = false 时换行独占一行（窄面板：一行塞不下就换行，避免把控件挤出可视区）。
        /// 只列与该参数<b>实际类型相容</b>的项。返回是否变更。
        /// </summary>
        private static bool DrawParamTypeCombo(ShaderParameterInfo p, string? decl, bool sameLine, out string? newDecl)
        {
            newDecl = decl;
            var names = new List<string> { "自动" };
            foreach (var n in ShaderParamTypeDecl.Names)
                if (ShaderParamTypeDecl.TryParse(n, out var k) && ShaderParamTypeDecl.IsCompatible(p.Kind, k))
                    names.Add(n);

            int sel = 0;
            if (!string.IsNullOrEmpty(decl))
            {
                int idx = names.IndexOf(decl!);
                if (idx >= 0) sel = idx;   // 不相容的声明（手改文本产生）落到"自动"，标题行已说明
            }

            if (sameLine) ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.SetNextItemWidth(ParamTypeComboWidth);
            var arr = names.ToArray();
            if (ImGuiNET.ImGui.Combo("##typedecl", ref sel, arr, arr.Length))
            {
                newDecl = sel == 0 ? null : arr[sel];
                return true;
            }
            return false;
        }

        /// <summary>"未设置"时的中性初值（用 1 而非 0：与 shader 侧防呆一致，避免一接线就乘 0）。</summary>
        private static object DefaultParamValueFor(ShaderParameterKind kind, int components) => kind switch
        {
            ShaderParameterKind.Scalar => 1f,
            ShaderParameterKind.Int => 0,
            ShaderParameterKind.Bool => false,
            ShaderParameterKind.String => string.Empty,
            ShaderParameterKind.Vector2 => new XnaVector2(1f, 1f),
            ShaderParameterKind.Vector3 => new XnaVector3(1f, 1f, 1f),
            _ => new XnaVector4(1f, 1f, 1f, 1f),   // Vector4 / Color
        };

        /// <summary>
        /// 各形态"值控件"的最小可读宽度：低于它宁可把类型下拉挤到下一行，也不把控件压到不可读/被裁剪。
        /// <see cref="ShaderParameterKind.Bool"/> 是复选框、本身很窄，故为 0。
        /// </summary>
        private static float MinValueWidth(ShaderParameterKind kind, int components) => kind switch
        {
            ShaderParameterKind.Bool => 0f,
            ShaderParameterKind.Scalar => 80f,
            ShaderParameterKind.Int => 80f,
            ShaderParameterKind.String => 110f,
            ShaderParameterKind.Color => 170f,
            _ => components switch
            {
                2 => 110f,
                3 => 140f,
                _ => 180f,      // Vector4
            },
        };

        /// <summary>
        /// 按<b>有效形态</b>（声明优先）选控件，返回是否发生变更。
        /// <paramref name="ctrlW"/> = 调用方算好的<b>值控件可用宽度</b>（已扣掉行尾「×」与类型下拉）。
        /// </summary>
        private static bool EditMaterialParamValue(ShaderParameterKind kind, int components, object? value,
            float ctrlW, out object? edited)
        {
            edited = value;
            bool changed = false;

            switch (kind)
            {
                case ShaderParameterKind.Scalar:
                {
                    float v = value is float f ? f : 0f;
                    ImGuiNET.ImGui.SetNextItemWidth(ctrlW);
                    if (ImGuiNET.ImGui.DragFloat("##v", ref v, 0.01f)) { edited = v; changed = true; }
                    break;
                }
                case ShaderParameterKind.Int:
                {
                    int v = value is int i ? i : 0;
                    ImGuiNET.ImGui.SetNextItemWidth(ctrlW);
                    if (ImGuiNET.ImGui.DragInt("##v", ref v)) { edited = v; changed = true; }
                    break;
                }
                case ShaderParameterKind.Bool:
                {
                    bool v = value is bool b && b;
                    if (ImGuiNET.ImGui.Checkbox("##v", ref v)) { edited = v; changed = true; }
                    break;
                }
                case ShaderParameterKind.String:
                {
                    string v = value as string ?? string.Empty;
                    ImGuiNET.ImGui.SetNextItemWidth(ctrlW);
                    if (ImGuiNET.ImGui.InputText("##v", ref v, 512)) { edited = v; changed = true; }
                    break;
                }
                case ShaderParameterKind.Color:
                {
                    // 声明为颜色：用取色器；内部投影成 Vector4（写进 Effect 仍是 float4，落盘文本格式不变）
                    var v4 = value is XnaVector4 x ? new Vector4(x.X, x.Y, x.Z, x.W) : new Vector4(1f, 1f, 1f, 1f);
                    ImGuiNET.ImGui.SetNextItemWidth(ctrlW);
                    if (ImGuiNET.ImGui.ColorEdit4("##v", ref v4))
                    {
                        edited = new XnaVector4(v4.X, v4.Y, v4.Z, v4.W);
                        changed = true;
                    }
                    break;
                }
                default:
                {
                    int n = Math.Max(1, components);
                    if (n > 1)
                    {
                        float[] comp = value switch
                        {
                            XnaVector2 v2 => new[] { v2.X, v2.Y },
                            XnaVector3 v3 => new[] { v3.X, v3.Y, v3.Z },
                            XnaVector4 v4 => new[] { v4.X, v4.Y, v4.Z, v4.W },
                            _ => new float[n],
                        };
                        if (comp.Length != n) comp = new float[n];   // 防御：分量数不一致
                        float spacing = ImGuiNET.ImGui.GetStyle().ItemSpacing.X;
                        // 宽度由<b>实际可用宽</b>反推（仅留极小的兜底），绝不把行挤出行外 ——
                        // 以前是 `Max(50f, …)` 下限，窄面板里 4 个分量会撑爆并裁掉行尾控件。
                        float w = MathF.Max(16f, (ctrlW - spacing * (n - 1)) / n);
                        for (int k = 0; k < n; k++)
                        {
                            ImGuiNET.ImGui.PushID("c" + k);
                            if (k > 0) ImGuiNET.ImGui.SameLine();
                            ImGuiNET.ImGui.SetNextItemWidth(w);
                            float x = comp[k];
                            if (ImGuiNET.ImGui.DragFloat("##c", ref x, 0.01f)) { comp[k] = x; changed = true; }
                            ImGuiNET.ImGui.PopID();
                        }
                        if (changed)
                        {
                            edited = n switch
                            {
                                2 => (object)new XnaVector2(comp[0], comp[1]),
                                3 => new XnaVector3(comp[0], comp[1], comp[2]),
                                _ => new XnaVector4(comp[0], comp[1], comp[2], comp[3]),
                            };
                        }
                    }
                    else
                    {
                        ImGuiNET.ImGui.TextDisabled("不支持的类型");
                    }
                    break;
                }
            }
            return changed;
        }

        /// <summary>读 Effect 里该参数的当前值（"未设置"时的控件初值 —— 即 GPU 实际在用的值）。</summary>
        private static object? ReadEffectParamValue(Shader shader, ShaderParameterInfo p)
        {
            var ep = shader.Effect?.Parameters[p.Name];
            if (ep == null) return null;
            try
            {
                return p.Kind switch
                {
                    ShaderParameterKind.Scalar => ep.GetValueSingle(),
                    ShaderParameterKind.Int => ep.GetValueInt32(),
                    ShaderParameterKind.Bool => ep.GetValueBoolean(),
                    ShaderParameterKind.Vector2 => ep.GetValueVector2(),
                    ShaderParameterKind.Vector3 => ep.GetValueVector3(),
                    ShaderParameterKind.Vector4 => ep.GetValueVector4(),
                    ShaderParameterKind.Color => ep.GetValueVector4(),
                    _ => null,
                };
            }
            catch { return null; }
        }

        /// <summary>
        /// 属性行入口：所有 [SceneProperty] 类型统一走 PropertyFieldHost；
        /// 旧 DrawPropertyLegacy / DrawContainerProperty / EditValueInPlace 已全部删除。
        /// </summary>
        private void DrawProperty(SceneNodeData node, SceneComponentData comp, ScenePropertyInfo info,
            object? current, bool locked = false)
        {
            var binding = new ScenePropertyBinding(_app, node, comp, info, locked);
            PropertyFieldOptions options = ScenePropertyBinding.BuildOptions(info, comp.Type, locked);
            if (_app.IsSelfCheck) options = options with { ForceOpen = true };
            _propertyFields.Draw(binding, options);
        }

        /// <summary>委托给 Binding 层的同一实现；旧资产/Layer/容器分支也保持同一比较口径。</summary>
        private bool EvaluateEnabledWhen(SceneNodeData node, SceneComponentData comp, string? expr)
            => ScenePropertyBinding.EvaluateEnabledWhen(_app, node, comp, expr);

        /// <summary>
        /// 该组件类型<b>可被指派</b>的图层集合：能接受它的图层 ∪ 当前层（保底）。
        /// —— 这就是「图层类型过滤」在编辑流程中的落点：检查器图层下拉只列出本方法的结果，
        /// 因而"会过滤该对象"的图层**不可见、不可选中、不可指派**；当前层保底显示便于看到现状成因。
        /// </summary>
        /// <param name="componentType">组件类型（解析失败传 null ⇒ 不过滤，列出全部）。</param>
        /// <param name="current">当前图层（可为 null）。</param>
        public static IReadOnlyList<RenderLayer> SelectableLayersFor(Type? componentType, RenderLayer? current)
            => RenderLayer.SelectableLayersFor(componentType, current);   // 逻辑单一来源（引擎侧纯函数，可控制台验证）

        /// <summary>
        /// <b>计时器回调下拉的预览文本（纯函数，可控制台断言）</b>—— Combo 的弹出列表截帧拍不到，
        /// 故把"预览文本"这类可判定的产出抽成纯函数，由 ConsoleVerify 钉住（P1 T12）。
        /// <para>三态：未配置 → （选择方法）；命中 → Label（缺省方法名）；未命中 → 原值 + [!] 未找到匹配方法。</para>
        /// <para>字符安全：提示用 ASCII 方括号 [!]，不用箭头 / ⚠（字体图集会渲染成 ?）。</para>
        /// </summary>
        public static string TimerCallbackPreview(string? current,
            IReadOnlyList<StoneEngine.SceneAssets.EventMethodOption> options)
        {
            if (string.IsNullOrEmpty(current)) return "选择方法";
            foreach (var o in options)
            {
                if (o == null) continue;
                if (string.Equals(o.Name, current, StringComparison.Ordinal))
                    return o.DisplayTitle;
            }
            return current + "  [!] 未找到匹配方法";
        }

        // 计时器回调清单缓存：反射枚举「脚本类 + 全部组件类型」代价不低，
        // 而检查器是**每帧**绘制 ⇒ 必须缓存，否则每个 Timer 组件每帧都扫一遍全部类型。
        private static IReadOnlyList<StoneEngine.SceneAssets.EventMethodOption>? _timerCallbackOptions;
        private static Guid _timerCallbackStamp = Guid.Empty;

        /// <summary>
        /// 计时器回调清单（<b>带缓存</b>）：以脚本程序集的 <c>ModuleVersionId</c> 为失效戳
        /// ⇒ 脚本热重载后自动重建，未重载时零反射开销。
        /// </summary>
        public static IReadOnlyList<StoneEngine.SceneAssets.EventMethodOption> TimerCallbackOptions(
            Func<IEnumerable<Type>> extraTypes)
        {
            var scriptTypes = StoneEngine.Script.Scripts.IsInitialized
                ? StoneEngine.Script.Scripts.BehaviourTypes
                : (IReadOnlyList<Type>)Array.Empty<Type>();
            // 脚本类为空 ⇒ 用 Empty 戳（此时缓存只反映引擎侧组件，无需逐帧重算）
            Guid stamp = scriptTypes.Count > 0 ? scriptTypes[0].Module.ModuleVersionId : Guid.Empty;

            if (_timerCallbackOptions != null && _timerCallbackStamp == stamp)
                return _timerCallbackOptions;

            var built = StoneEngine.SceneAssets.ScriptEventMethodReflection
                .GetTimerCallbackMethods(extraTypes());
            _timerCallbackStamp = stamp;
            _timerCallbackOptions = built;
            return built;
        }

        private static IReadOnlyList<StoneEngine.SceneAssets.EventMethodOption>? _eventCallbackOptions;
        private static Guid _eventCallbackStamp = Guid.Empty;

        /// <summary>Trigger 等通用 [EventCallback] 方法清单（脚本程序集版本戳缓存）。</summary>
        public static IReadOnlyList<StoneEngine.SceneAssets.EventMethodOption> EventCallbackOptions(
            Func<IEnumerable<Type>> extraTypes)
        {
            var scriptTypes = StoneEngine.Script.Scripts.IsInitialized
                ? StoneEngine.Script.Scripts.BehaviourTypes
                : (IReadOnlyList<Type>)Array.Empty<Type>();
            Guid stamp = scriptTypes.Count > 0 ? scriptTypes[0].Module.ModuleVersionId : Guid.Empty;
            if (_eventCallbackOptions != null && _eventCallbackStamp == stamp)
                return _eventCallbackOptions;

            var built = StoneEngine.SceneAssets.ScriptEventMethodReflection.GetEventMethods(extraTypes());
            _eventCallbackStamp = stamp;
            _eventCallbackOptions = built;
            return built;
        }

        /// <summary>当前内容区可用宽度（供分量等宽对齐）。</summary>
        private static float GetAvailWidth() => ImGuiNET.ImGui.GetContentRegionAvail().X;

        /// <summary>属性名统一配色（蓝）。值文本由控件自己按默认色（近白）绘制。</summary>
        private static readonly Vector4 PropertyLabelColor = new(0.92f, 0.92f, 0.92f, 1f);

        /// <summary>
        /// 属性名行（控件上方）：<b>蓝色 + 自动换行</b>。
        /// 长属性名/长资源名不许被裁掉（用户反馈"超出面板的说明文本必须换行"）；
        /// 值文本在控件内部，保持默认近白色 ⇒ 蓝名/白值一眼分得清。
        /// </summary>
        // ==================== TrackPlayer 自带轨道 ====================

        private static readonly TrackTarget[] TrackTargetValues = TrackTargetInfo.All.ToArray();
        private static readonly string[] TrackTargetNames = TrackTargetValues.Select(TrackTargetInfo.LabelOf).ToArray();
        private static readonly TrackWrapMode[] TrackWrapValues =
            (TrackWrapMode[])Enum.GetValues(typeof(TrackWrapMode));
        private static readonly string[] TrackWrapNames = Enum.GetNames(typeof(TrackWrapMode));
        private static readonly EaseType[] TrackEaseValues = (EaseType[])Enum.GetValues(typeof(EaseType));
        private static readonly string[] TrackEaseNames = Enum.GetNames(typeof(EaseType));

        // ==================== TweenComponent 补间区 ====================

        private static readonly EaseType[] TweenEaseValues = (EaseType[])Enum.GetValues(typeof(EaseType));
        private static readonly string[] TweenEaseNames = Enum.GetNames(typeof(EaseType));
        private static readonly TweenLoopMode[] TweenLoopValues = (TweenLoopMode[])Enum.GetValues(typeof(TweenLoopMode));
        private static readonly string[] TweenLoopNames = Enum.GetNames(typeof(TweenLoopMode));

        /// <summary>
        /// <b>TweenComponent 的「补间」区</b>：按通道类型直接编辑值 ——
        /// Position / Scale 用 Vector2（DragFloat2），Rotation2D / SpriteOpacity / SpriteRotation 用 float。
        /// </summary>
        private void DrawTweenComponentSection(SceneNodeData node, SceneComponentData comp)
        {
            var specs = _app.GetProperty(node.Guid, comp.Type, nameof(TweenComponent.TweenSpecs)) as List<TweenSpec>
                        ?? new List<TweenSpec>();

            if (_tweenSpecOwnerGuid != node.Guid)
            {
                _tweenSpecOwnerGuid = node.Guid;
                _tweenSpecIndex = -1;
            }
            if (_tweenSpecIndex >= specs.Count) _tweenSpecIndex = specs.Count - 1;
            if (_tweenSpecIndex < -1) _tweenSpecIndex = -1;

            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Text($"补间 ({specs.Count})");
            if (ImGuiNET.ImGui.Button("+ 新建补间", new Vector2(100f, 0f)))
            {
                var live = _app.FindLiveNode(node.Guid);
                var copy = CloneTweenSpecs(specs);
                copy.Add(CreateTweenSpec(TweenChannel.Position, live));
                _app.SetProperty(node.Guid, comp.Type, nameof(TweenComponent.TweenSpecs), copy);
                _tweenSpecIndex = copy.Count - 1;
                return;
            }

            for (int i = 0; i < specs.Count; i++)
            {
                var spec = specs[i];
                ImGuiNET.ImGui.PushID("tweenrow_" + i);
                try
                {
                    bool selected = i == _tweenSpecIndex;
                    string label = $"{i}: {TweenSpec.LabelOf(spec?.Channel ?? TweenChannel.Position)}";
                    float width = Math.Max(60f, ImGuiNET.ImGui.GetContentRegionAvail().X - 34f);
                    if (ImGuiNET.ImGui.Selectable(label, selected, ImGuiNET.ImGuiSelectableFlags.None,
                                                  new Vector2(width, 0f)))
                    {
                        _tweenSpecIndex = i;
                    }
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton("×"))
                    {
                        var copy = CloneTweenSpecs(specs);
                        copy.RemoveAt(i);
                        _app.SetProperty(node.Guid, comp.Type, nameof(TweenComponent.TweenSpecs), copy);
                        _tweenSpecIndex = Math.Min(_tweenSpecIndex, copy.Count - 1);
                        return;
                    }
                }
                finally { ImGuiNET.ImGui.PopID(); }
            }

            if (_tweenSpecIndex < 0 || _tweenSpecIndex >= specs.Count) return;
            var current = specs[_tweenSpecIndex];
            if (current == null) return;

            ImGuiNET.ImGui.Separator();

            // 通道：新类型化通道 + 当前旧通道（旧场景兼容，选中时才显示）
            var channels = new List<TweenChannel>(TweenSpec.EditableChannels);
            if (!channels.Contains(current.Channel)) channels.Add(current.Channel);
            int channelIndex = channels.IndexOf(current.Channel);
            if (channelIndex < 0) channelIndex = 0;
            string[] channelLabels = channels.Select(TweenSpec.LabelOf).ToArray();
            RowLabel("通道");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo("##tween_channel", ref channelIndex, channelLabels, channelLabels.Length))
            {
                var newChannel = channels[channelIndex];
                var live = _app.FindLiveNode(node.Guid);
                CommitTweenSpec(node, comp, specs, _tweenSpecIndex, t =>
                {
                    t.Channel = newChannel;
                    ApplyTweenChannelDefaults(t, live);
                });
                return;
            }

            bool useCurrent = current.UseCurrentAsStart;
            if (ImGuiNET.ImGui.Checkbox("从当前值开始", ref useCurrent))
                CommitTweenSpec(node, comp, specs, _tweenSpecIndex, t => t.UseCurrentAsStart = useCurrent);

            if (current.UsesVectorValue)
            {
                var from = new Vector2(current.FromVector.X, current.FromVector.Y);
                RowLabel("起点");
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                if (ImGuiNET.ImGui.DragFloat2("##tween_from_v2", ref from, 0.01f))
                    CommitTweenSpec(node, comp, specs, _tweenSpecIndex,
                        t => t.FromVector = new XnaVector2(from.X, from.Y));

                var to = new Vector2(current.ToVector.X, current.ToVector.Y);
                RowLabel("终点");
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                if (ImGuiNET.ImGui.DragFloat2("##tween_to_v2", ref to, 0.01f))
                    CommitTweenSpec(node, comp, specs, _tweenSpecIndex,
                        t => t.ToVector = new XnaVector2(to.X, to.Y));
            }
            else
            {
                float from = current.From;
                RowLabel("起点");
                ImGuiNET.ImGui.SetNextItemWidth(140f);
                if (ImGuiNET.ImGui.DragFloat("##tween_from", ref from, 0.01f))
                    CommitTweenSpec(node, comp, specs, _tweenSpecIndex, t => t.From = from);

                float to = current.To;
                RowLabel("终点");
                ImGuiNET.ImGui.SetNextItemWidth(140f);
                if (ImGuiNET.ImGui.DragFloat("##tween_to", ref to, 0.01f))
                    CommitTweenSpec(node, comp, specs, _tweenSpecIndex, t => t.To = to);
            }

            float duration = current.Duration;
            RowLabel("时长");
            ImGuiNET.ImGui.SetNextItemWidth(140f);
            if (ImGuiNET.ImGui.DragFloat("##tween_duration", ref duration, 0.05f, 0f, 600f, "%.3f"))
                CommitTweenSpec(node, comp, specs, _tweenSpecIndex, t => t.Duration = Math.Max(0f, duration));

            float delay = current.Delay;
            RowLabel("延时");
            ImGuiNET.ImGui.SetNextItemWidth(140f);
            if (ImGuiNET.ImGui.DragFloat("##tween_delay", ref delay, 0.05f, 0f, 600f, "%.3f"))
                CommitTweenSpec(node, comp, specs, _tweenSpecIndex, t => t.Delay = Math.Max(0f, delay));

            int easeIndex = Array.IndexOf(TweenEaseValues, current.Ease);
            if (easeIndex < 0) easeIndex = 0;
            RowLabel("缓动");
            ImGuiNET.ImGui.SetNextItemWidth(160f);
            if (ImGuiNET.ImGui.Combo("##tween_ease", ref easeIndex, TweenEaseNames, TweenEaseNames.Length))
            {
                var ease = TweenEaseValues[easeIndex];
                CommitTweenSpec(node, comp, specs, _tweenSpecIndex, t => t.Ease = ease);
            }

            int loopIndex = Array.IndexOf(TweenLoopValues, current.LoopMode);
            if (loopIndex < 0) loopIndex = 0;
            RowLabel("循环");
            ImGuiNET.ImGui.SetNextItemWidth(140f);
            if (ImGuiNET.ImGui.Combo("##tween_loop", ref loopIndex, TweenLoopNames, TweenLoopNames.Length))
            {
                var loop = TweenLoopValues[loopIndex];
                CommitTweenSpec(node, comp, specs, _tweenSpecIndex, t => t.LoopMode = loop);
            }

            int repeat = current.RepeatCount;
            RowLabel("重复次数");
            ImGuiNET.ImGui.SetNextItemWidth(120f);
            if (ImGuiNET.ImGui.DragInt("##tween_repeat", ref repeat, 1f, -1, 9999))
                CommitTweenSpec(node, comp, specs, _tweenSpecIndex, t => t.RepeatCount = repeat);

            bool enabled = current.Enabled;
            if (ImGuiNET.ImGui.Checkbox("启用", ref enabled))
                CommitTweenSpec(node, comp, specs, _tweenSpecIndex, t => t.Enabled = enabled);
        }

        private void CommitTweenSpec(SceneNodeData node, SceneComponentData comp, List<TweenSpec> specs,
            int index, Action<TweenSpec> apply)
        {
            var copy = CloneTweenSpecs(specs);
            if (index < 0 || index >= copy.Count || copy[index] == null) return;
            apply(copy[index]);
            _app.SetProperty(node.Guid, comp.Type, nameof(TweenComponent.TweenSpecs), copy);
        }

        private static List<TweenSpec> CloneTweenSpecs(List<TweenSpec> src)
        {
            var copy = new List<TweenSpec>(src.Count);
            foreach (var s in src)
            {
                if (s == null) { copy.Add(null!); continue; }
                copy.Add(new TweenSpec
                {
                    Channel = s.Channel,
                    UseCurrentAsStart = s.UseCurrentAsStart,
                    From = s.From,
                    To = s.To,
                    FromVector = s.FromVector,
                    ToVector = s.ToVector,
                    Duration = s.Duration,
                    Delay = s.Delay,
                    Ease = s.Ease,
                    LoopMode = s.LoopMode,
                    RepeatCount = s.RepeatCount,
                    Enabled = s.Enabled,
                });
            }
            return copy;
        }

        private static TweenSpec CreateTweenSpec(TweenChannel channel, StoneEngine.Nodes.Node? live)
        {
            var spec = new TweenSpec { Channel = channel, Duration = 1f };
            ApplyTweenChannelDefaults(spec, live);
            return spec;
        }

        /// <summary>新补间/切换通道时，把起点与终点都取当前值，避免一播放就跳变。</summary>
        private static void ApplyTweenChannelDefaults(TweenSpec spec, StoneEngine.Nodes.Node? live)
        {
            if (live == null) return;
            switch (spec.Channel)
            {
                case TweenChannel.Position:
                {
                    var v = live.Transform.GetPosition2D();
                    spec.FromVector = v;
                    spec.ToVector = v;
                    break;
                }
                case TweenChannel.Scale:
                {
                    var v = live.Transform.GetScale2D();
                    spec.FromVector = v;
                    spec.ToVector = v;
                    break;
                }
                case TweenChannel.Rotation2D:
                {
                    float v = live.Transform.GetRotation2D();
                    spec.From = v;
                    spec.To = v;
                    break;
                }
                case TweenChannel.SpriteOpacity:
                {
                    float v = live.GetComponent<Sprite>()?.Opacity ?? 1f;
                    spec.From = v;
                    spec.To = v;
                    break;
                }
                case TweenChannel.SpriteRotation:
                {
                    float v = live.GetComponent<Sprite>()?.Rotation ?? 0f;
                    spec.From = v;
                    spec.To = v;
                    break;
                }
            }
        }

        /// <summary>
        /// <b>TrackPlayer 的「轨道」区</b>：在检查器里直接创建轨道 → 选目标节点 → 选属性 → 编辑关键帧。
        /// 数据全部写回 <c>TrackPlayer.Tracks</c>（一个属性 = 一个撤销单元），不依赖 <c>.anim</c>。
        /// </summary>
        private void DrawTrackPlayerSection(SceneNodeData node, SceneComponentData comp)
        {
            var tracks = _app.GetProperty(node.Guid, comp.Type, nameof(TrackPlayer.Tracks)) as List<TrackSpec>
                         ?? new List<TrackSpec>();

            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Text($"轨道 ({tracks.Count})");
            if (node.Components.Any(c => c != null && c.Type == typeof(Animator).FullName))
            {
                ImGuiNET.ImGui.TextColored(new Vector4(0.95f, 0.65f, 0.25f, 1f),
                    "Animator 已占用时间轴");
            }

            if (ImGuiNET.ImGui.Button("轨道编辑器", new Vector2(96f, 0f)))
                _app.RequestTrackEditor(node.Guid);
            ImGuiNET.ImGui.SameLine();

            if (_trackPlayerOwnerGuid != node.Guid)
            {
                _trackPlayerOwnerGuid = node.Guid;
                _trackPlayerTrackIndex = -1;
                _trackPlayerKeyIndex = -1;
            }
            if (_trackPlayerTrackIndex >= tracks.Count) _trackPlayerTrackIndex = tracks.Count - 1;
            if (_trackPlayerTrackIndex < -1) _trackPlayerTrackIndex = -1;

            if (ImGuiNET.ImGui.Button("+ 新建轨道", new Vector2(96f, 0f)))
            {
                var liveNode = _app.FindLiveNode(node.Guid);
                var copy = CloneTracks(tracks);
                copy.Add(new TrackSpec
                {
                    Name = $"轨道 {copy.Count + 1}",
                    Target = TrackTarget.TransformPosition2D,
                    Keyframes = new List<TrackKeyframeSpec>
                    {
                        TrackKeyframeSpec.CreateFromNode(liveNode, TrackTarget.TransformPosition2D, 0f),
                        TrackKeyframeSpec.CreateFromNode(liveNode, TrackTarget.TransformPosition2D, 1f),
                    },
                });
                _app.SetProperty(node.Guid, comp.Type, nameof(TrackPlayer.Tracks), copy);
                _trackPlayerTrackIndex = copy.Count - 1;
                _trackPlayerKeyIndex = -1;
                return;
            }

            for (int i = 0; i < tracks.Count; i++)
            {
                var t = tracks[i];
                ImGuiNET.ImGui.PushID("trackrow_" + i);
                try
                {
                    bool selected = i == _trackPlayerTrackIndex;
                    string label = $"{i}: {t?.Name ?? "(空)"}  ·  " +
                                   TrackTargetInfo.LabelOf(t?.Target ?? TrackTarget.TransformPosition2D);
                    float width = Math.Max(60f, ImGuiNET.ImGui.GetContentRegionAvail().X - 34f);
                    if (ImGuiNET.ImGui.Selectable(label, selected, ImGuiNET.ImGuiSelectableFlags.None,
                                                  new Vector2(width, 0f)))
                    {
                        _trackPlayerTrackIndex = i;
                        _trackPlayerKeyIndex = -1;
                    }
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton("×"))
                    {
                        var copy = CloneTracks(tracks);
                        copy.RemoveAt(i);
                        _app.SetProperty(node.Guid, comp.Type, nameof(TrackPlayer.Tracks), copy);
                        _trackPlayerTrackIndex = Math.Min(_trackPlayerTrackIndex, copy.Count - 1);
                        _trackPlayerKeyIndex = -1;
                        return;
                    }
                }
                finally { ImGuiNET.ImGui.PopID(); }
            }

            if (_trackPlayerTrackIndex < 0 || _trackPlayerTrackIndex >= tracks.Count) return;
            DrawTrackDetails(node, comp, tracks, _trackPlayerTrackIndex);
        }

        private void DrawTrackDetails(SceneNodeData node, SceneComponentData comp, List<TrackSpec> tracks, int index)
        {
            var track = tracks[index];
            if (track == null) return;

            ImGuiNET.ImGui.Separator();

            string name = track.Name ?? string.Empty;
            RowLabel("名称");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.InputText("##track_name", ref name, 64))
                CommitTrack(node, comp, tracks, index, t => t.Name = name);

            // —— 目标节点（优先 Guid 绑定，路径作可读回退；空 = 自身）——
            var options = new List<(string Path, string Guid, string Label)>
            {
                (string.Empty, string.Empty, "自身"),
            };
            CollectTrackNodePaths(_app.Document?.Root, string.Empty, options);
            string currentGuid = track.TargetNodeGuid ?? string.Empty;
            string currentPath = track.TargetNodePath ?? string.Empty;
            int nodeIndex = 0;
            bool found = false;
            for (int i = 0; i < options.Count; i++)
            {
                if (currentGuid.Length > 0 && string.Equals(options[i].Guid, currentGuid, StringComparison.Ordinal))
                {
                    nodeIndex = i;
                    found = true;
                    break;
                }
                if (currentGuid.Length == 0 && string.Equals(options[i].Path, currentPath, StringComparison.Ordinal))
                {
                    nodeIndex = i;
                    found = true;
                    break;
                }
            }
            if (!found && (currentPath.Length > 0 || currentGuid.Length > 0))
            {
                options.Add((currentPath, currentGuid, $"{currentPath}  缺失"));
                nodeIndex = options.Count - 1;
            }
            string[] nodeLabels = options.Select(o => o.Label).ToArray();
            if (ImGuiNET.ImGui.Combo("目标节点", ref nodeIndex, nodeLabels, nodeLabels.Length))
            {
                var selected = options[nodeIndex];
                CommitTrack(node, comp, tracks, index, t =>
                {
                    t.TargetNodeGuid = selected.Guid;
                    t.TargetNodePath = selected.Path;
                });
            }

            // —— 属性目标 ——
            int targetIndex = 0;
            for (int i = 0; i < TrackTargetValues.Length; i++)
            {
                if (TrackTargetValues[i] == track.Target) { targetIndex = i; break; }
            }
            if (ImGuiNET.ImGui.Combo("属性", ref targetIndex, TrackTargetNames, TrackTargetNames.Length))
            {
                var newTarget = TrackTargetValues[targetIndex];
                var liveNode = _app.FindLiveNode(node.Guid);
                var livePlayer = liveNode?.GetComponent<TrackPlayer>();
                var targetNode = livePlayer?.ResolveTrackTargetNode(track);
                CommitTrack(node, comp, tracks, index, t => t.Retarget(newTarget, targetNode));
            }

            // —— 回绕 / 启用 ——
            int wrapIndex = Array.IndexOf(TrackWrapValues, track.WrapMode);
            if (wrapIndex < 0) wrapIndex = 0;
            if (ImGuiNET.ImGui.Combo("回绕", ref wrapIndex, TrackWrapNames, TrackWrapNames.Length))
            {
                var newWrap = TrackWrapValues[wrapIndex];
                CommitTrack(node, comp, tracks, index, t => t.WrapMode = newWrap);
            }

            bool enabled = track.Enabled;
            if (ImGuiNET.ImGui.Checkbox("启用该轨道", ref enabled))
                CommitTrack(node, comp, tracks, index, t => t.Enabled = enabled);

            DrawTrackKeyframes(node, comp, tracks, index, track);
        }

        private void DrawTrackKeyframes(SceneNodeData node, SceneComponentData comp,
            List<TrackSpec> tracks, int trackIndex, TrackSpec track)
        {
            var keys = track.Keyframes ?? new List<TrackKeyframeSpec>();
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.Text($"关键帧  {keys.Count}");

            if (ImGuiNET.ImGui.Button("+ 关键帧", new Vector2(90f, 0f)))
            {
                var copy = CloneTracks(tracks);
                var target = copy[trackIndex];
                float time = target.Keyframes.Count == 0
                    ? 0f
                    : target.Keyframes.Max(k => k?.Time ?? 0f) + 0.25f;
                var evaluated = target.EvaluateAt(time);
                var kf = TrackKeyframeSpec.CreateDefault(target.Target, time);
                if (evaluated != null) kf.SetArray(target.Target, evaluated);
                target.Keyframes.Add(kf);
                _app.SetProperty(node.Guid, comp.Type, nameof(TrackPlayer.Tracks), copy);
                _trackPlayerKeyIndex = target.Keyframes.Count - 1;
                return;
            }

            if (_trackPlayerKeyIndex >= keys.Count) _trackPlayerKeyIndex = keys.Count - 1;

            var valueType = TrackTargetInfo.TypeOf(track.Target);
            for (int i = 0; i < keys.Count; i++)
            {
                var kf = keys[i];
                if (kf == null) continue;

                ImGuiNET.ImGui.PushID("kf_" + i);
                try
                {
                    ImGuiNET.ImGui.Separator();
                    RowLabel($"关键帧 {i}");
                    RowLabel("时间");
                    ImGuiNET.ImGui.SetNextItemWidth(90f);
                    float time = kf.Time;
                    if (ImGuiNET.ImGui.DragFloat("##time", ref time, 0.02f, 0f, 600f, "%.3f"))
                        CommitKeyframe(node, comp, tracks, trackIndex, i, k => k.Time = Math.Max(0f, time));

                    switch (valueType)
                    {
                        case TrackValueType.Float:
                        {
                            RowLabel("值");
                            ImGuiNET.ImGui.SetNextItemWidth(140f);
                            float x = kf.X;
                            if (ImGuiNET.ImGui.DragFloat("##value", ref x, 0.01f))
                                CommitKeyframe(node, comp, tracks, trackIndex, i, k => k.X = x);
                            break;
                        }
                        case TrackValueType.Vector2:
                        {
                            RowLabel("值");
                            var v = new Vector2(kf.X, kf.Y);
                            ImGuiNET.ImGui.SetNextItemWidth(220f);
                            if (ImGuiNET.ImGui.DragFloat2("##value2", ref v, 0.01f))
                                CommitKeyframe(node, comp, tracks, trackIndex, i, k => { k.X = v.X; k.Y = v.Y; });
                            break;
                        }
                        case TrackValueType.Vector3:
                        {
                            RowLabel("值");
                            var v = new Vector3(kf.X, kf.Y, kf.Z);
                            ImGuiNET.ImGui.SetNextItemWidth(270f);
                            if (ImGuiNET.ImGui.DragFloat3("##value3", ref v, 0.01f))
                                CommitKeyframe(node, comp, tracks, trackIndex, i, k => { k.X = v.X; k.Y = v.Y; k.Z = v.Z; });
                            break;
                        }
                        case TrackValueType.Vector4:
                        {
                            RowLabel("值");
                            var v = new Vector4(kf.X, kf.Y, kf.Z, kf.W);
                            ImGuiNET.ImGui.SetNextItemWidth(-1f);
                            if (ImGuiNET.ImGui.DragFloat4("##value4", ref v, 0.01f))
                                CommitKeyframe(node, comp, tracks, trackIndex, i, k => { k.X = v.X; k.Y = v.Y; k.Z = v.Z; k.W = v.W; });
                            break;
                        }
                        default: // Color
                        {
                            RowLabel("值");
                            var col = new Vector4(
                                Math.Clamp(kf.X, 0f, 1f), Math.Clamp(kf.Y, 0f, 1f),
                                Math.Clamp(kf.Z, 0f, 1f), Math.Clamp(kf.W, 0f, 1f));
                            ImGuiNET.ImGui.SetNextItemWidth(-1f);
                            if (ImGuiNET.ImGui.ColorEdit4("##color", ref col))
                            {
                                CommitKeyframe(node, comp, tracks, trackIndex, i, k =>
                                {
                                    k.X = col.X; k.Y = col.Y; k.Z = col.Z; k.W = col.W;
                                });
                            }
                            break;
                        }
                    }

                    RowLabel("缓动");
                    int easeIndex = Array.IndexOf(TrackEaseValues, kf.Ease);
                    if (easeIndex < 0) easeIndex = 0;
                    ImGuiNET.ImGui.SetNextItemWidth(130f);
                    if (ImGuiNET.ImGui.Combo("##ease", ref easeIndex, TrackEaseNames, TrackEaseNames.Length))
                    {
                        var newEase = TrackEaseValues[easeIndex];
                        CommitKeyframe(node, comp, tracks, trackIndex, i, k => k.Ease = newEase);
                    }
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton("删除关键帧"))
                    {
                        var copy = CloneTracks(tracks);
                        copy[trackIndex].Keyframes.RemoveAt(i);
                        _app.SetProperty(node.Guid, comp.Type, nameof(TrackPlayer.Tracks), copy);
                        _trackPlayerKeyIndex = Math.Min(_trackPlayerKeyIndex, copy[trackIndex].Keyframes.Count - 1);
                        return;
                    }
                }
                finally { ImGuiNET.ImGui.PopID(); }
            }
        }

        /// <summary>复制整条轨道列表（编辑前克隆，保证一次 SetProperty = 一个撤销单元）。</summary>
        private static List<TrackSpec> CloneTracks(List<TrackSpec> source)
        {
            var copy = new List<TrackSpec>(source?.Count ?? 0);
            if (source == null) return copy;
            foreach (var t in source)
            {
                if (t == null) { copy.Add(null!); continue; }
                var c = new TrackSpec
                {
                    Name = t.Name,
                    TargetNodePath = t.TargetNodePath,
                    TargetNodeGuid = t.TargetNodeGuid,
                    Target = t.Target,
                    WrapMode = t.WrapMode,
                    Enabled = t.Enabled,
                    Keyframes = new List<TrackKeyframeSpec>(),
                };
                if (t.Keyframes != null)
                {
                    foreach (var k in t.Keyframes)
                    {
                        if (k == null) { c.Keyframes.Add(null!); continue; }
                        c.Keyframes.Add(new TrackKeyframeSpec
                        {
                            Time = k.Time, X = k.X, Y = k.Y, Z = k.Z, W = k.W, Ease = k.Ease,
                        });
                    }
                }
                copy.Add(c);
            }
            return copy;
        }

        private void CommitTrack(SceneNodeData node, SceneComponentData comp, List<TrackSpec> tracks,
            int index, Action<TrackSpec> edit)
        {
            var copy = CloneTracks(tracks);
            if (index < 0 || index >= copy.Count || copy[index] == null) return;
            edit(copy[index]);
            _app.SetProperty(node.Guid, comp.Type, nameof(TrackPlayer.Tracks), copy);
        }

        private void CommitKeyframe(SceneNodeData node, SceneComponentData comp, List<TrackSpec> tracks,
            int trackIndex, int keyIndex, Action<TrackKeyframeSpec> edit)
        {
            var copy = CloneTracks(tracks);
            if (trackIndex < 0 || trackIndex >= copy.Count || copy[trackIndex]?.Keyframes == null) return;
            var keys = copy[trackIndex].Keyframes;
            if (keyIndex < 0 || keyIndex >= keys.Count || keys[keyIndex] == null) return;
            edit(keys[keyIndex]);
            _app.SetProperty(node.Guid, comp.Type, nameof(TrackPlayer.Tracks), copy);
        }

        /// <summary>场景文档节点路径 + 身份 Guid（跳过根容器；路径用于运行时回退解析）。</summary>
        private static void CollectTrackNodePaths(SceneNodeData? data, string prefix,
            List<(string Path, string Guid, string Label)> into)
        {
            if (data?.Children == null) return;
            foreach (var child in data.Children)
            {
                if (child == null) continue;
                string name = string.IsNullOrEmpty(child.Name) ? "(未命名)" : child.Name;
                string path = string.IsNullOrEmpty(prefix) ? name : prefix + "/" + name;
                string guid = child.Guid.ToString();
                into.Add((path, guid, path));
                CollectTrackNodePaths(child, path, into);
            }
        }

        private static void RowLabel(string label, string? hoverTip = null)
        {
            if (string.IsNullOrEmpty(label)) return;
            ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Text, PropertyLabelColor);
            ImGuiNET.ImGui.TextUnformatted(label);
            ImGuiNET.ImGui.PopStyleColor();
            HoverTipIcon(hoverTip);
        }

        /// <summary>
        /// 属性名旁的 (?) 图标：仅当 <paramref name="hoverTip"/> 非 null/空串时渲染，悬停展示文本。
        /// 空提示不占位（不显示图标，也不改变行布局）。
        /// </summary>
        private static void HoverTipIcon(string? hoverTip)
        {
            if (string.IsNullOrEmpty(hoverTip)) return;
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("(?)");
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(hoverTip);
        }

    }
}
