using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using ImGuiNET;
using StoneEngine.Editor.AI;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Gui;
using StoneEngine.GUI;

using StoneEngine.Editor.UI.Graph;

namespace StoneEngine.Editor.UI
{
    /// <summary>视图面板开关（菜单「视图」控制）。</summary>
    public sealed class UiFlags
    {
        public bool ShowHierarchy = true;
        public bool ShowInspector = true;
        public bool ShowContentView;
        public bool ShowWelcome = true;
        /// <summary>控制台面板（Debug 日志），默认底部显示。</summary>
        public bool ShowConsole = true;
        /// <summary>图层管理面板（项目菜单 → 图层管理 打开），默认关闭。</summary>
        public bool ShowLayerManager;
        /// <summary>自定义枚举面板（项目菜单 → 自定义枚举 打开），默认关闭。</summary>
        public bool ShowEnumOptions;
        /// <summary>项目文件面板（全工程目录浏览），默认关闭。</summary>
        public bool ShowProjectBrowser;
        /// <summary>场景面板（组合场景管理：增删/排序/启用/清屏色），默认开启。</summary>
        public bool ShowScenePanel = true;
        /// <summary>存档测试面板（槽位浏览 / 存档 / 读档），默认关闭（存档与读档需先进入 F6 视口预览）。</summary>
        public bool ShowSavePanel;

        /// <summary>工程运行设置（入口场景 / 独立运行窗口参数），默认关闭。</summary>
        public bool ShowProjectSettings;

        /// <summary>引擎级组件设置（物理/音频/场景/粒子/输入/脚本），默认关闭。</summary>
        public bool ShowEngineSettings;

        /// <summary>主题编辑器（.uith / UIThemeData 全字段 + 实时预览），默认关闭。</summary>
        public bool ShowThemeEditor;

        /// <summary>后处理链面板（内置效果 + .ppef），默认关闭。</summary>
        public bool ShowPostProcessing;

        /// <summary>性能面板（最小 Profiler：帧耗时/固定步/GC/渲染诊断），默认关闭；打开才挂采样器。</summary>
        public bool ShowProfiler;

        /// <summary>AI 工作台（导航网格 / 追击预览 / 状态机，浮窗），默认关闭。</summary>
        public bool ShowAIWorkbench;

        /// <summary>视口 AI 调试叠加（选中节点上的追击 / 感知 / 状态机可视化），默认关闭。</summary>
        public bool ShowAIDebug;

        /// <summary>视口骨骼调试叠加（P4 SkeletalDebugDraw；默认关闭）：骨骼层级 / 关节 / 骨骼轴 / 网格线框 / IK 目标 / Path 控制点 / 包围盒。</summary>
        public bool ShowSkeletonDebug;
        /// <summary>骨骼调试叠加范围：true = 场景内全部已绑定骨架；false = 仅当前选中节点上的 SkeletonRenderer（默认）。</summary>
        public bool ShowSkeletonDebugAll;
        /// <summary>骨骼调试叠加图层位掩码（SkeletalDebugLayer；默认 All；随工程保存）。</summary>
        public StoneEngine.Skeletal.SkeletalDebugLayer SkeletonDebugLayers = StoneEngine.Skeletal.SkeletalDebugLayer.All;

        /// <summary>视口背景网格（世界参考网格）开关，默认开。瓦片编辑模式下会自动隐藏（避免与瓦片网格视觉打架）。</summary>
        public bool ShowGrid = true;
        /// <summary>
        /// 选择穿透：点击处命中多个节点时，在鼠标旁列出全部候选节点供选择。
        /// 默认关；开启且仅命中一个节点时仍直接选中。
        /// </summary>
        public bool SelectionPenetrate;
        /// <summary>
        /// 节点选择（含选择穿透列表）的排序方向：按「图层绘制顺序 → 对象 Order」排序，与层级面板顺序无关。
        /// 默认倒序（高层 / 高 Order 优先，与画面最上层一致）。
        /// </summary>
        public StoneEngine.Editor.SceneViewport.SelectionOrderDirection SelectionOrder =
            StoneEngine.Editor.SceneViewport.SelectionOrderDirection.Descending;
        /// <summary>视口背景网格颜色（RGB，忽略 A：网格线自带淡透明度）。</summary>
        public uint GridColorRgb = 0xFFFFFF;
        /// <summary>瓦片编辑网格（贴合瓦片格子的网格）开关，默认开；与背景网格相互独立。</summary>
        public bool ShowTileGrid = true;

        /// <summary>物理调试叠加（所有 RigidBody2D 碰撞体镜像），默认关闭。</summary>
        public bool ShowPhysicsDebug;

        /// <summary>触发器范围叠加（所有 Trigger 的形状），默认关闭。</summary>
        public bool ShowTriggerOverlay;

        /// <summary>光照范围叠加（点光/聚光），默认关闭。</summary>
        public bool ShowLightOverlay;

        /// <summary>粒子发射器边界叠加，默认关闭。</summary>
        public bool ShowParticleBounds;

        /// <summary>非编辑相机的视锥叠加，默认关闭。</summary>
        public bool ShowCameraFrustum;

        /// <summary>视口预览（F6）运行时是否使用编辑器自由相机作为主相机（默认关闭 = 场景主相机）。</summary>
        public bool PlayUseEditorCamera;

        /// <summary>视口内 UI 布局诊断 HUD（显示表面/设计/呈现变换/指针/根等真实数字）。</summary>
        public bool ShowGuiDebugHud;

        /// <summary>音频监听器位置/朝向叠加，默认关闭。</summary>
        public bool ShowAudioListener;

        /// <summary>GUI 控件编辑：拖动/缩放吸附网格，默认开。</summary>
        public bool GuiSnapEnabled = true;

        /// <summary>GUI 网格吸附步长（设计像素）。</summary>
        public int GuiSnapStep = 8;

        /// <summary>GUI 控件编辑模式显示设计框（designWidth×designHeight），默认开。</summary>
        public bool GuiShowDesignFrame = true;

        /// <summary>
        /// 未选中控件也显示工作区轮廓，默认关：关闭时视口只画选中（与悬停）控件的工作区轮廓，
        /// 避免满屏框线压住界面预览。打开后回到「所有控件都描边」的旧行为（排查布局重叠时有用）。
        /// </summary>
        public bool GuiShowControlOutlines;

        /// <summary>
        /// 未选中/未编辑 GUIDesktop 时隐藏界面（默认开）：避免全屏 UI 挡住场景编辑与调试。
        /// 关掉后界面常显（F6 预览始终显示，不受此开关影响）。
        /// </summary>
        public bool GuiHideWhenNotSelected = true;

        /// <summary>进入 GUI 编辑（选中 GUIDesktop）时自动关闭视口背景网格（默认开）。</summary>
        public bool GuiHideGridOnGui = true;

        /// <summary>GUI 编辑模式的控件列表（Toolbox）窗口，默认开。</summary>
        public bool ShowGuiToolbox = true;

        /// <summary>
        /// 画布叠加层（<see cref="CanvasEdit.CanvasOverlay"/>，默认开）：给 <c>CanvasNode</c> 画
        /// 资产边界/设计尺寸/原点十字 —— 否则新增的画布节点在视口里完全不可见。
        /// </summary>
        public bool ShowCanvasOverlay = true;

        /// <summary>
        /// 选中画布时逐个图元描边（默认关）：长清单会满屏框线，按需打开排查布局。
        /// </summary>
        public bool ShowCanvasShapeOutlines;

        /// <summary>画布内容编辑：平移/手柄拖拽吸附到其他图元与画布边（默认开）。</summary>
        public bool CanvasSnapEnabled = true;

        /// <summary>拖动时是否画出其它图元的吸附锚点（默认开：看得见才用得上）。</summary>
        public bool ShowCanvasSnapAnchors = true;

        /// <summary>画布网格吸附步长（0 = 不启用网格，只做对象对齐）。</summary>
        public float CanvasGridStep;

        /// <summary>画布吸附阈值（屏幕像素；拖拽时按缩放换算到局部分析）。</summary>
        public float CanvasSnapThresholdPx = 8f;

    }

    /// <summary>
    /// 编辑器主界面：ImGui 菜单栏 + 停靠空间 + 各面板（层级/检查器/内容）+ 快捷键 + 状态栏。
    /// 全部动作委托给 <see cref="EditorApp"/>（文档/命令栈/播放/工程）。
    /// </summary>
    public sealed class EditorUi
    {
        private readonly EditorApp _app;
        private readonly HomePanel _home;
        private readonly HierarchyPanel _hierarchy;
        private readonly InspectorPanel _inspector;
        private readonly PostProcessingPanel _postProcessingPanel;
        private readonly ContentPanel _content;
        private EditorIconRegistry? _fileIcons;
        /// <summary>纹理大图查看器实例集（每文件一个，可同时打开多个；关闭即从列表移除）。</summary>
        private readonly List<TextureViewerPanel> _texViewers = new();
        /// <summary>只读骨骼预览实例集（每骨骼资产一个；P4）。</summary>
        private readonly List<SkeletonViewerPanel> _skeletonViewers = new();

        /// <summary>图集分割面板实例集（每文件一个）。</summary>
        private readonly List<AtlasSplitPanel> _splitPanels = new();
        /// <summary>动画编辑面板实例集（每文件一个）。</summary>
        private readonly List<AnimEditorPanel> _animEditors = new();
        /// <summary>所有 .gui/.comc 共用的唯一控件树窗口（会话切换，窗口 ID 固定）。</summary>
        private GuiEditorPanel? _guiTree;
        /// <summary>独立组合控件编辑面板实例集（每 .comc 一个，只负责预览/工具栏）。</summary>
        private readonly List<CompositeControlEditorPanel> _compositeEditors = new();
        private CompositeControlEditorPanel? _activeCompositeEditor;
        /// <summary>「创建组合控件」命名对话框状态。</summary>
        private string _newCompositeName = "";
        private string _newCompositeError = "";
        private bool _newCompositePopupRequested;
        /// <summary>控件列表（Toolbox）：拖拽控件到视口添加。</summary>
        private readonly GuiToolboxPanel _guiToolbox;
        /// <summary>通用节点图编辑器实例集（M1；每个文档一个面板）。</summary>
        private readonly List<GraphEditorPanel> _graphEditors = new();
        /// <summary>自检冒烟：节点图面板剩余绘制帧数（&gt;0 时逐帧绘制，归零后自动关闭）。</summary>
        private int _smokeGraphFramesLeft;
        /// <summary>状态机冒烟的阶段号与"本阶段剩余 UI 帧数"（阶段推进按 UI 绘制次数走）。</summary>
        private int _smokeGraphPhase;
        private int _smokeGraphPhaseFrames;
        private GraphEdge? _smokeGraphEdge;
        private GraphNode? _smokeGraphNode;
        /// <summary>资产选择对话框（「创建图集 / 创建动画」的源资产选择；名义 modal）。</summary>
        private readonly AssetPickerDialog _picker = new();
        /// <summary>多步「新建项目」向导（排他独立窗口；Home 按钮 / 文件菜单 / Ctrl+Shift+N 入口）。</summary>
        private readonly NewProjectWizardDialog _newProjectWizard = new();
        /// <summary>已有工程「引擎功能模块」设置窗口（排他独立窗口；菜单 项目 → 引擎功能模块… 入口）。</summary>
        private readonly ProjectModulesDialog _projectModules = new();
        // ---------- 默认停靠布局（真实 DockBuilder；仅无用户布局的工程构建一次） ----------
        private int _dockLayoutSeenSerial = -1;
        private bool _defaultDockLayoutPending;
        private int _defaultDockLayoutAppliedCount;
        private uint _defaultDockLeftNodeId;
        private uint _defaultDockCenterNodeId;
        private uint _defaultDockRightNodeId;
        private uint _defaultDockBottomNodeId;
        private bool _defaultDockContentDockRequested;
        private bool _defaultDockWelcomeDockRequested;
        private bool _defaultDockProjectDockRequested;
        private string _defaultDockLayoutSummary = "";
        private int _dockDebugDrawCount;
        /// <summary>自检冒烟：待打开的动画编辑面板 uri（在真实帧内打开并绘制若干帧后自动关闭）。</summary>
        private string? _smokeAnimUri;
        private int _smokeCloseFramesLeft;
        private int _smokeTotalFrames;
        /// <summary>自检冒烟：「生成碰撞体」对话框剩余绘制帧数（&gt;0 时逐帧绘制，归零后自动关闭）。</summary>
        private int _smokeColliderFramesLeft;
        private int _smokeTilemapColliderFramesLeft;
        private int _smokeNodeDialogFramesLeft;
        private readonly ProjectExplorerPanel _projectFiles;
        private readonly ConsolePanel _console;
        private readonly LayerManagerPanel _layerManager;
        private readonly EnumOptionsPanel _enumOptions;
        private readonly ScenePanel _scenePanel;
        private readonly SavePanel _savePanel;
        private readonly ProjectSettingsPanel _projectSettings;
        private readonly EngineSettingsPanel _engineSettings;
        private readonly ThemeEditorPanel _themeEditor;
        private readonly ProfilerPanel _profilerPanel;

        /// <summary>主题编辑器面板（自检/外部打开用）。</summary>
        internal ThemeEditorPanel ThemeEditor => _themeEditor;

        /// <summary>内容区右键 .uith：打开主题编辑器并载入该文件。</summary>
        private void OpenThemeEditorFromUri(string path)
        {
            _flags.ShowThemeEditor = true;
            _themeEditor.OpenPath(path);
        }
        private readonly ViewportPanel _viewportPanel;
        private readonly ParticleEditorPanel _particleEditor;
        /// <summary>AI 工作台（三页签浮窗；菜单 / 资源打开 / --panel=ai 打开）。</summary>
        private readonly AIWorkbenchPanel _aiWorkbench;
        /// <summary>TrackPlayer 轨道编辑器（真实节点批次预览 + 属性曲线）。</summary>
        private readonly TrackEditorPanel _trackEditor;
        /// <summary>自检冒烟：粒子编辑器剩余绘制帧数（&gt;0 时逐帧绘制，归零后自动关闭）。</summary>
        private int _smokeParticleFramesLeft;
        /// <summary>自检冒烟：轨道编辑器剩余绘制帧数。</summary>
        private int _smokeTrackEditorFramesLeft;
        private int _smokePostProcessFramesLeft;
        /// <summary>自检冒烟：AI 工作台剩余绘制 UI 帧数 / 总帧数 / 实际绘制帧数。</summary>
        private int _smokeAIWorkbenchFramesLeft;
        private int _smokeAIWorkbenchTotalFrames;
        private int _smokeAIWorkbenchDrawnFrames;
        /// <summary>自检冒烟：组合控件编辑器剩余绘制帧数。</summary>
        private int _smokeCompositeEditorFramesLeft;
        private CompositeControlEditorPanel? _smokeCompositeEditorPanel;

        /// <summary>自检冒烟：组合控件编辑器失败原因（由 Ticking 在 UI 帧后统一抛出，避免被 ImGui 面板异常处理吞掉）。</summary>
        public string? SelfCheckCompositeError { get; private set; }
        private readonly UiFlags _flags;
        /// <summary>「新建脚本」模态框的类名输入缓冲。</summary>
        private string _newScriptName = "";

        /// <summary>「新建脚本」模态框的脚本类型（0 = 行为脚本 / 1 = 全局脚本）。</summary>
        private int _newScriptKindIndex;

        /// <summary>下拉标签（与 <c>EditorApp.ScriptCreationKind</c> 的枚举值顺序一致）。</summary>
        private static readonly string[] NewScriptKindLabels =
        {
            "行为脚本（需挂到节点）",
            "全局脚本（无需节点，可订阅事件）",
        };
        /// <summary>菜单点击后延迟一帧在根作用域打开「新建脚本」弹窗（防止随菜单关闭被清掉）。</summary>
        private bool _newScriptPopupRequested;
        private bool _spineImportVersionPopupRequested;
        private int _spineImportVersionIndex = 2;

        // ---------- 脚本模板弹窗（行为/全局分别维护自定义模板；随工程保存） ----------
        private bool _scriptTemplatePopupRequested;
        private bool _scriptTemplateDialogOpen;
        private int _scriptTemplateKindIndex; // 0 = 行为脚本 / 1 = 全局脚本
        private string _scriptTemplateBehaviourBuffer = "";
        private string _scriptTemplateGlobalBuffer = "";
        private string _scriptTemplateStatus = "";
        private bool _scriptTemplateStatusIsError;
        private bool _newScriptReopenAfterTemplate;
        private bool _newScriptDialogOpen;
        private bool _closeNewScriptRequested;
        private bool _closeScriptTemplateRequested;
        private bool _scriptTemplateReopenAfterClose;

        /// <summary>「脚本模板」弹窗当前是否打开（自检/取证用）。</summary>
        public bool ScriptTemplateDialogOpen => _scriptTemplateDialogOpen && !_closeScriptTemplateRequested;
        /// <summary>「脚本模板」弹窗当前编辑的类型：0=行为脚本，1=全局脚本。</summary>
        public int ScriptTemplateDialogKindIndex => _scriptTemplateKindIndex;
        /// <summary>「新建脚本」弹窗当前是否打开（自检/取证用）。</summary>
        public bool NewScriptDialogOpen => _newScriptDialogOpen && !_closeNewScriptRequested;
        /// <summary>「新建脚本」弹窗累计真实开始绘制帧数（BeginPopupModal 返回 true 的帧数；自检/取证用）。</summary>
        public int NewScriptDialogDrawnFrames { get; private set; }
        /// <summary>「脚本模板」弹窗累计真实开始绘制帧数（自检/取证用）。</summary>
        public int ScriptTemplateDialogDrawnFrames { get; private set; }

        // ---------- 新建项目向导 / 已有工程模块设置（自检访问器与入口） ----------
        /// <summary>新建项目向导窗口是否打开。</summary>
        public bool NewProjectWizardOpen => _newProjectWizard.IsOpen;
        /// <summary>新建项目向导当前步骤（0=Info，1=Modules，2=Confirm）。</summary>
        public int NewProjectWizardStep => (int)_newProjectWizard.Draft.Step;
        /// <summary>新建项目向导累计真实绘制帧数（Begin 返回 true 的帧数）。</summary>
        public int NewProjectWizardDrawnFrames => _newProjectWizard.DrawnFrames;
        /// <summary>新建项目向导本帧实际绘制的步骤索引（帧内点 Next 后 Step 已变，但本帧画的仍是旧步）。</summary>
        public int NewProjectWizardLastDrawnStep => _newProjectWizard.LastDrawnStepIndex;
        /// <summary>新建项目向导各步骤的真实绘制帧数（Info/Modules/Confirm）。</summary>
        public IReadOnlyList<int> NewProjectWizardDrawnFramesByStep => _newProjectWizard.DrawnFramesByStep;
        /// <summary>新建项目向导「下一步」当前是否可用（纯校验）。</summary>
        public bool NewProjectWizardNextEnabled => _newProjectWizard.CanGoNext;
        /// <summary>新建项目向导「创建项目」当前是否可用（纯校验；不含运行态）。</summary>
        public bool NewProjectWizardCreateEnabled => _newProjectWizard.CanCreate;
        /// <summary>新建项目向导当前名称输入。</summary>
        public string NewProjectWizardName => _newProjectWizard.Draft.Name;
        /// <summary>新建项目向导当前根目录输入。</summary>
        public string NewProjectWizardRootPath => _newProjectWizard.Draft.RootPath;
        /// <summary>新建项目向导当前启用的模块 ID（catalog 顺序）。</summary>
        public IReadOnlyList<string> NewProjectWizardEnabledModules => _newProjectWizard.Draft.Modules.EnabledModules;
        /// <summary>新建项目向导实例（自检可读写草稿/调用 OpenForSelfCheck、SelfCheckNext/Back/Close）。</summary>
        public NewProjectWizardDialog WizardDialog => _newProjectWizard;

        /// <summary>已有工程「引擎功能模块」设置窗口是否打开。</summary>
        public bool ProjectModulesDialogOpen => _projectModules.IsOpen;
        /// <summary>已有工程模块设置窗口累计真实绘制帧数。</summary>
        public int ProjectModulesDialogDrawnFrames => _projectModules.DrawnFrames;
        /// <summary>已有工程模块设置窗口草稿相对打开时是否有修改。</summary>
        public bool ProjectModulesDialogDirty => _projectModules.IsDirty;
        /// <summary>已有工程模块设置窗口实例（自检可调用 OpenForSelfCheck/SelfCheckSave/Selection）。</summary>
        public ProjectModulesDialog ModulesDialog => _projectModules;

        /// <summary>请求打开新建项目向导（重置草稿；不写盘、不关闭旧标签、不做未保存确认）。</summary>
        public void RequestNewProjectWizard()
        {
            if (_app.IsPlaying || _app.IsPlayBuilding)
            {
                _app.ShowToast("请先结束运行/视口预览，再新建工程。", 4f);
                return;
            }
            _projectModules.Close();
            _newProjectWizard.Open();
        }

        /// <summary>请求打开已有工程的「引擎功能模块」设置窗口（仅已打开工程且非运行期）。</summary>
        public void RequestProjectModulesDialog()
        {
            if (_app.Project == null)
            {
                _app.ShowToast("请先打开工程。", 3f);
                return;
            }
            if (_app.IsPlaying || _app.IsPlayBuilding)
            {
                _app.ShowToast("请先结束运行/视口预览，再修改引擎功能模块配置。", 4f);
                return;
            }
            _newProjectWizard.Close();
            _projectModules.Open(_app);
        }

        /// <summary>自检用：打开新建项目向导并可选预填草稿（等价于请求向导；不写盘）。</summary>
        public void OpenNewProjectWizardForSelfCheck(string? name = null, string? rootPath = null,
            IEnumerable<string>? enabledModules = null)
        {
            _projectModules.Close();
            _newProjectWizard.OpenForSelfCheck(name, rootPath, enabledModules);
        }

        /// <summary>自检用：直接关闭新建项目向导（下一帧起不再绘制；属性立即反映）。</summary>
        public void CloseNewProjectWizardForSelfCheck() => _newProjectWizard.SelfCheckClose();

        /// <summary>自检用：按向导当前草稿走真实创建管线（成功关闭并返回 Created；取消/失败保留向导）。</summary>
        public ProjectCreateOutcome SelfCheckCreateNewProjectWizard(out string error)
            => _newProjectWizard.SelfCheckCreate(_app, out error);

        /// <summary>自检用：打开已有工程模块设置窗口并可选覆盖模块草稿（不写盘；保存请走 ModulesDialog.SelfCheckSave）。</summary>
        public void OpenProjectModulesDialogForSelfCheck(IEnumerable<string>? enabledModules = null)
        {
            _newProjectWizard.Close();
            _projectModules.OpenForSelfCheck(_app, enabledModules);
        }

        /// <summary>自检用：关闭已有工程模块设置窗口（不保存）。</summary>
        public void CloseProjectModulesDialogForSelfCheck() => _projectModules.Close();

        // ---------- 默认停靠布局（自检/诊断访问器） ----------
        /// <summary>默认停靠布局已应用次数（同一布局加载序号最多一次；切换无布局工程时可再次应用）。</summary>
        public int DefaultDockLayoutAppliedCount => _defaultDockLayoutAppliedCount;
        /// <summary>当前是否等待建立默认停靠布局（本次 DrawDockSpace 会消费）。</summary>
        public bool DefaultDockLayoutPending => _defaultDockLayoutPending;
        /// <summary>最近一次默认停靠布局的节点 ID 摘要（未应用/已切到用户布局时为空）。</summary>
        public string DefaultDockLayoutSummary => _defaultDockLayoutSummary;
        /// <summary>默认布局节点 ID（自检可核对；0 = 当前未使用默认布局）。</summary>
        public uint DefaultDockLeftNodeId => _defaultDockLeftNodeId;
        public uint DefaultDockCenterNodeId => _defaultDockCenterNodeId;
        public uint DefaultDockRightNodeId => _defaultDockRightNodeId;
        public uint DefaultDockBottomNodeId => _defaultDockBottomNodeId;

        /// <summary>底部状态栏高度（像素）。dockspace 会让出此高度避免面板被状态栏遮挡。</summary>
        private const float StatusBarHeight = 24f;

        public UiFlags Flags => _flags;

        /// <summary>打开（或激活）指定纹理文件的大图查看器：同文件复用既有面板，新文件开新面板。</summary>
        public void OpenTextureViewer(string uri)
        {
            var existing = _texViewers.FirstOrDefault(v => v.Uri == uri);
            if (existing != null) { existing.Activate(); return; }
            var viewer = new TextureViewerPanel(_app);
            viewer.Open(uri);
            _texViewers.Add(viewer);
        }

