#define DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
// WinForms 的 Keys 与本文件同时可见，热键代码统一用这个别名避免 CS0104 歧义。
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
using StoneEngine.AI;
using StoneEngine.Animation;
using StoneEngine.Audio;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Commands;
using StoneEngine.Editor.Data;
using StoneEngine.Editor.Gui;
using StoneEngine.Editor.Play;
using StoneEngine.Editor.SceneViewport;
using StoneEngine.Editor.Scenes;
using StoneEngine.Editor.Tilemap;
using StoneEngine.Editor.UI;
using StoneEngine.Editor.UI.ColliderShape;
using StoneEngine.GUI;
using StoneEngine.ImGui;
using StoneEngine.Nodes;
using StoneEngine.Particles;
using StoneEngine.Physics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Canvas;
using StoneEngine.Rendering.Shader;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Targets;
using StoneEngine.Rendering.Text;
using StoneEngine.Resources;
using StoneEngine.Runtime;
using StoneEngine.Save;
using StoneEngine.SceneAssets;
using StoneEngine.Script;
using StoneEngine.Script.API;
using StoneEngine.Script.Sandbox;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Chunking;
using StoneEngine.Tilemap.Functional;
using StoneEngine.Tilemap.Setmx;
using StoneEngine.Triggers;
// ★ 本文件同时 using System.Drawing 与 Microsoft.Xna.Framework ⇒ 裸 Color 会 CS0104；
//   仓库既有代码一律写全限定，这里给"自定义占位色板"新增代码一个本地别名。
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor;

public sealed partial class EditorApp : EngineGame
{
	private readonly EditorOptions _options;

	private int _frameCount;

	private EngineSettings _engineDefaults = new EngineSettings();

	private EngineSettings? _previewEngineSnapshot;

	private EditorViewportController? _viewport;

	private GizmoController? _gizmo;

	private EditorUi? _ui;

	private Canvas? _pendingCanvasBake;

	/// <summary>本次延迟烘焙的用途（预览 / 导出），与 <see cref="_pendingCanvasBake"/> 同帧消费。</summary>
	private CanvasEdit.CanvasBakeMode _pendingCanvasBakeMode = CanvasEdit.CanvasBakeMode.Export;

	/// <summary>自检取证：节点级渲染收集探针（CanvasNode 是否被 RenderManager 收进渲染项）。</summary>
	private CanvasNode? _canvasCollectProbe;

	/// <summary>自检取证：探针加入前的渲染项计数（用于断言 +1）。</summary>
	private int _canvasCollectBaseline;

	/// <summary>自检取证：等值属性赋值回归断言的采样帧数与重收集基线。</summary>
	private int _perfFrames;
	private int _perfCollect0;

	/// <summary>自检取证：性能探针持有的 CanvasNode（用于模拟"每帧同步属性"）。</summary>
	private CanvasNode? _canvasPerfNode;

	internal SceneGraphNode? PendingRenameScene;

	internal string RenameSceneBuffer = string.Empty;

	internal bool RequestRenamePopup;

	internal SceneGraphNode? PendingPropsScene;

	internal bool RequestPropsPopup;

	public static readonly string[] ModuleGroupOrder = new string[14]
	{
		"核心", "渲染", "物理", "音频", "视频", "动画", "骨骼动画", "粒子", "瓦片地图", "触发器", "AI", "脚本", "GUI",
		"其它"
	};

	private EditorProject? _project;

	private string _editComponentKey = SceneComponentRegistry.DefaultKey(typeof(Transform));

	private int _colliderSyncBatchDepth;

	private bool _tileColliderRebuildPending;

	private bool _colliderSyncPending;

	private bool _layerMaskDirty;

	private Process? _gameProcess;

	private Task<PlayBuildResult>? _playBuildTask;

	private CancellationTokenSource? _playBuildCts;

	// ==================== 运行时会话（F6 视口预览）====================

	/// <summary>
	/// 已收到"结束运行"请求。<b>不在请求点直接停止</b>：请求来自脚本回调（场景 Update 中），
	/// 就地销毁正在遍历的场景会破坏帧内迭代；统一推迟到帧末（<see cref="Ticking"/>）处理。
	/// </summary>
	private bool _stopPlayRequested;

	/// <summary>挂起的退出原因（用于日志与浮窗文案）。</summary>
	private GameExitReason _stopPlayRequestReason = GameExitReason.UserRequested;

	/// <summary>
	/// <b>运行会话的独立场景栈</b>（F6 期间为活跃栈，null = 编辑栈）。
	/// <para>播放期 <c>Scenes</c> 指向它，编辑栈 <c>Enabled=false</c> 冻结；
	/// 这样脚本/物理/粒子/光照看到的都是纯 play 栈，不会与编辑场景混在一个集合里，
	/// 结束会话时也只销毁本栈（编辑栈原样恢复）。</para>
	/// </summary>
	private SceneManager? _playSceneStack;

	/// <summary><c>--play-shot</c> 一次性启动标记：等工程加载 + <c>--select</c> 选中完成后再进入 F6（见 Ticking）。</summary>
	private bool _playShotStarted;
	private bool _skeletonViewerShotOpened;
	private bool _skeletalStateMachineShotOpened;
	private bool _spineImportVersionShotOpened;


	/// <summary>主菜单栏高度（ImGui 实测，由 <c>EditorUi.DrawMainMenuBar</c> 每帧写入）。</summary>
	internal int MenuBarHeight { get; set; }

	/// <summary>浮窗提示文本（空 = 不显示）。</summary>
	private string _toastText = string.Empty;

	/// <summary>浮窗到期时刻（<see cref="Environment.TickCount64"/>，毫秒）。</summary>
	private long _toastExpiresAtMs;

	public const string StartupSceneName = "MainScene";

	private IReadOnlyList<Type>? _nodeTypesCache;

	private Guid? _selfCheckTilemapPaintProbe;

	private Guid? _selfCheckCollisionShotProbe;

	private bool _selfCheckCaptureDone;

	private bool _selfCheckAnimCaptureRequested;

	private bool _tileSmokeStarted;

	private bool _layerCarrySelfCheckDone;

	private int _collisionShotTick = -1;

	private bool _collisionShotDone;

	private bool _layerMaskSelfCheckDone;

	private int _layerMaskShotTick = -1;

	private Guid? _layerMaskProbe;

	private bool _nodeOrderSelfCheckDone;

	private readonly Dictionary<Guid, int> _activeTileLayer = new Dictionary<Guid, int>();

	/// <summary>自定义占位色板缓存（key = 地图资产名 / node:&lt;Guid&gt;），避免 UI 每帧重建 List。</summary>
	private readonly Dictionary<string, IReadOnlyList<Color>> _customTilePaletteCache = new(StringComparer.Ordinal);

	private TilemapEditSession? _tileEdit;

	private TilemapPaintController? _tilePaint;

	private readonly TileEditJournal _tileJournal = new TileEditJournal();

	internal string TileEditMessage = string.Empty;

	internal Guid? PendingAddNodeParent;

	internal string PendingAddNodeParentLabel = "Root";

	internal bool ShowAddNodeDialog;

	internal int AddNodeTypeIndex;

	internal string AddNodeNameBuffer = string.Empty;

	// ==================== 「新建瓦片地图」对话框（名义 modal）====================
	// 状态放 EditorApp：与「添加节点」同款（对话框本身是 static，UI 帧之间不持有实例）。

	internal bool ShowTileMapCreateDialog;

	internal Guid TileMapCreateNodeGuid;

	/// <summary>true = 覆盖当前节点已绑定的地图（资产名锁定）；false = 新建资产。</summary>
	internal bool TileMapCreateReplaceMode;

	internal string TileMapCreateAssetName = "maps/new_map";

	internal int TileMapCreateWidth = 64;

	internal int TileMapCreateHeight = 64;

	internal int TileMapCreateTileWidth = 16;

	internal int TileMapCreateTileHeight = 16;

	internal string TileMapCreateLayerName = "图层1";

	internal bool TileMapCreateEnterEdit = true;

	/// <summary>目标 .setmx 已存在时，必须显式勾选才允许覆盖。</summary>
	internal bool TileMapCreateOverwriteConfirm;

	internal string TileMapCreateError = string.Empty;

	internal bool ShowNewStateMachineDialog;

	internal string NewStateMachineNameBuffer = string.Empty;

	internal string NewStateMachineDirBuffer = "statemachines";

	internal bool ShowColliderGenDialog;

	internal Guid ColliderGenNodeGuid;

	internal string ColliderGenTypeKey = "StoneEngine.Physics.RigidBody2D";

	internal ColliderGenOptions ColliderGenOptions;

	internal Microsoft.Xna.Framework.Vector2 ColliderGenPan = new Microsoft.Xna.Framework.Vector2(8f, 8f);

	internal float ColliderGenZoom = 1f;

	internal bool ColliderGenFitPending = true;

	internal nint ColliderGenTexId;

	internal Microsoft.Xna.Framework.Vector2 ColliderGenSrcSize = Microsoft.Xna.Framework.Vector2.Zero;

	internal string ColliderGenNotice = string.Empty;

	internal string ColliderGenError = string.Empty;

	private bool _saveEventsHooked;

	private readonly Dictionary<string, DateTime> _assetTimestamps = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

	private int _hotReloadTick;

	private bool _overlaySpaceChecked;
	private bool _guiPresentCheckPending;

	// GUI 视口可视化编辑自检（拖动/缩放 8 帧冒烟）：
	private Guid? _selfCheckGuiNodeGuid;
	private bool _selfCheckGuiTickSubscribed;
	private int _selfCheckGuiTick;
	private StoneEngine.GUI.GuiNodeData? _selfCheckGuiButtonNode;
	private Microsoft.Xna.Framework.Vector2 _selfCheckGuiDragStart;
	private GuiLayoutState _selfCheckGuiBeforeLayout;
	/// <summary>自检取证：请求在下一帧「叠加层画完之后」保存视口 RT（Ticking 时 RT 还是上一帧）。</summary>
	private bool _guiShotPending;

	/// <summary>视口 RT 取证挂起（<c>--viewport-shot</c>）：在下一帧 Rendered（叠加层画完）时存盘。</summary>
	private bool _viewportShotPending;

	private RenderTarget2D? _viewportTarget;

	private nint _viewportTexId;

	private const string ScriptComponentKey = "StoneEngine.Script.API.ScriptComponent";

	private const string SceneFileExtension = ".scene.json";

	private SceneGraphBuildResult? _playBuild;

	private SceneDocumentGraph? _playGraph;

	public IImGuiSystem? ImGui { get; private set; }

	public SceneComponentRegistry Registry { get; } = new SceneComponentRegistry();

	internal bool ForceAddComponentPopupOnce { get; set; }

	internal bool ForceSceneMenuPopupOnce { get; set; }

	public int RegisteredComponentCount { get; private set; }

	public List<Type> SkippedComponentsWithoutCtor { get; } = new List<Type>();

	public AssetCatalog Catalog { get; } = new AssetCatalog();

	public EditorProject? Project
	{
		get
		{
			return _project;
		}
		private set
		{
			_project = value;
			SyncSaveRootToProject();
			SyncLayoutFileToProject();
		}
	}

	/// <summary>
	/// 当前活动标签的场景工作区（<b>转发到 <see cref="ActiveTab"/></b>）。
	/// <para>
	/// ★ 标签化改造的兼容开关：全仓 200+ 处读写点都走这里，于是"按标签隔离文档"不需要改调用方。
	/// 写入口仍在本类内部：<c>Workspace = …</c> 落到活动标签；
	/// 活动标签不存在时补一个纯内存标签（自检/未打开工程的既有路径不该被标签层拦住）。
	/// </para>
	/// </summary>
	public SceneWorkspace? Workspace
	{
		get => ActiveTab?.Workspace;
		private set
		{
			SceneTab tab = EnsureImplicitTab();
			// 共享子场景视图不拥有工作区：换文档要落到拥有者标签上（否则会拆散这份共享）
			if (tab.IsSharedSubSceneTab)
			{
				SceneTab? owner = _tabs.FirstOrDefault(t => t.OwnsWorkspace
					&& ReferenceEquals(t.Workspace, tab.Workspace));
				if (owner != null) tab = owner;
				else tab.IsSharedSubSceneTab = false;
			}
			SceneWorkspace? previous = tab.Workspace;
			tab.Workspace = value;
			// ★ 结构重建（启用/禁用、增删引用）会换工作区实例；共享视图必须一起换绑，
			//   否则它的编辑标脏标在旧工作区 ⇒ 保存时按新工作区去重会漏写，随后又被"待刷新"从磁盘重载吃掉。
			if (previous != null && !ReferenceEquals(previous, value))
			{
				foreach (SceneTab other in _tabs)
				{
					if (!other.IsSharedSubSceneTab) continue;
					if (!ReferenceEquals(other.Workspace, previous)) continue;
					other.Workspace = value;
					other.NeedsReload = false;
				}
			}
		}
	}

	public SceneDocument? Document => Workspace?.ActiveDocument;

	public SceneGraphNode? ActiveSceneNode => Workspace?.ActiveNode;

	public string? SceneFile => Workspace?.ActiveFilePath;

	/// <summary>是否存在未保存改动（<b>跨全部标签</b>：标题栏 * 与退出确认都要看全量）。</summary>
	public bool HasUnsavedChanges => _tabs.Any(t => t.IsDirty);

	public List<string> SceneGraphWarnings { get; } = new List<string>();

	/// <summary>当前活动标签的选中节点（转发；写入口仍在 EditorApp 内部）。</summary>
	public Guid? SelectedNodeGuid
	{
		get => ActiveTab?.SelectedNodeGuid;
		private set
		{
			// ★ 不在这里补隐式标签：关闭最后一个标签的收尾路径会清选择，
			//   补标签会让"关完了却又冒出一个 Untitled 标签"（实测：换工程时多出一个空标签）。
			if (ActiveTab != null) ActiveTab.SelectedNodeGuid = value;
		}
	}

	public string EditComponentKey
	{
		get
		{
			return _editComponentKey;
		}
		set
		{
			_editComponentKey = (string.IsNullOrEmpty(value) ? SceneComponentRegistry.DefaultKey(typeof(Transform)) : value);
		}
	}

	public Type? EditComponentType => Registry.Resolve(_editComponentKey);

	/// <summary>
	/// 撤销/重做栈（<b>按标签隔离</b>：转发到活动标签）。
	/// <para>无活动标签时落到游离栈 —— 保持"命令栈恒可用"的既有契约（<c>Clear/Execute/Push</c> 不会 NRE）。</para>
	/// </summary>
	public CommandStack Commands => ActiveTab?.Commands ?? _detachedCommands;

	public bool IsPlaying { get; private set; }

	public EngineSettings EngineDefaults => _engineDefaults;

	/// <summary>当前编辑器视口的后处理效果集合（无渲染器时返回 null）。</summary>
	public StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection? PostProcessingEffects
	{
		get
		{
			try
			{
				return (RenderManager as StoneEngine.Rendering.RenderManager)
					?.Renderers.Get<StoneEngine.Rendering.PostProcessing.PostProcessingRenderer>()?.Effects;
			}
			catch { return null; }
		}
	}

	/// <summary>把工程配置应用到编辑器视口的后处理链（内置效果 + .ppef）。</summary>
	public void ApplyProjectPostProcessing()
	{
		var effects = PostProcessingEffects;
		if (effects == null || Project == null) return;
		foreach (string warning in StoneEngine.Rendering.PostProcessing.PostProcessingSettingsApplier.Apply(
		             effects, Project.PostProcessing, Project.ContentDir))
		{
			DebugLog.Warn(warning);
		}
		// 工程配置已完整应用到运行时 ⇒ 面板不再处于「未同步」状态。
		PostProcessingDirty = false;
		
	}

	/// <summary>从当前运行时集合回写工程配置（面板保存按钮 / 保存工程都调用）。</summary>
	public void CaptureProjectPostProcessing()
	{
		if (Project == null) return;
		var effects = PostProcessingEffects;
		if (effects == null) return;
		Project.PostProcessing = StoneEngine.Rendering.PostProcessing.PostProcessingSettingsApplier.Capture(effects);
	}

	/// <summary>
	/// 后处理链有未落盘改动。面板每次改参数置位；<see cref="SaveProject"/> 全量落盘后清零。
	/// <para>放在 EditorApp 而不是面板里：保存工程入口很多（菜单/快捷键/其它面板），
	/// 状态必须以「磁盘已同步」为准，不能依赖面板本帧是否恰好被绘制。</para>
	/// </summary>
	public bool PostProcessingDirty { get; set; }

	public bool IsPlayBuilding { get; private set; }

	public bool IsGameRunning { get; private set; }

	public string LastPlayError { get; private set; } = string.Empty;

	public string LastBuildSummary { get; private set; } = string.Empty;

	public string? GameOutputDirectory { get; private set; }

	public string RenameBuffer { get; set; } = string.Empty;

	public UiFlags Flags { get; } = new UiFlags();

	public float ContentSplitRatio { get; set; } = 0.58f;

	public bool IsSelfCheck => _options?.SelfCheck ?? false;

	/// <summary>「新建瓦片地图」对话框取证模式（<c>--tilemap-create-shot</c>）：只用于 UI 排版核对。</summary>
	public bool IsTileMapCreateShot => _options?.TileMapCreateShot ?? false;

	/// <summary>无图集兜底渲染取证模式（<c>--tilemap-fallback-shot</c>）。</summary>
	public bool IsTileMapFallbackShot => _options?.TileMapFallbackShot ?? false;

	/// <summary>标签栏/场景面板取证模式（<c>--tabs-shot</c>）。</summary>
	public bool IsTabsShot => _options?.TabsShot ?? false;

	/// <summary>图层管理面板取证模式（<c>--layers-shot</c>）：面板会被拉到前台，便于整窗截图核对表格列。</summary>
	public bool IsLayersShot => _options?.LayersShot ?? false;

	/// <summary>面板取证（<c>--panel=engine|project|layers|ai</c>）：把目标面板拉到前台供整窗截图。</summary>
	public bool IsPanelShot => !string.IsNullOrEmpty(_options?.PanelShot);

	/// <summary>当前取证目标是哪个面板（engine / project / layers / ai / null）。</summary>
	public string? PanelShotId => _options?.PanelShot;

