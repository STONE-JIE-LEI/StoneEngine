using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Animation;
using StoneEngine.Core;
using StoneEngine.Editor.Gui;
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

        // TrackPlayer 自带轨道的编辑选择（同一时间只编辑一条轨道/一个关键帧）
        private Guid _trackPlayerOwnerGuid;
        private int _trackPlayerTrackIndex = -1;
        private Guid _tweenSpecOwnerGuid;
        private int _tweenSpecIndex = -1;
        private int _trackPlayerKeyIndex = -1;

        public InspectorPanel(EditorApp app)
        {
            _app = app;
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
                ImGuiNET.ImGui.TextDisabled("（未选中节点）");
                return;
            }

            // —— 节点名 / 启用 ——
            string name = _app.RenameBuffer;
            bool nameEnter = ImGuiNET.ImGui.InputText("名称", ref name, 128, ImGuiInputTextFlags.EnterReturnsTrue);
            // 2026-12-22：节点重命名不再只认回车——失焦（点别处/切面板）时也要提交；
            // Enter 与失焦可能同帧都成立，RenameNode 内部 oldName==name 幂等，不会产生双撤销。
            bool nameDeactivated = ImGuiNET.ImGui.IsItemDeactivatedAfterEdit();
            if (nameEnter || nameDeactivated)
                _app.RenameNode(name);
            _app.RenameBuffer = name;

            bool enabled = node.Enabled;
            if (ImGuiNET.ImGui.Checkbox("启用", ref enabled) && enabled != node.Enabled)
                _app.SetNodeEnabled(enabled);

            // —— 时间缩放 ——
            var tsMode = node.TimeScaleMode;
            var tsModeNames = System.Enum.GetNames(typeof(TimeScaleMode));
            int tsSel = (int)tsMode;
            if (ImGuiNET.ImGui.Combo("时间缩放模式", ref tsSel, tsModeNames, tsModeNames.Length))
                _app.SetNodeTimeScaleMode((TimeScaleMode)tsSel);

            float tsVal = node.TimeScale;
            if (ImGuiNET.ImGui.DragFloat("时间缩放", ref tsVal, 0.05f, 0f, 10f, "%.2f"))
                _app.SetNodeTimeScale(tsVal);

            // —— 只读标识（普通节点不可修改，仅展示） ——
            ImGuiNET.ImGui.BeginDisabled();
            bool readOnly = node.IsReadOnly;
            ImGuiNET.ImGui.Checkbox("只读", ref readOnly);
            ImGuiNET.ImGui.EndDisabled();

            // —— 身份信息（只读） ——
            ImGuiNET.ImGui.Separator();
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

            ImGuiNET.ImGui.Text("组件");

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
                    ? "（没有可添加的组件）"
                    : $"（没有匹配「{_addComponentFilter}」的组件）");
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
                ImGuiNET.ImGui.SetNextItemOpen(true, ImGuiCond.Always);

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
            ImGuiTreeNodeFlags compFlags = ImGuiTreeNodeFlags.Framed | ImGuiTreeNodeFlags.NoTreePushOnOpen;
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
                ImGuiNET.ImGui.TextDisabled("（场景未装载，无法调用）");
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
                ImGuiNET.ImGui.TextColored(new Vector4(1f, 0.6f, 0.2f, 1f), "（所选脚本未编译/不存在）");
                return;
            }

            var fields = StoneEngine.Script.ScriptFieldReflection.GetFields(behType);
            if (fields.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("（该脚本没有 [ScriptField] 字段）");
                return;
            }

            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextDisabled("脚本字段");
            foreach (var field in fields)
            {
                object? current = _app.GetScriptFieldValue(node.Guid, scriptName, field.Name);
                var label = $"##{node.Guid:N}{comp.Type}sf{field.Name}";
                Type ft = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;

                RowLabel(field.Name);

                if (ft == typeof(float))
                {
                    float v = current is float f ? f : 0f;
                    if (ImGuiNET.ImGui.DragFloat(label, ref v, 0.05f))
                        _app.SetScriptFieldValue(node.Guid, scriptName, field.Name, v);
                }
                else if (ft == typeof(int))
                {
                    int v = current is int i ? i : 0;
                    if (ImGuiNET.ImGui.DragInt(label, ref v, 1f))
                        _app.SetScriptFieldValue(node.Guid, scriptName, field.Name, v);
                }
                else if (ft == typeof(bool))
                {
                    bool v = current is bool b && b;
                    if (ImGuiNET.ImGui.Checkbox(label, ref v))
                        _app.SetScriptFieldValue(node.Guid, scriptName, field.Name, v);
                }
                else if (ft == typeof(string))
                {
                    string v = current as string ?? string.Empty;
                    if (ImGuiNET.ImGui.InputText(label, ref v, 512))
                        _app.SetScriptFieldValue(node.Guid, scriptName, field.Name, v);
                }
                else if (ft.IsEnum)
                {
                    // 与场景属性同一套：普通枚举单选、[Flags] 枚举多选
                    if (DrawEnumEditor(label, ft, current, out object? newEnum))
                        _app.SetScriptFieldValue(node.Guid, scriptName, field.Name, newEnum);
                }
                else if (ft == typeof(XnaVector2))
                {
                    var v = current is XnaVector2 vx ? vx : XnaVector2.Zero;
                    float x = v.X, y = v.Y;
                    float compW = (GetAvailWidth() - ImGuiNET.ImGui.GetStyle().ItemSpacing.X) / 2f;
                    ImGuiNET.ImGui.SetNextItemWidth(compW);
                    if (ImGuiNET.ImGui.DragFloat(label + "x", ref x, 0.01f, 0f, 0f, "%.2f")) { v.X = x; _app.SetScriptFieldValue(node.Guid, scriptName, field.Name, v); }
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.SetNextItemWidth(compW);
                    if (ImGuiNET.ImGui.DragFloat(label + "y", ref y, 0.01f, 0f, 0f, "%.2f")) { v.Y = y; _app.SetScriptFieldValue(node.Guid, scriptName, field.Name, v); }
                }
                else
                {
                    ImGuiNET.ImGui.TextDisabled($"（暂不支持的字段类型：{field.FieldType.Name}）");
                }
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
                    : $"着色器 {shaderRef} 未加载（编译产物缺失）");
                return;
            }

            var editable = ShaderParameterReflection.Describe(shader).Where(p => p.IsEditable).ToList();
            if (editable.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("（该着色器没有可在此编辑的参数）");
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

                    string title = isSet ? p.Name : p.Name + "（未设置）";
                    if (declRejected) title += $"（声明「{decl}」不相容，已忽略）";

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
                        ImGuiNET.ImGui.TextDisabled("（该参数形态暂不支持在此编辑）");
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

        private void DrawProperty(SceneNodeData node, SceneComponentData comp, ScenePropertyInfo info,
            object? current, bool locked = false)
        {
            var label = $"##{node.Guid:N}{comp.Type}{info.Name}";
            Type t = Nullable.GetUnderlyingType(info.PropertyType) ?? info.PropertyType;

            // 通用「属性联动」：EnabledWhen 条件不满足 → 整行只读（BeginDisabled）
            bool enabled = EvaluateEnabledWhen(node, comp, info.EnabledWhen);
            bool writable = info.CanWriteEffective && !locked;
            if (writable && !enabled)
                ImGuiNET.ImGui.BeginDisabled();

            // 属性名在控件上方；可空属性的清除按钮放在**属性标题行**，
            // 避免看起来像只属于第一个分量（例如 Rectangle 的 X）。
            // ★ P3：模板实例内被覆盖的属性打 [覆盖] 标，并在同一行给「还原」（回落到模板基准）。
            bool overridden = _app.IsTemplateOverride(node, comp.Type, info.Name);
            RowLabel((locked ? info.Label + "（锁定）" : info.Label) + (overridden ? "   [覆盖]" : ""),
                info.HoverTip);
            if (overridden)
            {
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("还原" + label))
                {
                    _app.RevertTemplateOverride(node, comp.Type, info.Name);
                    return;
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("把该属性还原为模板里的值（会移除这条覆盖，可撤销）");
            }

            // ★ 只读属性（如 ParticleSystem.ActiveCount / EmitterCount）显示为**文本**，
            //   不再画一个永远改不动的输入框 —— 输入框会让人误以为可以拖拽/输入。
            if (!writable)
            {
                ImGuiNET.ImGui.TextUnformatted(FormatReadOnlyValue(current, t));
                return;
            }

            if (Nullable.GetUnderlyingType(info.PropertyType) != null && current != null)
            {
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("清除" + label))
                    _app.SetProperty(node.Guid, comp.Type, info.Name, null);
            }

            if (t == typeof(float))
            {
                float v = (float)(current ?? 0f);
                float step = ApplyRange((float)info.Step);
                ResolveNumericRange(node.Guid, info, out double rangeMin, out double rangeMax);
                if (ImGuiNET.ImGui.DragFloat(label, ref v, step, (float)rangeMin, (float)rangeMax, "%.3f"))
                    _app.SetProperty(node.Guid, comp.Type, info.Name, v);
            }
            else if (t == typeof(double))
            {
                // ★ double 此前被反射白名单放行，但这里根本没有对应分支 ⇒ 退化成
                //   「（不支持编辑的类型：Double）」的只读文本。用 InputDouble 补上（保留双精度）。
                double v = (double)(current ?? 0d);
                double step = info.Step > 0 ? info.Step : 0.01;
                if (ImGuiNET.ImGui.InputDouble(label, ref v, step, 0d, "%.6f"))
                    _app.SetProperty(node.Guid, comp.Type, info.Name, v);
            }
            else if (t == typeof(long))
            {
                // long（如节点「ID」）：以文本编辑再解析 —— ImGui.NET 没有直接的 ref long 重载
                string text = ((long)(current ?? 0L)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (ImGuiNET.ImGui.InputText(label, ref text, 24))
                {
                    if (long.TryParse(text.Trim(), out long parsed))
                        _app.SetProperty(node.Guid, comp.Type, info.Name, parsed);
                }
            }
            else if (t == typeof(int))
            {
                int v = (int)(current ?? 0);
                ResolveNumericRange(node.Guid, info, out double rangeMin, out double rangeMax);
                // ★ 关键修复：旧写法 `(int)info.Max` 在 Max 为 double.MaxValue 时溢出成 int.MinValue，
                //   ImGui 判定 min >= max ⇒ **整个区间失效**（数值可以拖成负数且无任何提示）。
                int lo = ToIntBound(rangeMin, int.MinValue);
                int hi = ToIntBound(rangeMax, int.MaxValue);
                float step = info.Step > 0.0 && info.Step < 1024.0 ? (float)info.Step : 1f;
                if (ImGuiNET.ImGui.DragInt(label, ref v, step, lo, hi))
                    _app.SetProperty(node.Guid, comp.Type, info.Name, v);
            }
            else if (t == typeof(bool))
            {
                bool v = (bool)(current ?? false);
                if (ImGuiNET.ImGui.Checkbox(label, ref v))
                    _app.SetProperty(node.Guid, comp.Type, info.Name, v);
            }
            else if (t == typeof(string) && info.AssetType != ScenePropertyAssetType.None)
            {
                // 资源引用：按属性声明的资源类型从工程资产目录过滤下拉（纹理/音频/TileMap/Json/Font）
                if (DrawAssetCombo(label, info, (string?)current, out string? newVal))
                    _app.SetProperty(node.Guid, comp.Type, info.Name, newVal);
            }
            else if (t == typeof(string))
            {
                string v = (string)(current ?? string.Empty);
                if (ImGuiNET.ImGui.InputText(label, ref v, 512))
                    _app.SetProperty(node.Guid, comp.Type, info.Name, v);
            }
            else if (t == typeof(RenderLayer))
            {
                // ★ 图层下拉过滤（把图层的类型过滤落实到编辑流程）：
                //   只列出「能接受该组件类型」的图层 ⇒ 会被过滤的图层不出现在选项里（不可见/不可选中/不可指派）；
                //   当前层保底显示（否则看不到"当前层会过滤本对象"的成因），并在标签/提示中醒目说明。
                var currentLayer = current as RenderLayer;
                // 宿主类型：组件取注册表；节点属性（如 CanvasNode.Layer）取节点类型 —— 否则 componentType 为 null
                // 会退化成"不过滤"，把会过滤本对象的图层也列出来（与 CanAccept 判定脱节）。
                var componentType = _app.ResolvePropertyHostType(node.Guid, comp.Type);
                var layers = SelectableLayersFor(componentType, currentLayer);
                var labels = layers
                    .Select(l => componentType != null && !l.CanAcceptType(componentType)
                        ? $"{l.Name} ({l.Order})  [会过滤本对象]"
                        : $"{l.Name} ({l.Order})")
                    .ToArray();
                int sel = 0;
                if (currentLayer != null)
                {
                    for (int i = 0; i < layers.Count; i++)
                    {
                        if (layers[i].Name == currentLayer.Name) { sel = i; break; }
                    }
                }
                if (ImGuiNET.ImGui.Combo(label, ref sel, labels, labels.Length))
                    _app.SetProperty(node.Guid, comp.Type, info.Name, layers[sel]);

                // 已错配：当前层会过滤本对象 ⇒ 醒目警告 + 一键修复
                if (currentLayer != null && componentType != null && !currentLayer.CanAcceptType(componentType))
                {
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.55f, 0.2f, 1f),
                        "！当前图层会过滤本对象（不会被渲染）");
                    ImGuiNET.ImGui.SameLine();
                    var fixTarget = layers.FirstOrDefault(l => l.Name != currentLayer.Name && l.CanAcceptType(componentType));
                    if (fixTarget != null)
                    {
                        if (ImGuiNET.ImGui.SmallButton("修复"))
                            _app.SetProperty(node.Guid, comp.Type, info.Name, fixTarget);
                    }
                    else
                    {
                        ImGuiNET.ImGui.BeginDisabled();
                        ImGuiNET.ImGui.SmallButton("修复");
                        ImGuiNET.ImGui.EndDisabled();
                    }
                }
            }
            else if (t.IsEnum)
            {
                // 普通枚举 → 单选 Combo；[Flags] 枚举 → 多选位列表（单选无法表达组合值）
                if (DrawEnumEditor(label, t, current, out object? newEnum))
                    _app.SetProperty(node.Guid, comp.Type, info.Name, newEnum);
            }
            else if (t == typeof(Size2))
            {
                // 整数尺寸（宽/高）：逐分量标签 + 整行输入
                var s = (Size2)(current ?? Size2.Zero);
                int w = s.Width, h = s.Height;
                FieldLabel("W");
                if (ImGuiNET.ImGui.DragInt(label + "w", ref w)) { s.Width = w; _app.SetProperty(node.Guid, comp.Type, info.Name, s); }
                FieldLabel("H");
                if (ImGuiNET.ImGui.DragInt(label + "h", ref h)) { s.Height = h; _app.SetProperty(node.Guid, comp.Type, info.Name, s); }
            }
            else if (t == typeof(Size2F))
            {
                // 浮点尺寸（宽/高）：逐分量标签 + 整行输入
                var s = (Size2F)(current ?? Size2F.Zero);
                float w = s.Width, h = s.Height;
                FieldLabel("W");
                if (ImGuiNET.ImGui.DragFloat(label + "w", ref w, 0.01f)) { s.Width = w; _app.SetProperty(node.Guid, comp.Type, info.Name, s); }
                FieldLabel("H");
                if (ImGuiNET.ImGui.DragFloat(label + "h", ref h, 0.01f)) { s.Height = h; _app.SetProperty(node.Guid, comp.Type, info.Name, s); }
            }
            else if (t == typeof(XnaVector2))
            {
                var v = (XnaVector2)(current ?? XnaVector2.Zero);
                float x = v.X, y = v.Y;
                FieldLabel("X");
                if (ImGuiNET.ImGui.DragFloat(label + "x", ref x, 0.01f, 0f, 0f, "%.2f")) { v.X = x; _app.SetProperty(node.Guid, comp.Type, info.Name, v); }
                FieldLabel("Y");
                if (ImGuiNET.ImGui.DragFloat(label + "y", ref y, 0.01f, 0f, 0f, "%.2f")) { v.Y = y; _app.SetProperty(node.Guid, comp.Type, info.Name, v); }
            }
            else if (t == typeof(XnaVector3))
            {
                var v = (XnaVector3)(current ?? XnaVector3.Zero);
                float x = v.X, y = v.Y, z = v.Z;
                // 2D 引擎：Transform 的 Position.Z / Scale.Z 锁定为 0 / 1，不可编辑
                bool lockZ = comp.Type == "StoneEngine.Components.Transform" &&
                             (info.Name == "Position" || info.Name == "Scale");
                FieldLabel("X");
                if (ImGuiNET.ImGui.DragFloat(label + "x", ref x, 0.01f, 0f, 0f, "%.2f")) { v.X = x; _app.SetProperty(node.Guid, comp.Type, info.Name, v); }
                FieldLabel("Y");
                if (ImGuiNET.ImGui.DragFloat(label + "y", ref y, 0.01f, 0f, 0f, "%.2f")) { v.Y = y; _app.SetProperty(node.Guid, comp.Type, info.Name, v); }
                FieldLabel("Z");
                if (lockZ)
                {
                    // Z 轴锁定：显示但禁用
                    ImGuiNET.ImGui.BeginDisabled();
                    float lockedZ = info.Name == "Scale" ? 1f : 0f;
                    ImGuiNET.ImGui.DragFloat(label + "z", ref lockedZ, 0.01f, 0f, 0f, "%.2f");
                    ImGuiNET.ImGui.EndDisabled();
                }
                else
                {
                    if (ImGuiNET.ImGui.DragFloat(label + "z", ref z, 0.01f, 0f, 0f, "%.2f")) { v.Z = z; _app.SetProperty(node.Guid, comp.Type, info.Name, v); }
                }
            }
            else if (t == typeof(XnaColor))
            {
                var c = (XnaColor)(current ?? XnaColor.White);
                var v4 = new Vector4(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
                if (ImGuiNET.ImGui.ColorEdit4(label, ref v4))
                {
                    var col = new XnaColor(
                        (byte)Math.Clamp(v4.X * 255f, 0, 255), (byte)Math.Clamp(v4.Y * 255f, 0, 255),
                        (byte)Math.Clamp(v4.Z * 255f, 0, 255), (byte)Math.Clamp(v4.W * 255f, 0, 255));
                    _app.SetProperty(node.Guid, comp.Type, info.Name, col);
                }
            }
            else if (t == typeof(XnaRectangle))
            {
                var r = (XnaRectangle)(current ?? XnaRectangle.Empty);
                int x = r.X, y = r.Y, w = r.Width, h = r.Height;
                FieldLabel("X");
                if (ImGuiNET.ImGui.DragInt(label + "x", ref x)) { r.X = x; _app.SetProperty(node.Guid, comp.Type, info.Name, r); }
                FieldLabel("Y");
                if (ImGuiNET.ImGui.DragInt(label + "y", ref y)) { r.Y = y; _app.SetProperty(node.Guid, comp.Type, info.Name, r); }
                FieldLabel("W");
                if (ImGuiNET.ImGui.DragInt(label + "w", ref w)) { r.Width = w; _app.SetProperty(node.Guid, comp.Type, info.Name, r); }
                FieldLabel("H");
                if (ImGuiNET.ImGui.DragInt(label + "h", ref h)) { r.Height = h; _app.SetProperty(node.Guid, comp.Type, info.Name, r); }
            }
            else if (t == typeof(Quaternion))
            {
                // 2D 旋转：四元数 → 角度（度），编辑后转回四元数
                var q = (Quaternion)(current ?? Quaternion.Identity);
                float rad = (float)Math.Atan2(2f * (q.W * q.Z + q.X * q.Y), 1f - 2f * (q.Y * q.Y + q.Z * q.Z));
                float deg = MathHelper.ToDegrees(rad);
                if (ImGuiNET.ImGui.DragFloat(label, ref deg, 1f, -180f, 180f, "%.1f°"))
                {
                    float newRad = MathHelper.ToRadians(deg);
                    var newQ = Quaternion.CreateFromAxisAngle(XnaVector3.UnitZ, newRad);
                    _app.SetProperty(node.Guid, comp.Type, info.Name, newQ);
                }
            }
            else if (ScenePropertyReflection.ClassifyPropertyType(t, out var elemType, out var kindReason))
            {
                // 容器 / 嵌套：递归渲染（P2b）。序列可增删元素，嵌套可展开逐成员编辑；
                // 提交方式统一是「整个值作为新值写回 SetProperty」—— 与场景资产的序列化语义一致。
                DrawContainerProperty(node, comp, info, current, t, elemType, 0);
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled($"（不支持编辑的类型：{info.PropertyType.Name}）");
                if (kindReason != null)
                    ImGuiNET.ImGui.TextDisabled($"原因：{kindReason}");
            }

            if (writable && !enabled)
                ImGuiNET.ImGui.EndDisabled();
        }

        /// <summary>
        /// 只读属性值的文本呈现（不画输入框）。覆盖检查器会遇到的标量/向量/颜色/尺寸/枚举/资源名。
        /// </summary>
        private static string FormatReadOnlyValue(object? value, Type t)
        {
            if (value == null) return "（无）";
            if (t == typeof(float)) return ((float)value).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            if (t == typeof(double)) return ((double)value).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
            if (t == typeof(int)) return ((int)value).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (t == typeof(long)) return ((long)value).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (t == typeof(bool)) return (bool)value ? "是" : "否";
            if (t == typeof(string)) return string.IsNullOrEmpty((string)value) ? "（空）" : (string)value;
            if (t.IsEnum) return value.ToString() ?? string.Empty;
            if (t == typeof(XnaColor))
            {
                var c = (XnaColor)value;
                return SceneAssetSerializer.ColorToHex(c);
            }
            if (t == typeof(XnaVector2))
            {
                var v = (XnaVector2)value;
                return $"({v.X:0.###}, {v.Y:0.###})";
            }
            if (t == typeof(XnaVector3))
            {
                var v = (XnaVector3)value;
                return $"({v.X:0.###}, {v.Y:0.###}, {v.Z:0.###})";
            }
            if (t == typeof(XnaRectangle))
            {
                var r = (XnaRectangle)value;
                return $"{r.X}, {r.Y}  {r.Width}×{r.Height}";
            }
            if (t == typeof(RenderLayer)) return ((RenderLayer)value).Name ?? string.Empty;
            if (t == typeof(Size2))
            {
                var s = (Size2)value;
                return $"{s.Width}×{s.Height}";
            }
            if (t == typeof(Size2F))
            {
                var s = (Size2F)value;
                return $"{s.Width:0.###}×{s.Height:0.###}";
            }
            return value.ToString() ?? string.Empty;
        }

        // ==================== 容器 / 嵌套（P2b）====================

        /// <summary>
        /// 容器 / 嵌套属性的递归编辑器。
        /// <para>
        /// ★ 提交语义：任何一处修改都是「把整个值作为新值写回 <c>SetProperty</c>」——
        /// 这与场景资产的序列化语义（属性是快照）一致，也天然支持撤销栈。
        /// 深度受 <see cref="ScenePropertyReflection.MaxContainerDepth"/> 限制，防止无限展开。
        /// </para>
        /// </summary>
        private void DrawContainerProperty(
            SceneNodeData node, SceneComponentData comp, ScenePropertyInfo info,
            object? current, Type propertyType, Type? elementType, int depth)
        {
            string baseId = $"##{node.Guid:N}{comp.Type}{info.Name}";

            // —— 序列 ——
            if (elementType != null)
            {
                var items = new List<object?>();
                if (current is System.Collections.IEnumerable en && current is not string)
                {
                    foreach (var item in en) items.Add(item);
                }

                bool open = ImGuiNET.ImGui.CollapsingHeader($"{info.Label}（{items.Count}）##{baseId}");
                HoverTipIcon(info.HoverTip);
                if (!open) return;
                ImGuiNET.ImGui.Indent(14f);
                try
                {
                    // ★ 元素编辑必须提交：此前只 `items[i] = edited` 改了本地列表、从不 CommitSequence
                    //   ⇒ 在序列元素里输入的值（如材质参数 `Brightness=0.5`）**永远不落盘**，只有
                    //   「移除/添加元素」才顺带把列表写回去。用 dirty 标记在循环后统一提交一次
                    //   （每帧只在真正改动时提交，避免逐字符重建文档）。
                    bool dirty = false;
                    for (int i = 0; i < items.Count; i++)
                    {
                        ImGuiNET.ImGui.PushID(baseId + "_el" + i);
                        try
                        {
                            object? item = items[i];
                            // 显式实现 IScenePropertyInlineEditable 的复杂元素：展开成子树逐字段编辑
                            // （默认不展开，避免抢走粒子发射器等既有专用面板的「编辑」入口）
                            if (elementType != null && typeof(IScenePropertyInlineEditable).IsAssignableFrom(elementType))
                            {
                                if (DrawInlineElement(node, comp, info, baseId + "_" + i,
                                                      elementType, item, depth + 1, out object? inlineEdited))
                                {
                                    items[i] = inlineEdited;
                                    dirty = true;
                                }
                            }
                            else if (EditValueInPlace(node, comp, info, baseId + "_" + i,
                                                 elementType, item, depth + 1, out object? edited))
                            {
                                items[i] = edited;
                                dirty = true;
                            }

                            ImGuiNET.ImGui.SameLine();
                            // 粒子发射器元素：除「移除」外提供「编辑」快捷入口，
                            // 直接打开粒子编辑器并选中该发射器（曲线/渐变/预览都在那边）。
                            if (elementType.FullName == "StoneEngine.Particles.ParticleEmitterData")
                            {
                                if (ImGuiNET.ImGui.SmallButton("编辑"))
                                    _app.RequestParticleEditor(node.Guid, i);
                                ImGuiNET.ImGui.SameLine();
                            }
                            if (ImGuiNET.ImGui.SmallButton("移除"))
                            {
                                items.RemoveAt(i);
                                CommitSequence(node, comp, info, propertyType, items);
                                return; // 提交后文档已重建，本帧结束
                            }
                        }
                        finally { ImGuiNET.ImGui.PopID(); }
                    }

                    if (dirty)
                        CommitSequence(node, comp, info, propertyType, items);

                    if (ImGuiNET.ImGui.SmallButton("+ 添加"))
                    {
                        items.Add(DefaultFor(elementType));
                        CommitSequence(node, comp, info, propertyType, items);
                        return;
                    }
                }
                finally { ImGuiNET.ImGui.Unindent(14f); }
                return;
            }

            // —— 嵌套对象 ——
            if (current == null)
            {
                ImGuiNET.ImGui.TextDisabled($"{info.Label}（null）");
                HoverTipIcon(info.HoverTip);
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("创建实例"))
                    _app.SetProperty(node.Guid, comp.Type, info.Name, Activator.CreateInstance(propertyType));
                return;
            }

            bool nestedOpen = ImGuiNET.ImGui.CollapsingHeader($"{info.Label}（{propertyType.Name}）##{baseId}");
            HoverTipIcon(info.HoverTip);
            if (!nestedOpen) return;
            ImGuiNET.ImGui.Indent(14f);
            try
            {
                // 嵌套对象的成员按同一套 [SceneProperty] 规则展开（递归，深度受限）
                var members = ScenePropertyReflection.GetProperties(propertyType);
                bool dirty = false;
                foreach (var member in members)
                {
                    object? memberValue = ScenePropertyReflection.GetValue(current, member);
                    ImGuiNET.ImGui.PushID(baseId + "_" + member.Name);
                    try
                    {
                        var memberType = Nullable.GetUnderlyingType(member.PropertyType) ?? member.PropertyType;
                        if (ScenePropertyReflection.ClassifyPropertyType(memberType, out var memberElem, out _)
                            && (memberElem != null || !ScenePropertyReflection.IsScalarLike(memberType)) && depth + 1 < ScenePropertyReflection.MaxContainerDepth)
                        {
                            // 嵌套里的容器/嵌套：同样递归
                            var wrapper = new ScenePropertyInfo(
                                member.Name, member.Label, member.Category, member.Property,
                                member.PropertyType, member.CanReadEffective, member.CanWriteEffective,
                                member.Min, member.Max, member.Step, member.AssetType, member.EnabledWhen)
                            {
                                HoverTip = member.HoverTip,
                            };
                            DrawContainerProperty(node, comp, wrapper, memberValue,
                                memberType, memberElem, depth + 1);
                        }
                        else
                        {
                            // ★ 嵌套对象的<b>标量成员</b>必须画标签 ——
                            //   EditValueInPlace 只用 `##id` 画控件、本身不带可见文字，
                            //   不给标签的话展开后就是一串无字控件（TextEffects 的 13 个字段最明显）。
                            RowLabel(member.Label, member.HoverTip);
                            if (EditValueInPlace(node, comp, info, baseId + "_" + member.Name,
                                                      memberType, memberValue, depth + 1, out var edited))
                            {
                                ScenePropertyReflection.SetValue(current, member, edited);
                                dirty = true;
                            }
                        }
                    }
                    finally { ImGuiNET.ImGui.PopID(); }
                }
                if (dirty)
                    _app.SetProperty(node.Guid, comp.Type, info.Name, current);
            }
            finally { ImGuiNET.ImGui.Unindent(14f); }
        }

        /// <summary>
        /// 序列元素的<b>内联编辑</b>（仅 <see cref="IScenePropertyInlineEditable"/> 类型）：
        /// 每个元素一棵默认展开的子树，成员按 [SceneProperty] 逐字段渲染。
        /// 返回是否有改动；改动只写回 <paramref name="edited"/>，由调用方统一 <c>CommitSequence</c>
        /// （保证一次编辑 = 一个撤销单元，与序列语义一致）。
        /// </summary>
        private bool DrawInlineElement(SceneNodeData node, SceneComponentData comp, ScenePropertyInfo owner,
            string id, Type type, object? value, int depth, out object? edited)
        {
            edited = value ?? Activator.CreateInstance(type);
            if (edited == null) return false;

            bool dirty = false;
            ImGuiNET.ImGui.PushID(id);
            try
            {
                string inlineTitle = type == typeof(TweenSpec) ? "补间" : type.Name;
                bool open = ImGuiNET.ImGui.TreeNodeEx($"{inlineTitle}##inline",
                    ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen);
                if (!open) return false;

                ImGuiNET.ImGui.Indent(14f);
                try
                {
                    foreach (var member in ScenePropertyReflection.GetProperties(type))
                    {
                        object? memberValue = ScenePropertyReflection.GetValue(edited, member);
                        ImGuiNET.ImGui.PushID(member.Name);
                        try
                        {
                            var memberType = Nullable.GetUnderlyingType(member.PropertyType) ?? member.PropertyType;
                            if (ScenePropertyReflection.ClassifyPropertyType(memberType, out var subElem, out _)
                                && (subElem != null || !ScenePropertyReflection.IsScalarLike(memberType)))
                            {
                                // 元素内再嵌容器不展开（避免递归提交语义复杂化）；
                                // TweenSpec 这类纯标量/枚举结构不受影响。
                                ImGuiNET.ImGui.TextDisabled($"{member.Label}（容器/嵌套需专用面板）");
                                continue;
                            }

                            RowLabel(member.Label, member.HoverTip);
                            if (EditValueInPlace(node, comp, owner, "##v", memberType, memberValue,
                                                 depth + 1, out object? newMember))
                            {
                                ScenePropertyReflection.SetValue(edited, member, newMember);
                                dirty = true;
                            }
                        }
                        finally { ImGuiNET.ImGui.PopID(); }
                    }
                }
                finally
                {
                    ImGuiNET.ImGui.Unindent(14f);
                    ImGuiNET.ImGui.TreePop();
                }
            }
            finally { ImGuiNET.ImGui.PopID(); }

            // 树展开后光标停在最后一个子项行；换行让调用方的「移除」按钮落在独立一行，
            // 避免与最后一个字段控件叠在同一行。
            ImGuiNET.ImGui.NewLine();
            return dirty;
        }

        /// <summary>把序列写回属性（整个列表作为新值提交）。</summary>
        private void CommitSequence(
            SceneNodeData node, SceneComponentData comp, ScenePropertyInfo info,
            Type propertyType, List<object?> items)
        {
            try
            {
                // ★ 提交值必须与**声明类型**一致：属性序列化按声明类型进行（SceneAssetSerializer.ValueToJson），
                //   声明 T[] 却提交 List<T> 会因实例类型不匹配而抛（仓库首个数组型 [SceneProperty] 就是 PolygonVertices，
                //   这里提前修掉，避免"在检查器手动编辑序列 → 提交失败"）。
                Type core = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
                Type elem = GetSequenceElementType(propertyType);
                object value;
                if (core.IsArray)
                {
                    var array = Array.CreateInstance(elem, items.Count);
                    for (int i = 0; i < items.Count; i++) array.SetValue(items[i], i);
                    value = array;
                }
                else
                {
                    var listType = typeof(List<>).MakeGenericType(elem);
                    var list = (System.Collections.IList)Activator.CreateInstance(listType)!;
                    foreach (var item in items) list.Add(item);
                    value = list;
                }
                _app.SetProperty(node.Guid, comp.Type, info.Name, value);
            }
            catch (Exception ex)
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.90f, 0.55f, 0.35f, 1f),
                    "提交序列失败：" + ex.Message);
            }
        }

        private static Type GetSequenceElementType(Type propertyType)
        {
            var core = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
            if (core.IsArray) return core.GetElementType()!;
            return core.GetGenericArguments()[0];
        }

        /// <summary>
        /// 原地编辑单个值（标量 / 枚举 / 颜色 / 向量 / 字符串）。返回是否被修改，修改后的值经 <paramref name="edited"/> 返回。
        /// 嵌套对象与容器不在此处理（由调用方递归）。
        /// </summary>
        private bool EditValueInPlace(
            SceneNodeData node, SceneComponentData comp, ScenePropertyInfo owner,
            string id, Type t, object? value, int depth, out object? edited)
        {
            edited = value;
            bool changed = false;

            if (t == typeof(float))
            {
                float v = (float)(value ?? 0f);
                if (ImGuiNET.ImGui.DragFloat(id, ref v, 0.05f, 0f, 0f, "%.3f")) { edited = v; changed = true; }
            }
            else if (t == typeof(double))
            {
                double v = (double)(value ?? 0d);
                if (ImGuiNET.ImGui.InputDouble(id, ref v, 0.01, 0d, "%.6f")) { edited = v; changed = true; }
            }
            else if (t == typeof(int))
            {
                int v = (int)(value ?? 0);
                if (ImGuiNET.ImGui.DragInt(id, ref v, 1f, int.MinValue, int.MaxValue)) { edited = v; changed = true; }
            }
            else if (t == typeof(bool))
            {
                bool v = (bool)(value ?? false);
                if (ImGuiNET.ImGui.Checkbox(id, ref v)) { edited = v; changed = true; }
            }
            else if (t == typeof(string))
            {
                string v = value as string ?? string.Empty;
                if (ImGuiNET.ImGui.InputText(id, ref v, 256)) { edited = v; changed = true; }
            }
            else if (t.IsEnum)
            {
                // 容器元素 / 嵌套成员：与主属性共用同一套枚举编辑器
                if (DrawEnumEditor(id, t, value, out object? newEnum))
                { edited = newEnum; changed = true; }
            }
            else if (t == typeof(XnaColor))
            {
                var c = value is XnaColor cc ? cc : XnaColor.White;
                var v = new System.Numerics.Vector4(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
                if (ImGuiNET.ImGui.ColorEdit4(id, ref v))
                { edited = new XnaColor(v); changed = true; }
            }
            else if (t == typeof(XnaVector2))
            {
                var v = value is XnaVector2 vv ? vv : XnaVector2.Zero;
                float x = v.X, y = v.Y;
                ImGuiNET.ImGui.SetNextItemWidth(70f);
                if (ImGuiNET.ImGui.DragFloat(id + "x", ref x, 0.05f)) { v.X = x; changed = true; }
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(70f);
                if (ImGuiNET.ImGui.DragFloat(id + "y", ref y, 0.05f)) { v.Y = y; changed = true; }
                if (changed) edited = v;
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled($"（{t.Name}）");
            }

            return changed;
        }

        // ==================== 枚举编辑（普通枚举单选 / [Flags] 枚举多选）====================

        /// <summary>
        /// 枚举编辑器统一入口（主属性 / 脚本字段 / 容器元素与嵌套成员三处共用）。
        /// <list type="bullet">
        /// <item>普通枚举 → 单选 Combo（既有行为，逐字保留）；</item>
        /// <item><c>[Flags]</c> 枚举 → 弹出多选位列表（逐位 Checkbox）。</item>
        /// </list>
        /// 返回是否被修改，新值经 <paramref name="newValue"/> 返回。
        /// </summary>
        private bool DrawEnumEditor(string label, Type t, object? current, out object? newValue)
        {
            newValue = current;

            if (!ScenePropertyFlags.IsFlagsEnum(t))
            {
                var names = Enum.GetNames(t);
                // current 为 null 时（属性未存储在组件数据中），默认选中第一个枚举值
                string? currentName = current != null ? Enum.GetName(t, current) : null;
                int sel = currentName != null ? Array.IndexOf(names, currentName) : 0;
                if (sel < 0) sel = 0;
                if (!ImGuiNET.ImGui.Combo(label, ref sel, names, names.Length)) return false;
                newValue = Enum.Parse(t, names[sel]);
                return true;
            }

            return DrawFlagsEnumEditor(label, t, current, out newValue);
        }

        /// <summary>
        /// <c>[Flags]</c> 枚举的多选编辑器。
        /// <para>
        /// ★ 必须多选：组合值（<c>A | B</c>）用单选 Combo 表达不了；而且旧实现走
        /// <c>Enum.GetName</c> —— 它对组合值返回 <c>null</c>，于是回退到下标 0，
        /// 把 <c>Category1 | Category2</c> 显示成 <c>None</c>（显示值与实际值不符），
        /// 用户一旦点开单选列表，其它位就被抹掉。
        /// </para>
        /// <para>
        /// 弹窗在点击选项后<b>不自动关闭</b>（<c>BeginCombo</c> 手动循环的语义，与
        /// <c>Combo()</c> 封装不同），因此可连续勾选多个位；长列表（如 16 层碰撞掩码）
        /// 顶部提供「全选 / 清空」快捷。
        /// </para>
        /// </summary>
        private bool DrawFlagsEnumEditor(string label, Type t, object? current, out object? newValue)
        {
            newValue = current;
            var options = ScenePropertyFlags.EnumerateFlags(t);
            if (options.Count == 0) return false;

            object? edited = current;

            // BeginCombo 返回 false 表示未展开 —— 此时按 ImGui 约定不得调用 EndCombo
            if (!ImGuiNET.ImGui.BeginCombo(label, ScenePropertyFlags.DescribeFlags(current, t)))
                return false;

            if (ImGuiNET.ImGui.SmallButton($"全选##{label}~all"))
                edited = ScenePropertyFlags.AllFlags(t);
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton($"清空##{label}~none"))
                edited = ScenePropertyFlags.ZeroFlags(t);
            ImGuiNET.ImGui.Separator();

            // ★ 自定义预设（「自定义枚举」面板定义，随工程保存）：点击即「设为该组合」（覆盖语义）。
            //   与逐位勾选分成两组 —— 二者语义不同（预设是覆盖、位是切换），混在一起会让人猜不到点下去会怎样。
            var presets = ScenePropertyFlags.GetCustomOptions(t);
            if (presets.Count > 0)
            {
                ImGuiNET.ImGui.TextDisabled("预设");
                ulong editedBits = ScenePropertyFlags.ToBits(edited, t);
                foreach (var preset in presets)
                {
                    // 精确相等才高亮：应用是覆盖语义，"包含"不代表当前值就是这个预设
                    bool active = editedBits == preset.Bits;
                    if (ImGuiNET.ImGui.Selectable($"{preset.Name}##{label}~p{preset.Name}", active))
                        edited = ScenePropertyFlags.ApplyCustomOption(t, preset);
                    if (active) ImGuiNET.ImGui.SetItemDefaultFocus();
                }
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.TextDisabled("位");
            }

            foreach (var option in options)
            {
                bool on = ScenePropertyFlags.HasFlag(edited, t, option);
                // 选项 id 需全局唯一：label 已含节点/组件/属性，再拼选项名
                if (ImGuiNET.ImGui.Checkbox($"{option.Name}##{label}~{option.Name}", ref on))
                    edited = ScenePropertyFlags.ToggleFlag(edited, t, option);
            }
            ImGuiNET.ImGui.EndCombo();

            if (Equals(edited, current)) return false;
            newValue = edited;
            return true;
        }

        /// <summary>为序列的新元素取默认值（值类型 default；类若无参构造可建则建，否则 null）。</summary>
        private static object? DefaultFor(Type t)
        {
            try
            {
                if (t.IsValueType) return Activator.CreateInstance(t);
                return Activator.CreateInstance(t);
            }
            catch { return null; }
        }

        /// <summary>
        /// 求值 EnabledWhen 表达式（形如 "PropName == Value" / "PropName != Value"，值忽略大小写；
        /// 枚举按名称、数值按 InvariantCulture 文本、bool 按 true/false）。无法解析或取不到值则视为「启用」。
        /// </summary>
        private bool EvaluateEnabledWhen(SceneNodeData node, SceneComponentData comp, string? expr)
        {
            if (string.IsNullOrWhiteSpace(expr)) return true;
            int idx = expr.IndexOf("==", StringComparison.Ordinal);
            bool negate = false;
            if (idx < 0)
            {
                idx = expr.IndexOf("!=", StringComparison.Ordinal);
                negate = true;
            }
            if (idx < 0) return true;
            string propName = expr[..idx].Trim();
            string valueStr = expr[(idx + 2)..].Trim().Trim('\'', '"');
            if (propName.Length == 0 || valueStr.Length == 0) return true;

            object? cur = _app.GetProperty(node.Guid, comp.Type, propName);

            // 声明类型：优先 [SceneProperty] 元数据；未标注的 public/internal 属性（如 RigidBody2D.Body）
            // 走反射兜底，用于 null 判定和枚举/布尔/数值的强类型比较。
            Type? hostType = _app.Registry.Resolve(comp.Type);
            ScenePropertyInfo? info = hostType == null
                ? null
                : ScenePropertyReflection.GetProperties(hostType).FirstOrDefault(p => p.Name == propName);
            Type? declaredType = info?.PropertyType;
            System.Reflection.PropertyInfo? rawProp = null;
            if (declaredType == null && hostType != null)
            {
                rawProp = hostType.GetProperty(propName,
                    System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Instance);
                declaredType = rawProp?.PropertyType;
            }

            // null / 非 null（Body != null / Fixture != null）：不能按字符串 "null" 比较。
            if (string.Equals(valueStr, "null", StringComparison.OrdinalIgnoreCase))
            {
                if (cur == null && rawProp != null && rawProp.CanRead)
                {
                    object? liveHost = _app.FindLivePropertyHost(node.Guid, comp.Type);
                    if (liveHost != null)
                    {
                        try { cur = rawProp.GetValue(liveHost); } catch { /* 保底按 null 处理 */ }
                    }
                }
                bool isNull = cur == null;
                return negate ? !isNull : isNull;
            }

            return ScenePropertyEnabledWhen.Compare(cur, declaredType, negate, valueStr);
        }

        /// <summary>
        /// 解析数值属性的有效范围：优先问实况宿主（<see cref="StoneEngine.Core.IScenePropertyRangeProvider"/>），
        /// 没有再回退到 <c>[SceneProperty(Min/Max)]</c> 的静态值。
        /// </summary>
        private void ResolveNumericRange(Guid nodeGuid, ScenePropertyInfo info, out double min, out double max)
        {
            min = info.Min;
            max = info.Max;
            if (_app.FindLiveNode(nodeGuid) is StoneEngine.Core.IScenePropertyRangeProvider provider
                && provider.TryGetNumericRange(info.Name, out double dynamicMin, out double dynamicMax))
            {
                min = dynamicMin;
                max = dynamicMax;
            }
        }

        /// <summary>double 范围安全转 int（越界钳制而不是溢出成 <see cref="int.MinValue"/>）。</summary>
        private static int ToIntBound(double value, int fallback)
        {
            if (double.IsNaN(value)) return fallback;
            if (value <= int.MinValue) return int.MinValue;
            if (value >= int.MaxValue) return int.MaxValue;
            return (int)Math.Round(value);
        }

        private static float ApplyRange(float step) => step <= 0f ? 0.1f : step;

        /// <summary>
        /// 资源选择下拉：按属性声明的资源类型从工程资产目录过滤（可置空）。
        /// 返回是否变更及新值（新值可为 null = 无资源）。
        /// </summary>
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
            if (string.IsNullOrEmpty(current)) return "（选择方法）";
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

        private bool DrawAssetCombo(string label, ScenePropertyInfo info, string? current, out string? newValue)
        {
            newValue = null;

            // 脚本类下拉：数据源来自运行时编译程序集的 ScriptBehaviour 派生类（实时反映热重载）
            if (info.AssetType == ScenePropertyAssetType.Script)
            {
                var types = StoneEngine.Script.Scripts.BehaviourTypes;
                var scriptArr = new string[types.Count + 1];
                scriptArr[0] = "（无）";
                for (int i = 0; i < types.Count; i++)
                    scriptArr[i + 1] = types[i].FullName ?? types[i].Name;
                int scriptSel = Array.IndexOf(scriptArr, current ?? "（无）");
                if (scriptSel < 0) scriptSel = 0;
                if (ImGuiNET.ImGui.Combo(label, ref scriptSel, scriptArr, scriptArr.Length))
                {
                    newValue = scriptSel == 0 ? null : scriptArr[scriptSel];
                    return true;
                }
                return false;
            }

            // 通用脚本事件回调（Trigger 等）：只存方法名，不序列化 delegate。
            if (info.AssetType == ScenePropertyAssetType.EventCallback)
            {
                var evTypes = _app.Registry.Enumerate().Select(e => e.Type).ToList();
                var evOpts = EventCallbackOptions(() => evTypes);
                var evNow = evOpts.FirstOrDefault(o => o.Name == current);
                string evPreview = string.IsNullOrEmpty(current)
                    ? "（选择方法）"
                    : (evNow?.DisplayTitle ?? current + "  [!] 未找到");
                bool evFound = string.IsNullOrEmpty(current) || evNow != null;
                if (!evFound) ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Text,
                    new Vector4(1f, 0.4f, 0.4f, 1f));
                string? evValue = null;
                bool evChanged = false;
                if (ImGuiNET.ImGui.BeginCombo(label, evPreview))
                {
                    if (ImGuiNET.ImGui.Selectable("（无）", string.IsNullOrEmpty(current)))
                    {
                        evValue = null;
                        evChanged = true;
                    }
                    foreach (var o in evOpts)
                    {
                        bool evSel = o.Name == current;
                        if (ImGuiNET.ImGui.Selectable($"{o.DisplayTitle}##{o.Name}_{o.SourceType}", evSel))
                        {
                            evValue = o.Name;
                            evChanged = true;
                        }
                    }
                    if (evOpts.Count == 0)
                        ImGuiNET.ImGui.TextDisabled("（无可用方法）");
                    ImGuiNET.ImGui.EndCombo();
                }
                if (!evFound) ImGuiNET.ImGui.PopStyleColor();
                if (evChanged) { newValue = evValue; return true; }
                return false;
            }

            // 计时器回调方法名下拉（[TimerEventCallback] 通道）：数据源 = 脚本类 + 组件类型的反射清单。
            // 与动画事件面板同一套展示约定：选项标题取 Label（缺省方法名），常驻显示「Label：Description」。
            if (info.AssetType == ScenePropertyAssetType.TimerCallback)
            {
                var cbTypes = _app.Registry.Enumerate().Select(e => e.Type).ToList();
                var cbOpts = TimerCallbackOptions(() => cbTypes);
                var cbNow = cbOpts.FirstOrDefault(o => o.Name == current);
                bool cbFound = string.IsNullOrEmpty(current) || cbNow != null;

                // ★ 当前值不在清单（方法被改名/删除）⇒ 保底显示原值并标红，不静默改写文档
                string cbPreview = TimerCallbackPreview(current, cbOpts);

                if (!cbFound)
                    ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Text, new Vector4(1f, 0.4f, 0.4f, 1f));

                string? cbValue = null;
                bool cbChanged = false;
                if (ImGuiNET.ImGui.BeginCombo(label, cbPreview))
                {
                    if (ImGuiNET.ImGui.Selectable("（无）", string.IsNullOrEmpty(current)))
                    {
                        cbValue = null;          // 清空 = 不派发（opt-in）
                        cbChanged = true;
                    }
                    foreach (var o in cbOpts)
                    {
                        bool cbSel = o.Name == current;
                        if (ImGuiNET.ImGui.Selectable($"{o.DisplayTitle}##{o.Name}_{o.SourceType}", cbSel))
                        {
                            cbValue = o.Name;
                            cbChanged = true;
                        }
                    }
                    if (cbOpts.Count == 0)
                        ImGuiNET.ImGui.TextDisabled("（无可用方法）");
                    ImGuiNET.ImGui.EndCombo();
                }

                if (!cbFound) ImGuiNET.ImGui.PopStyleColor();
                if (cbChanged) { newValue = cbValue; return true; }
                return false;
            }

            var entries = info.AssetType switch
            {
                ScenePropertyAssetType.Texture => _app.Catalog.Textures,
                ScenePropertyAssetType.Audio => _app.Catalog.AudioClips,
                ScenePropertyAssetType.Video => _app.Catalog.Videos,
                ScenePropertyAssetType.TileMap => _app.Catalog.TileMaps,
                ScenePropertyAssetType.Json => _app.Catalog.JsonFiles,
                ScenePropertyAssetType.Gui => _app.Catalog.GuiFiles,
                ScenePropertyAssetType.Font => _app.Catalog.Fonts,
                ScenePropertyAssetType.Animation => _app.Catalog.Animations,
                ScenePropertyAssetType.Sepa => _app.Catalog.Sepas,
                ScenePropertyAssetType.StateMachine => _app.Catalog.StateMachines,
                ScenePropertyAssetType.Shader => _app.Catalog.Shaders,
                ScenePropertyAssetType.CanvasShape => _app.Catalog.CanvasShapes,
                ScenePropertyAssetType.NavGrid => _app.Catalog.NavGrids,
                ScenePropertyAssetType.AIStateMachine => _app.Catalog.AIStateMachines,
                // 2D 骨骼动画：SkeletonAsset 只列 .skel/.skelb（不要回落成全部资产）；
                // 图集（.skatlas）由 SkeletonData.AtlasName 内部按名引用，不是场景属性，故不在此下拉。
                ScenePropertyAssetType.Skeleton => _app.Catalog.Skeletons,
                _ => _app.Catalog.Assets,
            };
            // ★ 显示与存储解耦：下拉显示「文件名+扩展名」（a.DisplayName，如 msyh.ttf / sprite_tint.fx），
            //   选中后写回文档的仍是 a.Name（相对路径去扩展名）——它是 IResourceManager 注册名、
            //   Catalog.Find 查询键、旧场景落盘格式，三者同源；若把显示值直接写回，全部旧档资源引用会失联。
            // ★ TileMap 不提供"（无）"：地图数据是 TileMap 的必需数据，清空后节点没有任何可渲染内容
            //   ⇒ 那个选项是伪功能（用户实测反馈）。其它资产类型保持原行为（可清空引用）。
            bool allowNone = info.AssetType != ScenePropertyAssetType.TileMap;
            var labels = new List<string>();
            if (allowNone) labels.Add("（无）");
            labels.AddRange(entries.Select(a => a.DisplayName));
            var values = new List<string?>();
            if (allowNone) values.Add(null);
            values.AddRange(entries.Select(a => (string?)a.Name));
            int sel = values.IndexOf(current);
            if (sel < 0) sel = 0;   // 当前值不在目录（资源已删/改名）→ 预览「（无）」；不主动改写，原值保持

            // 先算"要不要显示编辑按钮"，因为它决定 Combo 的宽度（全宽 Combo + SameLine 的按钮会被挤出面板）
            var kind = Data.AssetEditorRegistry.ToAssetKind(info.AssetType);
            bool showEdit = !string.IsNullOrEmpty(current) && Data.AssetEditorRegistry.ShouldShowEditButton(kind);
            // P4：只读查看器（如骨骼 .skel → SkeletonViewerPanel）走独立的只读路由，**不**进可编辑能力表。
            bool showView = !string.IsNullOrEmpty(current) && Data.AssetEditorRegistry.ShouldShowViewButton(kind);
            float editW = ImGuiNET.ImGui.CalcTextSize(showEdit ? "编辑" : "预览").X
                          + ImGuiNET.ImGui.GetStyle().FramePadding.X * 2f;
            if (showEdit || showView)
                ImGuiNET.ImGui.SetNextItemWidth(MathF.Max(120f,
                    ImGuiNET.ImGui.GetContentRegionAvail().X - editW - ImGuiNET.ImGui.GetStyle().ItemSpacing.X));

            bool comboChanged = ImGuiNET.ImGui.Combo(label, ref sel, labels.ToArray(), labels.Count);
            if (comboChanged)
            {
                newValue = values[sel];
                return true;
            }

            // ★ 资源下拉右侧的「编辑」按钮：**仅当该资源种类在编辑器内有可打开且能保存的编辑视图**才显示
            //   （判据单一来源 = AssetEditorRegistry：.anim / .asm 已注册；纹理/字体/音频/TileMap/Shader
            //     只有查看器或需外部工具编译 ⇒ 不显示）。
            //   值变化后不需要用户手动赋值：编辑面板保存走 EditorApp.NotifyAssetChanged
            //   （失效字节缓存 + 刷新目录 + 重装场景内所有引用该资产的组件）。
            if (showEdit)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.PushID($"edit_{label}");
                if (ImGuiNET.ImGui.Button("编辑"))
                {
                    var entry = _app.Catalog.Find(current);
                    if (entry == null)
                        StoneEngine.Core.DebugLog.Warn($"[资源] 目录里找不到《{current}》，无法打开编辑器");
                    else if (!Data.AssetEditorRegistry.TryOpen(kind, entry.Uri, out string why))
                        StoneEngine.Core.DebugLog.Warn($"[资源] 打开编辑器失败：{why}");
                }
                ImGuiNET.ImGui.PopID();
            }
            else if (showView)
            {
                // 只读骨骼预览：不显示「编辑」（无关键帧保存），只给「预览」入口。
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.PushID($"view_{label}");
                if (ImGuiNET.ImGui.Button("预览"))
                {
                    var entry = _app.Catalog.Find(current);
                    if (entry == null)
                        StoneEngine.Core.DebugLog.Warn($"[资源] 目录里找不到《{current}》，无法打开只读预览");
                    else if (!Data.AssetEditorRegistry.TryOpenReadOnly(kind, entry.Uri, out string why))
                        StoneEngine.Core.DebugLog.Warn($"[资源] 打开只读预览失败：{why}");
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip(Data.AssetEditorRegistry.ViewButtonTooltip(kind, current));
                ImGuiNET.ImGui.PopID();
            }
            return false;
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
                (string.Empty, string.Empty, "（自身）"),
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
                options.Add((currentPath, currentGuid, $"{currentPath}（缺失）"));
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
            ImGuiNET.ImGui.Text($"关键帧（{keys.Count}）");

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
                    RowLabel("时间（秒）");
                    ImGuiNET.ImGui.SetNextItemWidth(90f);
                    float time = kf.Time;
                    if (ImGuiNET.ImGui.DragFloat("##time", ref time, 0.02f, 0f, 600f, "%.3f"))
                        CommitKeyframe(node, comp, tracks, trackIndex, i, k => k.Time = Math.Max(0f, time));

                    switch (valueType)
                    {
                        case TrackValueType.Float:
                        {
                            RowLabel("值（float）");
                            ImGuiNET.ImGui.SetNextItemWidth(140f);
                            float x = kf.X;
                            if (ImGuiNET.ImGui.DragFloat("##value", ref x, 0.01f))
                                CommitKeyframe(node, comp, tracks, trackIndex, i, k => k.X = x);
                            break;
                        }
                        case TrackValueType.Vector2:
                        {
                            RowLabel("值（Vector2）");
                            var v = new Vector2(kf.X, kf.Y);
                            ImGuiNET.ImGui.SetNextItemWidth(220f);
                            if (ImGuiNET.ImGui.DragFloat2("##value2", ref v, 0.01f))
                                CommitKeyframe(node, comp, tracks, trackIndex, i, k => { k.X = v.X; k.Y = v.Y; });
                            break;
                        }
                        case TrackValueType.Vector3:
                        {
                            RowLabel("值（Vector3）");
                            var v = new Vector3(kf.X, kf.Y, kf.Z);
                            ImGuiNET.ImGui.SetNextItemWidth(270f);
                            if (ImGuiNET.ImGui.DragFloat3("##value3", ref v, 0.01f))
                                CommitKeyframe(node, comp, tracks, trackIndex, i, k => { k.X = v.X; k.Y = v.Y; k.Z = v.Z; });
                            break;
                        }
                        case TrackValueType.Vector4:
                        {
                            RowLabel("值（Vector4）");
                            var v = new Vector4(kf.X, kf.Y, kf.Z, kf.W);
                            ImGuiNET.ImGui.SetNextItemWidth(-1f);
                            if (ImGuiNET.ImGui.DragFloat4("##value4", ref v, 0.01f))
                                CommitKeyframe(node, comp, tracks, trackIndex, i, k => { k.X = v.X; k.Y = v.Y; k.Z = v.Z; k.W = v.W; });
                            break;
                        }
                        default: // Color
                        {
                            RowLabel("值（Color）");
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

        /// <summary>多分量属性的分量标签（X/Y/Z/W/H）与其后的整行输入框。</summary>
        private static void FieldLabel(string text)
        {
            ImGuiNET.ImGui.TextUnformatted(text);
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
        }
    }
}