        /// <summary>打开纹理查看器并<b>强制重读磁盘</b>（画布烘焙预览：文件名不变但像素变了）。</summary>
        public void OpenTextureViewerFresh(string uri)
        {
            var existing = _texViewers.FirstOrDefault(v => v.Uri == uri);
            if (existing != null)
            {
                existing.Activate();
                existing.Reload();
                return;
            }
            var viewer = new TextureViewerPanel(_app);
            viewer.Open(uri);
            _texViewers.Add(viewer);
        }

        /// <summary>该文件是否有已打开的纹理查看器（自检用：验证"点了预览真的有窗口"）。</summary>
        public bool HasOpenTextureViewer(string uri)
            => _texViewers.Any(v => v.IsOpen && string.Equals(v.Uri, uri, StringComparison.Ordinal));

        /// <summary>打开（或激活）指定骨骼资产（.skel/.skelb）的只读预览面板（同文件复用既有面板）。</summary>
        public void OpenSkeletonViewer(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return;
            var existing = _skeletonViewers.FirstOrDefault(v => v.Uri == uri);
            if (existing != null) { existing.Activate(); return; }
            var panel = new SkeletonViewerPanel(_app);
            panel.Open(uri);
            _skeletonViewers.Add(panel);
        }

        /// <summary>该文件是否有已打开的只读骨骼预览（自检/测试用）。</summary>
        public bool HasOpenSkeletonViewer(string uri)
            => _skeletonViewers.Any(v => v.IsOpen && string.Equals(v.Uri, uri, StringComparison.Ordinal));