	/// <summary>关卡槽取证模式（<c>--level-shot</c>）。</summary>
	public bool IsLevelSlotShot => _options?.LevelSlotShot ?? false;

	public EditorScene? EditScene => Scenes.Current as EditorScene;

	public int ActiveTileLayerIndex => TileEdit?.ActiveLayer ?? 0;

	public IReadOnlyList<Type> NodeTypes => _nodeTypesCache ?? (_nodeTypesCache = SceneBuilder.EnumerateNodeTypes());

	internal TileEditJournal TileJournal => _tileJournal;

	public bool TileEditMode => _tileEdit != null;

	/// <summary>当前是否处于 GUI 控件编辑模式（选中 GUIDesktop 功能节点时）。</summary>
	public bool GuiEditMode => _guiEditNodeGuid.HasValue && SelectedNodeGuid == _guiEditNodeGuid;

	/// <summary>GUI 编辑模式对应的节点 Guid。</summary>
	public Guid? GuiEditNodeGuid => GuiEditMode ? _guiEditNodeGuid : null;

	private Guid? _guiEditNodeGuid;

	/// <summary>当前视口可视化编辑的 GUI 会话（未进入 GUI 模式/资产缺失时为 null）。</summary>
	public GuiEditSession? ActiveGuiSession { get; private set; }

	// ★ GUI 编辑 / 组合控件 / GUI 会话 / DPI / 预览等成员已拆分到 EditorApp.GuiEditing.cs（2026-12-15）。
	public ISaveSystem? SaveSystem => GetService<ISaveSystem>();

	public SaveSystem? ConcreteSaveSystem => GetService<ISaveSystem>() as SaveSystem;

	public bool CanWriteSaves => IsPlaying;

	public RenderTarget2D? ViewportTarget => _viewportTarget;

	public Microsoft.Xna.Framework.Rectangle ViewportScreenRect { get; internal set; }

	public bool ViewportHoveredByMouse { get; internal set; } = true;

	/// <summary>本帧焦点是否在游戏视口/层级/场景面板（共享检查器据此立即回到节点检查）。</summary>
	public bool GameViewportFocused { get; set; }
	public bool HierarchyFocused { get; set; }
	public bool ScenePanelFocused { get; set; }

	/// <summary>焦点在游戏侧：检查器不应继续显示组合控件属性。</summary>
	public bool GameInspectorFocus => GameViewportFocused || HierarchyFocused || ScenePanelFocused;

	public bool IsMouseOverViewport { get; private set; }

	public bool ViewportInputBlockedByUi => (ViewportScreenRect.Width > 0 && ViewportScreenRect.Height > 0) ? (!IsMouseOverViewport) : (ImGui?.WantCaptureMouse ?? false);

	public bool IsMouseInsideViewportRect { get; private set; }

	public string InputRouteLabel
	{
		get
		{
			if (!IsInputFocused)
			{
				return "非焦点";
			}
			if (ViewportScreenRect.Width <= 0 || ViewportScreenRect.Height <= 0)
			{
				IImGuiSystem? imGui = ImGui;
				return (imGui != null && imGui.WantCaptureMouse) ? "UI" : "游戏";
			}
			if (IsMouseOverViewport)
			{
				return "视口";
			}
			return IsMouseInsideViewportRect ? "UI（盖在视口上）" : "UI";
		}
	}

	public nint ViewportTextureId => _viewportTexId;

	public string LayoutFilePath => (Project != null) ? Path.Combine(Project.RootPath, "imgui.ini") : Path.Combine(AppContext.BaseDirectory, "imgui.ini");

	public event Action<Guid, int>? ParticleEditorOpenRequested;

	/// <summary>请求打开 TrackPlayer 轨道编辑器（参数 = 目标节点 Guid）。</summary>
	public event Action<Guid>? TrackEditorOpenRequested;

	public static string ModuleGroupNameOf(Type type)
	{
		string ns = type.Namespace ?? string.Empty;
		if (ns.StartsWith("StoneEngine.Rendering", StringComparison.Ordinal))
		{
			return "渲染";
		}
		if (ns.StartsWith("StoneEngine.Physics", StringComparison.Ordinal))
		{
			return "物理";
		}
		if (ns.StartsWith("StoneEngine.Audio", StringComparison.Ordinal))
		{
			return "音频";
		}
		if (ns.StartsWith("StoneEngine.Video", StringComparison.Ordinal))
		{
			return "视频";
		}
		if (ns.StartsWith("StoneEngine.Animation", StringComparison.Ordinal))
		{
			return "动画";
		}
		if (ns.StartsWith("StoneEngine.Skeletal", StringComparison.Ordinal))
		{
			return "骨骼动画";
		}
		if (ns.StartsWith("StoneEngine.Particles", StringComparison.Ordinal))
		{
			return "粒子";
		}
		if (ns.StartsWith("StoneEngine.Tilemap", StringComparison.Ordinal))
		{
			return "瓦片地图";
		}
		if (ns.StartsWith("StoneEngine.Triggers", StringComparison.Ordinal))
		{
			return "触发器";
		}
		if (ns.StartsWith("StoneEngine.AI", StringComparison.Ordinal))
		{
			return "AI";
		}
		if (ns.StartsWith("StoneEngine.Script", StringComparison.Ordinal))
		{
			return "脚本";
		}
		if (ns.StartsWith("StoneEngine.GUI", StringComparison.Ordinal))
		{
			return "GUI";
		}
		if (ns.StartsWith("StoneEngine.Components", StringComparison.Ordinal) || ns == "StoneEngine")
		{
			return "核心";
		}
		return "其它";
	}

	public static int ModuleGroupSortKey(string group)
	{
		int index = Array.IndexOf(ModuleGroupOrder, group);
		return (index < 0) ? int.MaxValue : index;
	}

	public void NormalizeProjectEngineSettings()
	{
		if (Project != null)
		{
			Project.NormalizeBuildProfiles();
			EditorProject project = Project;
			if (project.EngineSettings == null)
			{
				EngineSettings engineSettings = (project.EngineSettings = new EngineSettings());
			}
			if (Project.EngineSettings.Components == null || Project.EngineSettings.Components.Count == 0)
			{
				Project.EngineSettings = _engineDefaults.Clone();
			}
			else
			{
				EngineSettingsApplier.FillMissingDefaults(Project.EngineSettings, _engineDefaults);
			}
		}
	}

	public void BeginPreviewEngineSettings()
	{
		_previewEngineSnapshot = EngineSettingsApplier.Capture(this);
		if (Project?.EngineSettings == null)
		{
			return;
		}
		foreach (string warning in EngineSettingsApplier.Apply(this, Project.EngineSettings))
		{
			DebugLog.Warn(warning);
		}
	}

	public void EndPreviewEngineSettings()
	{
		if (_previewEngineSnapshot == null)
		{
			return;
		}
		foreach (string warning in EngineSettingsApplier.Apply(this, _previewEngineSnapshot))
		{
			DebugLog.Warn(warning);
		}
		_previewEngineSnapshot = null;
	}

	public void ApplyEngineSettingLive(object target, ScenePropertyInfo info, object? value)
	{
		if (IsPlaying && !EngineSettingsApplier.ApplyProperty(target, info, value))
		{
			DebugLog.Warn($"[引擎设置] 运行时应用 {target?.GetType().Name}.{info.Name} 失败");
		}
	}

	public void RequestParticleEditor(Guid nodeGuid, int emitterIndex)
	{
		ParticleEditorOpenRequested?.Invoke(nodeGuid, emitterIndex);
	}

	/// <summary>请求打开 TrackPlayer 轨道编辑器（检查器按钮 / 后续菜单入口共用）。</summary>
	public void RequestTrackEditor(Guid nodeGuid)
	{
		TrackEditorOpenRequested?.Invoke(nodeGuid);
	}

	public IEnumerable<EditorScene> EnumerateEditScenes()
	{
		EditorScene root = EditScene;
		if (root == null)
		{
			yield break;
		}
		foreach (EditorScene item in EnumerateEditorSubtree(root))
		{
			yield return item;
		}
	}

	private static IEnumerable<EditorScene> EnumerateEditorSubtree(EditorScene scene)
	{
		yield return scene;
		foreach (Scene sub in scene.SubScenes)
		{
			if (!(sub is EditorScene editor))
			{
				continue;
			}
			foreach (EditorScene item in EnumerateEditorSubtree(editor))
			{
				yield return item;
			}
		}
	}

	public Node? FindLiveNode(Guid guid)
	{
		Scene current = Scenes?.Current;
		if (current != null)
		{
			Node live = Scene.EnumerateAllNodesRecursive(current).FirstOrDefault((Node n) => n.Guid == guid);
			if (live != null)
			{
				return live;
			}
		}
		foreach (EditorScene scene in EnumerateEditScenes())
		{
			Node node = scene.FindNode(guid);
			if (node != null)
			{
				return node;
			}
		}
		return null;
	}

	public EditorScene? FindOwnerScene(Guid guid)
	{
		foreach (EditorScene scene in EnumerateEditScenes())
		{
			if (scene.FindNode(guid) != null)
			{
				return scene;
			}
		}
		return null;
	}

	public EditorApp(EditorOptions options)
		: base(options?.Config ?? new GameStartConfig())
	{
		_options = options;
		StoneEngine.Editor.UI.PropertyEditors.ScenePropertyBinding.EnableGestureCoalescing =
			options?.CoalescePropertyEdits ?? false;
		// 2026-12-22：全局异常捕获（主循环/ImGui/线程异常 → 弹窗 + 控制台 + 视口预览安全停播）。
		InstallGlobalExceptionGuard();
		// 全量编辑器宿主：在引擎构造资源管理器/解析 assets.json 之前显式触发 Video 模块初始化，
		// 使 VideoClip 别名与加载器在首次清单解析时就位（Player 由 EngineModuleHost 提前加载）。
		StoneEngine.Video.VideoModuleBootstrap.EnsureRegistered();
		// 全量编辑器宿主：同 Video，在资源管理器/清单解析之前显式触发骨骼模块初始化，
		// 使 SkeletonData / SkeletonAtlas 的清单别名与加载器在首次 assets.json 解析前就位。
		StoneEngine.Skeletal.SkeletalModuleBootstrap.EnsureRegistered();
		// ★ task-20：编辑器保持既有「设计分辨率 = 工程初始窗口大小」口径（编辑视口/F6 的呈现/断言不变）。
		//   Player/独立运行才随实际窗口 resize 自动把 VirtualResolution 同步为实际 BackBuffer。
		AutoVirtualResolution = false;
		Window.Title = options?.Config.WindowTitle ?? "StoneEngine Editor";
		ConsoleLogBridge.Install();
		Services.AddService(typeof(IRenderManagerInitializer), new RenderManagerInitializer());
		Services.AddService(typeof(IAudioSystemInitializer), new AudioSystemInitializer());
		Services.AddService(typeof(IInputPipelineInitializer), new InputPipelineInitializer());
		Services.AddService(typeof(IResourceManagerInitializer), new ResourceManagerInitializer());
		// ★ 编辑器 UI 与游戏 UI / Player 统一使用**同一个内置字体**（思源黑体 TTF）。
		//   注入字节给 ImGui 图集：不依赖 Windows 的 msyh/simhei（那些字体商用需授权）。
		// ★ 高 DPI：编辑器 UI 缩放跟随 Windows（96 DPI = 1.0），可用 --ui-scale 覆盖。
		//   字形按"18 × 缩放"真实光栅化 + 样式同步放大，避免旧实现"位图放大发糊"。
		StoneEngine.ImGui.ImGuiSystem.DefaultUiScale = _options.UiScale > 0f
			? _options.UiScale
			: QueryWindowsDpiScale();
		StoneEngine.ImGui.ImGuiSystem.EmbeddedFontProvider = StoneEngine.Rendering.Text.FontLoader.LoadBuiltinFontBytes;
		Services.AddService(typeof(IImGuiInitializer), new ImGuiSystemInitializer());
		Services.AddService(typeof(IPhysicsControllerInitializer), new PhysicsControllerInitializer());
		Services.AddService(typeof(IParticleSystemInitializer), new ParticleSystemInitializer());
		Services.AddService(typeof(ITriggerSystemInitializer), new TriggerSystemInitializer());
		Services.AddService(typeof(IAISystemInitializer), new AISystemInitializer());
		Services.AddService(typeof(IScriptSystemInitializer), new ScriptManagerInitializer());
		ScriptOptions.Instance.HotkeyReload = false;
		Services.AddService(typeof(ISaveSystemInitializer), new SaveSystemInitializer());
	}

