using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using StoneEngine.Editor.Commands;
using StoneEngine.Editor.UI.PropertyEditors;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>通用节点图编辑器面板</b>：工具条 + 画布（缩放/平移/拖拽/连线/框选）+ 右键菜单 + 参数侧栏。
    /// <para>
    /// 面板<b>不含任何域语义</b>——标题、节点种类、参数 schema、连线规则全部来自 <see cref="IGraphHost"/>。
    /// 所有结构性变更都经 <c>CommandStack</c> 落地（可撤销）；参数编辑以"载荷快照命令"入栈。
    /// </para>
    /// </summary>
    public sealed class GraphEditorPanel
    {
        private readonly EditorApp _app;
        private readonly PropertyFieldHost _propertyFields;
        private readonly IGraphHost _host;
        private readonly GraphDocument _document;
        private readonly string _assetUri;
        private readonly Action? _saveRequested;
        private readonly Vector2? _initialPosition;
        private readonly Vector2? _initialSize;
        private readonly string? _titleOverride;
        private bool _initialRectApplied;
        /// <summary>当前是否以嵌入方式绘制（DrawEmbedded）；嵌入首次若干帧布局还在收敛，画布尺寸变化时自动重新适配。</summary>
        private bool _embedded;
        private int _embeddedDraws;
        private bool _hasFitted;
        private Vector2 _lastFitSize;

        private readonly GraphCanvas _canvas = new();
        private readonly GraphInteraction _interaction = new();

        private bool _open = true;
        private bool _fitPending = true;
        private bool _dirty;
        private string _status = string.Empty;
        private double _statusUntil;
        private string _renameBuffer = string.Empty;
        private string _renameFor = string.Empty;
        private int _toolbarKindIndex;
        private bool _pendingContextMenu;
        private Vector2 _contextMenuCanvasPos;
        private int _pendingAddKind = -1;
        private bool _pendingAddAtMouse;
        private bool _pendingDeleteSelection;

        // 右键命中连线时的上下文（null = 空白处右键 ⇒ 显示「新建节点」菜单）
        private GraphEdge? _contextMenuEdge;
        private bool _pendingDeleteContextEdge;

        // 条件列表的选中态（按连线记忆；切换连线时重置）
        private GraphEdge? _conditionEdge;
        private int _conditionIndex = -1;
        /// <summary>自检用：一次性请求"把条件列表选中行切到下标 X"（&lt; 0 = 无请求）。</summary>
        private int _selfCheckConditionRow = -1;

        // 参数编辑的撤销会话（见 TrackEdit）
        private string _editSessionKey = string.Empty;
        private string _editBefore = string.Empty;

        private const float SidePanelWidth = 300f;   // 参数表单需要更宽的输入控件，避免控件与标签拥挤

        /// <summary>有未保存改动。</summary>
        public bool IsDirty => _dirty;

        /// <summary>面板是否打开（关闭后由 EditorUi 移除）。</summary>
        public bool IsOpen => _open;

        /// <summary>
        /// 【仅自检】自动适配（fit）完成后的画布缩放；尚未实际绘制/未适配时为 null。
        /// 供"截帧前置条件"反向断言使用：节点正文文本只在 zoom ≥ 0.55 时绘制（见 <c>DrawNodes</c> 的
        /// drawText 门限），若画布 fit 不上去，第 30 帧截图会静默退化成"无正文卡片"、验证通道失去意义。
        /// </summary>
        public float? SelfCheckFittedZoom => _fitPending ? null : _canvas.Zoom;

        /// <summary>请求关闭。</summary>
        public void RequestClose() => _open = false;

        /// <summary>当前文档（供宿主/调用方存取）。</summary>
        public GraphDocument Document => _document;

        /// <summary>请求保存（由调用方注入；为空表示本图暂不支持保存）。</summary>
        public void MarkSaved() => _dirty = false;

        /// <param name="app">编辑器宿主。</param>
        /// <param name="host">域宿主（提供语义）。</param>
        /// <param name="document">图文档（面板直接操作它）。</param>
        /// <param name="assetUri">关联资产路径（可为空；仅用于窗口标识与保存回调）。</param>
        /// <param name="saveRequested">保存回调（M2 落地到 .asm；为空则工具条保存按钮禁用）。</param>
        /// <param name="initialPosition">首次打开时的窗口左上角（屏幕像素；null = ImGui 默认级联位置）。</param>
        /// <param name="initialSize">首次打开时的窗口尺寸（null = 920×580 既有默认）。</param>
        /// <param name="titleOverride">窗口显示标题（null = host.Title [+（未关联资产）]；如 "AI 状态机：guard.aifsm"）。</param>
        public GraphEditorPanel(EditorApp app, IGraphHost host, GraphDocument document,
            string assetUri = "", Action? saveRequested = null,
            Vector2? initialPosition = null, Vector2? initialSize = null,
            string? titleOverride = null)
        {
            _app = app;
            var registry = PropertyDrawerRegistry.CreateDefault();
            registry.Register(new GraphVectorField());
            _propertyFields = new PropertyFieldHost(
                "GraphEditor",
                registry,
                new EditorPropertyEditorServices(app));
            _host = host;
            _document = document;
            _assetUri = assetUri ?? string.Empty;
            _saveRequested = saveRequested;
            _initialPosition = initialPosition;
            _initialSize = initialSize;
            _titleOverride = titleOverride;
        }

        /// <summary>每帧绘制（由 EditorUi 调用）。</summary>
        public void Draw()
        {
            if (!_open) return;
            _embedded = false;

            bool open = _open;
            // ★ 自检期强制浮动到右侧：被自动停靠成标签页时截帧只能拍到同节点的另一页（视口常驻抢焦点），
            //   条件列表/参数侧栏就永远进不了截图。位置刻意避开"视口中心区"断言（窗口中心 240×160）。
            if (_app.IsSelfCheck && _host.SelfCheckWindowRect is { } scRect)
            {
                // 新宿主（AI 状态机）可指定自己的自检窗口矩形，避免与动画状态机自检窗口/工作台互相遮挡。
                ImGuiNET.ImGui.SetNextWindowDockID(0, ImGuiNET.ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowPos(new Vector2(scRect.X, scRect.Y), ImGuiNET.ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowSize(new Vector2(scRect.Width, scRect.Height), ImGuiNET.ImGuiCond.Always);
            }
            else if (_app.IsSelfCheck)
            {
                ImGuiNET.ImGui.SetNextWindowDockID(0, ImGuiNET.ImGuiCond.Always);
                // ★ 尺寸 670×840（左缘 930）：画布宽 = 670 − 侧栏 300 − 边距 ⇒ 约 330px。
                //   为什么必须这么宽：节点正文（动画剪辑名的换行文本）只在 zoom ≥ 0.55 时绘制
                //   （低缩放可读性策略，见 DrawNodes 的 drawText 门限），而画布 auto-fit 的缩放
                //   = (画布宽 − pad) / 内容宽 —— 窄画布会 fit 到 MinZoom 0.35 ⇒ 第 30 帧截帧
                //   永远拍不到"标签换行"的正文，验证通道静默失效（只报 PASS 却看不到效果）。
                //   左缘 930 保持对"视口中心区"（x ≤ 920，见 EditorApp 截图断言）的净空；
                //   绘制次序上图面板在所有浮动面板之后 ⇒ 覆盖动画面板右缘属预期（取证主体是本面板）。
                //   配套：EditorUi 冒烟在第 2 段加了"fit 已完成且 zoom ≥ 0.55"的反向断言，防再次静默退化。
                ImGuiNET.ImGui.SetNextWindowPos(new Vector2(930f, 40f), ImGuiNET.ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowSize(new Vector2(670f, 840f), ImGuiNET.ImGuiCond.Always);
            }
            else if (!_initialRectApplied && (_initialPosition != null || _initialSize != null))
            {
                // 宿主指定了初始矩形（AI 状态机图窗口）：本面板实例首次绘制时强制生效，
                // 忽略同一窗口 id 在旧 imgui.ini 里的历史位置/尺寸（否则新布局可能被旧记录挡住）；之后用户可自由拖动/缩放。
                ImGuiNET.ImGui.SetNextWindowDockID(0, ImGuiNET.ImGuiCond.Always);
                if (_initialPosition is { } initPos) ImGuiNET.ImGui.SetNextWindowPos(initPos, ImGuiNET.ImGuiCond.Always);
                if (_initialSize is { } initSize) ImGuiNET.ImGui.SetNextWindowSize(initSize, ImGuiNET.ImGuiCond.Always);
            }
            else
            {
                ImGuiNET.ImGui.SetNextWindowSize(_initialSize ?? new Vector2(920f, 580f), ImGuiNET.ImGuiCond.FirstUseEver);
                if (_initialPosition is { } initPos)
                    ImGuiNET.ImGui.SetNextWindowPos(initPos, ImGuiNET.ImGuiCond.FirstUseEver);
            }
            _initialRectApplied = true;
            string displayTitle = _titleOverride ?? $"{_host.Title}{(string.IsNullOrEmpty(_assetUri) ? "（未关联资产）" : "")}";
            if (!ImGuiNET.ImGui.Begin($"{displayTitle}###graph_editor_{_assetUri}",
                    ref open))
            {
                ImGuiNET.ImGui.End();
                if (!open) _open = false;
                return;
            }

            try
            {
                DrawBody();
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) _open = false;
            }
        }

        /// <summary>
        /// <b>嵌入绘制</b>（T18）：不创建自己的 ImGui 窗口（无 <c>Begin/End</c>、无 <c>SetNextWindow*</c>），
        /// 由调用方用 <c>BeginChild</c> 提供容器/边框/可用高度；直接绘制工具条 + 画布/侧栏 + 右键菜单 +
        /// 待办动作 + 状态条 + 「新建条件」对话框。供 AI 工作台状态机页把节点图内嵌进页签；
        /// 动画状态机等仍走 <see cref="Draw"/>（窗口壳行为不变）。
        /// </summary>
        public void DrawEmbedded()
        {
            if (!_open) return;
            _embedded = true;
            _embeddedDraws++;
            DrawBody();
        }

        /// <summary>窗口体绘制：<see cref="Draw"/> 的窗口壳与 <see cref="DrawEmbedded"/> 共用，保证两种形态行为一致。</summary>
        private void DrawBody()
        {
            DrawToolbar();
            ImGuiNET.ImGui.Separator();
            DrawCanvasAndSide();
            DrawContextMenu();
            HandlePendingActions();
            DrawStatusBar();
            // 「新建条件」的类型选择对话框：普通窗口（非 ImGui modal，见项目约定），在窗口体之外画
            DrawConditionTypeDialog();
        }

        // ==================== 新建条件：类型选择对话框 ====================
        // 为什么要有它：条件有三族语义（参数比较 / 触发器 / 动画事件），此前靠"三个不同的新建按钮"表达，
        // 用户既分不清（触发器 vs 布尔长得一样），按钮也挤爆了工具栏。改成"一个入口 + 选类型 + 各自的编辑面板"。

        /// <summary>待新建条件的连线（非 null 时显示类型选择对话框）。</summary>
        private GraphEdge? _conditionTypeDialogEdge;

        /// <summary>自检钩子：直接打开"新建条件"类型选择对话框。</summary>
        /// <param name="edge">目标连线。</param>
        public void SelfCheckOpenConditionTypeDialog(GraphEdge edge) => _conditionTypeDialogEdge = edge;

        private void DrawConditionTypeDialog()
        {
            var edge = _conditionTypeDialogEdge;
            if (edge == null) return;

            const ImGuiNET.ImGuiWindowFlags flags = ImGuiNET.ImGuiWindowFlags.AlwaysAutoResize
                                                 | ImGuiNET.ImGuiWindowFlags.NoDocking
                                                 | ImGuiNET.ImGuiWindowFlags.NoCollapse;
            // ★ 自检期钉死位置：新窗口默认落在(60,60)一带，会被动画面板/对话框压住 ⇒ 截帧拍不到
            //   （与图面板自身"强制浮动到 (1130,40)"同一套路）。
            if (_app.IsSelfCheck)
            {
                // 位置要落在"自检里没人占"的空区：早先放 (620,300) 正好被「添加节点」对话框盖住 ⇒ 截帧看不见
                ImGuiNET.ImGui.SetNextWindowPos(new Vector2(620f, 470f), ImGuiNET.ImGuiCond.Always);
            }
            bool open = true;
            if (!ImGuiNET.ImGui.Begin("新建条件###graph_cond_type", ref open, flags))
            {
                ImGuiNET.ImGui.End();
                if (!open) _conditionTypeDialogEdge = null;
                return;
            }

            try
            {
                ImGuiNET.ImGui.TextDisabled("选择条件类型（每类有各自的编辑面板）");
                ImGuiNET.ImGui.Separator();

                if (ImGuiNET.ImGui.Button("参数比较", new Vector2(150f, 0f)))
                    CreateConditionRow(edge, GraphConditionList.KindParameter);
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled(_host.UseGenericVariables
                    ? "变量 == / != / > / < … 某个值（Bool / Float / Int / String）"
                    : "变量 >= / == … 某个值（连续量、开关、字符串、向量）");

                // ★ 条件类型按宿主能力出现：AI 状态机只有「参数比较」（无触发器变量 / 动画事件）。
                if (_host.SupportsTriggerConditions)
                {
                    if (ImGuiNET.ImGui.Button("触发器", new Vector2(150f, 0f)))
                        CreateConditionRow(edge, GraphConditionList.KindTrigger);
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.TextDisabled("一次性事件：与别的条件 AND 即「条件满足且触发」");
                }

                if (_host.SupportsEventConditions)
                {
                    if (ImGuiNET.ImGui.Button("动画事件", new Vector2(150f, 0f)))
                        CreateConditionRow(edge, GraphConditionList.KindEvent);
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.TextDisabled("剪辑开始 / 结束 / 循环一轮 / 命名剪辑事件");
                }

                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.Button("取消")) _conditionTypeDialogEdge = null;
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) _conditionTypeDialogEdge = null;
            }
        }

        /// <summary>按选定类型追加一条条件行并选中它。</summary>
        private void CreateConditionRow(GraphEdge edge, string kind)
        {
            var rows = GraphConditionList.Parse(GraphParamStore.Get(edge.Payload, "conditions", string.Empty));
            var row = new GraphConditionRow { Kind = kind };
            if (kind == GraphConditionList.KindTrigger)
            {
                // 触发器：默认选第一个已声明的 trigger 变量（没有就留空，面板会提示去变量面板新建）
                row.Param = FirstParameterOfType(StoneEngine.Animation.AnimationParameterType.Trigger);
            }
            else if (kind == GraphConditionList.KindEvent)
            {
                row.EventScope = "SourceState";
                row.Event = "ClipFinished";
                row.EventName = string.Empty;
            }
            else if (_host.UseGenericVariables)
            {
                // 通用参数条件：默认取第一个已声明变量（没有则留空，面板提示去参数表新建）
                IReadOnlyList<GraphVariableDef> vars = _host.ParseVariables(_document.DomainPayload);
                GraphVariableDef? first = vars.Count > 0 ? vars[0] : null;
                row.Param = first?.Name ?? string.Empty;
                row.ValueType = first != null
                    ? _host.ConditionValueTypeForVariable(first.Type)
                    : DefaultGenericValueType();
                row.Mode = GraphConditionList.DefaultMode;
                row.Value = GenericConditionDefaultValue(row.ValueType);
            }
            else
            {
                // 2026-12-22：FSM 参数条件默认行按首个非 Trigger 变量初始化（Bool 变量 → ValueType=Bool / 值 true），
                // 不再固定生成 `(未命名) == 0`（Float），否则用户在下拉框里看到变量名却没真正选中、只能看数值比较。
                row = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.CreateDefaultParameterCondition(
                    StoneEngine.Animation.StateMachineAssetIO.ParseParameters(_document.DomainPayload));
            }
            rows.Add(row);

            string before = edge.Payload;
            edge.Payload = GraphParamStore.Set(edge.Payload, "conditions", GraphConditionList.Serialize(rows));
            CommitEdgePayload(edge, before);
            _conditionEdge = edge;
            _conditionIndex = rows.Count - 1;
            _conditionTypeDialogEdge = null;
        }

        /// <summary>取第一个该类型的已声明变量名（没有返回空串）。</summary>
        private string FirstParameterOfType(StoneEngine.Animation.AnimationParameterType type)
        {
            foreach (var p in StoneEngine.Animation.StateMachineAssetIO.ParseParameters(_document.DomainPayload))
            {
                if (p.Type == type) return p.Name;
            }
            return string.Empty;
        }

        // ==================== 工具条 ====================

        private void DrawToolbar()
        {
            var kinds = _host.NodeKinds;
            // ★ 嵌入模式（T18）响应式：可用宽度不足时工具条分两行（第一行：节点类型/新建/适配/删除；
            //   第二行：撤销/重做/保存/统计），避免按钮被裁；宽度 800~900 时省略末尾统计（信息仍在侧栏/工具栏）。
            //   动画图窗口（非嵌入）保持既有单行布局不变。
            float toolbarAvail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            bool twoRows = _embedded && toolbarAvail < 800f;
            if (kinds.Count > 0)
            {
                var labels = new string[kinds.Count];
                for (int i = 0; i < kinds.Count; i++) labels[i] = kinds[i].Label;
                ImGuiNET.ImGui.SetNextItemWidth(120f);
                ImGuiNET.ImGui.Combo("##new_kind", ref _toolbarKindIndex, labels, labels.Length);
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("新建节点"))
                {
                    _pendingAddKind = Math.Clamp(_toolbarKindIndex, 0, kinds.Count - 1);
                    _pendingAddAtMouse = false;
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("在视图中心创建；在画布空白处右键可在鼠标位置创建");
                ImGuiNET.ImGui.SameLine();
            }

            if (ImGuiNET.ImGui.Button("适配视图"))
                _fitPending = true;
            ImGuiNET.ImGui.SameLine();

            bool hasSelection = HasSelection();
            ImGuiNET.ImGui.BeginDisabled(!hasSelection);
            if (ImGuiNET.ImGui.Button("删除选中"))
                _pendingDeleteSelection = true;
            ImGuiNET.ImGui.EndDisabled();
            if (twoRows) ImGuiNET.ImGui.NewLine();
            else ImGuiNET.ImGui.SameLine();

            ImGuiNET.ImGui.BeginDisabled(!_app.Commands.CanUndo);
            if (ImGuiNET.ImGui.Button("撤销")) { _app.Commands.Undo(); MarkDirty(); }
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.BeginDisabled(!_app.Commands.CanRedo);
            if (ImGuiNET.ImGui.Button("重做")) { _app.Commands.Redo(); MarkDirty(); }
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();

            ImGuiNET.ImGui.BeginDisabled(_saveRequested == null);
            if (ImGuiNET.ImGui.Button("保存")) _saveRequested?.Invoke();
            ImGuiNET.ImGui.EndDisabled();
            if (_dirty)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled("（有未保存改动）");
            }

            // 统计文本：动画（非嵌入）恒显示（既有行为）；嵌入模式仅在放得下时显示（800~900 宽省略、两行时第二行放得下才显示）。
            bool showStats = !_embedded || toolbarAvail >= 900f
                || (twoRows && ImGuiNET.ImGui.GetContentRegionAvail().X > 175f);
            if (showStats)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled($"节点 {_document.Nodes.Count} · 连线 {_document.Edges.Count} · 缩放 {_canvas.Zoom * 100f:0}%");
            }
        }

        // ==================== 画布 + 侧栏 ====================

        private void DrawCanvasAndSide()
        {
            var avail = ImGuiNET.ImGui.GetContentRegionAvail();
            // 嵌入模式（T18）工作台较窄时收窄侧栏（仍 ≥ 268：参数/条件表单可用），把宽度让给画布，
            // 避免窄窗口下 fit 掉到 0.55 以下导致节点正文不绘制；动画图窗口（非嵌入）保持 300 不变。
            float sideW = SidePanelWidth;
            if (_embedded && avail.X < 900f)
                sideW = Math.Clamp(avail.X * 0.40f, 268f, SidePanelWidth);
            float canvasW = MathF.Max(160f, avail.X - sideW - 8f);

            // ★★ IMGUI 铁律：`BeginChild` 返回 false（子区域被**完全裁切**——如窗口最小化/尺寸为 0）
            //   时**仍必须调用 `EndChild()`**（imgui.h 明载：Always call a matching EndChild() regardless of its return value）。
            //   旧写法把 EndChild 放进 `if` 里 ⇒ 一旦子区域被完全裁切就漏配对，父窗口 `End()` 立刻撞
            //   `(g.WithinEndChild) && "Must call EndChild() and not End()!"` ——表现为**编辑器窗口焦点变更（失焦/最小化）即崩**。
            //   判据：BeginChild 的返回值只用来决定"要不要提交内容"，绝不能用来决定"要不要 EndChild"。
            bool canvasVisible = ImGuiNET.ImGui.BeginChild("##graph_canvas", new Vector2(canvasW, avail.Y), ImGuiNET.ImGuiChildFlags.Borders);
            if (canvasVisible)
            {
                var origin = ImGuiNET.ImGui.GetCursorScreenPos();
                var size = ImGuiNET.ImGui.GetContentRegionAvail();
                ImGuiNET.ImGui.InvisibleButton("##surface", size);
                bool hovered = ImGuiNET.ImGui.IsItemHovered();

                bool canFit = size.X > 8f && size.Y > 8f;
                // ★ 嵌入模式（T18）：首次若干帧父容器（停靠页签/工作台）尺寸可能还在收敛，首帧 fit 会偏小；
                //   画布尺寸变化时自动重适配，保证节点正文（zoom ≥ 0.55）在稳定布局下可读。
                if (canFit && _embedded && _hasFitted && _embeddedDraws <= 6
                    && (MathF.Abs(size.X - _lastFitSize.X) > 4f || MathF.Abs(size.Y - _lastFitSize.Y) > 4f))
                    _fitPending = true;
                if (_fitPending && canFit)
                {
                    // ★ P2：适配用**可视矩形**（含折行值行）——否则内容变高的节点会被顶边裁掉。
                    var probe = GraphRenderer.BuildMetrics(_canvas.Zoom);
                    var probeRects = new List<GraphRect>(_document.Nodes.Count);
                    foreach (var n in _document.Nodes)
                        probeRects.Add(GraphSceneLayout.MeasureNodeRect(n, _document, _host, probe));
                    _canvas.FitToNodes(probeRects, size);
                    _fitPending = false;
                    _lastFitSize = size;
                    _hasFitted = true;
                }

                // ★★ P2 统一几何：当帧布局快照（节点可视矩形 + 端口槽位 + 连线折线）。
                //   渲染 / 命中 / 拖拽 / 预览全部读它 ⇒「画出来的」与「点得到的」必然一致（P1 遗留的端口偏移由此消除）。
                var layout = GraphSceneLayout.Build(_document, _host, GraphRenderer.BuildMetrics(_canvas.Zoom));

                // 交互（先交互后绘制：同一帧内坐标一致）
                _interaction.Update(_document, _host, _canvas, layout, origin, size, hovered, OnEdgeCreatedIntent);

                // 侧栏选中态 = 从文档 IsSelected 反查（每帧一次）：这样**外部**预置的选中
                // （如自检冒烟文档预先选好连线）也能立刻显示出来，而不是必须点一下鼠标。
                RefreshSideSelection();

                var dl = ImGuiNET.ImGui.GetWindowDrawList();
                GraphRenderer.DrawGrid(dl, _canvas, origin, size, Vector2.Zero);
                // 聚焦模式：悬停节点/连线时相关连线高亮、无关元素幽灵化（判定见 GraphFocus 纯函数）
                GraphRenderer.DrawEdges(dl, _document, _host, _canvas, layout, origin, size,
                    _interaction.HoverNode?.Id, _interaction.HoverEdge);

                if (_interaction.EdgeDragActive)
                {
                    GraphRenderer.DrawEdgePreview(dl, _interaction.EdgePreviewPath,
                        _canvas, origin, _interaction.EdgeDragValid, _canvas.Zoom);
                }

                GraphRenderer.DrawNodes(dl, _document, _host, _canvas, layout, origin,
                    _interaction.HoverNode, _interaction.HoverPort);

                if (_interaction.BoxActive && ImGuiNET.ImGui.IsMouseDown(ImGuiNET.ImGuiMouseButton.Left))
                {
                    var a = _canvas.CanvasToScreen(_interaction.BoxStartCanvas, origin);
                    var b = _canvas.CanvasToScreen(_interaction.BoxEndCanvas, origin);
                    GraphRenderer.DrawSelectionRect(dl, a, b);
                }

                if (hovered && ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiNET.ImGuiMouseButton.Left)
                    && _interaction.HoverNode == null)
                    _fitPending = true;

                if (hovered && ImGuiNET.ImGui.IsMouseClicked(ImGuiNET.ImGuiMouseButton.Right))
                {
                    // ★ 只记意图：OpenPopup 必须在**面板级**调用。在画布 child 内调用会与该处的
                    //   BeginPopup 落在不同 ID 栈 ⇒ 菜单永远弹不出来（曾报"右键无法创建节点"）。
                    _pendingContextMenu = true;
                    _contextMenuCanvasPos = _interaction.MouseCanvas;

                    // ★ 右键命中连线 ⇒ 该菜单变成「过渡菜单」（含删除该过渡），并顺手选中它
                    //   （让侧栏同步显示这条过渡的参数与条件）。命中节点/空白时沿用「新建节点」菜单。
                    _contextMenuEdge = _interaction.HoverEdge;
                    if (_contextMenuEdge != null)
                    {
                        GraphInteraction.ClearSelection(_document);
                        _contextMenuEdge.IsSelected = true;
                        RefreshSideSelection();
                    }
                }

                // 悬停提示
                if (!_interaction.IsPanning && _interaction.HoverNode != null)
                {
                    ImGuiNET.ImGui.SetTooltip($"{(string.IsNullOrEmpty(_interaction.HoverNode.Title) ? "(未命名)" : _interaction.HoverNode.Title)}" +
                                              $"\n拖动可移动（拖动空白处可框选）\n从端口圆点拖出可连线（亮色 = 已接线，暗色 = 可新建）");
                }
                else if (!_interaction.IsPanning && _interaction.HoverEdge != null)
                {
                    // ★ P1：连线的**完整**信息在悬停时展示（画布标签只放短摘要，二者分工）
                    string? edgeTooltip = _host.GetEdgeTooltip(_document, _interaction.HoverEdge);
                    if (!string.IsNullOrEmpty(edgeTooltip))
                        ImGuiNET.ImGui.SetTooltip(edgeTooltip);
                }

                HandleCanvasCommits();
            }
            ImGuiNET.ImGui.EndChild();   // ★ 无条件配对（见上方 BeginChild 处的说明）

            ImGuiNET.ImGui.SameLine();
            DrawSidePanel();
        }

        /// <summary>处理拖拽/框选在"松开帧"的提交（转成 Undo 命令或选中变更）。</summary>
        private void HandleCanvasCommits()
        {
            if (!ImGuiNET.ImGui.IsMouseReleased(ImGuiNET.ImGuiMouseButton.Left)) return;

            if (_interaction.ConsumeNodeDragCommit(out var origins))
            {
                var moves = new List<(GraphNode Node, float FromX, float FromY, float ToX, float ToY)>(origins.Count);
                foreach (var (node, ox, oy) in origins)
                    moves.Add((node, ox, oy, node.X, node.Y));
                // 位移已应用到文档 ⇒ 用 Push（不再重放 Do）
                _app.Commands.Push(new MoveGraphNodesCommand(moves));
                MarkDirty();
            }

            var box = _interaction.ConsumeBoxCommit(_document);
            if (box != null)
            {
                foreach (var n in box) n.IsSelected = true;   // 交互已在按下时清空（除非按了 Shift）
                if (box.Count == 1) _selectedNode = box[0];
            }
            // 侧栏选中态由每帧的 RefreshSideSelection 统一刷新（见 DrawCanvasAndSide）
        }

        /// <summary>刷新侧栏对象（优先单选节点/连线）。</summary>
        private void RefreshSideSelection()
        {
            GraphNode? single = null;
            int count = 0;
            foreach (var n in _document.Nodes)
            {
                if (!n.IsSelected) continue;
                count++;
                single = n;
            }
            _selectedNode = count == 1 ? single : null;

            // ★ 连线选中（与节点同款：从文档 IsSelected 反查 —— 避免交互层的残留状态）
            GraphEdge? singleEdge = null;
            int edgeCount = 0;
            foreach (var e in _document.Edges)
            {
                if (!e.IsSelected) continue;
                edgeCount++;
                singleEdge = e;
            }
            _selectedEdge = edgeCount == 1 ? singleEdge : null;
            if (_selectedEdge != null) _selectedNode = null;   // 节点 / 连线 二选一显示
        }

        private GraphNode? _selectedNode;
        private GraphEdge? _selectedEdge;

        private void DrawSidePanel()
        {
            // ★ BeginChild 的返回值只决定"是否提交内容"，EndChild 必须无条件配对（详见 ##graph_canvas 处的说明）
            bool sideVisible = ImGuiNET.ImGui.BeginChild("##graph_side", new Vector2(0f, 0f), ImGuiNET.ImGuiChildFlags.Borders);
            if (sideVisible)
            {
                // ★ 变量面板常驻侧栏顶部：条件只能引用**已声明变量**，编条件时必须能同时看到/新建变量，
                //   否则就成了"先选边→看不到变量→凭记忆敲名字"（曾经的写法，导致条件引用了未定义变量）。
                DrawVariablesPanel();

                if (_selectedNode != null)
                {
                    DrawNodeInspector(_selectedNode);
                }
                else if (_selectedEdge != null)
                {
                    DrawEdgeInspector(_selectedEdge);
                }
                else
                {
                    ImGuiNET.ImGui.TextDisabled("未选中对象");
                    ImGuiNET.ImGui.Spacing();
                    ImGuiNET.ImGui.TextDisabled("操作提示：");
                    ImGuiNET.ImGui.BulletText("拖动节点移动；拖动空白框选");
                    ImGuiNET.ImGui.BulletText("从节点右侧圆点拖到左侧圆点连线");
                    ImGuiNET.ImGui.BulletText("空白处右键：在鼠标位置新建节点");
                    ImGuiNET.ImGui.BulletText("中键平移；滚轮缩放；双击空白适配");
                    ImGuiNET.ImGui.BulletText("选中单个节点/连线后在此编辑其参数");
                }
            }
            ImGuiNET.ImGui.EndChild();   // ★ 无条件配对
        }

        // ==================== 变量（参数表）面板 ====================
        // 数据来源 = GraphDocument.DomainPayload（参数表文本，与"图 → 状态机"的既有通路一致）。
        // 每次改动都写回文本 + 进撤销栈，保存时由 StateMachineGraphHost.SyncToMachine 解析成 .asm 的 parameters。

        /// <summary>变量面板是否展开（默认展开；常驻侧栏顶部）。</summary>
        private bool _variablesExpanded = true;

        private void DrawVariablesPanel()
        {
            // ★ 通用变量面板（AI 状态机等新宿主）：名字/类型/默认值由宿主的 GraphVariableDef 驱动；
            //   默认（动画状态机）继续走下方既有专用面板，行为与既有自检完全不变。
            if (_host.UseGenericVariables)
            {
                DrawGenericVariablesPanel();
                return;
            }

            var warnings = new List<string>();
            var parameters = StoneEngine.Animation.StateMachineAssetIO.ParseParameters(_document.DomainPayload, warnings);

            bool open = ImGuiNET.ImGui.CollapsingHeader($"变量（参数表）  共 {parameters.Count} 个###graph_vars",
                _variablesExpanded ? ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen : ImGuiNET.ImGuiTreeNodeFlags.None);
            _variablesExpanded = open;
            if (!open)
            {
                // 收起时也要把"坏引用"提醒挂在标题行上（否则收起＝看不见问题）
                int hidden = StoneEngine.Editor.UI.Graph.StateMachineGraphHost
                    .CollectUndeclaredVariables(_document, null).Count;
                if (hidden > 0)
                {
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.TextColored(WarnColor, $"（{hidden} 个未声明变量被引用）");
                }
                return;
            }

            if (ImGuiNET.ImGui.Button("新建变量"))
            {
                string before = _document.DomainPayload;
                parameters.Add(new StoneEngine.Animation.AnimationParameter("NewVariable",
                    StoneEngine.Animation.AnimationParameterType.Float));
                ApplyParameters(parameters, before, "新建变量");
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("变量 = 状态机参数：条件只能引用这里声明过的名字（脚本用 SetFloat/SetBool/SetTrigger… 写入）");

            // —— 变量行：[名字] [类型▾] [默认值] [删除] ——
            int removeIndex = -1;
            for (int i = 0; i < parameters.Count; i++)
            {
                var p = parameters[i];
                ImGuiNET.ImGui.PushID(i);

                string rowBefore = _document.DomainPayload;
                var nameBuf = p.Name;
                ImGuiNET.ImGui.SetNextItemWidth(120f);
                if (ImGuiNET.ImGui.InputTextWithHint("##var_name", "变量名", ref nameBuf, 64))
                {
                    p.Name = nameBuf;
                    ApplyParameters(parameters, rowBefore, "改变量名");
                }
                TrackDomainEdit($"var:{i}:name", rowBefore);

                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(120f);
                var typeLabels = ParameterTypeLabels;
                int typeIndex = Math.Clamp((int)p.Type, 0, typeLabels.Length - 1);
                if (ImGuiNET.ImGui.Combo("##var_type", ref typeIndex, typeLabels, typeLabels.Length))
                {
                    p.Type = (StoneEngine.Animation.AnimationParameterType)typeIndex;
                    ApplyParameters(parameters, rowBefore, "改变量类型");
                }

                // —— 默认值编辑器：按类型给控件（★ 布尔 = true/false 下拉；向量 = N 个带 X/Y/Z/W 的浮点框）——
                DrawParameterDefaultEditor(p, parameters, rowBefore);

                // ★ 删除按钮放**自己一行**：与名字/类型/默认值挤一行时会被侧栏右边界裁掉
                //   （实测：只看得见半个"删"字；ImGui 的 SameLine 不换行、不报错）。
                if (ImGuiNET.ImGui.SmallButton("删除该变量")) removeIndex = i;

                ImGuiNET.ImGui.PopID();
                ImGuiNET.ImGui.Separator();
            }
            if (removeIndex >= 0)
            {
                string before = _document.DomainPayload;
                parameters.RemoveAt(removeIndex);
                ApplyParameters(parameters, before, "删除变量");
            }

            // —— 引用检查：条件里引用了未声明变量 ⇒ 红字 + 一键补建 ——
            var missing = StoneEngine.Editor.UI.Graph.StateMachineGraphHost
                .CollectUndeclaredVariables(_document, null);
            if (missing.Count > 0)
            {
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.TextColored(WarnColor,
                    $"! {missing.Count} 个变量被条件引用但未声明（这些条件在运行期永远不会命中）：");
                foreach (var (name, type) in missing)
                    ImGuiNET.ImGui.BulletText($"{name}：建议类型 {StateMachineGraphHost.ParameterTypeLabel(type)}");
                if (ImGuiNET.ImGui.Button("一键补建这些变量"))
                {
                    string before = _document.DomainPayload;
                    int added = StateMachineGraphHost.AddUndeclaredVariables(_document, null);
                    PushDomainEdit(before, "补建变量");
                    Console.WriteLine($"[StateMachine] 变量面板：一键补建 {added} 个变量（类型取自条件）");
                }
            }
        }


        // ==================== 通用变量（参数表）面板（UseGenericVariables 宿主） ====================

        /// <summary>通用变量面板：新建/改名/类型/默认值/删除 + 未声明变量检查与一键补建（全部由宿主钩子驱动）。</summary>
        private void DrawGenericVariablesPanel()
        {
            var warnings = new List<string>();
            var variables = new List<GraphVariableDef>(_host.ParseVariables(_document.DomainPayload, warnings));
            var types = _host.VariableTypes;
            string title = string.IsNullOrEmpty(_host.VariablesPanelTitle) ? "变量（参数表）" : _host.VariablesPanelTitle;
            bool open = ImGuiNET.ImGui.CollapsingHeader($"{title}  共 {variables.Count} 个###graph_vars",
                _variablesExpanded ? ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen : ImGuiNET.ImGuiTreeNodeFlags.None);
            _variablesExpanded = open;
            var missing = _host.CollectUndeclaredVariables(_document);
            if (!open)
            {
                if (missing.Count > 0)
                {
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.TextColored(WarnColor, $"（{missing.Count} 个未声明变量被引用）");
                }
                return;
            }

            if (types.Count > 0 && ImGuiNET.ImGui.Button("新建变量"))
            {
                string before = _document.DomainPayload;
                GraphVariableTypeOption firstType = types[0];
                variables.Add(new GraphVariableDef
                {
                    Name = UniqueVariableName(variables, "NewVariable"),
                    Type = firstType.Value,
                    DefaultValue = firstType.DefaultValue,
                });
                ApplyGenericVariables(variables, before, "新建变量");
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("变量 = 状态机参数：条件只能引用这里声明过的名字（脚本写入黑板）");

            // —— 变量行：[名字] [类型▾] [默认值] [删除该变量] ——
            int removeIndex = -1;
            for (int i = 0; i < variables.Count; i++)
            {
                GraphVariableDef p = variables[i];
                ImGuiNET.ImGui.PushID(i);
                string rowBefore = _document.DomainPayload;
                string nameBuf = p.Name;
                ImGuiNET.ImGui.SetNextItemWidth(120f);
                if (ImGuiNET.ImGui.InputTextWithHint("##var_name", "变量名", ref nameBuf, 64))
                {
                    p.Name = nameBuf;
                    ApplyGenericVariables(variables, rowBefore, "改变量名");
                }
                TrackDomainEdit($"var:{i}:name", rowBefore);

                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(120f);
                int typeIndex = 0;
                var typeLabels = new string[types.Count];
                for (int t = 0; t < types.Count; t++)
                {
                    typeLabels[t] = types[t].Display;
                    if (string.Equals(types[t].Value, p.Type, StringComparison.OrdinalIgnoreCase)) typeIndex = t;
                }
                if (types.Count > 0 && ImGuiNET.ImGui.Combo("##var_type", ref typeIndex, typeLabels, typeLabels.Length))
                {
                    GraphVariableTypeOption picked = types[Math.Clamp(typeIndex, 0, types.Count - 1)];
                    if (!string.Equals(p.Type, picked.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Type = picked.Value;
                        p.DefaultValue = picked.DefaultValue;
                        ApplyGenericVariables(variables, rowBefore, "改变量类型");
                        PushDomainEdit(rowBefore, "改变量类型");
                    }
                }

                DrawGenericVariableDefaultEditor(p, variables, rowBefore, types);

                if (ImGuiNET.ImGui.SmallButton("删除该变量")) removeIndex = i;
                ImGuiNET.ImGui.PopID();
                ImGuiNET.ImGui.Separator();
            }
            if (removeIndex >= 0)
            {
                string before = _document.DomainPayload;
                variables.RemoveAt(removeIndex);
                ApplyGenericVariables(variables, before, "删除变量");
                PushDomainEdit(before, "删除变量");
            }

            // —— 引用检查：条件引用了未声明变量 ⇒ 红字 + 一键补建 ——
            if (missing.Count > 0)
            {
                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.TextColored(WarnColor,
                    $"! {missing.Count} 个变量被条件引用但未声明（这些条件在运行期永远不会命中）：");
                foreach (var (name, type) in missing)
                    ImGuiNET.ImGui.BulletText($"{name}：建议类型 {_host.VariableTypeDisplay(type)}");
                if (ImGuiNET.ImGui.Button("一键补建这些变量"))
                {
                    string before = _document.DomainPayload;
                    int added = _host.AddUndeclaredVariables(_document, null);
                    _domainEditPending = true;
                    _domainEditBefore = before;
                    _domainEditName = "补建变量";
                    PushDomainEdit(before, "补建变量");
                    Console.WriteLine($"[Graph] 变量面板：一键补建 {added} 个变量（类型取自条件）");
                }
            }
        }

        /// <summary>通用变量默认值编辑器（按类型选项的 EditorKind：Bool 下拉 / Int / Float / String；None 无默认值）。</summary>
        private void DrawGenericVariableDefaultEditor(GraphVariableDef p, List<GraphVariableDef> variables,
            string rowBefore, IReadOnlyList<GraphVariableTypeOption> types)
        {
            GraphVariableEditorKind kind = GraphVariableEditorKind.String;
            for (int t = 0; t < types.Count; t++)
            {
                if (!string.Equals(types[t].Value, p.Type, StringComparison.OrdinalIgnoreCase)) continue;
                kind = types[t].EditorKind;
                break;
            }
            if (kind == GraphVariableEditorKind.None)
            {
                ImGuiNET.ImGui.TextDisabled("（无默认值）");
                return;
            }

            string target = "Graph/var/" + p.Name + "/default";
            Action writeDomain = () => _document.DomainPayload = _host.FormatVariables(variables);
            switch (kind)
            {
                case GraphVariableEditorKind.Bool:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.var.default.bool", Label = "默认值", ValueType = typeof(string),
                        Kind = PropertyFieldKind.Choice,
                        Choices = new List<PropertyChoice>
                        {
                            new("false", "false"),
                            new("true", "true"),
                        },
                    };
                    var binding = new GraphDomainBinding<string>(
                        _app, _document, descriptor, target,
                        () => GraphConditionList.TryParseBool(p.DefaultValue, out bool b) && b ? "true" : "false",
                        v => { p.DefaultValue = string.Equals(v, "true", StringComparison.Ordinal) ? "true" : "false"; writeDomain(); },
                        "改变量默认值", () => { }, MarkDirty, continuous: false);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = 140f,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case GraphVariableEditorKind.Int:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.var.default.int", Label = "默认值", ValueType = typeof(int),
                        Kind = PropertyFieldKind.Int, Min = int.MinValue, Max = int.MaxValue, Step = 1,
                    };
                    var binding = new GraphDomainBinding<int>(
                        _app, _document, descriptor, target,
                        () => int.TryParse(p.DefaultValue, NumberStyles.Integer, CultureInfo.InvariantCulture,
                            out int v) ? v : 0,
                        v => { p.DefaultValue = v.ToString(CultureInfo.InvariantCulture); writeDomain(); },
                        "改变量默认值", () => { }, MarkDirty, continuous: true);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = 140f,
                        NumericMode = NumericFieldMode.Input,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case GraphVariableEditorKind.Float:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.var.default.float", Label = "默认值", ValueType = typeof(float),
                        Kind = PropertyFieldKind.Float, Min = float.MinValue, Max = float.MaxValue,
                    };
                    var binding = new GraphDomainBinding<float>(
                        _app, _document, descriptor, target,
                        () => float.TryParse(p.DefaultValue, NumberStyles.Float, CultureInfo.InvariantCulture,
                            out float v) ? v : 0f,
                        v =>
                        {
                            float safe = float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
                            p.DefaultValue = safe.ToString("0.####", CultureInfo.InvariantCulture);
                            writeDomain();
                        },
                        "改变量默认值", () => { }, MarkDirty, continuous: true);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = 140f,
                        NumericMode = NumericFieldMode.Input,
                        FormatOverride = "%.4g",
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                default:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.var.default.string", Label = "默认值", ValueType = typeof(string),
                        Kind = PropertyFieldKind.String, MaxLength = 128,
                    };
                    var binding = new GraphDomainBinding<string>(
                        _app, _document, descriptor, target,
                        () => p.DefaultValue ?? string.Empty,
                        v => { p.DefaultValue = v; writeDomain(); },
                        "改变量默认值", () => { }, MarkDirty, continuous: true);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = 180f,
                        MaxLengthOverride = 128,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
            }
        }

        /// <summary>写回通用变量表（经宿主 FormatVariables）并标记撤销会话。</summary>
        private void ApplyGenericVariables(List<GraphVariableDef> variables, string before, string commandName)
        {
            _document.DomainPayload = _host.FormatVariables(variables);
            _domainEditPending = true;
            _domainEditBefore = before;
            _domainEditName = commandName;
        }

        /// <summary>生成不重名的变量名（baseName、baseName2、…）。</summary>
        private static string UniqueVariableName(IReadOnlyList<GraphVariableDef> variables, string baseName)
        {
            string candidate = baseName;
            for (int n = 2; ; n++)
            {
                bool taken = false;
                foreach (GraphVariableDef v in variables)
                {
                    if (string.Equals(v.Name, candidate, StringComparison.Ordinal)) { taken = true; break; }
                }
                if (!taken) return candidate;
                candidate = baseName + n;
            }
        }

        /// <summary>通用条件行的默认值文本（Bool 默认 true：新建条件通常想表达「为真」；数值 0；字符串空）。</summary>
        private static string GenericConditionDefaultValue(string? valueType) => (valueType ?? string.Empty).ToLowerInvariant() switch
        {
            "bool" => "true",
            "int" or "float" => "0",
            _ => string.Empty,
        };

        /// <summary>通用条件下拉缺省值类型（无变量时取宿主首个变量类型的条件类型；再退回 String）。</summary>
        private string DefaultGenericValueType()
        {
            IReadOnlyList<GraphVariableTypeOption> types = _host.VariableTypes;
            return types.Count > 0 ? _host.ConditionValueTypeForVariable(types[0].Value) : "String";
        }

        /// <summary>条件比较值类型文本 → 值编辑器种类（通用路径：Bool/Int/Float/String，未知按 String）。</summary>
        private static GraphVariableEditorKind ValueEditorKind(string? valueType) => (valueType ?? string.Empty).ToLowerInvariant() switch
        {
            "bool" => GraphVariableEditorKind.Bool,
            "int" => GraphVariableEditorKind.Int,
            "float" => GraphVariableEditorKind.Float,
            _ => GraphVariableEditorKind.String,
        };

        /// <summary>字符串列表包含判定（序数比较；null 安全）。</summary>
        private static bool ContainsOrdinal(IReadOnlyList<string>? list, string? value)
        {
            if (list == null || value == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 通用条件行编辑器（仅参数条件：变量 → 运算符 → 值；一元运算符无需值）。
        /// 变量/运算符/值类型全部由宿主变量表与 schema 驱动；条件类型对话框已由 <see cref="IGraphHost.SupportsTriggerConditions"/> 等门控。
        /// </summary>
        private void DrawGenericConditionRowEditor(GraphEdge edge, GraphParamDef def, List<GraphConditionRow> rows, GraphConditionRow row)
        {
            var declared = new List<GraphVariableDef>(_host.ParseVariables(_document.DomainPayload));
            var declaredTypes = new Dictionary<string, string>(StringComparer.Ordinal);
            var declaredNames = new List<string>();
            foreach (GraphVariableDef v in declared)
            {
                if (string.IsNullOrEmpty(v.Name)) continue;
                if (declaredTypes.ContainsKey(v.Name)) continue;
                declaredTypes[v.Name] = v.Type;
                declaredNames.Add(v.Name);
            }

            // —— 变量（下拉；列出已声明变量 + 当前未声明值占位）——
            ImGuiNET.ImGui.TextDisabled("变量");
            {
                var labels = new List<string>(declaredNames);
                int sel = declaredNames.IndexOf(row.Param ?? string.Empty);
                if (sel < 0 && !string.IsNullOrEmpty(row.Param))
                {
                    labels.Add(row.Param + "（未声明）");
                    sel = labels.Count - 1;
                }
                if (labels.Count == 0)
                {
                    ImGuiNET.ImGui.TextColored(WarnColor, "还没有变量 —— 请在上方「变量（参数表）」里新建一个");
                }
                else
                {
                    if (sel < 0) sel = 0;
                    string varBefore = edge.Payload;
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.Combo("##cond_var", ref sel, labels.ToArray(), labels.Count))
                    {
                        string picked = sel >= 0 && sel < declaredNames.Count ? declaredNames[sel] : (row.Param ?? string.Empty);
                        string newValueType = declaredTypes.TryGetValue(picked, out string? vt)
                            ? _host.ConditionValueTypeForVariable(vt)
                            : row.ValueType;
                        bool typeChanged = !string.Equals(newValueType, row.ValueType, StringComparison.OrdinalIgnoreCase);
                        row.Param = picked;
                        row.ValueType = newValueType;
                        if (typeChanged) row.Value = GenericConditionDefaultValue(newValueType);
                        WriteConditionRow(edge, def, rows, _conditionIndex, row);
                    }
                    CommitEdgePayload(edge, varBefore);
                }
                if (!string.IsNullOrEmpty(row.Param) && !declaredTypes.ContainsKey(row.Param))
                    ImGuiNET.ImGui.TextColored(WarnColor,
                        $"!「{row.Param}」未在变量表里声明（仍可用于脚本写入的黑板键；补建后条件才会按该类型校验）");
            }

            // —— 运算符（按当前值类型过滤；候选值与显示名来自 schema）——
            ImGuiNET.ImGui.TextDisabled("运算符");
            {
                IReadOnlyList<string> allowed = _host.AllowedConditionOperators(row.ValueType);
                var opts = new List<GraphEnumOption>();
                foreach (GraphEnumOption o in def.Operators)
                {
                    if (allowed.Count == 0 || ContainsOrdinal(allowed, o.Value)) opts.Add(o);
                }
                if (opts.Count == 0) opts.AddRange(def.Operators);
                var opLabels = new List<string>();
                int opIndex = -1;
                for (int i = 0; i < opts.Count; i++)
                {
                    opLabels.Add(opts[i].Display);
                    if (opIndex < 0 && string.Equals(opts[i].Value, row.Mode, StringComparison.Ordinal)) opIndex = i;
                }
                if (opIndex < 0) opIndex = 0;
                string opBefore = edge.Payload;
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                if (opLabels.Count > 0 && ImGuiNET.ImGui.Combo("##cond_op", ref opIndex, opLabels.ToArray(), opLabels.Count))
                {
                    row.Mode = opts[Math.Clamp(opIndex, 0, opts.Count - 1)].Value;
                    WriteConditionRow(edge, def, rows, _conditionIndex, row);
                }
                CommitEdgePayload(edge, opBefore);
            }

            // —— 值（一元运算符无需值）——
            if (ContainsOrdinal(def.ValueOptionalModes, row.Mode))
            {
                ImGuiNET.ImGui.TextDisabled("（无需值：由运算符自行判定）");
                return;
            }
            ImGuiNET.ImGui.TextDisabled("值");
            string valueBefore = edge.Payload;
            switch (ValueEditorKind(row.ValueType))
            {
                case GraphVariableEditorKind.Bool:
                {
                    int idx = GraphConditionList.TryParseBool(row.Value, out bool b) && b ? 1 : 0;
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.Combo("##cond_vbool", ref idx, BoolLabels, BoolLabels.Length))
                    {
                        row.Value = idx == 1 ? "true" : "false";
                        WriteConditionRow(edge, def, rows, _conditionIndex, row);
                    }
                    CommitEdgePayload(edge, valueBefore);
                    break;
                }
                case GraphVariableEditorKind.Int:
                {
                    int v = int.TryParse(row.Value, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.InputInt("##cond_vint", ref v, 0, 0))
                    {
                        row.Value = v.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        WriteConditionRow(edge, def, rows, _conditionIndex, row);
                    }
                    TrackEdit($"edge:{def.Name}:value", edge, valueBefore);
                    break;
                }
                case GraphVariableEditorKind.Float:
                {
                    float v = float.TryParse(row.Value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float parsed) ? parsed : 0f;
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.InputFloat("##cond_vfloat", ref v, 0f, 0f, "%.4g"))
                    {
                        row.Value = float.IsNaN(v) || float.IsInfinity(v)
                            ? "0" : v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
                        WriteConditionRow(edge, def, rows, _conditionIndex, row);
                    }
                    TrackEdit($"edge:{def.Name}:value", edge, valueBefore);
                    break;
                }
                default:
                {
                    string v = row.Value ?? string.Empty;
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.InputText("##cond_vstr", ref v, 128))
                    {
                        row.Value = v;
                        WriteConditionRow(edge, def, rows, _conditionIndex, row);
                    }
                    TrackEdit($"edge:{def.Name}:value", edge, valueBefore);
                    break;
                }
            }
        }
        /// <summary>按参数类型绘制默认值编辑器（触发器没有默认值）。</summary>
        private void DrawParameterDefaultEditor(StoneEngine.Animation.AnimationParameter p,
            List<StoneEngine.Animation.AnimationParameter> parameters, string rowBefore)
        {
            int components = StoneEngine.Animation.AnimationParameterTypes.ComponentCount(p.Type);
            if (p.Type == StoneEngine.Animation.AnimationParameterType.Trigger)
            {
                ImGuiNET.ImGui.TextDisabled("（一次性事件，无默认值）");
                return;
            }

            string target = "Graph/param/" + p.Name + "/default";
            Action writeDomain = () => _document.DomainPayload =
                StoneEngine.Animation.StateMachineAssetIO.FormatParameters(parameters);
            switch (p.Type)
            {
                case StoneEngine.Animation.AnimationParameterType.Float:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.param.default.float", Label = "默认值", ValueType = typeof(float),
                        Kind = PropertyFieldKind.Float, Min = float.MinValue, Max = float.MaxValue,
                    };
                    var binding = new GraphDomainBinding<float>(
                        _app, _document, descriptor, target,
                        () => p.DefaultFloat,
                        v => { p.DefaultFloat = v; writeDomain(); },
                        "改变量默认值", () => { }, MarkDirty, continuous: true);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = 140f,
                        NumericMode = NumericFieldMode.Input,
                        FormatOverride = "%.4g",
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case StoneEngine.Animation.AnimationParameterType.Int:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.param.default.int", Label = "默认值", ValueType = typeof(int),
                        Kind = PropertyFieldKind.Int, Min = int.MinValue, Max = int.MaxValue, Step = 1,
                    };
                    var binding = new GraphDomainBinding<int>(
                        _app, _document, descriptor, target,
                        () => p.DefaultInt,
                        v => { p.DefaultInt = v; writeDomain(); },
                        "改变量默认值", () => { }, MarkDirty, continuous: true);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = 140f,
                        NumericMode = NumericFieldMode.Input,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case StoneEngine.Animation.AnimationParameterType.Bool:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.param.default.bool", Label = "默认值", ValueType = typeof(string),
                        Kind = PropertyFieldKind.Choice,
                        Choices = new List<PropertyChoice>
                        {
                            new("false", "false"),
                            new("true", "true"),
                        },
                    };
                    var binding = new GraphDomainBinding<string>(
                        _app, _document, descriptor, target,
                        () => p.DefaultBool ? "true" : "false",
                        v => { p.DefaultBool = string.Equals(v, "true", StringComparison.Ordinal); writeDomain(); },
                        "改变量默认值", () => { }, MarkDirty, continuous: false);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = 140f,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case StoneEngine.Animation.AnimationParameterType.String:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.param.default.string", Label = "默认值", ValueType = typeof(string),
                        Kind = PropertyFieldKind.String, MaxLength = 128,
                    };
                    var binding = new GraphDomainBinding<string>(
                        _app, _document, descriptor, target,
                        () => p.DefaultString,
                        v => { p.DefaultString = v; writeDomain(); },
                        "改变量默认值", () => { }, MarkDirty, continuous: true);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = 180f,
                        MaxLengthOverride = 128,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                default:
                {
                    // 向量：沿用旧的「X/Y/Z/W 标签 + 70px 输入框、两个一行」布局；每个分量一次手势一条命令。
                    ImGuiNET.ImGui.TextDisabled("默认值");
                    for (int c = 0; c < components; c++)
                    {
                        if ((c & 1) != 0) ImGuiNET.ImGui.SameLine();
                        var descriptor = new PropertyFieldDescriptor
                        {
                            Key = "graph.param.default.vector." + c,
                            Label = GraphConditionList.ComponentLabel(c),
                            ValueType = typeof(float), Kind = PropertyFieldKind.Float,
                            Min = float.MinValue, Max = float.MaxValue,
                        };
                        int component = c;
                        var binding = new GraphDomainBinding<float>(
                            _app, _document, descriptor,
                            "Graph/param/" + p.Name + "/default/" + c,
                            () => p.GetDefaultComponent(component),
                            v => { p.SetDefaultComponent(component, v); writeDomain(); },
                            "改变量默认值", () => { }, MarkDirty, continuous: true);
                        _propertyFields.Draw(binding, new PropertyFieldOptions
                        {
                            RowStyle = FieldRowStyle.InlineFixedLabel,
                            LabelWidth = 0f,
                            ExplicitControlWidth = 70f,
                            NumericMode = NumericFieldMode.Input,
                            FormatOverride = "%.4g",
                            ShowClearButton = false,
                            ShowRevertOverrideButton = false,
                        });
                    }
                    break;
                }
            }
        }

        /// <summary>写回参数表文本并进撤销栈（<paramref name="before"/> 是本次改动前的文本）。</summary>
        private void ApplyParameters(List<StoneEngine.Animation.AnimationParameter> parameters,
            string before, string commandName)
        {
            _document.DomainPayload = StoneEngine.Animation.StateMachineAssetIO.FormatParameters(parameters);
            _domainEditPending = true;
            _domainEditBefore = before;
            _domainEditName = commandName;
        }

        /// <summary>文本框类控件的"失焦入栈"（与 <see cref="TrackEdit"/> 同一套撤销会话约定）。</summary>
        private void TrackDomainEdit(string key, string before)
        {
            if (!_domainEditPending) return;
            if (ImGuiNET.ImGui.IsItemActive()) return;          // 仍在编辑 ⇒ 等失焦
            PushDomainEdit(before, _domainEditName);
        }

        /// <summary>把一次变量面板改动压入撤销栈（值已应用 ⇒ 用 Push）。</summary>
        private void PushDomainEdit(string before, string commandName)
        {
            if (!_domainEditPending) return;
            _domainEditPending = false;
            if (string.Equals(before, _document.DomainPayload, StringComparison.Ordinal)) return;
            _app.Commands.Push(new SetDomainPayloadCommand(_document, before, _document.DomainPayload, commandName));
            MarkDirty();
        }

        private bool _domainEditPending;
        private string _domainEditBefore = string.Empty;
        private string _domainEditName = string.Empty;

        private static readonly string[] ParameterTypeLabels =
        {
            "float", "int", "bool", "trigger", "string", "vector2", "vector3", "vector4",
        };

        private static readonly string[] BoolLabels = { "false", "true" };

        /// <summary>告警色（红字）。</summary>
        private static readonly System.Numerics.Vector4 WarnColor = new(0.95f, 0.45f, 0.35f, 1f);

        /// <summary>
        /// <b>聚合组切换器</b>（P2）：画布上同一对「源 → 目标」的多条过渡合并渲染为一条线 + "N 条"徽标，
        /// 命中只能落到<b>代表边</b> ⇒ 这里按文档顺序列出同组过渡、点击即切换选中
        /// （否则第 2..N 条过渡永远选不中、永远编辑不到——聚合渲染的必要配套）。
        /// </summary>
        private void DrawEdgeGroupSwitcher(GraphEdge edge)
        {
            var group = CollectSiblingEdges(edge);
            if (group.Count <= 1) return;

            ImGuiNET.ImGui.TextDisabled($"该连接共 {group.Count} 条过渡（画布聚合为 1 条线）");
            for (int i = 0; i < group.Count; i++)
            {
                var e = group[i];
                if (i > 0) ImGuiNET.ImGui.SameLine();
                bool cur = ReferenceEquals(e, edge);
                if (cur) ImGuiNET.ImGui.BeginDisabled();
                if (ImGuiNET.ImGui.Button($"#{i + 1}##edge_group_{i}"))
                {
                    GraphInteraction.ClearSelection(_document);
                    e.IsSelected = true;
                    RefreshSideSelection();
                    SetStatus($"已切换到过渡 #{i + 1}");
                }
                if (cur) ImGuiNET.ImGui.EndDisabled();
            }
            ImGuiNET.ImGui.Separator();
        }

        /// <summary>同「源 → 目标」的全部过渡（按文档顺序；聚合渲染的组成员口径）。</summary>
        private List<GraphEdge> CollectSiblingEdges(GraphEdge edge)
        {
            var list = new List<GraphEdge>();
            foreach (var e in _document.Edges)
            {
                if (string.Equals(e.FromNode, edge.FromNode, StringComparison.Ordinal)
                    && string.Equals(e.ToNode, edge.ToNode, StringComparison.Ordinal))
                    list.Add(e);
            }
            return list;
        }

        /// <summary>
        /// <b>过渡检查器</b>：编辑连线的参数（过渡时长 / 退出时间 / 组合逻辑 / 条件列表等）。
        /// 参数与校验全部来自 <see cref="IGraphHost.GetEdgeParamSchema"/>（通用层不解释语义）。
        /// </summary>
        private void DrawEdgeInspector(GraphEdge edge)
        {
            ImGuiNET.ImGui.TextDisabled("过渡（连线）");
            ImGuiNET.ImGui.Separator();

            var fromNode = _document.FindNode(edge.FromNode);
            var toNode = _document.FindNode(edge.ToNode);
            ImGuiNET.ImGui.TextDisabled($"{fromNode?.Title ?? "?"}  ->  {toNode?.Title ?? "?"}");
            DrawEdgeGroupSwitcher(edge);
            ImGuiNET.ImGui.Spacing();

            var schema = _host.GetEdgeParamSchema(_document, edge);
            if (schema == null || schema.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("（该连线无可配置参数）");
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled("参数");
                foreach (var def in schema)
                {
                    if (def == null || string.IsNullOrEmpty(def.Name)) continue;
                    string label = def.Display;

                    // 条件列表有专属编辑器（可增删 + 模板字段），不走通用标量分支
                    if (def.Kind == GraphParamKind.ConditionList)
                    {
                        DrawConditionList(edge, def);
                        continue;
                    }

                    string before = edge.Payload;

                    // 与节点参数表单同一约定：标签独占一行（ImGui 会把标签画在控件右侧，控件占满 ⇒ 溢出）
                    if (def.Kind != GraphParamKind.Bool)
                        ImGuiNET.ImGui.TextDisabled(label);

                    switch (def.Kind)
                    {
                        case GraphParamKind.Bool:
                        {
                            bool v = GraphParamStore.GetBool(edge.Payload, def.Name, def.Default == "true");
                            if (ImGuiNET.ImGui.Checkbox($"{label}##{def.Name}", ref v))
                                edge.Payload = GraphParamStore.SetBool(edge.Payload, def.Name, v);
                            CommitEdgePayload(edge, before);   // 勾选是"一次性变更"：当帧返回值与写回同帧
                            break;
                        }
                        case GraphParamKind.Float:
                        {
                            float v = GraphParamStore.GetFloat(edge.Payload, def.Name,
                                float.TryParse(def.Default, out float d) ? d : 0f);
                            ImGuiNET.ImGui.SetNextItemWidth(-1f);
                            if (ImGuiNET.ImGui.DragFloat($"##{def.Name}", ref v, 0.01f))
                            {
                                edge.Payload = GraphParamStore.SetNumber(edge.Payload, def.Name, v);
                                _dirty = true;
                            }
                            TrackEdit($"edge:{def.Name}", edge, before);
                            break;
                        }
                        case GraphParamKind.Int:
                        {
                            int v = GraphParamStore.GetInt(edge.Payload, def.Name);
                            ImGuiNET.ImGui.SetNextItemWidth(-1f);
                            if (ImGuiNET.ImGui.DragInt($"##{def.Name}", ref v))
                            {
                                edge.Payload = GraphParamStore.SetNumber(edge.Payload, def.Name, v);
                                _dirty = true;
                            }
                            TrackEdit($"edge:{def.Name}", edge, before);
                            break;
                        }
                        case GraphParamKind.Enum:
                        {
                            DrawEnumCombo(edge, def, before);
                            break;
                        }
                        default:
                        {
                            string v = GraphParamStore.Get(edge.Payload, def.Name, def.Default);
                            ImGuiNET.ImGui.SetNextItemWidth(-1f);
                            if (ImGuiNET.ImGui.InputText($"##{def.Name}", ref v, 256))
                            {
                                edge.Payload = GraphParamStore.Set(edge.Payload, def.Name, v);
                                _dirty = true;
                            }
                            TrackEdit($"edge:{def.Name}", edge, before);
                            break;
                        }
                    }
                    if (!string.IsNullOrEmpty(def.Tooltip) && ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip(def.Tooltip);
                }
            }

            ImGuiNET.ImGui.Spacing();
            if (ImGuiNET.ImGui.Button("删除该过渡"))
                _app.Commands.Execute(new RemoveGraphEdgeCommand(_document, _host, edge));
        }

        /// <summary>连线上的枚举参数（如组合逻辑 AND/OR）。</summary>
        private void DrawEnumCombo(GraphEdge edge, GraphParamDef def, string payloadBefore)
        {
            var options = def.EnumOptions;
            if (options == null || options.Count == 0) return;
            var labels = OptionLabels(options);
            string current = GraphParamStore.Get(edge.Payload, def.Name, def.Default);
            int sel = Math.Max(0, GraphConditionList.IndexOf(options, current));
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo($"##{def.Name}", ref sel, labels, labels.Length))
                edge.Payload = GraphParamStore.Set(edge.Payload, def.Name, options[sel].Value);
            CommitEdgePayload(edge, payloadBefore);
        }

        /// <summary>
        /// <b>条件列表编辑器</b>（需求：新建 / 删除条件 + 列表展示 + 模板字段编辑）。
        /// <para>
        /// 每行 = [变量类型][变量名称][逻辑运算符][值]；列表展示 = <c>[变量名称][运算符][值]</c>。
        /// 取值候选（变量类型 / 运算符）来自 schema，通用层不理解语义。
        /// </para>
        /// </summary>
        /// <summary>自检钩子：把条件列表的选中行切到指定下标（一次性；仅冒烟用，运行时无影响）。</summary>
        /// <param name="index">目标行下标（越界会被夹取到合法范围）。</param>
        public void SelfCheckSelectConditionRow(int index) => _selfCheckConditionRow = index;

        private void DrawConditionList(GraphEdge edge, GraphParamDef def)
        {            ImGuiNET.ImGui.TextDisabled(def.Display);
            if (!string.IsNullOrEmpty(def.Tooltip) && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(def.Tooltip);

            if (!ReferenceEquals(_conditionEdge, edge))
            {
                _conditionEdge = edge;
                _conditionIndex = -1;
            }

            var rows = GraphConditionList.Parse(GraphParamStore.Get(edge.Payload, def.Name, def.Default));
            if (_conditionIndex >= rows.Count) _conditionIndex = rows.Count - 1;
            // ★ 默认选中首行：模板字段（变量类型/名称/运算符/值）只在"选中某行"时绘制，
            //   若首次打开时无选中，四个字段根本看不见（用户无从下手）⇒ 有行就选第一行。
            if (_conditionIndex < 0 && rows.Count > 0) _conditionIndex = 0;
            // 自检用：把选中行切到指定下标（一次性请求），让"另一些行类型"的字段分支也在真帧里画到
            if (_selfCheckConditionRow >= 0 && rows.Count > 0)
            {
                _conditionIndex = Math.Clamp(_selfCheckConditionRow, 0, rows.Count - 1);
                _selfCheckConditionRow = -1;
            }

            // —— 行操作：只留「新建条件」「删除选中」两个入口 ——
            // 「新建条件」弹出**类型选择对话框**（参数比较 / 触发器 / 动画事件），每类有各自的编辑面板；
            // 早先那三个"新建 X 条件"按钮已删（用户根本分不清触发器与布尔的区别，且四个按钮挤一行会被裁掉）。
            string before = edge.Payload;
            if (ImGuiNET.ImGui.Button("新建条件"))
            {
                _conditionTypeDialogEdge = edge;
            }
            ImGuiNET.ImGui.SameLine();

            bool hasSelection = _conditionIndex >= 0 && _conditionIndex < rows.Count;
            ImGuiNET.ImGui.BeginDisabled(!hasSelection);
            if (ImGuiNET.ImGui.Button("删除选中"))
            {
                before = edge.Payload;
                rows.RemoveAt(_conditionIndex);
                _conditionIndex = Math.Min(_conditionIndex, rows.Count - 1);
                edge.Payload = GraphParamStore.Set(edge.Payload, def.Name, GraphConditionList.Serialize(rows));
                CommitEdgePayload(edge, before);
            }
            ImGuiNET.ImGui.EndDisabled();

            // —— 条件列表（点击选中；Selectable 用显式正宽度）——
            // ★ BeginChild 的返回值只决定"是否提交内容"，EndChild 必须无条件配对（详见 ##graph_canvas 处的说明）
            bool listVisible = ImGuiNET.ImGui.BeginChild($"##cond_rows_{def.Name}", new Vector2(0f, 0f),
                ImGuiNET.ImGuiChildFlags.Borders | ImGuiNET.ImGuiChildFlags.AutoResizeY);
            if (listVisible)
            {
                if (rows.Count == 0)
                {
                    ImGuiNET.ImGui.TextDisabled("（无条件：该过渡恒成立）");
                }
                else
                {
                    float rowWidth = MathF.Max(80f, ImGuiNET.ImGui.GetContentRegionAvail().X - 4f);
                    for (int i = 0; i < rows.Count; i++)
                    {
                        int opIndex = GraphConditionList.IndexOf(def.Operators, rows[i].Mode);
                        bool valueOptional = ContainsOrdinal(def.ValueOptionalModes, rows[i].Mode);
                        string text = $"{i + 1}. {GraphConditionList.Summary(rows[i], GraphConditionList.LabelAt(def.Operators, opIndex), def.EventScopes, def.BuiltinEvents, valueOptional)}";
                        if (ImGuiNET.ImGui.Selectable($"{text}##cond_row_{i}", i == _conditionIndex,
                                ImGuiNET.ImGuiSelectableFlags.None, new Vector2(rowWidth, 26f)))
                            _conditionIndex = i;
                    }
                }
            }
            ImGuiNET.ImGui.EndChild();   // ★ 无条件配对（缺陷版把它放进 if ⇒ 子区域被裁切时父窗口 End() 断言崩溃）

            if (!hasSelection) return;
            hasSelection = _conditionIndex >= 0 && _conditionIndex < rows.Count;   // 上一步可能删空
            if (!hasSelection) return;

            // —— 选中行：按条件类型给**各自的编辑面板** ——
            var row = rows[_conditionIndex];
            ImGuiNET.ImGui.Spacing();

            if (row.IsEvent)
            {
                // —— 动画事件条件：作用对象 + 事件（+ 命名事件名）——
                ImGuiNET.ImGui.TextDisabled("作用对象（哪一段动画）");
                if (def.EventScopes.Count > 0)
                {
                    string scopeBefore = edge.Payload;
                    var scopeLabels = OptionLabels(def.EventScopes);
                    int scopeIndex = Math.Max(0, GraphConditionList.IndexOf(def.EventScopes, row.EventScope));
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.Combo("##cond_scope", ref scopeIndex, scopeLabels, scopeLabels.Length))
                    {
                        row.EventScope = def.EventScopes[scopeIndex].Value;
                        WriteConditionRow(edge, def, rows, _conditionIndex, row);
                    }
                    CommitEdgePayload(edge, scopeBefore);
                }

                ImGuiNET.ImGui.TextDisabled("事件");
                if (def.BuiltinEvents.Count > 0)
                {
                    string eventBefore = edge.Payload;
                    var eventLabels = OptionLabels(def.BuiltinEvents);
                    int eventIndex = Math.Max(0, GraphConditionList.IndexOf(def.BuiltinEvents, row.Event));
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.Combo("##cond_event", ref eventIndex, eventLabels, eventLabels.Length))
                    {
                        row.Event = def.BuiltinEvents[eventIndex].Value;
                        WriteConditionRow(edge, def, rows, _conditionIndex, row);
                    }
                    CommitEdgePayload(edge, eventBefore);
                }

                if (string.Equals(row.Event, "NamedClipEvent", StringComparison.Ordinal))
                {
                    ImGuiNET.ImGui.TextDisabled("事件名（.anim 里定义）");
                    string namedBefore = edge.Payload;
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.InputTextWithHint("##cond_eventname", "如 AttackEnd", ref row.EventName, 64))
                    {
                        WriteConditionRow(edge, def, rows, _conditionIndex, row);
                    }
                    TrackEdit($"edge:{def.Name}:eventname", edge, namedBefore);
                }

                ImGuiNET.ImGui.TextDisabled("前置=源状态剪辑，当前=实际播放剪辑\n事件命中即消费，离开该状态清空");
                return;
            }

            // ★ 通用宿主（AI 状态机）：条件行只有参数条件，变量/运算符/值全由宿主钩子驱动。
            if (_host.UseGenericVariables)
            {
                DrawGenericConditionRowEditor(edge, def, rows, row);
                return;
            }

            // 已声明变量的类型表（变量下拉与值编辑器都按它走）
            var declaredTypes = DeclaredParameterTypes();

            // 2026-12-22：若条件引用了已声明变量但 ValueType 仍是旧默认 Float（历史/错误默认行），按变量声明类型归一化，
            // 让 Bool 变量走 == / != + true/false 下拉、数值变量才出现大小比较。
            if (!row.IsTrigger && !string.IsNullOrEmpty(row.Param)
                && declaredTypes.TryGetValue(row.Param, out StoneEngine.Animation.AnimationParameterType declaredParamType)
                && declaredParamType != StoneEngine.Animation.AnimationParameterType.Trigger)
            {
                string expectedType = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.ParameterValueType(declaredParamType).ToString();
                bool typeMismatch = !string.Equals(expectedType, row.ValueType, StringComparison.OrdinalIgnoreCase);
                IReadOnlyList<string> ops = StoneEngine.Editor.UI.Graph.StateMachineGraphHost.AllowedOperators(
                    Enum.TryParse(row.ValueType, true, out StoneEngine.Animation.AnimationValueType curVt) ? curVt : StoneEngine.Animation.AnimationValueType.Float);
                bool modeInvalid = !ContainsOrdinal(ops, row.Mode);
                if (typeMismatch || modeInvalid)
                {
                    row.ValueType = expectedType;
                    if (typeMismatch) row.Value = GenericConditionDefaultValue(expectedType);
                    row.Mode = "==";
                    WriteConditionRow(edge, def, rows, _conditionIndex, row);
                }
            }

            if (row.IsTrigger)
            {
                // —— 触发器条件：只有"选一个 trigger 变量" ——
                ImGuiNET.ImGui.TextDisabled("触发器变量");
                var triggerNames = DeclaredNamesOfType(declaredTypes, StoneEngine.Animation.AnimationParameterType.Trigger);
                if (triggerNames.Count == 0)
                {
                    ImGuiNET.ImGui.TextColored(WarnColor,
                        "还没有 trigger 类型的变量 —— 请在上方「变量（参数表）」里新建一个（类型选 trigger）");
                }
                else
                {
                    int sel = Math.Max(0, triggerNames.IndexOf(row.Param ?? string.Empty));
                    string triggerBefore = edge.Payload;
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.Combo("##cond_trigger", ref sel, triggerNames.ToArray(), triggerNames.Count))
                    {
                        row.Param = triggerNames[sel];
                        WriteConditionRow(edge, def, rows, _conditionIndex, row);
                    }
                    CommitEdgePayload(edge, triggerBefore);
                }

                if (!string.IsNullOrEmpty(row.Param) && !declaredTypes.ContainsKey(row.Param))
                ImGuiNET.ImGui.TextColored(WarnColor, $"!「{row.Param}」未在变量表里声明 -> 运行期不会命中");
                else if (!string.IsNullOrEmpty(row.Param)
                         && declaredTypes.TryGetValue(row.Param, out var actual)
                         && actual != StoneEngine.Animation.AnimationParameterType.Trigger)
                    ImGuiNET.ImGui.TextColored(WarnColor,
                         $"!「{row.Param}」声明为 {StateMachineGraphHost.ParameterTypeLabel(actual)}（不是 trigger）-> 运行期不会命中");

                ImGuiNET.ImGui.TextDisabled("一次性事件：与其它条件按上面「组合逻辑」配合，\n" +
                                             "全部满足（AND）时即「条件满足且触发器触发」。\n" +
                                             "触发器只在过渡真正命中时消费（守卫不满足不吞输入）。");
                return;
            }

            // —— 参数比较条件：变量（下拉，只列已声明）→ 运算符（按变量类型）→ 值（按变量类型给控件）——
            ImGuiNET.ImGui.TextDisabled("变量");
            {
                var comparableNames = DeclaredNamesOfType(declaredTypes, null, excludeTrigger: true);
                if (comparableNames.Count == 0)
                {
                    ImGuiNET.ImGui.TextColored(WarnColor,
                        "还没有可比较的变量 —— 请在上方「变量（参数表）」里新建（trigger 类型只能用于触发器条件）");
                }
                else
                {
                    // 2026-12-22：row.Param 为空时必须显示占位「请选择变量」而不是默认显示第一个变量却未写入 row（旧 bug：
                    // Combo 视觉上选中了 IsAttack1Bool，但 row.Param 仍为空 → 摘要 (未命名)==0，值控件仍是 Float 数值）。
                    var labels = new List<string>();
                    var values = new List<string>();
                    if (string.IsNullOrEmpty(row.Param)) { labels.Add("（请选择变量）"); values.Add(string.Empty); }
                    for (int ni = 0; ni < comparableNames.Count; ni++) { labels.Add(comparableNames[ni]); values.Add(comparableNames[ni]); }
                    if (!string.IsNullOrEmpty(row.Param) && !comparableNames.Contains(row.Param))
                    {
                        labels.Add(row.Param + "（未声明）"); values.Add(row.Param);
                    }
                    int sel = 0;
                    for (int ni = 0; ni < values.Count; ni++)
                        if (string.Equals(values[ni], row.Param ?? string.Empty, StringComparison.Ordinal)) { sel = ni; break; }

                    string varBefore = edge.Payload;
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    if (ImGuiNET.ImGui.Combo("##cond_var", ref sel, labels.ToArray(), labels.Count))
                    {
                        string picked = values[Math.Clamp(sel, 0, values.Count - 1)];
                        string newValueType = picked.Length > 0 && declaredTypes.TryGetValue(picked, out var dt)
                            ? StateMachineGraphHost.ParameterValueType(dt).ToString()
                            : row.ValueType;
                        bool typeChanged = !string.Equals(newValueType, row.ValueType, StringComparison.OrdinalIgnoreCase);
                        row.Param = picked;
                        // ★ 值类型跟随变量声明 ⇒ Bool 自动得到 true/false 下拉 + 仅 == / !=；数值才显示大小比较。
                        row.ValueType = newValueType;
                        if (typeChanged)
                        {
                            row.Value = GenericConditionDefaultValue(newValueType);
                            var opsNow = StateMachineGraphHost.AllowedOperators(
                                Enum.TryParse(newValueType, true, out StoneEngine.Animation.AnimationValueType nvt) ? nvt : StoneEngine.Animation.AnimationValueType.Float);
                            if (!ContainsOrdinal(opsNow, row.Mode)) row.Mode = "==";
                        }
                        WriteConditionRow(edge, def, rows, _conditionIndex, row);
                    }
                    CommitEdgePayload(edge, varBefore);
                }

                if (!string.IsNullOrEmpty(row.Param) && !declaredTypes.ContainsKey(row.Param))
                    ImGuiNET.ImGui.TextColored(WarnColor,
                $"!「{row.Param}」未在变量表里声明 -> 运行期不会命中（去上方变量面板补建）");
            }

            var valueType = ParseRowValueType(row);

            ImGuiNET.ImGui.TextDisabled("运算符");
            {
                var allowed = StateMachineGraphHost.AllowedOperators(valueType);
                int opIndex = Math.Max(0, allowed.ToList().IndexOf(row.Mode ?? "=="));
                string opBefore = edge.Payload;
                ImGuiNET.ImGui.SetNextItemWidth(-1f);
                if (ImGuiNET.ImGui.Combo("##cond_op", ref opIndex, allowed.ToArray(), allowed.Count))
                {
                    row.Mode = allowed[opIndex];
                    WriteConditionRow(edge, def, rows, _conditionIndex, row);
                }
                CommitEdgePayload(edge, opBefore);
                if (allowed.Count <= 2)
                    ImGuiNET.ImGui.TextDisabled("（该类型只支持相等性比较）");
            }

            DrawConditionValueEditor(edge, def, rows, row, valueType);
        }

        /// <summary>参数表文本 → 变量名 → 声明类型。</summary>
        private Dictionary<string, StoneEngine.Animation.AnimationParameterType> DeclaredParameterTypes()
        {
            var map = new Dictionary<string, StoneEngine.Animation.AnimationParameterType>(StringComparer.Ordinal);
            foreach (var p in StoneEngine.Animation.StateMachineAssetIO.ParseParameters(_document.DomainPayload))
                map[p.Name] = p.Type;
            return map;
        }

        /// <summary>已声明变量里指定类型的名字清单（<paramref name="type"/> 为 null 时按 <paramref name="excludeTrigger"/> 过滤）。</summary>
        private List<string> DeclaredNamesOfType(
            Dictionary<string, StoneEngine.Animation.AnimationParameterType> types,
            StoneEngine.Animation.AnimationParameterType? type, bool excludeTrigger = false)
        {
            var list = new List<string>();
            foreach (var kv in types)
            {
                if (type.HasValue)
                {
                    if (kv.Value == type.Value) list.Add(kv.Key);
                }
                else if (!excludeTrigger || kv.Value != StoneEngine.Animation.AnimationParameterType.Trigger)
                {
                    list.Add(kv.Key);
                }
            }
            return list;
        }

        /// <summary>行里写的比较值类型（无法识别回退 Float）。</summary>
        private static StoneEngine.Animation.AnimationValueType ParseRowValueType(in GraphConditionRow row)
            => Enum.TryParse(row.ValueType, ignoreCase: true, out StoneEngine.Animation.AnimationValueType t)
                ? t
                : StoneEngine.Animation.AnimationValueType.Float;

        /// <summary>
        /// <b>按变量类型的值编辑器</b>：Bool = true/false 下拉；Vector2/3/4 = N 个带 X/Y/Z/W 的浮点框；
        /// Float/Int = 数值框；String = 文本框。（用户明确要求，别再用一个万能输入框。）
        /// </summary>
        private void DrawConditionValueEditor(GraphEdge edge, GraphParamDef def, List<GraphConditionRow> rows,
            in GraphConditionRow row, StoneEngine.Animation.AnimationValueType valueType)
        {
            GraphConditionRow localRow = row;
            string stateTarget = $"Graph/edge/{def.Name}/{_conditionIndex}/value";
            Action<string> writeValue = v =>
            {
                var edited = localRow;
                edited.Value = v;
                WriteConditionRow(edge, def, rows, _conditionIndex, edited);
            };
            switch (valueType)
            {
                case StoneEngine.Animation.AnimationValueType.Bool:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.condition.value.bool", Label = "值", ValueType = typeof(string),
                        Kind = PropertyFieldKind.Choice,
                        Choices = new List<PropertyChoice>
                        {
                            new("false", "false"),
                            new("true", "true"),
                        },
                    };
                    var binding = new GraphEdgePayloadBinding<string>(
                        _app, edge, descriptor, stateTarget,
                        () => GraphConditionList.TryParseBool(localRow.Value, out bool b) && b ? "true" : "false",
                        v => writeValue(string.Equals(v, "true", StringComparison.Ordinal) ? "true" : "false"),
                        () => _dirty = true, MarkDirty, continuous: false);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = -1f,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case StoneEngine.Animation.AnimationValueType.Int:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.condition.value.int", Label = "值", ValueType = typeof(int),
                        Kind = PropertyFieldKind.Int, Min = int.MinValue, Max = int.MaxValue, Step = 1,
                    };
                    var binding = new GraphEdgePayloadBinding<int>(
                        _app, edge, descriptor, stateTarget,
                        () => int.TryParse(localRow.Value, NumberStyles.Integer, CultureInfo.InvariantCulture,
                            out int v) ? v : 0,
                        v => writeValue(v.ToString(CultureInfo.InvariantCulture)),
                        () => _dirty = true, MarkDirty, continuous: true);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = -1f,
                        NumericMode = NumericFieldMode.Input,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case StoneEngine.Animation.AnimationValueType.String:
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.condition.value.string", Label = "值", ValueType = typeof(string),
                        Kind = PropertyFieldKind.String, MaxLength = 128,
                    };
                    var binding = new GraphEdgePayloadBinding<string>(
                        _app, edge, descriptor, stateTarget,
                        () => localRow.Value ?? string.Empty,
                        v => writeValue(v),
                        () => _dirty = true, MarkDirty, continuous: true);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = -1f,
                        MaxLengthOverride = 128,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                case StoneEngine.Animation.AnimationValueType.Vector2:
                case StoneEngine.Animation.AnimationValueType.Vector3:
                case StoneEngine.Animation.AnimationValueType.Vector4:
                {
                    PropertyFieldKind kind = valueType switch
                    {
                        StoneEngine.Animation.AnimationValueType.Vector2 => PropertyFieldKind.Vector2,
                        StoneEngine.Animation.AnimationValueType.Vector3 => PropertyFieldKind.Vector3,
                        _ => PropertyFieldKind.Vector4,
                    };
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.condition.value." + kind.ToString().ToLowerInvariant(),
                        Label = "值", ValueType = typeof(string), Kind = kind,
                        CustomDrawerKey = GraphVectorField.DrawerKey,
                    };
                    var binding = new GraphEdgePayloadBinding<string>(
                        _app, edge, descriptor, stateTarget,
                        () => localRow.Value ?? string.Empty,
                        v => writeValue(v),
                        () => _dirty = true, MarkDirty, continuous: true);
                    // 旧布局：标签/分量标签/80px InputFloat 由 GraphVectorField 自己画，Host 不画外层标签与宽度。
                    _propertyFields.DrawValueOnly(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.TableRowValueOnly,
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
                default:   // Float
                {
                    var descriptor = new PropertyFieldDescriptor
                    {
                        Key = "graph.condition.value.float", Label = "值", ValueType = typeof(float),
                        Kind = PropertyFieldKind.Float, Min = float.MinValue, Max = float.MaxValue,
                    };
                    var binding = new GraphEdgePayloadBinding<float>(
                        _app, edge, descriptor, stateTarget,
                        () => float.TryParse(localRow.Value, NumberStyles.Float, CultureInfo.InvariantCulture,
                            out float f) ? f : 0f,
                        v =>
                        {
                            float safe = float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;
                            writeValue(safe.ToString("0.####", CultureInfo.InvariantCulture));
                        },
                        () => _dirty = true, MarkDirty, continuous: true);
                    _propertyFields.Draw(binding, new PropertyFieldOptions
                    {
                        RowStyle = FieldRowStyle.MutedStacked,
                        ExplicitControlWidth = -1f,
                        NumericMode = NumericFieldMode.Input,
                        FormatOverride = "%.4g",
                        ShowClearButton = false,
                        ShowRevertOverrideButton = false,
                    });
                    break;
                }
            }
        }

        /// <summary>把选中行写回载荷（行变更后调用）。</summary>
        private static void WriteConditionRow(GraphEdge edge, GraphParamDef def,
            List<GraphConditionRow> rows, int index, in GraphConditionRow row)
        {
            rows[index] = row;
            edge.Payload = GraphParamStore.Set(edge.Payload, def.Name, GraphConditionList.Serialize(rows));
        }

        /// <summary>候选清单 → 显示文本数组（空清单给一项占位，避免 0 长度 Combo）。</summary>
        private static string[] OptionLabels(IReadOnlyList<GraphEnumOption>? options)
        {
            if (options == null || options.Count == 0) return new[] { "（无候选）" };
            var labels = new string[options.Count];
            for (int i = 0; i < options.Count; i++) labels[i] = options[i].Display;
            return labels;
        }

        /// <summary>
        /// <b>参数编辑的撤销会话</b>：控件获得焦点时快照载荷，编辑结束（失焦且值有变）时入栈一条快照命令。
        /// <para>
        /// ★ 为何不能用"当帧值变了就入栈"：输入 / 拖拽类控件在<b>失焦那一帧</b>返回 false
        /// （值在前几帧就写进载荷了），若只在"当帧有变化"时才入栈，命令<b>永远不会入栈</b>
        /// ——表现为参数改了却撤销不到（本会话修复）。
        /// </para>
        /// </summary>
        private void TrackEdit(string key, GraphEdge edge, string payloadBeforeWidget)
        {
            if (ImGuiNET.ImGui.IsItemActivated())
            {
                _editSessionKey = key;
                _editBefore = payloadBeforeWidget;
            }
            if (!ImGuiNET.ImGui.IsItemDeactivatedAfterEdit()) return;
            if (_editSessionKey != key) _editBefore = payloadBeforeWidget;   // 异常路径兜底（未捕获到激活帧）
            _editSessionKey = string.Empty;
            if (edge.Payload == _editBefore) return;
            _app.Commands.Push(new SetEdgePayloadCommand(edge, _editBefore, edge.Payload));
            MarkDirty();
        }

        /// <inheritdoc cref="TrackEdit(string, GraphEdge, string)"/>
        private void TrackEdit(string key, GraphNode node, string payloadBeforeWidget)
        {
            if (ImGuiNET.ImGui.IsItemActivated())
            {
                _editSessionKey = key;
                _editBefore = payloadBeforeWidget;
            }
            if (!ImGuiNET.ImGui.IsItemDeactivatedAfterEdit()) return;
            if (_editSessionKey != key) _editBefore = payloadBeforeWidget;
            _editSessionKey = string.Empty;
            if (node.Payload == _editBefore) return;
            _app.Commands.Push(new SetNodePayloadCommand(node, _editBefore, node.Payload));
            MarkDirty();
        }

        /// <summary>把连线参数变更提交为一条快照命令（可撤销）——供"一次性变更"控件使用。</summary>
        private void CommitEdgePayload(GraphEdge edge, string payloadBefore)
        {
            if (edge.Payload == payloadBefore) return;
            _app.Commands.Push(new SetEdgePayloadCommand(edge, payloadBefore, edge.Payload));
            MarkDirty();
        }



        private void DrawNodeInspector(GraphNode node)
        {
            ImGuiNET.ImGui.TextDisabled("节点");
            ImGuiNET.ImGui.Separator();

            // 重命名（失焦或回车提交为 Undo 命令）
            if (_renameFor != node.Id)
            {
                _renameFor = node.Id;
                _renameBuffer = node.Title;
            }
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            ImGuiNET.ImGui.InputText("##rename", ref _renameBuffer, 64);
            if ((ImGuiNET.ImGui.IsItemDeactivatedAfterEdit() || ImGuiNET.ImGui.IsKeyPressed(ImGuiNET.ImGuiKey.Enter))
                && _renameBuffer != node.Title)
            {
                _app.Commands.Execute(new RenameGraphNodeCommand(_document, _host, node, _renameBuffer));
                MarkDirty();
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("重命名（回车或失焦生效，可撤销）");

            ImGuiNET.ImGui.Spacing();
            DrawParamForm(node);

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.TextDisabled($"位置 {node.X:0}, {node.Y:0}");
            if (ImGuiNET.ImGui.Button("删除该节点"))
                _app.Commands.Execute(new RemoveGraphNodeCommand(_document, _host, node));
        }

        /// <summary>按 schema 绘制参数表单（Bool/Int/Float/String/Enum；Asset 用文本输入）。</summary>
        private void DrawParamForm(GraphNode node)
        {
            var schema = _host.GetNodeParamSchema(_document, node);
            if (schema == null || schema.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("（该节点无可配置参数）");
                return;
            }

            ImGuiNET.ImGui.TextDisabled("参数");
            foreach (var def in schema)
            {
                if (def == null || string.IsNullOrEmpty(def.Name)) continue;
                string label = def.Display;
                string before = node.Payload;
                string target = "Graph/node/" + node.Id + "/" + def.Name + "/" + def.Kind;

                // 旧布局：非 Bool 的标签单独一行；Bool 的标签在 Checkbox 右侧（行内）。
                if (def.Kind != GraphParamKind.Bool)
                    ImGuiNET.ImGui.TextDisabled(label);

                switch (def.Kind)
                {
                    case GraphParamKind.Bool:
                    {
                        var descriptor = new PropertyFieldDescriptor
                        {
                            Key = "graph.param." + def.Name, Label = label,
                            ValueType = typeof(bool), Kind = PropertyFieldKind.Bool,
                        };
                        var binding = new GraphPayloadBinding<bool>(
                            _app, node, descriptor, target,
                            () => GraphParamStore.GetBool(node.Payload, def.Name, def.Default == "true"),
                            v => node.Payload = GraphParamStore.SetBool(node.Payload, def.Name, v),
                            () => _dirty = true, MarkDirty, continuous: false);
                        _propertyFields.Draw(binding, new PropertyFieldOptions
                        {
                            RowStyle = FieldRowStyle.TableRowValueOnly,
                            InlineCheckboxLabel = label,
                            ShowClearButton = false,
                            ShowRevertOverrideButton = false,
                        });
                        break;
                    }
                    case GraphParamKind.Int:
                    {
                        var descriptor = new PropertyFieldDescriptor
                        {
                            Key = "graph.param." + def.Name, Label = label,
                            ValueType = typeof(int), Kind = PropertyFieldKind.Int,
                            Min = int.MinValue, Max = int.MaxValue, Step = 1,
                        };
                        var binding = new GraphPayloadBinding<int>(
                            _app, node, descriptor, target,
                            () => GraphParamStore.GetInt(node.Payload, def.Name,
                                int.TryParse(def.Default, out int d) ? d : 0),
                            v => node.Payload = GraphParamStore.SetNumber(node.Payload, def.Name, v),
                            () => _dirty = true, MarkDirty, continuous: true);
                        _propertyFields.Draw(binding, new PropertyFieldOptions
                        {
                            RowStyle = FieldRowStyle.MutedStacked,
                            ExplicitControlWidth = -1f,
                            NumericMode = NumericFieldMode.Drag,
                            NumericStepOverride = 1,
                            ShowClearButton = false,
                            ShowRevertOverrideButton = false,
                        });
                        break;
                    }
                    case GraphParamKind.Float:
                    {
                        var descriptor = new PropertyFieldDescriptor
                        {
                            Key = "graph.param." + def.Name, Label = label,
                            ValueType = typeof(float), Kind = PropertyFieldKind.Float,
                            Min = float.MinValue, Max = float.MaxValue, Step = 0.01,
                        };
                        var binding = new GraphPayloadBinding<float>(
                            _app, node, descriptor, target,
                            () => GraphParamStore.GetFloat(node.Payload, def.Name,
                                float.TryParse(def.Default, out float d) ? d : 0f),
                            v => node.Payload = GraphParamStore.SetNumber(node.Payload, def.Name, v),
                            () => _dirty = true, MarkDirty, continuous: true);
                        _propertyFields.Draw(binding, new PropertyFieldOptions
                        {
                            RowStyle = FieldRowStyle.MutedStacked,
                            ExplicitControlWidth = -1f,
                            NumericMode = NumericFieldMode.Drag,
                            NumericStepOverride = 0.01,
                            FormatOverride = "%.3f",
                            ShowClearButton = false,
                            ShowRevertOverrideButton = false,
                        });
                        break;
                    }
                    case GraphParamKind.Asset:
                    {
                        // ★ 资产类参数（如「动画剪辑」）：候选来自宿主注入的资产清单（schema 的 EnumOptions）；
                        //   当前值不在候选中时（资产被删除/改名）仍保留一项，避免静默丢失引用。
                        var assetOptions = new List<GraphEnumOption>
                        {
                            new GraphEnumOption { Value = string.Empty, Label = "（无）" },
                        };
                        if (def.EnumOptions != null) assetOptions.AddRange(def.EnumOptions);
                        string curAsset = GraphParamStore.Get(node.Payload, def.Name, def.Default);
                        bool known = false;
                        for (int i = 0; i < assetOptions.Count; i++)
                        {
                            if (string.Equals(assetOptions[i].Value, curAsset, StringComparison.Ordinal)) { known = true; break; }
                        }
                        if (!known)
                            assetOptions.Add(new GraphEnumOption { Value = curAsset, Label = $"（当前）{curAsset}" });

                        var choices = new List<PropertyChoice>(assetOptions.Count);
                        foreach (GraphEnumOption option in assetOptions)
                            choices.Add(new PropertyChoice(option.Value, option.Display));

                        // ★ 资源引用下拉右侧的「编辑」按钮（与检查器同一判据：AssetEditorRegistry）。
                        //   只有"编辑器内可打开且能保存"的种类才有；保存后由 EditorApp.NotifyAssetChanged 自动重装。
                        var editAssetEntry = string.IsNullOrEmpty(curAsset) ? null : _app.Catalog.Find(curAsset);
                        bool canEditAsset = editAssetEntry != null && editAssetEntry.Kind == def.AssetKind
                            && Data.AssetEditorRegistry.ShouldShowEditButton(def.AssetKind);
                        var descriptor = new PropertyFieldDescriptor
                        {
                            Key = "graph.param." + def.Name, Label = label,
                            ValueType = typeof(string), Kind = PropertyFieldKind.Choice,
                            Choices = choices,
                        };
                        var binding = new GraphPayloadBinding<string>(
                            _app, node, descriptor, target,
                            () => GraphParamStore.Get(node.Payload, def.Name, def.Default),
                            v => node.Payload = GraphParamStore.Set(node.Payload, def.Name, v),
                            () => _dirty = true, MarkDirty, continuous: false);
                        // Combo 不能用全宽：全宽 + SameLine 的按钮会被挤出面板。
                        _propertyFields.Draw(binding, new PropertyFieldOptions
                        {
                            RowStyle = FieldRowStyle.TableRowValueOnly,
                            ExplicitControlWidth = canEditAsset
                                ? MathF.Max(80f, ImGuiNET.ImGui.GetContentRegionAvail().X - 48f)
                                : -1f,
                            EmptyChoiceLabel = "（无）",
                            ShowClearButton = false,
                            ShowRevertOverrideButton = false,
                        });
                        if (canEditAsset)
                        {
                            ImGuiNET.ImGui.SameLine();
                            ImGuiNET.ImGui.PushID($"asset_edit_{def.Name}");
                            if (ImGuiNET.ImGui.SmallButton("编辑"))
                            {
                                var entry = editAssetEntry;
                                if (entry == null)
                                    StoneEngine.Core.DebugLog.Warn($"[资源] 目录里找不到《{curAsset}》，无法打开编辑器");
                                else if (!Data.AssetEditorRegistry.TryOpen(def.AssetKind, entry.Uri, out string why))
                                    StoneEngine.Core.DebugLog.Warn($"[资源] 打开编辑器失败：{why}");
                            }
                            if (ImGuiNET.ImGui.IsItemHovered())
                                ImGuiNET.ImGui.SetTooltip(Data.AssetEditorRegistry.EditButtonTooltip(def.AssetKind, curAsset));
                            ImGuiNET.ImGui.PopID();
                        }
                        break;
                    }
                    case GraphParamKind.Enum:
                    {
                        var options = def.EnumOptions;
                        if (options == null || options.Count == 0) break;
                        var choices = new List<PropertyChoice>(options.Count);
                        foreach (var option in options)
                            choices.Add(new PropertyChoice(option.Value, option.Display));
                        var descriptor = new PropertyFieldDescriptor
                        {
                            Key = "graph.param." + def.Name, Label = label,
                            ValueType = typeof(string), Kind = PropertyFieldKind.Choice,
                            Choices = choices,
                        };
                        var binding = new GraphPayloadBinding<string>(
                            _app, node, descriptor, target,
                            () => GraphParamStore.Get(node.Payload, def.Name, def.Default),
                            v => node.Payload = GraphParamStore.Set(node.Payload, def.Name, v),
                            () => _dirty = true, MarkDirty, continuous: false);
                        _propertyFields.Draw(binding, new PropertyFieldOptions
                        {
                            RowStyle = FieldRowStyle.MutedStacked,
                            ExplicitControlWidth = -1f,
                            ShowClearButton = false,
                            ShowRevertOverrideButton = false,
                        });
                        break;
                    }
                    default:
                    {
                        var descriptor = new PropertyFieldDescriptor
                        {
                            Key = "graph.param." + def.Name, Label = label,
                            ValueType = typeof(string), Kind = PropertyFieldKind.String, MaxLength = 256,
                        };
                        var binding = new GraphPayloadBinding<string>(
                            _app, node, descriptor, target,
                            () => GraphParamStore.Get(node.Payload, def.Name, def.Default),
                            v => node.Payload = GraphParamStore.Set(node.Payload, def.Name, v),
                            () => _dirty = true, MarkDirty, continuous: true);
                        _propertyFields.Draw(binding, new PropertyFieldOptions
                        {
                            RowStyle = FieldRowStyle.MutedStacked,
                            ExplicitControlWidth = -1f,
                            MaxLengthOverride = 256,
                            ShowClearButton = false,
                            ShowRevertOverrideButton = false,
                        });
                        break;
                    }
                }
                if (!string.IsNullOrEmpty(def.Tooltip) && ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip(def.Tooltip);
            }
        }

        private static bool stringsEqual(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);

        /// <summary>把参数变更提交为一条"载荷快照"命令（可撤销）。</summary>
        private void CommitPayload(GraphNode node, string payloadBefore)
        {
            if (node.Payload == payloadBefore) return;
            _app.Commands.Push(new SetNodePayloadCommand(node, payloadBefore, node.Payload));
            MarkDirty();
        }

        // ==================== 右键菜单 / 待处理动作 ====================

        private void DrawContextMenu()
        {
            // ★ 面板级延迟打开（见上方右键处的说明）
            if (_pendingContextMenu)
            {
                _pendingContextMenu = false;
                ImGuiNET.ImGui.OpenPopup("##graph_ctx");
            }
            if (!ImGuiNET.ImGui.BeginPopup("##graph_ctx")) return;

            // —— 过渡菜单（右键命中连线）——
            if (_contextMenuEdge != null)
            {
                var fromNode = _document.FindNode(_contextMenuEdge.FromNode);
                var toNode = _document.FindNode(_contextMenuEdge.ToNode);
                ImGuiNET.ImGui.TextDisabled($"{fromNode?.Title ?? "?"}  ->  {toNode?.Title ?? "?"}");
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("删除该过渡"))
                    _pendingDeleteContextEdge = true;
                if (ImGuiNET.ImGui.MenuItem("清空选中"))
                    GraphInteraction.ClearSelection(_document);
                ImGuiNET.ImGui.EndPopup();
                return;
            }

            int idx = 0;
            foreach (var kind in _host.NodeKinds)
            {
                int captured = idx;
                if (ImGuiNET.ImGui.MenuItem($"新建：{kind.Label}（在鼠标位置）"))
                {
                    _pendingAddKind = captured;
                    _pendingAddAtMouse = true;   // 位置取右键按下时记录的画布坐标（菜单期间鼠标会移动）
                }
                idx++;
            }
            ImGuiNET.ImGui.Separator();
            bool hasSelection = HasSelection();
            ImGuiNET.ImGui.BeginDisabled(!hasSelection);
            if (ImGuiNET.ImGui.MenuItem("删除选中")) _pendingDeleteSelection = true;
            ImGuiNET.ImGui.EndDisabled();
            if (ImGuiNET.ImGui.MenuItem("适配视图")) _fitPending = true;
            if (ImGuiNET.ImGui.MenuItem("清空选中")) GraphInteraction.ClearSelection(_document);

            ImGuiNET.ImGui.EndPopup();
        }

        /// <summary>延迟到本帧末尾执行（避免在菜单/循环中改动集合）。</summary>
        private void HandlePendingActions()
        {
            if (_pendingAddKind >= 0)
            {
                var kinds = _host.NodeKinds;
                if (_pendingAddKind < kinds.Count)
                {
                    Vector2 pos = _pendingAddAtMouse ? _contextMenuCanvasPos : Vector2.Zero;
                    CreateNode(kinds[_pendingAddKind], pos);
                }
                _pendingAddKind = -1;
                _pendingAddAtMouse = false;
            }

            if (_pendingDeleteContextEdge)
            {
                _pendingDeleteContextEdge = false;
                var edge = _contextMenuEdge;
                _contextMenuEdge = null;
                if (edge != null)
                {
                    _app.Commands.Execute(new RemoveGraphEdgeCommand(_document, _host, edge));
                    if (ReferenceEquals(_selectedEdge, edge)) _selectedEdge = null;
                    if (ReferenceEquals(_conditionEdge, edge))
                    {
                        _conditionEdge = null;
                        _conditionIndex = -1;
                    }
                    MarkDirty();
                    SetStatus("已删除过渡");
                }
            }

            if (_pendingDeleteSelection)
            {
                _pendingDeleteSelection = false;
                var victims = new List<GraphNode>();
                foreach (var n in _document.Nodes) if (n.IsSelected) victims.Add(n);
                foreach (var n in victims)
                    _app.Commands.Execute(new RemoveGraphNodeCommand(_document, _host, n));
                if (victims.Count > 0)
                {
                    _selectedNode = null;
                    SetStatus($"已删除 {victims.Count} 个节点");
                }
            }
        }

        private void CreateNode(GraphNodeKind kind, Vector2 canvasPos)
        {
            var size = _host.DefaultNodeSize;
            var node = new GraphNode
            {
                Id = Guid.NewGuid().ToString("N"),
                Kind = kind.Id,
                Title = _host.SuggestNodeTitle(_document, kind),
                X = canvasPos.X - size.Width * 0.5f,
                Y = canvasPos.Y - size.Height * 0.5f,
                Width = size.Width > 0f ? size.Width : 168f,
                Height = size.Height > 0f ? size.Height : 74f,
            };
            _app.Commands.Execute(new AddGraphNodeCommand(_document, _host, node));
            GraphInteraction.ClearSelection(_document);
            node.IsSelected = true;
            _selectedNode = node;
            MarkDirty();
        }

        // ==================== 视图回调 / 状态 ====================

        private void OnEdgeCreatedIntent(GraphEdge edge)
        {
            _app.Commands.Execute(new AddGraphEdgeCommand(_document, _host, edge));
            MarkDirty();
            SetStatus("已建立连线");
        }

        private bool HasSelection()
        {
            foreach (var n in _document.Nodes) if (n.IsSelected) return true;
            foreach (var e in _document.Edges) if (e.IsSelected) return true;
            return false;
        }

        /// <summary>标记为有未保存改动（重开图窗口恢复草稿 / 宿主需要标脏时用）。</summary>
        public void MarkDirty() => _dirty = true;

        private void SetStatus(string message)
        {
            _status = message;
            _statusUntil = ImGuiNET.ImGui.GetTime() + 4.0;
        }

        private void DrawStatusBar()
        {
            if (_interaction.TakeStatusMessage() is { Length: > 0 } reject)
                SetStatus(reject);

            if (!string.IsNullOrEmpty(_status) && ImGuiNET.ImGui.GetTime() < _statusUntil)
            {
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.TextDisabled(_status);
            }
        }
    }

    /// <summary><b>连线载荷快照命令</b>（过渡参数编辑用；进栈前值已应用 ⇒ 用 <c>Push</c>）。</summary>
    public sealed class SetEdgePayloadCommand : IEditorCommand
    {
        private readonly GraphEdge _edge;
        private readonly string _before;
        private readonly string _after;

        public string Name => "修改过渡参数";

        public SetEdgePayloadCommand(GraphEdge edge, string before, string after)
        {
            _edge = edge;
            _before = before;
            _after = after;
        }

        public void Do() => _edge.Payload = _after;

        public void Undo() => _edge.Payload = _before;
    }



    /// <summary><b>域载荷（参数表）快照命令</b>（变量面板用；进栈前值已应用 ⇒ 用 <c>Push</c>）。</summary>
    public sealed class SetDomainPayloadCommand : IEditorCommand
    {
        private readonly GraphDocument _document;
        private readonly string _before;
        private readonly string _after;
        private readonly string _name;

        public string Name => string.IsNullOrEmpty(_name) ? "修改变量表" : _name;

        /// <param name="document">图文档。</param>
        /// <param name="before">改动前的参数表文本。</param>
        /// <param name="after">改动后的参数表文本。</param>
        /// <param name="name">命令显示名（如"新建变量"）。</param>
        public SetDomainPayloadCommand(GraphDocument document, string before, string after, string name)
        {
            _document = document;
            _before = before;
            _after = after;
            _name = name ?? string.Empty;
        }

        public void Do() => _document.DomainPayload = _after;

        public void Undo() => _document.DomainPayload = _before;
    }

    /// <summary><b>节点载荷快照命令</b>（参数编辑用；进栈前值已应用 ⇒ 用 <c>Push</c>）。</summary>
    public sealed class SetNodePayloadCommand : IEditorCommand
    {
        private readonly GraphNode _node;
        private readonly string _before;
        private readonly string _after;

        public string Name => "修改节点参数";

        public SetNodePayloadCommand(GraphNode node, string before, string after)
        {
            _node = node;
            _before = before;
            _after = after;
        }

        public void Do() => _node.Payload = _after;

        public void Undo() => _node.Payload = _before;
    }
}