        /// <summary>
        /// 状态机图编辑器的剪辑候选：先列工程内 .anim，再追加全部骨骼资产（.skel/.skelb）的动画名（去重，保序）。
        /// 不是所有候选都是 .anim 资产：骨骼动画名由 SkeletonRenderer 宿主解析；GraphEditorPanel 的编辑按钮只在目录里确有同类 .anim 时显示。
        /// </summary>
        private IReadOnlyList<string> CollectStateMachineClipNames()
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var a in _app.Catalog.Animations)
                if (seen.Add(a.Name)) names.Add(a.Name);
            foreach (var skel in _app.Catalog.Skeletons)
            {
                try
                {
                    SkeletonViewerLoadResult r = SkeletonViewerLoader.LoadFromFile(skel.Uri);
                    if (r.Ok && r.Data != null)
                    {
                        foreach (var anim in r.Data.AnimationList)
                            if (seen.Add(anim.Name)) names.Add(anim.Name);
                    }
                    else StoneEngine.Core.DebugLog.Warn($"[状态机] 读取骨骼动画清单失败（{skel.Name}）：{r.Error}");
                }
                catch (Exception ex)
                {
                    StoneEngine.Core.DebugLog.Warn($"[状态机] 读取骨骼动画清单失败（{skel.Name}）：{ex.Message}");
                }
            }
            return names;
        }

        /// <summary>「资产 → 新建 → 骨骼状态机…」入口：先选一份骨骼资产，再自动生成标准 .asm 并打开既有图编辑器。</summary>
        public void RequestNewSkeletalStateMachineAsset()
        {
            if (_app.Project == null) { _app.ShowToast("请先打开工程，再新建骨骼状态机。", 3f); return; }
            _picker.Open("新建骨骼状态机 - 选择骨骼资产", _app.Catalog.Skeletons,
                pick => CreateSkeletalStateMachineFromSkeleton(pick.Uri), "创建状态机…",
                "（Content 内没有 .skel/.skelb——先导入骨骼资产）");
        }

        /// <summary>
        /// 从骨骼资产的动画列表生成一份初始状态机：每个动画一个状态（Name=ClipName），初始状态=首个动画；
        /// 写 Content/AnimationStateMachines/&lt;骨骼名&gt;_fsm.asm（重名自动 _2…），刷新目录并打开图编辑器。
        /// 过渡/参数留给用户在图编辑器里配置；运行时由通用 AnimationStateMachineComponent 驱动。
        /// </summary>
        public bool CreateSkeletalStateMachineFromSkeleton(string skeletonUri)
        {
            if (_app.Project == null || string.IsNullOrEmpty(skeletonUri)) return false;
            SkeletonViewerLoadResult load = SkeletonViewerLoader.LoadFromFile(skeletonUri);
            if (!load.Ok || load.Data == null) { _app.ShowToast("无法读取骨骼动画清单：" + (load.Error ?? "未知错误"), 4f); return false; }
            var animNames = new List<string>();
            foreach (var a in load.Data.AnimationList) animNames.Add(a.Name);
            if (animNames.Count == 0) { _app.ShowToast("该骨骼资产没有动画，无法生成状态机。", 4f); return false; }

            string contentDir = _app.Project.ContentDir;
            string dir = System.IO.Path.Combine(contentDir, "AnimationStateMachines");
            System.IO.Directory.CreateDirectory(dir);
            string stem = System.IO.Path.GetFileNameWithoutExtension(skeletonUri);
            if (string.IsNullOrWhiteSpace(stem)) stem = "Skeleton";
            string baseName = stem + "_fsm";
            string path = System.IO.Path.Combine(dir, baseName + ".asm");
            int suffix = 1;
            while (System.IO.File.Exists(path))
            {
                suffix++;
                path = System.IO.Path.Combine(dir, baseName + "_" + suffix + ".asm");
            }
            string machineName = System.IO.Path.GetFileNameWithoutExtension(path);
            var layout = new StoneEngine.Animation.StateMachineLayout();
            var machine = SkeletalStateMachineScaffold.FromAnimations(machineName, animNames, layout);
            try { StoneEngine.Animation.StateMachineAssetIO.SaveToFile(path, machine, layout); }
            catch (Exception ex)
            {
                StoneEngine.Core.DebugLog.Error("[状态机] 保存骨骼状态机失败", ex);
                _app.ShowToast("保存骨骼状态机失败：" + ex.Message, 4f);
                return false;
            }
            _app.RefreshCatalog();
            OpenStateMachineEditor(path);
            StoneEngine.Core.DebugLog.Info($"[状态机] 已从骨骼 {stem} 生成骨骼状态机：{machineName}（{machine.States.Count} 状态，{animNames.Count} 动画）");
            return true;
        }

        /// <summary>「导入 Spine 数据…」交互入口：WinForms 选 Spine 导出文件（.json 或二进制 .skel）+ 可选 .atlas → 调用 SpineImportLauncher（进程）。</summary>
        /// <summary>取证/回归：从 EditorApp 在下一帧根作用域打开 Spine 版本选择 modal（不触发 WinForms 文件对话框）。</summary>
        public void RequestSpineImportVersionPopup() => _spineImportVersionPopupRequested = true;

        public void ShowSpineImportDialog()
        {
            if (_app.Project == null) { _app.ShowToast("请先打开工程，再导入 Spine 数据。", 3f); return; }
            // 不能在 ImGui 帧内直接弹 WinForms 对话框（嵌套消息循环会触发 ImGui 帧断言）；
            // 根作用域下一帧用 ImGui modal 选版本，再由按钮触发文件对话框。
            _spineImportVersionPopupRequested = true;
        }

        /// <summary>版本选中后的文件选择（保持既有 WinForms OpenFileDialog 行为；从 ImGui modal 按钮调用）。</summary>
        private void ShowSpineImportFileDialogs(string chosenVersion)
        {
            if (_app.Project == null) { _app.ShowToast("请先打开工程，再导入 Spine 数据。", 3f); return; }
            string contentDir = _app.Project.ContentDir;
            string versionLabel = chosenVersion == "4.3" ? "4.3（JSON / 二进制基础子集）" : chosenVersion;
            string jsonPath;
            using (var dlg = new OpenFileDialog
            {
                Title = "选择 Spine " + versionLabel + " 导出文件（.json / 二进制 .skel）",
                Filter = "Spine 导出 (*.json;*.skel)|*.json;*.skel|Spine JSON (*.json)|*.json|Spine 二进制骨骼 (*.skel)|*.skel|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                InitialDirectory = System.IO.Directory.Exists(contentDir) ? contentDir : string.Empty,
            })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                jsonPath = dlg.FileName;
            }

            // 图集不再无条件弹第二个对话框：同目录候选恰好 1 个 → 自动使用；0 个 → 跳过（JSON 可无图集导入）；
            // 只有 >1 个且无同名匹配时才让用户选。这样纯 .json 导入不会被无关的 atlas 对话框打扰。
            IReadOnlyList<string> atlasCandidates = SpineImportLauncher.FindAtlasCandidates(jsonPath);
            string? atlasPath = null;
            if (atlasCandidates.Count == 1)
            {
                atlasPath = atlasCandidates[0];
                StoneEngine.Core.DebugLog.Info("[SpineImport] 自动匹配同目录图集：" + System.IO.Path.GetFileName(atlasPath));
            }
            else if (atlasCandidates.Count > 1)
            {
                using (var dlgAtlas = new OpenFileDialog
                {
                    Title = "选择对应的 Spine 图集（.atlas；同目录有多个候选，请选择）",
                    Filter = "Spine atlas (*.atlas)|*.atlas|所有文件 (*.*)|*.*",
                    CheckFileExists = true,
                    InitialDirectory = System.IO.Path.GetDirectoryName(jsonPath) ?? string.Empty,
                })
                {
                    if (dlgAtlas.ShowDialog() == DialogResult.OK) atlasPath = dlgAtlas.FileName;
                }
            }

            ImportSpineJson(jsonPath, atlasPath, chosenVersion);
        }

        /// <summary>
        /// 执行一次 Spine JSON 导入（菜单对话框与无头测试共用）：输出到 Content；成功→刷新目录+toast+日志；
        /// 失败/缺工具→toast+日志（不抛、不崩）；图集页面 PNG 不自动拷贝（提示用户放同目录）。
        /// </summary>
        public SpineImportOutcome ImportSpineJson(string jsonPath, string? atlasPath = null, string? expectedVersion = null)
        {
            if (_app.Project == null)
            {
                var none = new SpineImportOutcome { Message = "未打开工程。" };
                _app.ShowToast("请先打开工程，再导入 Spine 数据。", 3f);
                return none;
            }
            string contentDir = _app.Project.ContentDir;
            (string skelPath, string? outAtlasPath) = SpineImportLauncher.ResolveOutputs(jsonPath, atlasPath, contentDir);
            // Editor 导入统一 best-effort：官方 Spine 4.x JSON/二进制常含 importer 子集之外的项（六 mix、path 位置、
            // IK 非 mix 时间轴、skin 标记、deform/attachments 等）；严格模式会整体失败。跳过项记录在报告/日志，
            // 产物仍经 SkeletonJsonReader 读回校验。CLI 默认 strict 语义不变。
            bool binaryInput = SpineImportLauncher.IsBinarySkeletonInput(jsonPath);
            SpineImportOutcome outcome = SpineImportLauncher.Run(jsonPath, skelPath, atlasPath, outAtlasPath, bestEffort: true, spineVersion: expectedVersion);
            if (outcome.Success)
            {
                try { _app.RefreshCatalog(); }
                catch (Exception ex) { StoneEngine.Core.DebugLog.Warn("[SpineImport] 刷新资产目录失败：" + ex.Message); }
                string msg = (binaryInput ? "Spine 二进制导入完成（best-effort；已生成内部缓存）：" : "Spine 导入成功：") + System.IO.Path.GetFileName(outcome.OutSkel ?? skelPath);
                if (!string.IsNullOrEmpty(outcome.OutAtlas)) msg += " + " + System.IO.Path.GetFileName(outcome.OutAtlas);
                msg += " → " + (System.IO.Path.GetDirectoryName(outcome.OutSkel ?? skelPath) ?? string.Empty);
                if (!string.IsNullOrEmpty(atlasPath))
                    msg += "（提示：图集页面 PNG 不会自动拷贝，请把页图放到输出同目录）";
                _app.ShowToast(msg, 9f);
                StoneEngine.Core.DebugLog.Info("[SpineImport] " + outcome.Message);
            }
            else
            {
                string msg = outcome.ToolMissing ? ("Spine 导入：工具缺失 — " + outcome.Message) : ("Spine 导入失败：" + outcome.Message);
                _app.ShowToast(msg, 10f);
                StoneEngine.Core.DebugLog.Warn("[SpineImport] " + outcome.Message);
                if (!string.IsNullOrWhiteSpace(outcome.StdErr)) StoneEngine.Core.DebugLog.Warn("[SpineImport][stderr] " + outcome.StdErr.Trim());
                if (!string.IsNullOrWhiteSpace(outcome.StdOut)) StoneEngine.Core.DebugLog.Warn("[SpineImport][stdout] " + outcome.StdOut.Trim());
            }
            return outcome;
        }

        /// <summary>打开（或激活）指定纹理文件的图集分割面板：同文件复用既有面板，新文件开新面板。</summary>
        public void OpenAtlasSplitter(string uri)
        {
            var existing = _splitPanels.FirstOrDefault(v => v.Uri == uri);
            if (existing != null) { existing.Activate(); return; }
            var panel = new AtlasSplitPanel(_app);
            panel.Open(uri);
            _splitPanels.Add(panel);
        }

        /// <summary>打开（或激活）指定 .anim 文件的动画编辑面板。</summary>
        public void OpenAnimEditor(string uri)
        {
            var existing = _animEditors.FirstOrDefault(v => v.Uri == uri);
            if (existing != null) { existing.Activate(); return; }
            var panel = new AnimEditorPanel(_app);
            panel.Open(uri);
            _animEditors.Add(panel);
        }

        /// <summary>
        /// <b>自检冒烟</b>：在真实 UI 帧内打开动画编辑面板并绘制 <paramref name="frames"/> 帧后自动关闭。
        /// 用于捕获「编译通过、只在真帧绘制时触发的 ImGui 断言」（如 BeginChild 标志误用）——
        /// 这类缺陷自检的纯逻辑断言覆盖不到（编辑器自检跑 90 帧，冒烟在帧 30 之后触发，不影响截帧断言）。
        /// </summary>
        /// <summary>
        /// 打开通用节点图编辑器（M1）。同一 <paramref name="document"/> 复用同一面板。
        /// </summary>
        /// <param name="host">域宿主（提供语义）。</param>
        /// <param name="document">图文档。</param>
        /// <param name="uri">关联资产路径（可为空）。</param>
        /// <param name="saveRequested">保存回调（可为空 ⇒ 面板内保存按钮禁用）。</param>
        public GraphEditorPanel OpenGraphEditor(IGraphHost host, GraphDocument document, string uri = "",
            Action? saveRequested = null)
        {
            foreach (var existing in _graphEditors)
            {
                if (ReferenceEquals(existing.Document, document)) return existing;   // 已打开
            }
            var panel = new GraphEditorPanel(_app, host, document, uri, saveRequested);
            _graphEditors.Add(panel);
            return panel;
        }

        /// <summary>
        /// <b>打开动画状态机编辑器</b>（.asm）：装载资产 → 铺成图 → 打开面板；
        /// 面板「保存」把图写回 .asm、刷新目录并触发热重载（场景内引用它的组件随即重装）。
        /// </summary>
        /// <param name="uri">.asm 文件绝对路径。</param>
        public void OpenStateMachineEditor(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return;

            string assetName = AssetNameFromUri(uri);
            var loadWarnings = new List<string>();
            var layout = new StoneEngine.Animation.StateMachineLayout();
            var machine = StoneEngine.Animation.StateMachineAssetIO.LoadFromFile(
                uri, assetName, loadWarnings, layout);
            if (string.IsNullOrEmpty(machine.Name)) machine.Name = assetName;
            foreach (var w in loadWarnings) StoneEngine.Core.DebugLog.Warn(w);

            OpenStateMachineDocument(uri, machine, layout, isNew: false);
        }

        /// <summary>
        /// <b>请求新建动画状态机</b>（打开创建对话框）。
        /// 真正的落盘发生在用户第一次点「保存」——见 <see cref="CreateStateMachineAsset"/>。
        /// </summary>
        public void RequestNewStateMachineAsset()
        {
            if (_app.Project == null)
            {
                StoneEngine.Core.DebugLog.Warn("[状态机] 需要先创建或打开工程");
                return;
            }
            StateMachineCreateDialog.Request(_app, _app.Project.ContentDir);
        }

        /// <summary>
        /// <b>新建并打开动画状态机</b>（创建对话框回调）：只建立<b>内存文档</b>，
        /// <b>不落盘</b>；面板「保存」时才写入 <c>.asm</c>（顺带补建目录）。
        /// </summary>
        /// <param name="name">资产名（不含扩展名）。</param>
        /// <param name="directory">Content 相对目录（已规范化；空串 = Content 根）。</param>
        public void CreateStateMachineAsset(string name, string directory)
        {
            var project = _app.Project;
            if (project == null)
            {
                StoneEngine.Core.DebugLog.Warn("[状态机] 需要先创建或打开工程");
                return;
            }
            if (!StateMachineCreateDialog.TryResolvePath(project.ContentDir, directory, name,
                    out string path, out string error))
            {
                StoneEngine.Core.DebugLog.Warn($"[状态机] 无法新建：{error}");
                return;
            }

            var machine = new StoneEngine.Animation.AnimationStateMachine { Name = name };
            OpenStateMachineDocument(path, machine, new StoneEngine.Animation.StateMachineLayout(), isNew: true);
            StoneEngine.Core.DebugLog.Info($"[状态机] 已打开新状态机（尚未落盘，点「保存」写入）：{path}");
        }

        /// <summary>
        /// 状态机编辑器面板的公共装载尾部（打开已有 / 新建共用）：
        /// 铺图 + 参数表 + 保存回调（保存 = 图 → 状态机 → .asm → 刷新资产 + 热重载）。
        /// </summary>
        /// <param name="uri">目标 .asm 绝对路径。</param>
        /// <param name="machine">已装载（或新建的空）状态机。</param>
        /// <param name="layout">已装载的编辑器布局（新建时传空）；★ 必须传入，否则节点坐标会被重置。</param>
        /// <param name="isNew">是否新建（尚未落盘）——此时刻意保留"未保存"标记，提示用户保存才生成文件。</param>
        private void OpenStateMachineDocument(string uri,
            StoneEngine.Animation.AnimationStateMachine machine,
            StoneEngine.Animation.StateMachineLayout layout, bool isNew)
        {
            string assetName = AssetNameFromUri(uri);
            // 剪辑候选 = 工程内 .anim 名 ∪ 全部骨骼资产的动画名（复用同一 .asm 图编辑器/通用状态机；
            // 骨骼动画按名播放，运行期由 SkeletonRenderer.HasClip/Play 解析）。
            var stateMachineClipNames = CollectStateMachineClipNames();
            var host = new StateMachineGraphHost(() => stateMachineClipNames);
            var document = new GraphDocument();
            // SyncFromMachine 会一并写入参数表（DomainPayload）——条件翻译需要参数类型
            StateMachineGraphHost.SyncFromMachine(machine, layout, document);

            var panel = OpenGraphEditor(host, document, uri, saveRequested: () =>
            {
                var saveWarnings = new List<string>();
                var outMachine = new StoneEngine.Animation.AnimationStateMachine { Name = machine.Name };
                var outLayout = new StoneEngine.Animation.StateMachineLayout();
                StateMachineGraphHost.SyncToMachine(document, outMachine, saveWarnings, outLayout);
                try
                {
                    // 新建资产所在目录可能还不存在（首次保存才落盘 ⇒ 目录也得在这里补建）
                    string? dir = System.IO.Path.GetDirectoryName(uri);
                    if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                    StoneEngine.Animation.StateMachineAssetIO.SaveToFile(uri, outMachine, outLayout);
                }
                catch (Exception ex)
                {
                    StoneEngine.Core.DebugLog.Error("[状态机] 保存失败", ex);
                    return;
                }
                _app.RefreshCatalog();
                _app.NotifyAssetChanged(assetName);   // 失效字节缓存 + 刷新目录 + 重装场景内所有引用该资产的组件
                foreach (var w in saveWarnings) StoneEngine.Core.DebugLog.Warn(w);
                StoneEngine.Core.DebugLog.Info($"[状态机] 已保存：{assetName}（状态 {outMachine.States.Count}，过渡 {outMachine.Transitions.Count}）");
            });
            if (!isNew) panel.MarkSaved();
        }

        /// <summary>uri → 资产名（Content 相对路径去扩展名；非 Content 内则用文件名）。</summary>
        private string AssetNameFromUri(string uri)
        {
            var project = _app.Project;
            if (project != null)
            {
                string rel = System.IO.Path.GetRelativePath(project.ContentDir, uri);
                if (!rel.StartsWith("..", StringComparison.Ordinal))
                    return System.IO.Path.ChangeExtension(rel, null)!.Replace('\\', '/');
            }
            return System.IO.Path.GetFileNameWithoutExtension(uri);
        }

        /// <summary>
        /// 自检冒烟：在真实帧内打开「状态机编辑器」面板并绘制若干帧（捕获绘制期 ImGui 断言）。
        /// <para>
        /// 文档<b>刻意非空</b>：两个状态节点 + 一条<b>预选中的过渡</b>（含类型化条件），
        /// 这样"只在选中连线时才绘制"的过渡检查器 / 条件列表编辑器也进入真实帧绘制覆盖
        /// ——空文档跑不到那段代码，等于没覆盖（本会话新增条件列表编辑器后补的）。
        /// </para>
        /// </summary>
        public void SelfCheckSmokeGraphEditor(int frames = 2, int nodeAfterFrames = 0)
        {
            var host = new StateMachineGraphHost();
            var document = new GraphDocument();

            var idleNode = new GraphNode
            {
                Id = "smoke_idle",
                Kind = StateMachineGraphHost.KindState,
                Title = "Idle",
                X = 40f,
                Y = 60f,
            };
            idleNode.Payload = GraphParamStore.SetBool(idleNode.Payload, "isDefault", true);
            var runNode = new GraphNode
            {
                Id = "smoke_run",
                Kind = StateMachineGraphHost.KindState,
                Title = "Run",
                // ★ 与 Idle 的间距刻意收窄（内容宽 = 40..448 = 408 画布单位）：画布 fit 缩放
                //   = (画布宽 − pad) / 内容宽 —— 内容越宽 fit 越小；低于 0.55 时节点正文不绘制，
                //   第 30 帧截帧就拍不到"动画剪辑名换行"（P1 取证目标）。配套断言见本文件相位机 case 1。
                X = 280f,
                Y = 60f,
            };
            // ★ clip 名刻意长于节点单行宽度（节点 168 画布单位、fit≈0.67 时正文预算约 102px）：
            //   P1 的"标签换行"必须真帧画到才算取证通过——旧实现在此必然 Substring 截断，
            //   新实现应折成 2 行且卡片随内容变高（第 30 帧截帧核对）。
            runNode.Payload = GraphParamStore.Set(runNode.Payload, "clip", "animations/player/PlayerRunCycle_01");
            document.Nodes.Add(idleNode);
            document.Nodes.Add(runNode);

            // ★ 变量（参数表）：冒烟文档必须**先声明变量**——条件只能引用已声明变量，
            //   而且变量面板的每种类型（bool 下拉 / 向量 X-Y-Z-W 浮点框 / string / trigger）都要真帧画到。
            document.DomainPayload = StoneEngine.Animation.StateMachineAssetIO.FormatParameters(new[]
            {
                new StoneEngine.Animation.AnimationParameter("Speed",
                    StoneEngine.Animation.AnimationParameterType.Float) { DefaultFloat = 0f },
                new StoneEngine.Animation.AnimationParameter("Jump",
                    StoneEngine.Animation.AnimationParameterType.Trigger),
                new StoneEngine.Animation.AnimationParameter("IsGround",
                    StoneEngine.Animation.AnimationParameterType.Bool) { DefaultBool = true },
                new StoneEngine.Animation.AnimationParameter("Lives",
                    StoneEngine.Animation.AnimationParameterType.Int) { DefaultInt = 3 },
                new StoneEngine.Animation.AnimationParameter("Mood",
                    StoneEngine.Animation.AnimationParameterType.String) { DefaultString = "idle" },
                new StoneEngine.Animation.AnimationParameter("MoveDir",
                    StoneEngine.Animation.AnimationParameterType.Vector2),
            });

            // 键名与 StateMachineGraphHost 的边载荷键一致（那些是私有常量，冒烟里按字面量构造）
            var edge = new GraphEdge { FromNode = idleNode.Id, ToNode = runNode.Id };
            edge.Payload = GraphParamStore.SetNumber(edge.Payload, "duration", 0.15f);
            edge.Payload = GraphParamStore.SetBool(edge.Payload, "hasExitTime", true);
            edge.Payload = GraphParamStore.Set(edge.Payload, "logic", "Any");
            edge.Payload = GraphParamStore.Set(edge.Payload, "conditions", GraphConditionList.Serialize(new[]
            {
                // 三种条件类型各来一条，且**顺序固定**（冒烟按行号切阶段，行号即契约）：
                //   0 = 触发器（截帧要看的就是它：一眼能与布尔区分，且有专属面板）
                //   1 = 参数比较（Float → 数值框）
                //   2 = 参数比较（Bool → true/false 下拉）
                //   3 = 参数比较（Vector2 → X/Y 两个浮点框）
                //   4 = 动画事件（前置动画 剪辑结束）
                new GraphConditionRow { Kind = GraphConditionList.KindTrigger, Param = "Jump" },
                new GraphConditionRow { Param = "Speed", ValueType = "Float", Mode = ">=", Value = "0.5" },
                new GraphConditionRow { Param = "IsGround", ValueType = "Bool", Mode = "==", Value = "true" },
                new GraphConditionRow { Param = "MoveDir", ValueType = "Vector2", Mode = "==", Value = "1,0" },
                new GraphConditionRow
                {
                    Kind = GraphConditionList.KindEvent,
                    EventScope = "SourceState",
                    Event = "ClipFinished",
                },
            }));
            // ★ 第一段 = **选中连线**（变量面板 + 过渡检查器 + 触发器等条件行）；后续阶段依次切到
            //   别的条件行类型 / 打开「新建条件」类型对话框 / 切到节点侧。为什么这个顺序：截帧拍到的往往是
            //   **最早几帧的 UI**（实测：翻转晚于截帧 ⇒ 截图里只有第一段），所以要让"最需要人工核对的那屏"先画。
            //   每一段都在真实帧里画过（后续段有日志为证），绘制期崩溃即失败。
            //   ⚠ 只选连线：RefreshSideSelection 里连线优先于节点，同选会一直显示过渡检查器。
            _smokeGraphEdge = edge;
            _smokeGraphNode = runNode;
            edge.IsSelected = true;
            document.Edges.Add(edge);

            // ★ P2 冒烟补两条边（只动连线层，不改节点坐标 ⇒ 不影响 fit 与 P1 的换行取证）：
            //   ① 回边 Run -> Idle：方位感知的取证点——目标在左 ⇒ 左出/右入（旧实现恒"右出左入"，
            //      这条线会绕行全图）；② 第二条 Idle -> Run：聚合取证点——画布只画 1 条线 + "2 条"徽标。
            var secondEdge = new GraphEdge { FromNode = idleNode.Id, ToNode = runNode.Id };
            secondEdge.Payload = GraphParamStore.Set(secondEdge.Payload, "logic", "All");
            secondEdge.Payload = GraphParamStore.SetNumber(secondEdge.Payload, "duration", 0.3f);
            var backEdge = new GraphEdge { FromNode = runNode.Id, ToNode = idleNode.Id };
            backEdge.Payload = GraphParamStore.Set(backEdge.Payload, "logic", "Any");
            backEdge.Payload = GraphParamStore.SetNumber(backEdge.Payload, "duration", 0.2f);
            document.Edges.Add(secondEdge);
            document.Edges.Add(backEdge);

            OpenGraphEditor(host, document, "smoke-statemachine");
            _smokeGraphFramesLeft = Math.Max(1, frames);
            // ★ 阶段推进按"UI 绘制次数"走（UI 帧 ≠ Ticking 帧，别拿帧号推算）；面板存活帧数与阶段推进**解耦**，
            //   否则要么截图拍到旧段、要么面板提前关掉。
            _smokeGraphPhase = 0;
            _smokeGraphPhaseFrames = nodeAfterFrames > 0 ? nodeAfterFrames : 2;
        }

        public void SelfCheckSmokeAnimEditor(string uri, int frames = 2)
        {
            _smokeAnimUri = uri;
            _smokeCloseFramesLeft = Math.Max(1, frames);
            _smokeTotalFrames = _smokeCloseFramesLeft;
        }

        /// <summary>
        /// 自检冒烟：在<b>真实帧</b>内打开「生成碰撞体」对话框并绘制若干帧。
        /// <para>
        /// 覆盖"编译通过、只在真帧绘制时触发"的缺陷（ImGui 断言/Begin-Child 配对/纹理句柄），
        /// 失败表现为进程在绘制期崩溃。节点缺 Sprite/RigidBody2D 时先补齐（AddComponent 幂等失败即忽略），
        /// 使对话框至少走一遍完整绘制路径。
        /// </para>
        /// </summary>
        /// <param name="frames">保持打开的绘制帧数。</param>
        public void SelfCheckSmokeColliderDialog(int frames = 8)
        {
            if (_app.SelectedNodeGuid is not Guid guid) return;
            _app.AddComponent(guid, StoneEngine.Editor.UI.ColliderShape.ColliderSourceReader.SpriteTypeName);
            _app.AddComponent(guid, ColliderGenerateDialog.RigidBodyTypeKey);
            ColliderGenerateDialog.Request(_app, guid, ColliderGenerateDialog.RigidBodyTypeKey);
            _smokeColliderFramesLeft = Math.Max(1, frames);
        }

        /// <summary>
        /// 自检冒烟：打开「添加节点」对话框并停在<b>瓦片地图节点</b>那一项上绘制若干帧。
        /// <para>
        /// 覆盖两件只有真帧绘制才暴露的事：① 类型候选里确实有 TileMap；
        /// ② "该节点会自动附带组件：…"提示行的排版（新增行，属于"点击才出现"的 UI）。
        /// </para>
        /// </summary>
        /// <param name="frames">保持打开的绘制帧数。</param>
        public void SelfCheckSmokeNodeCreateDialog(int frames = 4)
        {
            var types = _app.NodeTypes;
            int idx = 0;
            for (int i = 0; i < types.Count; i++)
            {
                if (types[i].FullName == "StoneEngine.Tilemap.TileMap") { idx = i; break; }
            }
            _app.PendingAddNodeParent = null;
            _app.PendingAddNodeParentLabel = "Root";
            _app.AddNodeNameBuffer = "TileMapSmoke";
            _app.AddNodeTypeIndex = idx;
            _app.ShowAddNodeDialog = true;
            _smokeNodeDialogFramesLeft = Math.Max(1, frames);
        }

        /// <summary>
        /// 「生成碰撞体」确定回调：把生成结果以<b>一次</b> <c>SetProperties</c>（= 一个撤销单元）
        /// 写回 RigidBody2D 的镜像属性；引擎侧由 <c>ApplyPropertySilent</c> 的收口调用
        /// <c>SyncColliderFromMirror()</c> 落到唯一 Fixture。
        /// </summary>
        /// <param name="nodeGuid">目标节点 Guid（发起时锁定）。</param>
        /// <param name="typeKey">目标组件类型键。</param>
        /// <param name="result">生成结果。</param>
        public void ConfirmColliderGenerate(Guid nodeGuid, string typeKey,
            StoneEngine.Editor.UI.ColliderShape.ColliderGenResult result)
        {
            if (!ColliderGenerateDialog.TryBuildProps(result, out var props, out string error))
            {
                StoneEngine.Core.DebugLog.Warn($"[碰撞体生成] 结果不可写入：{error}");
                return;
            }
            // ★ 必须一次写完：中途态（例如 ColliderShape=Polygon 而顶点仍为空）会让夹具创建抛异常
            _app.SetProperties(nodeGuid, typeKey, props);
            StoneEngine.Core.DebugLog.Info($"[碰撞体生成] 已写入 {props.Length} 个属性（{result.Kind}）到节点 {nodeGuid:N}");
        }

        /// <summary>
        /// 「生成碰撞体（瓦片地图）」确定回调：把草稿折成<b>一次</b>「属性包（7 项）+ 图层掩码计划」，
        /// 由编辑器合成<b>一个</b>撤销单元（Ctrl+Z 一步回退）写回 <c>TileMapCollision2D</c> 并重建产物。
        /// <para>
        /// ★ 勾选参与碰撞的层会自动给该层加「碰撞」掩码；未勾选的层清掉该位（其它位不动）。
        /// 计划在这里<b>按实况地图重算</b>（对话框打开期间图层可能被增删/重排）。
        /// </para>
        /// <para>
        /// ★ 草稿的 <c>LayerSelectionExplicit == false</c>（打开后没动过勾选）⇒ 掩码计划为空
        /// ⇒ <b>完全不碰任何层掩码</b>（向后兼容：只看不改不该改动地图数据）。
        /// </para>
        /// </summary>
        /// <param name="nodeGuid">目标节点 Guid（发起时锁定）。</param>
        /// <param name="typeKey">目标组件类型键。</param>
        /// <param name="options">对话框草稿。</param>
        public void ConfirmTilemapCollider(Guid nodeGuid, string typeKey,
            StoneEngine.Editor.UI.TilemapColliderOptions options)
        {
            if (!TilemapColliderDialog.TryBuildProps(options, out var props, out string? error))
            {
                StoneEngine.Core.DebugLog.Warn($"[瓦片碰撞体] 结果不可写入：{error}");
                return;
            }

            StoneEngine.Editor.Commands.LayerMaskEdit[] edits =
                Array.Empty<StoneEngine.Editor.Commands.LayerMaskEdit>();
            if (options.LayerSelectionExplicit)
            {
                var map = _app.FindLiveNode(nodeGuid) as StoneEngine.Tilemap.TileMap;
                if (map != null)
                {
                    edits = TilemapColliderDialog.PlanLayerMasks(
                        TilemapColliderDialog.SnapshotLayers(map.Layers), options.CollisionLayers);
                }
            }

            _app.SetPropertiesAndLayerMasks(nodeGuid, typeKey, props, edits);
            StoneEngine.Core.DebugLog.Info($"[瓦片碰撞体] 已写入 {props.Length} 个属性"
                + $"（模式 {options.BodyMode} / 共线简化 {options.MergeCollinearPoints}）"
                + $" + {edits.Length} 条图层掩码变更到节点 {nodeGuid:N}");
        }

        /// <summary>
        /// 自检冒烟：打开「生成碰撞体（瓦片地图）」对话框并<b>真帧绘制</b>若干帧（绘制期断言崩溃即失败）。
        /// <para>复刻真实入口：走 <see cref="TilemapColliderDialog.Request"/>（[SceneAction] 处理器调的同一个）。</para>
        /// </summary>
        /// <param name="nodeGuid">目标节点（需已挂 TileMapCollision2D 实况组件）。</param>
        /// <param name="frames">保持打开的绘制帧数。</param>
        public void SelfCheckSmokeTilemapColliderDialog(Guid nodeGuid, int frames = 4)
        {
            TilemapColliderDialog.Request(_app, nodeGuid, TilemapColliderDialog.TypeKey);
            _smokeTilemapColliderFramesLeft = Math.Max(1, frames);
        }

        /// <summary>以指定 .sepa 为基础新建动画剪辑（全部 regions 顺序导入为帧）。</summary>
        public void OpenNewAnimFromSepa(string sepaUri)
        {
            var panel = new AnimEditorPanel(_app);
            panel.OpenNewFromSepa(sepaUri);
            _animEditors.Add(panel);
        }

        /// <summary>打开（或激活）GUI 控件树资产面板（切到共享控件树，不新建窗口）。</summary>
        public void OpenGuiEditor(string uri)
        {
            string full = System.IO.Path.GetFullPath(uri);
            // 打开场景 .gui 控件树 → 检查器上下文回到场景界面。
            _app.DeactivateCompositeInspector();
            // ★ 会话由 EditorApp 池化：视口控制器/活预览/面板共用同一个（别各建一份资产）。
            var session = _app.GetOrCreateGuiSession(full);
            ShowGuiTree(session, previewOverride: null, compositeMode: false);
        }

        /// <summary>把唯一控件树窗口切到指定会话（.gui 或 .comc）；窗口被关闭时重新打开。</summary>
        private void ShowGuiTree(GuiEditSession session, GuiLivePreview? previewOverride, bool compositeMode)
        {
            if (_guiTree == null)
                _guiTree = new GuiEditorPanel(_app, session, previewOverride, compositeMode);
            else
                _guiTree.SwitchSession(session, previewOverride, compositeMode);
        }

        /// <summary>打开（或激活）某个 <c>.comc</c> 的独立组合控件编辑面板。</summary>
        public bool OpenCompositeControlEditor(string controlName)
        {
            CompositeControlInfo? info = _app.FindCompositeControl(controlName);
            if (info == null) return false;
            var session = _app.GetOrCreateGuiSession(info.Uri);
            var existing = _compositeEditors.FirstOrDefault(panel => ReferenceEquals(panel.Session, session));
            if (existing != null)
            {
                if (existing.IsOpen)
                {
                    _activeCompositeEditor = existing;
                    _app.ActivateCompositeInspector();
                    existing.RequestFocus();
                    existing.EnsurePreviewReady();
                    ShowGuiTree(existing.Session, existing.Preview, compositeMode: true);
                    return true;
                }
                _compositeEditors.Remove(existing);
                existing.Dispose();
            }
            var panel = new CompositeControlEditorPanel(_app, session,
                focused =>
                {
                    _activeCompositeEditor = focused;
                    _app.ActivateCompositeInspector();
                    // 从别的视口/场景树切回来 → 共享控件树切到组合会话。
                    // 已经是同一会话（例如用户刚关掉树窗口、焦点落回预览）不要强行重开。
                    if (focused.IsOpen
                        && (_guiTree == null || !ReferenceEquals(_guiTree.Session, focused.Session)))
                        ShowGuiTree(focused.Session, focused.Preview, compositeMode: true);
                });
            _compositeEditors.Add(panel);
            _activeCompositeEditor = panel;
            _app.ActivateCompositeInspector();
            panel.EnsurePreviewReady();
            ShowGuiTree(panel.Session, panel.Preview, compositeMode: true);
            return true;
        }

        private void OpenCompositeControlEditorFromUri(string uri)
        {
            // Content 面板/资源下拉传绝对路径；目录键是 Content 相对资产名。
            string full = System.IO.Path.GetFullPath(uri);
            var entry = _app.Catalog.Assets.FirstOrDefault(asset =>
                string.Equals(System.IO.Path.GetFullPath(asset.Uri), full,
                    StringComparison.OrdinalIgnoreCase));
            OpenCompositeControlEditor(entry?.Name ?? uri);
        }

        /// <summary>唯一共享控件树当前绑定的会话（自检/诊断用）。</summary>
        public GuiEditSession? GuiTreeSession => _guiTree?.Session;

        /// <summary>共享控件树窗口当前是否打开（自检用）。</summary>
        public bool GuiTreeIsOpen => _guiTree?.IsOpen == true;

        /// <summary>自检：关闭共享控件树，验证检查器仍能通过面板对象回切。</summary>
        public void SelfCheckCloseGuiTree() => _guiTree?.RequestClose();

        /// <summary>自检：重新显示活动组合控件的共享控件树。</summary>
        public void SelfCheckReopenCompositeTree()
        {
            if (_activeCompositeEditor is { IsOpen: true } panel)
                ShowGuiTree(panel.Session, panel.Preview, compositeMode: true);
        }

        /// <summary>当前活动的组合控件编辑面板（无则 null）。</summary>
        public CompositeControlEditorPanel? ActiveCompositeControlEditor => _activeCompositeEditor;

        /// <summary>当前活动组合控件名（Toolbox 过滤自引用用）。</summary>
        public string? ActiveCompositeControlName => _activeCompositeEditor?.ControlName;

        /// <summary>工具双击/拖放加到活动组合控件编辑器。</summary>
        public bool TryAddControlToActiveCompositeEditor(string type)
            => _activeCompositeEditor?.TryAddControlAtCenter(type) ?? false;

        /// <summary>工具双击/拖放把 .comc 实例加到活动组合控件编辑器。</summary>
        public bool TryAddCompositeToActiveCompositeEditor(string controlName)
            => _activeCompositeEditor?.TryAddCompositeAtCenter(controlName) ?? false;

        /// <summary>请求打开「创建组合控件」命名对话框。</summary>
        /// <summary>新建组合控件的根容器类型（Panel / GameForm）。</summary>
        private string _newCompositeRootType = "Panel";

        /// <summary>新建组合控件时可选的根容器（写进资产 root.type）。</summary>
        private static readonly (string Type, string Label)[] CompositeRootTypes =
        {
            ("Panel", "Panel（普通面板，无边框）"),
            ("GameForm", "GameForm（窗口，带标题栏/关闭按钮）"),
        };

        public void RequestCreateCompositeControlDialog()
        {
            _newCompositeRootType = "Panel";
            _newCompositeName = "CompositeControl";
            _newCompositeError = "";
            _newCompositePopupRequested = true;
        }

        /// <summary>自检：直接走「创建组合控件」文件创建路径（可不开面板）。</summary>
        public bool SelfCheckCreateCompositeControl(string name, bool openEditor = true,
            string rootType = "Panel")
        {
            _newCompositeName = name;
            _newCompositeRootType = rootType;
            _newCompositeError = "";
            return CreateCompositeControlFile(openEditor);
        }

        private void DrawCreateCompositeControlModal()
        {
            if (_newCompositePopupRequested)
            {
                ImGuiNET.ImGui.OpenPopup("创建组合控件###create_composite_popup");
                _newCompositePopupRequested = false;
            }
            if (!ImGuiNET.ImGui.BeginPopupModal("创建组合控件###create_composite_popup",
                    ImGuiWindowFlags.AlwaysAutoResize)) return;
            try
            {
                ImGuiNET.ImGui.Text("名称");
                ImGuiNET.ImGui.SetNextItemWidth(320f);
                bool submit = ImGuiNET.ImGui.InputText("##composite_name", ref _newCompositeName, 128,
                    ImGuiInputTextFlags.EnterReturnsTrue);
                ImGuiNET.ImGui.Text("根容器：");
                ImGuiNET.ImGui.SetNextItemWidth(320f);
                string rootLabel = _newCompositeRootType;
                foreach ((string type, string label) in CompositeRootTypes)
                {
                    if (string.Equals(type, _newCompositeRootType, StringComparison.Ordinal)) rootLabel = label;
                }
                if (ImGuiNET.ImGui.BeginCombo("##composite_root", rootLabel))
                {
                    foreach ((string type, string label) in CompositeRootTypes)
                    {
                        bool selected = string.Equals(type, _newCompositeRootType, StringComparison.Ordinal);
                        if (ImGuiNET.ImGui.Selectable(label + "###composite_root_" + type, selected))
                            _newCompositeRootType = type;
                    }
                    ImGuiNET.ImGui.EndCombo();
                }
                if (!string.IsNullOrEmpty(_newCompositeError))
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.45f, 0.35f, 1f),
                        _newCompositeError);
                if (ImGuiNET.ImGui.Button("创建", new System.Numerics.Vector2(120f, 0f)) || submit)
                {
                    if (CreateCompositeControlFile()) ImGuiNET.ImGui.CloseCurrentPopup();
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("取消", new System.Numerics.Vector2(120f, 0f)))
                    ImGuiNET.ImGui.CloseCurrentPopup();
            }
            finally
            {
                ImGuiNET.ImGui.EndPopup();
            }
        }

        private bool CreateCompositeControlFile(bool openEditor = true)
        {
            _newCompositeError = "";
            if (_app.Project == null)
            {
                _newCompositeError = "未打开工程。";
                return false;
            }
            string name = _newCompositeName.Trim();
            if (name.EndsWith(".comc", StringComparison.OrdinalIgnoreCase))
                name = name[..^5].Trim();
            if (name.Length == 0)
            {
                _newCompositeError = "名称不能为空。";
                return false;
            }
            if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0
                || name.Contains('/') || name.Contains('\\'))
            {
                _newCompositeError = "名称包含非法文件名字符。";
                return false;
            }
            string dir = System.IO.Path.Combine(_app.Project.ContentDir, "Composites");
            string path = System.IO.Path.Combine(dir, name + GuiTreeSerializer.CompositeFileExtension);
            if (System.IO.File.Exists(path))
            {
                _newCompositeError = "已存在同名组合控件：" + name;
                return false;
            }
            try
            {
                bool formRoot = string.Equals(_newCompositeRootType, "GameForm", StringComparison.Ordinal);
                int designW = formRoot ? 360 : 320;
                int designH = formRoot ? 240 : 200;
                var asset = new GuiTreeAsset
                {
                    Name = name,
                    DesignWidth = designW,
                    DesignHeight = designH,
                    Root = GuiNodeData.Create(formRoot ? "GameForm" : "Panel", 0, 0, designW, designH),
                };
                asset.Root!.Name = "Root";
                // 窗口根容器：标题文字取名称（GameForm 的 Title = ITextControl.Text）。
                if (formRoot) asset.Root.Text = name;
                // 背景空 = 跟随主题（Panel 默认 SurfaceElevated），由用户后续自由设置。
                asset.Root.BackgroundColor = string.Empty;
                asset.Root.InputTransparent = null;
                GuiTreeSerializer.SaveToFile(asset, path);
                _app.RefreshCatalog();
                if (openEditor && !OpenCompositeControlEditor(name))
                {
                    _newCompositeError = "已创建文件，但打开编辑面板失败。";
                    return false;
                }
                _newCompositeName = "";
                return true;
            }
            catch (Exception ex)
            {
                _newCompositeError = "创建失败：" + ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>关闭共享控件树（离开 GUI 功能节点时恢复普通视口焦点）。</summary>
        public void CloseGuiEditors()
        {
            if (_guiTree == null) return;
            // 组合控件预览还开着：控件树切到组合控件会话，而不是关掉唯一面板。
            if (_activeCompositeEditor is { IsOpen: true } composite)
            {
                ShowGuiTree(composite.Session, composite.Preview, compositeMode: true);
                return;
            }
            _guiTree.RequestClose();
        }

        /// <summary>F5 前把所有脏 GUI 面板落盘；失败则阻止构建。</summary>
        public bool SaveGuiEditorsForPlay(out string error)
        {
            if (_guiTree != null && !_guiTree.SaveIfDirty())
            {
                error = "GUI 控件树保存失败：" + (_guiTree.Uri ?? "unknown");
                return false;
            }
            // 共享面板关掉/切走后，会话可能仍有脏资产（例如从内容面板打开后关了窗口）。
            foreach (var session in _app.GuiSessions)
            {
                if (!session.Dirty) continue;
                if (!session.SaveIfDirty())
                {
                    error = "GUI 控件树保存失败：" + (session.Uri ?? "unknown");
                    return false;
                }
            }
            error = string.Empty;
            return true;
        }

        /// <summary>新建一个 .gui 控件树资产并打开编辑器。</summary>
        public void NewGuiAsset()
        {
            if (_app.Project == null) return;
            using var dlg = new System.Windows.Forms.SaveFileDialog
            {
                Title = "新建 GUI 控件树",
                Filter = "GUI 控件树 (*.gui)|*.gui|所有文件 (*.*)|*.*",
                DefaultExt = "gui",
                AddExtension = true,
                FileName = "MainMenu.gui",
                InitialDirectory = _app.Project.ContentDir,
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            try
            {
                var asset = new StoneEngine.GUI.GuiTreeAsset
                {
                    Name = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName),
                    Root = new StoneEngine.GUI.GuiNodeData
                    {
                        Type = "Panel",
                        Name = "Root",
                        X = 0,
                        Y = 0,
                        Width = 1280,
                        Height = 720,
                        InputTransparent = true,
                        BackgroundColor = "#00000000",
                    },
                };
                StoneEngine.GUI.GuiTreeSerializer.SaveToFile(asset, dlg.FileName);
                _app.RefreshCatalog();
                OpenGuiEditor(dlg.FileName);
            }
            catch (Exception ex)
            {
                StoneEngine.Core.DebugLog.Warn($"[GUI] 新建控件树失败：{ex.GetType().Name}: {ex.Message}");
            }
        }

        public EditorUi(EditorApp app)
        {
            _app = app;
            _flags = app.Flags;
            _home = new HomePanel(app);
            _hierarchy = new HierarchyPanel(app);            _inspector = new InspectorPanel(app);
            _postProcessingPanel = new PostProcessingPanel(app);
            _fileIcons = new EditorIconRegistry(app);
            _content = new ContentPanel(app, OpenTextureViewer, OpenAtlasSplitter, OpenAnimEditor, OpenNewAnimFromSepa,
                OpenStateMachineEditor, OpenGuiEditor, OpenCompositeControlEditorFromUri, OpenThemeEditorFromUri,
                OpenSkeletonViewer, _fileIcons);

            // ★ 资源下拉「编辑」按钮的路由注册（能力表见 AssetEditorRegistry）：
            //   只有"编辑器内可打开且能保存"的资源种类才注册 ⇒ 检查器/节点图按同一判据决定是否显示按钮。
            //   .anim → 动画编辑面板；.asm → 状态机编辑器（图面板）。纹理/字体/音频等只有查看器 ⇒ 不注册、按钮不显示。
            Data.AssetEditorRegistry.Register(Data.AssetCatalog.AssetKind.Animation, OpenAnimEditor);
            Data.AssetEditorRegistry.Register(Data.AssetCatalog.AssetKind.StateMachine, OpenStateMachineEditor);
            //   .gui → GUI 控件树面板（面板内保存；检查器资源下拉的「编辑」按钮走同一注册）
            Data.AssetEditorRegistry.Register(Data.AssetCatalog.AssetKind.Gui, uri =>
            {
                if (!_app.BeginGuiEditMode()) OpenGuiEditor(uri);
            });
            //   .comc → 独立组合控件编辑面板（根面板 + 已知控件组合）
            Data.AssetEditorRegistry.Register(Data.AssetCatalog.AssetKind.CompositeControl,
                OpenCompositeControlEditorFromUri);
            //   .setmx → 瓦片地图面板（在线编辑）：只按资产路径进来，需再定位到引用它的 TileMap 节点
            Data.AssetEditorRegistry.Register(Data.AssetCatalog.AssetKind.TileMap, OpenTilemapEditor);
            //   .sepa → 图集分割面板（粒子随机图集/瓦片集/动画共用的区域元数据，可编辑并保存）
            Data.AssetEditorRegistry.Register(Data.AssetCatalog.AssetKind.Sepa, OpenAtlasSplitter);
            //   .ainav / .aifsm → AI 工作台（导航网格页 / 状态机页；打开即加载并自动选页签）
            Data.AssetEditorRegistry.Register(Data.AssetCatalog.AssetKind.NavGrid, uri => OpenAIWorkbench(uri, 0));
            Data.AssetEditorRegistry.Register(Data.AssetCatalog.AssetKind.AIStateMachine, uri => OpenAIWorkbench(uri, 2));
            //   P4：骨骼资产（.skel/.skelb）只有**只读预览**（不保存关键帧）→ 走独立的只读路由，绝不加入可编辑 Capabilities。
            //   （IsEditable(Skeleton) 仍 false ⇒ 检查器只出现「预览」按钮，不会出现失实的「编辑」按钮。）
            Data.AssetEditorRegistry.RegisterReadOnly(Data.AssetCatalog.AssetKind.Skeleton, OpenSkeletonViewer);

            // ★ [SceneAction] 的「对话框型」编辑功能分派注册（见 SceneActionRegistry）：
            //   RigidBody2D.GenerateCollider（Kind = OpenDialog）必须在这里接上处理器，
            //   否则检查器点「生成碰撞体」只会得到"没有已注册的处理器"的错误反馈。
            SceneActionRegistry.Register(ColliderGenerateDialog.RigidBodyTypeKey,
                ColliderGenerateDialog.ActionName, new ColliderGenerateActionHandler());
            //   TileMapCollision2D.GenerateCollider（Kind = OpenDialog）：瓦片地图的"选 BodyMode + 参数
            //   并重建"入口。★ 键里的类型不同 ⇒ 与上面 RigidBody2D 的同名动作天然不冲突。
            SceneActionRegistry.Register(TilemapColliderDialog.TypeKey,
                TilemapColliderDialog.ActionName, new TilemapColliderActionHandler());
            //   TileMap.EnterTileEditMode（节点级动作，Kind = OpenDialog）：键 = 节点类型全名
            //   （与节点属性键同源；TileMap 不是 IComponent ⇒ 与组件键天然不冲突）
            // ★ TileMap 节点的专属检查器区块（地图信息/图层属性/瓦片集/替换数据）：
            //   与「瓦片地图」编辑面板分工 —— 面板只改瓦片网格数据并保存，属性编辑都在检查器。
            NodeInspectorSections.Register(new Tilemap.TileMapInspectorSection());
        // 画布节点：资产摘要 / 图元清单 / 图元属性 / 保存放弃（与视口叠加层分工）
        NodeInspectorSections.Register(new CanvasEdit.CanvasNodeInspectorSection());

            // 注：TileMap 的「瓦片编辑模式」不再注册成 [SceneAction]（地图数据旁边已有「编辑」按钮 ⇒ 重复入口）。
            _projectFiles = new ProjectExplorerPanel(app, _fileIcons);
            _console = new ConsolePanel(app);
            _layerManager = new LayerManagerPanel(app);
            _enumOptions = new EnumOptionsPanel(app);
            _scenePanel = new ScenePanel(app);
            _savePanel = new SavePanel(app);
            _projectSettings = new ProjectSettingsPanel(app);
            _engineSettings = new EngineSettingsPanel(app);
            _themeEditor = new ThemeEditorPanel(app);
            _profilerPanel = new ProfilerPanel(app);
            _viewportPanel = new ViewportPanel(app);
            _particleEditor = new ParticleEditorPanel(app);
            _aiWorkbench = new AIWorkbenchPanel(app);
            // 检查器「发射器元素 → 编辑」快捷入口（同一面板实例，切换目标与选中发射器）
            app.ParticleEditorOpenRequested += (guid, index) => _particleEditor.Open(guid, index);
            _trackEditor = new TrackEditorPanel(app);
            app.TrackEditorOpenRequested += guid => _trackEditor.Open(guid);
            _tilemapPanel = new Tilemap.TilemapPanel();
            _atlasMerge = new AtlasMergePanel(app);
            _guiToolbox = new GuiToolboxPanel(app);
            // 检查器在 GUI 编辑模式复用控件树面板的资产/控件属性绘制。
            app.GuiEditorPanelResolver = session =>
                _guiTree != null && ReferenceEquals(_guiTree.Session, session) ? _guiTree : null;
        }

        /// <summary>瓦片地图面板（瓦片编辑模式开启时绘制）。</summary>
        private readonly Tilemap.TilemapPanel _tilemapPanel;
        /// <summary>图集合并面板（独立浮窗，菜单打开）。</summary>
        private readonly AtlasMergePanel _atlasMerge;

        /// <summary>
        /// 自检冒烟：进入瓦片编辑模式并保持绘制 <paramref name="frames"/> 个 <b>UI 帧</b>后自动收尾
        /// （退出模式 + 删探针节点）。
        /// <para>
        /// ★ 按 UI 帧计数而不是 Ticking 帧：两者并不同步（ImGui 帧明显滞后于 Ticking），
        /// 用 Ticking 帧计时会让面板在截图前就被关掉（实测只有 3 次 Draw）。
        /// </para>
        /// </summary>
        /// <param name="nodeGuid">探针 TileMap 节点 Guid。</param>
        /// <param name="frames">保持的 UI 帧数。</param>
        public void SelfCheckSmokeTilemapPanel(Guid nodeGuid, int frames = 8)
        {
            if (!_app.EnterTileEditMode(nodeGuid, out string why))
            {
                Console.WriteLine($"[SelfCheck] 瓦片面板冒烟：进入模式失败（{why}）");
                return;
            }
            _smokeTilemapProbeGuid = nodeGuid;
            _smokeTilemapFramesLeft = Math.Max(1, frames);
        }

        /// <summary>
        /// 自检冒烟：打开粒子编辑器并<b>真帧绘制</b>若干帧。
        /// <para>覆盖路径：目标解析、预览控制条、发射器列表、参数区、曲线画布（ImDrawList）、
        /// 渐变条、纹理下拉 —— 这些只在真实 ImGui 帧里才会触发的断言/尺寸计算若写错，
        /// 会在这里崩溃而不是等用户点开才炸。</para>
        /// </summary>
        /// <param name="nodeGuid">挂了 ParticleSystem 的节点。</param>
        /// <param name="frames">保持打开的 UI 帧数。</param>
        public void SelfCheckSmokeParticleEditor(Guid nodeGuid, int frames = 8, int emitterIndex = 0)
        {
            _particleEditor.Open(nodeGuid, emitterIndex);
            _particleEditor.SelfCheckSelectEmitter(emitterIndex);
            _smokeParticleFramesLeft = Math.Max(1, frames);
        }

        /// <summary>自检冒烟：打开轨道编辑器并保持绘制若干帧（验证真实节点批次预览 + 曲线 UI）。</summary>
        public void SelfCheckSmokeTrackEditor(Guid nodeGuid, int frames = 3, int trackIndex = 0)
        {
            Console.WriteLine($"[SelfCheck] TrackEditor smoke scheduled: node={nodeGuid} frames={frames}");
            _trackEditor.Open(nodeGuid);
            _trackEditor.SelfCheckSelectTrack(trackIndex);
            // 同一分支回归“删除轨道曾直接 return → child 未 EndChild”的断言；保留另一条轨道供曲线绘制
            _trackEditor.SelfCheckRequestDeleteTrack(1);
            _smokeTrackEditorFramesLeft = Math.Max(1, frames);
        }

        /// <summary>自检冒烟：打开后处理面板并保持绘制若干帧（验证内置效果 + .ppef 列表真实帧绘制）。</summary>
        public void SelfCheckSmokePostProcessing(int frames = 3)
        {
            Console.WriteLine($"[SelfCheck] 后处理面板冒烟启动：{frames} 帧");
            _flags.ShowPostProcessing = true;
            _postProcessingPanel.SelfCheckCompactLayout = _app.IsSelfCheck;
            _postProcessingPanel.Open();
            _smokePostProcessFramesLeft = Math.Max(1, frames);
        }

        /// <summary>
        /// 打开 AI 工作台（菜单「视图 → AI 工作台」/ 资源双击 / 检查器「编辑」--panel=ai 的统一入口）。
        /// <para>uri 非空时按扩展名自动选页签并加载资产；为空时优先保持当前资产，否则自动取 Catalog 首个 .ainav / .aifsm（无则空态 + 新建按钮）。</para>
        /// </summary>
        /// <param name="uri">.ainav / .aifsm 绝对路径；可为 null。</param>
        /// <param name="tab">目标页签 0=导航网格 1=追击预览 2=状态机；可为 null。</param>
        public void OpenAIWorkbench(string? uri = null, int? tab = null)
        {
            _flags.ShowAIWorkbench = true;
            _aiWorkbench.Open(uri, tab);
        }

        /// <summary>AI 工作台面板实例（自检 / 诊断用；随编辑器生命周期常驻，关闭窗口后仍可访问）。</summary>
        public AIWorkbenchPanel? AIWorkbench => _aiWorkbench;

        /// <summary>AI 工作台真实帧冒烟的失败原因（PASS 时为 null；EditorApp 自检可读取作为兜底断言）。</summary>
        public string? SelfCheckAIWorkbenchError { get; private set; }

        /// <summary>
        /// <b>自检冒烟</b>：打开 AI 工作台并在真实 ImGui 帧中保持绘制 <paramref name="frames"/> 帧（逐帧轮换 导航网格 / 追击预览 / 状态机 三页签），
        /// 结束时打印 <c>[SelfCheck] AI 工作台冒烟 PASS ...</c> 或 FAIL 信息（自检模式下失败抛 <see cref="InvalidOperationException"/>）。
        /// <para>
        /// 与既有 <c>_smoke*FramesLeft</c> 模式一致：本方法只负责调度（返回是否已排上），实际绘制/断言在 <see cref="Draw"/> 的 UI 帧计数块里完成。
        /// 冒烟结束后自动关闭面板（<c>--panel=ai</c> 取证模式除外：保留面板供截图）。
        /// </para>
        /// </summary>
        /// <param name="frames">保持绘制的 UI 帧数（默认 6：三页签各 2 帧）。</param>
        /// <returns>已成功打开面板并排上冒烟帧返回 true；否则 false（不会抛异常）。</returns>
        public bool SelfCheckSmokeAIWorkbench(int frames = 6)
        {
            _smokeAIWorkbenchFramesLeft = 0;
            _smokeAIWorkbenchTotalFrames = 0;
            _smokeAIWorkbenchDrawnFrames = 0;
            SelfCheckAIWorkbenchError = null;
            try
            {
                OpenAIWorkbench();
            }
            catch (Exception ex)
            {
                SelfCheckAIWorkbenchError = $"[SelfCheck] AI 工作台冒烟 FAIL：打开面板异常（{ex.GetType().Name}: {ex.Message}）";
                Console.WriteLine(SelfCheckAIWorkbenchError);
                return false;
            }
            if (!_aiWorkbench.IsOpen)
            {
                SelfCheckAIWorkbenchError = "[SelfCheck] AI 工作台冒烟 FAIL：面板未能打开";
                Console.WriteLine(SelfCheckAIWorkbenchError);
                return false;
            }
            _smokeAIWorkbenchTotalFrames = Math.Max(1, frames);
            _smokeAIWorkbenchFramesLeft = _smokeAIWorkbenchTotalFrames;
            return true;
        }

        /// <summary>AI 工作台冒烟收尾（由 <see cref="Draw"/> 在帧计数归零时调用）：校验真实帧绘制/资产/三页签覆盖，打印 PASS/FAIL 并收尾。</summary>
        private void FinishAIWorkbenchSmoke()
        {
            AIWorkbenchPanel panel = _aiWorkbench;
            int total = Math.Max(1, _smokeAIWorkbenchTotalFrames);
            int drawn = _smokeAIWorkbenchDrawnFrames;
            string? fail = null;
            if (drawn < total)
                fail = $"面板未在全部 {total} 个 UI 帧内保持绘制（实际 {drawn} 帧）";
            else if (!panel.IsOpen)
                fail = "面板在冒烟过程中被关闭";
            else if (panel.CurrentNavGrid == null && panel.CurrentStateMachine == null)
                fail = "未加载任何 AI 资产（Catalog 中没有 .ainav/.aifsm，或加载失败：" + (panel.LastError ?? "未知") + "）";
            else if (panel.CurrentNavGrid != null && !panel.NavCanvasDrawn)
                fail = "导航网格画布未真实绘制";
            else if (panel.CurrentNavGrid != null && !panel.ChaseCanvasDrawn)
                fail = "追击预览画布未真实绘制（追击页签未走到真实帧）";
            else if (panel.CurrentStateMachine != null && !panel.FsmEditorDrawn)
                fail = "状态机编辑表未真实绘制（状态机页签未走到真实帧）";
            else if (total >= 3 && panel.TabsDrawnMask != 0x7)
                fail = $"三页签未全部真实绘制（页签掩码 0x{panel.TabsDrawnMask:X}，期望 0x7）";

            // 收尾：默认关闭面板（避免遮挡后续截帧/断言）；--panel=ai 取证模式保留供截图。
            if (!_app.IsPanelShot)
            {
                panel.Close();
                _flags.ShowAIWorkbench = false;
            }

            if (fail == null)
            {
                Console.WriteLine($"[SelfCheck] AI 工作台冒烟 PASS：真实帧绘制 {drawn}/{total} 帧（导航网格/追击预览/状态机三页签）；{panel.DiagnosticsSummary}");
            }
            else
            {
                SelfCheckAIWorkbenchError = "[SelfCheck] AI 工作台冒烟 FAIL：" + fail + $"；{panel.DiagnosticsSummary}";
                Console.WriteLine(SelfCheckAIWorkbenchError);
                if (_app.IsSelfCheck) throw new InvalidOperationException(SelfCheckAIWorkbenchError);
            }
        }

        /// <summary>自检冒烟：打开独立组合控件编辑面板并保持绘制若干帧（验证 Desktop/RT 预览真帧）。</summary>
        public bool SelfCheckOpenCompositeEditor(string controlName, int frames = 6)
        {
            if (!OpenCompositeControlEditor(controlName)) return false;
            _smokeCompositeEditorPanel = _activeCompositeEditor;
            _smokeCompositeEditorFramesLeft = Math.Max(1, frames);
            return _smokeCompositeEditorPanel != null;
        }

        /// <summary>自检冒烟：正在绘制的瓦片探针节点（收尾要删）。</summary>
        private Guid? _smokeTilemapProbeGuid;

        /// <summary>自检冒烟：瓦片面板还要绘制多少个 UI 帧。</summary>
        private int _smokeTilemapFramesLeft;

        /// <summary>
        /// 自检冒烟：打开「新建瓦片地图」对话框并保持绘制 <paramref name="frames"/> 个 UI 帧。
        /// <para>
        /// 对话框本身不提交创建（只是打开），因此可以用一个<b>无数据探针节点</b>验证真实帧排版，
        /// 收尾时关闭对话框并删除探针（见 <c>Draw</c> 里的帧计数块）。
        /// </para>
        /// </summary>
        /// <param name="nodeGuid">探针 TileMap 节点 Guid。</param>
        /// <param name="frames">保持的 UI 帧数。</param>
        public void SelfCheckSmokeTileMapCreateDialog(Guid nodeGuid, int frames = 6)
        {
            Tilemap.TileMapCreateDialog.RequestNew(_app, nodeGuid);
            _smokeTileMapCreateProbeGuid = nodeGuid;
            _smokeTileMapCreateFramesLeft = Math.Max(1, frames);
        }

        /// <summary>自检冒烟：新建地图对话框的探针节点（收尾要删）。</summary>
        private Guid? _smokeTileMapCreateProbeGuid;

        /// <summary>自检冒烟：新建地图对话框还要绘制多少个 UI 帧。</summary>
        private int _smokeTileMapCreateFramesLeft;

        /// <summary>
        /// 打开（或进入）某 <c>.setmx</c> 的<b>瓦片地图编辑视图</b>（资源下拉「编辑」按钮的落点）。
        /// <para>
        /// 路由只拿到资产路径 ⇒ 这里反查"哪个 TileMap 节点引用了它"（优先当前选中节点），
        /// 因为在线编辑必须绑定到一个<b>实况场景里的节点</b>（数据在运行时对象上，不在磁盘文件上）。
        /// </para>
        /// </summary>
        /// <param name="uri">资产绝对路径。</param>
        public void OpenTilemapEditor(string uri)
        {
            Guid? target = Tilemap.TilemapAssetWriter.FindTileMapNodeForAsset(
                _app.Document?.Root, name => _app.Catalog.Find(name)?.Uri, uri, _app.SelectedNodeGuid);
            if (target == null)
            {
                StoneEngine.Core.DebugLog.Warn(
                    $"[瓦片地图] 没有任何 TileMap 节点引用《{uri}》：请先选中一个 TileMap 节点并把「地图数据」指向它");
                return;
            }
            if (!_app.EnterTileEditMode(target.Value, out string why))
                StoneEngine.Core.DebugLog.Warn($"[瓦片地图] 进入编辑模式失败：{why}");
        }

        /// <summary>释放文件树/图标纹理（由 EditorApp.Dispose 在设备释放前调用）。</summary>
        public void DisposeFileIcons()
        {
            _fileIcons?.Dispose();
            _fileIcons = null;
        }

        /// <summary>每帧在 ImGui 帧内调用（IImGuiSystem.OnFrame）。</summary>
        public void Draw()
        {
            // 统一编辑器主题：所有面板/对话框共用同一套中性深色工作台、蓝色强调色、圆角与紧凑行距。
            EditorUiTheme.Apply();
            if (Environment.GetEnvironmentVariable("STONE_DOCK_DEBUG") == "1")
            {
                _dockDebugDrawCount++;
                if (_dockDebugDrawCount <= 80)
                    Console.WriteLine($"[停靠调试] EditorUi.Draw #{_dockDebugDrawCount} pending={_defaultDockLayoutPending} applied={_defaultDockLayoutAppliedCount}");
            }
            if (Environment.GetEnvironmentVariable("STONE_DOCK_DEFER") == "1" && _app.Project == null)
            {
                _home.Draw();
                return;
            }
            // ★ 排他对话框：新建项目向导 / 已有工程模块设置。打开时只绘制自己的暗底 + 窗口后 return，
            //   不绘制 Home/编辑器（自然屏蔽底层菜单、面板点击与快捷键，也不占用 ImGui popup 栈）。
            if (_newProjectWizard.IsOpen)
            {
                _newProjectWizard.Draw(_app);
                return;
            }
            if (_projectModules.IsOpen)
            {
                _projectModules.Draw(_app);
                return;
            }

            // ★ 无工程启动：显示整窗入口主页（最近项目 + 新建/打开）。
            //   打开或新建工程后 Project 非空，下一帧自动进入常规编辑器界面。
            if (_app.ShowHomePage)
            {
                _home.Draw();
                return;
            }

            // 默认停靠布局：识别「工程布局切换」（UseIniFile 序号变化）→ 仅在无用户布局时标记待构建一次。
            UpdateDefaultDockLayoutState();

            // 自检冒烟：本帧打开待测面板（随后由下方 _animEditors 循环正常绘制）
            if (_smokeAnimUri is { } smokeUri)
            {
                _smokeAnimUri = null;
                OpenAnimEditor(smokeUri);
            }
            // 自检冒烟：AI 工作台逐帧强制切页签（导航 → 追击 → 状态机），覆盖三页签真实帧绘制
            if (_smokeAIWorkbenchFramesLeft > 0)
            {
                int elapsed = _smokeAIWorkbenchTotalFrames - _smokeAIWorkbenchFramesLeft;
                _aiWorkbench.SelfCheckForceTab(elapsed % 3);
            }
            if (_app.IsTabsShot || _app.IsLevelSlotShot) FocusScenePanelForShot();
            HandleShortcuts();
            DrawCanvasContextMenu();

            // 根作用域打开「选择 Spine 版本」modal（菜单点击后延迟一帧；避免帧内 WinForms 嵌套消息循环断言）
            if (_spineImportVersionPopupRequested)
            {
                _spineImportVersionPopupRequested = false;
                ImGuiNET.ImGui.OpenPopup("选择 Spine 版本");
            }
            // 根作用域打开「新建脚本」弹窗（ID 需与 BeginPopupModal 完全一致）
            if (_newScriptPopupRequested)
            {
                _newScriptPopupRequested = false;
                ImGuiNET.ImGui.OpenPopup("新建脚本");
            }
            // 根作用域打开「脚本模板」弹窗（ID 需与 BeginPopupModal 完全一致）
            if (_scriptTemplatePopupRequested)
            {
                _scriptTemplatePopupRequested = false;
                ImGuiNET.ImGui.OpenPopup("脚本模板");
            }

            // ⚠ 顺序敏感（勿"修正"）：必须先提交主菜单栏，再提交停靠区宿主（DrawDockSpace），
            //   最后才画各面板窗口。停靠区宿主在 DrawDockSpace 内显式 SetNextWindowPos/Size/Viewport
            //   （不会被菜单栏消耗）；默认布局的 DockBuilder 重建也在 DrawDockSpace 内、紧随 DockSpace
            //   调用之后执行，重建后的节点才能被本帧后续提交的面板正确占用。

            DrawMainMenuBar();

            DrawDockSpace(); // ★ 先宿主停靠区，再画面板（顺序反了停靠绑定不上）

            // 每帧先清焦点标记；视口/层级/场景面板 Draw 时按各自 IsWindowFocused 置位，
            // 随后 InspectorPanel 据此决定是否从组合控件属性立即切回节点检查。
            _app.GameViewportFocused = false;
            _app.HierarchyFocused = false;
            _app.ScenePanelFocused = false;
            _app.CompositePreviewFocused = false;
            _app.CompositeTreeFocused = false;
            _viewportPanel.Draw(); // ★ 视口为常驻面板（不可关闭），先画它，其余面板叠在其上

            if (_flags.ShowHierarchy) _hierarchy.Draw();
            if (_flags.ShowScenePanel) _scenePanel.Draw();
            if (_flags.ShowSavePanel) _savePanel.Draw();
            if (_flags.ShowProjectSettings) _projectSettings.Draw();
            if (_flags.ShowEngineSettings) _engineSettings.Draw();
            _themeEditor.Draw();
            // 游戏侧焦点（视口/层级/场景）同帧让位；检查器自身点击不改变编辑上下文。
            _app.UpdateInspectorFocusBeforeDraw();
            if (_app.GameInspectorFocus && _app.GuiEditMode && _app.ActiveGuiSession != null)
            {
                // 场景 GUI 编辑时，唯一控件树也切回当前 GUIDesktop 的 .gui 会话。
                if (_guiTree == null || !ReferenceEquals(_guiTree.Session, _app.ActiveGuiSession))
                    ShowGuiTree(_app.ActiveGuiSession, previewOverride: null, compositeMode: false);
            }
            if (_flags.ShowInspector) _inspector.Draw();
            if (_flags.ShowGuiToolbox && (_app.GuiEditMode || _app.IsCompositeControlEditorOpen))
                _guiToolbox.Draw();
            if (_flags.ShowContentView)
            {
                // 默认布局下，内容首次显示时自动进底部 tabs（场景/内容/控制台/欢迎同组）；
                // 已有用户布局（默认节点 ID=0）不干预。
                if (!_defaultDockContentDockRequested)
                {
                    _defaultDockContentDockRequested = true;
                    TryDockIntoDefaultBottom();
                }
                _content.Draw();
            }
            if (_flags.ShowProjectBrowser)
            {
                // 默认布局下，项目文件首次显示时也并入底部 tabs（与内容/控制台同组），避免浮窗盖住视口。
                if (!_defaultDockProjectDockRequested)
                {
                    _defaultDockProjectDockRequested = true;
                    TryDockIntoDefaultBottom();
                }
                _projectFiles.Draw();
            }
            if (_flags.ShowConsole) _console.Draw();
            if (_flags.ShowLayerManager) _layerManager.Draw();
            if (_flags.ShowEnumOptions) _enumOptions.Draw();
            // 纹理大图查看器 + 图集分割面板：多实例（每文件一个）；关闭即回收
            _texViewers.RemoveAll(v => !v.IsOpen);
            foreach (var viewer in _texViewers) viewer.Draw();
            // 只读骨骼预览（P4）：多实例（每资产一个）；关闭即回收（并释放贴图预览的纹理/ImGui 句柄）。
            for (int i = _skeletonViewers.Count - 1; i >= 0; i--)
            {
                if (_skeletonViewers[i].IsOpen) continue;
                _skeletonViewers[i].Dispose();
                _skeletonViewers.RemoveAt(i);
            }
            foreach (var viewer in _skeletonViewers) viewer.Draw();
            _splitPanels.RemoveAll(v => !v.IsOpen);
            foreach (var panel in _splitPanels) panel.Draw();
            // 自检冒烟：逐帧切换 tab ⇒ 覆盖全部两个标签页的绘制路径（帧序列 / 时间轴编辑）
            if (_smokeCloseFramesLeft > 0)
            {
                int forcedTab = Math.Clamp(_smokeTotalFrames - _smokeCloseFramesLeft, 0, 1);
                foreach (var editor in _animEditors) editor.SelfCheckForcedTab = forcedTab;
            }
            _animEditors.RemoveAll(v => !v.IsOpen);
            foreach (var editor in _animEditors) editor.Draw();
            _guiTree?.Draw(); // 唯一的共享控件树（.gui/.comc 切换会话）
            // 独立组合控件预览（.comc）：只画工具栏 + 可滚动画布。
            foreach (CompositeControlEditorPanel panel in new List<CompositeControlEditorPanel>(_compositeEditors))
                panel.Draw();
            // 明确点中组合预览/控件树才把检查器上下文切到组合控件；点检查器本身不改变上下文。
            _app.UpdateInspectorFocusAfterCompositeDraw();
            foreach (CompositeControlEditorPanel closed in _compositeEditors.Where(panel => !panel.IsOpen))
            {
                if (_guiTree == null || !ReferenceEquals(_guiTree.Session, closed.Session)) continue;
                if (_app.GuiEditMode && _app.ActiveGuiSession != null)
                    ShowGuiTree(_app.ActiveGuiSession, previewOverride: null, compositeMode: false);
                else
                    _guiTree.RequestClose();
            }
            _compositeEditors.RemoveAll(panel => !panel.IsOpen);
            if (_activeCompositeEditor is { IsOpen: false }) _activeCompositeEditor = null;
            if (_activeCompositeEditor == null && _compositeEditors.Count > 0)
                _activeCompositeEditor = _compositeEditors[^1];
            // 组合控件预览没有接住 Toolbox 拖放（松在其它地方）→ 统一清掉，避免拖拽状态残留。
            if (_compositeEditors.Count > 0
                && ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left)
                && (_app.GuiToolboxDragType != null || _app.GuiToolboxDragTemplate != null)
                && !_compositeEditors.Any(panel => panel.IsOpen && panel.IsPreviewHovered))
            {
                _app.ClearGuiToolboxDrag();
            }
            if (_smokeCompositeEditorFramesLeft > 0 && --_smokeCompositeEditorFramesLeft == 0)
            {
                CompositeControlEditorPanel? panel = _smokeCompositeEditorPanel;
                _smokeCompositeEditorPanel = null;
                if (panel == null || !panel.SelfCheckPreviewTextureReady || !panel.SelfCheckPreviewRendered)
                {
                    SelfCheckCompositeError =
                        "[SelfCheck] 组合控件编辑器预览未真帧渲染（" +
                        $"texture={panel?.SelfCheckPreviewTextureReady} rendered={panel?.SelfCheckPreviewRendered}）";
                }
                else if (panel.SelfCheckCanvasNeededScroll && !panel.SelfCheckCanvasScrollable)
                {
                    SelfCheckCompositeError = "[SelfCheck] 组合控件编辑器：画布超出可视区但没有滚动范围";
                }
                panel?.RequestClose();
                if (SelfCheckCompositeError == null)
                    Console.WriteLine("[SelfCheck] 组合控件编辑器冒烟 PASS：独立 Desktop/RT 预览真帧绘制");
                else
                    Console.WriteLine(SelfCheckCompositeError);
            }
            // 自检冒烟：绘制若干帧后自动关闭（避免遮挡后续截帧断言）
            if (_smokeCloseFramesLeft > 0 && --_smokeCloseFramesLeft == 0)
            {
                foreach (var editor in _animEditors)
                {
                    editor.SelfCheckForcedTab = -1;
                    editor.RequestClose();
                }
            }

            // 通用节点图编辑器（M1）：多实例；关闭即回收（先画后关 ⇒ 冒烟能真实绘制到帧）
            _graphEditors.RemoveAll(v => !v.IsOpen);
            foreach (var graphPanel in _graphEditors) graphPanel.Draw();
            // 第二段：节点侧画够帧后切到连线选中，让过渡检查器 + 条件列表（参数行 + 事件行）也真帧画到
            // 阶段推进：① 连线 + 触发器行 ② 参数行(Float) ③ 参数行(Bool → 下拉) ④ 参数行(Vector2 → X/Y)
            //          ⑤ 事件行 ⑥ 「新建条件」类型对话框 ⑦ 节点侧
            if (_smokeGraphPhaseFrames > 0 && --_smokeGraphPhaseFrames == 0)
            {
                _smokeGraphPhase++;
                _smokeGraphPhaseFrames = 2;
                switch (_smokeGraphPhase)
                {
                    case 1:
                        // ★ 反向断言（截帧前置条件）：节点正文文本只在 zoom ≥ 0.55 时绘制。
                        //   若画布未完成适配、或 fit 后的缩放低于门限（窗口变窄/节点布局变宽都会导致），
                        //   第 30 帧截图会静默退化成"无正文卡片"——看起来正常、其实验证通道已失效。
                        //   这里显式失败，逼着修布局，而不是让一张"看起来正常"的图蒙混过关。
                        foreach (var p in _graphEditors)
                        {
                            if (!p.IsOpen) continue;
                            float? fitted = p.SelfCheckFittedZoom;
                            if (fitted == null || fitted.Value < 0.55f)
                                throw new InvalidOperationException(
                                    $"[SelfCheck] 状态机图冒烟画布未就绪或 fit 缩放 {fitted?.ToString("0.000") ?? "null"} < 0.55："
                                    + "节点正文文本不会绘制，第 30 帧截图无法核对标签换行（检查浮动窗口尺寸 / 冒烟节点布局）");
                        }
                        foreach (var p in _graphEditors) p.SelfCheckSelectConditionRow(1);
                        Console.WriteLine("[SelfCheck] 状态机编辑器冒烟：第 2 段（参数条件行 Float ⇒ 数值框 + 运算符按类型过滤）");
                        break;
                    case 2:
                        foreach (var p in _graphEditors) p.SelfCheckSelectConditionRow(2);
                        Console.WriteLine("[SelfCheck] 状态机编辑器冒烟：第 3 段（Bool 变量 ⇒ true/false 下拉，不是输入框）");
                        break;
                    case 3:
                        foreach (var p in _graphEditors) p.SelfCheckSelectConditionRow(3);
                        Console.WriteLine("[SelfCheck] 状态机编辑器冒烟：第 4 段（Vector2 变量 ⇒ X/Y 两个浮点框）");
                        break;
                    case 4:
                        foreach (var p in _graphEditors) p.SelfCheckSelectConditionRow(4);
                        Console.WriteLine("[SelfCheck] 状态机编辑器冒烟：第 5 段（动画事件条件行）");
                        break;
                    case 5:
                        if (_smokeGraphEdge != null)
                            foreach (var p in _graphEditors) p.SelfCheckOpenConditionTypeDialog(_smokeGraphEdge);
                        Console.WriteLine("[SelfCheck] 状态机编辑器冒烟：第 6 段（「新建条件」类型选择对话框）");
                        break;
                    default:
                        if (_smokeGraphEdge != null) _smokeGraphEdge.IsSelected = false;
                        if (_smokeGraphNode != null) _smokeGraphNode.IsSelected = true;
                        Console.WriteLine("[SelfCheck] 状态机编辑器冒烟：第 7 段（选中节点 ⇒ 「动画剪辑」资源下拉 + 编辑按钮）");
                        _smokeGraphPhase = 0;      // 后续阶段不再推进
                        _smokeGraphPhaseFrames = 0;
                        break;
                }
            }
            if (_smokeGraphFramesLeft > 0 && --_smokeGraphFramesLeft == 0)
            {
                foreach (var graphPanel in _graphEditors) graphPanel.RequestClose();
                _smokeGraphEdge = null;
                _smokeGraphNode = null;
            }
            // 采样模式：任一查看器/分割面板打开且有图 → PointClamp（像素锐利）；否则恢复 LinearClamp。
            // （渲染批次单采样，对当帧全部 ImGui 图像生效；UI/字体按设计分辨率 1:1 渲染不受影响。）
            if (_app.ImGui != null)
                _app.ImGui.ImageSampler =
                    _texViewers.Any(v => v.IsOpen && v.HasTexture)
                    || _splitPanels.Any(v => v.IsOpen && v.HasTexture)
                    || _animEditors.Any(v => v.IsOpen && v.HasTexture)
                    || _app.ColliderGenHasPreview
                    ? Microsoft.Xna.Framework.Graphics.SamplerState.PointClamp
                    : Microsoft.Xna.Framework.Graphics.SamplerState.LinearClamp;

            // 资产选择对话框（名义 modal：独立窗口，绘制在浮窗层）
            _picker.Draw();

            DrawWelcome();
            DrawStatusBar();
            DrawNewScriptModal();
            DrawScriptTemplateModal();
            DrawSpineImportVersionModal();
            // 「创建组合控件」命名对话框（Toolbox/菜单入口；创建 .comc 后自动打开独立编辑面板）
            DrawCreateCompositeControlModal();
            // 场景右键菜单的弹窗（重命名/属性）：面板级 ID 栈，两个面板发起、这里统一打开
            SceneContextMenu.DrawPopups(_app);
            // 「添加节点」模态对话框（ImGui modal：只锁 ImGui 输入，不阻塞引擎主循环）
            NodeCreateDialog.Draw(_app);
            NodeTemplateDialog.Draw(_app);
            NodeReferenceDialog.Draw(_app);
            // 「新建瓦片地图」对话框（名义 modal；从零创建 .setmx 或重置当前地图）
            Tilemap.TileMapCreateDialog.Draw(_app);
            // 「修复组合控件引用」对话框（普通窗口，不锁输入）
            CompositeReferenceDialog.Draw(_app);
            // 「新建动画状态机」对话框（同为名义 modal；确定后打开内存文档，首次保存才落盘）
            StateMachineCreateDialog.Draw(_app, CreateStateMachineAsset);
            // 「生成碰撞体」对话框（名义 modal；确定时一次 SetProperties 写回镜像属性 → 引擎侧落到 Fixture）
            ColliderGenerateDialog.Draw(_app, ConfirmColliderGenerate);
            // 「生成碰撞体（瓦片地图）」对话框（名义 modal；确定时一次 SetProperties 写回 → 引擎侧 Rebuild 重建产物）
            TilemapColliderDialog.Draw(_app, ConfirmTilemapCollider);
            // 「瓦片地图」面板（瓦片编辑模式期间显示：工具/图层/瓦片集/保存与创作）
            _tilemapPanel.Draw(_app);
            _atlasMerge.Draw();
            // 粒子编辑器（M3，常驻浮动面板：菜单打开、X 关闭）
            _particleEditor.Draw();
            // AI 工作台（浮窗）：菜单 / 资源双击 / 检查器编辑 / --panel=ai 打开；窗口 X 或菜单关闭
            if (_flags.ShowAIWorkbench || _aiWorkbench.IsOpen)
            {
                if (!_aiWorkbench.IsOpen) _aiWorkbench.Open();
                _flags.ShowAIWorkbench = true;
                _aiWorkbench.Draw();
                if (!_aiWorkbench.IsOpen) _flags.ShowAIWorkbench = false;
            }
            // 自检冒烟：AI 工作台帧计数 + 收尾断言（真实帧绘制/资产/三页签覆盖）
            if (_smokeAIWorkbenchFramesLeft > 0)
            {
                if (_aiWorkbench.IsOpen) _smokeAIWorkbenchDrawnFrames++;
                if (--_smokeAIWorkbenchFramesLeft == 0) FinishAIWorkbenchSmoke();
            }
            // TrackPlayer 轨道编辑器（检查器按钮打开；左侧真实节点预览 + 右侧属性曲线）
            try
            {
                _trackEditor.Draw();
            }
            catch (Exception ex)
            {
                Console.WriteLine("[TrackEditor] Draw 异常：" + ex);
                if (_app.IsSelfCheck && _smokeTrackEditorFramesLeft > 0) throw;
            }
            if (_smokeTrackEditorFramesLeft > 0 && --_smokeTrackEditorFramesLeft == 0)
            {
                if (_app.IsSelfCheck
                    && (!_trackEditor.PreviewTextureReady || !_trackEditor.PreviewRendered
                        || _trackEditor.PreviewError != null))
                {
                    throw new InvalidOperationException(
                        "[SelfCheck] 轨道编辑器预览未生效：" +
                        $"textureReady={_trackEditor.PreviewTextureReady} " +
                        $"rendered={_trackEditor.PreviewRendered} " +
                        $"error={_trackEditor.PreviewError ?? "-"}");
                }
                if (_app.IsSelfCheck)
                {
                    bool pixels = _trackEditor.SelfCheckVerifyPreviewPixels();
                    string png = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                        "stoneengine_track_editor_preview.png");
                    bool saved = _trackEditor.SelfCheckSavePreview(png);
                    if (!pixels)
                        throw new InvalidOperationException("[SelfCheck] 轨道编辑器预览回读全背景（批次绘制未落屏）");
                    if (!_trackEditor.SelfCheckDeleteHandled)
                        throw new InvalidOperationException("[SelfCheck] 轨道编辑器删除轨道分支未执行（child 配对回归）");
                    Console.WriteLine("[SelfCheck] 轨道编辑器预览 PASS：真实节点批次绘制 + 曲线面板 + 删除轨道" +
                                      $"（textureReady={_trackEditor.PreviewTextureReady} rendered={_trackEditor.PreviewRendered}" +
                                      $" nonBg={_trackEditor.PreviewPixelCount} png={png} saved={saved}）");
                }
                _trackEditor.Close();
            }

            // 性能面板（最小 Profiler）：默认关闭，只有打开后才会懒创建 FrameProfiler 采样
            if (_flags.ShowProfiler) _profilerPanel.Draw();

            // 后处理面板放在浮窗层较后位置：打开时不被动画/状态机等大面板压住。
            if (_flags.ShowPostProcessing)
            {
                if (!_postProcessingPanel.IsOpen) _postProcessingPanel.Open();
                if (_app.IsSelfCheck && _smokePostProcessFramesLeft > 0)
                    ImGuiNET.ImGui.SetNextWindowFocus();   // 自检截图时置顶，便于核对新排版
                _postProcessingPanel.Draw();
                if (!_postProcessingPanel.IsOpen) _flags.ShowPostProcessing = false;
            }
            if (_smokePostProcessFramesLeft > 0 && --_smokePostProcessFramesLeft == 0)
            {
                if (_app.IsSelfCheck)
                {
                    if (_app.PostProcessingEffects == null)
                        throw new InvalidOperationException("[SelfCheck] 后处理面板没有拿到效果集合");
                    Console.WriteLine("[SelfCheck] 后处理面板冒烟 PASS：内置效果 + .ppef 列表真实帧绘制");
                }
                _flags.ShowPostProcessing = false;
                _postProcessingPanel.Close();
            }
            // 自检冒烟：绘制够帧数后自动关闭（避免遮挡后续截帧/断言）
            if (_smokeParticleFramesLeft > 0 && --_smokeParticleFramesLeft == 0)
            {
                if (_app.IsSelfCheck
                    && (!_particleEditor.PreviewTextureReady || !_particleEditor.PreviewHasRenderedParticles))
                {
                    throw new InvalidOperationException(
                        "[SelfCheck] 粒子编辑器面板预览未生效：" +
                        $"textureReady={_particleEditor.PreviewTextureReady} " +
                        $"rendered={_particleEditor.PreviewHasRenderedParticles} " +
                        $"active={_particleEditor.PreviewActiveCount}");
                }
                _particleEditor.Close();
            }
            if (_smokeColliderFramesLeft > 0 && --_smokeColliderFramesLeft == 0)
                ColliderGenerateDialog.Close(_app);
            if (_smokeTilemapColliderFramesLeft > 0 && --_smokeTilemapColliderFramesLeft == 0)
                TilemapColliderDialog.Close();
            if (_smokeNodeDialogFramesLeft > 0 && --_smokeNodeDialogFramesLeft == 0)
                _app.ShowAddNodeDialog = false;
            // 新建地图对话框冒烟收尾（关闭对话框 + 删探针节点；节点若已被删则 Close 内部自愈）
            if (_smokeTileMapCreateFramesLeft > 0 && --_smokeTileMapCreateFramesLeft == 0)
            {
                Tilemap.TileMapCreateDialog.Close(_app);
                if (_smokeTileMapCreateProbeGuid is Guid createProbe)
                {
                    _app.RemoveNode(createProbe);
                    _smokeTileMapCreateProbeGuid = null;
                }
                Console.WriteLine("[SelfCheck] 4.6AP 冒烟：新建地图对话框已关闭、探针已移除");
            }
            // 瓦片面板冒烟收尾（按 UI 帧计时：退出模式 + 删探针节点）
            if (_smokeTilemapFramesLeft > 0 && --_smokeTilemapFramesLeft == 0)
            {
                _app.ExitTileEditMode();
                if (_smokeTilemapProbeGuid is Guid probeGuid)
                {
                    _app.RemoveNode(probeGuid);
                    _smokeTilemapProbeGuid = null;
                }
                Console.WriteLine("[SelfCheck] 瓦片面板冒烟收尾：已退出编辑模式并清理探针节点");
            }

            // 「选择穿透」候选面板：鼠标旁弹出、置顶于所有面板/对话框之上；点行选中 / Esc / 点外收起。
            SelectionPickerPanel.Draw(_app);
        }

        /// <summary>
        /// 宿主停靠区 + 默认停靠布局。
        /// <para>★ 必须在<b>所有面板之前</b>调用 —— ImGui 停靠：先有 DockSpace 节点，后提交的窗口才能入位。</para>
        /// <para>
        /// 宿主窗口显式全屏（工作区减去底部状态栏），中央节点透传给场景视口。
        /// 当工程没有用户布局（没有 imgui.ini，或 ini 仅含 ImGui 默认 Debug 占位）时，紧随 DockSpace
        /// 用 cimgui DockBuilder 重建一次默认布局：<b>左=层级（全高）；中=视口（CentralNode，上）+
        /// 场景/内容/控制台/欢迎（底部 tabs，场景默认选中）；右=检查器（全高）</b>。
        /// 只在首个编辑器 Draw 应用一次；已有用户布局（[Docking][Data] 或真实 [Window] 段）不覆盖。
        /// </para>
        /// </summary>
        private void DrawDockSpace()
        {
            // 停靠区 ID 固定：DockBuilder 重建与面板停靠都依赖它
            const uint dockspaceId = 0xED17_0001;

            // ★ 宿主窗口必须显式全屏：紧贴主菜单栏下方的工作区、底部给状态栏让 24px。
            //   （DrawMainMenuBar 已在 DrawDockSpace 之前提交；这里 SetNext* 紧随宿主 Begin 之前，不会被消耗。）
            var vp = ImGuiNET.ImGui.GetMainViewport();
            var hostSize = new System.Numerics.Vector2(vp.WorkSize.X, MathF.Max(120f, vp.WorkSize.Y - StatusBarHeight));
            ImGuiNET.ImGui.SetNextWindowPos(vp.WorkPos);
            ImGuiNET.ImGui.SetNextWindowSize(hostSize);
            ImGuiNET.ImGui.SetNextWindowViewport(vp.ID);

            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, System.Numerics.Vector2.Zero);

            var dsFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize |
                          ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse |
                          ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNavFocus |
                          ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings;

            if (ImGuiNET.ImGui.Begin("##DockSpaceWindow", dsFlags))
            {
                ImGuiNET.ImGui.DockSpace(dockspaceId, System.Numerics.Vector2.Zero, ImGuiDockNodeFlags.PassthruCentralNode);
            }
            ImGuiNET.ImGui.End();
            ImGuiNET.ImGui.PopStyleVar(3);

            // 默认布局重建：紧接 DockSpace 之后、所有面板提交之前（同帧后续创建的窗口会直接入位）。
            if (_defaultDockLayoutPending)
                ApplyDefaultDockLayout(dockspaceId, hostSize);
        }

        /// <summary>
        /// 识别工程布局切换（ImGuiSystem.UseIniFile 的序号变化）：只有「无用户布局」才标记一次待构建。
        /// 已有工程 imgui.ini（含 [Docking][Data] 或真实 [Window] 段）不清空、不重建，尊重用户布局。
        /// </summary>
        private void UpdateDefaultDockLayoutState()
        {
            if (_app.ImGui is not StoneEngine.ImGui.ImGuiSystem imgui) return;
            if (imgui.LayoutLoadSerial == _dockLayoutSeenSerial) return;
            _dockLayoutSeenSerial = imgui.LayoutLoadSerial;
            _defaultDockLayoutPending = !imgui.LastIniHadUserLayout;
            _defaultDockLeftNodeId = 0;
            _defaultDockCenterNodeId = 0;
            _defaultDockRightNodeId = 0;
            _defaultDockBottomNodeId = 0;
            _defaultDockContentDockRequested = false;
            _defaultDockWelcomeDockRequested = false;
            _defaultDockProjectDockRequested = false;
            _defaultDockLayoutSummary = string.Empty;
            StoneEngine.Core.DebugLog.Info(
                $"[停靠] 布局加载 serial={imgui.LayoutLoadSerial} fileExisted={imgui.LastIniFileExisted} " +
                $"userLayout={imgui.LastIniHadUserLayout} → {(_defaultDockLayoutPending ? "建立默认停靠布局" : "沿用已有布局")}（{_app.LayoutFilePath}）");
        }

        /// <summary>
        /// 用真实 cimgui DockBuilder 重建默认布局（仅一次）。
        /// 比例参照既有手工布局：左 18%（层级全高）、右 26%（检查器全高）、中上视口、中下 34% 为 tabs（内容/项目文件需足够高度）。
        /// 节点 ID 由 DockBuilder 生成，不跨会话硬编码；布局随保存写进工程目录 imgui.ini。
        /// </summary>
        private void ApplyDefaultDockLayout(uint dockspaceId, System.Numerics.Vector2 size)
        {
            _defaultDockLayoutPending = false; // 先清：即使失败也不每帧重试/重建
            try
            {
                StoneEngine.ImGui.ImGuiDockBuilder.RemoveNode(dockspaceId);
                StoneEngine.ImGui.ImGuiDockBuilder.AddNode(dockspaceId,
                    StoneEngine.ImGui.ImGuiDockBuilder.ImGuiDockNodeFlagsDockSpace);
                StoneEngine.ImGui.ImGuiDockBuilder.SetNodeSize(dockspaceId, size);

                uint main = dockspaceId;
                uint leftId = 0, rightId = 0, centerId = 0, bottomId = 0;
                StoneEngine.ImGui.ImGuiDockBuilder.SplitNode(main, StoneEngine.ImGui.ImGuiDockBuilder.DockDir.Left,
                    0.18f, out leftId, out main);
                StoneEngine.ImGui.ImGuiDockBuilder.SplitNode(main, StoneEngine.ImGui.ImGuiDockBuilder.DockDir.Right,
                    0.26f, out rightId, out main);
                StoneEngine.ImGui.ImGuiDockBuilder.SplitNode(main, StoneEngine.ImGui.ImGuiDockBuilder.DockDir.Down,
                    0.34f, out bottomId, out centerId);
                _defaultDockLeftNodeId = leftId;
                _defaultDockCenterNodeId = centerId;
                _defaultDockRightNodeId = rightId;
                _defaultDockBottomNodeId = bottomId;

                // 停靠顺序决定底部 tabs 的默认选中：场景先入（默认选中），随后 内容 / 控制台 / 欢迎。
                StoneEngine.ImGui.ImGuiDockBuilder.DockWindow("层级", leftId);
                StoneEngine.ImGui.ImGuiDockBuilder.DockWindow("视口", centerId);
                StoneEngine.ImGui.ImGuiDockBuilder.DockWindow("检查器", rightId);
                StoneEngine.ImGui.ImGuiDockBuilder.DockWindow("场景", bottomId);
                StoneEngine.ImGui.ImGuiDockBuilder.DockWindow("内容", bottomId);
                StoneEngine.ImGui.ImGuiDockBuilder.DockWindow("控制台", bottomId);
                StoneEngine.ImGui.ImGuiDockBuilder.DockWindow("StoneEngine Editor", bottomId);
                StoneEngine.ImGui.ImGuiDockBuilder.Finish(dockspaceId);

                _defaultDockLayoutAppliedCount++;
                _defaultDockLayoutSummary =
                    $"root=0x{dockspaceId:X8} left=0x{leftId:X8} center=0x{centerId:X8} bottom=0x{bottomId:X8} right=0x{rightId:X8}";
                Console.WriteLine($"[停靠] 已建立默认停靠布局（仅一次）：{_defaultDockLayoutSummary}；"
                    + "层级左全高 / 视口中央上（CentralNode）/ 场景+内容+控制台+欢迎底部 tabs / 检查器右全高");
            }
            catch (Exception ex)
            {
                _defaultDockLayoutSummary = "FAILED: " + ex.GetType().Name + ": " + ex.Message;
                Console.WriteLine("[停靠] 默认停靠布局构建失败：" + ex);
            }
        }

        /// <summary>
        /// 默认布局下，把稍后才首次显示的窗口（内容/欢迎）接入底部 tabs：
        /// 仅当默认布局的底部节点仍存在时设置 FirstUseEver dock id；用户自定义布局（节点 ID=0）或用户重排后
        /// 节点已消失时直接跳过，不强行改变用户布局。
        /// </summary>
        private bool TryDockIntoDefaultBottom()
        {
            if (_defaultDockBottomNodeId == 0) return false;
            if (!StoneEngine.ImGui.ImGuiDockBuilder.HasNode(_defaultDockBottomNodeId)) return false;
            ImGuiNET.ImGui.SetNextWindowDockID(_defaultDockBottomNodeId, ImGuiCond.FirstUseEver);
            return true;
        }

        /// <summary>画布图元右键菜单是否已请求打开（跨帧保持到菜单关闭）。</summary>
        private bool _canvasMenuOpening;

        /// <summary>
        /// 画布图元的右键菜单（非模态 popup）。菜单项与检查器/快捷键走同一批会话 API，
        /// 所以"菜单能做的 = 按钮能做的 = 快捷键能做的"，不存在第三套逻辑。
        /// </summary>
        private void DrawCanvasContextMenu()
        {
            CanvasEdit.CanvasContextMenuKind kind = _app.CanvasContextMenuRequest;
            if (kind == CanvasEdit.CanvasContextMenuKind.None) return;

            // 两种菜单分开：图元菜单作用在已有图元上，新建菜单作用在空白烘焙区
            string popup = kind == CanvasEdit.CanvasContextMenuKind.Shape
                ? "##canvas_shape_menu" : "##canvas_create_menu";

            if (!_canvasMenuOpening)
            {
                ImGuiNET.ImGui.SetNextWindowPos(ImGuiNET.ImGui.GetMousePos());
                ImGuiNET.ImGui.OpenPopup(popup);
                _canvasMenuOpening = true;
            }

            if (ImGuiNET.ImGui.BeginPopup(popup))
            {
                if (kind == CanvasEdit.CanvasContextMenuKind.Shape) DrawCanvasContextMenuItems();
                else DrawCanvasCreateMenuItems();
                ImGuiNET.ImGui.EndPopup();
            }
            else if (!ImGuiNET.ImGui.IsPopupOpen(popup))
            {
                _canvasMenuOpening = false;
                _app.ClearCanvasContextMenu();
            }
        }

        /// <summary>空白烘焙区右键：把图元建在鼠标位置（列表与检查器「＋ 添加图元」同一份工厂）。</summary>
        private void DrawCanvasCreateMenuItems()
        {
            CanvasEdit.CanvasEditSession? session = _app.ActiveCanvasSession;
            if (session?.Asset == null)
            {
                ImGuiNET.ImGui.TextDisabled("无画布内容");
                return;
            }

            Microsoft.Xna.Framework.Vector2? mouseLocal = CanvasMouseLocal();
            ImGuiNET.ImGui.TextDisabled("在此处新建图元");
            ImGuiNET.ImGui.Separator();
            for (int i = 0; i < CanvasEdit.CanvasShapeFactory.Labels.Length; i++)
            {
                if (!ImGuiNET.ImGui.MenuItem(CanvasEdit.CanvasShapeFactory.Labels[i])) continue;
                var shape = CanvasEdit.CanvasShapeFactory.Create(i, mouseLocal ?? Microsoft.Xna.Framework.Vector2.Zero);
                if (shape != null) session.AddShape(shape);
            }
        }

        /// <summary>右键菜单条目（只读当前选中集，不自己维护状态）。</summary>
        private void DrawCanvasContextMenuItems()
        {
            CanvasEdit.CanvasEditSession? session = _app.ActiveCanvasSession;
            if (session?.Asset == null)
            {
                ImGuiNET.ImGui.TextDisabled("无画布内容");
                return;
            }

            bool hasSelection = session.SelectedCount > 0;
            StoneEngine.Rendering.Canvas.CanvasShape? primary = session.SelectedShape;
            StoneEngine.Rendering.Canvas.CanvasShapeAsset asset = session.Asset;

            if (ImGuiNET.ImGui.MenuItem("复制", "Ctrl+C", false, hasSelection)) session.CopySelection();
            if (ImGuiNET.ImGui.MenuItem("原地复制", "Ctrl+D", false, hasSelection)) session.DuplicateSelection();
            if (ImGuiNET.ImGui.MenuItem("粘贴", "Ctrl+V", false, CanvasEdit.CanvasShapeClipboard.HasContent)) session.PasteClipboard();
            if (ImGuiNET.ImGui.MenuItem("删除", "Delete", false, hasSelection)) session.RemoveSelectedShapes();

            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.MenuItem("编组", null, false, session.SelectedCount > 1)) session.GroupSelected();
            if (ImGuiNET.ImGui.MenuItem("解组", null, false, hasSelection)) session.UngroupSelected();

            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.MenuItem("上移一层", null, false, primary != null)) session.MoveShape(primary?.Id, -1);
            if (ImGuiNET.ImGui.MenuItem("下移一层", null, false, primary != null)) session.MoveShape(primary?.Id, +1);
            if (primary != null && asset.TryLocate(primary.Id, out int layerIndex, out _))
            {
                int count = asset.Layers[layerIndex].Shapes.Count;
                if (ImGuiNET.ImGui.MenuItem("置顶", null, false, count > 1)) session.ReorderShape(primary.Id, layerIndex, count);
                if (ImGuiNET.ImGui.MenuItem("置底", null, false, count > 1)) session.ReorderShape(primary.Id, layerIndex, 0);
            }

            ImGuiNET.ImGui.Separator();
            bool locked = primary?.Locked == true;
            if (ImGuiNET.ImGui.MenuItem(locked ? "解锁" : "锁定", null, false, hasSelection)) session.SetSelectedLocked(!locked);
            if (ImGuiNET.ImGui.MenuItem("隐藏", null, false, hasSelection)) session.SetSelectedVisible(false);
            if (ImGuiNET.ImGui.MenuItem("选中整组", null, false, primary != null)) session.SelectGroupOf(primary?.Id);

        }

        /// <summary>鼠标位置对应的画布局部坐标（右键菜单"添加图元"落点）；不可用返回 null。</summary>
        private Microsoft.Xna.Framework.Vector2? CanvasMouseLocal()
        {
            var node = _app.ActiveCanvasSession?.Node;
            var camera = _app.EditScene?.EditorCamera;
            if (node == null || camera == null) return null;

            var mouse = ImGuiNET.ImGui.GetMousePos();
            var viewport = _app.ScreenToViewportLocal(new Microsoft.Xna.Framework.Vector2(mouse.X, mouse.Y));
            if (viewport is not { } p) return null;
            return CanvasEdit.CanvasViewTransform.For(node, camera).ViewToLocal(p);
        }

        /// <summary>取证：把「场景」面板切到前台（它和层级共用左侧停靠位，不切就拍不到）。</summary>
        private void FocusScenePanelForShot()
        {
            if (!_app.IsTabsShot && !_app.IsLevelSlotShot) return;
            _app.Flags.ShowScenePanel = true;
            ImGuiNET.ImGui.SetWindowFocus("场景");
        }

        private void HandleShortcuts()
        {
            var io = ImGuiNET.ImGui.GetIO();
            bool typing = io.WantTextInput;

            bool previewing = _app.IsPlaying;

            // —— 始终可用（编辑器自身操作，不影响运行中的游戏）——
            // ★ 瓦片编辑模式下 Ctrl+S 必须先落盘地图：否则用户画完按 Ctrl+S 只存了场景，
            //   地图改动仍在内存里（关编辑器即丢）。保存场景仍执行 —— 新建地图会改 MapAssetName。
            if (!_app.IsPlaying && io.KeyCtrl && !io.KeyAlt && !io.KeyShift && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.S))
            {
                if (_app.TileEditMode && _app.HasUnsavedTileEdits)
                {
                    string? tileSaveError = _app.SaveTileEditsToAsset();
                    if (tileSaveError != null) _app.TileEditMessage = tileSaveError;
                }
                _app.SaveScene();
            }
            if (!_app.IsPlaying && io.KeyCtrl && io.KeyShift && !io.KeyAlt && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.S)) _app.SaveSceneAs();
            if (!_app.IsPlaying && io.KeyCtrl && io.KeyAlt && !io.KeyShift && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.S)) _app.SaveAllScenes();
            if (!_app.IsPlaying && io.KeyCtrl && io.KeyAlt && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.P)) _app.SaveProject();
            if (io.KeyCtrl && io.KeyShift && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.R)) StoneEngine.Script.Scripts.Reload(); // 热重载（预览中也有用）

            // F5 = 构建并启动独立游戏进程；F6 = 进程内视口预览（快速调试）。
            // 两者互不替代：外部进程解决编辑/运行数据隔离，视口预览保留即时调参与存档测试。
            if (ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.F5))
            {
                if (io.KeyShift) _app.StopGame();
                else _app.RunGame();
            }
            if (ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.F6))
            {
                if (io.KeyShift) _app.StopPlay();
                else _app.TogglePlay();
            }

            // —— 场景标签（P0）：Ctrl+W 关当前标签 / Ctrl+Tab 切下一个 / Alt+1 回入口 ——
            if (!typing)
            {
                if (io.KeyCtrl && !io.KeyAlt && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.W))
                {
                    if (_app.ActiveTab is { } activeTab) _app.CloseTab(activeTab);
                }
                if (io.KeyCtrl && !io.KeyAlt && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Tab))
                {
                    var nextTab = _app.NextTab(io.KeyShift ? -1 : 1);
                    if (nextTab != null) _app.ActivateTab(nextTab);
                }
                if (io.KeyAlt && !io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Home))
                {
                    var entryTab = _app.Tabs.FirstOrDefault(t => t.IsPinned);
                    if (entryTab != null) { _app.ActivateTab(entryTab); }
                }
            }

            // —— 视口预览时抑制：这些会改动编辑器文档/选择，而键盘此刻归游戏 ——
            //    （否则在游戏里按 Delete/F 会顺手改掉编辑器场景 —— 输入穿透的另一半）
            if (!previewing)
            {
                // Ctrl+Shift+N = 新建项目向导（与菜单标签一致）；Ctrl+N（不带 Shift）= 新建场景。
                // 旧实现 Ctrl+N 未排除 Shift ⇒ 编辑器里按 Ctrl+Shift+N 会误触「新建场景」。
                if (io.KeyCtrl && io.KeyShift && !io.KeyAlt && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.N))
                {
                    if (!typing) _app.NewProject();
                }
                else if (io.KeyCtrl && !io.KeyShift && !io.KeyAlt && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.N))
                {
                    _app.NewScene();
                }

                // ★ GUI 控件编辑模式：撤销/重做/删除/复制粘贴整块改走控件会话
                //   （否则 Delete 会把 GUIDesktop 节点删了，Ctrl+Z 撤销的是场景文档）。
                var guiSession = _app.GuiEditMode ? _app.ActiveGuiSession : null;
                if (guiSession != null)
                {
                    if (io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.S)) guiSession.Save();
                    if (!_app.IsPlaying && !typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Z)) guiSession.Undo();
                    if (!_app.IsPlaying && !typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Y)) guiSession.Redo();
                    if (!typing && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Delete)) guiSession.DeleteSelected();
                    if (!typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.C)) guiSession.CopySelection();
                    if (!typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.V)) guiSession.Paste();
                    if (!typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.A)) guiSession.SelectAll();
                    if (!typing && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Escape, false)) guiSession.ClearSelection();
                }
                else
                {
                    // ★ 画布内容编辑作用域：Delete/Ctrl+C/V/X/A/Esc 全部归图元会话。
                    //   以前这里没有分支 ⇒ 画布态按 Delete 会把整个 CanvasNode 删掉（实测故障）。
                    var canvasSession = _app.Scope.IsCanvasContent ? _app.ActiveCanvasSession : null;
                    if (canvasSession != null)
                    {
                        if (!_app.IsPlaying && !typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Z)) _app.Commands.Undo();
                        if (!_app.IsPlaying && !typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Y)) _app.Commands.Redo();
                        if (!typing && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Delete)) canvasSession.RemoveSelectedShapes();
                        if (!typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.C)) canvasSession.CopySelection();
                        if (!typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.V)) canvasSession.PasteClipboard();
                        if (!typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.X)) canvasSession.CutSelection();
                        if (!typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.D)) canvasSession.DuplicateSelection();
                        if (!typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.A)) canvasSession.SelectAllInLayer();
                        if (!typing && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Escape, false)) canvasSession.ClearSelection();
                    }
                    else
                    {
                        if (!_app.IsPlaying && !typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Z)) _app.Commands.Undo();
                        if (!_app.IsPlaying && !typing && io.KeyCtrl && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Y)) _app.Commands.Redo();
                        if (!typing && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Delete)) _app.DeleteSelected();
                        if (!typing && ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.F)) _app.FocusSelected();
                    }
                }
            }
        }

        /// <summary>网格颜色预设项（「视图 → 网格颜色」）。</summary>
        private void GridColorPreset(string label, uint rgb)
        {
            bool selected = _flags.GridColorRgb == rgb;
            if (ImGuiNET.ImGui.MenuItem(label, "", selected)) _flags.GridColorRgb = rgb;
        }

        /// <summary>
        /// 主菜单栏：按「文件 / 编辑 / 资产 / 视图 / 项目 / 运行 / 帮助」分类。
        /// <para>
        /// 分类原则（每类只放同一语义的动作，重复入口只保留一处）：
        /// <list type="bullet">
        /// <item><b>文件</b>：工程与场景文件的打开/保存/子场景结构；</item>
        /// <item><b>编辑</b>：撤销/重做与当前上下文（GUI 控件 / 画布 / 场景节点）的增删复制；</item>
        /// <item><b>资产</b>：所有内容产物的新建/合并/修复/热重载（都落到 Content）；</item>
        /// <item><b>视图</b>：面板显隐、视口叠加、网格、聚焦 —— 纯显示状态，不改数据；</item>
        /// <item><b>项目</b>：工程级配置（运行/引擎设置）与外部工具打开；</item>
        /// <item><b>运行</b>：F5 独立进程 / F6 进程内预览。</item>
        /// </list>
        /// 「保存工程」只在文件菜单、「存档测试」只在视图菜单（旧版两处重复已删）。
        /// </para>
        /// </summary>
        private void DrawMainMenuBar()
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.MenuBarBg, EditorUiTheme.Surface);
            if (!ImGuiNET.ImGui.BeginMainMenuBar())
            {
                ImGuiNET.ImGui.PopStyleColor();
                return;
            }
            // 运行态遮罩要让开菜单栏（否则菜单项/下拉被半透明黑压住）；高度由本处实测，不靠常量猜。
            _app.MenuBarHeight = (int)ImGuiNET.ImGui.GetWindowHeight();

            // 品牌区：强调色竖条 + STONE ENGINE；不做说明性副标题。
            ImDrawListPtr dl = ImGuiNET.ImGui.GetWindowDrawList();
            System.Numerics.Vector2 brandPos = ImGuiNET.ImGui.GetCursorScreenPos();
            float brandH = ImGuiNET.ImGui.GetFrameHeight();
            dl.AddRectFilled(new System.Numerics.Vector2(brandPos.X, brandPos.Y + 3f),
                new System.Numerics.Vector2(brandPos.X + 3f, brandPos.Y + brandH - 3f),
                ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Accent), 2f);
            ImGuiNET.ImGui.Dummy(new System.Numerics.Vector2(10f, 0f));
            ImGuiNET.ImGui.SameLine(0f, 0f);
            ImGuiNET.ImGui.TextColored(EditorUiTheme.Text, "STONE ENGINE");
            ImGuiNET.ImGui.SameLine(0f, 12f);
            ImGuiNET.ImGui.TextDisabled("|");
            ImGuiNET.ImGui.SameLine(0f, 6f);

            DrawFileMenu();

            DrawEditMenu();

            DrawAssetMenu();

            DrawViewMenu();

            DrawProjectMenu();

            DrawRunMenu();

            DrawHelpMenu();

            ImGuiNET.ImGui.EndMainMenuBar();
            ImGuiNET.ImGui.PopStyleColor();
        }

        /// <summary>
        /// 「文件」：工程与场景的文件级动作。
        /// <para>
        /// 「保存工程」是<b>全量落盘</b>的唯一入口（场景/瓦片/界面资产/后处理/图层/枚举/编辑器状态/窗口布局），
        /// 因此不在其它菜单重复出现。
        /// </para>
        /// </summary>
                private void DrawFileMenu()
        {
            if (!ImGuiNET.ImGui.BeginMenu("文件")) return;
            try
            {
                // ★ 2026-12-13 菜单整合：所有「新建 xxx」收进二级菜单（新建 → 具体类型），
                //   顶层只留"打开 / 保存 / 场景 / 标签 / 退出"五组，避免一屏十几个"新建…"。
                if (ImGuiNET.ImGui.BeginMenu("新建"))
                {
                    if (ImGuiNET.ImGui.MenuItem("工程…", "Ctrl+Shift+N", false, !_app.IsPlaying && !_app.IsPlayBuilding)) _app.NewProject();
                    if (ImGuiNET.ImGui.MenuItem("场景…", "Ctrl+N")) _app.NewScene();
                    if (ImGuiNET.ImGui.MenuItem("子场景…", "", false, _app.Workspace != null)) _app.CreateAndAddSubScene();
                    ImGuiNET.ImGui.EndMenu();
                }
                if (ImGuiNET.ImGui.MenuItem("打开工程…", "Ctrl+O")) _app.OpenProject();
                ImGuiNET.ImGui.Separator();
                // ★ 运行期禁用保存（视口预览/独立运行都不写盘）：UI 直接锁死，
                //   不让用户去"点一下看会不会写盘"——底层闸门保留作双保险。
                if (ImGuiNET.ImGui.MenuItem("保存工程", "Ctrl+Alt+P", false, _app.Project != null && !_app.IsPlaying)) _app.SaveProject();
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("保存全部编辑数据：所有场景、瓦片、界面资产、后处理/图层/枚举、编辑器状态与窗口布局。");
                if (ImGuiNET.ImGui.MenuItem("保存全部场景", "Ctrl+Alt+S", false, _app.Workspace != null && !_app.IsPlaying)) _app.SaveAllScenes();
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("打开场景…")) _app.OpenSceneDialog();
                if (ImGuiNET.ImGui.MenuItem("保存场景", "Ctrl+S", false, _app.Document != null && !_app.IsPlaying)) _app.SaveScene();
                if (ImGuiNET.ImGui.MenuItem("场景另存为…", "Ctrl+Shift+S", false, _app.Document != null && !_app.IsPlaying)) _app.SaveSceneAs();
                ImGuiNET.ImGui.Separator();
                // —— 场景标签（P0）——
                if (ImGuiNET.ImGui.MenuItem("关闭当前标签", "Ctrl+W", false, _app.ActiveTab is { IsPinned: false }))
                {
                    _app.CloseTab(_app.ActiveTab!);
                }
                if (ImGuiNET.ImGui.MenuItem("关闭其它标签", "", false, _app.Tabs.Count(t => !t.IsPinned) > 1))
                {
                    if (_app.ActiveTab is { } keepTab) _app.CloseOtherTabs(keepTab);
                }
                if (ImGuiNET.ImGui.MenuItem("下一个标签", "Ctrl+Tab", false, _app.Tabs.Count > 1))
                {
                    var nextTab = _app.NextTab();
                    if (nextTab != null) _app.ActivateTab(nextTab);
                }
                if (ImGuiNET.ImGui.MenuItem("回到入口场景", "Alt+1", false, _app.Tabs.Any(t => t.IsPinned)))
                {
                    var entryTab = _app.Tabs.FirstOrDefault(t => t.IsPinned);
                    if (entryTab != null) _app.ActivateTab(entryTab);
                }
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("添加已有场景为子场景…", "", false, _app.Workspace != null)) _app.AddExistingSubScene();
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("退出")) { if (_app.ConfirmExit()) _app.Exit(); }
            }
            finally { ImGuiNET.ImGui.EndMenu(); }
        }

        /// <summary>「编辑」：撤销/重做 + 当前编辑上下文的增删复制（GUI 控件优先于场景节点）。</summary>
        private void DrawEditMenu()
        {
            if (!ImGuiNET.ImGui.BeginMenu("编辑")) return;
            try
            {
                var guiSession = _app.GuiEditMode ? _app.ActiveGuiSession : null;
                // 运行期锁定撤销/重做：命令会直接改设计文档，绕过运行期"只写 live 节点"的保护。
                bool canUndo = !_app.IsPlaying && (guiSession?.CanUndo ?? _app.Commands.CanUndo);
                bool canRedo = !_app.IsPlaying && (guiSession?.CanRedo ?? _app.Commands.CanRedo);
                // 标题区分作用域：GUI 编辑时撤销的是控件树，不是场景文档。
                string undoLabel = guiSession != null ? "撤销（控件）" : "撤销";
                string redoLabel = guiSession != null ? "重做（控件）" : "重做";
                if (ImGuiNET.ImGui.MenuItem(undoLabel, "Ctrl+Z", false, canUndo))
                {
                    if (guiSession != null) guiSession.Undo(); else _app.Commands.Undo();
                }
                if (ImGuiNET.ImGui.MenuItem(redoLabel, "Ctrl+Y", false, canRedo))
                {
                    if (guiSession != null) guiSession.Redo(); else _app.Commands.Redo();
                }
                ImGuiNET.ImGui.Separator();
                if (guiSession != null)
                {
                    if (ImGuiNET.ImGui.MenuItem("删除控件", "Del", false, guiSession.Selection.Count > 0))
                        guiSession.DeleteSelected();
                    if (ImGuiNET.ImGui.MenuItem("复制控件", "Ctrl+C", false, guiSession.Selection.Count > 0))
                        guiSession.CopySelection();
                    if (ImGuiNET.ImGui.MenuItem("粘贴控件", "Ctrl+V", false, guiSession.HasClipboard))
                        guiSession.Paste();
                    if (ImGuiNET.ImGui.MenuItem("全选控件", "Ctrl+A")) guiSession.SelectAll();
                    ImGuiNET.ImGui.Separator();
                    if (ImGuiNET.ImGui.MenuItem("保存 GUI 资产", "Ctrl+S", false, guiSession.Dirty))
                        guiSession.Save();
                }
                else
                {
                    if (ImGuiNET.ImGui.MenuItem("删除节点", "Del", false, _app.SelectedNodeGuid != null)) _app.DeleteSelected();
                }
            }
            finally { ImGuiNET.ImGui.EndMenu(); }
        }

        /// <summary>
        /// 「资产」：所有内容产物的新建 / 合并 / 修复 / 热重载。
        /// <para>
        /// 原「项目 → 新建」子菜单与散落的资产工具集中到此处 —— 它们都写 Content，与工程配置无关。
        /// 旧版「新建 → 粒子发射器」与「粒子编辑器…」语义重叠，合并为单入口「粒子发射器…」
        /// （面板内自带「+ 空白」新建按钮）。
        /// </para>
        /// </summary>
                private void DrawAssetMenu()
        {
            if (!ImGuiNET.ImGui.BeginMenu("资产")) return;
            try
            {
                bool canNewProjectAsset = _app.Project != null;
                bool hasNode = _app.SelectedNodeGuid != null;
                // ★ 2026-12-13 菜单整合：「新建 xxx…」全部收进「新建 →」二级菜单，
                //   顶层只留「新建 / 工具 / 维护」三组；不再一排十几个"新建"。
                if (ImGuiNET.ImGui.BeginMenu("新建"))
                {
                    if (ImGuiNET.ImGui.MenuItem("脚本…", "", false, canNewProjectAsset))
                    {
                        _newScriptName = ""; // 重置类名缓冲
                        _newScriptPopupRequested = true; // 菜单内 OpenPopup 会随菜单关闭被清，延到根作用域打开
                    }
                    if (ImGuiNET.ImGui.MenuItem("脚本模板…", "", false, canNewProjectAsset))
                    {
                        OpenScriptTemplateDialog((StoneEngine.Editor.EditorApp.ScriptCreationKind)_newScriptKindIndex);
                    }
                    if (ImGuiNET.ImGui.MenuItem("动画状态机…", "", false, canNewProjectAsset))
                        RequestNewStateMachineAsset();
                    if (ImGuiNET.ImGui.MenuItem("骨骼状态机…", "", false, canNewProjectAsset))
                        RequestNewSkeletalStateMachineAsset();
                    if (ImGuiNET.ImGui.MenuItem("AI 导航网格…", "", false, canNewProjectAsset))
                    {
                        _flags.ShowAIWorkbench = true;
                        _aiWorkbench.NewNavGridAsset();
                    }
                    if (ImGuiNET.ImGui.MenuItem("AI 状态机…", "", false, canNewProjectAsset))
                    {
                        _flags.ShowAIWorkbench = true;
                        _aiWorkbench.NewStateMachineAsset();
                    }
                    if (ImGuiNET.ImGui.MenuItem("动画…", "", false, canNewProjectAsset))
                    {
                        _picker.Open("创建动画 - 选择源图集", _app.Catalog.Sepas,
                            pick => OpenNewAnimFromSepa(pick.Uri), "导入区域为帧…",
                            "（Content 内没有 .sepa——先用「资产 → 新建 → 图集」分割一张纹理）");
                    }
                    if (ImGuiNET.ImGui.MenuItem("分割图集…", "", false, canNewProjectAsset))
                    {
                        _picker.Open("创建图集 - 选择源纹理", _app.Catalog.Textures,
                            pick => OpenAtlasSplitter(pick.Uri), "分割该纹理…",
                            "（Content 内没有纹理——先导入 png/jpg 或刷新资产目录）");
                    }
                    if (ImGuiNET.ImGui.MenuItem("GUI 控件树…", "", false, canNewProjectAsset))
                        NewGuiAsset();
                    if (ImGuiNET.ImGui.MenuItem("组合控件…", "", false, canNewProjectAsset))
                        RequestCreateCompositeControlDialog();
                    ImGuiNET.ImGui.EndMenu();
                }
                // P4：Spine 导入（JSON 或 4.2 二进制 .skel；进程调用 tools/StoneEngine.SpineImport；失败/缺工具 → toast+日志，不崩）
                if (ImGuiNET.ImGui.MenuItem("导入 Spine 数据…", "", false, canNewProjectAsset))
                    ShowSpineImportDialog();
                // P4：只读骨骼预览（.skel/.skelb；不保存关键帧）
                if (ImGuiNET.ImGui.MenuItem("骨骼预览…", "", false, canNewProjectAsset))
                {
                    _picker.Open("骨骼预览 - 选择骨骼资产", _app.Catalog.Skeletons,
                        pick => OpenSkeletonViewer(pick.Uri), "预览该骨骼…",
                        "（Content 内没有 .skel/.skelb——先用「资产 → 导入 Spine 数据…」或导入夹具）");
                }
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("粒子发射器…", "", false, hasNode))
                    _particleEditor.Open();
                if (ImGuiNET.ImGui.MenuItem("合并图集…", "", false, canNewProjectAsset))
                    _atlasMerge.IsOpen = true;
                int compositeIssues = _app.CompositeReferenceIssueCount;
                string repairLabel = compositeIssues > 0
                    ? $"修复组合控件引用（{compositeIssues}）…"
                    : "修复组合控件引用…";
                if (ImGuiNET.ImGui.MenuItem(repairLabel, "", false, canNewProjectAsset))
                    CompositeReferenceDialog.Request(_app);
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("重新加载脚本", "Ctrl+Shift+R", false, StoneEngine.Script.Scripts.IsInitialized))
                    StoneEngine.Script.Scripts.Reload();
            }
            finally { ImGuiNET.ImGui.EndMenu(); }
        }

        /// <summary>「视图」：面板显隐 / 视口叠加 / 网格 / 聚焦 —— 只改显示状态，不写资产。</summary>
        private void DrawViewMenu()
        {
            if (!ImGuiNET.ImGui.BeginMenu("视图")) return;
            try
            {
                // 常用面板直接列（顺序按使用频率），调试/配置类面板集中在第二个分组。
                ImGuiNET.ImGui.MenuItem("层级", "", ref _flags.ShowHierarchy);
                ImGuiNET.ImGui.MenuItem("场景", "", ref _flags.ShowScenePanel);
                ImGuiNET.ImGui.MenuItem("检查器", "", ref _flags.ShowInspector);
                ImGuiNET.ImGui.MenuItem("内容", "", ref _flags.ShowContentView);
                ImGuiNET.ImGui.MenuItem("项目文件", "", ref _flags.ShowProjectBrowser);
                ImGuiNET.ImGui.MenuItem("控制台", "", ref _flags.ShowConsole);
                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.MenuItem("存档测试", "", ref _flags.ShowSavePanel);
                ImGuiNET.ImGui.MenuItem("图层管理", "", ref _flags.ShowLayerManager);
                ImGuiNET.ImGui.MenuItem("自定义枚举", "", ref _flags.ShowEnumOptions);
                ImGuiNET.ImGui.MenuItem("后处理", "", ref _flags.ShowPostProcessing);
                ImGuiNET.ImGui.MenuItem("性能", "", ref _flags.ShowProfiler);
                ImGuiNET.ImGui.MenuItem("主题编辑器", "", ref _flags.ShowThemeEditor);
                if (ImGuiNET.ImGui.MenuItem("AI 工作台", "", ref _flags.ShowAIWorkbench))
                {
                    if (_flags.ShowAIWorkbench) OpenAIWorkbench();
                    else _aiWorkbench.Close();
                }
                ImGuiNET.ImGui.Separator();

                if (ImGuiNET.ImGui.BeginMenu("网格"))
                {
                    // ★ 瓦片编辑模式会自动隐藏背景网格（避免与瓦片网格打架）。
                    ImGuiNET.ImGui.MenuItem("背景网格", "", ref _flags.ShowGrid);
                    ImGuiNET.ImGui.MenuItem("瓦片网格", "", ref _flags.ShowTileGrid);
                    if (ImGuiNET.ImGui.BeginMenu("网格颜色"))
                    {
                        GridColorPreset("灰（默认）", 0xFFFFFF);
                        GridColorPreset("蓝", 0x8FC7FF);
                        GridColorPreset("绿", 0x9BE89B);
                        GridColorPreset("红", 0xFF9B9B);
                        GridColorPreset("紫", 0xC9A6FF);
                        ImGuiNET.ImGui.Separator();
                        var rgb = new System.Numerics.Vector4(
                            ((_flags.GridColorRgb >> 16) & 0xFF) / 255f,
                            ((_flags.GridColorRgb >> 8) & 0xFF) / 255f,
                            (_flags.GridColorRgb & 0xFF) / 255f, 1f);
                        if (ImGuiNET.ImGui.ColorEdit4("自定义", ref rgb,
                                ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.NoInputs))
                        {
                            _flags.GridColorRgb = ((uint)(rgb.X * 255f) << 16)
                                | ((uint)(rgb.Y * 255f) << 8) | (uint)(rgb.Z * 255f);
                        }
                        ImGuiNET.ImGui.EndMenu();
                    }
                    ImGuiNET.ImGui.EndMenu();
                }
                // 节点选择：顺序只看「图层绘制顺序 → 对象 Order」，与层级面板顺序无关。
                if (ImGuiNET.ImGui.MenuItem("选择穿透", "", ref _flags.SelectionPenetrate))
                {
                    // 开关即时生效；状态随工程保存。关闭时顺手收起已打开的候选列表。
                    if (!_flags.SelectionPenetrate) _app.CloseSelectionPicker();
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("开启后：点击处命中多个节点时，在鼠标旁列出全部节点供选择");
                if (ImGuiNET.ImGui.BeginMenu("选择顺序"))
                {
                    bool descending = _flags.SelectionOrder == StoneEngine.Editor.SceneViewport.SelectionOrderDirection.Descending;
                    if (ImGuiNET.ImGui.MenuItem("倒序", "", descending))
                        _flags.SelectionOrder = StoneEngine.Editor.SceneViewport.SelectionOrderDirection.Descending;
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip("高层 / 高 Order 优先（默认，与画面最上层一致）");
                    if (ImGuiNET.ImGui.MenuItem("正序", "", !descending))
                        _flags.SelectionOrder = StoneEngine.Editor.SceneViewport.SelectionOrderDirection.Ascending;
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip("低层 / 低 Order 优先");
                    ImGuiNET.ImGui.EndMenu();
                }
                if (ImGuiNET.ImGui.BeginMenu("视口叠加"))
                {
                    ImGuiNET.ImGui.MenuItem("碰撞体", "", ref _flags.ShowPhysicsDebug);
                    ImGuiNET.ImGui.MenuItem("触发器范围", "", ref _flags.ShowTriggerOverlay);
                    ImGuiNET.ImGui.MenuItem("光照范围", "", ref _flags.ShowLightOverlay);
                    ImGuiNET.ImGui.MenuItem("粒子发射器边界", "", ref _flags.ShowParticleBounds);
                    ImGuiNET.ImGui.MenuItem("UI 布局诊断 HUD", "", ref _flags.ShowGuiDebugHud);
                    ImGuiNET.ImGui.MenuItem("所有相机视锥", "", ref _flags.ShowCameraFrustum);
                    ImGuiNET.ImGui.MenuItem("音频监听器", "", ref _flags.ShowAudioListener);
                    ImGuiNET.ImGui.MenuItem("AI 调试", "", ref _flags.ShowAIDebug);
                    // P4：骨骼调试叠加（SkeletalDebugDraw 接入 Editor 视口；只读姿态，仅编辑态视口）
                    ImGuiNET.ImGui.MenuItem("骨骼调试", "", ref _flags.ShowSkeletonDebug);
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip("P4 骨骼调试叠加（只读）：骨骼层级 / 关节 / 骨骼轴 / 网格线框 / IK 目标 / Path 控制点 / 包围盒。\n仅编辑态视口（F6 运行态不叠加）；颜色与图层见 SkeletalDebugOptions。");
                    if (ImGuiNET.ImGui.BeginMenu("骨骼调试范围"))
                    {
                        if (ImGuiNET.ImGui.MenuItem("仅选中节点", "", !_flags.ShowSkeletonDebugAll)) _flags.ShowSkeletonDebugAll = false;
                        if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip("只画当前选中节点上的 SkeletonRenderer（无选中/无骨架则不画）。");
                        if (ImGuiNET.ImGui.MenuItem("全部骨架", "", _flags.ShowSkeletonDebugAll)) _flags.ShowSkeletonDebugAll = true;
                        if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip("画场景内全部已绑定的 SkeletonRenderer。");
                        ImGuiNET.ImGui.EndMenu();
                    }
                    if (ImGuiNET.ImGui.BeginMenu("骨骼调试图层"))
                    {
                        DrawSkeletonDebugLayerMenu();
                        ImGuiNET.ImGui.EndMenu();
                    }
                    ImGuiNET.ImGui.Separator();
                    ImGuiNET.ImGui.MenuItem("画布边界", "", ref _flags.ShowCanvasOverlay);
                    ImGuiNET.ImGui.MenuItem("画布图元轮廓", "", ref _flags.ShowCanvasShapeOutlines);
                    ImGuiNET.ImGui.EndMenu();
                }
                if (ImGuiNET.ImGui.BeginMenu("GUI 编辑"))
                {
                    ImGuiNET.ImGui.MenuItem("未选中 GUIDesktop 时隐藏界面", "", ref _flags.GuiHideWhenNotSelected);
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip("默认开启：避免全屏 UI 挡住场景编辑/调试；F6 预览始终显示。");
                    ImGuiNET.ImGui.MenuItem("显示设计框", "", ref _flags.GuiShowDesignFrame);
                    ImGuiNET.ImGui.MenuItem("显示控件轮廓", "", ref _flags.GuiShowControlOutlines);
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip("默认关闭：只有选中/悬停的控件才画工作区轮廓，避免满屏框线压住预览。");
                    ImGuiNET.ImGui.MenuItem("选中 GUIDesktop 时关闭背景网格", "", ref _flags.GuiHideGridOnGui);
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip("默认开启：进入 GUI 编辑时隐藏背景网格，避免网格干扰界面排版（可随时关闭）。");
                    ImGuiNET.ImGui.MenuItem("拖动/缩放吸附网格", "", ref _flags.GuiSnapEnabled);
                    ImGuiNET.ImGui.MenuItem("控件列表", "", ref _flags.ShowGuiToolbox);
                    ImGuiNET.ImGui.EndMenu();
                }
                bool msdfOn = StoneEngine.GUI.GuiFonts.MsdfFont != null;
                if (ImGuiNET.ImGui.MenuItem("MSDF 文本", "", ref msdfOn))
                {
                    if (!_app.ToggleMsdfUi(msdfOn) && msdfOn)
                        Console.Error.WriteLine("[MSDF-UI] 找不到图集 tools/msdf-assets/SourceHanSansSC.json");
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("距离场字体：任意缩放锐利（几何与位图一致；cap 高度略高 6%）\n图集：tools/msdf-assets（用 tools/gen-msdf-font.ps1 重新生成）");                if (ImGuiNET.ImGui.MenuItem("重新生成 MSDF 子集", "", false, _app.Project != null))
                {
                    string? err = StoneEngine.Editor.Play.MsdfSubsetService.Regenerate(_app.Project!);
                    if (err == null)
                    {
                        // 重新加载（若已启用 MSDF，让新图集立即生效）
                        if (StoneEngine.GUI.GuiFonts.MsdfFont != null) _app.ToggleMsdfUi(true);
                        Console.WriteLine("[MSDF] 子集图集已重新生成");
                    }
                    else Console.Error.WriteLine("[MSDF] 子集生成失败：" + err);
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("生成 MSDF 图集…");                if (ImGuiNET.ImGui.BeginMenu("界面缩放"))
                {
                    float currentUiScale = (_app.ImGui as StoneEngine.ImGui.ImGuiSystem)?.UiScale ?? 1f;
                    foreach (float scaleOption in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
                    {
                        bool selected = MathF.Abs(currentUiScale - scaleOption) < 0.01f;
                        string label = $"{(int)MathF.Round(scaleOption * 100f)}%%##uiscale_{scaleOption}";
                        if (ImGuiNET.ImGui.MenuItem(label, "", selected))
                            (_app.ImGui as StoneEngine.ImGui.ImGuiSystem)!.UiScale = scaleOption;
                    }
                    ImGuiNET.ImGui.EndMenu();
                }                if (ImGuiNET.ImGui.BeginMenu("视图预设"))
                {
                    if (ImGuiNET.ImGui.MenuItem("关卡")) ApplyViewPreset(0);
                    if (ImGuiNET.ImGui.MenuItem("光照")) ApplyViewPreset(1);
                    if (ImGuiNET.ImGui.MenuItem("UI")) ApplyViewPreset(2);
                    if (ImGuiNET.ImGui.MenuItem("调试")) ApplyViewPreset(3);
                    ImGuiNET.ImGui.EndMenu();
                }                bool inactiveRepaint = _app.InactiveRepaintEnabled;
                if (ImGuiNET.ImGui.MenuItem("失焦续帧", "", ref inactiveRepaint))
                    _app.InactiveRepaintEnabled = inactiveRepaint;
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("默认开启：窗口失焦时仍以 ~10fps 出帧，面板/日志/动画不冻结（关掉更省电）。");
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("聚焦选中", "F", false, _app.SelectedNodeGuid != null)) _app.FocusSelected();
            }
            finally { ImGuiNET.ImGui.EndMenu(); }
        }

        /// <summary>「项目」：工程级配置（运行/引擎设置）与外部工具打开。面板开关不在这里（见「视图」）。</summary>
        /// <summary>
        /// 视图预设：一键切换叠加层组合（只改显示开关，不写场景/资产）。
        /// 0=关卡（只留网格）、1=光照、2=UI 编辑、3=调试（全开）。
        /// </summary>
        private void ApplyViewPreset(int preset)
        {
            switch (preset)
            {
                case 0:   // 关卡
                    _flags.ShowGrid = true;
                    _flags.ShowPhysicsDebug = false;
                    _flags.ShowTriggerOverlay = false;
                    _flags.ShowLightOverlay = false;
                    _flags.ShowParticleBounds = false;
                    _flags.ShowCameraFrustum = false;
                    _flags.ShowAudioListener = false;
                    _flags.ShowGuiDebugHud = false;
                    _flags.ShowAIDebug = false;
                    _flags.ShowSkeletonDebug = false;
                    break;
                case 1:   // 光照
                    _flags.ShowGrid = false;
                    _flags.ShowLightOverlay = true;
                    _flags.ShowPhysicsDebug = false;
                    _flags.ShowTriggerOverlay = false;
                    _flags.ShowParticleBounds = false;
                    _flags.ShowCameraFrustum = false;
                    _flags.ShowAudioListener = false;
                    _flags.ShowGuiDebugHud = false;
                    _flags.ShowAIDebug = false;
                    _flags.ShowSkeletonDebug = false;
                    break;
                case 2:   // UI 编辑
                    _flags.ShowGrid = false;
                    _flags.GuiShowDesignFrame = true;
                    _flags.GuiShowControlOutlines = true;
                    _flags.ShowGuiDebugHud = true;
                    _flags.ShowPhysicsDebug = false;
                    _flags.ShowTriggerOverlay = false;
                    _flags.ShowLightOverlay = false;
                    _flags.ShowParticleBounds = false;
                    _flags.ShowCameraFrustum = false;
                    _flags.ShowAIDebug = false;
                    _flags.ShowSkeletonDebug = false;
                    break;
                default:  // 调试
                    _flags.ShowGrid = true;
                    _flags.ShowPhysicsDebug = true;
                    _flags.ShowTriggerOverlay = true;
                    _flags.ShowLightOverlay = true;
                    _flags.ShowParticleBounds = true;
                    _flags.ShowCameraFrustum = true;
                    _flags.ShowAudioListener = true;
                    _flags.ShowGuiDebugHud = false;
                    _flags.ShowAIDebug = true;
                    _flags.ShowSkeletonDebug = true;
                    _flags.ShowSkeletonDebugAll = true;
                    break;
            }
        }

        /// <summary>P4 骨骼调试图层位掩码子菜单（只改显示开关；不改骨架/资产）。</summary>
        private static readonly (StoneEngine.Skeletal.SkeletalDebugLayer Layer, string Label)[] SkeletonDebugLayerItems =
        {
            (StoneEngine.Skeletal.SkeletalDebugLayer.Bones, "骨骼层级连线"),
            (StoneEngine.Skeletal.SkeletalDebugLayer.Joints, "关节十字"),
            (StoneEngine.Skeletal.SkeletalDebugLayer.BoneAxes, "骨骼轴"),
            (StoneEngine.Skeletal.SkeletalDebugLayer.MeshWireframe, "网格线框"),
            (StoneEngine.Skeletal.SkeletalDebugLayer.IkTargets, "IK 目标"),
            (StoneEngine.Skeletal.SkeletalDebugLayer.PathControls, "Path 控制点"),
            (StoneEngine.Skeletal.SkeletalDebugLayer.BoundingBoxes, "包围盒边框"),
        };

        private void DrawSkeletonDebugLayerMenu()
        {
            StoneEngine.Skeletal.SkeletalDebugLayer layers = _flags.SkeletonDebugLayers;
            foreach (var item in SkeletonDebugLayerItems)
            {
                bool on = (layers & item.Layer) != 0;
                if (ImGuiNET.ImGui.MenuItem(item.Label, "", ref on))
                    layers = on ? layers | item.Layer : layers & ~item.Layer;
            }
            ImGuiNET.ImGui.Separator();
            bool setAll = ImGuiNET.ImGui.MenuItem("全部图层", "", layers == StoneEngine.Skeletal.SkeletalDebugLayer.All);
            bool setNone = ImGuiNET.ImGui.MenuItem("清空图层", "", layers == StoneEngine.Skeletal.SkeletalDebugLayer.None);
            if (setAll) layers = StoneEngine.Skeletal.SkeletalDebugLayer.All;
            if (setNone) layers = StoneEngine.Skeletal.SkeletalDebugLayer.None;
            _flags.SkeletonDebugLayers = layers & StoneEngine.Skeletal.SkeletalDebugLayer.All;
        }

        private void DrawProjectMenu()
        {
            if (!ImGuiNET.ImGui.BeginMenu("项目")) return;
            try
            {
                bool hasProject = _app.Project != null;
                if (ImGuiNET.ImGui.MenuItem("运行设置…", "", false, hasProject)) _flags.ShowProjectSettings = true;
                if (ImGuiNET.ImGui.MenuItem("引擎设置…", "", false, hasProject)) _flags.ShowEngineSettings = true;
                if (ImGuiNET.ImGui.MenuItem("引擎功能模块…", "", false,
                        hasProject && !_app.IsPlaying && !_app.IsPlayBuilding))
                {
                    RequestProjectModulesDialog();
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("选择当前工程接入的引擎功能模块（影响脚本引用与游戏构建输出）。");
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("打开游戏输出目录", "", false, hasProject)) _app.OpenGameOutputDirectory();
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("在 Visual Studio Code 中打开", "", false, hasProject)) _app.OpenInVisualStudioCode();
                if (ImGuiNET.ImGui.MenuItem("在 Visual Studio 中打开", "", false, hasProject)) _app.OpenInVisualStudio();
            }
            finally { ImGuiNET.ImGui.EndMenu(); }
        }

        /// <summary>「运行」：F5 独立进程（构建+启动）/ F6 进程内视口预览 —— 两种模式互不替代。</summary>
        private void DrawRunMenu()
        {
            if (!ImGuiNET.ImGui.BeginMenu("运行")) return;
            try
            {
                if (ImGuiNET.ImGui.MenuItem("运行游戏", "F5", false,
                        _app.Project != null && !_app.IsPlayBuilding)) _app.RunGame();
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("构建当前工程并启动独立游戏进程（编辑器数据与运行时隔离）。");
                if (ImGuiNET.ImGui.MenuItem("停止游戏", "Shift+F5", false,
                        _app.IsGameRunning || _app.IsPlayBuilding)) _app.StopGame();
                ImGuiNET.ImGui.Separator();
                if (ImGuiNET.ImGui.MenuItem("视口预览", "F6", false,
                        !_app.IsPlaying && _app.Document != null)) _app.TogglePlay();
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("在编辑器视口内直接运行场景（调参/存档测试用，不构建）。");
                bool playUseEditorCamera = _app.PlayUseEditorCamera;
                if (ImGuiNET.ImGui.MenuItem("视口预览使用编辑器相机作主相机", "", ref playUseEditorCamera))
                    _app.PlayUseEditorCamera = playUseEditorCamera;
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("开启后视口预览（F6）运行时以编辑器自由相机作为主相机：\n可在运行中用滚轮缩放、中键平移自由观察结果；关闭则使用场景主相机。");
                if (ImGuiNET.ImGui.MenuItem("停止视口预览", "Shift+F6", false, _app.IsPlaying)) _app.StopPlay();
            }
            finally { ImGuiNET.ImGui.EndMenu(); }
        }

        /// <summary>「帮助」：欢迎/关于面板。</summary>
        private void DrawHelpMenu()
        {
            if (!ImGuiNET.ImGui.BeginMenu("帮助")) return;
            try
            {
                ImGuiNET.ImGui.MenuItem("欢迎/关于", "", ref _flags.ShowWelcome);
            }
            finally { ImGuiNET.ImGui.EndMenu(); }
        }

        private void DrawWelcome()
        {
            if (!_flags.ShowWelcome) return;
            // 默认停靠布局下，欢迎窗首次出现时进入底部 tabs（作为非活动 Tab），避免浮窗盖住视口；
            // 已有用户布局时不干预。
            if (!_defaultDockWelcomeDockRequested)
            {
                _defaultDockWelcomeDockRequested = true;
                TryDockIntoDefaultBottom();
            }
            // ★ ImGui 铁律：Begin 无论返回 true/false 都必须配对 End——
            //   停靠折叠成非活动 Tab 时 Begin 返回 false，若跳过 End 会导致
            //   窗口栈损坏（TabBar 错乱 + "Missing EndChild()" 断言）
            bool open = _flags.ShowWelcome;
            if (!ImGuiNET.ImGui.Begin("StoneEngine Editor", ref open))
            {
                if (!open) _flags.ShowWelcome = false;
                ImGuiNET.ImGui.End();
                return;
            }
            ImGuiNET.ImGui.TextUnformatted("StoneEngine");
            ImGuiNET.ImGui.Separator();

            // 「不再提示」：勾选后写入当前工程（下次打开/创建该工程不再弹），无工程时仅本次会话关闭
            if (_app.Project != null)
            {
                bool dontShow = !_app.Project.ShowWelcomeOnOpen;
                if (ImGuiNET.ImGui.Checkbox("打开此工程时不再显示", ref dontShow))
                {
                    _app.Project.ShowWelcomeOnOpen = !dontShow;
                    _app.Project.Save();
                    if (dontShow) _flags.ShowWelcome = false;
                }
            }
            ImGuiNET.ImGui.End();
            if (!open) _flags.ShowWelcome = false;
        }

        /// <summary>打开「新建脚本」弹窗（菜单 / 自检调用）。</summary>
        /// <param name="kind">初始脚本类型（默认行为脚本）。</param>
        public void OpenNewScriptDialog(StoneEngine.Editor.EditorApp.ScriptCreationKind kind = StoneEngine.Editor.EditorApp.ScriptCreationKind.Behaviour)
        {
            _closeNewScriptRequested = false;
            _newScriptDialogOpen = true; // 立即反映“已打开/待绘制”；真实绘制由 NewScriptDialogDrawnFrames 证明
            _newScriptName = "";
            _newScriptKindIndex = kind == StoneEngine.Editor.EditorApp.ScriptCreationKind.Global ? 1 : 0;
            _newScriptPopupRequested = true;
        }

        /// <summary>自检/脚本用：请求关闭「新建脚本」弹窗（下一 UI 帧生效；属性立即返回已关闭）。</summary>
        public void CloseNewScriptDialogForSelfCheck()
        {
            if (_newScriptDialogOpen) _closeNewScriptRequested = true;
            _newScriptName = "";
        }

        private static StoneEngine.Editor.EditorApp.ScriptCreationKind TemplateKindFromIndex(int index)
            => index == 1 ? StoneEngine.Editor.EditorApp.ScriptCreationKind.Global
                          : StoneEngine.Editor.EditorApp.ScriptCreationKind.Behaviour;

        /// <summary>打开「脚本模板」弹窗（行为/全局脚本分别维护自定义模板并随工程保存）。</summary>
        /// <param name="kind">初始编辑的类型（默认行为脚本）。</param>
        public void OpenScriptTemplateDialog(StoneEngine.Editor.EditorApp.ScriptCreationKind kind = StoneEngine.Editor.EditorApp.ScriptCreationKind.Behaviour)
        {
            _closeScriptTemplateRequested = false;
            _scriptTemplateKindIndex = kind == StoneEngine.Editor.EditorApp.ScriptCreationKind.Global ? 1 : 0;
            LoadScriptTemplateBuffers();
            _scriptTemplateStatus = string.Empty;
            _scriptTemplateStatusIsError = false;
            _scriptTemplateDialogOpen = true;
            _scriptTemplatePopupRequested = true;
        }

        /// <summary>自检/脚本用：请求关闭「脚本模板」弹窗（下一 UI 帧生效；属性立即返回已关闭）。</summary>
        /// <param name="reopenNewScript">关闭后是否重新打开「新建脚本」弹窗。</param>
        public void CloseScriptTemplateDialogForSelfCheck(bool reopenNewScript = false)
        {
            if (!_scriptTemplateDialogOpen) return;
            _closeScriptTemplateRequested = true;
            _scriptTemplateReopenAfterClose = reopenNewScript;
        }

        /// <summary>按工程当前设置载入两套模板缓冲区（已保存自定义模板，否则内置占位符模板）。</summary>
        private void LoadScriptTemplateBuffers()
        {
            StoneEngine.Editor.Data.EditorProject? project = _app.Project;
            _scriptTemplateBehaviourBuffer = StoneEngine.Editor.ScriptTemplateService.GetCustomTemplate(project, StoneEngine.Editor.EditorApp.ScriptCreationKind.Behaviour)
                ?? StoneEngine.Editor.ScriptTemplateService.BuiltinBehaviourTemplate;
            _scriptTemplateGlobalBuffer = StoneEngine.Editor.ScriptTemplateService.GetCustomTemplate(project, StoneEngine.Editor.EditorApp.ScriptCreationKind.Global)
                ?? StoneEngine.Editor.ScriptTemplateService.BuiltinGlobalTemplate;
        }

        private string GetScriptTemplateBuffer(int kindIndex)
            => kindIndex == 1 ? _scriptTemplateGlobalBuffer : _scriptTemplateBehaviourBuffer;

        private void SetScriptTemplateBuffer(int kindIndex, string value)
        {
            if (kindIndex == 1) _scriptTemplateGlobalBuffer = value;
            else _scriptTemplateBehaviourBuffer = value;
        }

        /// <summary>收尾「脚本模板」弹窗状态；<paramref name="reopenNewScript"/> 为真时下一帧重新打开「新建脚本」。</summary>
        private void FinishScriptTemplateDialogClose(bool reopenNewScript)
        {
            _scriptTemplateDialogOpen = false;
            _closeScriptTemplateRequested = false;
            _scriptTemplateStatus = string.Empty;
            _scriptTemplateStatusIsError = false;
            _newScriptReopenAfterTemplate = false;
            if (reopenNewScript) _newScriptPopupRequested = true;
        }

        /// <summary>「新建脚本」模态框：输入类名 → 选择模板来源 → 创建 Scripts\&lt;类名&gt;.cs 并热重载。</summary>
        private void DrawSpineImportVersionModal()
        {
            if (!ImGuiNET.ImGui.BeginPopupModal("选择 Spine 版本", ImGuiWindowFlags.AlwaysAutoResize))
                return;
            ImGuiNET.ImGui.TextUnformatted("选择导出 .skel 对应的 Spine 版本：");
            ImGuiNET.ImGui.SetNextItemWidth(380f);
            ImGuiNET.ImGui.Combo("##spine_import_version", ref _spineImportVersionIndex, SpineVersionPicker.Labels, SpineVersionPicker.Labels.Length);
            string chosen = SpineVersionPicker.VersionAt(_spineImportVersionIndex);
            ImGuiNET.ImGui.TextDisabled("二进制 .skel 4.0 / 4.1 / 4.2");
            ImGuiNET.ImGui.TextDisabled("文件头版本必须与所选版本一致；选错会报 SPINE_VERSION_MISMATCH。");
            ImGuiNET.ImGui.Spacing();
            if (ImGuiNET.ImGui.Button("选择文件…"))
            {
                ImGuiNET.ImGui.CloseCurrentPopup();
                ImGuiNET.ImGui.EndPopup();
                ShowSpineImportFileDialogs(chosen);
                return;
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("取消")) ImGuiNET.ImGui.CloseCurrentPopup();
            ImGuiNET.ImGui.EndPopup();
        }

        private void DrawNewScriptModal()
        {
            if (_closeNewScriptRequested)
            {
                bool closeOpen = true;
                if (ImGuiNET.ImGui.BeginPopupModal("新建脚本", ref closeOpen, ImGuiWindowFlags.AlwaysAutoResize))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    ImGuiNET.ImGui.EndPopup();
                }
                _closeNewScriptRequested = false;
                _newScriptDialogOpen = false;
                _newScriptName = "";
                return;
            }
            // 注意：ImGui 同一时刻只允许一个模态/弹窗栈；调用方（菜单/自检）须在无其它 popup 打开时
            // 请求本弹窗，否则 BeginPopupModal 会返回 false（不绘制、也不应误报已绘制）。
            if (!ImGuiNET.ImGui.BeginPopupModal("新建脚本", ImGuiWindowFlags.AlwaysAutoResize))
            {
                return;
            }
            _newScriptDialogOpen = true;
            NewScriptDialogDrawnFrames++;

            ImGuiNET.ImGui.TextUnformatted("脚本类名（将创建 Scripts\\<类名>.cs）：");
            ImGuiNET.ImGui.InputText("##new_script_name", ref _newScriptName, 64);
            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.SetNextItemWidth(280f);
            ImGuiNET.ImGui.Combo("脚本类型", ref _newScriptKindIndex, NewScriptKindLabels, NewScriptKindLabels.Length);
            ImGuiNET.ImGui.Spacing();

            // —— 模板来源（行为/全局分别保存；未设置可用自定义模板时只能用内置） ——
            var project = _app.Project;
            var kind = TemplateKindFromIndex(_newScriptKindIndex);
            bool customReady = StoneEngine.Editor.ScriptTemplateService.IsCustomReady(project, kind);
            bool useCustom = customReady && StoneEngine.Editor.ScriptTemplateService.IsCustomEnabled(project, kind);
            ImGuiNET.ImGui.TextUnformatted("新建脚本模板：");
            ImGuiNET.ImGui.BeginDisabled(!customReady);
            if (ImGuiNET.ImGui.Checkbox("使用自定义模板（随工程保存）", ref useCustom))
            {
                if (project != null)
                {
                    StoneEngine.Editor.ScriptTemplateService.SetCustomEnabled(project, kind, useCustom);
                    project.Save();
                }
            }
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("编辑脚本模板…"))
            {
                // 先关「新建脚本」，模板弹窗关闭后自动回到这里（保留已输入的类名/类型）。
                _newScriptDialogOpen = false;
                _newScriptReopenAfterTemplate = true;
                ImGuiNET.ImGui.CloseCurrentPopup();
                OpenScriptTemplateDialog(kind);
                ImGuiNET.ImGui.EndPopup();
                return;
            }
            if (!customReady)
            {
                ImGuiNET.ImGui.TextDisabled(StoneEngine.Editor.ScriptTemplateService.GetCustomTemplate(project, kind) == null
                    ? "当前：内置默认模板（尚未设置自定义模板；点「编辑脚本模板…」可创建）"
                    : "当前：内置默认模板（已保存的自定义模板不可用，请点「编辑脚本模板…」检查）");
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled(useCustom
                    ? "当前：自定义模板（将用于本次创建）"
                    : "当前：内置默认模板（已有自定义模板，可勾选启用）");
            }
            if (customReady && useCustom)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled("占位符替换后生成");
            }
            ImGuiNET.ImGui.Spacing();

            bool enter = ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Enter);
            if (ImGuiNET.ImGui.Button("创建") || enter)
            {
                if (_app.CreateScriptFile(_newScriptName,
                        (StoneEngine.Editor.EditorApp.ScriptCreationKind)_newScriptKindIndex))
                {
                    _newScriptDialogOpen = false;
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    _newScriptName = "";
                }
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("取消") || ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            {
                _newScriptDialogOpen = false;
                ImGuiNET.ImGui.CloseCurrentPopup();
                _newScriptName = "";
            }
            ImGuiNET.ImGui.EndPopup();
        }

        /// <summary>
        /// 「脚本模板」模态框：行为脚本/全局脚本分别编辑一份自定义模板（占位符 <c>{{ClassName}}</c> 必填、
        /// <c>{{Namespace}}</c>、<c>{{ProjectName}}</c>）；保存即写入工程并启用，恢复内置会清除自定义内容。
        /// </summary>
        private void DrawScriptTemplateModal()
        {
            if (_closeScriptTemplateRequested)
            {
                bool closeOpen = true;
                if (ImGuiNET.ImGui.BeginPopupModal("脚本模板", ref closeOpen, ImGuiWindowFlags.AlwaysAutoResize))
                {
                    ImGuiNET.ImGui.CloseCurrentPopup();
                    ImGuiNET.ImGui.EndPopup();
                }
                bool reopen = _scriptTemplateReopenAfterClose || _newScriptReopenAfterTemplate;
                _scriptTemplateReopenAfterClose = false;
                FinishScriptTemplateDialogClose(reopen);
                return;
            }
            if (!_scriptTemplateDialogOpen)
            {
                // 弹窗被外部关闭（如工程关闭/切页）时保持状态一致
                if (!ImGuiNET.ImGui.IsPopupOpen("脚本模板")) _newScriptReopenAfterTemplate = false;
                return;
            }
            bool open = true;
            if (!ImGuiNET.ImGui.BeginPopupModal("脚本模板", ref open, ImGuiWindowFlags.AlwaysAutoResize))
            {
                return;
            }
            ScriptTemplateDialogDrawnFrames++;

            var project = _app.Project;
            var kind = TemplateKindFromIndex(_scriptTemplateKindIndex);
            string kindLabel = kind == StoneEngine.Editor.EditorApp.ScriptCreationKind.Global ? "全局脚本" : "行为脚本";
            ImGuiNET.ImGui.TextUnformatted("自定义模板 - " + kindLabel);
            ImGuiNET.ImGui.Spacing();

            if (ImGuiNET.ImGui.RadioButton("行为脚本", ref _scriptTemplateKindIndex, 0))
            {
                _scriptTemplateStatus = string.Empty;
                _scriptTemplateStatusIsError = false;
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.RadioButton("全局脚本", ref _scriptTemplateKindIndex, 1))
            {
                _scriptTemplateStatus = string.Empty;
                _scriptTemplateStatusIsError = false;
            }
            ImGuiNET.ImGui.SameLine();
            bool customSaved = StoneEngine.Editor.ScriptTemplateService.GetCustomTemplate(project, kind) != null;
            bool customEnabled = StoneEngine.Editor.ScriptTemplateService.IsCustomEnabled(project, kind);
            bool customReady = StoneEngine.Editor.ScriptTemplateService.IsCustomReady(project, kind);
            ImGuiNET.ImGui.TextDisabled(customSaved
                ? (customEnabled && customReady ? "当前：自定义模板（已启用）" : "当前：已保存自定义模板（未启用/不可用）")
                : "当前：内置默认模板");

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.TextDisabled("占位符：{{ClassName}}  {{Namespace}}  {{ProjectName}}");
            ImGuiNET.ImGui.Spacing();

            string code = GetScriptTemplateBuffer(_scriptTemplateKindIndex);
            ImGuiNET.ImGui.PushItemWidth(860f);
            if (ImGuiNET.ImGui.InputTextMultiline("##script_template_code", ref code, 1 << 20,
                    new System.Numerics.Vector2(860f, 430f), ImGuiInputTextFlags.AllowTabInput))
            {
                SetScriptTemplateBuffer(_scriptTemplateKindIndex, code);
                _scriptTemplateStatus = string.Empty;
                _scriptTemplateStatusIsError = false;
            }
            ImGuiNET.ImGui.PopItemWidth();

            bool valid = StoneEngine.Editor.ScriptTemplateService.Validate(code, out string validationError);
            if (!valid)
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.45f, 0.40f, 1f), "错误：" + validationError);
            }
            else if (!string.IsNullOrEmpty(_scriptTemplateStatus))
            {
                ImGuiNET.ImGui.TextColored(_scriptTemplateStatusIsError
                        ? new System.Numerics.Vector4(1f, 0.45f, 0.40f, 1f)
                        : new System.Numerics.Vector4(0.45f, 0.9f, 0.55f, 1f),
                    (_scriptTemplateStatusIsError ? "错误：" : "完成：") + _scriptTemplateStatus);
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled("校验通过");
            }

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.BeginDisabled(!valid || project == null);
            if (ImGuiNET.ImGui.Button("保存并启用"))
            {
                StoneEngine.Editor.ScriptTemplateService.SetCustomTemplate(project!, kind, code, true);
                project!.Save();
                _scriptTemplateStatus = "已保存自定义模板并启用（" + kindLabel + "）";
                _scriptTemplateStatusIsError = false;
                StoneEngine.Core.DebugLog.Info("[脚本] 已保存自定义脚本模板（" + kindLabel + "）");
            }
            ImGuiNET.ImGui.EndDisabled();
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("恢复内置默认"))
            {
                SetScriptTemplateBuffer(_scriptTemplateKindIndex,
                    StoneEngine.Editor.ScriptTemplateService.DefaultTemplate(kind));
                if (project != null)
                {
                    StoneEngine.Editor.ScriptTemplateService.SetCustomTemplate(project, kind, "", false);
                    project.Save();
                }
                _scriptTemplateStatus = "已恢复内置模板（已清除该类型自定义内容）";
                _scriptTemplateStatusIsError = false;
                StoneEngine.Core.DebugLog.Info("[脚本] 已恢复内置脚本模板（" + kindLabel + "）");
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("关闭") || ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            {
                ImGuiNET.ImGui.CloseCurrentPopup();
                FinishScriptTemplateDialogClose(reopenNewScript: _newScriptReopenAfterTemplate);
                ImGuiNET.ImGui.EndPopup();
                return;
            }
            ImGuiNET.ImGui.EndPopup();

            if (!open)
            {
                FinishScriptTemplateDialogClose(reopenNewScript: _newScriptReopenAfterTemplate);
            }
        }

        private void DrawStatusBar()
        {
            var vp = ImGuiNET.ImGui.GetMainViewport();
            // 全宽底部条：紧贴 dockspace 下方，不与停靠面板重叠
            var pos = new System.Numerics.Vector2(vp.WorkPos.X, vp.WorkPos.Y + vp.WorkSize.Y - StatusBarHeight);
            var size = new System.Numerics.Vector2(vp.WorkSize.X, StatusBarHeight);

            ImGuiNET.ImGui.SetNextWindowPos(pos);
            ImGuiNET.ImGui.SetNextWindowSize(size);
            ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.WindowBg, EditorUiTheme.Surface);
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, System.Numerics.Vector2.Zero);
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);

            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings |ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoDocking;

            if (ImGuiNET.ImGui.Begin("##status", flags))
            {
                string state = _app.IsPlayBuilding ? "构建中"
                    : _app.IsGameRunning ? "运行中"
                    : _app.IsPlaying ? "预览"
                    : "编辑";
                System.Numerics.Vector4 stateColor = _app.IsPlayBuilding ? EditorUiTheme.Warning
                    : _app.IsGameRunning ? EditorUiTheme.Success
                    : _app.IsPlaying ? EditorUiTheme.Info
                    : EditorUiTheme.Accent;
                // 场景显示为面包屑（组合场景下要能看出「当前在编辑哪一层子场景」）
                string scene = _app.ViewDisplayLabel(_app.ActiveSceneNode);
                if (scene.Length == 0) scene = "未打开场景";
                string project = _app.Project?.Name ?? "未打开工程";
                System.Numerics.Vector2 winPos = ImGuiNET.ImGui.GetWindowPos();
                System.Numerics.Vector2 winSize = ImGuiNET.ImGui.GetWindowSize();
                ImDrawListPtr dl = ImGuiNET.ImGui.GetWindowDrawList();
                // 现代状态栏：极细顶部分隔线 + 状态色点；只保留工程/场景/撤销/输入数据，说明全部走 TopTip。
                dl.AddRectFilled(winPos, winPos + winSize,
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Surface));
                dl.AddLine(new System.Numerics.Vector2(winPos.X, winPos.Y + 0.5f),
                    new System.Numerics.Vector2(winPos.X + winSize.X, winPos.Y + 0.5f),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Border), 1f);
                float lineH = ImGuiNET.ImGui.GetTextLineHeight();
                float textY = (winSize.Y - lineH) * 0.5f;
                dl.AddCircleFilled(new System.Numerics.Vector2(winPos.X + 13f, winPos.Y + winSize.Y * 0.5f),
                    3.2f, ImGuiNET.ImGui.ColorConvertFloat4ToU32(stateColor), 12);
                ImGuiNET.ImGui.SetCursorPos(new System.Numerics.Vector2(21f, textY));
                ImGuiNET.ImGui.TextColored(stateColor, state);
                ImGuiNET.ImGui.SameLine(0f, 10f);
                ImGuiNET.ImGui.TextDisabled("|");
                ImGuiNET.ImGui.SameLine(0f, 10f);
                ImGuiNET.ImGui.TextUnformatted(project);
                EditorUiKit.TopTip("当前工程");
                ImGuiNET.ImGui.SameLine(0f, 6f);
                ImGuiNET.ImGui.TextDisabled("/");
                ImGuiNET.ImGui.SameLine(0f, 6f);
                ImGuiNET.ImGui.TextUnformatted(scene);
                EditorUiKit.TopTip("当前场景");
                if (_app.HasUnsavedChanges)
                {
                    ImGuiNET.ImGui.SameLine(0f, 3f);
                    ImGuiNET.ImGui.TextColored(EditorUiTheme.Warning, "*");
                    EditorUiKit.TopTip("有未保存改动");
                }

                // 右侧：撤销 / 重做 / 输入路由，右对齐。
                string undo = "撤销";
                string redo = "重做";
                string route = _app.InputRouteLabel ?? string.Empty;
                float spacing = 12f;
                float rightWidth = ImGuiNET.ImGui.CalcTextSize(undo).X + spacing
                                   + ImGuiNET.ImGui.CalcTextSize(redo).X;
                if (route.Length > 0) rightWidth += spacing + ImGuiNET.ImGui.CalcTextSize(route).X;
                float rightX = winPos.X + winSize.X - 12f - rightWidth;
                ImGuiNET.ImGui.SetCursorPos(new System.Numerics.Vector2(MathF.Max(0f, rightX), textY));
                if (_app.Commands.CanUndo) ImGuiNET.ImGui.TextColored(EditorUiTheme.Text, undo);
                else ImGuiNET.ImGui.TextDisabled(undo);
                EditorUiKit.TopTip("撤销  Ctrl+Z");
                ImGuiNET.ImGui.SameLine(0f, spacing);
                if (_app.Commands.CanRedo) ImGuiNET.ImGui.TextColored(EditorUiTheme.Text, redo);
                else ImGuiNET.ImGui.TextDisabled(redo);
                EditorUiKit.TopTip("重做  Ctrl+Y");
                if (route.Length > 0)
                {
                    ImGuiNET.ImGui.SameLine(0f, spacing);
                    ImGuiNET.ImGui.TextColored(EditorUiTheme.TextMuted, route);
                    EditorUiKit.TopTip("输入路由");
                }
            }
            ImGuiNET.ImGui.End();
            ImGuiNET.ImGui.PopStyleVar(2);
            ImGuiNET.ImGui.PopStyleColor();
        }
    }
}