	protected internal override void OnInitialize()
	{
		base.OnInitialize();
		// 编辑器窗口标题栏/任务栏图标：StoneEngine Logo（exe 图标由 csproj ApplicationIcon 嵌入）。
		StoneEngine.Editor.UI.EditorWindowIcon.Apply(Window.Handle);
		// 启动入口主页：无 --project 时先停在主页，选择/新建工程后再进入常规编辑器。
		InitializeHomePage();
		// 外部文件拖放（资源管理器 → 视口）：与 IME 共用窗口子类截获 WM_DROPFILES。
		InitializeWindowFileDrop();
		// 窗口状态取证（2026-12-03）：编辑器应为带标题栏的普通窗口。
		// 若这里打印 IsFullScreen=True / Borderless=True，说明被某处切到了全屏/无边框。
		Console.WriteLine($"[窗口] IsFullScreen={Graphics.IsFullScreen} IsBorderless={Window.IsBorderless} " +
					 $"Preferred={Graphics.PreferredBackBufferWidth}x{Graphics.PreferredBackBufferHeight} " +
					 $"ClientBounds={Window.ClientBounds.Width}x{Window.ClientBounds.Height} Screen={Microsoft.Xna.Framework.Graphics.GraphicsAdapter.DefaultAdapter.CurrentDisplayMode.Width}x{Microsoft.Xna.Framework.Graphics.GraphicsAdapter.DefaultAdapter.CurrentDisplayMode.Height} " +
					 $"AllowResizing={Window.AllowUserResizing}");
		ParticlesSceneSerialization.RegisterSceneConverters();
		_engineDefaults = EngineSettingsApplier.Capture(this);
		// 自检里打开"渲染输出必须带相机"的严格模式：任何渲染器在 BuildOutputInfo 里丢相机都会立刻抛错。
		// 这类 bug 只表现为"某些内容不跟随相机"，画面上很难与坐标问题区分（本轮就是在这上面绕了 4 轮）。
		StoneEngine.Rendering.RenderManager.StrictCameraPropagation = _options.SelfCheck;
		if (TriggerSystem.Instance != null)
		{
			TriggerSystem.Instance.Enabled = false;
		}
		ImGui = GetService<IImGuiSystem>();
		SyncSaveRootToProject();
		SyncLayoutFileToProject();
		HookSaveSystemEvents();
		if (ImGui != null)
		{
			InputPipeline.RegisterLayer(new ImGuiInputLayer(ImGui));
		}
		List<Type> skippedTypes = new List<Type>();
		int registered = 0;
		Scan(typeof(EngineGame).Assembly);
		Scan(typeof(Camera2D).Assembly);
		Scan(typeof(AudioSource).Assembly);
		Scan(typeof(StoneEngine.Video.VideoPlayer).Assembly);
		Scan(typeof(StoneEngine.Skeletal.SkeletonRenderer).Assembly);
		Scan(typeof(RigidBody2D).Assembly);
		Scan(typeof(ScriptComponent).Assembly);
		Scan(typeof(Animator).Assembly);
		Scan(typeof(ParticleSystem).Assembly);
		Scan(typeof(TileMapCollision2D).Assembly);
		Scan(typeof(Trigger).Assembly);
		Scan(typeof(AISystemInitializer).Assembly);
		Scan(typeof(UIDesktop).Assembly);
		RegisteredComponentCount = registered;
		SkippedComponentsWithoutCtor.Clear();
		SkippedComponentsWithoutCtor.AddRange(skippedTypes);
		DebugLog.Info($"[编辑器] 组件注册表扫描完成：注册 {registered} 个组件类型");
		foreach (Type type in skippedTypes)
		{
			DebugLog.Warn("[编辑器] 组件 " + type.FullName + " 未注册：缺少 public 无参构造，「添加组件」里不会出现（引擎约定：组件应有无参构造以支持 AddComponent<T>）");
		}
		_gizmo = new GizmoController(this, () => EditScene, FindSelectedLiveNode);
		_canvasEditController = new CanvasEdit.CanvasEditController(this);
		_canvasScopeController = new CanvasEdit.CanvasScopeController(this);
		_tilePaint = new TilemapPaintController(this);
		_viewport = new EditorViewportController(this);
		GuiViewport = new GuiViewportController(this);
		_viewport.PickRequested += HandleViewportPick;
		IRenderManager renderManager = RenderManager;
		if (renderManager != null)
		{
			renderManager.Rendered += (object? _, RenderManagerEventArgs e) =>
			{
				if (!IsPlaying)
				{
					// 切标签/切场景后 EditScene 换了实例：独立取景的 override 必须重新绑到新自由相机。
					SyncIndependentViewCamera();
					if (IsSelfCheck && ViewportTarget != null && !_overlaySpaceChecked)
					{
						Viewport viewport = GraphicsDevice.Viewport;
						if (viewport.Width != ViewportTarget.Width || viewport.Height != ViewportTarget.Height)
						{
							throw new InvalidOperationException($"[SelfCheck] 叠加层坐标空间错误：绘制叠加层时 GraphicsDevice.Viewport={viewport.Width}x{viewport.Height}，视口 RT={ViewportTarget.Width}x{ViewportTarget.Height}" + "（网格/Gizmo/选中框会位置与大小不匹配）");
						}
						_overlaySpaceChecked = true;
						Console.WriteLine($"[SelfCheck] 叠加层空间 PASS：叠加层绘制时视口={viewport.Width}x{viewport.Height} 与视口 RT 一致");
					}
					if (IsSelfCheck && _guiPresentCheckPending && ViewportTarget != null)
					{
						var bindings = GraphicsDevice.GetRenderTargets();
						bool targetOk = bindings.Length > 0
						                && ReferenceEquals(bindings[0].RenderTarget, ViewportTarget);
						if (!targetOk || GraphicsDevice.Viewport.Width != ViewportTarget.Width
						             || GraphicsDevice.Viewport.Height != ViewportTarget.Height)
							throw new InvalidOperationException(
								"[SelfCheck] UIDesktop 渲染后叠加层不在视口 RT（UI 层直写 BackBuffer 或 Viewport 未恢复）");
						_guiPresentCheckPending = false;
						Console.WriteLine("[SelfCheck] UIDesktop 渲染后视口 RT 保持 PASS（Gizmo 仍画在编辑器视口）");
					}
					Node node = FindSelectedLiveNode();
					try
					{
						EditorOverlay.Draw(this, e.SpriteBatch, EditScene, node);
					}
					catch (Exception ex)
					{
						Console.WriteLine("[Editor] Overlay 绘制异常：" + ex.Message);
					}
					if (node != null && EditScene != null && _gizmo != null && !IsTransformLocked(node.Guid))
					{
						try
						{
							_gizmo.Draw(e.SpriteBatch, EditScene, node);
						}
						catch (Exception ex2)
						{
							Console.WriteLine("[Editor] Gizmo 绘制异常：" + ex2);
						}
					}
					// 自检取证：叠加层/活预览已画进视口 RT，此刻保存才是「这一帧真正看到的画面」
					if (_guiShotPending && ViewportTarget != null)
					{
						_guiShotPending = false;
						SaveGuiOverlayShot();
					}
				}
				else
				{
					// F6 运行时 AI 调试叠加（视图 → 视口叠加 → AI 调试）：在视口 RT 内、viewport-shot 保存之前绘制。
					// 只读运行时组件真实状态（真实路径/agent/感知/状态机+黑板）；编辑态仍走上方既有 EditorOverlay→AIOverlay.Draw（预览 A*）。
					// 内部自行检查 Flags.ShowAIDebug、无活动相机不画、异常只警告一次，绝不打断运行时渲染/遮罩/Player。
					AIOverlay.DrawRuntime(this, e.SpriteBatch);
				}
				// 视口 RT 取证（--viewport-shot）：此刻视口 RT 里就是「世界 → UI → 叠加层」的最终画面。
				if (_viewportShotPending && ViewportTarget != null)
				{
					_viewportShotPending = false;
					SaveViewportShot(_options.ViewportShotPath!);
				}
			};
		}
		InputPipeline.GetLayer<GamePlayerInputLayer>().Enabled = false;
		NewEmptyScene();
		// 启动即打开工程（--project=…）：等第 2 帧图形设备/RenderManager 就绪后再加载，
		// 与其它自检同一条时序（首帧还没拿到面板尺寸，加载场景会按错误视口构建）。
		bool projectLoadedAtStartup = string.IsNullOrWhiteSpace(_options.ProjectPath);
		bool nodeSelectedAtStartup = string.IsNullOrWhiteSpace(_options.SelectNodeName);
		Ticking += (object _, GameLifecycleEventArgs _) =>
		{
			if (!projectLoadedAtStartup && _frameCount >= 2)
			{
				projectLoadedAtStartup = true;
				LoadProjectFromPath(_options.ProjectPath!);
			}
			// 外部拖入的纹理文件：导入 Content 并在视口落点创建 Sprite 节点。
			ProcessWindowFileDrop();
			// 取证：--gui-edit = 选中 GUIDesktop 后进入界面编辑（配合 --viewport-shot 抓编辑态视口）
			if (_options.GuiEditShot && !_guiEditShotApplied && _frameCount >= 8 && !GuiEditMode)
			{
				_guiEditShotApplied = true;
				if (FindSelectedLiveNode() is StoneEngine.GUI.GUIDesktop) BeginGuiEditMode();
			}
			// MSDF UI（opt-in）：设备就绪后加载图集（优先工程按需子集，其次仓库常用字包）。
			if (_options.MsdfUi && _frameCount == 3 && StoneEngine.GUI.GuiFonts.MsdfFont == null)
			{
				if (ToggleMsdfUi(true))
					Console.WriteLine("[MSDF-UI] 已启用 MSDF GUI 文本：" + MsdfAtlasPath);
				else
					Console.Error.WriteLine("[MSDF-UI] 加载失败（找不到图集）");
			}

			// MSDF 取证：--msdf-demo=<png> 在指定帧把同一段文字按多档字号画进 RT 并存盘。
			if (_options.MsdfDemoPath is { Length: > 0 } msdfOut && _frameCount == 6)
			{
				try { SaveMsdfDemo(msdfOut); }
				catch (Exception ex) { Console.Error.WriteLine("[MSDF] 取证失败：" + ex.Message); }
			}
			// 取证：强制 UI 文本超采样因子（1 = 关闭，复现旧行为；>1 固定该值）。
			if (_options.UiTextSupersample != 0 && _frameCount == 2)
				StoneEngine.GUI.GuiTextSupersample.ForcedOversample = _options.UiTextSupersample < 0 ? -1f : _options.UiTextSupersample;
			// 取证：打开指定面板（engine / project / layers / ai），配合 --shot 抓整窗。
			if (_options.PanelShot is { Length: > 0 } requestedPanel && _frameCount >= 2)
			{
				switch (requestedPanel)
				{
					case "engine": Flags.ShowEngineSettings = true; break;
					case "theme": Flags.ShowThemeEditor = true; break;
					case "project": Flags.ShowProjectSettings = true; break;
					case "layers": Flags.ShowLayerManager = true; break;
					case "profiler": Flags.ShowProfiler = true; break;
					case "new-script":
						if (!_newScriptPanelShotOpened)
						{
							_newScriptPanelShotOpened = true;
							_ui?.OpenNewScriptDialog();
						}
						break;
					case "script-template":
						if (!_scriptTemplatePanelShotOpened)
						{
							_scriptTemplatePanelShotOpened = true;
							string envKind = Environment.GetEnvironmentVariable("STONE_SCRIPT_TEMPLATE_KIND") ?? string.Empty;
							_ui?.OpenScriptTemplateDialog(envKind == "1"
								? ScriptCreationKind.Global
								: ScriptCreationKind.Behaviour);
						}
						break;
					case "ai":
						// AI 工作台（--panel=ai）：保持面板可见；面板自己按页签自动选 Catalog 首个 .ainav/.aifsm。
						// 只打开一次：之后由面板自身保持当前资产/页签（避免每帧重置用户/自检的切换）。
						Flags.ShowAIWorkbench = true;
						if (!_aiPanelShotOpened)
						{
							_aiPanelShotOpened = true;
							_ui?.OpenAIWorkbench();
						}
						break;
					case "selection-picker":
						// 选择穿透取证：等视口布局稳定后，在命中数最多的位置打开真实候选列表（不写场景/工程）。
						// 等默认停靠布局（首帧重建）后的视口矩形稳定：无 imgui.ini 的全新工程第 8 帧还在旧尺寸上，
						// 会把弹窗锚到层级面板左上角；等约 20 帧 + 视口宽度/位置就绪再取样。
						if (!_selectionPickerPanelShotOpened && _frameCount >= 20
							&& ViewportScreenRect.Width > 200 && ViewportScreenRect.X > 100)
						{
							_selectionPickerPanelShotOpened = true;
							Flags.SelectionPenetrate = true;
							string probeOrder = Environment.GetEnvironmentVariable("STONE_SELECTION_PROBE_ORDER") ?? string.Empty;
							Flags.SelectionOrder = probeOrder.Equals("asc", StringComparison.OrdinalIgnoreCase)
								? StoneEngine.Editor.SceneViewport.SelectionOrderDirection.Ascending
								: StoneEngine.Editor.SceneViewport.SelectionOrderDirection.Descending;
							OpenSelectionPickerProbeForShot();
						}
						break;
				}
			}
			// 取证：隐藏编辑器网格（像素对比时去掉叠加层干扰）。
			if (_options.HideGrid && _frameCount >= 2) Flags.ShowGrid = false;
			// 取证：强制打开相机视锥叠加层（运行时开关，不写回工程）。			// 取证：隐藏编辑器网格（像素对比时去掉叠加层干扰）。
			if (_options.HideGrid && _frameCount >= 2) Flags.ShowGrid = false;
			// 取证：强制打开相机视锥叠加层（运行时开关，不写回工程）。
			if (_options.ProbeCamera && _frameCount >= 4 && !Flags.ShowCameraFrustum)
				Flags.ShowCameraFrustum = true;
			// 取证：打开呈现链路逐帧诊断（前 60 帧），定位"presentRect 用了窗口尺寸"这类问题。
			if (_options.ProbeCamera && StoneEngine.Rendering.RenderManager.PresentDiagFrames == 0)
				StoneEngine.Rendering.RenderManager.PresentDiagFrames = 60;
			// --select=<节点名>：工程加载完（场景已进工作区）之后按名选中，供取证/回归定位。
			if (!nodeSelectedAtStartup && _frameCount >= 4 && EditScene != null)
			{
				Node? target = Scene.EnumerateAllNodesRecursive(EditScene)
					.FirstOrDefault(n => string.Equals(n.Name, _options.SelectNodeName, StringComparison.Ordinal));
				if (target != null)
				{
					nodeSelectedAtStartup = true;
					SelectNode(target.Guid);
					Console.WriteLine($"[取证] 已选中节点：{target.Name}（{target.GetType().Name}）");
				}
				else if (_frameCount >= 30)
				{
					nodeSelectedAtStartup = true;   // 找不到就放弃，别每帧扫全树
					Console.WriteLine($"[取证] 未找到节点：{_options.SelectNodeName}");
				}
			}
			// --skeleton-viewer=<path>：打开只读骨骼预览面板（取证/回归；与 --project / --smoke / --shot 配合）。
			if (!_skeletonViewerShotOpened && !string.IsNullOrWhiteSpace(_options.SkeletonViewerPath) && _frameCount >= 4 && _ui != null)
			{
				_skeletonViewerShotOpened = true;
				_ui.OpenSkeletonViewer(_options.SkeletonViewerPath!);
				if (_options.SmokeFrames > 0 && _options.SmokeFrames < 90) _options.SmokeFrames = 90;
				Console.WriteLine("[取证] 已打开骨骼预览：" + _options.SkeletonViewerPath);
			}
			// --spine-import-version-shot：打开 ImGui「选择 Spine 版本」modal（取证：验证不在帧内弹 WinForms）。
			if (!_spineImportVersionShotOpened && _options.SpineImportVersionShot && _frameCount >= 6 && _ui != null && EditScene != null)
			{
				_spineImportVersionShotOpened = true;
				_ui.RequestSpineImportVersionPopup();
				if (_options.SmokeFrames > 0 && _options.SmokeFrames < 180) _options.SmokeFrames = 180;
				Console.WriteLine("[取证] 已请求 Spine 版本选择 modal");
			}
			// --skeletal-state-machine=<skel>：从骨骼动画生成 .asm 并打开既有图编辑器（取证/回归）。
			if (!_skeletalStateMachineShotOpened && !string.IsNullOrWhiteSpace(_options.SkeletalStateMachineSkeletonPath) && _frameCount >= 4 && _ui != null && EditScene != null)
			{
				_skeletalStateMachineShotOpened = true;
				bool created = _ui.CreateSkeletalStateMachineFromSkeleton(_options.SkeletalStateMachineSkeletonPath!);
				if (_options.SmokeFrames > 0 && _options.SmokeFrames < 90) _options.SmokeFrames = 90;
				Console.WriteLine("[取证] 骨骼状态机创建：" + created + " ← " + _options.SkeletalStateMachineSkeletonPath);
			}
			// 播放态取证（--play-shot）：等项目加载完（frame≥2）+ 脚本异步编译应用完成 + --select 选中执行后（frame≥4）再一次性进入 F6。
			// 旧实现放在 OnInitialize：此时项目尚未加载、工作区还是空白场景，既无法形成磁盘快照，--select 也会落空；
			// 且脚本程序集未应用就装配 play 场景 ⇒ SceneScriptBinder 静默跳过、行为脚本不运行（截图取证看不到脚本行为）。
			bool playShotScriptsReady = GetService<IScriptSystem>() is not ScriptManager { IsCompiling: true };
			if (_options.PlayShot && !_playShotStarted && _frameCount >= 6 && projectLoadedAtStartup && !IsPlaying && Workspace != null && playShotScriptsReady)
			{
				_playShotStarted = true;
				// 等项目/脚本加载消耗了若干帧时补足至少约 120 个运行帧（截图触发在 SmokeFrames-3，保证有足够运行时画面）。
				if (_frameCount + 120 > _options.SmokeFrames) _options.SmokeFrames = _frameCount + 120;
				// QA 开关：STONE_AI_PLAY_DEBUG=1/0 强制本次播放的 AI 调试叠加开关（未设置 = 用工程保存值/菜单当前值），便于开/关对照截图。
				string? aiPlayDebug = Environment.GetEnvironmentVariable("STONE_AI_PLAY_DEBUG");
				if (aiPlayDebug == "1") Flags.ShowAIDebug = true;
				else if (aiPlayDebug == "0") Flags.ShowAIDebug = false;
				StartPlay();
				Console.WriteLine("[取证] play-shot：IsPlaying=" + IsPlaying + "，Workspace=" + (Workspace != null) + "，ShowAIDebug=" + Flags.ShowAIDebug);
				DebugLog.Info("[取证] 播放态截图：已进入 F6 视口预览");
			}
			// ★ 在渲染之前把视口 RT / 设计分辨率对齐到"上一帧量到的面板尺寸"。
			//   面板（ImGui）在 Draw 之后才画，旧实现只在面板里调 EnsureViewportTarget ⇒
			//   本帧渲染永远用上一帧（甚至更旧）的尺寸：世界按旧 VR 绘制、叠加层按新尺寸绘制，
			//   表现就是"画布内容与 gizmo/网格整体错位、缩放不一致"（实测）。
			if (!IsPlaying) SyncViewportTargetBeforeRender();
			// ★ 编辑态自由比例视口：CameraBoundsOverride=视口 RT 像素空间；F6 运行时预览：VR=视口 RT
			//   （与 Player AutoVirtualResolution 同口径，铺满无信箱，见 SyncCameraSpaceOverride）。
			SyncCameraSpaceOverride();
			// ★ 每帧刷新"呈现矩形 + 相机呈现变换"（即使这一帧不重绘）。
			//   编辑器是按需重绘的：一次绘制可能发生在视口 RT 还没挂上 PresentTarget 的瞬间，
			//   之后若没有新的绘制（用户不动），相机里会一直留着"按窗口算"的呈现变换，
			//   而视口显示的是 RT 里的画面 ⇒ 取景框/网格按窗口比例画、比实际画面大"窗口÷RT"倍。
			if (!IsPlaying)
			{
				// 呈现矩形 + 活跃相机的呈现变换（唯一真源）。
				var rmPresent = RenderManager as StoneEngine.Rendering.RenderManager;
				MakeRequestedCameraPresent(rmPresent);
			}
			PollRenderingHotkeys();
			ApplyInputRouting();
			SyncGuiHost();
			if (++_dpiPollTick >= 30)
			{
				_dpiPollTick = 0;
				PollDpi();
			}
			PollPlayBuild();
			ProcessPlayExitRequest();
			ProcessPendingCanvasBake();
			if (++_hotReloadTick >= 30)
			{
				_hotReloadTick = 0;
				PollAssetChanges();
			}
			// --probe-camera：核对「相机取景框 == 实际渲染范围」的数值诊断（等场景/相机就绪后打一次）。
			if (_options.ProbeCamera && !_cameraProbed && _frameCount >= 40 && EditScene != null)
			{
				_cameraProbed = true;
				DumpCameraProbe();
			}
			// 标签层自检（--selfcheck-tabs / --tabs-shot）：等在图形设备/RenderManager 就绪的第 2 帧再跑
			if ((_options.TabsSelfCheck || _options.TabsShot) && !_tabsSelfCheckRan && _frameCount >= 2)
			{
				RunTabsSelfCheck(keepStateForShot: _options.TabsShot);
				if (_options.SmokeFrames < _frameCount + 3) _options.SmokeFrames = _frameCount + 3;
			}
			// 预览关卡的引用克隆跟随外壳改动（每帧最多重建一次）
			FlushPendingPreviewLevelRefresh();
			// 关卡槽回归（--selfcheck-levelslot）
			if ((_options.LevelSlotSelfCheck || _options.LevelSlotShot) && !_levelSlotSelfCheckRan && _frameCount >= 2)
			{
				RunLevelSlotSelfCheck(keepStateForShot: _options.LevelSlotShot);
				if (_options.SmokeFrames < _frameCount + 3) _options.SmokeFrames = _frameCount + 3;
			}
			// 场景外部改动回归（--selfcheck-stamp）
			if (_options.StampSelfCheck && !_stampSelfCheckRan && _frameCount >= 2)
			{
				RunSceneStampSelfCheck();
				if (_options.SmokeFrames < _frameCount + 3) _options.SmokeFrames = _frameCount + 3;
			}
			// 禁用子场景回归（--selfcheck-disabled / --disabled-shot）
			if ((_options.DisabledSelfCheck || _options.DisabledShot) && !_disabledSelfCheckRan && _frameCount >= 2)
			{
				RunDisabledSubSceneSelfCheck(keepStateForShot: _options.DisabledShot);
				if (_options.SmokeFrames < _frameCount + 3) _options.SmokeFrames = _frameCount + 3;
			}
			// 节点引用自检（--selfcheck-noderef）
			if (_options.NodeRefSelfCheck && !_nodeRefSelfCheckRan && _frameCount >= 2)
			{
				RunNodeReferenceSelfCheck();
				if (_options.SmokeFrames < _frameCount + 3) _options.SmokeFrames = _frameCount + 3;
			}
			// 模板 P2 自检（--selfcheck-tpl / --tpl-shot）
			if ((_options.TplSelfCheck || _options.TplShot) && !_tplSelfCheckRan && _frameCount >= 2)
			{
				RunTemplateSelfCheck(keepStateForShot: _options.TplShot);
				if (_options.SmokeFrames < _frameCount + 3) _options.SmokeFrames = _frameCount + 3;
			}
			// 图层管理面板取证（--layers-shot）：面板常开，配合 --shot 抓真实帧核对表格列排版
			// （2026-12-12 新增「Y排序」列后用于视觉回归；正式交互时不生效）。
			if (_options.LayersShot) Flags.ShowLayerManager = true;
			// 取证：用覆盖鼠标状态走一遍 ImGui 真实点击链路（悬停候选行 → 按下 → 松开 → 选中）。
			if (_options.PanelShot == "selection-picker"
				&& Environment.GetEnvironmentVariable("STONE_PICK_AUTOCLICK") == "1")
				StepSelectionPickerAutoClick();
			// 取证：无工程启动 → Home「新建项目」→ 向导三步 →「创建项目」的真实 ImGui 点击链路（复现用户创建失败）。
			if (Environment.GetEnvironmentVariable("STONE_HOME_WIZARD_AUTOCLICK") == "1")
				StepHomeWizardAutoClick();
			// 取证：添加节点对话框 → 真实点击名称输入框 → 跨 Esc repeat 窗口检查焦点与字符注入。
			if (Environment.GetEnvironmentVariable("STONE_ADDNODE_INPUT_PROBE") == "1")
				StepAddNodeInputFocusProbe();
			_frameCount++;
			if (_options.SmokeFrames > 0 && _frameCount >= _options.SmokeFrames)
			{
				if (_options.PlayShot)
				{
					// 播放态取证：打印运行时 AI 叠加统计（--play-shot 日志即可核对 overlay 是否真的画了、画了哪些节点/徽标）。
					AIOverlay.RuntimeAIDebugStats aiStats = AIOverlay.RuntimeStats;
					Console.WriteLine(
						$"[取证] AI 运行时叠加：frames={aiStats.DrawFrames} nodes={aiStats.NodesDrawn} names=[{string.Join(",", aiStats.DrawnNodeNames)}] autoAll={aiStats.AutoAll} selected={aiStats.SelectedNodeName ?? "-"} " +
						$"grids={aiStats.GridsDrawn} paths={aiStats.PathsDrawn} chase={aiStats.ChaseDrawn} perception={aiStats.PerceptionDrawn} fsm={aiStats.StateMachineDrawn} see={aiStats.CanSeeCount} hear={aiStats.CanHearCount} " +
						$"badge=[{aiStats.StateBadge ?? "-"}] chaseBadge=[{aiStats.ChaseBadge ?? "-"}]");
				}
				if (_options.RepaintTestFrames > 0)
				{
					// 失焦续帧验收：窗口不活跃时 MonoGame 会跳过 Draw，靠 InactiveRepaint 续帧。
					int updates = _frameCount;
					int drawn = RenderedFrameCount;
					int inactive = InactiveRepaintCount;
					bool pass = inactive >= Math.Max(1, updates / 2);
					Console.WriteLine($"[RepaintTest] updates={updates} rendered={drawn} inactive={inactive} " +
						$"winActive={IsActive} => {(pass ? "REPAINT_PASS" : "REPAINT_FAIL")}");
					if (!pass) Environment.ExitCode = 2;
				}
				Exit();
			}
			// 取证（--shot=&lt;png&gt;，配合 --smoke=N）：退出前抓一张真实帧，给 UI 改动留视觉证据。
			// 放在 _frameCount 自增之后，留 3 帧余量保证抓屏（下一帧渲染完回读）先于进程退出。
			if (_options.ShotPath is { Length: > 0 } shotPath
			    && _options.SmokeFrames > 3
			    && _frameCount >= _options.SmokeFrames - 3
			    && GetService<IImGuiSystem>() is ImGuiSystem shotSystem)
			{
				shotSystem.CaptureOutputPath = shotPath;
				DebugLog.Info("[取证] 整屏截图：" + shotPath);
			}
			// 视口 RT 取证（--viewport-shot=<png>）：在 Rendered 里"世界 → UI → 叠加层"画完之后存盘，
			// 因此不受 ImGui 面板布局/标签遮挡影响，UI 的像素坐标可以直接量。
			if (_options.ViewportShotPath is { Length: > 0 }
			    && _options.SmokeFrames > 3
			    && _frameCount >= _options.SmokeFrames - 3)
			{
				_viewportShotPending = true;
			}
			// 取证：视口 RT 截图在 Update 里直接补渲 + 存盘
			// （窗口失焦时 MonoGame 会跳过 Draw，面板也就不会走到"补渲染"这一步）。
			if (_viewportShotPending) RenderViewportNow();
			if (!IsPlaying && EditScene != null)
			{
				// 组合控件保存后的目录/预览刷新（Saved 事件只置脏，避免在 ImGui 帧内做重活）。
				if (_compositeCatalogDirty)
				{
					_compositeCatalogDirty = false;
					RefreshCompositeControls();
				}
				// ★ 顺序敏感：作用域守卫 → 画布控制器 → 视口 → Gizmo。
				//   守卫先跑，"这一击归谁"同帧确定；后面三者只读状态，不再互相猜。
				_canvasScopeController?.Update();
				_canvasEditController?.Update();
				_viewport.Update(new GameTime(), EditScene);
				_gizmo.Update();
				RefreshGuiDesignTransform();
				if (_guiPreviewDirty)
				{
					_guiPreviewDirty = false;
					RefreshGuiPreview(forceRebuild: true);
					RefreshOtherGuiDesktops();
				}
				GuiViewport?.Update();
			}
			else if (IsPlaying && PlayUseEditorCamera && _playEditorScene != null)
			{
				// 视口预览开启「使用编辑器相机」时：运行中仍允许滚轮缩放 / 中键平移自由相机观察结果，
				// 但不做节点拾取（运行态只读观察）。
				_viewport.Update(new GameTime(), _playEditorScene, allowPick: false);
			}
			// ★ 编辑器内：<b>只要不在播放态，控件事件一律不派发</b>。
			//   旧逻辑只在 GuiEditMode 下抑制 ⇒ 关掉「未选中 GUIDesktop 时隐藏界面」后
			//   GuiEditMode=false，控件绑定的脚本回调会真实执行（EXIT 按钮 → 脚本 RequestExit
			//   → 编辑器被关掉；IME 也被真实控件反复驱动）。
			//   交互反馈（hover/按下/原生操作）由 InputEnabled 单独控制，不受这里影响。
			bool suppressGuiDispatch = !IsPlaying;
			StoneEngine.GUI.GuiControlEvents.SuppressDispatch = suppressGuiDispatch;
			if (GuiPreview.IsBound) GuiPreview.InputEnabled = !(GuiEditMode && !IsPlaying);
			// IME 由进程共享钩子统一挂载：GUI 桌面与 ImGui 都作为消费者注册（设计态也挂，中文输入可用）。
			// ★ 不再由编辑器全局关闭：真正的问题不是"挂载"，而是辅助桌面（缩略图/预览）
			//   反复新建 Desktop 抢挂同一窗口的 WndProc 链或各自启停窗口 IME ——
			//   现在共享钩子统一做消费者仲裁，辅助桌面仍设 ImeHookEnabled=false（不注册消费者）。
			SyncTileEditJournal();
			if (!IsPlaying)
			{
				_tilePaint?.Update();
			}
		};
		if (ImGui != null)
		{
			_ui = new EditorUi(this);
			// MSDF 字体资产（.msdf）：按资产名从工程 Content 加载；TextRenderer 据此对"指定了 .msdf 字体的控件"走距离场路径。
		StoneEngine.GUI.GuiFonts.MsdfProvider = assetName =>
		{
			try
			{
				string name = System.IO.Path.GetFileNameWithoutExtension(assetName);
				string dir = System.IO.Path.Combine(Project?.RootPath ?? string.Empty,
					"Data", "Content", "EngineContent", "Fonts", "MSDF");
				string path = System.IO.Path.Combine(dir, name + ".msdf");
				if (!System.IO.File.Exists(path)) path = System.IO.Path.Combine(dir, name + ".json");
				return System.IO.File.Exists(path) ? StoneEngine.Rendering.Text.MsdfFont.Load(GraphicsDevice, path) : null;
			}
			catch { return null; }
		};
		StoneEngine.Rendering.Text.TextRenderer.MsdfFontResolver = StoneEngine.GUI.GuiFonts.MsdfForFont;		InactiveRepaintEnabled = true;   // 失焦续帧（≈10fps，可在视图菜单关闭）
		if (_options.RepaintTestFrames > 0)
		{
			// 仅 --repaint-test：假装失焦 + 取消 0.1s 节流，逐帧验证续帧链路。
			ForceInactiveRepaintForTest = true;
			InactiveRepaintInterval = 0;
		}
		ImGui.OnFrame += _ui.Draw;
			// 遮罩压在面板之上；浮窗最后画（两者都用前景 draw list，订阅顺序即层级）。
			ImGui.OnFrame += DrawRuntimeMask;
			ImGui.OnFrame += DrawToast;
			// 异常弹窗必须是最后一个订阅者：前面任何面板异常被 ImGuiSystem 逐个隔离后，它仍能画在最上层。
			ImGui.OnFrame += DrawExceptionDialog;
		}
		ForceInputFocused = _options.SelfCheck || _options.SmokeFrames > 0;
		if (_options.SelfCheck)
		{
			RunSelfCheck();
			SelfCheckRuntimeExit();
			StartTrackEditorSmoke();
		}
		if (_options.TileMapCreateShot)
		{
			StartTileMapCreateShot();
		}
		if (_options.TileMapFallbackShot)
		{
			StartTileMapFallbackShot();
		}
		InstallExceptionGuardSmoke();
		void Scan(Assembly assembly)
		{
			registered += Registry.ScanAssembly(assembly, out List<Type> skipped);
			skippedTypes.AddRange(skipped);
		}
	}

	/// <summary>
	/// 请求烘焙画布（<b>延迟到下一次 Ticking</b> 执行）。
	/// <para>
	/// 为什么不能就地烤：<see cref="Canvas.Bake"/> 要切换 RenderTarget 并自开 SpriteBatch，
	/// 而调用点（检查器按钮）在 ImGui 绘制帧内、正处在别人的批次里。
	/// </para>
	/// </summary>
	/// <param name="canvas">要烘焙的画布。</param>
	/// <param name="mode">预览（实底 + 打开纹理查看器）或导出（透明底 + 写 Content/Exports 并注册）。</param>
	public void RequestCanvasBake(Canvas canvas, CanvasEdit.CanvasBakeMode mode = CanvasEdit.CanvasBakeMode.Export)
	{
		_pendingCanvasBake = canvas;
		_pendingCanvasBakeMode = mode;
	}

	/// <summary>最近一次画布 PNG 导出的绝对路径（面板状态行显示用）。</summary>
	public string? LastCanvasExportPath => _lastCanvasExportPath;
	private string? _lastCanvasExportPath;

	/// <summary>最近一次烘焙预览的图片路径（临时目录，不进 Content）。</summary>
	public string? LastCanvasPreviewPath => _lastCanvasPreviewPath;
	private string? _lastCanvasPreviewPath;

	/// <summary>
	/// 写节点自身属性（节点级 <c>[SceneProperty]</c>）：落文档 + 同步实况（走标准属性通道，含撤销外的副作用）。
	/// </summary>
	/// <param name="nodeGuid">节点 Guid。</param>
	/// <param name="propertyName">属性名。</param>
	/// <param name="value">新值。</param>
	/// <returns>是否写入成功（文档节点不存在 / 类型键解析失败时 false）。</returns>
	public bool SetNodeProperty(Guid nodeGuid, string propertyName, object? value)
	{
		if (Document == null) return false;
		var doc = FindDocNode(Document, nodeGuid);
		if (doc == null) return false;
		string? typeKey = NodePropertyKeyFor(doc);
		if (string.IsNullOrEmpty(typeKey)) return false;
		SetProperty(nodeGuid, typeKey!, propertyName, value);
		return true;
	}

	/// <summary>画布图元右键菜单请求（控制器置位，UI 层弹菜单后清除）。</summary>
	/// <summary>画布右键菜单请求（控制器置位，UI 层弹菜单后清除）。</summary>
	public CanvasEdit.CanvasContextMenuKind CanvasContextMenuRequest { get; private set; }

	/// <summary>是否已请求弹菜单。</summary>
	public bool CanvasContextMenuRequested => CanvasContextMenuRequest != CanvasEdit.CanvasContextMenuKind.None;

	/// <summary>请求在鼠标处弹菜单：命中图元 = 图元菜单；空白烘焙区 = 新建菜单。</summary>
	public void RequestCanvasContextMenu(CanvasEdit.CanvasContextMenuKind kind) => CanvasContextMenuRequest = kind;

	/// <summary>清除右键菜单请求（菜单关闭后调用）。</summary>
	public void ClearCanvasContextMenu() => CanvasContextMenuRequest = CanvasEdit.CanvasContextMenuKind.None;

	/// <summary>本帧命中的画布对齐线（叠加层绘制用；未拖拽时为空）。</summary>
	public IReadOnlyList<CanvasEdit.CanvasSnapGuide> CanvasGuides
		=> _canvasEditController?.Guides ?? Array.Empty<CanvasEdit.CanvasSnapGuide>();

	/// <summary>本次拖拽的吸附目标锚点（叠加层可视化用；非拖拽时为空）。</summary>
	public IReadOnlyList<Microsoft.Xna.Framework.Vector2> CanvasSnapTargets
		=> _canvasEditController?.SnapTargets ?? Array.Empty<Microsoft.Xna.Framework.Vector2>();

	/// <summary>本帧命中的目标锚点（叠加层高亮用；没有命中为 null）。</summary>
	public Microsoft.Xna.Framework.Vector2? CanvasHitAnchor => _canvasEditController?.HitAnchor;

	/// <summary>被拖拽图元自己的锚点（随拖拽实时更新；非拖拽时为空）。</summary>
	public IReadOnlyList<Microsoft.Xna.Framework.Vector2> CanvasDragAnchors
		=> _canvasEditController?.DragAnchors ?? Array.Empty<Microsoft.Xna.Framework.Vector2>();


	/// <summary>
	/// 编辑器当前交互作用域（<b>唯一</b>的"在编辑什么"状态）。
	/// <para>场景作用域下节点 Gizmo 永远可达；画布内容作用域下左键全归画布、节点 Gizmo 降为不可拖轮廓。</para>
	/// </summary>
	public SceneViewport.EditorScope Scope { get; private set; } = SceneViewport.EditorScope.Scene;

	/// <summary>是否处于画布内容编辑作用域。</summary>
	public bool IsCanvasContentScope => Scope.IsCanvasContent;

	/// <summary>当前画布编辑会话（仅在内容编辑作用域下有值）。</summary>
	public CanvasEdit.CanvasEditSession? ActiveCanvasSession
		=> Scope.IsCanvasContent && Scope.CanvasNodeGuid.HasValue
			? GetOrCreateCanvasSession(Scope.CanvasNodeGuid.Value)
			: null;

	/// <summary>按节点缓存画布编辑会话：切节点不丢未保存改动（场景重建后由会话自行重放）。</summary>
	private readonly Dictionary<Guid, CanvasEdit.CanvasEditSession> _canvasSessions = new();

	private CanvasEdit.CanvasEditController? _canvasEditController;
	private CanvasNode? _canvasPanelProbeNode;
	private CanvasEdit.CanvasScopeController? _canvasScopeController;

	/// <summary>取/建该画布节点的编辑会话（跨帧保留）。</summary>
	/// <param name="nodeGuid">画布节点 Guid。</param>
	public CanvasEdit.CanvasEditSession GetOrCreateCanvasSession(Guid nodeGuid)
	{
		if (!_canvasSessions.TryGetValue(nodeGuid, out var session))
		{
			session = new CanvasEdit.CanvasEditSession(this, nodeGuid);
			_canvasSessions[nodeGuid] = session;
		}
		return session;
	}

	/// <summary>保存当前画布编辑会话（失败只记日志，不打断 UI）。</summary>
	public void SaveCanvasEdits()
	{
		string? error = ActiveCanvasSession?.Save();
		if (!string.IsNullOrEmpty(error)) DebugLog.Warn("[画布] 保存失败：" + error);
	}

	/// <summary>
	/// 把所有<b>有未保存改动</b>的画布编辑会话落盘（保存工程时调用）。
	/// <para>只保存当前会话会漏掉"切到别的节点再保存工程"这条常见路径 —— 那些改动只存在于
	/// <c>_unsaved</c> 快照里，不写盘就等于丢失。</para>
	/// </summary>
	public void SaveAllCanvasEdits()
	{
		if (RejectWriteDuringPlay("保存画布"))
		{
			return;
		}
		foreach (CanvasEdit.CanvasEditSession session in _canvasSessions.Values)
		{
			if (!session.IsDirty) continue;
			string? error = session.Save();
			if (!string.IsNullOrEmpty(error)) DebugLog.Warn("[画布] 保存失败：" + error);
		}
	}

	/// <summary>放弃当前画布会话的未保存改动（重读磁盘）。</summary>
	public void DiscardCanvasEdits() => ActiveCanvasSession?.Discard();

	/// <summary>
	/// 进入画布内容编辑作用域（双击内容区 / Tab / 面板按钮三个入口共用）。
	/// </summary>
	/// <param name="nodeGuid">画布节点 Guid。</param>
	/// <param name="reason">失败原因（成功时为空串）。</param>
	/// <returns>是否进入成功。</returns>
	public bool EnterCanvasContent(Guid nodeGuid, out string reason)
	{
		reason = string.Empty;
		if (IsPlaying) { reason = "预览中不能编辑矢量内容（先按 F6 退出预览）"; return false; }
		if (FindLiveNode(nodeGuid) is not CanvasNode node) { reason = "目标不是画布节点"; return false; }
		if (string.IsNullOrWhiteSpace(node.ShapeAssetName)) { reason = "节点未绑定矢量内容（先在检查器里新建/选择资产）"; return false; }

		var session = GetOrCreateCanvasSession(nodeGuid);
		if (session.Asset == null) { reason = "矢量内容未装载（文件缺失或解析失败）"; return false; }

		// 防御：上一段拖拽若还挂着，先按"取消"收尾（不产生撤销条目）
		_canvasEditController?.CancelDrag();

		SelectedNodeGuid = nodeGuid;
		Scope = SceneViewport.EditorScope.CanvasContent(nodeGuid);
		return true;
	}

	/// <summary>
	/// 退出画布内容编辑作用域（唯一退出实现，所有入口都走它）。
	/// </summary>
	/// <param name="reason">退出原因（写日志 + 自检断言）。</param>
	public void ExitCanvasContent(SceneViewport.CanvasScopeExitReason reason)
	{
		if (!Scope.IsCanvasContent) return;

		_canvasEditController?.CancelDrag();
		Scope = SceneViewport.EditorScope.Scene;
		DebugLog.Info("[画布] 退出内容编辑：" + reason);
	}

	/// <summary>
	/// 为画布节点新建一份矢量内容资产（<c>Content/Canvas/&lt;guid8&gt;.cvsh</c>），
	/// 写盘 → 刷新目录 → 写回节点属性 → 绑定到实况节点。
	/// </summary>
	/// <param name="nodeGuid">画布节点 Guid。</param>
	public void CreateCanvasAssetFor(Guid nodeGuid)
	{
		if (FindLiveNode(nodeGuid) is not CanvasNode node || Project == null) return;

		string shortId = nodeGuid.ToString("N").Substring(0, 8);
		string name = "Canvas/" + shortId;
		var asset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault(name);
		string path = Path.Combine(Project.ContentDir, "Canvas", shortId + ".cvsh");

		string? error = CanvasEdit.CanvasShapeAssetWriter.SaveToFile(asset, path);
		if (error != null)
		{
			DebugLog.Warn("[画布] 新建矢量内容失败：" + error);
			return;
		}

		RefreshCatalog();

		SceneNodeData doc = Document == null ? null : FindDocNode(Document, nodeGuid);
		if (doc != null)
			SetProperty(nodeGuid, NodePropertyKeyFor(doc), "ShapeAssetName", name);

		// SetProperty 的重绑依赖资源管理器缓存时序：这里兜底直接挂上，保证"新建即可编辑"
		if (node.ShapeAsset == null) node.SetShapeAsset(asset);
		// 会话按需缓存；不进入内容编辑作用域（新建后仍由用户双击/点按钮进入）
		_ = GetOrCreateCanvasSession(nodeGuid);
		DebugLog.Info($"[画布] 已新建矢量内容《{name}》→ {path}");
	}

	/// <summary>从骨骼资产的全部动画生成一份标准 .asm 骨骼状态机并打开既有图编辑器（转发 EditorUi）。</summary>
	public bool CreateSkeletalStateMachineFromSkeleton(string skeletonUri) => _ui?.CreateSkeletalStateMachineFromSkeleton(skeletonUri) ?? false;

	public void OpenTextureViewer(string uri)
	{
		_ui?.OpenTextureViewer(uri);
	}

	/// <summary>打开纹理查看器并强制重读磁盘（同一路径内容已变的场景，如画布预览重复烘焙）。</summary>
	public void OpenTextureViewerFresh(string uri)
	{
		_ui?.OpenTextureViewerFresh(uri);
	}

	/// <summary>该文件是否有已打开的纹理查看器（自检断言"预览真的开了窗口"）。</summary>
	public bool HasOpenTextureViewer(string uri) => _ui?.HasOpenTextureViewer(uri) == true;

	/// <summary>打开 AI 工作台（转发到 <see cref="EditorUi.OpenAIWorkbench"/>）。</summary>
	/// <param name="uri"><c>.ainav</c> / <c>.aifsm</c> 绝对路径；null = 保持当前资产或自动选 Catalog 首个。</param>
	/// <param name="tab">页签：0 = 导航网格、1 = 追击预览、2 = 状态机；null = 保持当前页签。</param>
	public void OpenAIWorkbench(string? uri = null, int? tab = null) => _ui?.OpenAIWorkbench(uri, tab);

	/// <summary>AI 工作台面板实例（EditorUi 尚未创建时为 null）。</summary>
	public StoneEngine.Editor.AI.AIWorkbenchPanel? AIWorkbench => _ui?.AIWorkbench;

	/// <summary>自检冒烟：打开 AI 工作台并让真实 ImGui 帧绘制若干帧（PASS/FAIL 由 EditorUi 打印）。</summary>
	/// <param name="frames">保持绘制的帧数。</param>
	/// <returns>面板已就绪并成功调度冒烟时 true。</returns>
	public bool SelfCheckSmokeAIWorkbench(int frames = 6) => _ui?.SelfCheckSmokeAIWorkbench(frames) ?? false;

	/// <summary>消费延迟烘焙队列（Ticking 调用；自检也直接调用来覆盖"按钮 → 队列 → 烘焙"这条真实路径）。</summary>
	/// <returns>本次导出结果；队列为空或预览模式时 null。</returns>
	private CanvasEdit.CanvasExportResult? ProcessPendingCanvasBake()
	{
		Canvas canvas = _pendingCanvasBake;
		CanvasEdit.CanvasBakeMode mode = _pendingCanvasBakeMode;
		_pendingCanvasBake = null;
		_pendingCanvasBakeMode = CanvasEdit.CanvasBakeMode.Export;
		if (canvas == null)
		{
			return null;
		}

		if (mode == CanvasEdit.CanvasBakeMode.Preview)
		{
			string? previewPath = PreviewCanvas(canvas);
			return previewPath == null
				? new CanvasEdit.CanvasExportResult(null, null, false, 0, 0, "烘焙预览失败（详见控制台日志）")
				: new CanvasEdit.CanvasExportResult(previewPath, null, false, 0, 0, null);
		}

		CanvasEdit.CanvasExportResult result = ExportCanvasPng(canvas);
		if (!result.Ok)
		{
			DebugLog.Warn("[编辑器] 画布导出未完成：" + result.Error);
		}
		return result;
	}

	/// <summary>
	/// 烘焙预览：烤到<b>临时目录</b>并打开纹理查看器（<b>不进 Content、不注册资产</b>）。
	/// <para>
	/// 底色用资产背景色（实底便于看清边缘）；查看器本身有棋盘背景，透明图也看得清。
	/// 预览文件固定同名覆盖 + 查看器强制重读，重复点击不会堆一串窗口。
	/// </para>
	/// </summary>
	/// <param name="canvas">要预览的画布（须在活动 SpriteBatch 之外调用）。</param>
	/// <returns>预览 PNG 的绝对路径；失败返回 null。</returns>
	public string? PreviewCanvas(Canvas canvas)
	{
		if (canvas == null) return null;
		try
		{
			using Texture2D texture = canvas.BakeToTexture2D(GraphicsDevice);
			string dir = Path.Combine(Path.GetTempPath(), "stone_canvas_preview");
			Directory.CreateDirectory(dir);
			string path = Path.Combine(dir, CanvasExportBaseName(canvas) + "_preview.png");
			using (FileStream stream = File.Create(path))
			{
				texture.SaveAsPng(stream, texture.Width, texture.Height);
			}
			_lastCanvasPreviewPath = path;
			DebugLog.Info($"[编辑器] 画布预览已生成（{texture.Width}×{texture.Height}）：{path}");
			OpenTextureViewerFresh(path);
			return path;
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[编辑器] 画布预览失败：" + ex.GetType().Name + ": " + ex.Message);
			return null;
		}
	}

	/// <summary>
	/// 把画布内容烘焙成 PNG 写入 <c>Content/Exports/</c>，<b>并立即刷新资产目录</b>让它成为可用资产名。
	/// <para>
	/// <b>为什么必须 RefreshCatalog</b>：导出产物唯一的消费方式是"资产名"（Sprite / GUI / 粒子 / 动画
	/// 全都按名经 <c>IResourceManager</c> 解析）。不刷新目录 ⇒ <c>assets.json</c> 里没有这条记录，
	/// <c>BuildPreflight</c> 会把引用它的 Sprite 判成"资产引用缺失"并 fail-fast ——
	/// 文件明明躺在 Content 里，却挡住 F5 构建，这就是那条假 error。
	/// </para>
	/// <para>
	/// 产物命名：<c>Content/Exports/&lt;画布名&gt;_bake.png</c> → 资产名 <c>Exports/&lt;画布名&gt;_bake</c>
	/// （资产名是"相对 Content 去扩展名"，与 <see cref="Data.AssetCatalog"/> 的索引规则同一口径）。
	/// 同名覆盖：重复导出同一画布不会堆文件，引用方也还是同一个资产名。
	/// </para>
	/// </summary>
	/// <param name="canvas">要导出的画布（须在活动 SpriteBatch 之外调用，Ticking 阶段最安全）。</param>
	/// <returns>导出结果；失败时 <see cref="CanvasEdit.CanvasExportResult.Error"/> 非空。</returns>
	public CanvasEdit.CanvasExportResult ExportCanvasPng(Canvas canvas)
	{
		if (canvas == null)
		{
			return new CanvasEdit.CanvasExportResult(null, null, false, 0, 0, "画布为空");
		}

		string? path = null;
		string baseName = CanvasExportBaseName(canvas);
		string assetName = "Exports/" + baseName + "_bake";
		try
		{
			// ★ 透明底：这张 png 是"纹理"（Sprite / GUI / 粒子），实底会贴出一块不透明黑板
			using Texture2D texture = canvas.BakeToTexture2D(GraphicsDevice, null, Microsoft.Xna.Framework.Color.Transparent);

			// ★ 导出到项目内容目录（`Content/Exports/`），不再塞 %TEMP% ——
			//   临时目录对用户是"隐藏且难搜"的，导出产物就应该落在工程里、路径可预期。
			string dir = Path.Combine(Project?.ContentDir ?? AppContext.BaseDirectory, "Exports");
			Directory.CreateDirectory(dir);
			path = Path.Combine(dir, baseName + "_bake.png");
			using (FileStream stream = File.Create(path))
			{
				texture.SaveAsPng(stream, texture.Width, texture.Height);
			}

			// ★ 导出即注册：不刷新目录，assetName 在 Catalog / assets.json 里都不存在。
			RefreshCatalog();
			bool registered = Catalog?.Find(assetName) != null;
			if (!registered)
			{
				return new CanvasEdit.CanvasExportResult(path, assetName, false, texture.Width, texture.Height,
					$"PNG 已写出但资产目录未收录《{assetName}》（assets.json 无此名，检查 Content 扫描白名单）");
			}

			_lastCanvasExportPath = path;
			DebugLog.Info($"[编辑器] 画布已导出 PNG（{texture.Width}×{texture.Height}，透明底）：{path}；资产名《{assetName}》");
			return new CanvasEdit.CanvasExportResult(path, assetName, true, texture.Width, texture.Height, null);
		}
		catch (Exception ex)
		{
			return new CanvasEdit.CanvasExportResult(path, assetName, false, 0, 0,
				ex.GetType().Name + ": " + ex.Message);
		}
	}

	/// <summary>
	/// 导出文件名/资产名的主干：优先节点绑定的资产名，其次矢量资产自身的名字，
	/// 都没有才退化成 <c>canvas</c>（未保存的新画布也要有稳定、可预期的产物名）。
	/// </summary>
	private static string CanvasExportBaseName(Canvas canvas)
	{
		string? source = canvas.Owner?.ShapeAssetName;
		if (string.IsNullOrWhiteSpace(source)) source = canvas.ShapeAsset?.Name;
		if (string.IsNullOrWhiteSpace(source)) source = "canvas";
		return source.Replace('/', '_').Replace('\\', '_');
	}

	/// <summary>
	/// 导出后的资产名（<c>Exports/&lt;画布名&gt;_bake</c>），<b>纯计算、不烘焙</b>：
	/// 供面板显示 / "复制资产名"按钮用，避免为了看一眼名字就先写一个文件。
	/// </summary>
	/// <param name="canvas">画布。</param>
	/// <returns>资产名（与 <see cref="ExportCanvasPng"/> 写出的名字一定一致）。</returns>
	public string CanvasExportAssetName(Canvas canvas) => "Exports/" + CanvasExportBaseName(canvas) + "_bake";

	private void RunCompositeSceneSelfCheck(string root)
	{
		string scenesDir = Project?.ScenesDir ?? Path.Combine(root, "Data", "Scenes");
		Directory.CreateDirectory(scenesDir);
		string subScenePath = Path.Combine(scenesDir, "ComboSub.scene.json");
		string rootScenePath = Path.Combine(scenesDir, "ComboRoot.scene.json");
		string transformKey = SceneComponentRegistry.DefaultKey(typeof(Transform));
		SceneDocument subDoc = new SceneDocument
		{
			Name = "ComboSub"
		};
		subDoc.Root.Children.Add(new SceneNodeData
		{
			Name = "SubHero",
			Components = 
			{
				new SceneComponentData
				{
					Type = transformKey
				}
			}
		});
		SceneAssetSerializer.SaveToFile(subDoc, subScenePath);
		SceneDocument rootDoc = new SceneDocument
		{
			Name = "ComboRoot",
			ClearColor = "#204060ff"
		};
		rootDoc.Root.Children.Add(new SceneNodeData
		{
			Name = "RootHero",
			Components = 
			{
				new SceneComponentData
				{
					Type = transformKey
				}
			}
		});
		rootDoc.SubScenes.Add(new SceneSubSceneRef
		{
			Path = "ComboSub.scene.json",
			Order = 0,
			Name = "Sub"
		});
		SceneAssetSerializer.SaveToFile(rootDoc, rootScenePath);
		OpenScene(rootScenePath, guardUnsaved: false);
		List<EditorScene> scenes = EnumerateEditScenes().ToList();
		if (Workspace == null || Workspace.Graph.Count != 2)
		{
			throw new InvalidOperationException($"[SelfCheck] 组合场景未装载（工作区场景数={Workspace?.Graph.Count}）");
		}
		if (scenes.Count != 2)
		{
			throw new InvalidOperationException($"[SelfCheck] 编辑场景树未建立（实况场景数={scenes.Count}）");
		}
		if (scenes[0].EditorCamera == null)
		{
			throw new InvalidOperationException("[SelfCheck] 根编辑场景缺少自由相机");
		}
		if (scenes[1].HasFreeCamera)
		{
			throw new InvalidOperationException("[SelfCheck] 子场景不应创建自由相机（会与根相机争抢渲染）");
		}
		if (scenes[1].ParentScene != scenes[0])
		{
			throw new InvalidOperationException("[SelfCheck] 子编辑场景未挂到根场景下");
		}
		Node subHero = scenes[1].NodesSnapshot.FirstOrDefault((Node n) => n.Name == "SubHero") ?? throw new InvalidOperationException("[SelfCheck] 子场景节点未构建");
		if (FindLiveNode(subHero.Guid) == null)
		{
			throw new InvalidOperationException("[SelfCheck] 跨场景 FindLiveNode 失败");
		}
		EditorScene? editorScene = FindOwnerScene(subHero.Guid);
		if (editorScene == null || editorScene.GraphNode?.Depth != 1)
		{
			throw new InvalidOperationException("[SelfCheck] 节点所属场景反查失败（应落在子场景）");
		}
		SelectNode(subHero.Guid);
		SceneGraphNode? activeSceneNode = ActiveSceneNode;
		if (activeSceneNode == null || activeSceneNode.Depth != 1)
		{
			throw new InvalidOperationException($"[SelfCheck] 选中子场景节点后未切换到该子场景（活动层深={ActiveSceneNode?.Depth}）");
		}
		if (Document?.Name != "ComboSub")
		{
			throw new InvalidOperationException("[SelfCheck] 选中子场景节点后活动文档非 ComboSub（" + Document?.Name + "）");
		}
		SetProperty(subHero.Guid, transformKey, "Position", new Microsoft.Xna.Framework.Vector3(11f, 22f, 0f));
		if (FindDocNode(Document, subHero.Guid) == null)
		{
			throw new InvalidOperationException("[SelfCheck] 子场景节点未出现在活动文档中");
		}
		if (!Workspace.IsDirty(ActiveSceneNode))
		{
			throw new InvalidOperationException("[SelfCheck] 修改子场景后未标脏");
		}
		if (Workspace.IsDirty(Workspace.Root))
		{
			throw new InvalidOperationException("[SelfCheck] 未修改的根场景被误标脏");
		}
		int savedCount = SaveAllScenes();
		if (savedCount < 1)
		{
			throw new InvalidOperationException($"[SelfCheck] SaveAllScenes 未写盘（{savedCount}）");
		}
		SceneDocument persisted = SceneAssetSerializer.LoadFromFile(subScenePath);
		if (!(from c in persisted.Root.Children.Where((SceneNodeData n) => n.Name == "SubHero").SelectMany((SceneNodeData n) => n.Components)
			where c.Type == transformKey
			select c).Any((SceneComponentData c) => c.Properties.TryGetValue("Position", out var value) && SceneAssetSerializer.ValueToClr(value, typeof(Microsoft.Xna.Framework.Vector3)) is Microsoft.Xna.Framework.Vector3 vector && Math.Abs(vector.X - 11f) < 0.001f && Math.Abs(vector.Y - 22f) < 0.001f))
		{
			throw new InvalidOperationException("[SelfCheck] 子场景改动未落到磁盘（保存链路断了）");
		}
		string extraPath = Path.Combine(scenesDir, "ComboExtra.scene.json");
		SceneDocument extraDoc = new SceneDocument
		{
			Name = "ComboExtra"
		};
		extraDoc.Root.Children.Add(new SceneNodeData
		{
			Name = "ExtraA",
			Components = 
			{
				new SceneComponentData
				{
					Type = transformKey
				}
			}
		});
		SceneAssetSerializer.SaveToFile(extraDoc, extraPath);
		SetActiveScene(Workspace.Root);
		if (!AddSubSceneReference(extraPath, "Extra"))
		{
			throw new InvalidOperationException("[SelfCheck] 添加子场景引用失败");
		}
		if (Workspace.Graph.Count != 3 || EnumerateEditScenes().Count() != 3)
		{
			throw new InvalidOperationException($"[SelfCheck] 添加引用后未重建（图={Workspace.Graph.Count}，实况={EnumerateEditScenes().Count()}，应均为 3）");
		}
		if (!Workspace.IsDirty(Workspace.Root))
		{
			throw new InvalidOperationException("[SelfCheck] 添加引用后根场景未标脏（引用不会被保存）");
		}
		SceneGraphNode extraNode = Workspace.FindNodeByPath(extraPath);
		if (extraNode == null || !MoveSubScene(extraNode, -1))
		{
			throw new InvalidOperationException("[SelfCheck] 子场景上移失败");
		}
		string orderNow = string.Join(",", from c in Workspace.Root.Children
			orderby c.Order
			select c.DisplayName);
		if (orderNow != "Extra,Sub")
		{
			throw new InvalidOperationException("[SelfCheck] 排序结果异常（" + orderNow + "，应为 Extra,Sub）");
		}
		SetSubSceneEnabled(Workspace.FindNodeByPath(subScenePath), enabled: false);
		if (Workspace.EnumerateEnabled().Any((SceneGraphNode n) => n.DisplayName == "Sub"))
		{
			throw new InvalidOperationException("[SelfCheck] 禁用后 Sub 仍参与装配");
		}
		if (EnumerateEditScenes().Count() != 2)
		{
			throw new InvalidOperationException($"[SelfCheck] 禁用后编辑场景树未收缩（{EnumerateEditScenes().Count()}，应为 2）");
		}
		if (FindLiveNode(subHero.Guid) != null)
		{
			throw new InvalidOperationException("[SelfCheck] 禁用后子场景节点仍在实况树中");
		}
		if (Workspace.Graph.Count != 3)
		{
			throw new InvalidOperationException("[SelfCheck] 禁用不应把场景移出图（仍应可恢复）");
		}
		SetSubSceneEnabled(Workspace.FindNodeByPath(subScenePath), enabled: true);
		if (EnumerateEditScenes().Count() != 3)
		{
			throw new InvalidOperationException($"[SelfCheck] 重新启用后编辑场景树未恢复（{EnumerateEditScenes().Count()}）");
		}
		if (!RemoveSubSceneReference(Workspace.FindNodeByPath(extraPath)))
		{
			throw new InvalidOperationException("[SelfCheck] 移除子场景引用失败");
		}
		if (Workspace.Graph.Count != 2 || EnumerateEditScenes().Count() != 2)
		{
			throw new InvalidOperationException($"[SelfCheck] 移除引用后场景数={Workspace.Graph.Count}/实况={EnumerateEditScenes().Count()}（应均为 2）");
		}
		if (!File.Exists(extraPath))
		{
			throw new InvalidOperationException("[SelfCheck] 移除引用不应删除磁盘文件");
		}
		if (ScenePanel.NextClearColorForInheritToggle(inheritChecked: true, new Microsoft.Xna.Framework.Color(1, 2, 3)).HasValue)
		{
			throw new InvalidOperationException("[SelfCheck] 勾选「继承上层」应写入 null（= 本场景不指定）");
		}
		Microsoft.Xna.Framework.Color? solidified = ScenePanel.NextClearColorForInheritToggle(inheritChecked: false, new Microsoft.Xna.Framework.Color(32, 48, 64));
		if (!solidified.HasValue || solidified.Value.R != 32 || solidified.Value.G != 48)
		{
			throw new InvalidOperationException("[SelfCheck] 取消「继承上层」应固化为当前会继承到的颜色");
		}
		Microsoft.Xna.Framework.Color? fallback = ScenePanel.NextClearColorForInheritToggle(inheritChecked: false, null);
		if (!fallback.HasValue || fallback.Value != Microsoft.Xna.Framework.Color.Black)
		{
			throw new InvalidOperationException("[SelfCheck] 取消继承且上层无显式值时应固化为黑");
		}
		Console.WriteLine("[SelfCheck] 清屏色继承切换 PASS：勾选→不指定(null)、取消→固化为继承色(无则黑)");
		Console.WriteLine("[SelfCheck] 场景管理 PASS：添加/移除子场景引用、顺序调整、启用禁用 —— 图与实况场景树同步重建，磁盘文件保留");
		// ★ 标签模型下的"打开"语义：已在当前工作区的子场景 ⇒ 就地定位（不重建、不丢改动、不新增标签）。
		//   旧断言是"点取消就不替换"，那是整树替换时代的护栏；现在"不丢改动"由标签+脏标记本身保证。
		SceneWorkspace wsBefore = Workspace;
		Guid rootDocGuidBefore = Workspace.Root.Document.Guid;
		int tabsBefore = _tabs.Count;
		Workspace.MarkActiveDirty();
		UnsavedConfirmOverride = (string _) => false;
		OpenScene(subScenePath);
		if (!ReferenceEquals(Workspace, wsBefore) || Workspace.Root.Document.Guid != rootDocGuidBefore || _tabs.Count != tabsBefore)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 打开已装载的子场景不应重建工作区/新增标签（tabs {tabsBefore}→{_tabs.Count}，根文档Guid 变={(Workspace.Root.Document.Guid != rootDocGuidBefore)}）");
		}
		if ((Document?.Name ?? string.Empty) != "ComboSub" || !Workspace.HasUnsavedChanges)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 打开子场景未定位到该场景或丢了脏标记（当前 {Document?.Name}，dirty={Workspace.HasUnsavedChanges}）");
		}
		UnsavedConfirmOverride = null;
		Console.WriteLine("[SelfCheck] 场景打开语义 PASS：已装载子场景→就地定位（工作区/脏标记/标签数不变）+ 不再做未保存替换确认");
		Directory.CreateDirectory(Project.ScenesDir);
		string first = NextSceneFileName(Project);
		string firstFull = Path.Combine(Project.ScenesDir, first);
		if (File.Exists(firstFull))
		{
			throw new InvalidOperationException("[SelfCheck] NextSceneFileName 返回了已存在的文件（" + first + "）");
		}
		File.WriteAllText(firstFull, "{}");
		string second = NextSceneFileName(Project);
		if (second == first || File.Exists(Path.Combine(Project.ScenesDir, second)))
		{
			throw new InvalidOperationException($"[SelfCheck] NextSceneFileName 未跳过已占用的名字（{first} → {second}）");
		}
		File.Delete(firstFull);
		Console.WriteLine("[SelfCheck] 新建场景命名 PASS：默认 " + first + "，被占用后跳到 " + second);
		OpenScene(rootScenePath, guardUnsaved: false);
		AddSubSceneReference(extraPath, "Extra");
		SetActiveScene(Workspace.FindNodeByPath(subScenePath) ?? Workspace.Root);
		SelectNode(subHero.Guid);
		ForceAddComponentPopupOnce = true;
		AddComponent(subHero.Guid, "StoneEngine.Particles.ParticleSystem");
		AddNode(null);
		Guid probeGuid = SelectedNodeGuid ?? throw new InvalidOperationException("[SelfCheck] AddNode 后没有选中节点");
		AddComponent(probeGuid, "StoneEngine.Physics.RigidBody2D");
		Type bodyType = Registry.Resolve("StoneEngine.Physics.RigidBody2D") ?? throw new InvalidOperationException("[SelfCheck] 组件注册表解析不到 RigidBody2D");
		ScenePropertyInfo flagsInfo = ScenePropertyReflection.GetProperties(bodyType).FirstOrDefault((ScenePropertyInfo p) => ScenePropertyFlags.IsFlagsEnum(p.PropertyType)) ?? throw new InvalidOperationException("[SelfCheck] RigidBody2D 没有 [Flags] 枚举属性 —— 多选编辑器没有入口");
		if (!flagsInfo.CanWriteEffective)
		{
			throw new InvalidOperationException("[SelfCheck] " + flagsInfo.Name + " 不可写，面板改了存不下来");
		}
		IReadOnlyList<ScenePropertyFlags.FlagOption> flagOptions = ScenePropertyFlags.EnumerateFlags(flagsInfo.PropertyType);
		object combo = ScenePropertyFlags.ZeroFlags(flagsInfo.PropertyType);
		ulong[] array = new ulong[2] { 2uL, 16uL };
		foreach (ulong bit in array)
		{
			ScenePropertyFlags.FlagOption opt = flagOptions.FirstOrDefault((ScenePropertyFlags.FlagOption o) => o.Bits == bit);
			if (opt.Bits == 0)
			{
				throw new InvalidOperationException($"[SelfCheck] {flagsInfo.PropertyType.Name} 缺少位 0x{bit:X}（枚举定义被改动？）");
			}
			combo = ScenePropertyFlags.ToggleFlag(combo, flagsInfo.PropertyType, opt);
		}
		SetProperty(probeGuid, "StoneEngine.Physics.RigidBody2D", flagsInfo.Name, combo);
		string preview = ScenePropertyFlags.DescribeFlags(combo, flagsInfo.PropertyType);
		if (preview == "None" || !preview.Contains(','))
		{
			throw new InvalidOperationException("[SelfCheck] 组合值预览异常：" + preview + "（应为两个位名，且不得退化成第一项 None）");
		}
		Console.WriteLine($"[SelfCheck] [Flags] 枚举 PASS：{flagsInfo.PropertyType.Name}.{flagsInfo.Name} 识别为位掩码枚举且可写，组合值预览「{preview}」");
		Flags.ShowInspector = true;
		Flags.ShowHierarchy = true;
		Flags.ShowScenePanel = true;
		ForceAddComponentPopupOnce = false;
		Effect gradeEffect = LoadEffectFromFile("res://StoneEngine.Rendering/StoneEngine.Rendering.shaders_sources.colorgrade.mgfxo", GraphicsDevice);
		Shader gradeShader = new Shader(GraphicsDevice, gradeEffect)
		{
			SourceName = "内置/colorgrade"
		};
		IReadOnlyList<ShaderParameterInfo> desc = ShaderParameterReflection.Describe(gradeShader);
		if (desc.Count == 0)
		{
			throw new InvalidOperationException("[SelfCheck] shader 参数反射为空 —— EffectParameter 读取链路失效（Describe 拿不到参数）");
		}
		List<ShaderParameterInfo> editable = desc.Where((ShaderParameterInfo p) => p.IsEditable).ToList();
		if (editable.Count == 0)
		{
			throw new InvalidOperationException("[SelfCheck] colorgrade 无任何可编辑参数 —— 参数形态判定把全部参数判成了不可编辑");
		}
		if (desc.Any((ShaderParameterInfo p) => p.Kind == ShaderParameterKind.Texture && p.IsEditable))
		{
			throw new InvalidOperationException("[SelfCheck] 纹理参数被误判为可编辑（应走 Sprite 的材质纹理槽）");
		}
		if (gradeShader.DisplayName != "内置/colorgrade")
		{
			throw new InvalidOperationException("[SelfCheck] Shader.DisplayName 未回退到资源名（得到「" + gradeShader.DisplayName + "」）");
		}
		if (!gradeShader.TryGetParameterDefault("GradeParams", out object gradeDefault) || !(gradeDefault is Microsoft.Xna.Framework.Vector4))
		{
			throw new InvalidOperationException("[SelfCheck] Shader 未捕获参数默认值 —— 清除材质参数时将无法还原默认");
		}
		gradeShader.TryGetParameterDefault("TintColor", out object tintDefault);
		Console.WriteLine($"[SelfCheck] 参数默认值快照 PASS：colorgrade GradeParams={gradeDefault}，TintColor={tintDefault}（清除参数时写回这些值）");
		Console.WriteLine($"[SelfCheck] shader 参数表反射 PASS：colorgrade 共 {desc.Count} 参数，{editable.Count} 个可编辑（{string.Join(", ", editable.Select((ShaderParameterInfo p) => $"{p.Name}:{p.Kind}"))}）");
		Type ccType = typeof(CollisionCategory);
		ScenePropertyFlags.RegisterCustomOption(ccType, "Grassland", 3uL);
		SyncCustomEnumOptionsToProject(save: true);
		string ccKey = ccType.FullName;
		if (!Project.CustomEnumOptions.TryGetValue(ccKey, out List<EditorProject.EnumOptionDefinition> defs) || defs.Count == 0)
		{
			throw new InvalidOperationException("[SelfCheck] 自定义枚举预设未同步到工程文件");
		}
		EditorProject.EnumOptionDefinition savedDef = defs.FirstOrDefault((EditorProject.EnumOptionDefinition d) => d.Name == "Grassland");
		if (savedDef == null || savedDef.Members.Count != 2)
		{
			throw new InvalidOperationException($"[SelfCheck] 预设成员名未按名落盘（Members={savedDef?.Members.Count ?? (-1)}，期望 2）");
		}
		ScenePropertyFlags.ClearCustomOptions();
		if (ScenePropertyFlags.GetCustomOptions(ccType).Count != 0)
		{
			throw new InvalidOperationException("[SelfCheck] 清除预设失败（按工程重放的前提）");
		}
		ApplyProjectCustomEnumOptions();
		ScenePropertyFlags.CustomOption restored = ScenePropertyFlags.GetCustomOptions(ccType).FirstOrDefault((ScenePropertyFlags.CustomOption o) => o.Name == "Grassland");
		if (restored.Bits != 3)
		{
			throw new InvalidOperationException($"[SelfCheck] 按工程重放未还原预设（Bits=0x{restored.Bits:X}，期望 0x3）");
		}
		Flags.ShowEnumOptions = true;
		string presetPreview = ScenePropertyFlags.DescribeFlags(ScenePropertyFlags.FromBits(restored.Bits, ccType), ccType);
		Console.WriteLine("[SelfCheck] 自定义枚举预设 PASS：注册「Grassland」= " + presetPreview + " → 同步工程 → 清除 → 按工程重放还原（成员名按名落盘）");
		AddComponent(subHero.Guid, "StoneEngine.Rendering.Lighting.PointLight");
		SetProperty(subHero.Guid, "StoneEngine.Rendering.Lighting.PointLight", "Illumination", 777f);
		IComponent liveLight = FindLiveNode(subHero.Guid)?.Components.FirstOrDefault((IComponent c) => Registry.ResolveKey(c.GetType()) == "StoneEngine.Rendering.Lighting.PointLight");
		if (liveLight == null)
		{
			throw new InvalidOperationException("[SelfCheck] 未能找到实况光源组件（AddComponent 未生效？）");
		}
		ScenePropertyInfo illumInfo = ScenePropertyReflection.GetProperties(liveLight.GetType()).FirstOrDefault((ScenePropertyInfo p) => p.Name == "Illumination");
		object liveVal = ((illumInfo != null) ? ScenePropertyReflection.GetValue(liveLight, illumInfo) : null);
		if (liveVal == null || Math.Abs(Convert.ToSingle(liveVal) - 777f) > 0.01f)
		{
			throw new InvalidOperationException($"[SelfCheck] 编辑模式属性写入未作用到实况组件：Illumination 实况={liveVal}（期望 777）");
		}
		Console.WriteLine("[SelfCheck] 编辑模式属性写入 PASS：Illumination（无 setter + SetterMethod）改到 777 后实况组件同步");
		Console.WriteLine("[SelfCheck] 已添加 ParticleSystem（复现黑屏）");
		Console.WriteLine($"[SelfCheck] 截帧前工作区：{Workspace.Graph.Count} 个场景，活动=《{Workspace.ActiveNode.PathLabel}》");
		Console.WriteLine($"[SelfCheck] 组合场景 PASS：{scenes.Count} 个编辑场景（仅根持自由相机）、跨场景查找/选择、子场景属性落到子场景文档并落盘（SaveAllScenes 写入 {savedCount} 个）");
	}

	private void RunParticleSelfCheck(string root)
	{
		string scenesDir = Project?.ScenesDir ?? Path.Combine(root, "Data", "Scenes");
		Directory.CreateDirectory(scenesDir);
		string scenePath = Path.Combine(scenesDir, "ParticleVfx.scene.json");
		List<ParticleEmitterData> emitters = new List<ParticleEmitterData>
		{
			ParticlePresets.CreateData("fire"),
			ParticlePresets.CreateData("smoke"),
			ParticlePresets.CreateData("rain")
		};
		emitters[1].TextureUri = "selfcheck_missing_tex";
		emitters[1].Lifecycle.ColorOverLife = ParticleGradient.Fade(Microsoft.Xna.Framework.Color.White, new Microsoft.Xna.Framework.Color(0, 0, 0, 0));
		emitters[1].Lifecycle.SizeMultiplier = ParticleCurve.Linear(1f, 0f);
		SceneDocument doc = new SceneDocument
		{
			Name = "ParticleVfx"
		};
		SceneNodeData vfxData = new SceneNodeData
		{
			Name = "Vfx"
		};
		vfxData.Components.Add(new SceneComponentData
		{
			Type = SceneComponentRegistry.DefaultKey(typeof(Transform))
		});
		SceneComponentData vfxComp = new SceneComponentData
		{
			Type = "StoneEngine.Particles.ParticleSystem"
		};
		vfxComp.Properties["EmitterData"] = SceneAssetSerializer.ValueToJson(emitters, typeof(List<ParticleEmitterData>));
		vfxData.Components.Add(vfxComp);
		doc.Root.Children.Add(vfxData);
		SceneAssetSerializer.SaveToFile(doc, scenePath);
		SceneDocumentGraph graph = new SceneDocumentGraphLoader().LoadFromFile(scenePath);
		SceneGraphBuildResult build = new SceneGraphAssembler(Registry).Build(this, graph);
		foreach (string warning in build.Warnings)
		{
			Console.WriteLine("[SelfCheck] 粒子场景装配告警：" + warning);
		}
		((StoneEngine.Core.IInitializableDriver)build.Root).Initialize();
		Node vfxNode = Scene.EnumerateAllNodesRecursive(build.Root).FirstOrDefault((Node n) => n.Name == "Vfx") ?? throw new InvalidOperationException("[SelfCheck] 粒子自检：装配结果里找不到 Vfx 节点（文档节点未构建）");
		ParticleSystem system = vfxNode.Components.GetAll<ParticleSystem>().FirstOrDefault() ?? throw new InvalidOperationException("[SelfCheck] 粒子自检：Vfx 上没有 ParticleSystem（组件未被装配）");
		if (system.EmitterCount != 3)
		{
			throw new InvalidOperationException($"[SelfCheck] 粒子自检：发射器数量 {system.EmitterCount}（期望 3）—— EmitterData 未落盘/未回填");
		}
		if (system.Emitters[1].Data.TextureUri != "selfcheck_missing_tex")
		{
			throw new InvalidOperationException("[SelfCheck] 粒子自检：纹理引用丢失（" + system.Emitters[1].Data.TextureUri + "）");
		}
		if (system.Emitters[1].Data.Lifecycle.ColorOverLife.Keys.Count != 2 || system.Emitters[1].Data.Lifecycle.SizeMultiplier.Keys.Count != 2)
		{
			throw new InvalidOperationException("[SelfCheck] 粒子自检：生命周期曲线/渐变关键帧未随场景往返");
		}
		system.Enabled = true;
		system.Burst();
		if (system.ActiveCount <= 0)
		{
			throw new InvalidOperationException("[SelfCheck] 粒子自检：Burst 后没有存活粒子（预览链路断了）");
		}
		system.Clear();
		if (system.ActiveCount != 0)
		{
			throw new InvalidOperationException("[SelfCheck] 粒子自检：Clear 后仍有存活粒子");
		}
		if (!ParticleTextureResolver.HasResolver)
		{
			throw new InvalidOperationException("[SelfCheck] 粒子自检：ParticleTextureResolver 未接线（ParticleSystemInitializer 未注入 ResourceManager）");
		}
		SceneDocument reloaded = SceneAssetSerializer.LoadFromFile(scenePath);
		SceneComponentData reloadedComp = reloaded.Root.Children.SelectMany((SceneNodeData n) => n.Components).FirstOrDefault((SceneComponentData c) => c.Type == "StoneEngine.Particles.ParticleSystem");
		List<ParticleEmitterData> roundtrip = ((reloadedComp != null) ? (SceneAssetSerializer.ValueToClr(reloadedComp.Properties["EmitterData"], typeof(List<ParticleEmitterData>)) as List<ParticleEmitterData>) : null);
		if (roundtrip == null || roundtrip.Count != 3 || roundtrip[1].Lifecycle.ColorOverLife.Keys.Count != 2)
		{
			throw new InvalidOperationException("[SelfCheck] 粒子自检：场景文档往返后发射器数据不一致");
		}
		Console.WriteLine("[SelfCheck] 粒子创作 PASS：3 发射器（火焰/烟雾/雨）落盘 → 装配 → 纹理/曲线保留，Burst/Clear 可用，纹理解析器已接线");
	}

	public void NewEmptyScene()
	{
		SceneDocument doc = new SceneDocument
		{
			Name = "MainScene"
		};
		EnsureMainCameraNode(doc);
		Workspace = new SceneWorkspace(new SceneDocumentGraph(new SceneGraphNode(doc)));
		SelectedNodeGuid = null;
		Commands.Clear();
		RenameBuffer = string.Empty;
		ReloadScene(preserveCamera: false);
	}

	private static void EnsureMainCameraNode(SceneDocument doc)
	{
		if (!doc.Root.Children.Any((SceneNodeData n) => n.Name == "MainCameraNode" || n.Components.Any((SceneComponentData c) => c.Type == "StoneEngine.Rendering.Camera2D")))
		{
			SceneNodeData sceneNodeData = new SceneNodeData();
			sceneNodeData.Name = "MainCameraNode";
			sceneNodeData.Components = new List<SceneComponentData>
			{
				new SceneComponentData
				{
					Type = typeof(Transform).FullName
				},
				new SceneComponentData
				{
					Type = "StoneEngine.Rendering.Camera2D"
				}
			};
			SceneNodeData camNode = sceneNodeData;
			doc.Root.Children.Insert(0, camNode);
		}
	}

	public void ApplyDocument(SceneDocument document)
	{
		ApplyDocumentToScene(ActiveSceneNode, document);
	}

	public void ApplyDocumentToScene(SceneGraphNode? sceneNode, SceneDocument document)
	{
		SceneGraphNode target = sceneNode ?? Workspace?.ActiveNode;
		if (target != null)
		{
			target.SetDocument(document);
			Workspace?.MarkDirty(target);
			// 父文档结构/属性快照变化 ⇒ 直接子场景里的引用克隆要跟着重建（reload 交给下面统一做）
			RefreshReferenceClonesForScene(target, reload: false);
			ReloadScene();
		}
	}

	private Action<SceneDocument> BindActiveSceneApply()
	{
		SceneGraphNode sceneNode = ActiveSceneNode;
		return (SceneDocument doc) =>
		{
			ApplyDocumentToScene(sceneNode, doc);
		};
	}

	public void ReloadScene(bool preserveCamera = true, UnloadPolicy currentPolicy = UnloadPolicy.DestroyImmediately,
		TabViewState? restoreView = null)
	{
		// ★ 标签装载失败/缺失时也要渲染"空场景"：否则上一个标签的画面会残留在视口里，
		//   用户看到的是"标签标题换了、画面没换"的错觉。占位工作区只用于渲染，不进标签、不参与保存。
		SceneWorkspace ws = Workspace
			?? (ActiveTab != null ? EnsurePlaceholder(ActiveTab) : _placeholderWorkspace);
		if (IsPlaying || ws == null)
		{
			return;
		}
		try
		{
			// 旧几何节点迁移：1× PNG + 默认 PointClamp 放大后会成块锯齿；装配前升级为高分辨率 + Linear。
			TryUpgradeLegacyGeometryNodes(ws);
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[几何节点] 旧几何节点迁移失败：" + ex.Message);
		}
		Camera2D oldCam = EditScene?.EditorCamera;
		bool keep = preserveCamera && oldCam != null;
		Microsoft.Xna.Framework.Vector2? camPos = (keep ? new Microsoft.Xna.Framework.Vector2?(oldCam.Position) : ((Microsoft.Xna.Framework.Vector2?)null));
		float? camZoom = (keep ? new float?(oldCam.Zoom) : ((float?)null));
		try
		{
			// ★ 共享子场景标签 = 独立编辑视口：只装配"该子场景及其子级"的子树，
			//   父场景的节点/相机/图层不进入这个视口（文档仍是同一份实例）。
			SceneGraphNode? viewRoot = ViewRootOf(ActiveTab);
			bool focusedView = viewRoot != null && !ReferenceEquals(viewRoot, ws.Graph.Root);
			SceneDocumentGraph buildGraph = focusedView
				? SceneDocumentGraph.FromSubtree(viewRoot!, ws.Graph.Warnings)
				: ws.Graph;
			SceneGraphAssembler assembler = new SceneGraphAssembler(Registry,
				(SceneGraphNode node) => new EditorScene(this, node.Document, Registry,
					node.IsRoot || (focusedView && ReferenceEquals(node, viewRoot)), node));
			// ★ 共享子场景视图：即使该子场景在父组合里被禁用，这里也要能看/能编辑（禁用只表示不参与父装配）
			SceneGraphBuildResult build = assembler.Build(this, buildGraph, ignoreRootDisabled: focusedView);
			SceneGraphWarnings.Clear();
			SceneGraphWarnings.AddRange(build.Warnings);
			foreach (string warning in build.Warnings)
			{
				DebugLog.Warn(warning);
			}
			// 重建编辑场景必须销毁旧场景节点：旧场景不会被再次 Update，若只 UnloadContent 而保留节点，
			// 其 MediaPlayer 音频（设备按真实时间播放，不依赖场景刷新）会继续发声；每次启用/禁用节点等操作
			// 触发重建都会再启动一份新音频，导致多份音频叠加。DestroyImmediately → Nodes.Clear → 组件 Dispose
			// → MediaPlayer 停止并释放 AudioSystem 声道；旧场景未订阅/资源也会一并清理。
			Scenes.Change(build.Root, currentPolicy);
			// ★ 关卡槽：只装配"预览关卡"（候选里其它关不产生场景实例）；聚焦子场景视图不挂
			if (build.Root is EditorScene editorRoot)
				MountEditorPreviewLevel(editorRoot, focusedView);

			// ★ 标签恢复（1/2）：回到离开时的活动子场景。
			//   匹配用面包屑而不是下标 —— 结构重建后下标会漂移，面包屑（显示名链）是用户视角的稳定身份。
			if (restoreView?.ActiveScenePathLabel is { Length: > 0 } restoreLabel)
			{
				SceneGraphNode? restoreNode = ws.Graph.EnumeratePreOrder().FirstOrDefault(
					n => string.Equals(n.PathLabel, restoreLabel, StringComparison.Ordinal));
				if (restoreNode != null) ws.ActiveNode = restoreNode;
			}

			Camera2D newCam = EditScene?.EditorCamera;
			if (newCam != null)
			{
				// ★ 2026-12-10：编辑器不再"抢注"主相机。
				//   EditorCamera 现在是<b>活跃相机的别名</b>（= 场景里的 MainCameraNode），
				//   再给它 Tag=MainCamera / Priority=int.MaxValue 会直接污染场景里真实的主相机
				//   （自检实测：MainCameraNode.Camera2D 优先级被写成 2147483647，破坏"应为 999"的断言）。
				//   场景相机由组件 OnEnable 自行 RegisterCamera；没有主相机时 ActiveCamera 的回退
				//   会选到自由相机，视口依然可用。
				// ★ 2026-12-13：独立取景常开 ⇒ 切标签/重建后必须立刻重绑 override，再比对。
				SyncIndependentViewCamera();
				if (!ReferenceEquals(Scenes.ActiveCamera, newCam))
				{
					DebugLog.Warn("[编辑器] 活跃相机未指向视口相机（渲染可能用到旧相机，画布/精灵不跟相机）");
				}
			}
			if (newCam != null)
			{
				// ★ 标签恢复（2/2）：相机优先用目标标签的快照；没有快照才回落到"保持当前"语义。
				//   两者都缺 ⇒ 留默认取景（新建标签的首次进入）。
				if (restoreView is { HasCamera: true })
				{
					newCam.Position = restoreView.CameraPosition;
					newCam.Zoom = restoreView.CameraZoom;
				}
				else
				{
					if (camPos.HasValue)
					{
						newCam.Position = camPos.Value;
					}
					if (camZoom.HasValue)
					{
						newCam.Zoom = camZoom.Value;
					}
				}
			}
		}
		catch (Exception exception)
		{
			DebugLog.Error("[编辑器] 场景重建失败", exception);
		}
		// ★ 场景重建后立刻把各画布会话的未保存快照推回新的实况节点：
		//   否则本帧渲染用的是"磁盘上的旧内容"，而编辑态/检查器要等下一帧访问会话才重放 ——
		//   用户看到的就是"加一个节点，画布图元跳回存档位置"（实测故障）。
		foreach (CanvasEdit.CanvasEditSession session in _canvasSessions.Values)
		{
			session.RestoreUnsavedToLiveNode();
		}
		// ★ 场景重建后重放自定义占位色板：渲染器是新实例，不注入会退回固定 8 色，
		//   用户在调色盘里新建的颜色会"重开场景就变回原色"。
		if (EditScene != null)
		{
			foreach (Node paletteNode in Scene.EnumerateAllNodesRecursive(EditScene).ToList())
			{
				if (paletteNode is TileMap paletteMap && paletteMap.Renderer != null)
					InjectCustomTilePalette(paletteMap);
			}
		}
		UpdateSpecialNodeMode(SelectedNodeGuid);
	}

	public void SetDocumentSilently(SceneDocument doc)
	{
		Workspace?.ActiveNode.SetDocument(doc);
		ReloadScene();
	}

	public void ResetWorkspaceToDocument(SceneDocument doc)
	{
		if (doc != null)
		{
			Workspace = new SceneWorkspace(new SceneDocumentGraph(new SceneGraphNode(doc)));
			SelectedNodeGuid = null;
			ReloadScene(preserveCamera: false);
		}
	}

	public void SetActiveScene(SceneGraphNode? sceneNode)
	{
		if (Workspace == null || sceneNode == null || Workspace.FindNode(sceneNode.Document) == null)
		{
			return;
		}
		Workspace.ActiveNode = sceneNode;
		Guid? selectedNodeGuid = SelectedNodeGuid;
		if (selectedNodeGuid.HasValue)
		{
			Guid g = selectedNodeGuid.GetValueOrDefault();
			if (true && FindOwnerScene(g)?.GraphNode != sceneNode)
			{
				SelectNode(null);
			}
		}
	}

	private void ApplySceneStructureChange()
	{
		SceneWorkspace ws = Workspace;
		if (ws != null)
		{
			Workspace = ws.RebuildFromMemory();
			SelectedNodeGuid = null;
			Commands.Clear();
			ReloadScene();
		}
	}

	public bool AddSubSceneReference(string sceneFilePath, string? name = null)
	{
		SceneWorkspace ws = Workspace;
		if (ws == null || string.IsNullOrWhiteSpace(sceneFilePath))
		{
			return false;
		}
		if (!File.Exists(sceneFilePath))
		{
			return false;
		}
		try
		{
			ws.AddSubSceneRef(ws.ActiveNode, sceneFilePath, name);
			ApplySceneStructureChange();
			DebugLog.Info("[场景] 已为《" + ws.ActiveNode.PathLabel + "》添加子场景引用：" + Path.GetFileName(sceneFilePath));
			return true;
		}
		catch (Exception exception)
		{
			DebugLog.Error("[场景] 添加子场景引用失败", exception);
			return false;
		}
	}

	public bool RemoveSubSceneReference(SceneGraphNode? node)
	{
		SceneWorkspace ws = Workspace;
		if (ws == null || node == null)
		{
			return false;
		}
		string label = node.PathLabel;
		if (!ws.RemoveSubSceneRef(node))
		{
			return false;
		}
		ApplySceneStructureChange();
		DebugLog.Info("[场景] 已移除子场景引用：" + label + "（磁盘文件保留）");
		return true;
	}

	public bool MoveSubScene(SceneGraphNode? node, int delta)
	{
		SceneWorkspace ws = Workspace;
		if (ws == null || node == null)
		{
			return false;
		}
		if (!ws.MoveSubScene(node, delta))
		{
			return false;
		}
		ApplySceneStructureChange();
		return true;
	}

	public void SetSubSceneEnabled(SceneGraphNode? node, bool enabled)
	{
		SceneWorkspace ws = Workspace;
		if (ws != null && node?.Reference != null)
		{
			ws.SetSubSceneEnabled(node, enabled);
			ApplySceneStructureChange();
		}
	}

	public void SetSceneClearColor(SceneGraphNode? node, Microsoft.Xna.Framework.Color? color)
	{
		SceneWorkspace ws = Workspace;
		if (ws != null && node != null)
		{
			ws.SetSceneClearColor(node, color);
			ReloadScene();
		}
	}

	public bool CreateAndAddSubScene(string? suggestedName = null)
	{
		SceneWorkspace ws = Workspace;
		if (ws == null)
		{
			return false;
		}
		string dir = Project?.ScenesDir ?? "";
		if (string.IsNullOrEmpty(dir))
		{
			dir = Path.GetDirectoryName(ws.ActiveNode.FilePath ?? ws.Root.FilePath ?? "") ?? "";
		}
		using SaveFileDialog dlg = new SaveFileDialog
		{
			Title = "新建子场景",
			Filter = "场景资产 (*.scene.json)|*.scene.json",
			FileName = (string.IsNullOrWhiteSpace(suggestedName) ? "SubScene" : suggestedName) + ".scene.json",
			InitialDirectory = (Directory.Exists(dir) ? dir : ""),
			OverwritePrompt = true
		};
		if (dlg.ShowDialog() != DialogResult.OK)
		{
			return false;
		}
		try
		{
			SceneDocument doc = new SceneDocument
			{
				Name = Path.GetFileNameWithoutExtension(dlg.FileName)
			};
			SceneAssetSerializer.SaveToFile(doc, dlg.FileName);
			ws.AddSubSceneRef(ws.ActiveNode, dlg.FileName, doc.Name);
			ApplySceneStructureChange();
			UpdateProjectSceneList(dlg.FileName);
			DebugLog.Info("[场景] 已新建子场景：" + dlg.FileName);
			return true;
		}
		catch (Exception exception)
		{
			DebugLog.Error("[场景] 新建子场景失败", exception);
			return false;
		}
	}

	public bool AddExistingSubScene()
	{
		SceneWorkspace ws = Workspace;
		if (ws == null)
		{
			return false;
		}
		using OpenFileDialog dlg = new OpenFileDialog
		{
			Title = "添加已有场景为子场景",
			Filter = "场景资产 (*.scene.json;*.json)|*.scene.json;*.json|所有文件 (*.*)|*.*",
			InitialDirectory = ((Project != null && Directory.Exists(Project.ScenesDir)) ? Project.ScenesDir : "")
		};
		if (dlg.ShowDialog() != DialogResult.OK)
		{
			return false;
		}
		return AddSubSceneReference(dlg.FileName);
	}

	public void SelectNode(Guid? guid)
	{
		// 任何显式选择都会让「选择穿透」列表过期：先收起（列表行点击 / 视口直接点选 / 层级选择均走这里）。
		if (_selectionPickerOpen) CloseSelectionPicker();
		SelectedNodeGuid = guid;
		if (guid.HasValue)
		{
			Guid g = guid.GetValueOrDefault();
			if (true)
			{
				EditorScene owner = FindOwnerScene(g);
				if (owner?.GraphNode != null && Workspace != null && Workspace.ActiveNode != owner.GraphNode)
				{
					Workspace.ActiveNode = owner.GraphNode;
				}
			}
		}
		UpdateSpecialNodeMode(guid);
		// 共享子场景视图：把"当前编辑的子场景"记在该标签上（工作区全局 ActiveNode 会被其它标签覆盖）
		if (ActiveTab is { IsSharedSubSceneTab: true } && Workspace?.ActiveNode != null)
			ActiveTab.View.ActiveScenePathLabel = Workspace.ActiveNode.PathLabel;
		RenameBuffer = FindSelectedDocNode()?.Name ?? string.Empty;
	}

	public void DeleteSelected()
	{
		Guid? selectedNodeGuid = SelectedNodeGuid;
		if (selectedNodeGuid.HasValue)
		{
			Guid g = selectedNodeGuid.GetValueOrDefault();
			if (true)
			{
				RemoveNode(g);
			}
		}
	}

	public void AddNode(Guid? parentGuid)
	{
		AddNode(parentGuid, null, null);
	}

	public void AddNode(Guid? parentGuid, string? nodeTypeFullName, string? name)
	{
		if (Document == null)
		{
			return;
		}
		IReadOnlyList<string> requiredKeys = Registry.RequiredComponentKeysForNodeType(SceneBuilder.ResolveNodeType(nodeTypeFullName));
		PushStructuralCommand(new DocSnapshotCommand("添加节点", Document, BindActiveSceneApply(), () =>
		{
			SceneNodeData sceneNodeData = new SceneNodeData
			{
				Name = (string.IsNullOrWhiteSpace(name) ? ShortTypeName(nodeTypeFullName) : name.Trim()),
				NodeType = (string.IsNullOrWhiteSpace(nodeTypeFullName) ? null : nodeTypeFullName)
			};
			sceneNodeData.Components.Add(new SceneComponentData
			{
				Type = typeof(Transform).FullName
			});
			foreach (string requiredKey in requiredKeys)
			{
				if (!sceneNodeData.Components.Any((SceneComponentData c) => c.Type == requiredKey))
				{
					sceneNodeData.Components.Add(new SceneComponentData
					{
						Type = requiredKey
					});
				}
			}
			List<SceneNodeData> children;
			if (parentGuid.HasValue)
			{
				Guid valueOrDefault = parentGuid.GetValueOrDefault();
				SceneNodeData sceneNodeData2 = FindDocNode(Document, valueOrDefault);
				if (sceneNodeData2 != null)
				{
					children = sceneNodeData2.Children;
					goto IL_0145;
				}
			}
			children = Document.Root.Children;
			goto IL_0145;
			IL_0288:
			SelectedNodeGuid = sceneNodeData.Guid;
			return;
			IL_0145:
			List<SceneNodeData> siblings = children;
			int order = NodeOrdering.NextSiblingOrder(SiblingOrders(siblings));
			foreach (SceneComponentData current in sceneNodeData.Components)
			{
				if (IsRenderableComponentType(current.Type))
				{
					WriteOrderProperty(current, order);
				}
			}
			if (parentGuid.HasValue)
			{
				Guid valueOrDefault2 = parentGuid.GetValueOrDefault();
				if (true)
				{
					SceneNodeData sceneNodeData3 = FindDocNode(Document, valueOrDefault2);
					if (sceneNodeData3 != null)
					{
						sceneNodeData3.Children.Add(sceneNodeData);
					}
					else
					{
						Document.Root.Children.Add(sceneNodeData);
						DebugLog.Warn($"[编辑器] 添加节点：父节点 {valueOrDefault2} 不存在，已改为挂到根节点");
					}
					goto IL_0288;
				}
			}
			Document.Root.Children.Add(sceneNodeData);
			goto IL_0288;
		}));
		ReloadScene();
	}

	public List<SceneNodeData>? FindSiblingList(Guid guid)
	{
		if (Document == null)
		{
			return null;
		}
		return FindIn(Document.Root);
		List<SceneNodeData>? FindIn(SceneNodeData parent)
		{
			foreach (SceneNodeData child in parent.Children)
			{
				if (child.Guid == guid)
				{
					return parent.Children;
				}
				List<SceneNodeData> found = FindIn(child);
				if (found != null)
				{
					return found;
				}
			}
			return null;
		}
	}

	public int NodeSiblingCount(Guid guid)
	{
		return FindSiblingList(guid)?.Count ?? 0;
	}

	public int DocNodeOrder(SceneNodeData node)
	{
		int order = 0;
		bool any = false;
		foreach (SceneComponentData comp in node.Components)
		{
			if (IsRenderableComponentType(comp.Type))
			{
				int v = ReadOrderProperty(comp);
				if (!any)
				{
					order = v;
					any = true;
				}
				else if (v > order)
				{
					order = v;
				}
			}
		}
		return order;
	}

	private bool IsRenderableComponentType(string? typeFullName)
	{
		Type type = (string.IsNullOrEmpty(typeFullName) ? null : Registry.Resolve(typeFullName));
		return type != null && typeof(IRenderable<IRenderer>).IsAssignableFrom(type);
	}

	private static int ReadOrderProperty(SceneComponentData comp)
	{
		if (comp.Properties == null)
		{
			return 0;
		}
		if (!comp.Properties.TryGetValue("Order", out var value) || !value.HasValue)
		{
			return 0;
		}
		return (value.Value.ValueKind == JsonValueKind.Number) ? value.Value.GetInt32() : 0;
	}

	private static void WriteOrderProperty(SceneComponentData comp, int order)
	{
		if (comp.Properties == null)
		{
			Dictionary<string, JsonElement?> dictionary = (comp.Properties = new Dictionary<string, JsonElement?>());
		}
		comp.Properties["Order"] = JsonSerializer.SerializeToElement(order);
	}

	private IEnumerable<int> SiblingOrders(IEnumerable<SceneNodeData> siblings)
	{
		foreach (SceneNodeData s in siblings)
		{
			yield return DocNodeOrder(s);
		}
	}

	private void NormalizeSiblingOrders(List<SceneNodeData> siblings)
	{
		for (int i = 0; i < siblings.Count; i++)
		{
			foreach (SceneComponentData comp in siblings[i].Components)
			{
				if (IsRenderableComponentType(comp.Type))
				{
					WriteOrderProperty(comp, NodeOrdering.NormalizedOrder(i));
				}
			}
		}
	}

	public bool MoveNodeOrder(Guid guid, int delta, bool toExtreme = false)
	{
		if (Document == null)
		{
			return false;
		}
		List<SceneNodeData> list = FindSiblingList(guid);
		if (list == null)
		{
			return false;
		}
		int from = list.FindIndex((SceneNodeData n) => n.Guid == guid);
		if (from < 0)
		{
			return false;
		}
		int to = ((!toExtreme) ? (from + delta) : ((delta > 0) ? (list.Count - 1) : 0));
		if (to < 0 || to >= list.Count || to == from)
		{
			return false;
		}
		PushStructuralCommand(new DocSnapshotCommand((delta > 0) ? "前移节点" : "后移节点", Document, BindActiveSceneApply(), () =>
		{
			SceneNodeData item = list[from];
			list.RemoveAt(from);
			list.Insert(to, item);
			NormalizeSiblingOrders(list);
			SelectedNodeGuid = guid;
		}));
		ReloadScene();
		return true;
	}

	public bool MoveNodeByDrop(Guid guid, Guid targetGuid, NodeOrdering.NodeDropZone zone)
	{
		if (Document == null || guid == targetGuid)
		{
			return false;
		}
		List<SceneNodeData> sourceList = FindSiblingList(guid);
		SceneNodeData targetNode = FindDocNode(Document, targetGuid);
		if (sourceList == null || targetNode == null)
		{
			return false;
		}
		for (SceneNodeData p = targetNode; p != null; p = FindDocParent(Document.Root, p.Guid))
		{
			if (p.Guid == guid)
			{
				return false;
			}
		}
		List<SceneNodeData> targetList = ((zone == NodeOrdering.NodeDropZone.MakeChild) ? targetNode.Children : FindSiblingList(targetGuid));
		if (targetList == null)
		{
			return false;
		}
		SceneNodeData moving = FindDocNode(Document, guid);
		if (moving == null)
		{
			return false;
		}
		if (sourceList == targetList)
		{
			int cur = sourceList.IndexOf(moving);
			int targetIdxBefore = targetList.IndexOf(targetNode);
			int insertAt;
			if (zone == NodeOrdering.NodeDropZone.MakeChild)
			{
				insertAt = targetList.Count - 1;
			}
			else
			{
				int targetIdxAfterRemoval = ((targetIdxBefore > cur) ? (targetIdxBefore - 1) : targetIdxBefore);
				insertAt = NodeOrdering.InsertIndexFor(targetIdxAfterRemoval, zone, targetList.Count - 1);
			}
			if (insertAt == cur)
			{
				return false;
			}
		}
		PushStructuralCommand(new DocSnapshotCommand("移动节点", Document, BindActiveSceneApply(), () =>
		{
			sourceList.Remove(moving);
			int targetIndexAfterRemoval = targetList.IndexOf(targetNode);
			if (zone == NodeOrdering.NodeDropZone.MakeChild)
			{
				targetList.Add(moving);
			}
			else
			{
				int index = NodeOrdering.InsertIndexFor(targetIndexAfterRemoval, zone, targetList.Count);
				targetList.Insert(index, moving);
			}
			NormalizeSiblingOrders(sourceList);
			if (sourceList != targetList)
			{
				NormalizeSiblingOrders(targetList);
			}
			SelectedNodeGuid = guid;
		}));
		ReloadScene();
		return true;
	}

	private static SceneNodeData? FindDocParent(SceneNodeData parent, Guid childGuid)
	{
		foreach (SceneNodeData child in parent.Children)
		{
			if (child.Guid == childGuid)
			{
				return parent;
			}
			SceneNodeData found = FindDocParent(child, childGuid);
			if (found != null)
			{
				return found;
			}
		}
		return null;
	}

	public bool MoveNodeToRootEnd(Guid guid)
	{
		if (Document == null)
		{
			return false;
		}
		List<SceneNodeData> list = FindSiblingList(guid);
		SceneNodeData node = FindDocNode(Document, guid);
		if (list == null || node == null)
		{
			return false;
		}
		if (list == Document.Root.Children)
		{
			List<SceneNodeData> list2 = list;
			if (list2[list2.Count - 1].Guid == guid)
			{
				return false;
			}
		}
		PushStructuralCommand(new DocSnapshotCommand("移到根节点末尾", Document, BindActiveSceneApply(), () =>
		{
			list.Remove(node);
			Document.Root.Children.Add(node);
			NormalizeSiblingOrders(list);
			NormalizeSiblingOrders(Document.Root.Children);
			SelectedNodeGuid = guid;
		}));
		ReloadScene();
		return true;
	}

	private void RunNodeOrderSelfChecks()
	{
		Guid? selBeforeDrag = SelectedNodeGuid;
		AddNode(null, null, "DragA");
		SceneNodeData dragA = Document.Root.Children.Last((SceneNodeData c) => c.Name == "DragA");
		AddNode(null, null, "DragB");
		SceneNodeData dragB = Document.Root.Children.Last((SceneNodeData c) => c.Name == "DragB");
		AddNode(dragA.Guid, null, "DragAChild");
		SceneNodeData dragAChild = Document.Root.Children.First((SceneNodeData c) => c.Name == "DragA").Children.Last((SceneNodeData c) => c.Name == "DragAChild");
		if (!MoveNodeByDrop(dragB.Guid, dragA.Guid, NodeOrdering.NodeDropZone.MakeChild))
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AM 拖放（成为子节点）未生效");
		}
		if (!Document.Root.Children.First((SceneNodeData c) => c.Name == "DragA").Children.Any((SceneNodeData c) => c.Name == "DragB"))
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AM 拖放没有改父子关系");
		}
		if (!MoveNodeByDrop(dragB.Guid, dragAChild.Guid, NodeOrdering.NodeDropZone.InsertBefore))
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AM 拖放（插入之前）未生效");
		}
		List<SceneNodeData> kids = Document.Root.Children.First((SceneNodeData c) => c.Name == "DragA").Children;
		int bIdx = kids.FindIndex((SceneNodeData c) => c.Name == "DragB");
		if (bIdx != 0 || DocNodeOrder(kids[bIdx]) != 0)
		{
			throw new InvalidOperationException($"[SelfCheck] 4.6AM 插入位置/次序规整不对：下标 {bIdx} 次序 {DocNodeOrder(kids[bIdx])}");
		}
		if (MoveNodeByDrop(dragA.Guid, dragB.Guid, NodeOrdering.NodeDropZone.MakeChild))
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AM 拖进自己的后代应被拒绝（会成环）");
		}
		if (Document.Root.Children.First((SceneNodeData c) => c.Name == "DragA").Children.All((SceneNodeData c) => c.Name != "DragB"))
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AM 环拒绝后树被改坏了");
		}
		if (!MoveNodeToRootEnd(dragB.Guid))
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AM 移到根末尾未生效");
		}
		if (Document.Root.Children.FindIndex((SceneNodeData c) => c.Name == "DragB") != Document.Root.Children.Count - 1)
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AM 节点没有落到根末尾");
		}
		Console.WriteLine("[SelfCheck] 4.6AM PASS：层级拖放（成为子节点 / 前插 / 环拒绝 / 拖到空白→根末尾）");
		RemoveNode(dragAChild.Guid);
		RemoveNode(dragB.Guid);
		RemoveNode(dragA.Guid);
		SelectedNodeGuid = selBeforeDrag;
		Guid? selBeforeOrderProbe = SelectedNodeGuid;
		AddNode(null, "StoneEngine.Tilemap.TileMap", "OrderProbeA");
		SceneNodeData aDoc = Document.Root.Children.Last((SceneNodeData c) => c.Name == "OrderProbeA");
		AddNode(null, "StoneEngine.Tilemap.TileMap", "OrderProbeB");
		SceneNodeData bDoc = Document.Root.Children.Last((SceneNodeData c) => c.Name == "OrderProbeB");
		SetProperties(aDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Visible", true));
		SetProperties(bDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Visible", true));
		SetProperties(aDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Order", 0));
		SetProperties(bDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Order", 5));
		if (DocNodeOrder(bDoc) <= DocNodeOrder(aDoc))
		{
			throw new InvalidOperationException($"[SelfCheck] 4.6AL 排序值未生效：A={DocNodeOrder(aDoc)} B={DocNodeOrder(bDoc)}");
		}
		Camera2D pickCam = EditScene.EditorCamera;
		Microsoft.Xna.Framework.Vector2 probeScreen = pickCam.WorldToScreen(Microsoft.Xna.Framework.Vector2.Zero);
		Node pick1 = ScenePicker.Pick(EditScene, pickCam, probeScreen);
		if (pick1?.Guid != bDoc.Guid)
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AL 拾取未按叠放次序：期望 B，实得 " + (pick1?.Name ?? "null"));
		}
		AddNode(aDoc.Guid, "StoneEngine.Tilemap.TileMap", "OrderProbeAChild");
		SceneNodeData aChildDoc = Document.Root.Children.First((SceneNodeData c) => c.Name == "OrderProbeA").Children.Last((SceneNodeData c) => c.Name == "OrderProbeAChild");
		SetProperties(aChildDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Visible", true));
		SetProperties(aChildDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Order", 99));
		Node pick2 = ScenePicker.Pick(EditScene, pickCam, probeScreen);
		if (pick2?.Guid != aChildDoc.Guid)
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AL 选择顺序未按对象 Order：期望 AChild(99)，实得 " + (pick2?.Name ?? "null"));
		}
		// 选择顺序与层级无关（2026-12-27）：子节点按自身 Order 排序，不再被父节点在层级里的槽位压住。
		SetProperties(aChildDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Order", 7));
		SetProperties(aDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Order", 1));
		Node pick3 = ScenePicker.Pick(EditScene, pickCam, probeScreen);
		if (pick3?.Guid != aChildDoc.Guid)
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AL 子节点未按自身 Order 优先：期望 AChild(7)，实得 " + (pick3?.Name ?? "null"));
		}
		// 父节点 Order 高于 B（9 > 5）也不应抬升子节点（3 < 5）：B 必须胜出。
		SetProperties(aChildDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Order", 3));
		SetProperties(aDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Order", 9));
		Node pick4 = ScenePicker.Pick(EditScene, pickCam, probeScreen);
		if (pick4?.Guid != bDoc.Guid)
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AL 父节点 Order 仍影响子节点排序：期望 B(5)，实得 " + (pick4?.Name ?? "null"));
		}
		int listBefore = Document.Root.Children.Count;
		MoveNodeOrder(aDoc.Guid, 1, toExtreme: true);
		int aIdx = Document.Root.Children.FindIndex((SceneNodeData n) => n.Guid == aDoc.Guid);
		if (aIdx != Document.Root.Children.Count - 1)
		{
			throw new InvalidOperationException($"[SelfCheck] 4.6AL 置前失败：下标 {aIdx}/{listBefore}");
		}
		if (DocNodeOrder(Document.Root.Children[aIdx]) != aIdx)
		{
			throw new InvalidOperationException($"[SelfCheck] 4.6AL 排序未随面板顺序规整：期望 {aIdx}，实得 {DocNodeOrder(Document.Root.Children[aIdx])}");
		}
		Console.WriteLine("[SelfCheck] 4.6AL PASS：新节点自动排序（同级最大+1）+ 拾取按图层 → 对象 Order（与父子层级无关）+ 置前/置后并规整 0..n-1");
		RemoveNode(aChildDoc.Guid);
		RemoveNode(bDoc.Guid);
		RemoveNode(aDoc.Guid);
		SelectedNodeGuid = selBeforeOrderProbe;
	}

	private static string ShortTypeName(string? typeFullName)
	{
		if (string.IsNullOrWhiteSpace(typeFullName))
		{
			return "Node";
		}
		int dot = typeFullName.LastIndexOf('.');
		return (dot >= 0 && dot < typeFullName.Length - 1) ? typeFullName.Substring(dot + 1) : typeFullName;
	}

	// ★ Tilemap 编辑/绑定/存档覆盖等成员已拆分到 EditorApp.TilemapOps.cs（2026-12-15）。
	// ★ 节点/组件增删改与属性写回成员已拆分到 EditorApp.NodeOps.cs（2026-12-15）。
	// ★ 工程/存档槽/图层/渲染设置/视口目标/输入路由/保存工程成员已拆分到 EditorApp.ProjectOps.cs（2026-12-15）。
	// ★ 脚本字段/脚本文件/场景文件/资产导入刷新成员已拆分到 EditorApp.ScriptAssets.cs（2026-12-15）。
	// ★ 播放/构建/热键/退出/视口绘制等运行期成员已拆分到 EditorApp.PlayOps.cs（2026-12-15）。
	// ★ 选中/属性宿主/节点查找等成员已拆分到 EditorApp.NodeLookup.cs（2026-12-15）。
	// ★ GUI 可视化自检等成员已拆分到 EditorApp.GuiSelfCheck.cs（2026-12-15）。
	public void SyncTransformToDocument(Guid nodeGuid, Microsoft.Xna.Framework.Vector3 pos, float rotRad, Microsoft.Xna.Framework.Vector3 scale)
	{
		if (Document == null)
		{
			return;
		}
		SceneNodeData node = FindDocNode(Document, nodeGuid);
		if (node != null)
		{
			string key = typeof(Transform).FullName;
			SceneComponentData comp = node.Components.FirstOrDefault((SceneComponentData c) => c.Type == key);
			if (comp != null)
			{
				comp.Properties["Position"] = SceneAssetSerializer.ValueToJson(pos, typeof(Microsoft.Xna.Framework.Vector3));
				comp.Properties["Scale"] = SceneAssetSerializer.ValueToJson(scale, typeof(Microsoft.Xna.Framework.Vector3));
				Microsoft.Xna.Framework.Quaternion q = Microsoft.Xna.Framework.Quaternion.CreateFromAxisAngle(Microsoft.Xna.Framework.Vector3.UnitZ, rotRad);
				comp.Properties["Rotation"] = SceneAssetSerializer.ValueToJson(q, typeof(Microsoft.Xna.Framework.Quaternion));
				Workspace?.MarkDirty(ActiveSceneNode);
			}
		}
	}
}
