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

	public static readonly string[] ModuleGroupOrder = new string[11]
	{
		"核心", "渲染", "物理", "音频", "动画", "粒子", "瓦片地图", "触发器", "脚本", "GUI",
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

	/// <summary>GUI 会话池（按资产绝对路径；面板与视口共用同一实例）。</summary>
	private readonly Dictionary<string, GuiEditSession> _guiSessions = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>组合控件目录（.comc canonical 名 → 信息；由 RefreshCompositeControls 重建）。</summary>
	private readonly List<CompositeControlInfo> _compositeControlList = new();

	/// <summary>组合控件缩略图缓存（惰性创建；GPU 资源随编辑器 Dispose）。</summary>
	private CompositeThumbnailCache? _compositeThumbnails;

	/// <summary>资产名 → ImGui 纹理句柄（图片预览用；首次取用时注册，编辑器 Dispose 时统一注销）。</summary>
	private readonly Dictionary<string, nint> _textureHandles = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>可在 Toolbox/检查器下拉里选择的组合控件（Content 下 .comc 资产）。</summary>
	public IReadOnlyList<CompositeControlInfo> CompositeControls => _compositeControlList;

	/// <summary>组合控件目录保存后置脏：下一 Tick 刷新目录/重建场景预览。</summary>
	private bool _compositeCatalogDirty;
	private bool _guiPreviewDirty;

	/// <summary>编辑期“活预览”：把会话资产实时同步到 GUIDesktop 的运行时控件树。</summary>
	public GuiLivePreview GuiPreview { get; } = new();

	/// <summary>
	/// 设计坐标 → 视口像素的设计变换（缩放 + 居中偏移）。
	/// 叠加层绘制、鼠标命中、活预览共用这一份，保证“编辑器里看到的 == Player 里的”。
	/// </summary>
	public GuiDesignTransform GuiViewTransform { get; private set; } = GuiDesignTransform.Identity;

	/// <summary>按当前视口/桌面尺寸重算设计变换；变化时刷新活预览。</summary>
	public void RefreshGuiDesignTransform()
	{
		if (ActiveGuiSession?.Asset == null || !GuiPreview.IsBound)
		{
			GuiViewTransform = GuiDesignTransform.Identity;
			return;
		}
		GuiDesignTransform transform = ComputeGuiDesignTransform();
		if (GuiViewTransform.NearlyEquals(transform)) return;
		GuiViewTransform = transform;
		GuiPreview.SetTransform(transform, rebuild: true);
	}

	/// <summary>
	/// 计算设计变换。目标尺寸优先取**视口 RT**（编辑器里 UI 实际绘制的地方，WYSIWYG），
	/// 无视口时退回运行时桌面尺寸（与 Player 同一口径）。
	/// </summary>
	public GuiDesignTransform ComputeGuiDesignTransform()
	{
		GuiTreeAsset? asset = ActiveGuiSession?.Asset;
		if (asset == null) return GuiDesignTransform.Identity;
		int tw = ViewportTarget?.Width ?? ViewportScreenRect.Width;
		int th = ViewportTarget?.Height ?? ViewportScreenRect.Height;
		if (tw <= 0 || th <= 0)
		{
			Desktop? runtimeDesktop = GuiPreview.Desktop;
			tw = runtimeDesktop?.Width ?? 0;
			th = runtimeDesktop?.Height ?? 0;
		}
		// ★ Stretch 是唯一模式（与 Player 一致：设计画布按两轴铺满目标表面）。
		return GuiDesignTransform.Compute(asset.DesignWidth, asset.DesignHeight, tw, th,
			GuiScaleMode.Stretch);
	}

	/// <summary>设计坐标 → 当前 GUI 视口像素坐标（自检断言用；根偏移不适用于子控件）。</summary>
	private Microsoft.Xna.Framework.Point GuiTargetPoint(int designX, int designY)
	{
		Microsoft.Xna.Framework.Vector2 target =
			GuiViewTransform.ToTarget(new Microsoft.Xna.Framework.Vector2(designX, designY));
		return new Microsoft.Xna.Framework.Point((int)MathF.Round(target.X), (int)MathF.Round(target.Y));
	}

	/// <summary>设计尺寸 → 当前 GUI 视口像素尺寸（自检断言用）。</summary>
	private Microsoft.Xna.Framework.Point GuiTargetSize(int designWidth, int designHeight)
		=> new(
			Math.Max(1, (int)MathF.Round(designWidth * GuiViewTransform.ScaleX)),
			Math.Max(1, (int)MathF.Round(designHeight * GuiViewTransform.ScaleY)));

	/// <summary>
	/// 把编辑器宿主信息同步给场景里的 UIDesktop：
	/// 表面尺寸 = 视口 RT（UI 与视口像素一一对应）、指针平移 = 视口面板原点、
	/// 未编辑 GUIDesktop 时按选项隐藏/停用界面（默认开，避免全屏 UI 挡住场景编辑）。
	/// </summary>
	private void SyncGuiHost()
	{
		RenderTarget2D? target = ViewportTarget;
		Scene? current = Scenes?.Current;
		if (target == null || current == null || target.Width < 1 || target.Height < 1) return;
		if (!ReferenceEquals(_guiHostScene, current))
		{
			_guiHostScene = current;
			_hiddenGui.Clear();
		}
		var surface = new Microsoft.Xna.Framework.Point(target.Width, target.Height);
		bool rectValid = ViewportScreenRect.Width > 0 && ViewportScreenRect.Height > 0;
		var offset = new Microsoft.Xna.Framework.Point(
			Math.Max(0, ViewportScreenRect.X), Math.Max(0, ViewportScreenRect.Y));
		bool show = IsPlaying || !Flags.GuiHideWhenNotSelected || GuiEditMode;
		foreach (Node node in Scene.EnumerateAllNodesRecursive(current))
		{
			UIDesktop? uid = node.GetComponent<UIDesktop>();
			Desktop? desktop = uid?.Desktop;
			if (desktop == null) continue;
			if (!Nullable.Equals(desktop.SurfaceSizeOverride, surface))
				desktop.SurfaceSizeOverride = surface; // → UpdateTransform → UIDesktop 重新适配（不重建）
			if (rectValid) desktop.PointerOffset = offset;
			if (show)
			{
				// 只恢复"被编辑器藏起来"的界面，避免覆盖运行期脚本对可见性的控制。
				if (_hiddenGui.Remove(desktop))
				{
					desktop.IsVisible = true;
					desktop.IsEnable = true;
				}
			}
			else
			{
				desktop.IsVisible = false;
				desktop.IsEnable = false;
				_hiddenGui.Add(desktop);
			}
		}
	}

	private Scene? _guiHostScene;
	private readonly HashSet<Desktop> _hiddenGui = new();

	/// <summary>当前窗口 DPI（96 = 100%；跨显示器移动会变化）。</summary>
	public int CurrentDpi { get; private set; } = DpiUtil.DefaultDpi;

	/// <summary>当前 DPI 缩放倍数（0.5–4）。</summary>
	public float CurrentDpiScale => DpiUtil.ScaleFromDpi(CurrentDpi);

	private int _dpiPollTick;

	/// <summary>
	/// 轮询窗口 DPI（多显示器切换/系统缩放变化）：变化时更新 ImGui 字号缩放并写日志。
	/// 视口 RT/面板尺寸随 ClientBounds 自动变化，UI 表面/指针同步由 <see cref="SyncGuiHost"/> 负责。
	/// </summary>
	internal void PollDpi()
	{
		IntPtr handle = IntPtr.Zero;
		try
		{
			handle = Window?.Handle ?? IntPtr.Zero;
		}
		catch
		{
			// 窗口尚未创建：保持默认 DPI。
		}
		int dpi = DpiUtil.GetWindowDpi(handle);
		if (dpi == CurrentDpi) return;
		CurrentDpi = dpi;
		float scale = DpiUtil.ScaleFromDpi(dpi);
		if (ImGui is StoneEngine.ImGui.ImGuiSystem system) system.UiScale = scale;
		DebugLog.Info($"[DPI] {DpiUtil.Describe(dpi)} · UI 字号缩放 {scale:0.##}（多显示器/系统缩放已适配）");
	}

	/// <summary>GUI 控件视口交互控制器（移动/缩放/框选）。</summary>
	public GuiViewportController? GuiViewport { get; private set; }

	/// <summary>取（或创建）某 .gui 资产的编辑会话。</summary>
	public GuiEditSession GetOrCreateGuiSession(string uri)
	{
		string full = Path.GetFullPath(uri);
		if (_guiSessions.TryGetValue(full, out GuiEditSession? session)) return session;
		session = new GuiEditSession();
		session.Open(full);
		session.Saved += OnGuiSessionSaved;
		_guiSessions[full] = session;
		return session;
	}

	/// <summary>GUI/组合控件资产保存后：失效资源缓存 + 下一 Tick 刷新目录/重建预览。</summary>
	private void OnGuiSessionSaved(string uri)
	{
		InvalidateGuiAssetCache(uri);
		// 模板内容变了 ⇒ 缩略图作废（数量很少，整体丢弃比按名推算 canonical 更省事）。
		InvalidateCompositeThumbnails();
		_compositeCatalogDirty = true;
		_guiPreviewDirty = true;
	}

	/// <summary>
	/// 重建组合控件目录：解析 Catalog.CompositeControls（.comc）。
	/// <para>优先使用已有会话的内存资产；只读缓存，不写盘、不触发预览。</para>
	/// </summary>
	public void RefreshCompositeControls()
	{
		_compositeControlList.Clear();
		if (Project == null) return;
		var byName = new Dictionary<string, CompositeControlInfo>(StringComparer.OrdinalIgnoreCase);
		foreach (AssetCatalog.AssetEntry entry in Catalog.CompositeControls)
		{
			try
			{
				GuiTreeAsset? asset = null;
				string full = Path.GetFullPath(entry.Uri);
				if (_guiSessions.TryGetValue(full, out GuiEditSession? session) && session.Asset != null)
				{
					asset = session.Asset;
				}
				else if (File.Exists(entry.Uri))
				{
					asset = GuiTreeSerializer.LoadFromFile(entry.Uri, new List<string>());
				}
				if (asset == null) continue;
				string canonical = GuiComposite.NormalizeTemplateName(entry.Name);
				if (canonical.Length == 0) canonical = Path.GetFileNameWithoutExtension(entry.Uri);
				byName[canonical] = new CompositeControlInfo(canonical, entry.Name, entry.Uri,
					Math.Max(1, asset.DesignWidth), Math.Max(1, asset.DesignHeight));
			}
			catch (Exception ex)
			{
				DebugLog.Warn($"[COMC] 组合控件目录解析失败：{entry.Uri}（{ex.GetType().Name}: {ex.Message}）");
			}
		}
		_compositeControlList.AddRange(byName.Values);
		_compositeControlList.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>按 canonical/.comc 候选查找组合控件信息；找不到返回 null。</summary>
	public CompositeControlInfo? FindCompositeControl(string? controlName)
	{
		string canonical = GuiComposite.NormalizeTemplateName(controlName);
		if (canonical.Length == 0) return null;
		foreach (CompositeControlInfo info in _compositeControlList)
			if (string.Equals(info.Name, canonical, StringComparison.OrdinalIgnoreCase)) return info;
		foreach (string candidate in GuiComposite.NameCandidates(canonical))
		{
			foreach (CompositeControlInfo info in _compositeControlList)
				if (string.Equals(info.CatalogName, candidate, StringComparison.OrdinalIgnoreCase)) return info;
		}
		return null;
	}

	/// <summary>组合控件引用问题数（菜单/提示用；由 <see cref="RefreshCompositeReferenceIssues"/> 维护）。</summary>
	public int CompositeReferenceIssueCount { get; private set; }

	/// <summary>上次保存时提示过的引用问题数（同一数量不重复刷日志）。</summary>
	private int _compositeIssueWarnCount = -1;

	/// <summary>
	/// 扫描全部 <c>.gui</c> + <c>.comc</c> 的组合控件引用问题：
	/// 模板缺失（改名/删除/未设置）与覆盖目标失效（模板内控件改名）。
	/// <para>★ 优先用已打开会话的内存资产（编辑器里刚改的引用也能立刻反映）。</para>
	/// </summary>
	public IReadOnlyList<CompositeReferenceIssue> ScanCompositeReferences()
	{
		var issues = new List<CompositeReferenceIssue>();
		if (Project == null) return issues;
		var templateCache = new Dictionary<string, TemplateCacheEntry>(StringComparer.OrdinalIgnoreCase);

		GuiTreeAsset? ResolveTemplate(string name)
		{
			string canonical = GuiComposite.NormalizeTemplateName(name);
			if (canonical.Length == 0) return null;
			if (templateCache.TryGetValue(canonical, out TemplateCacheEntry probe)) return probe.Asset;
			GuiTreeAsset? asset = null;
			CompositeControlInfo? info = FindCompositeControl(canonical);
			if (info != null) asset = LoadGuiAssetForScan(info.Uri);
			templateCache[canonical] = new TemplateCacheEntry(asset);
			return asset;
		}

		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (AssetCatalog.AssetEntry entry in Catalog.GuiFiles)
		{
			if (!seen.Add(Path.GetFullPath(entry.Uri))) continue;
			GuiTreeAsset? asset = LoadGuiAssetForScan(entry.Uri);
			issues.AddRange(CompositeReferenceScanner.Scan(asset, entry.Name, entry.Uri, ResolveTemplate));
		}
		foreach (AssetCatalog.AssetEntry entry in Catalog.CompositeControls)
		{
			if (!seen.Add(Path.GetFullPath(entry.Uri))) continue;
			GuiTreeAsset? asset = LoadGuiAssetForScan(entry.Uri);
			issues.AddRange(CompositeReferenceScanner.Scan(asset, entry.Name, entry.Uri, ResolveTemplate));
		}
		return issues;
	}

	/// <summary>扫描并刷新 <see cref="CompositeReferenceIssueCount"/>；返回问题数。</summary>
	public int RefreshCompositeReferenceIssues()
	{
		try
		{
			CompositeReferenceIssueCount = ScanCompositeReferences().Count;
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[COMC] 引用扫描失败：" + ex.Message);
			CompositeReferenceIssueCount = 0;
		}
		return CompositeReferenceIssueCount;
	}

	/// <summary>扫描用的资产读取（打开中的会话优先，保证未保存改动也参与判断）。</summary>
	private GuiTreeAsset? LoadGuiAssetForScan(string uri)
	{
		try
		{
			string full = Path.GetFullPath(uri);
			if (_guiSessions.TryGetValue(full, out GuiEditSession? session) && session.Asset != null)
				return session.Asset;
			if (!File.Exists(uri)) return null;
			GuiAssetKind kind = GuiTreeSerializer.InferKind(uri);
			return GuiTreeSerializer.FromJson(File.ReadAllText(uri), null, kind);
		}
		catch (Exception ex)
		{
			DebugLog.Warn($"[COMC] 扫描读取失败：{uri}（{ex.GetType().Name}: {ex.Message}）");
			return null;
		}
	}

	/// <summary>
	/// 把某个缺失模板批量改成另一个模板：遍历全部 .gui/.comc，命中的实例逐个改写并保存。
	/// <para>★ 每个资产走它自己的编辑会话（<see cref="GuiEditSession.SetCompositeTemplate"/>），
	/// 因此撤销/落盘与手工编辑完全同源。</para>
	/// </summary>
	/// <param name="missingTemplate">缺失的模板名（空串 = 未设置模板的实例）。</param>
	/// <param name="replacement">替换目标（必须已存在）。</param>
	/// <param name="message">结果说明。</param>
	public int ApplyCompositeReferenceRepair(string? missingTemplate, string? replacement, out string message)
	{
		message = string.Empty;
		if (Project == null)
		{
			message = "未打开工程。";
			return 0;
		}
		string missing = GuiComposite.NormalizeTemplateName(missingTemplate);
		string target = GuiComposite.NormalizeTemplateName(replacement);
		if (target.Length == 0)
		{
			message = "请选择替换目标。";
			return 0;
		}
		if (FindCompositeControl(target) == null)
		{
			message = "目标组合控件不存在：" + target;
			return 0;
		}
		int changed = 0;
		int assets = 0;
		var uris = new List<string>();
		foreach (AssetCatalog.AssetEntry entry in Catalog.GuiFiles) uris.Add(entry.Uri);
		foreach (AssetCatalog.AssetEntry entry in Catalog.CompositeControls) uris.Add(entry.Uri);
		foreach (string uri in uris)
		{
			GuiEditSession session = GetOrCreateGuiSession(uri);
			if (session.Asset?.Root == null) continue;
			var hits = new List<StoneEngine.GUI.GuiNodeData>();
			foreach (GuiLayoutEntry layout in GuiTreeLayout.Flatten(session.Root))
			{
				if (!GuiComposite.IsTemplateInstance(layout.Node)) continue;
				string current = GuiComposite.GetTemplateName(layout.Node) ?? string.Empty;
				if (!string.Equals(current, missing, StringComparison.OrdinalIgnoreCase)) continue;
				hits.Add(layout.Node);
			}
			if (hits.Count == 0) continue;
			foreach (StoneEngine.GUI.GuiNodeData node in hits)
				session.SetCompositeTemplate(node, target);
			if (session.Save())
			{
				changed += hits.Count;
				assets++;
			}
		}
		RefreshCompositeControls();
		RefreshCompositeReferenceIssues();
		message = changed == 0
			? "没有找到可改写的引用（可能已被修复）。"
			: $"已改写 {changed} 处引用（{assets} 个资产）。";
		return changed;
	}

	/// <summary>在控件树编辑器里打开某个 GUI/组合控件资产（引用修复对话框「打开该资产」用）。</summary>
	public void OpenGuiAssetForEdit(string uri)
	{
		if (string.IsNullOrWhiteSpace(uri) || !File.Exists(uri)) return;
		try
		{
			_ui?.OpenGuiEditor(uri);
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[GUI] 打开资产失败：" + ex.Message);
		}
	}

	/// <summary>扫描缓存占位（避免同一模板重复读盘；只在本类内部用）。</summary>
	private readonly record struct TemplateCacheEntry(GuiTreeAsset? Asset);

	/// <summary>取组合控件缩略图纹理（0 = 不可用）；首次调用在离屏 RT 上渲染一帧并缓存。</summary>
	public nint GetCompositeThumbnail(string? controlName)
		=> (_compositeThumbnails ??= new CompositeThumbnailCache(this)).GetTexture(controlName);

	/// <summary>当前缓存的缩略图数量（自检泄漏护栏用）。</summary>
	public int CompositeThumbnailCount => _compositeThumbnails?.Count ?? 0;

	/// <summary>丢弃全部缩略图（模板保存/目录变化时调用；下次显示自动重渲）。</summary>
	public void InvalidateCompositeThumbnails() => _compositeThumbnails?.InvalidateAll();

	/// <summary>
	/// 资产名 → ImGui 纹理句柄（属性框图片预览用）。0 = 解析不到/未就绪。
	/// <para>★ 句柄按资产名缓存并**只注册一次**；纹理是共享资源，不随控件销毁注销，
	/// 统一在编辑器 Dispose 时注销（否则每帧注册会泄漏 ImGui 纹理表）。</para>
	/// </summary>
	public nint GetTextureHandle(string? assetName)
	{
		if (string.IsNullOrWhiteSpace(assetName) || ImGui == null) return 0;
		if (_textureHandles.TryGetValue(assetName!, out nint cached)) return cached;
		Microsoft.Xna.Framework.Graphics.Texture2D? texture = ResolveGuiTexture(assetName);
		if (texture == null) return 0;
		nint handle = ImGui.RegisterTexture(texture);
		if (handle != 0) _textureHandles[assetName!] = handle;
		return handle;
	}

	/// <summary>编辑器活预览的组合控件文本读取（直接读磁盘，保证保存后立即可见）。</summary>
	internal string? ResolveCompositeControlText(string controlName)
	{
		CompositeControlInfo? info = FindCompositeControl(controlName);
		if (info == null) return null;
		try
		{
			// 打开中的 .comc 优先用会话内存资产：独立编辑器未保存时，嵌套预览也立即反映改动。
			string full = Path.GetFullPath(info.Uri);
			if (_guiSessions.TryGetValue(full, out GuiEditSession? session) && session.Asset != null)
				return GuiTreeSerializer.ToJson(session.Asset, StoneEngine.GUI.GuiAssetKind.CompositeControl);
			return File.Exists(info.Uri) ? File.ReadAllText(info.Uri) : null;
		}
		catch (Exception ex)
		{
			DebugLog.Warn($"[COMC] 组合控件《{controlName}》读取失败：{ex.GetType().Name}: {ex.Message}");
			return null;
		}
	}

	/// <summary>
	/// GUI 资产保存后失效资源管理器缓存：F6 预览/Player 通过 <c>IResourceManager.Load&lt;string&gt;</c>
	/// 读磁盘，缓存不失效会拿到旧内容（新加控件在预览里消失）。
	/// </summary>
	private void InvalidateGuiAssetCache(string uri)
	{
		try
		{
			string full = Path.GetFullPath(uri);
			string? name = Catalog.Assets
				.FirstOrDefault(a => string.Equals(Path.GetFullPath(a.Uri), full,
					StringComparison.OrdinalIgnoreCase))?.Name;
			name ??= Path.GetFileNameWithoutExtension(uri);
			GetService<IResourceManager>()?.Invalidate(name);
			GuiThemes.ResetCache();
		}
		catch (Exception ex)
		{
			DebugLog.Warn($"[GUI] 保存后失效资源缓存失败：{ex.GetType().Name}: {ex.Message}");
		}
	}

	/// <summary>当前的 GUI 会话集合（F5 前保存脏资产用）。</summary>
	public IReadOnlyCollection<GuiEditSession> GuiSessions => _guiSessions.Values;

	/// <summary>
	/// 把会话资产同步到活预览（面板编辑在会话外改完属性后也可显式调用）。
	/// <paramref name="forceRebuild"/> = .comc 保存/外观变化等必须整树重建（否则只就地同步）。
	/// </summary>
	public void RefreshGuiPreview(bool forceRebuild = false)
	{
		if (ActiveGuiSession == null || !GuiPreview.IsBound) return;
		// 会话 Reload 会换掉资产对象：先让预览跟上，否则后续属性/布局会写进旧树（运行时看着不动）。
		GuiPreview.Rebind(ActiveGuiSession.Asset);
		if (forceRebuild)
		{
			if (GuiPreview.Rebuild())
			{
				ActiveGuiSession.ClearStructureDirty();
				ResetGuiCursor();
			}
			return;
		}
		if (ActiveGuiSession.StructureDirty)
		{
			if (GuiPreview.Rebuild())
			{
				ActiveGuiSession.ClearStructureDirty();
				ResetGuiCursor();
			}
		}
		else
		{
			// 就地同步属性：不动光标（否则 hover 的 Hand 会被每帧打回箭头）。
			GuiPreview.Apply();
		}
	}

	/// <summary>
	/// 控件树加载/重建后把鼠标光标复位到箭头：旧控件可能在悬停时留下 Hand/自定义光标，
	/// 新树尚未被悬停时没人负责恢复 ⇒ 编辑器的箭头/十字/缩放光标体系被"卡"在控件光标上。
	/// <para>只在结构重建与退出运行时调用，<b>不要</b>放进每帧路径：那会打掉控件 hover 反馈。</para>
	/// </summary>
	private static void ResetGuiCursor()
	{
		Microsoft.Xna.Framework.Input.Mouse.SetCursor(
			Microsoft.Xna.Framework.Input.MouseCursor.Arrow);
	}

	private void OnGuiSessionChanged(GuiChangeKind kind)
	{
		if (kind == GuiChangeKind.Selection || ActiveGuiSession == null) return;
		RefreshGuiPreview();
	}

	/// <summary>资源名 → 纹理（GUI 活预览的 PictureBox 用；失败返回 null）。</summary>
	internal Texture2D? ResolveGuiTexture(string assetName)
	{
		if (string.IsNullOrWhiteSpace(assetName)) return null;
		try
		{
			return GetService<IResourceManager>()?.Load<Texture2D>(assetName);
		}
		catch (Exception ex)
		{
			DebugLog.Warn($"[GUI] 图片资产《{assetName}》加载失败：{ex.GetType().Name}: {ex.Message}");
			return null;
		}
	}

	/// <summary>进入 GUI 模式时绑定会话 + 活预览（离开时解绑）。</summary>
	private void BindGuiSessionForNode(Node? live)
	{
		if (live == null)
		{
			UnbindGuiSession();
			return;
		}
		StoneEngine.GUI.UIDesktop? uiDesktop = live.GetComponent<StoneEngine.GUI.UIDesktop>();
		if (uiDesktop?.Desktop == null || string.IsNullOrWhiteSpace(uiDesktop.GuiAsset))
		{
			UnbindGuiSession();
			return;
		}
		AssetCatalog.AssetEntry? entry = Catalog.Find(uiDesktop.GuiAsset);
		if (entry == null || !File.Exists(entry.Uri))
		{
			UnbindGuiSession();
			DebugLog.Warn($"[GUI] 界面资产《{uiDesktop.GuiAsset}》未找到，视口编辑只显示运行时控件（不能拖拽）。");
			return;
		}
		GuiEditSession session = GetOrCreateGuiSession(entry.Uri);
		BindGuiSession(live, uiDesktop.Desktop, session);
	}

	/// <summary>把某个 GUI 会话绑定到当前 GUIDesktop 的运行时 Desktop（仅场景 .gui 界面编辑）。</summary>
	private void BindGuiSession(Node live, StoneEngine.GUI.Desktop desktop, GuiEditSession session)
	{
		UnbindGuiSession();
		ActiveGuiSession = session;
		session.Changed += OnGuiSessionChanged;
		GuiViewTransform = ComputeGuiDesignTransform();
		GuiPageLayout.Bind(session, this);
		// 字体资产字节来自资源管理器（与运行时同一份解析）；主题 XML 资产同理；控件事件宿主 = 当前 GUIDesktop 实况节点。
		GuiFonts.FontBytesProvider = ResolveGuiFontBytes;
		GuiThemes.ThemeTextProvider = ResolveGuiThemeText;
		Guid eventOwnerGuid = live.Guid;
		GuiPreview.EventOwner = () => FindLiveNode(eventOwnerGuid);
		GuiPreview.EventDispatcher = null; // 用 SceneAssets 的默认桥（GuiEventBridge）
		GuiPreview.TemplateTextProvider = ResolveCompositeControlText;
		GuiPreview.Bind(desktop, session.Asset, ResolveGuiTexture, GuiViewTransform);
		if (GuiPreview.Rebuild()) session.ClearStructureDirty();
		// 绑定/重建后复位光标：旧会话可能留了 Hand，新树尚未悬停时没人负责恢复。
		ResetGuiCursor();
		if (session.Selection.Count == 0 && session.Root != null) session.Select(session.Root);
	}

	private void UnbindGuiSession()
	{
		if (ActiveGuiSession != null)
		{
			ActiveGuiSession.Changed -= OnGuiSessionChanged;
			GuiPageLayout.Unbind(ActiveGuiSession);
		}
		ActiveGuiSession = null;
		GuiViewTransform = GuiDesignTransform.Identity;
		GuiPreview.EventOwner = null;
		GuiPreview.Clear();
		GuiViewport?.Reset();
		// 离开 GUI 模式：解绑后没有任何控件负责恢复光标，兜底回箭头。
		ResetGuiCursor();
	}

	/// <summary>
	/// 打开（或聚焦）独立组合控件编辑面板（<c>.comc</c>）。
	/// <para>组合控件不再是 .gui 模板，也不借用 GUIDesktop 的 Desktop；面板自带预览 Desktop/RT。</para>
	/// </summary>
	public bool OpenCompositeControlEditor(string? controlName)
	{
		CompositeControlInfo? info = FindCompositeControl(controlName);
		if (info == null && Project != null)
		{
			RefreshCompositeControls();
			info = FindCompositeControl(controlName);
		}
		if (info == null || !File.Exists(info.Uri))
		{
			DebugLog.Warn($"[COMC] 组合控件《{controlName}》未找到，无法打开编辑面板。");
			return false;
		}
		if (_ui == null) return false;
		bool opened = _ui.OpenCompositeControlEditor(info.Name);
		if (opened) ActivateCompositeInspector();
		return opened;
	}

	/// <summary>请求弹出「创建组合控件」命名对话框（Toolbox 按钮/菜单用）。</summary>
	public void RequestCreateCompositeControl() => _ui?.RequestCreateCompositeControlDialog();

	/// <summary>是否有独立组合控件编辑面板打开。</summary>
	public bool IsCompositeControlEditorOpen => _ui?.ActiveCompositeControlEditor != null;

	/// <summary>当前活动组合控件名（无则 null；Toolbox 过滤自引用用）。</summary>
	public string? ActiveCompositeControlName => _ui?.ActiveCompositeControlName;

	/// <summary>当前活动组合控件编辑会话（检查器/控件树共用面板路由）。</summary>
	public GuiEditSession? ActiveCompositeSession => _ui?.ActiveCompositeControlEditor?.Session;

	/// <summary>组合控件预览/控件树本帧是否获得焦点（由各自窗口 Draw 置位，EditorUi 每帧清）。</summary>
	public bool CompositePreviewFocused { get; set; }
	public bool CompositeTreeFocused { get; set; }

	/// <summary>
	/// 检查器的“当前编辑上下文”是否属于组合控件。只在明确点中组合控件预览/控件树时置 true，
	/// 点游戏视口/层级/场景时置 false；点检查器自身不改变它 —— 否则在场景 GUI 资产检查器里
	/// 点一次「保存」，焦点落到检查器就会被误判成“离开游戏视口 → 切到组合控件”。
	/// </summary>
	public bool CompositeInspectorActive { get; private set; }

	/// <summary>打开/重新激活组合控件时显式进入组合控件检查上下文。</summary>
	public void ActivateCompositeInspector() => CompositeInspectorActive = true;

	/// <summary>进入场景 GUI 编辑时显式回到场景资产检查上下文。</summary>
	public void DeactivateCompositeInspector() => CompositeInspectorActive = false;

	/// <summary>Inspector 绘制前：游戏侧有焦点则立即让位（同帧生效）。</summary>
	public void UpdateInspectorFocusBeforeDraw()
	{
		if (GameInspectorFocus) CompositeInspectorActive = false;
	}

	/// <summary>组合控件窗口绘制后：只有明确聚焦预览/控件树才切回组合控件（下一帧生效）。</summary>
	public void UpdateInspectorFocusAfterCompositeDraw()
	{
		if (CompositePreviewFocused || CompositeTreeFocused) CompositeInspectorActive = true;
	}

	/// <summary>检查器当前是否应显示组合控件。</summary>
	public bool ShowCompositeInspector =>
		ActiveCompositeSession != null && CompositeInspectorActive && !GameInspectorFocus;

	/// <summary>把已知控件加到活动组合控件编辑器（工具箱双击；成功返回 true）。</summary>
	public bool TryAddControlToActiveCompositeEditor(string type)
		=> _ui?.TryAddControlToActiveCompositeEditor(type) ?? false;

	/// <summary>把 .comc 实例加到活动组合控件编辑器（工具箱双击；成功返回 true）。</summary>
	public bool TryAddCompositeToActiveCompositeEditor(string controlName)
		=> _ui?.TryAddCompositeToActiveCompositeEditor(controlName) ?? false;

	/// <summary>组合控件保存后刷新场景里其它 GUIDesktop（跳过当前编辑节点；运行中不动）。</summary>
	private void RefreshOtherGuiDesktops()
	{
		if (IsPlaying) return;
		Scene? scene = Scenes?.Current;
		if (scene == null) return;
		Guid? active = GuiEditNodeGuid;
		foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
		{
			if (active.HasValue && node.Guid == active.Value) continue;
			UIDesktop? uiDesktop = node.GetComponent<UIDesktop>();
			if (uiDesktop == null || string.IsNullOrWhiteSpace(uiDesktop.GuiAsset)) continue;
			uiDesktop.ReloadGuiAsset();
		}
	}

	/// <summary>字体资产字节读取（GUI 字体下拉/预览用；缺失返回 null 由 GUI 回退内置字体）。</summary>
	internal byte[]? ResolveGuiFontBytes(string assetName)
	{
		if (string.IsNullOrWhiteSpace(assetName)) return null;
		try
		{
			return GetService<IResourceManager>()?.Load<byte[]>(assetName);
		}
		catch (Exception ex)
		{
			DebugLog.Warn($"[GUI] 字体资产《{assetName}》读取失败：{ex.GetType().Name}: {ex.Message}");
			return null;
		}
	}

	/// <summary>主题 XML 文本读取（GUI 主题下拉/预览用；内置主题不走这里）。</summary>
	internal string? ResolveGuiThemeText(string assetName)
	{
		if (string.IsNullOrWhiteSpace(assetName)) return null;
		try
		{
			return GetService<IResourceManager>()?.Load<string>(assetName);
		}
		catch (Exception ex)
		{
			DebugLog.Warn($"[GUI] 主题资产《{assetName}》读取失败：{ex.GetType().Name}: {ex.Message}");
			return null;
		}
	}

	/// <summary>GUI 控件树面板解析（检查器在 GUI 模式复用其资产/控件属性绘制）。</summary>
	public Func<GuiEditSession, StoneEngine.Editor.UI.GuiEditorPanel?>? GuiEditorPanelResolver { get; set; }

	/// <summary>控件列表（Toolbox）拖拽中的控件类型：按下时设置，视口释放时消费。</summary>
	public string? GuiToolboxDragType { get; set; }

	/// <summary>控件列表（Toolbox）拖拽中的 .comc 组合控件名（与 <see cref="GuiToolboxDragType"/> 二选一）。</summary>
	public string? GuiToolboxDragTemplate { get; set; }

	/// <summary>清空 Toolbox 拖拽载荷（拖完/视口外松开）。</summary>
	public void ClearGuiToolboxDrag()
	{
		GuiToolboxDragType = null;
		GuiToolboxDragTemplate = null;
	}

	/// <summary>
	/// 把工具箱拖入的控件添加到视口落点：命中容器 → 加到容器内（局部坐标）；命中 TabControl →
	/// 加到当前页；空白/非容器 → 加到根面板（绝对设计坐标）。
	/// </summary>
	public void AddGuiControlAt(string type, Microsoft.Xna.Framework.Vector2 design)
	{
		GuiEditSession? session = ActiveGuiSession;
		if (session?.Root == null || !GuiControlFactory.AddableTypes.Contains(type)) return;
		Microsoft.Xna.Framework.Point size = GuiControlFactory.DefaultSize(type);
		GuiNodeData? hit = GuiTreeLayout.HitTest(session.Root, design, session.RectOverride, session.VisibleOverride);
		if (hit != null && GuiControlFactory.IsNonVisual(hit.Type)) hit = null;
		GuiNodeData? node;
		if (hit != null && string.Equals(hit.Type, "TabControl", StringComparison.Ordinal))
		{
			// TabControl 自己决定页；位置用页面默认落点（拖到页条/内容区的语义由 AddControl 处理）。
			node = session.AddControl(type, hit);
		}
		else
		{
			GuiNodeData parent = hit != null && GuiControlFactory.IsContainer(hit.Type)
				? hit
				: session.ParentOf(hit) ?? session.Root;
			Microsoft.Xna.Framework.Rectangle parentAbs = session.AbsoluteRectOf(parent);
			int localX = Math.Max(0, (int)MathF.Round(design.X - parentAbs.X) - size.X / 2);
			int localY = Math.Max(0, (int)MathF.Round(design.Y - parentAbs.Y) - size.Y / 2);
			node = session.AddControl(type, parent, localX, localY);
		}
		if (node == null) return;
		session.Select(node);
		session.NotifyProperties($"添加控件：{type}");
	}

	/// <summary>
	/// 把 Toolbox 的 .comc 组合控件拖入视口落点：尺寸取组合控件设计尺寸；落点规则与
	/// <see cref="AddGuiControlAt"/> 一致（容器内/当前 Tab 页/空白根层）。
	/// </summary>
	public void AddGuiCompositeAt(string templateName, Microsoft.Xna.Framework.Vector2 design)
	{
		GuiEditSession? session = ActiveGuiSession;
		if (session?.Root == null) return;
		CompositeControlInfo? info = FindCompositeControl(templateName);
		if (info == null)
		{
			session.Status = "组合控件缺失：" + templateName;
			return;
		}
		int width = Math.Max(1, info.DesignWidth);
		int height = Math.Max(1, info.DesignHeight);
		GuiNodeData? hit = GuiTreeLayout.HitTest(session.Root, design, session.RectOverride, session.VisibleOverride);
		if (hit != null && GuiControlFactory.IsNonVisual(hit.Type)) hit = null;
		GuiNodeData? node;
		if (hit != null && string.Equals(hit.Type, "TabControl", StringComparison.Ordinal))
		{
			node = session.AddComposite(info.Name, width, height, hit);
		}
		else
		{
			GuiNodeData parent = hit != null && GuiControlFactory.IsContainer(hit.Type)
				? hit
				: session.ParentOf(hit) ?? session.Root;
			Microsoft.Xna.Framework.Rectangle parentAbs = session.AbsoluteRectOf(parent);
			int localX = Math.Max(0, (int)MathF.Round(design.X - parentAbs.X) - width / 2);
			int localY = Math.Max(0, (int)MathF.Round(design.Y - parentAbs.Y) - height / 2);
			node = session.AddComposite(info.Name, width, height, parent, localX, localY);
		}
		if (node == null) return;
		session.Select(node);
	}

	internal TilemapEditSession? TileEdit => _tileEdit;

	public Guid? TileEditNodeGuid => _tileEdit?.NodeGuid;

	public bool HasUnsavedTileEdits => _tileJournal.DirtyNodeCount > 0;

	internal bool ColliderGenHasPreview => ShowColliderGenDialog && ColliderGenTexId != IntPtr.Zero;

	internal Func<string, bool>? UnsavedConfirmOverride { get; set; }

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
		if (ns.StartsWith("StoneEngine.Animation", StringComparison.Ordinal))
		{
			return "动画";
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
		Window.Title = options?.Config.WindowTitle ?? "StoneEngine Editor";
		ConsoleLogBridge.Install();
		Services.AddService(typeof(IRenderManagerInitializer), new RenderManagerInitializer());
		Services.AddService(typeof(IAudioSystemInitializer), new AudioSystemInitializer());
		Services.AddService(typeof(IInputPipelineInitializer), new InputPipelineInitializer());
		Services.AddService(typeof(IResourceManagerInitializer), new ResourceManagerInitializer());
		Services.AddService(typeof(IImGuiInitializer), new ImGuiSystemInitializer());
		Services.AddService(typeof(IPhysicsControllerInitializer), new PhysicsControllerInitializer());
		Services.AddService(typeof(IParticleSystemInitializer), new ParticleSystemInitializer());
		Services.AddService(typeof(ITriggerSystemInitializer), new TriggerSystemInitializer());
		Services.AddService(typeof(IScriptSystemInitializer), new ScriptManagerInitializer());
		ScriptOptions.Instance.HotkeyReload = false;
		Services.AddService(typeof(ISaveSystemInitializer), new SaveSystemInitializer());
	}

	protected internal override void OnInitialize()
	{
		base.OnInitialize();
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
		Scan(typeof(RigidBody2D).Assembly);
		Scan(typeof(ScriptComponent).Assembly);
		Scan(typeof(Animator).Assembly);
		Scan(typeof(ParticleSystem).Assembly);
		Scan(typeof(TileMapCollision2D).Assembly);
		Scan(typeof(Trigger).Assembly);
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
		_viewport.PickRequested += (Microsoft.Xna.Framework.Vector2 pos) =>
		{
			// ★ GUI 控件编辑模式：左键归控件编辑（点选/拖动/缩放手柄/框选），
			//   不能再顺手改选中节点 —— 否则"点一下控件"会把 GUIDesktop 选中换成别的节点并退出 GUI 模式。
			if (GuiEditMode) return;
			EditorScene editScene = EditScene;
			// ★ 选中 GUIDesktop 但未进入界面编辑时，视口仍要能拾取其它节点（否则无法切换选中）。
			//   只有 GUI 控件编辑模式才把左键归控件编辑（上面的 early return）。
			if (editScene?.EditorCamera != null && !_gizmo.IsOverHandle(pos))
			{
				Node node = ScenePicker.Pick(EnumerateEditScenes().Reverse().ToList(), editScene.EditorCamera, pos);
				SelectNode(node?.Guid);
			}
		};
		IRenderManager renderManager = RenderManager;
		if (renderManager != null)
		{
			renderManager.Rendered += (object? _, RenderManagerEventArgs e) =>
			{
				if (!IsPlaying)
				{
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
			};
		}
		InputPipeline.GetLayer<GamePlayerInputLayer>().Enabled = false;
		NewEmptyScene();
		Ticking += (object _, GameLifecycleEventArgs _) =>
		{
			// ★ 在渲染之前把视口 RT / 设计分辨率对齐到"上一帧量到的面板尺寸"。
			//   面板（ImGui）在 Draw 之后才画，旧实现只在面板里调 EnsureViewportTarget ⇒
			//   本帧渲染永远用上一帧（甚至更旧）的尺寸：世界按旧 VR 绘制、叠加层按新尺寸绘制，
			//   表现就是"画布内容与 gizmo/网格整体错位、缩放不一致"（实测）。
			if (!IsPlaying) SyncViewportTargetBeforeRender();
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
			if (_options.SmokeFrames > 0 && ++_frameCount >= _options.SmokeFrames)
			{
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
			// ★ 编辑器内：<b>只要不在播放态，控件事件一律不派发</b>。
			//   旧逻辑只在 GuiEditMode 下抑制 ⇒ 关掉「未选中 GUIDesktop 时隐藏界面」后
			//   GuiEditMode=false，控件绑定的脚本回调会真实执行（EXIT 按钮 → 脚本 RequestExit
			//   → 编辑器被关掉；IME 也被真实控件反复驱动）。
			//   交互反馈（hover/按下/原生操作）由 InputEnabled 单独控制，不受这里影响。
			bool suppressGuiDispatch = !IsPlaying;
			StoneEngine.GUI.GuiControlEvents.SuppressDispatch = suppressGuiDispatch;
			if (GuiPreview.IsBound) GuiPreview.InputEnabled = !(GuiEditMode && !IsPlaying);
			// IME 由桌面自身负责挂载（设计态也挂，中文输入可用）。
			// ★ 不再由编辑器全局关闭：真正的问题不是"挂载"，而是辅助桌面（缩略图/预览）
			//   反复新建 Desktop 抢挂同一窗口的 WndProc 链 —— 已在那些桌面设 ImeHookEnabled=false。
			SyncTileEditJournal();
			if (!IsPlaying)
			{
				_tilePaint?.Update();
			}
		};
		if (ImGui != null)
		{
			_ui = new EditorUi(this);
			ImGui.OnFrame += _ui.Draw;
			// 遮罩压在面板之上；浮窗最后画（两者都用前景 draw list，订阅顺序即层级）。
			ImGui.OnFrame += DrawRuntimeMask;
			ImGui.OnFrame += DrawToast;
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
		if (_options.PlayShot)
		{
			// 播放态取证：进入 F6 预览并保持（--shot 在冒烟末几帧抓真实画面）。
			StartPlay();
			Console.WriteLine("[取证] play-shot：IsPlaying=" + IsPlaying + "，Workspace=" + (Workspace != null));
			DebugLog.Info("[取证] 播放态截图：已进入 F6 视口预览");
		}
		if (_options.TileMapFallbackShot)
		{
			StartTileMapFallbackShot();
		}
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
		ForceSceneMenuPopupOnce = true;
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

	public void ReloadScene(bool preserveCamera = true, UnloadPolicy currentPolicy = UnloadPolicy.UnloadContent,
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
		if (pick2?.Guid != bDoc.Guid)
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AL 子节点越级了：期望 B，实得 " + (pick2?.Name ?? "null"));
		}
		SetProperties(aDoc.Guid, "StoneEngine.Tilemap.TileMapRenderer", ("Order", 9));
		Node pick3 = ScenePicker.Pick(EditScene, pickCam, probeScreen);
		if (pick3?.Guid != aChildDoc.Guid)
		{
			throw new InvalidOperationException("[SelfCheck] 4.6AL 父槽位前移后子树未整块前移：期望 AChild，实得 " + (pick3?.Name ?? "null"));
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
		Console.WriteLine("[SelfCheck] 4.6AL PASS：新节点自动排序（同级最大+1）+ 拾取按叠放次序（含「子节点不越级」）+ 置前/置后并规整 0..n-1");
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

	public int GetActiveTileLayer(TileMap map)
	{
		if (map == null)
		{
			return 0;
		}
		if (_tileEdit != null && _tileEdit.NodeGuid == map.Guid)
		{
			return _tileEdit.ActiveLayer;
		}
		int i;
		return _activeTileLayer.TryGetValue(map.Guid, out i) ? i : 0;
	}

	public void SetActiveTileLayer(TileMap map, int index)
	{
		if (map != null)
		{
			int clamped = ((map.Layers.Count > 0) ? Math.Clamp(index, 0, map.Layers.Count - 1) : 0);
			_activeTileLayer[map.Guid] = clamped;
			if (_tileEdit != null && _tileEdit.NodeGuid == map.Guid)
			{
				_tileEdit.ActiveLayer = clamped;
			}
		}
	}

	/// <summary>
	/// <b>新建空白地图并绑定到节点</b>（旧入口，保留签名做兼容转发）。
	/// </summary>
	/// <returns>错误信息；成功返回 null。</returns>
	public string? NewMapAndBind(TileMap map, string assetName, int width, int height, int tileWidth, int tileHeight)
		=> map == null
			? "实况 TileMap 节点不存在"
			: CreateTileMapAsset(map.Guid, assetName, width, height, tileWidth, tileHeight, "图层1",
				overwrite: true);

	/// <summary>
	/// <b>在编辑器内新建一张空白地图</b>：生成 <c>.setmx</c> + 写入节点的 <c>MapAssetName</c> + 从磁盘重载。
	/// <para>
	/// ★ <b>先在临时 TileMap 上写盘</b>：命名/权限/磁盘任何一步失败都不会把当前节点已装载的地图
	/// 换成半成品（旧实现直接 <c>map.SetData(新数据)</c> 再写，失败后节点就停在"有数据但没资产"的状态）。
	/// </para>
	/// <para>
	/// ★ 与"外部导入"共用同一条装载链：绑定后由 <c>SceneTileMapBinder</c> 从磁盘重建，
	/// 所以新建的地图和手写/外部导出的 <c>.setmx</c> 在运行期没有任何区别。
	/// </para>
	/// </summary>
	/// <param name="nodeGuid">目标 TileMap 节点 Guid。</param>
	/// <param name="assetName">Content 相对资产名（不带扩展名；可含子目录）。</param>
	/// <param name="width">宽（格）。</param>
	/// <param name="height">高（格）。</param>
	/// <param name="tileWidth">单瓦片宽（像素）。</param>
	/// <param name="tileHeight">单瓦片高（像素）。</param>
	/// <param name="layerName">首层名（空则「图层1」）。</param>
	/// <param name="overwrite">目标文件已存在时是否允许覆盖。</param>
	/// <returns>错误信息；成功返回 null。</returns>
	public string? CreateTileMapAsset(Guid nodeGuid, string? assetName, int width, int height,
		int tileWidth, int tileHeight, string? layerName = null, bool overwrite = false)
	{
		TileMap? live = ResolveEditableMap(nodeGuid).Map;
		if (live == null)
		{
			return "目标节点不是已装载的 TileMap 节点";
		}

		// 1) 校验 + 在临时节点上生成并写盘（失败不碰 live 节点）
		string? writeError = TilemapAssetWriter.CreateBlankAsset(live, assetName, width, height,
			tileWidth, tileHeight, layerName, Project?.ContentDir, overwrite,
			out string name, out _);
		if (writeError != null)
		{
			return writeError;
		}

		// 2) 写文档 + 刷新目录 + 重建场景（binder 从刚写出的文件装载）
		BindTileMapAsset(nodeGuid, name);
		if (ResolveEditableMap(nodeGuid).Map?.Data == null)
		{
			return $"已写出 {name}.setmx，但节点未能装载（请刷新资源目录后重新选择「地图数据」）";
		}
		return null;
	}

	// ==================== 自定义占位色板（无图集兜底用）====================

	private static string TilePaletteKey(TileMap map)
		=> string.IsNullOrWhiteSpace(map.MapAssetName)
			? "node:" + map.Guid.ToString("N")
			: map.MapAssetName!;

	private static uint PackTilePaletteColor(Color c)
		=> ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

	private static Color UnpackTilePaletteColor(uint v)
		=> new Color((byte)(v >> 16), (byte)(v >> 8), (byte)v, (byte)255);

	/// <summary>未打开工程时的会话内色板（避免"创建色块没反应"；有工程时以工程文件为准）。</summary>
	private readonly Dictionary<string, List<uint>> _customTilePaletteMemory = new(StringComparer.Ordinal);

	/// <summary>缓存归属的工程实例：换工程时自动失效，避免把上一个工程的色板带过来。</summary>
	private object? _customTilePaletteProject;

	private List<uint>? PalettePackedForRead(string key)
	{
		var palettes = Project?.CustomTilePalettes;
		if (palettes != null && palettes.TryGetValue(key, out var packed)) return packed;
		return _customTilePaletteMemory.TryGetValue(key, out var mem) ? mem : null;
	}

	private List<uint> PalettePackedForWrite(string key)
	{
		var proj = Project;
		if (proj != null)
		{
			proj.CustomTilePalettes ??= new Dictionary<string, List<uint>>();
			if (!proj.CustomTilePalettes.TryGetValue(key, out var list) || list == null)
			{
				list = new List<uint>();
				proj.CustomTilePalettes[key] = list;
			}
			return list;
		}
		if (!_customTilePaletteMemory.TryGetValue(key, out var mem))
		{
			mem = new List<uint>();
			_customTilePaletteMemory[key] = mem;
		}
		return mem;
	}

	/// <summary>取该地图的自定义占位色（GID 9 起）；按 key 缓存，UI 每帧读取无分配。</summary>
	public IReadOnlyList<Color>? CustomTilePaletteFor(TileMap map)
	{
		if (map == null) return null;
		if (!ReferenceEquals(_customTilePaletteProject, Project))
		{
			_customTilePaletteProject = Project;
			_customTilePaletteCache.Clear();
		}
		string key = TilePaletteKey(map);
		if (_customTilePaletteCache.TryGetValue(key, out var cached)) return cached;
		var packed = PalettePackedForRead(key);
		if (packed == null || packed.Count == 0) return null;
		var list = new List<Color>(packed.Count);
		foreach (uint v in packed) list.Add(UnpackTilePaletteColor(v));
		_customTilePaletteCache[key] = list;
		return list;
	}

	/// <summary>
	/// <b>新建任意颜色的占位色块</b>：追加到色表，返回分配给它的 GID（9、10、11…）。
	/// <para>不删除、只追加/重写，是为了让已画在地图上的 GID 永远指向同一个颜色。</para>
	/// </summary>
	public int AddCustomTileColor(TileMap map, Color color)
	{
		if (map == null) return TileFallbackPalette.ColorCount + 1;
		string key = TilePaletteKey(map);
		var packed = PalettePackedForWrite(key);
		packed.Add(PackTilePaletteColor(color));
		_customTilePaletteCache.Remove(key);
		SaveProjectPalette();
		InjectCustomTilePalette(map);
		return TileFallbackPalette.ColorCount + packed.Count;
	}

	/// <summary>重写某个已有自定义色块的颜色（索引不变 ⇒ 已画 GID 不漂移）。</summary>
	public bool UpdateCustomTileColor(TileMap map, int gid, Color color)
	{
		if (map == null) return false;
		string key = TilePaletteKey(map);
		var packed = PalettePackedForRead(key);
		if (packed == null) return false;
		int index = gid - TileFallbackPalette.ColorCount - 1;
		if (index < 0 || index >= packed.Count) return false;
		packed[index] = PackTilePaletteColor(color);
		_customTilePaletteCache.Remove(key);
		SaveProjectPalette();
		InjectCustomTilePalette(map);
		return true;
	}

	private void SaveProjectPalette()
	{
		var proj = Project;
		if (proj == null || string.IsNullOrEmpty(proj.RootPath)) return;
		try { proj.Save(); }
		catch (Exception ex) { DebugLog.Warn("[瓦片地图] 自定义色板写入工程失败：" + ex.Message); }
	}

	/// <summary>把工程色板注入实况渲染器（新建/更新后立即生效，不等 ReloadScene）。</summary>
	private void InjectCustomTilePalette(TileMap map)
	{
		if (map?.Renderer != null)
			map.Renderer.CustomFallbackColors = CustomTilePaletteFor(map);
	}

	/// <summary>
	/// UI 取证（<c>--tilemap-create-shot</c>）：启动时建一个<b>无数据</b> TileMap 探针并打开
	/// 「新建瓦片地图」对话框，配合 <c>--shot</c> 抓真实帧核对排版。
	/// <para>不写场景、不绑定资产；探针只存在于内存，进程退出即弃。</para>
	/// </summary>
	private void StartTileMapCreateShot()
	{
		if (Document == null) return;
		AddNode(null, "StoneEngine.Tilemap.TileMap", "TileMapCreateShotProbe");
		SceneNodeData? probe = Document.Root.Children.LastOrDefault(n => n.Name == "TileMapCreateShotProbe");
		if (probe == null) return;
		TileMapCreateDialog.RequestNew(this, probe.Guid);
		if (_options.SmokeFrames < 10) _options.SmokeFrames = 10;
		if (string.IsNullOrEmpty(_options.ShotPath))
			_options.ShotPath = Path.Combine(Path.GetTempPath(), "stone_tilemap_create_ui.png");
		Console.WriteLine("[取证] 新建瓦片地图对话框：" + _options.ShotPath);
	}

	/// <summary>
	/// 渲染取证（<c>--tilemap-fallback-shot</c>）：建一张<b>无瓦片集</b>的内存地图并写入 GID，
	/// 进入编辑模式，若干帧后读取 <see cref="TileMapRenderer.DebugFallbackTiles"/> 与全局绘制增量。
	/// <para>不写 .setmx、不绑定资产；探针只存在于内存，进程退出即弃。</para>
	/// </summary>
	private void StartTileMapFallbackShot()
	{
		if (Document == null) return;
		AddNode(null, "StoneEngine.Tilemap.TileMap", "TileMapFallbackProbe");
		SceneNodeData? probe = Document.Root.Children.LastOrDefault(n => n.Name == "TileMapFallbackProbe");
		if (probe == null) return;
		if (FindLiveNode(probe.Guid) is not TileMap map) return;

		map.SetData(TilemapAssetWriter.NewMapData(8, 4, 16, 16, "L0",
			Math.Max(1, map.Chunking.ChunkSize), Project?.ContentDir?.Replace('\\', '/')));
		map.SetTile(0, 1, 1, 1);
		map.SetTile(0, 2, 1, 2);
		map.SetTile(0, 3, 1, 3);
		// 自定义色取证：GID 9 + 直接注入一张临时色表（不写工程文件，避免污染用户工程）
		map.SetTile(0, 4, 1, TileFallbackPalette.ColorCount + 1);
		if (map.Renderer != null)
			map.Renderer.CustomFallbackColors = new[] { new Color(17, 129, 213, 255) };
		if (!EnterTileEditMode(probe.Guid, out string why))
			Console.WriteLine("[取证] 进入瓦片编辑模式失败：" + why);

		if (_options.SmokeFrames < 90) _options.SmokeFrames = 90;
		long baseline = TileMapRenderer.DebugDrawnTilesTotal;
		int frames = 0;
		bool aDone = false;
		int bFrame = -1;
		Ticking += (object _, GameLifecycleEventArgs _) =>
		{
			frames++;
			if (aDone && frames != bFrame) return;
			// 后台窗口的 Draw 相位稀疏：主动驱动一帧，并且**等到真的提交过**才采样（与 4.6AN 同款补偿）
			try
			{
				if (RenderManager is RenderManager rm) rm.Draw(new GameTime());
			}
			catch (Exception ex)
			{
				Console.WriteLine("[4.6AQ] 主动驱动渲染失败：" + ex.Message);
				return;
			}
			var renderer = (FindLiveNode(probe.Guid) as TileMap)?.Renderer;
			int fallback = renderer?.DebugFallbackTiles ?? 0;
			long delta = TileMapRenderer.DebugDrawnTilesTotal - baseline;
			int drawn = renderer?.DebugDrawnTiles ?? 0;
			int tilesets = renderer?.DebugTilesetCount ?? -1;
			bool on = renderer?.FallbackTileRendering ?? false;
			if (!aDone)
			{
				// 只有出现真实提交才下结论；否则继续下一帧（最多 60 帧）
				if (delta <= 0 || fallback <= 0)
				{
					if (frames < 60) return;
					Console.WriteLine($"[4.6AQ] A INCONCLUSIVE：60 帧内渲染器未提交（帧={frames} 瓦片集={tilesets} 开关={on} 累计增量={delta}）");
				}
				else
				{
					var customColors = renderer?.CustomFallbackColors;
					var mapped = TileFallbackPalette.ForGid(TileFallbackPalette.ColorCount + 1, customColors);
					var expected = new Color(17, 129, 213, 255);
					Console.WriteLine($"[4.6AQ] 无图集兜底渲染：帧={frames} 瓦片集={tilesets} 开关={on} 本帧绘制={drawn} 兜底={fallback} 累计绘制增量={delta}");
					Console.WriteLine($"[4.6AR] 自定义色映射：自定义色数={customColors?.Count ?? 0}，GID 9 = {mapped}（期望 {expected}）");
					Console.WriteLine(mapped == expected && fallback >= 4 && drawn >= 4
						? "[4.6AQ] A PASS：固定色 3 格 + 自定义色 1 格，渲染器确实提交了占位块且自定义色命中"
						: "[4.6AQ] A INCONCLUSIVE：提交格数或自定义色映射不符");
				}
				aDone = true;
				bFrame = frames + 5;
				// 反向断言：关掉开关，5 帧后必须回到"一格都不画"的旧行为
				if (renderer != null) renderer.FallbackTileRendering = false;
				return;
			}
			Console.WriteLine($"[4.6AQ] 无图集兜底渲染：帧={frames} 瓦片集={tilesets} 开关={on} 本帧绘制={drawn} 兜底={fallback} 累计绘制增量={delta}");
			Console.WriteLine(!on && fallback == 0 && drawn == 0
				? "[4.6AQ] B PASS（反向）：关闭兜底后 4 格不再提交，旧行为保持可回滚"
				: "[4.6AQ] B FAIL（反向）：关闭兜底后仍有提交或开关未生效");
		};
		Console.WriteLine("[取证] 无图集兜底探针：8×4，GID 1/2/3 + 自定义 GID 9，逐帧驱动渲染直到出现真实提交（最多 90 帧）");
	}

	public void BindTileMapAsset(Guid nodeGuid, string assetName)
	{
		SceneNodeData docNode = FindDocNodeByGuid(nodeGuid);
		string key = NodePropertyKeyFor(docNode) ?? string.Empty;
		if (!string.IsNullOrEmpty(key))
		{
			SetProperties(nodeGuid, key, ("MapAssetName", assetName));
		}
		_tileJournal.Clear(nodeGuid);
		RefreshCatalog();
		ReloadScene();
		_tileJournal.Invalidate(nodeGuid);
	}

	public Node? LiveNodeOf(Guid guid)
	{
		return FindLiveNode(guid);
	}

	public SceneNodeData? FindDocNodeByGuid(Guid guid)
	{
		return (Document == null) ? null : FindDocNode(Document, guid);
	}

	public void RefreshNodeTypes()
	{
		_nodeTypesCache = null;
	}

	public IReadOnlyList<string> RequiredComponentKeysForNodeType(Type? nodeType)
	{
		return Registry.RequiredComponentKeysForNodeType(nodeType);
	}

	public (TileMap? Map, Microsoft.Xna.Framework.Vector2 RendererPosition) ResolveEditableMap(Guid nodeGuid)
	{
		Node node = FindLiveNode(nodeGuid);
		if (!(node is TileMap map))
		{
			return (Map: null, RendererPosition: Microsoft.Xna.Framework.Vector2.Zero);
		}
		return (Map: map, RendererPosition: map.Components.Get<TileMapRenderer>()?.Position ?? Microsoft.Xna.Framework.Vector2.Zero);
	}

	public bool EnterTileEditMode(Guid nodeGuid, out string reason)
	{
		reason = string.Empty;
		if (IsPlaying)
		{
			reason = "视口预览模式下不能编辑瓦片（先按 F6 退出预览）";
			TileEditMessage = reason;
			return false;
		}
		TileMap map = ResolveEditableMap(nodeGuid).Map;
		if (map == null)
		{
			reason = "该节点不是已装载的 TileMap 节点（选中一个 TileMap 节点再试）";
			TileEditMessage = reason;
			return false;
		}
		if (!TilemapAssetWriter.CanPaint(map, out reason))
		{
			TileEditMessage = reason;
		}
		else
		{
			TileEditMessage = string.Empty;
		}
		if (_tileEdit != null && _tileEdit.NodeGuid != nodeGuid)
		{
			ExitTileEditMode();
		}
		int preferredLayer = (_activeTileLayer.TryGetValue(nodeGuid, out var rememberedLayer) ? rememberedLayer : 0);
		_tileEdit = new TilemapEditSession(nodeGuid, () => ResolveEditableMap(nodeGuid).Map, _tileJournal, Commands);
		_tileEdit.ActiveLayer = preferredLayer;
		_tileJournal.Invalidate(nodeGuid);
		_tileJournal.SyncToLive(nodeGuid, map);
		SelectedNodeGuid = nodeGuid;
		return true;
	}

	public void ExitTileEditMode()
	{
		_tileEdit?.CancelStroke();
		_tileEdit = null;
		_tilePaint?.Reset();
	}

	public string? SaveTileEditsToAsset()
	{
		if (_tileEdit == null)
		{
			return "未进入瓦片编辑模式";
		}
		Guid guid = _tileEdit.NodeGuid;
		TileMap map = ResolveEditableMap(guid).Map;
		if (map == null)
		{
			return "实况 TileMap 节点不存在";
		}
		string assetName = map.MapAssetName;
		if (!TilemapAssetWriter.CanSaveToAsset(map, assetName, out string reason))
		{
			return reason;
		}
		AssetCatalog.AssetEntry entry = Catalog.Find(assetName);
		if (entry == null)
		{
			return "资源目录里找不到《" + assetName + "》（先刷新目录或另存为）";
		}
		string err = TilemapAssetWriter.SaveToAsset(map, entry.Uri);
		if (err != null)
		{
			return err;
		}
		_tileJournal.Clear(guid);
		NotifyAssetChanged(assetName);
		TileEditMessage = string.Empty;
		return null;
	}

	public string? SaveTileMapAsset(TileMap map)
	{
		if (RejectWriteDuringPlay("保存瓦片地图"))
		{
			return "运行时预览期间不写盘";
		}
		if (map == null)
		{
			return "实况 TileMap 节点不存在";
		}
		string assetName = map.MapAssetName;
		if (!TilemapAssetWriter.CanSaveToAsset(map, assetName, out string reason))
		{
			return reason;
		}
		AssetCatalog.AssetEntry entry = Catalog.Find(assetName);
		if (entry == null)
		{
			return "资源目录里找不到《" + assetName + "》";
		}
		string err = TilemapAssetWriter.SaveToAsset(map, entry.Uri);
		if (err != null)
		{
			return err;
		}
		_tileJournal.Clear(map.Guid);
		NotifyAssetChanged(assetName);
		return null;
	}

	public void DiscardTileEdits()
	{
		if (_tileEdit != null)
		{
			Guid guid = _tileEdit.NodeGuid;
			string assetName = ResolveEditableMap(guid).Map?.MapAssetName;
			_tileJournal.Clear(guid);
			if (!string.IsNullOrEmpty(assetName))
			{
				GetService<IResourceManager>()?.Invalidate(assetName);
				ReloadScene();
			}
			_tileJournal.Invalidate(guid);
		}
	}

	public string? ReloadTileMapAsResident()
	{
		if (_tileEdit == null)
		{
			return "未进入瓦片编辑模式";
		}
		TileMap editMap = ResolveEditableMap(_tileEdit.NodeGuid).Map;
		if (editMap == null)
		{
			return "实况 TileMap 节点不存在";
		}
		return ReloadTileMapAsResident(editMap);
	}

	public string? ReloadTileMapAsResident(TileMap map)
	{
		if (map == null)
		{
			return "实况 TileMap 节点不存在";
		}
		Guid guid = map.Guid;
		string assetName = map.MapAssetName;
		if (string.IsNullOrEmpty(assetName))
		{
			return "尚未绑定地图资产";
		}
		IResourceManager rm = GetService<IResourceManager>();
		if (rm == null)
		{
			return "资源管理器未启用";
		}
		try
		{
			map.Chunking = new TileChunkingOptions
			{
				Enabled = true,
				ChunkSize = map.Chunking.ChunkSize,
				Mode = ChunkingMode.Resident
			};
			rm.Invalidate(assetName);
			byte[] raw = rm.Load<byte[]>(assetName);
			ResourceContext ctx = new ResourceContext
			{
				Uri = assetName + ".setmx",
				BaseDirectory = Path.Combine(RunningDirectory ?? string.Empty, "Content"),
				GraphicsDevice = GraphicsDevice
			};
			TileMapData data = new SetmxMapLoader().Construct(raw, ctx);
			map.SetData(data);
			_tileJournal.Invalidate(guid);
			_tileJournal.SyncToLive(guid, map);
			return null;
		}
		catch (Exception ex)
		{
			return $"重载为常驻失败（{ex.GetType().Name}: {ex.Message}）";
		}
	}

	internal void SyncTileEditJournal()
	{
		if (_tileJournal.DirtyNodeCount == 0)
		{
			return;
		}
		foreach (Guid guid in _tileJournal.DirtyNodes)
		{
			TileMap map = ResolveEditableMap(guid).Map;
			_tileJournal.SyncToLive(guid, map);
		}
	}

	public void RemoveNode(Guid guid)
	{
		if (Document == null)
		{
			return;
		}
		// ★ 被引用的父场景节点：先让用户看到"哪些子场景引用了它"，确认后在删除前自动移除这些引用
		SceneNodeData? deleting = FindDocNode(Document, guid);
		List<DocSnapshotCommand> referenceCommands = new();
		if (deleting != null)
		{
			if (!ConfirmDeleteWithReferences(deleting, out int referenceCount)) return;
			if (referenceCount > 0) referenceCommands = CreateReferenceRemovalCommands(guid);
		}
		var deleteCommand = new DocSnapshotCommand("删除节点", Document, BindActiveSceneApply(), () =>
		{
			bool flag = RemoveNodeFromList(Document.Root.Children, guid);
			if (!flag)
			{
				foreach (SceneNodeData current in Document.Root.Children)
				{
					if (RemoveNodeRecursive(current, guid))
					{
						flag = true;
						break;
					}
				}
			}
			if (flag && SelectedNodeGuid == guid)
			{
				SelectedNodeGuid = null;
			}
		});

		if (referenceCommands.Count > 0)
		{
			// 跨文档一步撤销：先恢复父节点、再按逆序恢复各子场景引用
			var parts = new List<IEditorCommand>(referenceCommands.Count + 1);
			parts.AddRange(referenceCommands);
			parts.Add(deleteCommand);
			Commands.Push(new CompositeCommand("删除节点（含引用清理）", parts));
			Workspace?.MarkActiveDirty();
			RefreshReferenceClonesForScene(ActiveSceneNode, reload: false);
		}
		else
		{
			PushStructuralCommand(deleteCommand);
		}
		ReloadScene();
	}

	public void RenameNode(string name)
	{
		if (string.IsNullOrEmpty(name) || Document == null)
		{
			return;
		}
		Guid? selectedNodeGuid = SelectedNodeGuid;
		Guid g = default;
		int num;
		if (selectedNodeGuid.HasValue)
		{
			g = selectedNodeGuid.GetValueOrDefault();
			num = 1;
		}
		else
		{
			num = 0;
		}
		if (num == 0)
		{
			return;
		}
		SceneNodeData old = FindSelectedDocNode();
		if (old == null)
		{
			return;
		}
		string oldName = old.Name;
		if (oldName == name)
		{
			return;
		}
		Commands.Execute(new ChangePropertyCommand("重命名", oldName, name, (object? v) =>
		{
			SceneNodeData sceneNodeData = FindDocNode(Document, g);
			if (sceneNodeData != null)
			{
				sceneNodeData.Name = (string)v;
				EditorScene editScene = EditScene;
				if (editScene != null)
				{
					editScene.Name = Document.Name;
				}
			}
			ReloadScene();
		}));
		RenameBuffer = name;
	}

	public void SetNodeEnabled(bool enabled)
	{
		if (Document == null)
		{
			return;
		}
		Guid? selectedNodeGuid = SelectedNodeGuid;
		Guid g = default;
		int num;
		if (selectedNodeGuid.HasValue)
		{
			g = selectedNodeGuid.GetValueOrDefault();
			num = 1;
		}
		else
		{
			num = 0;
		}
		if (num == 0)
		{
			return;
		}
		SceneNodeData node = FindSelectedDocNode();
		if (node == null)
		{
			return;
		}
		bool old = node.Enabled;
		if (old == enabled)
		{
			return;
		}
		Commands.Execute(new ChangePropertyCommand("启用节点", old, enabled, (object? v) =>
		{
			SceneNodeData sceneNodeData = FindDocNode(Document, g);
			if (sceneNodeData != null)
			{
				sceneNodeData.Enabled = (bool)v;
			}
			ReloadScene();
		}));
	}

	public void SetNodeTimeScaleMode(TimeScaleMode mode)
	{
		if (Document == null)
		{
			return;
		}
		Guid? selectedNodeGuid = SelectedNodeGuid;
		Guid g = default;
		int num;
		if (selectedNodeGuid.HasValue)
		{
			g = selectedNodeGuid.GetValueOrDefault();
			num = 1;
		}
		else
		{
			num = 0;
		}
		if (num == 0)
		{
			return;
		}
		SceneNodeData node = FindSelectedDocNode();
		if (node == null)
		{
			return;
		}
		TimeScaleMode old = node.TimeScaleMode;
		if (old == mode)
		{
			return;
		}
		FindLiveNode(g).TimeScaleMode = mode;
		Commands.Execute(new ChangePropertyCommand("时间缩放模式", old, mode, (object? v) =>
		{
			SceneNodeData sceneNodeData = FindDocNode(Document, g);
			if (sceneNodeData != null)
			{
				sceneNodeData.TimeScaleMode = (TimeScaleMode)v;
			}
			FindLiveNode(g).TimeScaleMode = (TimeScaleMode)v;
		}));
	}

	public void SetNodeTimeScale(float scale)
	{
		if (Document == null)
		{
			return;
		}
		Guid? selectedNodeGuid = SelectedNodeGuid;
		Guid g = default;
		int num;
		if (selectedNodeGuid.HasValue)
		{
			g = selectedNodeGuid.GetValueOrDefault();
			num = 1;
		}
		else
		{
			num = 0;
		}
		if (num == 0)
		{
			return;
		}
		SceneNodeData node = FindSelectedDocNode();
		if (node == null)
		{
			return;
		}
		float old = node.TimeScale;
		if (Math.Abs(old - scale) < 0.0001f)
		{
			return;
		}
		FindLiveNode(g).TimeScale = scale;
		Commands.Execute(new ChangePropertyCommand("时间缩放", old, scale, (object? v) =>
		{
			SceneNodeData sceneNodeData = FindDocNode(Document, g);
			if (sceneNodeData != null)
			{
				sceneNodeData.TimeScale = (float)v;
			}
			FindLiveNode(g).TimeScale = (float)v;
		}));
	}

	public static bool IsUniqueComponent(Type? type)
	{
		return type != null && Attribute.IsDefined(type, typeof(UniqueComponentAttribute));
	}

	public static bool IsRequiredComponent(Type? type)
	{
		return type != null && Attribute.IsDefined(type, typeof(RequiredComponentAttribute));
	}

	public bool AddComponent(Guid nodeGuid, string typeKey)
	{
		if (Document == null)
		{
			return false;
		}
		SceneNodeData node = FindDocNode(Document, nodeGuid);
		if (node == null)
		{
			return false;
		}
		Type compType = Registry.Resolve(typeKey);
		Type? nodeType = SceneBuilder.ResolveNodeType(node.NodeType) ?? typeof(Node);
		if (!SceneComponentRegistry.IsAllowedForNodeType(compType ?? typeof(object), nodeType))
		{
			DebugLog.Warn($"[编辑器] 组件 {typeKey} 只允许挂到功能节点 {node.NodeType ?? nameof(Node)} 的专属类型上");
			return false;
		}
		if (IsUniqueComponent(compType) && node.Components.Any((SceneComponentData c) => c.Type == typeKey))
		{
			return false;
		}
		if (node.Components.Any((SceneComponentData c) => c.Type == typeKey))
		{
			return false;
		}
		PushStructuralCommand(new DocSnapshotCommand("添加组件", Document, BindActiveSceneApply(), () =>
		{
			FindDocNode(Document, nodeGuid)?.Components.Add(new SceneComponentData
			{
				Type = typeKey
			});
		}));
		ReloadScene();

		// TrackPlayer 添加时自动检测"对应的 .anim 剪辑"：优先 Animator 已声明的剪辑，
		// 否则按节点名匹配同名资产（唯一命中才自动绑定）。绑定后剪辑轨道在轨道编辑器里只读展示。
		if (string.Equals(typeKey, typeof(TrackPlayer).FullName, StringComparison.Ordinal))
			TryAutoBindTrackPlayerClip(nodeGuid, typeKey);

		return true;
	}

	/// <summary>
	/// 给刚添加的 TrackPlayer 自动检测并绑定 .anim 剪辑（只做一次；ClipName 已有值则跳过）。
	/// 规则：① 同节点 Animator.ClipName 优先；② 否则资产名/文件名与节点名相同且唯一命中。
	/// 多个同名候选时保持未绑定并记录警告（让用户在检查器手选，避免猜错）。
	/// </summary>
	private void TryAutoBindTrackPlayerClip(Guid nodeGuid, string typeKey)
	{
		if (Document == null) return;
		SceneNodeData? node = FindDocNode(Document, nodeGuid);
		if (node == null) return;

		object? current = GetProperty(nodeGuid, typeKey, "ClipName");
		if (current is string s && !string.IsNullOrWhiteSpace(s)) return;

		string? candidate = null;
		var animatorComp = node.Components.FirstOrDefault(c => c.Type == typeof(Animator).FullName);
		if (animatorComp != null
			&& animatorComp.Properties.TryGetValue("ClipName", out var clipEl))
		{
			candidate = SceneAssetSerializer.ValueToClr(clipEl, typeof(string)) as string;
		}

		if (string.IsNullOrWhiteSpace(candidate))
		{
			var matches = Catalog.Animations.Where(a =>
				string.Equals(a.Name, node.Name, StringComparison.OrdinalIgnoreCase)
				|| string.Equals(Path.GetFileName(a.Name), node.Name, StringComparison.OrdinalIgnoreCase)
				|| string.Equals(Path.GetFileNameWithoutExtension(a.DisplayName), node.Name,
					StringComparison.OrdinalIgnoreCase)).ToList();
			if (matches.Count == 1)
			{
				candidate = matches[0].Name;
			}
			else if (matches.Count > 1)
			{
				DebugLog.Warn($"[TrackPlayer] 节点《{node.Name}》检测到 {matches.Count} 个同名 .anim，" +
					"未自动绑定；请在检查器「外部剪辑」里手动选择。");
			}
		}

		if (string.IsNullOrWhiteSpace(candidate)) return;
		SetProperty(nodeGuid, typeKey, "ClipName", candidate);
		DebugLog.Info($"[TrackPlayer] 已自动绑定剪辑《{candidate}》（剪辑专属轨道只读，编辑请打开 .anim）。");
	}

	public bool RemoveComponent(Guid nodeGuid, string typeKey)
	{
		if (Document == null)
		{
			return false;
		}
		SceneNodeData node = FindDocNode(Document, nodeGuid);
		if (node == null)
		{
			return false;
		}
		Type compType = Registry.Resolve(typeKey);
		if (IsRequiredComponent(compType))
		{
			return false;
		}
		bool removed = false;
		PushStructuralCommand(new DocSnapshotCommand("删除组件", Document, BindActiveSceneApply(), () =>
		{
			SceneNodeData sceneNodeData = FindDocNode(Document, nodeGuid);
			if (sceneNodeData != null)
			{
				SceneComponentData sceneComponentData = sceneNodeData.Components.FirstOrDefault((SceneComponentData c) => c.Type == typeKey);
				if (sceneComponentData != null)
				{
					sceneNodeData.Components.Remove(sceneComponentData);
					removed = true;
				}
			}
		}));
		if (removed)
		{
			ReloadScene();
		}
		if (removed && _editComponentKey == typeKey)
		{
			EditComponentKey = SceneComponentRegistry.DefaultKey(typeof(Transform));
		}
		return removed;
	}

	public object? GetProperty(Guid nodeGuid, string typeKey, string propName)
	{
		if (IsPlaying)
		{
			object livePlay = FindLivePropertyHost(nodeGuid, typeKey);
			Type playType = ResolvePropertyHostType(nodeGuid, typeKey);
			ScenePropertyInfo playInfo = ((playType != null) ? ScenePropertyReflection.GetProperties(playType).FirstOrDefault((ScenePropertyInfo p) => p.Name == propName) : null);
			if (livePlay != null && playInfo != null && playInfo.CanReadEffective)
			{
				return ScenePropertyReflection.GetValue(livePlay, playInfo);
			}
		}
		SceneComponentData comp = FindComponentData(nodeGuid, typeKey);
		Type type = ResolvePropertyHostType(nodeGuid, typeKey);
		ScenePropertyInfo info = ((type != null) ? ScenePropertyReflection.GetProperties(type).FirstOrDefault((ScenePropertyInfo p) => p.Name == propName) : null);
		if (comp != null && info != null && comp.Properties.TryGetValue(propName, out var el))
		{
			return SceneAssetSerializer.ValueToClr(el, info.PropertyType);
		}
		if (info == null || !info.CanReadEffective)
		{
			return null;
		}
		object liveComp = FindLivePropertyHost(nodeGuid, typeKey);
		object value = ((liveComp != null) ? ScenePropertyReflection.GetValue(liveComp, info) : null);
		if (value != null && info.CanWriteEffective && comp != null && !comp.Properties.ContainsKey(propName))
		{
			JsonElement? el2 = SceneAssetSerializer.ValueToJson(value, info.PropertyType);
			if (el2.HasValue)
			{
				comp.Properties[propName] = el2;
			}
		}
		return value;
	}

	public void SetProperty(Guid nodeGuid, string typeKey, string propName, object? value)
	{
		// ★ 运行期调参<b>不入撤销栈</b>：否则停止后按 Ctrl+Z 会把"已不存在的运行时改动"
		//   回放到设计文档上（ApplyPropertySilent 在非播放态会写文档）。
		if (IsPlaying)
		{
			ApplyPropertySilent(nodeGuid, typeKey, propName, value);
			return;
		}
		object old = GetProperty(nodeGuid, typeKey, propName);
		if (!object.Equals(old, value))
		{
			Commands.Execute(new ChangePropertyCommand(typeKey + "." + propName, old, value, (object? v) =>
			{
				ApplyPropertySilent(nodeGuid, typeKey, propName, v);
			}));
		}
	}

	public void SetProperties(Guid nodeGuid, string typeKey, params (string Name, object? Value)[] values)
	{
		if (IsPlaying)
		{
			foreach ((string Name, object? Value) item in values)
			{
				ApplyPropertySilent(nodeGuid, typeKey, item.Name, item.Value);
			}
			return;
		}
		List<(string, object, object)> items = new List<(string, object, object)>();
		for (int i = 0; i < values.Length; i++)
		{
			(string Name, object? Value) tuple = values[i];
			string name = tuple.Name;
			object value = tuple.Value;
			object old = GetProperty(nodeGuid, typeKey, name);
			if (!object.Equals(old, value))
			{
				items.Add((name, old, value));
			}
		}
		if (items.Count == 0)
		{
			return;
		}
		_colliderSyncBatchDepth++;
		try
		{
			Commands.Execute(new BatchPropertyCommand(typeKey + "（多属性）", items.ToArray(), (string nm, object? v) =>
			{
				ApplyPropertySilent(nodeGuid, typeKey, nm, v);
			}));
		}
		finally
		{
			EndColliderBatch(nodeGuid, typeKey + "（批量）");
		}
	}

	public void SetPropertiesAndLayerMasks(Guid nodeGuid, string typeKey, (string Name, object? Value)[] values, IReadOnlyList<LayerMaskEdit>? maskEdits)
	{
		if (IsPlaying)
		{
			if (values != null)
			{
				foreach ((string Name, object? Value) item in values)
				{
					ApplyPropertySilent(nodeGuid, typeKey, item.Name, item.Value);
				}
			}
			// 图层掩码属于文档结构，运行期直接丢弃（不改底稿）。
			return;
		}
		List<(string, object, object)> items = new List<(string, object, object)>();
		if (values != null)
		{
			for (int i = 0; i < values.Length; i++)
			{
				(string Name, object? Value) tuple = values[i];
				string name = tuple.Name;
				object value = tuple.Value;
				object old = GetProperty(nodeGuid, typeKey, name);
				if (!object.Equals(old, value))
				{
					items.Add((name, old, value));
				}
			}
		}
		List<LayerMaskEdit> masks = new List<LayerMaskEdit>();
		if (FindLiveNode(nodeGuid) is TileMap map && maskEdits != null)
		{
			foreach (LayerMaskEdit e in maskEdits)
			{
				TileLayer layer = map.GetLayer(e.LayerIndex);
				if (layer != null)
				{
					string liveName = (string.IsNullOrWhiteSpace(layer.Data?.Name) ? $"第 {e.LayerIndex} 层" : layer.Data.Name);
					if (string.Equals(liveName, e.LayerName, StringComparison.Ordinal) && layer.Mask != e.NewMask)
					{
						masks.Add(new LayerMaskEdit(e.LayerIndex, e.LayerName, layer.Mask, e.NewMask));
					}
				}
			}
		}
		if (items.Count == 0 && masks.Count == 0)
		{
			return;
		}
		BatchPropertyCommand propCmd = ((items.Count > 0) ? new BatchPropertyCommand(typeKey + "（多属性）", items.ToArray(), (string nm, object? v) =>
		{
			ApplyPropertySilent(nodeGuid, typeKey, nm, v);
		}) : null);
		LayerMaskBatchCommand maskCmd = ((masks.Count > 0) ? new LayerMaskBatchCommand("图层碰撞掩码", masks.ToArray(), (int idx, string ln, TileLayerMask m) =>
		{
			ApplyLayerMaskLive(nodeGuid, idx, ln, m);
		}) : null);
		try
		{
			Commands.Execute(new CompositeCommand("生成碰撞体（瓦片地图）", new IEditorCommand[2] { propCmd, maskCmd }, () =>
			{
				_colliderSyncBatchDepth++;
			}, () =>
			{
				EndColliderBatch(nodeGuid, "生成碰撞体（瓦片地图）");
			}));
		}
		finally
		{
			if (_colliderSyncBatchDepth > 0)
			{
				_colliderSyncBatchDepth = 0;
				EndColliderBatch(nodeGuid, "生成碰撞体（瓦片地图）");
			}
		}
	}

	private void ApplyLayerMaskLive(Guid nodeGuid, int layerIndex, string layerName, TileLayerMask mask)
	{
		TileLayer layer = ((FindLiveNode(nodeGuid) is TileMap map) ? map.GetLayer(layerIndex) : null);
		string liveName;
		if (layer == null)
		{
			liveName = string.Empty;
		}
		else
		{
			liveName = (string.IsNullOrWhiteSpace(layer.Data?.Name) ? $"第 {layerIndex} 层" : layer.Data.Name);
		}
		if (layer == null || !string.Equals(liveName, layerName, StringComparison.Ordinal))
		{
			DebugLog.Warn($"[瓦片碰撞体] 掩码写回跳过：第 {layerIndex} 层不是《{layerName}》");
			return;
		}
		layer.SetMask(mask);
		layer.Data.Mask = mask;
		_layerMaskDirty = true;
		if (_colliderSyncBatchDepth > 0)
		{
			_tileColliderRebuildPending = true;
			return;
		}
		TileMapCollision2D c = FindLiveNode(nodeGuid)?.Components.OfType<TileMapCollision2D>().FirstOrDefault();
		if (c != null)
		{
			RebuildTileColliderLive(c, $"图层掩码#{layerIndex}");
		}
	}

	private void EndColliderBatch(Guid nodeGuid, string reason)
	{
		if (_colliderSyncBatchDepth > 0)
		{
			_colliderSyncBatchDepth--;
		}
		if (_colliderSyncBatchDepth > 0 || (!_colliderSyncPending && !_tileColliderRebuildPending && !_layerMaskDirty))
		{
			return;
		}
		Node liveNode = FindLiveNode(nodeGuid);
		if (_colliderSyncPending)
		{
			_colliderSyncPending = false;
			RigidBody2D liveBody = liveNode?.Components.OfType<RigidBody2D>().FirstOrDefault();
			if (liveBody != null)
			{
				SyncColliderLive(liveBody, reason);
			}
		}
		if (_tileColliderRebuildPending)
		{
			_tileColliderRebuildPending = false;
			TileMapCollision2D liveTileCollider = liveNode?.Components.OfType<TileMapCollision2D>().FirstOrDefault();
			if (liveTileCollider != null)
			{
				RebuildTileColliderLive(liveTileCollider, reason);
			}
		}
		if (_layerMaskDirty)
		{
			_layerMaskDirty = false;
			PersistLayerMasks(liveNode as TileMap);
		}
	}

	private void PersistLayerMasks(TileMap? map)
	{
		if (map != null)
		{
			string err = SaveTileMapAsset(map);
			if (err == null)
			{
				DebugLog.Info("[瓦片碰撞体] 图层掩码已写回 .setmx");
			}
			else
			{
				DebugLog.Warn("[瓦片碰撞体] 图层掩码未写回资产：" + err + "（内存已生效；检查器下次改层属性会自动重试）");
			}
		}
	}

	public IComponent? FindLiveComponent(Guid nodeGuid, string typeKey)
	{
		if (!IsPlaying)
		{
			return null;
		}
		return FindLiveNode(nodeGuid)?.Components.FirstOrDefault((IComponent c) => Registry.ResolveKey(c.GetType()) == typeKey);
	}

	public bool InvokeSceneMethod(Node? liveNode, string typeKey, SceneMethodInfo info, out string? error)
	{
		error = null;
		if (liveNode == null)
		{
			error = "实况节点不存在（场景未装载）";
			return false;
		}
		object instance = ((liveNode != null && NodePropertyKeyFor(FindSelectedDocNodeForKey(liveNode.Guid)) == typeKey) ? ((object)liveNode) : ((object)liveNode.Components.FirstOrDefault((IComponent c) => Registry.ResolveKey(c.GetType()) == typeKey)));
		if (instance == null)
		{
			error = "实况节点上未找到组件 " + typeKey;
			return false;
		}
		if (!PrepareAudioPreview(instance, info, out string audioError))
		{
			error = audioError;
			DebugLog.Warn($"[场景方法] {typeKey}.{info.Name}：{audioError}");
			return false;
		}
		bool ok = SceneMethodReflection.TryInvoke(info, instance, out error);
		if (!ok)
		{
			DebugLog.Warn($"[场景方法] {typeKey}.{info.Name}：{error}");
		}
		return ok;
	}

	private bool PrepareAudioPreview(object instance, SceneMethodInfo info, out string? error)
	{
		error = null;
		AudioSource source = instance as AudioSource;
		if (source == null)
		{
			return true;
		}
		if (!string.Equals(info.Name, "Play", StringComparison.Ordinal))
		{
			return true;
		}
		AudioSystem system = StoneEngine.Audio.Audio.System;
		if (system == null)
		{
			error = "音频系统未初始化：请先 F6 视口预览或 F5 运行一次再试听";
			return false;
		}
		if (string.IsNullOrWhiteSpace(source.ClipName))
		{
			error = "AudioSource.ClipName 为空";
			return false;
		}
		if (system.GetClip(source.ClipName) == null)
		{
			AssetCatalog.AssetEntry entry = Catalog.AudioClips.FirstOrDefault((AssetCatalog.AssetEntry a) => string.Equals(a.Name, source.ClipName, StringComparison.Ordinal)) ?? Catalog.AudioClips.FirstOrDefault((AssetCatalog.AssetEntry a) => string.Equals(a.DisplayName, source.ClipName, StringComparison.Ordinal)) ?? Catalog.AudioClips.FirstOrDefault((AssetCatalog.AssetEntry a) => string.Equals(Path.GetFileNameWithoutExtension(a.RelativePath), source.ClipName, StringComparison.Ordinal)) ?? Catalog.AudioClips.FirstOrDefault((AssetCatalog.AssetEntry a) => a.Name.EndsWith("/" + source.ClipName, StringComparison.Ordinal));
			if (entry == null)
			{
				error = "剪辑《" + source.ClipName + "》不在工程 Content 中";
				return false;
			}
			try
			{
				system.RegisterClip(source.ClipName, entry.Uri);
				DebugLog.Info($"[音频试听] 已从 Content 注册剪辑《{source.ClipName}》（{entry.Uri}）");
			}
			catch (Exception ex)
			{
				error = $"剪辑加载失败《{source.ClipName}》：{ex.GetType().Name}: {ex.Message}";
				return false;
			}
		}
		if (source.Spatialized3D)
		{
			Transform transform = source.MountNode?.Transform;
			if (transform != null)
			{
				Microsoft.Xna.Framework.Vector2 pos = new Microsoft.Xna.Framework.Vector2(transform.WorldPosition.X, transform.WorldPosition.Y);
				system.SetListener(pos.X, pos.Y, 1f, 0f);
				DebugLog.Info($"[音频试听] 3D 声源《{source.ClipName}》监听器已移到声源位置 ({pos.X:0.#},{pos.Y:0.#})");
			}
		}
		return true;
	}

	public void ApplyPropertySilent(Guid nodeGuid, string typeKey, string propName, object? value)
	{
		bool playing = IsPlaying;
		SceneComponentData comp = FindComponentData(nodeGuid, typeKey);
		Type type = ResolvePropertyHostType(nodeGuid, typeKey);
		ScenePropertyInfo info = ((type != null) ? ScenePropertyReflection.GetProperties(type).FirstOrDefault((ScenePropertyInfo p) => p.Name == propName) : null);
		// ★ P3：模板实例内的属性写入 → 同时落一条"实例覆盖"（持久真相在覆盖表，不在文档属性）。
		//   文档属性仍照写（检查器/渲染读的是内存文档，不写会显示旧值）；落盘时模板派生节点会被剥掉。
		if (!playing && info != null)
		{
			TryWriteTemplateOverride(nodeGuid, typeKey, propName, value, info, nodeHost: comp == null);
		}
		// ★ 运行期一律不写文档：文档是"设计底稿"，运行时调参只改 live 节点。
		//   旧实现无条件写 comp.Properties + MarkDirty ⇒ 停止运行后 ReloadScene 从文档重建，
		//   运行时改的缩放/位置就"复活"了（用户实测：视口里改缩放，取消运行后值被写回）。
		if (!playing && comp != null && info != null)
		{
			JsonElement? el = SceneAssetSerializer.ValueToJson(value, info.PropertyType);
			if (el.HasValue)
			{
				comp.Properties[propName] = el;
			}
			else
			{
				comp.Properties.Remove(propName);
			}
		}
		if (IsPlaying && info != null)
		{
			object liveTarget = FindLivePropertyHost(nodeGuid, typeKey);
			if (liveTarget != null)
			{
				ScenePropertyReflection.SetValue(liveTarget, info, value);
			}
		}
		if (!playing)
		{
			Workspace?.MarkDirty(ActiveSceneNode);
			// 属性级改动不经过文档快照：这里也要让引用克隆跟上（否则父场景改值、子场景还是旧值）
			RefreshReferenceClonesForScene(ActiveSceneNode, reload: true);
		}
		Node live = FindLiveNode(nodeGuid);
		if (live == null)
		{
			return;
		}
		object liveComp = FindLivePropertyHost(nodeGuid, typeKey);
		if (liveComp != null && info != null && !ScenePropertyReflection.SetValue(liveComp, info, value))
		{
			DebugLog.Warn($"[属性] 写入实况组件失败：{typeKey}.{propName}（值 {value}）—— 请检查 setter/自定义 SetterMethod");
		}
		if (!playing)
		{
			// 派生属性同步方向是 live → 文档：运行期必须跳过，
			// 否则会把"运行时调出来的值"当设计值写进底稿（同样是污染路径）。
			SyncDerivedProperties(comp, liveComp, type, info);
		}
		if (liveComp is Sprite sprite)
		{
			switch (propName)
			{
			case "TextureName":
				TrySetSpriteTexture(sprite, sprite.TextureName);
				break;
			case "MaterialMainTextureName":
				ApplyMaterialSlot(sprite, Sprite.MaterialTextureSlot.Main, sprite.MaterialMainTextureName);
				break;
			case "MaterialNormalMapName":
				ApplyMaterialSlot(sprite, Sprite.MaterialTextureSlot.Normal, sprite.MaterialNormalMapName);
				break;
			case "MaterialEmissiveMapName":
				ApplyMaterialSlot(sprite, Sprite.MaterialTextureSlot.Emissive, sprite.MaterialEmissiveMapName);
				break;
			case "MaterialShaderName":
			{
				Shader boundShader = null;
				string shaderName = sprite.MaterialShaderName ?? string.Empty;
				if (!string.IsNullOrEmpty(shaderName))
				{
					boundShader = ShaderLibrary.Get(GraphicsDevice, shaderName);
				}
				sprite.SetMaterialShader(boundShader);
				break;
			}
			}
		}
		if (live is TileMap liveTileMap && propName == "MapAssetName")
		{
			SceneTileMapBinder.BindOne(this, liveTileMap);
		}
		if (live is CanvasNode liveCanvasNode && propName == "ShapeAssetName")
		{
			// 改「矢量内容」→ 立刻按新资产重装（force：允许同名重读，便于保存后刷新）
			SceneCanvasBinder.BindOne(this, liveCanvasNode, null, force: true);
		}
		if (liveComp is Text liveText)
		{
			if (propName == "FontName" || propName == "FontSize")
			{
				SceneFontBinder.BindOne(this, liveText, null, force: true);
			}
			string text = propName;
			string text2 = text;
			if (!(text2 == "MaterialMainTextureName"))
			{
				if (text2 == "MaterialShaderName")
				{
					Shader textBoundShader = null;
					string textShaderName = liveText.MaterialShaderName ?? string.Empty;
					if (!string.IsNullOrEmpty(textShaderName))
					{
						textBoundShader = ShaderLibrary.Get(GraphicsDevice, textShaderName);
					}
					liveText.SetMaterialShader(textBoundShader);
				}
			}
			else
			{
				ApplyTextMaterialSlot(liveText, Text.MaterialTextureSlot.Main, liveText.MaterialMainTextureName);
			}
		}
		if (liveComp is Animator liveAnimator && propName == "ClipName")
		{
			string clipRef = liveAnimator.ClipName;
			if (string.IsNullOrEmpty(clipRef))
			{
				liveAnimator.ClearClip();
			}
			else
			{
				try
				{
					IResourceManager rm = GetService<IResourceManager>();
					byte[] bytes = rm?.Load<byte[]>(clipRef) ?? throw new InvalidOperationException("资源管理器未启用或剪辑未注册");
					AnimationClip clip = AnimatorClipAssets.LoadClipAsset(clipRef, bytes, rm, null);
					liveAnimator.LoadClip(clip, clipRef);
				}
				catch (Exception ex)
				{
					DebugLog.Warn("[Editor] 动画剪辑《" + clipRef + "》重载失败：" + ex.Message);
				}
			}
		}
		if (liveComp is RigidBody2D liveBody2D)
		{
			switch (propName)
			{
			case "ColliderShape":
			case "BoxSize":
			case "BoxOffset":
			case "CircleRadius":
			case "CircleOffset":
			case "PolygonVertices":
			case "PolygonOffset":
			case "LoopVertices":
			case "LoopOffset":
				if (_colliderSyncBatchDepth > 0)
				{
					_colliderSyncPending = true;
				}
				else
				{
					SyncColliderLive(liveBody2D, propName);
				}
				break;
			}
		}
		if (!(liveComp is TileMapCollision2D liveTileCollider))
		{
			return;
		}
		switch (propName)
		{
		case "BodyMode":
		case "MergeCollinearPoints":
		case "CollisionCategories":
		case "CollidesWith":
		case "Friction":
		case "Restitution":
		case "FallbackToRenderLayers":
			if (_colliderSyncBatchDepth > 0)
			{
				_tileColliderRebuildPending = true;
			}
			else
			{
				RebuildTileColliderLive(liveTileCollider, propName);
			}
			break;
		}
	}

	private static void SyncColliderLive(RigidBody2D liveBody2D, string reason)
	{
		try
		{
			liveBody2D.SyncColliderFromMirror();
		}
		catch (Exception ex)
		{
			DebugLog.Warn($"[Editor] 碰撞体同步失败（{reason}）：{ex.GetType().Name}: {ex.Message}");
		}
	}

	private static void RebuildTileColliderLive(TileMapCollision2D liveTileCollider, string reason)
	{
		try
		{
			liveTileCollider.Rebuild();
		}
		catch (Exception ex)
		{
			DebugLog.Warn($"[Editor] 瓦片碰撞产物重建失败（{reason}）：{ex.GetType().Name}: {ex.Message}");
		}
	}

	private void ApplyTextMaterialSlot(Text text, Text.MaterialTextureSlot slot, string? assetName)
	{
		if (string.IsNullOrEmpty(assetName) && text.Material == null)
		{
			return;
		}
		try
		{
			text.SetMaterialTexture(slot, string.IsNullOrEmpty(assetName) ? null : GetService<IResourceManager>()?.Load<Texture2D>(assetName));
		}
		catch
		{
		}
	}

	private void TrySetSpriteTexture(Sprite sprite, string? assetName)
	{
		try
		{
			sprite.Texture = (string.IsNullOrEmpty(assetName) ? null : GetService<IResourceManager>()?.Load<Texture2D>(assetName));
		}
		catch
		{
		}
	}

	private void ApplyMaterialSlot(Sprite sprite, Sprite.MaterialTextureSlot slot, string? assetName)
	{
		if (string.IsNullOrEmpty(assetName) && sprite.Material == null)
		{
			return;
		}
		try
		{
			sprite.SetMaterialTexture(slot, string.IsNullOrEmpty(assetName) ? null : GetService<IResourceManager>()?.Load<Texture2D>(assetName));
		}
		catch
		{
		}
	}

	private void SyncDerivedProperties(SceneComponentData? comp, object? liveComp, Type? type, ScenePropertyInfo? info)
	{
		string[] names = info?.SyncProperties;
		if (comp == null || liveComp == null || type == null || names == null || names.Length == 0)
		{
			return;
		}
		string[] array = names;
		foreach (string name in array)
		{
			ScenePropertyInfo dep = ScenePropertyReflection.GetProperties(type).FirstOrDefault((ScenePropertyInfo p) => p.Name == name);
			if (!(dep == null) && dep.CanReadEffective)
			{
				object value;
				try
				{
					value = ScenePropertyReflection.GetValue(liveComp, dep);
				}
				catch
				{
					continue;
				}
				JsonElement? el = SceneAssetSerializer.ValueToJson(value, dep.PropertyType);
				if (el.HasValue)
				{
					comp.Properties[name] = el;
				}
				else
				{
					comp.Properties.Remove(name);
				}
			}
		}
	}

	public void NewProject()
	{
		if (!ConfirmDiscardUnsavedChanges("新建工程"))
		{
			return;
		}
		// 旧工程的标签不能带进新工程（先关再换 Project，避免旧路径被写进新工程的会话记录）
		CloseAllTabs(discard: true);
		using FolderBrowserDialog dlg = new FolderBrowserDialog
		{
			Description = "选择工程根目录（将创建 Data/Scenes、Data/Content、CSharpProject-NET8.0）"
		};
		if (dlg.ShowDialog() == DialogResult.OK)
		{
			string root = dlg.SelectedPath;
			string name = Path.GetFileName(root.TrimEnd('\\', '/')) ?? "NewProject";
			Project = EditorProject.Create(root, name);
			NormalizeProjectEngineSettings();
			Project.Save();
			SyncSaveRootToProject();
			Flags.ShowWelcome = Project.ShowWelcomeOnOpen;
			ApplyLoadedProjectRuntimeConfig();
			ConfigureProjectScriptDirectory();
			EnsureScriptProjectFile();
			ApplyProjectEditorState();
			if (!EnsureProjectDefaultScene())
			{
				NewEmptyScene();
			}
			SyncLayoutFileToProject();
		}
	}

	public void OpenProject()
	{
		if (!ConfirmDiscardUnsavedChanges("打开工程"))
		{
			return;
		}
		// 旧工程的标签不能带进新工程（先关再换 Project）
		CloseAllTabs(discard: true);
		using OpenFileDialog dlg = new OpenFileDialog
		{
			Title = "打开工程",
			Filter = "StoneEngine 工程 (*.smgproj)|*.smgproj|所有文件 (*.*)|*.*"
		};
		if (dlg.ShowDialog() != DialogResult.OK)
		{
			return;
		}
		try
		{
			Project = EditorProject.Load(dlg.FileName);
			Project.MigrateLegacyLayout();
			Project.Save();
			NormalizeProjectEngineSettings();
			SyncSaveRootToProject();
			SyncLayoutFileToProject();
			Flags.ShowWelcome = Project.ShowWelcomeOnOpen;
			ApplyLoadedProjectRuntimeConfig();
			ConfigureProjectScriptDirectory();
			EnsureScriptProjectFile();
			ApplyProjectEditorState();
			if (!EnsureProjectDefaultScene())
			{
				NewEmptyScene();
			}
		}
		catch (Exception ex)
		{
			System.Windows.Forms.MessageBox.Show("打开工程失败：" + ex.Message, "StoneEngine Editor", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
	}

	private bool EnsureProjectDefaultScene()
	{
		EditorProject project = Project;
		if (project == null)
		{
			return false;
		}
		if (project.Scenes.Count == 0)
		{
			string path = Path.Combine(project.ScenesDir, "MainScene.scene.json");
			try
			{
				if (!File.Exists(path))
				{
					SceneDocument doc = new SceneDocument
					{
						Name = "MainScene"
					};
					EnsureMainCameraNode(doc);
					SceneAssetSerializer.SaveToFile(doc, path);
					DebugLog.Info("[工程] 已创建默认场景：" + path);
				}
				string rel = Path.GetFileName(path);
				if (!project.Scenes.Contains(rel))
				{
					project.Scenes.Add(rel);
				}
				project.EntryScene = rel;
				project.Save();
			}
			catch (Exception exception)
			{
				DebugLog.Error("[工程] 创建默认场景失败", exception);
				return false;
			}
		}
		else if (string.IsNullOrWhiteSpace(project.EntryScene))
		{
			project.EntryScene = project.Scenes[0];
			project.Save();
		}
		string openRelative = ((!string.IsNullOrWhiteSpace(project.EntryScene)) ? project.EntryScene : project.Scenes[0]);
		string openPath = Path.GetFullPath(Path.Combine(project.ScenesDir, openRelative.Replace('/', Path.DirectorySeparatorChar)));
		// ★ 换工程 = 换整套标签：旧标签的文档属于旧工程，留着会被"跨工程写盘"。
		CloseAllTabs(discard: true);
		// ★ 入口场景常驻标签：文件缺失也建标签（红色 Missing 态），而不是回退 NewEmptyScene ——
		//   否则用户改了 EntryScene 指向未创建的文件，编辑器会悄悄开一个无关的 Untitled 场景。
		SceneTab entryTab = OpenEntryTab(openPath, focus: true);
		if (entryTab.LoadState != TabLoadState.Ok)
		{
			DebugLog.Warn("[工程] 入口场景未装载：" + (entryTab.LoadError ?? openPath));
		}
		RestoreSessionTabs(entryTab);
		return true;
	}

	public bool NewScene()
	{
		// 统一到工程级实现：只入库 + 后台标签打开（不抢当前视图），场景树随后刷新。
		return NewProjectScene();
	}

	private static string NextSceneFileName(EditorProject project)
	{
		for (int i = 1; i < 1000; i++)
		{
			string name = ((i == 1) ? "Scene" : ("Scene" + i));
			string candidate = Path.Combine(project.ScenesDir, name + ".scene.json");
			if (!File.Exists(candidate))
			{
				return name + ".scene.json";
			}
		}
		return "Scene.scene.json";
	}

	public bool ConfirmExit()
	{
		return ConfirmDiscardUnsavedChanges("退出");
	}

	private bool ConfirmDiscardUnsavedChanges(string action)
	{
		// ★ 标签化后"未保存"是跨标签的：只看活动工作区会在关工程时静默丢掉其它标签的改动。
		// ★ 按工作区聚合：父组合与子场景共享视图是同一份数据，不能重复计数/重复询问
		List<IGrouping<SceneWorkspace?, SceneTab>> dirtyGroups = _tabs
			.Where(t => t.IsDirty)
			.GroupBy(t => t.Workspace)
			.ToList();
		if (dirtyGroups.Count == 0)
		{
			return true;
		}
		if (UnsavedConfirmOverride != null)
		{
			return UnsavedConfirmOverride(action);
		}
		int dirtyScenes = dirtyGroups.Sum(g => g.Key?.DirtyCount ?? 0);
		string list = string.Join("\n", dirtyGroups.Take(8).Select(g =>
		{
			SceneTab first = g.First();
			return $"  · {(first.IsPinned ? "[入口] " : "")}{first.Title}（{g.Key?.DirtyCount ?? 0} 个场景）";
		}));
		if (dirtyGroups.Count > 8)
		{
			list += $"\n  · …另有 {dirtyGroups.Count - 8} 组";
		}
		switch (System.Windows.Forms.MessageBox.Show(
			$"以下 {dirtyGroups.Count} 组标签、共 {dirtyScenes} 个场景有未保存改动：\n\n{list}\n\n是否先保存再{action}？",
			"未保存的改动", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Exclamation))
		{
		case DialogResult.Cancel:
			return false;
		case DialogResult.No:
			return true;
		default:
		{
			int saved = SaveAllScenes();
			List<SceneGraphNode> stillDirty = EnumerateDirtyTabNodes().Select(p => p.Node).ToList();
			DebugLog.Info($"[工程] {action}前保存了 {saved} 个场景，仍脏 {stillDirty.Count} 个");
			if (stillDirty.Count == 0)
			{
				return true;
			}
			System.Windows.Forms.MessageBox.Show("以下场景尚无磁盘路径，无法自动保存：\n\n" + string.Join("\n", stillDirty.Take(8)
				.Select(n => "  · " + n.PathLabel)) + "\n\n请先对它们执行「另存为」，或重新选择「不保存」。", "无法自动保存", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			return false;
		}
		}
	}

	public void SyncSaveRootToProject()
	{
		ISaveSystem system = SaveSystem;
		if (system != null)
		{
			string root = ((Project != null) ? Project.SavesDir : Path.Combine(AppContext.BaseDirectory, "Saves"));
			if (!string.Equals(system.SaveRoot, root, StringComparison.OrdinalIgnoreCase))
			{
				system.SaveRoot = root;
				DebugLog.Info("[存档] 存档根目录 → " + root);
			}
		}
	}

	public static string SlotLabel(int slotIndex)
	{
		return (slotIndex < 0) ? "快速存档" : ("槽位 " + slotIndex);
	}

	private SaveMetadata BuildSaveMetadata()
	{
		SaveMetadata metadata = new SaveMetadata
		{
			SceneName = (Document?.Name ?? string.Empty),
			GameVersion = "editor"
		};
		metadata.Custom["source"] = "editor-save-panel";
		return metadata;
	}

	public void HookSaveSystemEvents()
	{
		ISaveSystem system = SaveSystem;
		if (system != null && !_saveEventsHooked)
		{
			_saveEventsHooked = true;
			system.SaveCompleted += (object? _, SaveCompletedEventArgs e) =>
			{
				DebugLog.Info($"[存档] {SlotLabel(e.SlotIndex)} 保存完成 · 场景《{e.Metadata?.SceneName}》");
			};
			system.SaveFailed += (object? _, SaveFailedEventArgs e) =>
			{
				DebugLog.Error("[存档] " + SlotLabel(e.SlotIndex) + " 保存失败：" + e.Exception?.Message, e.Exception);
			};
		}
	}

	public bool StartSaveToSlot(int slotIndex)
	{
		ISaveSystem system = SaveSystem;
		if (system == null)
		{
			DebugLog.Warn("[存档] 未安装存档系统（ISaveSystemInitializer 未接线）");
			return false;
		}
		if (!CanWriteSaves)
		{
			DebugLog.Warn("[存档] 请先按 F6 进入视口预览再测试存档");
			return false;
		}
		if (system.IsBusy)
		{
			DebugLog.Warn("[存档] 上一次保存/加载仍在进行，已忽略");
			return false;
		}
		try
		{
			system.Save(slotIndex, BuildSaveMetadata());
			DebugLog.Info("[存档] " + SlotLabel(slotIndex) + " 开始异步保存");
			return true;
		}
		catch (Exception exception)
		{
			DebugLog.Error("[存档] 发起异步保存异常", exception);
			return false;
		}
	}

	public bool SaveToSlot(int slotIndex)
	{
		ISaveSystem system = SaveSystem;
		if (system == null)
		{
			DebugLog.Warn("[存档] 未安装存档系统（ISaveSystemInitializer 未接线）");
			return false;
		}
		if (!CanWriteSaves)
		{
			DebugLog.Warn("[存档] 请先按 F6 进入视口预览再测试存档");
			return false;
		}
		if (system.IsBusy)
		{
			DebugLog.Warn("[存档] 上一次保存/加载仍在进行，已忽略");
			return false;
		}
		try
		{
			SaveSystem concrete = ConcreteSaveSystem;
			SaveJobStatus status = ((concrete != null) ? concrete.SaveBlocking(slotIndex, BuildSaveMetadata()) : SaveViaInterface(system, slotIndex, BuildSaveMetadata()));
			if (string.Equals(status.State, "Completed", StringComparison.Ordinal))
			{
				DebugLog.Info("[存档] " + SlotLabel(slotIndex) + " 保存完成");
				return true;
			}
			DebugLog.Error($"[存档] {SlotLabel(slotIndex)} 保存失败：{status.State} {status.ErrorMessage}", null);
			return false;
		}
		catch (Exception exception)
		{
			DebugLog.Error("[存档] 保存异常", exception);
			return false;
		}
	}

	private static SaveJobStatus SaveViaInterface(ISaveSystem system, int slotIndex, SaveMetadata metadata)
	{
		system.Save(slotIndex, metadata);
		return system.QueryStatus();
	}

	public bool LoadFromSlot(int slotIndex)
	{
		ISaveSystem system = SaveSystem;
		if (system == null)
		{
			DebugLog.Warn("[存档] 未安装存档系统");
			return false;
		}
		if (!CanWriteSaves)
		{
			DebugLog.Warn("[存档] 请先按 F6 进入视口预览再测试读档");
			return false;
		}
		if (system.IsBusy)
		{
			DebugLog.Warn("[存档] 上一次保存/加载仍在进行，已忽略");
			return false;
		}
		if (system.GetSlot(slotIndex) == null)
		{
			DebugLog.Warn("[存档] " + SlotLabel(slotIndex) + " 不存在");
			return false;
		}
		try
		{
			system.Load(slotIndex);
			if (!string.IsNullOrEmpty(system.LastError))
			{
				DebugLog.Error("[存档] " + SlotLabel(slotIndex) + " 读档失败：" + system.LastError, null);
				return false;
			}
			foreach (string warning in ConcreteSaveSystem?.LastLoadWarnings ?? Array.Empty<string>())
			{
				DebugLog.Warn("[存档] 读档告警：" + warning);
			}
			DebugLog.Info("[存档] " + SlotLabel(slotIndex) + " 读档完成");
			return true;
		}
		catch (Exception exception)
		{
			DebugLog.Error("[存档] 读档异常", exception);
			return false;
		}
	}

	public bool DeleteSaveSlot(int slotIndex)
	{
		ISaveSystem system = SaveSystem;
		if (system == null)
		{
			return false;
		}
		if (system.GetSlot(slotIndex) == null)
		{
			return false;
		}
		try
		{
			system.DeleteSlot(slotIndex);
			DebugLog.Info("[存档] 已删除 " + SlotLabel(slotIndex));
			return true;
		}
		catch (Exception exception)
		{
			DebugLog.Error("[存档] 删除槽位异常", exception);
			return false;
		}
	}

	public void OpenSaveRootInExplorer()
	{
		ISaveSystem system = SaveSystem;
		if (system == null)
		{
			return;
		}
		try
		{
			Directory.CreateDirectory(system.SaveRoot);
			Process.Start("explorer.exe", "\"" + system.SaveRoot + "\"");
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[存档] 打开存档目录失败：" + ex.Message);
		}
	}

	public void ApplyProjectCustomLayers()
	{
		EditorProject project = Project;
		if (project == null)
		{
			return;
		}
		foreach (EditorProject.LayerDefinition def in project.CustomLayers)
		{
			if (!string.IsNullOrEmpty(def.Name))
			{
				RenderLayer layer = RenderLayer.RegisterCustom(def.Name, def.Order, def.ProcessMode);
				layer.ApplyCameraTransform = def.ApplyCameraTransform;
			}
		}
	}

	public bool IsNodeRenderFiltered(Guid nodeGuid)
	{
		SceneNodeData data = FindDocNode(Document, nodeGuid);
		if (data == null)
		{
			return false;
		}
		foreach (SceneComponentData comp in data.Components)
		{
			Type componentType = Registry.Resolve(comp.Type);
			if (componentType == null || !RenderLayer.IsRenderableType(componentType) || !(GetProperty(nodeGuid, comp.Type, "Layer") is RenderLayer layer) || layer.CanAcceptType(componentType))
			{
				continue;
			}
			return true;
		}
		return false;
	}

	public void NotifyAssetChanged(string assetName)
	{
		if (string.IsNullOrEmpty(assetName))
		{
			return;
		}
		IResourceManager rm = GetService<IResourceManager>();
		rm?.Invalidate(assetName);
		RefreshCatalog();
		Scene scene = Scenes.Current;
		if (scene == null || rm == null)
		{
			return;
		}
		int reloaded = 0;
		foreach (Node node in Scene.EnumerateAllNodesRecursive(scene).ToList())
		{
			foreach (Animator animator in node.Components.GetAll<Animator>().ToList())
			{
				string clipName = animator.ClipName;
				if (string.IsNullOrEmpty(clipName) || !string.Equals(clipName, assetName, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				byte[] bytes = rm.Load<byte[]>(clipName);
				AnimationClip clip = AnimatorClipAssets.LoadClipAsset(clipName, bytes, rm, null);
				if (clip != null)
				{
					float prevTime = animator.Player.CurrentTime;
					bool wasPlaying = animator.Player.IsPlaying;
					animator.LoadClip(clip, clipName);
					if (wasPlaying)
					{
						animator.Player.Play(clip, prevTime);
					}
					reloaded++;
				}
			}
		}
		if (reloaded > 0)
		{
			DebugLog.Info($"[热重载] 动画《{assetName}》已重装（{reloaded} 处引用）");
		}
		int smReloaded = 0;
		foreach (Node node2 in Scene.EnumerateAllNodesRecursive(scene).ToList())
		{
			foreach (AnimationStateMachineComponent smComp in node2.Components.GetAll<AnimationStateMachineComponent>().ToList())
			{
				if (string.Equals(smComp.StateMachineAsset, assetName, StringComparison.OrdinalIgnoreCase))
				{
					byte[] smBytes = rm.Load<byte[]>(assetName);
					AnimationStateMachine smMachine = StateMachineAssetIO.LoadFromJson(Encoding.UTF8.GetString(smBytes), assetName);
					if (string.IsNullOrEmpty(smMachine.Name))
					{
						smMachine.Name = assetName;
					}
					smComp.LoadAsset(smMachine, assetName);
					smReloaded++;
				}
			}
		}
		if (smReloaded > 0)
		{
			DebugLog.Info($"[热重载] 状态机《{assetName}》已重装（{smReloaded} 处引用）");
		}
		int tmReloaded = 0;
		foreach (Node node3 in Scene.EnumerateAllNodesRecursive(scene).ToList())
		{
			if (node3 is TileMap tileMap && string.Equals(tileMap.MapAssetName, assetName, StringComparison.OrdinalIgnoreCase))
			{
				SceneTileMapBinder.BindOne(this, tileMap);
				_tileJournal.Invalidate(node3.Guid);
				tmReloaded++;
			}
		}
		if (tmReloaded > 0)
		{
			DebugLog.Info($"[热重载] 瓦片地图《{assetName}》已重装（{tmReloaded} 处引用）");
		}
		int canvasReloaded = 0;
		foreach (Node node4 in Scene.EnumerateAllNodesRecursive(scene).ToList())
		{
			if (node4 is not CanvasNode canvasNode) continue;
			if (!string.Equals(canvasNode.ShapeAssetName, assetName, StringComparison.OrdinalIgnoreCase)) continue;
			if (SceneCanvasBinder.BindOne(this, canvasNode, null, force: true)) canvasReloaded++;
		}
		if (canvasReloaded > 0)
		{
			DebugLog.Info($"[热重载] 画布《{assetName}》已重装（{canvasReloaded} 处引用）");
		}
	}

	private void PollAssetChanges()
	{
		if (Project == null)
		{
			_assetTimestamps.Clear();
			return;
		}
		foreach (AssetCatalog.AssetEntry entry in Catalog.Animations.Concat(Catalog.StateMachines))
		{
			string path = entry.Uri;
			if (string.IsNullOrEmpty(path) || !File.Exists(path))
			{
				continue;
			}
			DateTime mtime;
			try
			{
				mtime = File.GetLastWriteTimeUtc(path);
			}
			catch
			{
				continue;
			}
			if (_assetTimestamps.TryGetValue(path, out var prev))
			{
				if (mtime > prev)
				{
					_assetTimestamps[path] = mtime;
					DebugLog.Info("[资源回灌] 检测到资产磁盘变更：" + entry.Name);
					NotifyAssetChanged(entry.Name);
				}
			}
			else
			{
				_assetTimestamps[path] = mtime;
			}
		}
	}

	public void ApplyProjectLayerSettings()
	{
		EditorProject project = Project;
		if (project == null)
		{
			return;
		}
		List<EditorProject.LayerDefinition> source = ((project.LayerSettings.Count > 0) ? project.LayerSettings : project.CustomLayers);
		foreach (EditorProject.LayerDefinition def in source)
		{
			if (string.IsNullOrEmpty(def.Name))
			{
				continue;
			}
			RenderLayer layer = RenderLayer.ByName(def.Name);
			if (layer == null || layer.IsCustom)
			{
				layer = RenderLayer.RegisterCustom(def.Name, def.Order, def.ProcessMode);
			}
			layer.Order = def.Order;
			layer.Visible = def.Visible;
			layer.NeedsInput = def.NeedsInput;
			layer.ProcessMode = def.ProcessMode;
			layer.OutputToTexture = def.OutputToTexture;
			layer.ApplyCameraTransform = def.ApplyCameraTransform;
			if (def.ExcludedTypes != null)
			{
				layer.ClearExcludedTypes();
				foreach (string typeName in def.ExcludedTypes)
				{
					Type t = ResolveRenderableType(typeName);
					if (t != null)
					{
						layer.AddExcludedType(t);
					}
					else
					{
						DebugLog.Warn("[图层] 排除类型「" + typeName + "」无法解析（已跳过）");
					}
				}
			}
			if (def.AllowedTypes == null)
			{
				continue;
			}
			layer.ClearAllowedTypes();
			foreach (string typeName2 in def.AllowedTypes)
			{
				Type t2 = ResolveRenderableType(typeName2);
				if (t2 != null)
				{
					layer.AddAllowedType(t2);
				}
				else
				{
					DebugLog.Warn("[图层] 白名单类型「" + typeName2 + "」无法解析（已跳过）");
				}
			}
		}
		(RenderManager as IMarkableInvalidate)?.Invalidate();
	}

	public void SyncLayerSettingsToProject(bool save)
	{
		EditorProject project = Project;
		if (project == null)
		{
			return;
		}
		project.LayerSettings = RenderLayer.AllLayers.Select((RenderLayer l) => new EditorProject.LayerDefinition
		{
			Name = l.Name,
			Order = l.Order,
			Visible = l.Visible,
			ProcessMode = l.ProcessMode,
			OutputToTexture = l.OutputToTexture,
			ApplyCameraTransform = l.ApplyCameraTransform,
			NeedsInput = l.NeedsInput,
			AllowedTypes = l.AllowedTypes.Select((Type t) => t.FullName ?? t.Name).ToList(),
			ExcludedTypes = l.ExcludedTypes.Select((Type t) => t.FullName ?? t.Name).ToList()
		}).ToList();
		if (save)
		{
			project.Save();
		}
	}

	public void SyncCustomLayersToProject(bool save)
	{
		EditorProject project = Project;
		if (project != null)
		{
			project.CustomLayers = (from l in RenderLayer.AllLayers
				where l.IsCustom
				select new EditorProject.LayerDefinition
				{
					Name = l.Name,
					Order = l.Order,
					ProcessMode = l.ProcessMode,
					ApplyCameraTransform = l.ApplyCameraTransform
				}).ToList();
			if (save)
			{
				project.Save();
			}
		}
	}

	public void ApplyProjectCustomEnumOptions()
	{
		ScenePropertyFlags.ClearCustomOptions();
		EditorProject project = Project;
		if (project == null)
		{
			return;
		}
		foreach (var (typeName, definitions) in project.CustomEnumOptions)
		{
			Type enumType = ResolveEnumType(typeName);
			if (enumType == null || !ScenePropertyFlags.IsFlagsEnum(enumType))
			{
				DebugLog.Warn("[自定义枚举] 工程引用的「" + typeName + "」未找到或不是 [Flags] 枚举，其预设已跳过。");
				continue;
			}
			foreach (EditorProject.EnumOptionDefinition def in definitions)
			{
				if (!string.IsNullOrWhiteSpace(def.Name))
				{
					ScenePropertyFlags.RegisterCustomOption(enumType, def.Name, def.Members);
				}
			}
		}
	}

	public void SyncCustomEnumOptionsToProject(bool save)
	{
		EditorProject project = Project;
		if (project == null)
		{
			return;
		}
		project.CustomEnumOptions = ScenePropertyFlags.AllCustomOptions.ToDictionary((KeyValuePair<Type, IReadOnlyList<ScenePropertyFlags.CustomOption>> kv) => kv.Key.FullName ?? kv.Key.Name, (KeyValuePair<Type, IReadOnlyList<ScenePropertyFlags.CustomOption>> kv) => kv.Value.Select((ScenePropertyFlags.CustomOption o) => new EditorProject.EnumOptionDefinition
		{
			Name = o.Name,
			Members = o.MemberNames.ToList()
		}).ToList());
		if (save)
		{
			project.Save();
		}
	}

	public static Type? ResolveRenderableType(string fullName)
	{
		if (string.IsNullOrEmpty(fullName))
		{
			return null;
		}
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		foreach (Assembly asm in assemblies)
		{
			Type t;
			try
			{
				t = asm.GetType(fullName);
			}
			catch
			{
				continue;
			}
			if (t != null)
			{
				return RenderLayer.IsRenderableType(t) ? t : null;
			}
		}
		return null;
	}

	public static Type? ResolveEnumType(string fullName)
	{
		if (string.IsNullOrWhiteSpace(fullName))
		{
			return null;
		}
		Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
		foreach (Assembly asm in assemblies)
		{
			try
			{
				Type t = asm.GetType(fullName);
				if (t != null)
				{
					return t;
				}
			}
			catch
			{
			}
		}
		return null;
	}

	public void ConfigureProjectScriptDirectory()
	{
		EditorProject project = Project;
		if (project != null)
		{
			string dir = project.ScriptsDir;
			Directory.CreateDirectory(dir);
			if (ScriptOptions.Instance.ScriptDirectory != dir)
			{
				ScriptOptions.Instance.ScriptDirectory = dir;
				Scripts.Reload();
			}
		}
	}

	public void SyncEditorStateToProject()
	{
		EditorProject project = Project;
		if (project != null)
		{
			// 面板显隐：保存工程 = 全部落盘，所以这里必须与 UiFlags 全量一致
			// （旧版只保存 5 个面板，导致「后处理/引擎设置/存档测试」重开工程后消失）。
			project.ShowHierarchy = Flags.ShowHierarchy;
			project.ShowInspector = Flags.ShowInspector;
			project.ShowContentView = Flags.ShowContentView;
			project.ShowConsole = Flags.ShowConsole;
			project.ShowScenePanel = Flags.ShowScenePanel;
			project.ShowProjectBrowser = Flags.ShowProjectBrowser;
			project.ShowSavePanel = Flags.ShowSavePanel;
			project.ShowPostProcessing = Flags.ShowPostProcessing;
			project.ShowProjectSettings = Flags.ShowProjectSettings;
			project.ShowEngineSettings = Flags.ShowEngineSettings;
			project.ShowThemeEditor = Flags.ShowThemeEditor;
			project.ShowLayerManager = Flags.ShowLayerManager;
			project.ShowEnumOptions = Flags.ShowEnumOptions;
			project.ShowWelcomeOnEditStart = Flags.ShowWelcome;
			// 网格与叠加层
			project.ShowGrid = Flags.ShowGrid;
			project.GridColorRgb = Flags.GridColorRgb;
			project.ShowTileGrid = Flags.ShowTileGrid;
			project.ShowPhysicsDebug = Flags.ShowPhysicsDebug;
			project.ShowTriggerOverlay = Flags.ShowTriggerOverlay;
			project.ShowLightOverlay = Flags.ShowLightOverlay;
			project.ShowParticleBounds = Flags.ShowParticleBounds;
			project.ShowCameraFrustum = Flags.ShowCameraFrustum;
			project.ShowAudioListener = Flags.ShowAudioListener;
			project.ShowCanvasOverlay = Flags.ShowCanvasOverlay;
			project.ShowCanvasShapeOutlines = Flags.ShowCanvasShapeOutlines;
			// GUI / 画布编辑偏好
			project.GuiHideGridOnGui = Flags.GuiHideGridOnGui;
			project.GuiHideWhenNotSelected = Flags.GuiHideWhenNotSelected;
			project.ShowGuiToolbox = Flags.ShowGuiToolbox;
			project.GuiShowDesignFrame = Flags.GuiShowDesignFrame;
			project.GuiShowControlOutlines = Flags.GuiShowControlOutlines;
			project.GuiSnapEnabled = Flags.GuiSnapEnabled;
			project.GuiSnapStep = Flags.GuiSnapStep;
			project.CanvasSnapEnabled = Flags.CanvasSnapEnabled;
			project.ShowCanvasSnapAnchors = Flags.ShowCanvasSnapAnchors;
			project.CanvasGridStep = Flags.CanvasGridStep;
			project.CanvasSnapThresholdPx = Flags.CanvasSnapThresholdPx;
			project.ContentSplitRatio = ContentSplitRatio;
			// 标签集合：随工程保存（下次打开恢复非入口标签）
			PersistTabsToProject();
		}
	}

	public void ApplyProjectEditorState()
	{
		EditorProject project = Project;
		if (project != null)
		{
			Flags.ShowHierarchy = project.ShowHierarchy;
			Flags.ShowInspector = project.ShowInspector;
			Flags.ShowContentView = project.ShowContentView;
			Flags.ShowConsole = project.ShowConsole;
			Flags.ShowScenePanel = project.ShowScenePanel;
			Flags.ShowProjectBrowser = project.ShowProjectBrowser;
			Flags.ShowSavePanel = project.ShowSavePanel;
			Flags.ShowPostProcessing = project.ShowPostProcessing;
			Flags.ShowProjectSettings = project.ShowProjectSettings;
			Flags.ShowEngineSettings = project.ShowEngineSettings;
			Flags.ShowThemeEditor = project.ShowThemeEditor;
			Flags.ShowLayerManager = project.ShowLayerManager;
			Flags.ShowEnumOptions = project.ShowEnumOptions;
			Flags.ShowWelcome = project.ShowWelcomeOnEditStart || project.ShowWelcomeOnOpen;
			Flags.ShowGrid = project.ShowGrid;
			Flags.GridColorRgb = project.GridColorRgb;
			Flags.ShowTileGrid = project.ShowTileGrid;
			Flags.ShowPhysicsDebug = project.ShowPhysicsDebug;
			Flags.ShowTriggerOverlay = project.ShowTriggerOverlay;
			Flags.ShowLightOverlay = project.ShowLightOverlay;
			Flags.ShowParticleBounds = project.ShowParticleBounds;
			Flags.ShowCameraFrustum = project.ShowCameraFrustum;
			Flags.ShowAudioListener = project.ShowAudioListener;
			Flags.ShowCanvasOverlay = project.ShowCanvasOverlay;
			Flags.ShowCanvasShapeOutlines = project.ShowCanvasShapeOutlines;
			Flags.GuiHideGridOnGui = project.GuiHideGridOnGui;
			Flags.GuiHideWhenNotSelected = project.GuiHideWhenNotSelected;
			Flags.ShowGuiToolbox = project.ShowGuiToolbox;
			Flags.GuiShowDesignFrame = project.GuiShowDesignFrame;
			Flags.GuiShowControlOutlines = project.GuiShowControlOutlines;
			Flags.GuiSnapEnabled = project.GuiSnapEnabled;
			Flags.GuiSnapStep = Math.Max(1, project.GuiSnapStep);
			Flags.CanvasSnapEnabled = project.CanvasSnapEnabled;
			Flags.ShowCanvasSnapAnchors = project.ShowCanvasSnapAnchors;
			Flags.CanvasGridStep = project.CanvasGridStep;
			Flags.CanvasSnapThresholdPx = project.CanvasSnapThresholdPx;
			ContentSplitRatio = project.ContentSplitRatio;
		}
	}

	/// <summary>
	/// 工程装载后把<b>工程级运行时配置</b>应用到编辑器（目录 → 后处理 → 图层 → 自定义枚举）。
	/// <para>
	/// ★ 新建/打开必须共用这一入口：旧实现里「新建工程」调用了后处理应用、「打开工程」漏了，
	/// 于是 <c>.smgproj</c> 明明写了后处理参数，重开工程后面板与画面仍是出厂值 ——
	/// 用户报障「后处理配置无法随工程保存」的另一半根因。收敛成一个方法后两条路径不会再漂移。
	/// </para>
	/// </summary>
	private void ApplyLoadedProjectRuntimeConfig()
	{
		RefreshCatalog();
		ApplyProjectPostProcessing();
		ApplyProjectLayerSettings();
		ApplyProjectCustomEnumOptions();
		ApplyProjectRenderingSettings();
	}

	/// <summary>
	/// 应用工程里的渲染设置。
	/// <para>
	/// 曝光 / tonemap 可以热应用（不改变任何 RT 格式）；
	/// 但<b>色彩空间决定图层 RT 格式与纹理解码方式</b>，只能在编辑器启动时定
	/// （<c>--linear</c>）。因此工程与当前会话不一致时明确提示，而不是静默只生效一半。
	/// </para>
	/// </summary>
	private void ApplyProjectRenderingSettings()
	{
		if (Project?.Rendering == null) return;
		StoneEngine.Core.RenderingSettings current = StoneEngine.Core.RenderingSettings.Current;

		// CLI 覆盖优先（--exposure / --tonemap 是本次调试的显式意图）
		if (!_options.Exposure.HasValue && Project.Rendering.Exposure > 0f)
			current.Exposure = Project.Rendering.Exposure;
		if (string.IsNullOrWhiteSpace(_options.Tonemap))
			current.Tonemap = ParseRenderingEnum(Project.Rendering.Tonemap, StoneEngine.Core.TonemapMode.Reinhard);

		// 光照/阴影全局参数同样随工程恢复（此前只有 Exposure/Tonemap 被应用，
		// 阴影距离等即使存进 .smgproj，打开工程也不生效 —— 必须显式补上）。
		current.DirectionalShadowDistance = Project.Rendering.DirectionalShadowDistance >= 4
			? Project.Rendering.DirectionalShadowDistance : 512;
		current.AmbientLightEnabled = Project.Rendering.AmbientLightEnabled;
		current.AmbientLightColor = ParseSnapshotColor(Project.Rendering.AmbientLightColor);
		current.PseudoNormalStrength = Project.Rendering.PseudoNormalStrength >= 0f
			? Project.Rendering.PseudoNormalStrength : 0f;
		current.ShadowQuality = StoneEngine.Core.RenderingSettingsSnapshot.NormalizeShadowQuality(Project.Rendering.ShadowQuality);

		StoneEngine.Core.ColorSpaceMode projectSpace =
			ParseRenderingEnum(Project.Rendering.ColorSpace, StoneEngine.Core.ColorSpaceMode.SrgbLegacy);
		if (projectSpace != current.ColorSpace)
		{
			string hint = projectSpace == StoneEngine.Core.ColorSpaceMode.Linear
				? "用 --linear 启动可预览工程设置"
				: "工程为 Legacy，当前以 Linear 运行（--linear）";
			StoneEngine.Core.DebugLog.Warn($"[渲染] 工程色彩空间={projectSpace}，当前会话={current.ColorSpace}（RT 格式已定，无法热切换）。{hint}");
			ShowToast($"工程使用 {projectSpace}，当前视口为 {current.ColorSpace}；{hint}", 6f);
		}

		StoneEngine.Core.DebugLog.Info(
			$"[渲染] 工程渲染设置已应用：{current.ColorSpace} / {current.Tonemap} / exposure={current.Exposure:0.##}");
	}

	private static T ParseRenderingEnum<T>(string? text, T fallback) where T : struct, Enum
		=> Enum.TryParse(text, ignoreCase: true, out T value) ? value : fallback;

	/// <summary>解析快照里的 "R,G,B" 环境光颜色；非法值回退默认深灰（与快照 ApplyTo 同语义）。</summary>
	private static Microsoft.Xna.Framework.Color ParseSnapshotColor(string? text)
	{
		Microsoft.Xna.Framework.Color fallback = new Microsoft.Xna.Framework.Color(25, 25, 25);
		if (string.IsNullOrWhiteSpace(text)) return fallback;
		var parts = text.Split(',');
		if (parts.Length != 3
			|| !byte.TryParse(parts[0].Trim(), out byte r)
			|| !byte.TryParse(parts[1].Trim(), out byte g)
			|| !byte.TryParse(parts[2].Trim(), out byte b))
			return fallback;
		return new Microsoft.Xna.Framework.Color(r, g, b);
	}

	/// <summary>
	/// 诊断：把光照用的<b>遮挡遮罩</b>导出成 PNG（Ctrl+Alt+O）。
	/// 遮罩里每个不透明像素就是一个遮挡体剪影 —— 用来定位"多出来的阴影是谁投的"：
	/// 若遮罩里出现两个球，说明遮挡体被重复烘焙；若只有一个，则问题在光本身的步进/参数。
	/// </summary>
	public void DumpOcclusionMask()
	{
		StoneEngine.Rendering.Lighting.Light2DRenderer? light = null;
		try
		{
			light = (RenderManager as StoneEngine.Rendering.RenderManager)
				?.GetRenderer<StoneEngine.Rendering.Lighting.Light2DRenderer>();
		}
		catch { /* 未注册时 GetRenderer 会抛，忽略 */ }

		Microsoft.Xna.Framework.Graphics.RenderTarget2D? rt = light?.DebugOcclusionTarget;
		if (rt == null || rt.IsDisposed)
		{
			ShowToast("遮挡遮罩尚未烘焙（需要有 CastsShadow 的光源 + 至少一个遮挡体，且已渲染过一帧）", 3.5f);
			return;
		}

		try
		{
			int w = rt.Width, h = rt.Height;
			var pixels = new Microsoft.Xna.Framework.Color[w * h];
			rt.GetData(pixels);

			string path = Path.Combine(Path.GetTempPath(), "stone_occlusion_" + DateTime.Now.ToString("HHmmss") + ".png");
			using (var bmp = new System.Drawing.Bitmap(w, h))
			{
				for (int y = 0; y < h; y++)
				{
					for (int x = 0; x < w; x++)
					{
						Microsoft.Xna.Framework.Color c = pixels[y * w + x];
						bmp.SetPixel(x, y, System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B));
					}
				}
				bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
			}

			StoneEngine.Core.DebugLog.Info("[诊断] 遮挡遮罩已导出：" + path);
			ShowToast("遮挡遮罩已导出：" + path, 6f);
		}
		catch (Exception ex)
		{
			StoneEngine.Core.DebugLog.Warn("[诊断] 遮挡遮罩导出失败：" + ex.Message);
			ShowToast("导出失败：" + ex.Message, 4f);
		}
	}

	/// <summary>把当前运行时渲染设置写入工程并落盘（热键 Ctrl+Alt+S / 运行设置面板）。</summary>
	public void SaveRenderingSettingsToProject()
	{
		if (Project == null)
		{
			ShowToast("未打开工程，无法保存渲染设置", 2f);
			return;
		}
		Project.Rendering = StoneEngine.Core.RenderingSettingsSnapshot.From(StoneEngine.Core.RenderingSettings.Current);
		Project.Save();
		StoneEngine.Core.RenderingSettings s = StoneEngine.Core.RenderingSettings.Current;
		StoneEngine.Core.DebugLog.Info($"[渲染] 已写入工程：{s.ColorSpace} / {s.Tonemap} / exposure={s.Exposure:0.##}");
		ShowToast($"渲染设置已保存到工程：{s.ColorSpace} / {s.Tonemap} / Exposure={s.Exposure:0.00}", 2.5f);
	}

	/// <summary>
	/// 渲染前的视口对齐：用"上一帧量到的面板尺寸"同步视口 RT 与设计分辨率。
	/// <para>
	/// 面板尺寸只有 ImGui 绘制时才知道（在 Draw 之后），所以这里用上一帧的值 —— 差一帧远好过"用旧尺寸渲染"：
	/// 世界 RT 尺寸、相机中心平移（<c>Bounds/2</c>）、呈现矩形三者都以 <see cref="EngineGame.VirtualResolution"/> 为准，
	/// 一旦它与视口 RT 不一致，世界内容与叠加层/gizmo 就会缩放不一致并整体错位（实测：内容 0.66×、gizmo 0.49×）。
	/// </para>
	/// </summary>
	private void SyncViewportTargetBeforeRender()
	{
		Microsoft.Xna.Framework.Rectangle rect = ViewportScreenRect;
		if (rect.Width <= 0 || rect.Height <= 0) return;
		EnsureViewportTarget(rect.Width, rect.Height);
	}

	public void EnsureViewportTarget(int width, int height)
	{
		width = Math.Clamp(width, 64, 4096);
		height = Math.Clamp(height, 64, 4096);

		// ★ 设计分辨率必须与视口 RT 尺寸一致，而且要在**渲染之前**就一致。
		//   不一致时：世界按旧的 VR 尺寸绘制（世界 RT 尺寸 + 相机中心平移都取 VR），
		//   而叠加层/网格/Gizmo 按新的视口尺寸绘制 ⇒ 内容与选中框整体错位（实测故障）。
		//   旧实现把这段放在"尺寸变了才走"的分支里，尺寸相同就直接 return ——
		//   VR 一旦被别的路径改过就再也同步不回来。
		if (VirtualResolution.Width != width || VirtualResolution.Height != height)
		{
			VirtualResolution = new Size2(width, height);
			DebugLog.Info($"[视口] 设计分辨率随视口对齐 = {width}x{height}" + "（编辑器视口不做信箱，整块面板即可视区）");
		}

		if (_viewportTarget != null && Math.Abs(_viewportTarget.Width - width) <= 2 && Math.Abs(_viewportTarget.Height - height) <= 2)
		{
			return;
		}
		RenderTarget2D previous = _viewportTarget;
		nint previousTexId = _viewportTexId;
		_viewportTarget = null;
		_viewportTexId = IntPtr.Zero;
		if (RenderManager is RenderManager rmPrev)
		{
			rmPrev.PresentTarget = null;
		}
		_viewportTarget = RenderTargetFactory.Create(GraphicsDevice, width, height, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
		_viewportTexId = ImGui?.RegisterTexture(_viewportTarget) ?? IntPtr.Zero;
		if (previous != null)
		{
			try
			{
				GraphicsDevice.SetRenderTarget(_viewportTarget);
				GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Black);
				EngineGame.SpriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
				EngineGame.SpriteBatch.Draw(previous, new Microsoft.Xna.Framework.Rectangle(0, 0, width, height), Microsoft.Xna.Framework.Color.White);
				EngineGame.SpriteBatch.End();
			}
			finally
			{
				GraphicsDevice.SetRenderTarget(null);
				previous.Dispose();
			}
		}
		else
		{
			GraphicsDevice.SetRenderTarget(_viewportTarget);
			GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Black);
			GraphicsDevice.SetRenderTarget(null);
		}
		if (previousTexId != IntPtr.Zero && ImGui != null)
		{
			ImGui.UnregisterTexture(previousTexId);
		}
		if (RenderManager is RenderManager rm)
		{
			rm.PresentTarget = _viewportTarget;
		}
	}

	public void ReleaseViewportTarget()
	{
		if (_viewportTarget != null)
		{
			if (RenderManager is RenderManager rm)
			{
				rm.PresentTarget = null;
			}
			if (ImGui != null && _viewportTexId != IntPtr.Zero)
			{
				ImGui.UnregisterTexture(_viewportTexId);
			}
			_viewportTexId = IntPtr.Zero;
			_viewportTarget.Dispose();
			_viewportTarget = null;
		}
	}

	public static bool ResolveGameInputEnabled(bool isPlaying, bool imGuiWantsMouse)
	{
		return isPlaying && !imGuiWantsMouse;
	}

	public static Microsoft.Xna.Framework.Vector2? ScreenToViewport(Microsoft.Xna.Framework.Vector2 screen, Microsoft.Xna.Framework.Rectangle viewport)
	{
		if (viewport.Width <= 0 || viewport.Height <= 0)
		{
			return screen;
		}
		if (screen.X < (float)viewport.Left || screen.X >= (float)viewport.Right || screen.Y < (float)viewport.Top || screen.Y >= (float)viewport.Bottom)
		{
			return null;
		}
		return new Microsoft.Xna.Framework.Vector2(screen.X - (float)viewport.Left, screen.Y - (float)viewport.Top);
	}

	public Microsoft.Xna.Framework.Vector2? ScreenToVirtual(Microsoft.Xna.Framework.Vector2 screen)
	{
		if (!(RenderManager is RenderManager { PresentTarget: not null } rm))
		{
			return screen;
		}
		Microsoft.Xna.Framework.Rectangle rect = ViewportScreenRect;
		if (rect.Width <= 0 || rect.Height <= 0)
		{
			return null;
		}
		Microsoft.Xna.Framework.Vector2 local = new Microsoft.Xna.Framework.Vector2(screen.X - (float)rect.Left, screen.Y - (float)rect.Top);
		if (local.X < 0f || local.Y < 0f || local.X >= (float)rect.Width || local.Y >= (float)rect.Height)
		{
			return null;
		}
		Microsoft.Xna.Framework.Rectangle pr = rm.PresentRectInTarget;
		if (pr.Width <= 0 || pr.Height <= 0)
		{
			return local;
		}
		float scale = (float)pr.Width / (float)Math.Max(1, VirtualResolution.Width);
		return new Microsoft.Xna.Framework.Vector2((local.X - (float)pr.Left) / scale, (local.Y - (float)pr.Top) / scale);
	}

	public Microsoft.Xna.Framework.Vector2? ScreenToViewportLocal(Microsoft.Xna.Framework.Vector2 screen)
	{
		Microsoft.Xna.Framework.Rectangle rect = ViewportScreenRect;
		if (rect.Width <= 0 || rect.Height <= 0)
		{
			return screen;
		}
		Microsoft.Xna.Framework.Vector2 local = new Microsoft.Xna.Framework.Vector2(screen.X - (float)rect.Left, screen.Y - (float)rect.Top);
		if (local.X < 0f || local.Y < 0f || local.X >= (float)rect.Width || local.Y >= (float)rect.Height)
		{
			return null;
		}
		return local;
	}

	public Microsoft.Xna.Framework.Vector2 ScreenToViewportLocalUnclamped(Microsoft.Xna.Framework.Vector2 screen)
	{
		Microsoft.Xna.Framework.Rectangle rect = ViewportScreenRect;
		if (rect.Width <= 0 || rect.Height <= 0)
		{
			return screen;
		}
		return new Microsoft.Xna.Framework.Vector2(screen.X - (float)rect.Left, screen.Y - (float)rect.Top);
	}

	public bool ShouldConsumeMouseAt(Microsoft.Xna.Framework.Vector2 screenPoint)
	{
		return ImGuiInputLayer.ShouldConsumeMouseAt(screenPoint, ViewportScreenRect, ImGui?.WantCaptureMouse ?? false, ViewportHoveredByMouse);
	}

	public static bool IsOverViewportGated(bool inputFocused, Microsoft.Xna.Framework.Vector2 mouse, Microsoft.Xna.Framework.Rectangle viewportRect, bool hoveredByMouse)
	{
		return inputFocused && ImGuiInputLayer.IsMouseOverViewportAt(mouse, viewportRect, hoveredByMouse);
	}

	public void ApplyInputRouting(Microsoft.Xna.Framework.Vector2? mouseOverride = null)
	{
		Microsoft.Xna.Framework.Vector2 mouse = mouseOverride ?? new Microsoft.Xna.Framework.Vector2(Mouse.GetState().X, Mouse.GetState().Y);
		IsMouseOverViewport = IsOverViewportGated(IsInputFocused, mouse, ViewportScreenRect, ViewportHoveredByMouse);
		IsMouseInsideViewportRect = IsInputFocused && ViewportScreenRect.Width > 0 && ViewportScreenRect.Height > 0 && mouse.X >= (float)ViewportScreenRect.Left && mouse.X < (float)ViewportScreenRect.Right && mouse.Y >= (float)ViewportScreenRect.Top && mouse.Y < (float)ViewportScreenRect.Bottom;
		ImGuiInputLayer imguiLayer = InputPipeline.GetLayer<ImGuiInputLayer>();
		if (imguiLayer != null)
		{
			imguiLayer.ViewportRect = ViewportScreenRect;
			imguiLayer.ViewportHoveredByMouse = ViewportHoveredByMouse;
		}
		GamePlayerInputLayer layer = InputPipeline.GetLayer<GamePlayerInputLayer>();
		if (layer != null)
		{
			layer.Enabled = IsPlaying && !ViewportInputBlockedByUi;
		}
	}

	public void SyncLayoutFileToProject()
	{
		if (GetService<IImGuiSystem>() is ImGuiSystem imgui)
		{
			imgui.UseIniFile(LayoutFilePath);
		}
	}

	public void SaveProject()
	{
		if (RejectWriteDuringPlay("保存工程"))
		{
			return;
		}
		EditorProject project = Project;
		if (project == null) return;
		// 保存工程 = 全部编辑数据：场景 → 瓦片 → 画布 → GUI 资产 → 后处理 → 图层/枚举 → 编辑器状态 → 布局。
		int sceneCount = SaveAllScenes();
		if (!FlushDirtyTileMaps(out string tileError) && !string.IsNullOrEmpty(tileError))
			DebugLog.Warn("[工程] 瓦片保存失败：" + tileError);
		SaveAllCanvasEdits();
		if (_ui != null && !_ui.SaveGuiEditorsForPlay(out string guiError))
			DebugLog.Warn("[工程] GUI 资产保存失败：" + guiError);
		// ★ 运行时状态必须在 project.Save() 之前回写：后处理以前只靠面板每帧自己回写，
		//   面板未激活 tab（Begin 返回 false 直接 return）或改完当帧就保存时，改动会静默丢失。
		CaptureProjectPostProcessing();
		SyncLayerSettingsToProject(save: false);
		SyncCustomEnumOptionsToProject(save: false);
		PostProcessingDirty = false;
		SyncEditorStateToProject();
		project.Save();
		// 保存后提示一次引用问题（不弹窗；同一个数量只提示一次，避免每次保存都刷屏）。
		int compositeIssues = RefreshCompositeReferenceIssues();
		if (compositeIssues > 0 && compositeIssues != _compositeIssueWarnCount)
		{
			_compositeIssueWarnCount = compositeIssues;
			DebugLog.Warn($"[COMC] 有 {compositeIssues} 处组合控件引用问题（项目 → 修复组合控件引用…）。");
		}
		(GetService<IImGuiSystem>() as ImGuiSystem)?.SaveIniFile();
		DebugLog.Info($"[工程] 已保存：{project.RootPath}（场景 {sceneCount} 个，含布局 {LayoutFilePath}）");
	}

	private static IDictionary<string, JsonElement?> ReadScriptFields(SceneComponentData comp)
	{
		Dictionary<string, JsonElement?> result = new Dictionary<string, JsonElement?>();
		if (comp != null && comp.Properties.TryGetValue("ScriptFields", out var el) && el.HasValue)
		{
			JsonElement fields = el.GetValueOrDefault();
			if (fields.ValueKind == JsonValueKind.Object)
			{
				foreach (JsonProperty p in fields.EnumerateObject())
				{
					result[p.Name] = p.Value.Clone();
				}
			}
		}
		return result;
	}

	private static FieldInfo? ResolveScriptField(string scriptTypeFullName, string fieldName)
	{
		Type type = Scripts.BehaviourTypes.FirstOrDefault((Type t) => t.FullName == scriptTypeFullName);
		return (type != null) ? ScriptFieldReflection.GetFields(type).FirstOrDefault((FieldInfo f) => f.Name == fieldName) : null;
	}

	public object? GetScriptFieldValue(Guid nodeGuid, string scriptTypeFullName, string fieldName)
	{
		SceneComponentData comp = FindComponentData(nodeGuid, "StoneEngine.Script.API.ScriptComponent");
		FieldInfo field = ResolveScriptField(scriptTypeFullName, fieldName);
		if (comp == null || field == null)
		{
			return null;
		}
		JsonElement? el;
		return ReadScriptFields(comp).TryGetValue(fieldName, out el) ? SceneAssetSerializer.ValueToClr(el, field.FieldType) : null;
	}

	public void SetScriptFieldValue(Guid nodeGuid, string scriptTypeFullName, string fieldName, object? value)
	{
		FieldInfo field = ResolveScriptField(scriptTypeFullName, fieldName);
		if (field == null)
		{
			return;
		}
		object old = GetScriptFieldValue(nodeGuid, scriptTypeFullName, fieldName);
		if (!object.Equals(old, value))
		{
			Commands.Execute(new ChangePropertyCommand("脚本字段." + fieldName, old, value, (object? v) =>
			{
				ApplyScriptFieldSilent(nodeGuid, scriptTypeFullName, fieldName, field, v);
			}));
		}
	}

	private void ApplyScriptFieldSilent(Guid nodeGuid, string scriptTypeFullName, string fieldName, FieldInfo field, object? value)
	{
		SceneComponentData comp = FindComponentData(nodeGuid, "StoneEngine.Script.API.ScriptComponent");
		if (comp == null)
		{
			return;
		}
		IDictionary<string, JsonElement?> dict = ReadScriptFields(comp);
		JsonElement? el = SceneAssetSerializer.ValueToJson(value, field.FieldType);
		if (!el.HasValue)
		{
			dict.Remove(fieldName);
		}
		else
		{
			dict[fieldName] = el;
		}
		if (dict.Count == 0)
		{
			comp.Properties.Remove("ScriptFields");
		}
		else
		{
			comp.Properties["ScriptFields"] = JsonSerializer.SerializeToElement(dict);
		}
		Workspace?.MarkDirty(ActiveSceneNode);
		if (!IsPlaying)
		{
			return;
		}
		Node liveNode = FindLiveNode(nodeGuid);
		if (liveNode == null || !Scripts.TryGetBehaviour(scriptTypeFullName, liveNode, out ScriptBehaviour instance) || instance == null)
		{
			return;
		}
		try
		{
			field.SetValue(instance, value);
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[脚本] 运行中字段回填失败《" + fieldName + "》：" + ex.Message);
		}
	}

	/// <summary>新建脚本时的脚本种类（决定生成的基类、生命周期与是否需要挂载节点）。</summary>
	public enum ScriptCreationKind
	{
		/// <summary>行为脚本（<c>ScriptBehaviour</c>）：必须用 ScriptComponent 挂到场景节点才会实例化。</summary>
		Behaviour = 0,

		/// <summary>全局脚本（<c>Script</c>）：由 ScriptHost 自动实例化并驱动，不需要节点；可直接订阅 GUI 事件。</summary>
		Global = 1,
	}

	/// <summary>创建脚本源文件；<paramref name="kind"/> 选择生成行为脚本还是全局脚本模板。</summary>
	public bool CreateScriptFile(string className, ScriptCreationKind kind = ScriptCreationKind.Behaviour)
	{
		if (RejectWriteDuringPlay("新建脚本文件"))
		{
			return false;
		}
		EditorProject project = Project;
		if (project == null)
		{
			return false;
		}
		className = className?.Trim() ?? string.Empty;
		if (string.IsNullOrEmpty(className) || !IsValidIdentifier(className))
		{
			DebugLog.Warn("[脚本] 类名「" + className + "」非法（需为合法 C# 标识符）");
			return false;
		}
		string dir = project.ScriptsDir;
		Directory.CreateDirectory(dir);
		string path = Path.Combine(dir, className + ".cs");
		if (File.Exists(path))
		{
			DebugLog.Warn("[脚本] Scripts\\" + className + ".cs 已存在");
			return false;
		}
		File.WriteAllText(path, BuildScriptTemplate(project.Name, className, kind));
		DebugLog.Info("[脚本] 已创建 Scripts\\" + className + ".cs（"
			+ (kind == ScriptCreationKind.Global ? "全局脚本" : "行为脚本") + "），正在重新加载脚本…");
		Scripts.Reload();
		return true;
	}

	public string EnsureScriptProjectFile()
	{
		EditorProject project = Project;
		if (project == null)
		{
			return string.Empty;
		}
		string safe = SanitizeFileName(project.Name);
		Directory.CreateDirectory(project.CSharpProjectDir);
		string projPath = Path.Combine(project.CSharpProjectDir, safe + ".Scripts.csproj");
		string expected = BuildScriptProjectTemplate(safe);
		if (!File.Exists(projPath))
		{
			File.WriteAllText(projPath, expected);
			DebugLog.Info("[脚本] 已生成脚本工程文件 " + safe + ".Scripts.csproj");
		}
		try
		{
			string current = File.ReadAllText(projPath);
			if (!string.Equals(NormalizeForCompare(current), NormalizeForCompare(expected), StringComparison.Ordinal))
			{
				File.WriteAllText(projPath, expected);
				DebugLog.Info("[脚本] 脚本工程文件已升级到当前模板：" + safe + ".Scripts.csproj（引擎引用列表或目标框架已变化）。若你在其中加过自定义内容，请用版本管理回溯。");
			}
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[脚本] 检查脚本工程文件是否需要升级时失败（保留原文件）：" + ex.Message);
		}
		string slnxPath = Path.Combine(project.CSharpProjectDir, safe + ".Scripts.slnx");
		string slnx = "<Solution>\n  <Project Path=\"" + safe + ".Scripts.csproj\" />\n</Solution>\n";
		if (!File.Exists(slnxPath) || !string.Equals(NormalizeForCompare(File.ReadAllText(slnxPath)), NormalizeForCompare(slnx), StringComparison.Ordinal))
			File.WriteAllText(slnxPath, slnx);
		return projPath;
	}

	private static string NormalizeForCompare(string xml)
	{
		if (string.IsNullOrEmpty(xml))
		{
			return string.Empty;
		}
		return string.Join("\n", from l in xml.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
			select l.TrimEnd() into l
			where l.Trim().Length > 0
			select l);
	}

	public void OpenInVisualStudioCode()
	{
		EditorProject project = Project;
		if (project != null)
		{
			EnsureScriptProjectFile();
			LaunchExternal("code", "\"" + project.CSharpProjectDir + "\"");
		}
	}

	public void OpenInVisualStudio()
	{
		EditorProject project = Project;
		if (project != null)
		{
			string proj = EnsureScriptProjectFile();
			LaunchExternal("devenv", "\"" + proj + "\"");
		}
	}

	private static void LaunchExternal(string exe, string args)
	{
		try
		{
			Process.Start(new ProcessStartInfo(exe, args)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			DebugLog.Error("[脚本] 无法启动 " + exe + "：" + ex.Message);
		}
	}

	private static bool IsValidIdentifier(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return false;
		}
		for (int i = 0; i < name.Length; i++)
		{
			char c = name[i];
			bool num;
			if (i != 0)
			{
				if (char.IsLetterOrDigit(c))
				{
					continue;
				}
				num = c == '_';
			}
			else
			{
				if (char.IsLetter(c))
				{
					continue;
				}
				num = c == '_';
			}
			if (!num)
			{
				return false;
			}
		}
		return true;
	}

	private static string SanitizeFileName(string name)
	{
		char[] invalidFileNameChars = Path.GetInvalidFileNameChars();
		foreach (char c in invalidFileNameChars)
		{
			name = name.Replace(c, '_');
		}
		return string.IsNullOrEmpty(name) ? "Project" : name;
	}

	private static string BuildScriptTemplate(string projectName, string className,
		ScriptCreationKind kind = ScriptCreationKind.Behaviour)
	{
		string ns = SanitizeIdentifier(projectName);
		if (kind == ScriptCreationKind.Global)
		{
			return $"using StoneEngine.Core;\nusing StoneEngine.Script.API;\nusing System;\n\nnamespace {ns}.Scripts;\n\n/// <summary>全局脚本（由 ScriptHost 自动实例化并驱动，不需要挂载到节点）。保存后自动热重载。</summary>\npublic sealed class {className} : Script\n{{\n    /// <summary>首次创建（上下文注入后）调用。</summary>\n    protected override void OnCreate()\n    {{\n    }}\n\n    /// <summary>每帧更新（<paramref name=\"deltaTime\"/> 为帧间隔秒数）。</summary>\n    protected override void OnUpdate(float deltaTime)\n    {{\n    }}\n\n    /// <summary>活动场景切换时调用。</summary>\n    protected override void OnSceneActivated()\n    {{\n    }}\n\n    /// <summary>销毁（热重载前 / 引擎退出）时调用。</summary>\n    protected override void OnDestroy()\n    {{\n    }}\n\n    /// <summary>可被 GUI 控件事件 / 动画事件 / Timer 订阅的回调示例（在编辑器事件下拉里可见）。</summary>\n    [EventCallback(Label = \"示例回调\", Description = \"全局脚本无需挂载节点即可被事件调用\")]\n    public void OnUiEvent()\n    {{\n        // 静态全局对象：ScriptGlobals.CurrentGame / ScriptGlobals.ActiveScene\n        // 本实例上下文：GameHost / CurrentScene（激活期快照）\n        DebugLog.Log(LogLevel.Info, \"全局脚本回调已执行\");\n    }}\n}}\n";
		}
		return $"using StoneEngine.Script;\nusing StoneEngine.Script.API;\nusing System;\n\nnamespace {ns}.Scripts;\n\n/// <summary>行为脚本（挂载到节点的游戏逻辑）。保存后自动热重载。</summary>\npublic sealed class {className} : ScriptBehaviour\n{{\n    [ScriptField] public float Speed = 1f;\n\n    /// <summary>首次创建（挂载成功、上下文注入后）调用。</summary>\n    public override void OnCreate()\n    {{\n    }}\n\n    /// <summary>每帧更新（<paramref name=\"deltaTime\"/> 为帧间隔秒数）。</summary>\n    public override void OnUpdate(float deltaTime)\n    {{\n    }}\n\n    /// <summary>销毁（热重载前 / 行为桥移除 / 引擎退出）时调用。</summary>\n    public override void OnDestroy()\n    {{\n    }}\n}}\n";
	}

	private static string BuildScriptProjectTemplate(string safeName)
	{
		return "<Project Sdk=\"Microsoft.NET.Sdk\">\n\n  <PropertyGroup>\n    <TargetFramework>net8.0-windows</TargetFramework>\n    <ImplicitUsings>enable</ImplicitUsings>\n    <Nullable>enable</Nullable>\n    <RootNamespace>" + safeName + ".Scripts</RootNamespace>\n    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>\n  </PropertyGroup>\n\n  <ItemGroup>\n    <Compile Include=\"Scripts\\**\\*.cs\" />\n  </ItemGroup>\n\n  <ItemGroup>\n    <!-- 与运行期 Roslyn 编译同源：脚本可直接使用真实引擎类型（Node / Scene / Component / …） -->\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Core\\StoneEngine.Core.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Utils\\StoneEngine.Utils.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine\\StoneEngine.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Rendering\\StoneEngine.Rendering.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Resources\\StoneEngine.Resources.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Animation\\StoneEngine.Animation.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Physics\\StoneEngine.Physics.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Tilemap\\StoneEngine.Tilemap.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Triggers\\StoneEngine.Triggers.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Audio\\StoneEngine.Audio.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.GUI\\StoneEngine.GUI.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Particles\\StoneEngine.Particles.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Save\\StoneEngine.Save.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <!-- 门面程序集（SE / ScriptBehaviour 等兼容层） -->\n    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\src\\Engine\\StoneEngine.Script\\StoneEngine.Script.csproj\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n    <!-- 故意不引用：SceneAssets（编辑器装配，.Script 已依赖它，成环）/ Editor / ImGui / Runtime -->\n  </ItemGroup>\n\n</Project>\n";
	}

	private static string SanitizeIdentifier(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return "Project";
		}
		StringBuilder sb = new StringBuilder();
		for (int i = 0; i < name.Length; i++)
		{
			char c = name[i];
			StringBuilder stringBuilder = sb;
			char value;
			if (i != 0)
			{
				value = ((char.IsLetterOrDigit(c) || c == '_') ? c : '_');
			}
			else
			{
				value = (char.IsLetter(c) ? c : '_');
			}
			stringBuilder.Append(value);
		}
		return (sb.Length == 0) ? "Project" : sb.ToString();
	}

	public void OpenSceneDialog()
	{
		using OpenFileDialog dlg = new OpenFileDialog
		{
			Title = "打开场景",
			Filter = "场景资产 (*.scene.json;*.json)|*.scene.json;*.json|所有文件 (*.*)|*.*"
		};
		if (dlg.ShowDialog() == DialogResult.OK)
		{
			OpenScene(dlg.FileName);
		}
	}

	/// <summary>
	/// 打开场景（<b>开标签，绝不替换既有标签</b>）。
	/// <para>
	/// <paramref name="guardUnsaved"/> 仅为调用点兼容而保留：标签模型下"打开"不会再丢任何改动，
	/// 因此不再需要"先保存/丢弃"的确认（旧的整树替换语义已删除）。
	/// </para>
	/// </summary>
	public void OpenScene(string path, bool guardUnsaved = true)
	{
		SceneTab? tab = OpenSceneTab(path, focus: true);
		if (tab == null)
		{
			System.Windows.Forms.MessageBox.Show("打开场景失败：路径无效。", "StoneEngine Editor",
				MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
		else if (tab.LoadState == TabLoadState.Error)
		{
			System.Windows.Forms.MessageBox.Show("打开场景失败：" + tab.LoadError, "StoneEngine Editor",
				MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
	}

	public void SaveScene(SceneGraphNode? target = null)
	{
		if (RejectWriteDuringPlay("保存场景"))
		{
			return;
		}
		// 模板标签保存 .sntpl（而不是场景 JSON）：走模板专属路径
		// ★ 外部改动 + 本地未保存：覆盖是破坏性操作，必须显式确认（保存全部会直接跳过这类标签）
		if (ActiveTab is { ExternalChangeDetected: true } conflictedTab)
		{
			bool overwrite = ExternalConflictSaveOverride?.Invoke(conflictedTab.Title)
				?? System.Windows.Forms.MessageBox.Show(
					$"《{conflictedTab.Title}》的磁盘文件已被外部修改，而当前标签有未保存改动。\n\n" +
					"继续保存会<b>覆盖外部内容</b>。是否覆盖？",
					"外部修改冲突", System.Windows.Forms.MessageBoxButtons.YesNo,
					System.Windows.Forms.MessageBoxIcon.Warning) == System.Windows.Forms.DialogResult.Yes;
			if (!overwrite)
			{
				ShowToast("已取消保存（保留外部文件与本地改动）", 4f);
				return;
			}
		}
		if (ActiveTab is { Kind: TabKind.Template } templateTab)
		{
			SaveTemplateTab(templateTab);
			return;
		}
		SceneWorkspace ws = Workspace;
		if (ws == null)
		{
			return;
		}
		SceneGraphNode node = target ?? ws.ActiveNode;
		if (node != null)
		{
			if (node.FilePath == null || node.IsMissing)
			{
				SaveSceneAs(node);
			}
			else if (ws.SaveNode(node))
			{
				UpdateProjectSceneList(node.FilePath);
				// 同一文件可能被别的标签当子场景/独立标签持有 ⇒ 让它们切回时从磁盘刷新
				MarkTabsContainingPathStale(node.FilePath, ActiveTab);
				if (ActiveTab != null) ClearExternalConflict(ActiveTab);
			}
		}
	}

	public void SaveSceneAs(SceneGraphNode? target = null)
	{
		if (RejectWriteDuringPlay("另存场景"))
		{
			return;
		}
		SceneWorkspace ws = Workspace;
		if (ws == null)
		{
			return;
		}
		SceneGraphNode node = target ?? ws.ActiveNode;
		if (node == null)
		{
			return;
		}
		using SaveFileDialog dlg = new SaveFileDialog
		{
			Title = "另存场景",
			Filter = "场景资产 (*.scene.json)|*.scene.json",
			FileName = (node.Document.Name ?? "scene") + ".scene.json",
			OverwritePrompt = true
		};
		if (dlg.ShowDialog() == DialogResult.OK)
		{
			string written = ws.SaveNodeAs(node, dlg.FileName);
			UpdateProjectSceneList(written);
			DebugLog.Info("[场景] 已另存为：" + written);
		}
	}

	public bool RenameScene(SceneGraphNode? node, string newName)
	{
		if (RejectWriteDuringPlay("重命名场景文件"))
		{
			return false;
		}
		SceneWorkspace ws = Workspace;
		if (ws == null || node == null)
		{
			return false;
		}
		newName = (newName ?? string.Empty).Trim();
		if (newName.Length == 0)
		{
			DebugLog.Warn("[场景] 重命名失败：名称不能为空");
			return false;
		}
		if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
		{
			DebugLog.Warn("[场景] 重命名失败：名称含非法文件名字符（" + newName + "）");
			return false;
		}
		string oldPath = node.FilePath;
		if (string.Equals(newName, node.DisplayName ?? node.Document.Name, StringComparison.Ordinal) && string.IsNullOrEmpty(oldPath))
		{
			return false;
		}
		if (node.Reference != null)
		{
			node.Reference.Name = newName;
			if (node.Parent != null)
			{
				ws.MarkDirty(node.Parent);
			}
		}
		node.Document.Name = newName;
		ws.MarkDirty(node);
		if (string.IsNullOrEmpty(oldPath))
		{
			DebugLog.Info("[场景] 已重命名为「" + newName + "」（该场景尚未落盘，仅改了显示名）");
			return true;
		}
		string dir = Path.GetDirectoryName(oldPath) ?? string.Empty;
		string newPath = Path.Combine(dir, newName + ".scene.json");
		if (string.Equals(newPath, oldPath, StringComparison.OrdinalIgnoreCase))
		{
			SyncProjectAndLog(node, newName, oldPath, oldPath, unchangedPath: true);
			return true;
		}
		if (File.Exists(newPath))
		{
			DebugLog.Warn("[场景] 重命名失败：目标文件已存在（" + newPath + "）");
			return false;
		}
		ws.SaveNodeAs(node, newPath);
		if (File.Exists(oldPath) && ws.Graph.EnumeratePreOrder().Any((SceneGraphNode n) => n != node && string.Equals(n.FilePath, oldPath, StringComparison.OrdinalIgnoreCase)))
		{
			DebugLog.Warn("[场景] 「" + newName + "」已写为新文件，但旧文件仍被其它场景引用，故保留：" + oldPath);
		}
		else if (File.Exists(oldPath))
		{
			try
			{
				File.Delete(oldPath);
			}
			catch (Exception ex)
			{
				DebugLog.Warn("[场景] 旧文件删除失败（可手动清理）：" + ex.Message);
			}
		}
		SyncProjectAndLog(node, newName, oldPath, newPath, unchangedPath: false);
		RetargetAfterSceneRename(oldPath, newPath);
		return true;
	}

	/// <summary>
	/// 场景文件重命名后的"外部引用迁移"：入口配置、标签绑定、工程场景树必须一起跟着走。
	/// <para>
	/// 漏掉任何一处都会留下"影子场景"：<c>EntryScene</c> 还指向旧路径 → 工程场景面板多出一条
	/// "文件缺失"的旧条目（用户看到的就是"重命名后凭空多了一个场景"）；
	/// 标签 <c>CanonicalPath</c> 还指向已删除的旧文件 → 标题不变，且后续保存会按旧路径
	/// 把旧文件重新写出来。
	/// </para>
	/// <para>
	/// 与"另存为"的区别：另存为是<b>新建副本</b>，不自动改启动配置；重命名是<b>同一文件的移动</b>，
	/// 所有指向它的引用都必须跟随。
	/// </para>
	/// </summary>
	private void RetargetAfterSceneRename(string oldPath, string newPath)
	{
		string oldFull = Path.GetFullPath(oldPath);
		string newFull = Path.GetFullPath(newPath);

		// ① 标签路径重绑：标题与 CanonicalPath 一起更新（Id 保持不变，标签不重建、不丢撤销栈）。
		//    只重绑"确实指向旧文件"的标签，避免误伤同名路径的其它工作区。
		foreach (SceneTab tab in _tabs)
		{
			if (tab.CanonicalPath == null) continue;
			if (!string.Equals(Path.GetFullPath(tab.CanonicalPath), oldFull, StringComparison.OrdinalIgnoreCase)) continue;
			tab.RebindPath(newFull);
		}

		// ② 入口场景配置跟随（EntryScene 与 Project.Scenes 同一约定：相对 ScenesDir 的路径）。
		if (Project != null && !string.IsNullOrWhiteSpace(Project.EntryScene))
		{
			string entryRel = Project.EntryScene.Replace('\\', Path.DirectorySeparatorChar)
											   .Replace('/', Path.DirectorySeparatorChar);
			string entryFull = Path.GetFullPath(Path.Combine(Project.ScenesDir, entryRel));
			if (string.Equals(entryFull, oldFull, StringComparison.OrdinalIgnoreCase))
			{
				Project.EntryScene = Path.GetRelativePath(Project.ScenesDir, newFull).Replace('\\', '/');
				Project.Save();
				DebugLog.Info("[场景] 入口场景已跟随重命名 → " + Project.EntryScene);
			}
		}

		// ③ 工程清单兜底：路径写法差异（历史工程可能存 "./X" 或反斜杠）会让 SyncProjectAndLog 的
		//    Remove 未命中，这里按"解析后的绝对路径"再清一遍，避免残留条目继续显示为"文件缺失"。
		if (Project != null)
		{
			bool removed = false;
			for (int i = Project.Scenes.Count - 1; i >= 0; i--)
			{
				string rel = Project.Scenes[i] ?? string.Empty;
				string abs;
				try
				{
					abs = Path.GetFullPath(Path.Combine(Project.ScenesDir,
						rel.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
				}
				catch { continue; }
				if (!string.Equals(abs, oldFull, StringComparison.OrdinalIgnoreCase)) continue;
				Project.Scenes.RemoveAt(i);
				removed = true;
			}
			if (removed)
			{
				Project.Save();
				DebugLog.Info("[场景] 工程清单已清理旧路径条目：" + oldFull);
			}
		}

		// ④ 工程场景树重算：否则"文件缺失"的影子条目会一直挂到下次手动刷新。
		RefreshProjectScenes();
	}

	private void SyncProjectAndLog(SceneGraphNode node, string newName, string oldPath, string newPath, bool unchangedPath)
	{
		if (Project != null)
		{
			string oldRel = Path.GetRelativePath(Project.ScenesDir, oldPath).Replace('\\', '/');
			if (Project.Scenes.Remove(oldRel))
			{
				Project.Save();
			}
		}
		if (!unchangedPath)
		{
			UpdateProjectSceneList(newPath);
		}
		DebugLog.Info(unchangedPath ? ("[场景] 已重命名为「" + newName + "」（文件路径未变）") : $"[场景] 已重命名为「{newName}」：{oldPath} → {newPath}");
	}

	public Scene? FindLiveScene(SceneGraphNode? node)
	{
		if (!IsPlaying || _playBuild == null || _playGraph == null || node == null)
		{
			return null;
		}
		Guid guid = node.Document.Guid;
		SceneGraphNode cloned = _playGraph.EnumeratePreOrder().FirstOrDefault((SceneGraphNode n) => n.Document.Guid == guid);
		return (cloned != null) ? _playBuild.FindScene(cloned) : null;
	}

	public bool SetSceneFrozen(SceneGraphNode? node, bool frozen)
	{
		Scene scene = FindLiveScene(node);
		if (scene == null)
		{
			DebugLog.Warn("[场景] 冻结/解冻只作用于<b>运行中的场景实例</b> —— 请先按 F6 进入视口预览");
			return false;
		}
		if (frozen)
		{
			scene.Freeze();
		}
		else
		{
			scene.Unfreeze();
		}
		DebugLog.Info("[场景] 《" + node.PathLabel + "》已" + (frozen ? "冻结" : "解冻") + "（运行中立即生效：不更新但仍参与显示，递归到子场景）");
		return true;
	}

	public bool? IsSceneFrozen(SceneGraphNode? node)
	{
		return (!IsPlaying) ? ((bool?)null) : FindLiveScene(node)?.IsFreeze;
	}

	public void SetSceneUsePhysics(SceneGraphNode? node, bool enabled)
	{
		if (node != null && node.Document.UsePhysics != enabled)
		{
			node.Document.UsePhysics = enabled;
			Workspace?.MarkDirty(node);
			DebugLog.Info("[场景] 《" + node.PathLabel + "》物理" + (enabled ? "启用" : "禁用") + (node.IsRoot ? "（装载后应用）" : "（已写入，但仅根场景的开关生效）"));
		}
	}

	public void SetSceneTimeScale(SceneGraphNode? node, float value)
	{
		if (node == null)
		{
			return;
		}
		if (value < 0f)
		{
			value = 0f;
		}
		if (!(Math.Abs(node.Document.TimeScale - value) < 0.0001f))
		{
			node.Document.TimeScale = value;
			Workspace?.MarkDirty(node);
			Scene live = FindLiveScene(node);
			if (live != null)
			{
				live.TimeScale = value;
			}
			DebugLog.Info($"[场景] 《{node.PathLabel}》时间缩放 = {value:0.###}" + ((live != null) ? "（已立即应用）" : "（装载后生效）"));
		}
	}

	public int SaveAllScenes()
	{
		if (RejectWriteDuringPlay("保存场景"))
		{
			return 0;
		}
		// ★ 跨标签保存：旧实现只保存活动工作区，标签化后其余标签的改动会被静默遗忘。
		int saved = 0;
		var savedWorkspaces = new HashSet<SceneWorkspace>();
		foreach (SceneTab tab in _tabs.ToList())
		{
			if (tab.Workspace == null) continue;
			// 共享子场景视图与父标签是同一工作区：只保存一次
			if (!savedWorkspaces.Add(tab.Workspace)) continue;
			if (tab.Kind == TabKind.Template)
			{
				if (tab.IsDirty) SaveTemplateTab(tab);
				continue;
			}
			if (tab.ExternalChangeDetected)
			{
				DebugLog.Warn("[场景] 跳过保存（磁盘已被外部修改，需显式确认覆盖）：" + tab.Title);
				continue;
			}
			// 记录本标签将要落盘的场景路径：保存后让"其它持有同一文件的标签"待刷新
			var savingPaths = tab.Workspace.EnumerateDirty()
				.Select(n => n.FilePath).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
			int tabSaved = tab.Workspace.SaveAll();
			foreach (string path in savingPaths) MarkTabsContainingPathStale(path, tab);
			ClearExternalConflict(tab);
			saved += tabSaved;
			foreach (SceneGraphNode node in tab.Workspace.EnumerateDirty())
			{
				DebugLog.Warn("[场景] 《" + node.PathLabel + "》（标签《" + tab.Title + "》）尚无磁盘路径，未保存（请先对该场景「另存为」）");
			}
			if (tabSaved > 0)
			{
				DebugLog.Info($"[场景] 标签《{tab.Title}》保存 {tabSaved} 个场景");
			}
		}
		return saved;
	}

	private void UpdateProjectSceneList(string path)
	{
		if (Project != null)
		{
			string rel = Path.GetRelativePath(Project.ScenesDir, path).Replace('\\', '/');
			if (!Project.Scenes.Contains(rel))
			{
				Project.Scenes.Add(rel);
			}
			Project.Save();
		}
	}

	public void RefreshCatalog()
	{
		if (Project == null)
		{
			return;
		}
		try
		{
			ShaderLibrary.SetSearchRoots(Project.ContentDir, Path.Combine(AppContext.BaseDirectory, "Content"));
			// ★ 模板装载源（编辑器侧）：文件实现，能吃磁盘最新内容。
			//   与 Player 的 ResourceNodeTemplateSource 之间只靠"资产名"对齐。
			SceneAssetSerializer.TemplateSource = new FileNodeTemplateSource(Project.ContentDir);
			Catalog.Load(Project);
			Catalog.RegisterAll(GetService<IResourceManager>());
			Catalog.WriteManifest();
			AudioSource.ClipUriResolver = (string name) => Catalog.Find(name)?.Uri;
			RefreshProjectScenes();
			GuiThemes.ResetCache();
			// GUI 资产文本缓存失效：新场景/预览必须读到磁盘最新内容（否则新控件"消失"）。
			IResourceManager? cacheManager = GetService<IResourceManager>();
			if (cacheManager != null)
			{
				foreach (var guiAsset in Catalog.GuiFiles) cacheManager.Invalidate(guiAsset.Name);
				foreach (var compositeAsset in Catalog.CompositeControls) cacheManager.Invalidate(compositeAsset.Name);
			}
			RefreshCompositeControls();
			// 目录变了 → 引用问题数跟着刷新（菜单项角标/保存提示读这个缓存，避免每帧扫描）。
			RefreshCompositeReferenceIssues();
		}
		catch (Exception ex)
		{
			Debug.WriteLine("[Editor] 资产目录刷新失败：" + ex.Message);
		}
	}

	public void ImportAssets(IEnumerable<string> files, string? subDir = null)
	{
		if (RejectWriteDuringPlay("导入资产"))
		{
			return;
		}
		if (Project == null)
		{
			return;
		}
		int imported = 0;
		foreach (string file in files)
		{
			if (AssetImporter.Import(Project, file, subDir) != null)
			{
				imported++;
			}
		}
		if (imported > 0)
		{
			RefreshCatalog();
			ReloadScene();
		}
	}

	public void DeleteAsset(string? relativePath)
	{
		if (RejectWriteDuringPlay("删除资产"))
		{
			return;
		}
		if (Project == null || string.IsNullOrEmpty(relativePath))
		{
			return;
		}
		try
		{
			string abs = Path.Combine(Project.ContentDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
			if (File.Exists(abs))
			{
				File.Delete(abs);
			}
			RefreshCatalog();
			ReloadScene();
		}
		catch (Exception ex)
		{
			System.Windows.Forms.MessageBox.Show("删除资产失败：" + ex.Message);
		}
	}

	// ==================== 运行时退出（IGameHost.RequestExit 的宿主侧）====================

	/// <summary>
	/// 成对设置底层写盘闸门（场景 + 工程）。进入预览时打开，结束时关闭。
	/// <para>与 <see cref="RejectWriteDuringPlay"/> 是两层：上层给用户反馈，底层保证
	/// 即使某个面板绕过上层直调 <c>Save/SaveAll/SaveNode</c> 也不会落盘。</para>
	/// </summary>
	private static void SetPlayWriteBlock(bool blocked)
	{
		SceneWorkspace.WritesBlocked = blocked;
		EditorProject.WritesBlocked = blocked;
		// ★ 内存层也锁：运行期任何改动都不得被标成"设计态已修改"，
		//   否则停止运行时 ReloadScene 会从（被污染的）文档把运行时值重建回来。
		SceneWorkspace.EditsBlocked = blocked;
	}

	/// <summary>
	/// <b>预览运行期写盘守卫</b>：运行期的一切改动都是临时的，禁止落盘。
	/// 返回 <c>true</c> 表示已拒绝（调用方必须立即返回）。
	/// <para>覆盖范围：场景 / 工程 / 画布 / 瓦片 / 资产删除。遮罩上的"不写盘"文案以此为准绳，
	/// 新增写盘入口时<b>必须</b>先调本方法，否则遮罩会撒谎。</para>
	/// </summary>
	private bool RejectWriteDuringPlay(string action)
	{
		if (!IsPlaying)
		{
			return false;
		}
		DebugLog.Warn("[运行时] 预览运行中已忽略写盘：" + action + "（改动仅存内存，F6 结束后丢弃）");
		ShowToast("运行时预览：已忽略「" + action + "」，改动不会写入磁盘", 3.5f);
		return true;
	}

	/// <summary>
	/// 拦截游戏逻辑的退出请求：视口预览期间只结束本次运行，<b>绝不退出编辑器进程</b>。
	/// <para>非预览态返回 <c>false</c>，交回引擎默认行为（真正退出）。</para>
	/// </summary>
	protected override bool TryRequestExit(GameExitReason reason)
	{
		if (!IsPlaying)
		{
			// ★ 编辑器进程内，<b>任何</b>"游戏退出"请求都不该杀进程：
			//   来源可能是脚本误调、也可能是非播放态下控件事件外泄（EXIT 按钮）。
			//   编辑器自身的"退出"菜单走 <see cref="Game.Exit"/> 直调，不经过这里。
			DebugLog.Warn("[运行时] 非播放态收到退出请求（" + reason + "）—— 已忽略，编辑器继续运行。");
			ShowToast("已忽略退出请求：编辑器不会因游戏逻辑退出", 3.5f);
			return true;
		}
		if (!_stopPlayRequested)
		{
			_stopPlayRequested = true;
			_stopPlayRequestReason = reason;
			DebugLog.Warn("[运行时] 游戏请求退出（" + reason + "）→ 结束视口预览，编辑器继续运行。");
			Console.WriteLine("[Runtime] exit requested (" + reason + ") -> stop play session, editor stays alive");
		}
		return true;
	}

	/// <summary>
	/// 帧末处理挂起的退出请求。★ 不能在 <see cref="TryRequestExit"/> 里直接
	/// <see cref="StopPlay"/>：调用点通常是脚本回调（场景 Update 遍历中），
	/// 就地销毁场景会破坏帧内迭代。
	/// </summary>
	private void ProcessPlayExitRequest()
	{
		if (!_stopPlayRequested)
		{
			return;
		}
		_stopPlayRequested = false;
		if (!IsPlaying)
		{
			return;
		}
		GameExitReason reason = _stopPlayRequestReason;
		StopPlay();
		ShowToast("游戏请求退出（" + reason + "）：已结束视口预览，编辑器未受影响。", 5f);
	}

	/// <summary>右上角浮窗提示（数秒后自动淡出）；文本同时写入控制台日志。</summary>
	public void ShowToast(string message, float seconds = 4f)
	{
		if (string.IsNullOrWhiteSpace(message))
		{
			return;
		}
		_toastText = message;
		_toastExpiresAtMs = Environment.TickCount64 + (long)(Math.Max(0.5f, seconds) * 1000f);
		DebugLog.Info("[提示] " + message);
	}

	/// <summary>右上角浮窗提示（数秒后自动淡出）。用前景 draw list 手绘：不受窗口层级/遮罩影响。</summary>
	private void DrawToast()
	{
		if (_toastText.Length == 0)
		{
			return;
		}
		long now = Environment.TickCount64;
		if (now >= _toastExpiresAtMs)
		{
			_toastText = string.Empty;
			return;
		}
		float remain = (_toastExpiresAtMs - now) / 1000f;
		float alpha = remain < 0.6f ? remain / 0.6f : 1f;
		System.Numerics.Vector2 textSize = ImGuiNET.ImGui.CalcTextSize(_toastText);
		System.Numerics.Vector2 display = ImGuiNET.ImGui.GetIO().DisplaySize;
		const float PadX = 14f;
		const float PadY = 10f;
		float toastWidth = textSize.X + PadX * 2f;
		// 水平居中（用户要求）：浮窗是"全局提示"，贴右上角会被检查器面板挤成角落消息。
		System.Numerics.Vector2 p0 = new System.Numerics.Vector2((display.X - toastWidth) * 0.5f, 64f);
		System.Numerics.Vector2 p1 = new System.Numerics.Vector2(p0.X + toastWidth, p0.Y + textSize.Y + PadY * 2f);
		ImGuiNET.ImDrawListPtr dl = ImGuiNET.ImGui.GetForegroundDrawList();
		dl.AddRectFilled(p0, p1,
			ImGuiNET.ImGui.GetColorU32(new System.Numerics.Vector4(0.12f, 0.12f, 0.12f, 0.90f * alpha)), 6f);
		dl.AddText(new System.Numerics.Vector2(p0.X + PadX, p0.Y + PadY),
			ImGuiNET.ImGui.GetColorU32(new System.Numerics.Vector4(0.96f, 0.94f, 0.88f, alpha)), _toastText);
	}

	/// <summary>
	/// <b>运行时遮罩</b>：视口以外全部压半透明灰，并在视口左上角标注"改动不写盘"。
	/// <para>绘制在前景 draw list：压在所有 ImGui 窗口（菜单/面板/工具栏/状态栏）之上；
	/// 但<b>不拦输入</b> —— 遮罩是"临时态告知"，不是禁用编辑（写盘由 <see cref="SetPlayWriteBlock"/> 兜底）。</para>
	/// <para>视口矩形取自 <see cref="ViewportScreenRect"/>（与输入分流同一份数据）；
	/// 面板停靠未选中/折叠导致矩形失效时退化为整屏遮罩，宁可多盖也不漏盖。</para>
	/// </summary>
	private void DrawRuntimeMask()
	{
		if (!IsPlaying)
		{
			return;
		}
		System.Numerics.Vector2 display = ImGuiNET.ImGui.GetIO().DisplaySize;
		if (display.X <= 0f || display.Y <= 0f)
		{
			return;
		}
		// ★ 菜单栏 / 下拉弹窗必须压在遮罩之上：
		//   ① 遮罩从菜单栏底边开始（菜单项永远不被半透明黑压住）；
		//   ② 任一 popup（菜单下拉 / 右键菜单 / 对话框）打开时整帧不画遮罩。
		//   遮罩只表达"改动是临时的"，不能把用户唯一能停止预览的菜单也压暗。
		if (ImGuiNET.ImGui.IsPopupOpen(string.Empty,
			ImGuiNET.ImGuiPopupFlags.AnyPopupId | ImGuiNET.ImGuiPopupFlags.AnyPopupLevel))
		{
			return;
		}
		float menuBottom = Math.Clamp((float)MenuBarHeight, 0f, display.Y);
		ImGuiNET.ImDrawListPtr dl = ImGuiNET.ImGui.GetForegroundDrawList();
		// ★ 必须用纯黑：ImGui 顶点色进 sRGB 目标会被线性化，(0.10,0.10,0.10) 实际显示成
		//   ~0.35 的中灰，叠加后反而把深色面板"提亮"（实测亮度 +31%/+62%）。纯黑 0 线性化后仍为 0，
		//   混合结果只会变暗，这才是"遮罩"的直觉语义。
		uint mask = ImGuiNET.ImGui.GetColorU32(new System.Numerics.Vector4(0f, 0f, 0f, 0.52f));
		Microsoft.Xna.Framework.Rectangle rect = ViewportScreenRect;
		float x0 = Math.Clamp((float)rect.Left, 0f, display.X);
		float y0 = Math.Clamp((float)rect.Top, 0f, display.Y);
		float x1 = Math.Clamp((float)rect.Right, 0f, display.X);
		float y1 = Math.Clamp((float)rect.Bottom, 0f, display.Y);
		bool hasViewport = rect.Width > 0 && rect.Height > 0 && x1 > x0 && y1 > y0;
		if (!hasViewport)
		{
			dl.AddRectFilled(new System.Numerics.Vector2(0f, menuBottom), display, mask);
			return;
		}
		if (y0 > menuBottom)
		{
			dl.AddRectFilled(new System.Numerics.Vector2(0f, menuBottom), new System.Numerics.Vector2(display.X, y0), mask);
		}
		if (y1 < display.Y)
		{
			dl.AddRectFilled(new System.Numerics.Vector2(0f, y1), new System.Numerics.Vector2(display.X, display.Y), mask);
		}
		// 左右两块从"菜单栏底边"开始，绝不覆盖菜单栏。
		float sideTop = Math.Max(menuBottom, Math.Min(y0, y1));
		float sideBottom = Math.Max(y1, sideTop);
		if (x0 > 0f && sideBottom > sideTop)
		{
			dl.AddRectFilled(new System.Numerics.Vector2(0f, sideTop), new System.Numerics.Vector2(x0, sideBottom), mask);
		}
		if (x1 < display.X && sideBottom > sideTop)
		{
			dl.AddRectFilled(new System.Numerics.Vector2(x1, sideTop), new System.Numerics.Vector2(display.X, sideBottom), mask);
		}
	}

	/// <summary>
	/// 运行时<b>视口边框 + 标签</b>。<b>必须由视口面板用自己的 draw list 调用</b>——
	/// 画在前景 draw list 会压住菜单下拉/弹窗：实测「运行」菜单项被橙线横穿（用户截图）。
	/// <para>遮罩（视口外区域）仍走前景，因为它要盖住所有面板；边框只强调视口，必须留在窗口层内。</para>
	/// </summary>
	internal void DrawViewportRuntimeFrame(ImGuiNET.ImDrawListPtr dl,
		System.Numerics.Vector2 p0, System.Numerics.Vector2 p1)
	{
		if (!IsPlaying)
		{
			return;
		}
		uint edge = ImGuiNET.ImGui.GetColorU32(new System.Numerics.Vector4(0.95f, 0.72f, 0.30f, 0.90f));
		dl.AddRect(p0, p1, edge, 0f, ImGuiNET.ImDrawFlags.None, 2f);

		const string Badge = "运行时预览";
		System.Numerics.Vector2 badgeSize = ImGuiNET.ImGui.CalcTextSize(Badge);
		System.Numerics.Vector2 bp0 = new System.Numerics.Vector2(p0.X + 12f, p0.Y + 12f);
		System.Numerics.Vector2 bp1 = new System.Numerics.Vector2(
			bp0.X + badgeSize.X + 20f, bp0.Y + badgeSize.Y + 12f);
		dl.AddRectFilled(bp0, bp1,
			ImGuiNET.ImGui.GetColorU32(new System.Numerics.Vector4(0f, 0f, 0f, 0.85f)), 6f);
		dl.AddText(new System.Numerics.Vector2(bp0.X + 10f, bp0.Y + 6f),
			ImGuiNET.ImGui.GetColorU32(new System.Numerics.Vector4(0.98f, 0.78f, 0.38f, 1f)), Badge);
	}

	public void TogglePlay()
	{
		if (IsPlaying)
		{
			StopPlay();
		}
		else
		{
			StartPlay();
		}
	}

	public void StartPlay()
	{
		if (IsPlaying || Workspace == null)
		{
			return;
		}
		// 预览态不编辑画布内容：先进后出会留下"左键归画布但场景已换"的悬空作用域。
		ExitCanvasContent(SceneViewport.CanvasScopeExitReason.PlayStarted);
		try
		{
			if (!ConfirmPreviewSave()) return;
			TryFlushForPreview();
			// ★ 与 F5 同源：只接受"全部场景都已落盘"的磁盘快照；失败直接中止并说明，
			//   不再回退内存深克隆（同一功能两条语义会让"预览能跑、打包跑不了"）。
			if (!TryBuildPreviewGraph(out SceneDocumentGraph? previewGraph, out string previewError))
			{
				ShowToast(previewError, 5f);
				DebugLog.Warn("[播放] 预览中止：" + previewError);
				return;
			}
			IsPlaying = true;
			// ★ 落盘闸门必须在 TryFlushForPreview 之后打开：那一步要把编辑态落盘，
			//   预览用磁盘快照（与 F5 同源）；从这一刻起所有写盘都是"运行期改动"，一律拒绝。
			SetPlayWriteBlock(true);
			if (TriggerSystem.Instance != null)
			{
				TriggerSystem.Instance.Enabled = true;
			}
			BeginPreviewEngineSettings();
			ShaderLibrary.Clear();
			SceneDocumentGraph playGraph = previewGraph!;
			_playBuild = new SceneGraphAssembler(Registry).Build(this, playGraph);
			_playGraph = playGraph;
			foreach (string warning in _playBuild.Warnings)
			{
				DebugLog.Warn(warning);
			}
			// ★ 会话独立场景栈：把 play 场景放进新栈并把 Scenes 指向它。
			//   编辑栈只冻结（Enabled=false）不退出 —— 播放结束原样恢复，不需要重建编辑场景。
			SceneManager editorStack = Scenes;
			_playSceneStack = new SceneManager(this);
			Components.Add(_playSceneStack);
			editorStack.Enabled = false;
			BindSceneStack(_playSceneStack);
			Scenes.Change(_playBuild.Root);
			InputPipeline.GetLayer<GamePlayerInputLayer>().Enabled = true;
		}
		catch (Exception exception)
		{
			IsPlaying = false;
			SetPlayWriteBlock(false);
			if (TriggerSystem.Instance != null)
			{
				TriggerSystem.Instance.Enabled = false;
			}
			EndPreviewEngineSettings();
			DisposePlaySceneStack();
			DebugLog.Error("[播放] 启动播放失败（已回退编辑模式）", exception);
		}
	}

	/// <summary>是否为 F6 预览执行过"会先保存"的提示（每个编辑会话一次）。</summary>
	private bool _playSaveNoticeShown;

	/// <summary>F6 预览提示的确认（自检可替换；null = 弹窗）。</summary>
	public Func<bool>? PlaySaveConfirmOverride { get; set; }

	/// <summary>F6 首次预览提示：预览会先把所有场景保存到磁盘（与 F5 同源）。</summary>
	private bool ConfirmPreviewSave()
	{
		if (_playSaveNoticeShown) return true;
		// 自检无交互：视为确认（真实用户仍会看到一次提示）
		if (IsSelfCheck)
		{
			_playSaveNoticeShown = true;
			return true;
		}
		bool ok = PlaySaveConfirmOverride?.Invoke() ?? System.Windows.Forms.MessageBox.Show(
			"视口预览（F6）会先把当前所有场景保存到磁盘，再以磁盘快照运行（与 F5 独立运行同源）。\n\n继续？",
			"预览会保存场景", System.Windows.Forms.MessageBoxButtons.OKCancel,
			System.Windows.Forms.MessageBoxIcon.Information) == System.Windows.Forms.DialogResult.OK;
		if (ok) _playSaveNoticeShown = true;
		return ok;
	}

	/// <summary>
	/// 构建预览用的磁盘快照图：工作区里每个场景都必须有磁盘路径且文件存在，装载失败即返回 false。
	/// <para>与 F5 的 <c>PrepareForRunSnapshot</c> 同一语义（P6 跨进程真相在磁盘）。</para>
	/// </summary>
	public bool TryBuildPreviewGraph(out SceneDocumentGraph? graph, out string error)
	{
		graph = null;
		error = string.Empty;
		SceneWorkspace? ws = Workspace;
		if (ws?.Root.FilePath == null)
		{
			error = "当前标签还没有磁盘场景文件（先「另存为」再预览）";
			return false;
		}
		foreach (SceneGraphNode node in ws.Graph.EnumeratePreOrder())
		{
			if (node.IsMissing || node.FilePath == null || !File.Exists(node.FilePath))
			{
				error = $"场景《{node.PathLabel}》尚未落盘或文件缺失，无法形成预览快照（先保存）";
				return false;
			}
		}
		try
		{
			graph = SceneWorkspace.Load(ws.Root.FilePath).Graph;
			return true;
		}
		catch (Exception ex)
		{
			error = "预览快照装载失败：" + ex.Message;
			return false;
		}
	}

	private void TryFlushForPreview()
	{
		try
		{
			_tileEdit?.EndStroke();
			// ★ GUI 会话也要落盘：F6 预览用磁盘资产（IResourceManager），不保存就会看到旧界面。
			if (_ui != null && !_ui.SaveGuiEditorsForPlay(out string guiError))
				DebugLog.Warn("[播放] 预览前 GUI 保存失败：" + guiError);
			SceneWorkspace ws = Workspace;
			if (ws != null)
			{
				foreach (SceneGraphNode node in ws.EnumerateDirty().ToList())
				{
					if (node.FilePath != null)
					{
						ws.SaveNode(node);
					}
					else
					{
						DebugLog.Warn("[播放] 场景《" + node.PathLabel + "》尚无磁盘路径，预览只能使用内存快照");
					}
				}
			}
			if (!FlushDirtyTileMaps(out string tileError) && !string.IsNullOrEmpty(tileError))
			{
				DebugLog.Warn("[播放] 预览前瓦片落盘失败：" + tileError);
			}
			RefreshCatalog();
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[播放] 预览前落盘失败（继续使用内存快照）：" + ex.Message);
		}
	}

	private static SceneDocumentGraph CloneGraph(SceneDocumentGraph graph)
	{
		return new SceneDocumentGraph(Clone(graph.Root), graph.Warnings);
		static SceneGraphNode Clone(SceneGraphNode node)
		{
			SceneSubSceneRef refCopy = ((node.Reference == null) ? null : new SceneSubSceneRef
			{
				Path = node.Reference.Path,
				Name = node.Reference.Name,
				Order = node.Reference.Order,
				Enabled = node.Reference.Enabled,
				DeclaresMainCamera = node.Reference.DeclaresMainCamera
			});
			SceneGraphNode copy = new SceneGraphNode(DocSnapshotCommand.Clone(node.Document), node.FilePath, refCopy, node.IsMissing, node.ReferencedPath);
			foreach (SceneGraphNode child in node.Children)
			{
				copy.AddChild(Clone(child));
			}
			return copy;
		}
	}

	public void StopPlay()
	{
		if (!IsPlaying)
		{
			return;
		}
		try
		{
			IsPlaying = false;
			SetPlayWriteBlock(false);
			if (TriggerSystem.Instance != null)
			{
				TriggerSystem.Instance.Enabled = false;
			}
			_playBuild = null;
			_playGraph = null;
			InputPipeline.GetLayer<GamePlayerInputLayer>().Enabled = false;
			EndPreviewEngineSettings();
			// ★ 只销毁会话栈并解绑；编辑栈从未被 Exit，恢复 Enabled 即可继续编辑。
			DisposePlaySceneStack();
			// ★ Play 场景必须被"真正销毁"（DestroyImmediately），不能用默认的 UnloadContent：
			//   UnloadContent 只卸场景级资源、不销毁节点树 ⇒ 组件不 Dispose ⇒ 行为桥不回调
			//   ScriptBehaviour.OnDestroy ⇒ 脚本在 OnCreate 里订阅的长生命周期事件（Game.Rendering 等）
			//   永久残留，每次 Play 泄漏一份（旧场景也留在 SceneManager 里）。
			ReloadScene(currentPolicy: UnloadPolicy.DestroyImmediately);
		}
		catch (Exception exception)
		{
			IsPlaying = false;
			DebugLog.Error("[播放] 停止播放失败", exception);
		}
	}

	/// <summary>
	/// 销毁运行会话的场景栈：解绑活跃栈 → 逐个 <see cref="UnloadPolicy.DestroyImmediately"/> 销毁会话场景
	/// → 从组件表移除并释放 → 重新启用编辑栈。
	/// <para>解绑必须<b>先于</b>销毁：物理/触发器/脚本要先收到"回到编辑栈"的通知，
	/// 否则它们会继续持有正在销毁的会话场景（访问已 Dispose 的节点）。</para>
	/// </summary>
	private void DisposePlaySceneStack()
	{
		SceneManager? stack = _playSceneStack;
		if (stack == null)
		{
			return;
		}
		_playSceneStack = null;
		BindSceneStack(null);
		foreach (Scene scene in stack.ToList())
		{
			try
			{
				scene.Exit(UnloadPolicy.DestroyImmediately);
			}
			catch (Exception ex)
			{
				DebugLog.Warn("[播放] 销毁会话场景失败：" + ex.Message);
			}
		}
		try
		{
			stack.ClearScenes();
			Components.Remove(stack);
			stack.Dispose();
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[播放] 会话场景栈清理失败：" + ex.Message);
		}
		// 解绑后 Scenes 已回默认栈：恢复驱动。
		Scenes.Enabled = true;
		// ★ 清空会话期排的延迟回调：它们捕获了已销毁的场景/节点，
		//   残留到下一轮播放或回到编辑模式就是幽灵行为（访问已 Dispose 节点直接抛）。
		GetService<IScriptSystem>()?.ClearDelayedCallbacks();
		// ★ 会话内控件可能把光标设成 Hand / 自定义形状（运行期真实交互），
		//   退出后没有任何控件再负责恢复 ⇒ 必须在这里兜底回箭头。
		ResetGuiCursor();
	}

	public void RunGame()
	{
		if (IsPlayBuilding)
		{
			DebugLog.Warn("[播放] 正在构建独立运行输出，忽略重复的 F5");
			return;
		}
		if (IsGameRunning)
		{
			StopGame();
		}
		if (!PrepareForRunSnapshot(out PlayBuildRequest request, out string error))
		{
			LastPlayError = error;
			DebugLog.Error("[播放] 无法运行：" + error);
			return;
		}
		LastPlayError = string.Empty;
		GameOutputDirectory = ((Project != null) ? PlayBuildPaths.ResolveOutputDirectory(Project.RootPath, Project.Name) : PlayBuildPaths.ResolvePlayRoot(Project?.RootPath ?? AppContext.BaseDirectory));
		IsPlayBuilding = true;
		CancellationToken token = (_playBuildCts = new CancellationTokenSource()).Token;
		_playBuildTask = Task.Run(() => PlayBuildService.Build(request, token));
		DebugLog.Info("[播放] 开始构建独立运行输出：" + GameOutputDirectory);
	}

	private bool PrepareForRunSnapshot(out PlayBuildRequest request, out string error)
	{
		request = null;
		error = string.Empty;
		EditorProject project = Project;
		SceneWorkspace workspace = Workspace;
		if (project == null)
		{
			error = "未打开工程。";
			return false;
		}
		if (workspace == null)
		{
			error = "未打开场景。";
			return false;
		}
		_tileEdit?.EndStroke();
		string entryRelative = PlayBuildPlanner.ResolveEntrySceneRelative(project, out error);
		if (!string.IsNullOrEmpty(error))
		{
			return false;
		}
		SaveAllScenes();
		if (!(_ui?.SaveGuiEditorsForPlay(out string guiError) ?? true))
		{
			error = guiError;
			return false;
		}
		List<SceneGraphNode> stillDirty = workspace.EnumerateDirty().ToList();
		if (stillDirty.Count > 0)
		{
			error = "以下场景没有磁盘路径，无法形成运行快照（请先「另存为」）：" + string.Join("；", stillDirty.Select((SceneGraphNode n) => n.PathLabel));
			return false;
		}
		RefreshCatalog();
		if (!FlushDirtyTileMaps(out string tileError))
		{
			error = tileError;
			return false;
		}
		RefreshCatalog();
		if (string.IsNullOrWhiteSpace(project.EntryScene))
		{
			project.EntryScene = entryRelative;
		}
		NormalizeProjectEngineSettings();
		project.Save();
		List<string> pathErrors = PlayBuildPlanner.ValidateWorkspaceForRun(workspace, project);
		if (pathErrors.Count > 0)
		{
			error = string.Join("；", pathErrors);
			return false;
		}
		GameProjectManifest manifest = PlayBuildPlanner.CreateManifest(project, entryRelative);
		request = new PlayBuildRequest
		{
			ProjectName = project.Name,
			SourceProjectPath = Path.Combine(project.RootPath, project.Name + ".smgproj"),
			ContentDirectory = project.ContentDir,
			ScenesDirectory = project.ScenesDir,
			ScriptsDirectory = project.ScriptsDir,
			Manifest = manifest,
			PlayRoot = PlayBuildPaths.ResolvePlayRoot(project.RootPath, PlayBuildPaths.ConfigurationName),
			PlayerHostDirectory = PlayBuildPaths.PlayerHostDirectory,
			ConfigurationName = PlayBuildPaths.ConfigurationName,
			Profile = project.GetActiveBuildProfile().Clone(),
			Registry = Registry,
			PlayerProjectPath = PlayBuildPaths.ResolvePlayerProjectPath(),
			LauncherHostDirectory = Path.Combine(AppContext.BaseDirectory, "LauncherHost")
		};
		return true;
	}

	private bool FlushDirtyTileMaps(out string error)
	{
		if (RejectWriteDuringPlay("保存瓦片地图"))
		{
			error = "运行时预览期间不写盘";
			return false;
		}
		error = string.Empty;
		_tileEdit?.EndStroke();
		foreach (Guid guid in _tileJournal.DirtyNodes.ToList())
		{
			TileMap map = ResolveEditableMap(guid).Map;
			if (map == null)
			{
				_tileJournal.Forget(guid);
				continue;
			}
			string err = SaveTileMapAsset(map);
			if (err == null)
			{
				continue;
			}
			error = "瓦片地图《" + (map.MapAssetName ?? map.Name) + "》无法落盘：" + err;
			return false;
		}
		return true;
	}

	// ==================== 渲染调参热键（调试用，不落工程） ====================

	private KeyboardState _prevRenderingHotkeyKeys;

	/// <summary>
	/// 渲染调参热键：只改 <see cref="RenderingSettings"/> 的<b>运行时值</b>，不写工程配置。
	/// <para>
	/// Ctrl+Alt+[ / ]  → exposure ∓0.1（压暗/提亮，用于找观感基准）<br/>
	/// Ctrl+Alt+T       → 循环 tonemap（Reinhard → ACES → Off）<br/>
	/// Ctrl+Alt+0       → 重置（Exposure=1、Reinhard）
	/// </para>
	/// <para>
	/// 这些参数只有在 Linear 工作流下才参与输出变换；Legacy 下按了没有画面变化，toast 会明确标注。
	/// 调好后应把值落到项目配置（后续"渲染设置"面板），否则下次启动会回到默认。
	/// </para>
	/// </summary>
	private void PollRenderingHotkeys()
	{
		KeyboardState keys = Keyboard.GetState();
		bool chord = (keys.IsKeyDown(XnaKeys.LeftControl) || keys.IsKeyDown(XnaKeys.RightControl))
					 && (keys.IsKeyDown(XnaKeys.LeftAlt) || keys.IsKeyDown(XnaKeys.RightAlt));

		if (chord && IsNewHotkeyPress(keys, XnaKeys.OemOpenBrackets))
		{
			RenderingSettings.Current.Exposure = Math.Max(0.05f, RenderingSettings.Current.Exposure - 0.1f);
			ShowRenderingHotkeyToast();
		}
		else if (chord && IsNewHotkeyPress(keys, XnaKeys.OemCloseBrackets))
		{
			RenderingSettings.Current.Exposure = Math.Min(8f, RenderingSettings.Current.Exposure + 0.1f);
			ShowRenderingHotkeyToast();
		}
		else if (chord && IsNewHotkeyPress(keys, XnaKeys.T))
		{
			RenderingSettings.Current.Tonemap = RenderingSettings.Current.Tonemap switch
			{
				TonemapMode.Reinhard => TonemapMode.Aces,
				TonemapMode.Aces => TonemapMode.Off,
				_ => TonemapMode.Reinhard,
			};
			ShowRenderingHotkeyToast();
		}
		else if (chord && (IsNewHotkeyPress(keys, XnaKeys.D0) || IsNewHotkeyPress(keys, XnaKeys.NumPad0)))
		{
			RenderingSettings.Current.Exposure = 1f;
			RenderingSettings.Current.Tonemap = TonemapMode.Reinhard;
			ShowRenderingHotkeyToast("（已重置）");
		}
		else if (chord && IsNewHotkeyPress(keys, XnaKeys.S))
		{
			SaveRenderingSettingsToProject();
		}
		else if (chord && IsNewHotkeyPress(keys, XnaKeys.O))
		{
			DumpOcclusionMask();
		}

		_prevRenderingHotkeyKeys = keys;
	}

	private bool IsNewHotkeyPress(KeyboardState keys, XnaKeys key)
		=> keys.IsKeyDown(key) && !_prevRenderingHotkeyKeys.IsKeyDown(key);

	private void ShowRenderingHotkeyToast(string suffix = "")
	{
		RenderingSettings s = RenderingSettings.Current;
		string mode = s.IsLinear ? "Linear" : "Legacy（不生效，用 --linear 启动）";
		ShowToast($"Exposure={s.Exposure:0.00}  Tonemap={s.Tonemap}  [{mode}]{suffix}", 1.6f);
	}

	private void PollPlayBuild()
	{
		Task<PlayBuildResult> task = _playBuildTask;
		if (task == null || !task.IsCompleted)
		{
			return;
		}
		_playBuildTask = null;
		IsPlayBuilding = false;
		PlayBuildResult result;
		try
		{
			result = task.GetAwaiter().GetResult();
		}
		catch (Exception ex)
		{
			LastPlayError = "构建任务异常：" + ex.GetType().Name + ": " + ex.Message;
			DebugLog.Error("[播放] 构建任务异常", ex);
			return;
		}
		if (result == null)
		{
			LastPlayError = "构建任务没有返回结果。";
			return;
		}
		foreach (string line in result.Log)
		{
			DebugLog.Info("[播放] " + line);
		}
		foreach (string warning in result.Warnings)
		{
			DebugLog.Warn("[播放] " + warning);
		}
		LastBuildSummary = result.Report?.Summary() ?? string.Empty;
		if (!string.IsNullOrEmpty(result.DistributionDirectory))
		{
			LastBuildSummary = LastBuildSummary + "\n分发包：" + result.DistributionDirectory;
		}
		if (!string.IsNullOrEmpty(LastBuildSummary))
		{
			DebugLog.Info("[播放] " + LastBuildSummary);
		}
		if (!result.Success)
		{
			LastPlayError = ((result.Errors.Count > 0) ? string.Join("\n", result.Errors) : "独立运行构建失败（无详细错误）。");
			DebugLog.Error("[播放] 构建失败：\n" + LastPlayError);
		}
		else
		{
			LastPlayError = string.Empty;
			GameOutputDirectory = result.OutputDirectory;
			LaunchGame(result);
		}
	}

	private void LaunchGame(PlayBuildResult result)
	{
		if (string.IsNullOrWhiteSpace(result.ExecutablePath) || !File.Exists(result.ExecutablePath))
		{
			LastPlayError = "构建产物缺少可执行文件：" + result.ExecutablePath;
			DebugLog.Error("[播放] " + LastPlayError);
			return;
		}
		StopGameProcessOnly();
		try
		{
			ProcessStartInfo psi = new ProcessStartInfo(result.ExecutablePath)
			{
				WorkingDirectory = result.OutputDirectory,
				UseShellExecute = false,
				CreateNoWindow = false
			};
			Process process = Process.Start(psi);
			if (process == null)
			{
				LastPlayError = "无法启动游戏进程。";
				DebugLog.Error("[播放] " + LastPlayError);
				return;
			}
			_gameProcess = process;
			IsGameRunning = true;
			TryBringGameWindowToFront(process);
			process.EnableRaisingEvents = true;
			process.Exited += (object? _, EventArgs _) =>
			{
				IsGameRunning = false;
				try
				{
					DebugLog.Info($"[播放] 游戏进程已退出（exit {process.ExitCode}）");
				}
				catch
				{
					DebugLog.Info("[播放] 游戏进程已退出");
				}
			};
			DebugLog.Info("[播放] 已启动独立游戏：" + result.ExecutablePath);
		}
		catch (Exception ex)
		{
			IsGameRunning = false;
			LastPlayError = "启动游戏失败：" + ex.GetType().Name + ": " + ex.Message;
			DebugLog.Error("[播放] 启动游戏失败", ex);
		}
	}

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint hWnd);

	private static void TryBringGameWindowToFront(Process process)
	{
		Task.Run(() =>
		{
			try
			{
				for (int i = 0; i < 50; i++)
				{
					process.Refresh();
					nint mainWindowHandle = process.MainWindowHandle;
					if (mainWindowHandle != IntPtr.Zero)
					{
						SetForegroundWindow(mainWindowHandle);
						break;
					}
					Thread.Sleep(100);
				}
			}
			catch
			{
			}
		});
	}

	public void StopGame()
	{
		if (IsPlayBuilding)
		{
			try
			{
				_playBuildCts?.Cancel();
			}
			catch
			{
			}
			_playBuildTask = null;
			IsPlayBuilding = false;
			DebugLog.Warn("[播放] 已取消进行中的独立运行构建");
		}
		StopGameProcessOnly();
	}

	private void StopGameProcessOnly()
	{
		Process process = _gameProcess;
		_gameProcess = null;
		IsGameRunning = false;
		if (process == null)
		{
			return;
		}
		try
		{
			if (!process.HasExited)
			{
				process.Kill(entireProcessTree: true);
				process.WaitForExit(3000);
			}
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[播放] 停止游戏进程失败：" + ex.Message);
		}
		finally
		{
			try
			{
				process.Dispose();
			}
			catch
			{
			}
		}
	}

	public void OpenGameOutputDirectory()
	{
		string dir = ((Project != null) ? PlayBuildPaths.ResolveOutputDirectory(Project.RootPath, Project.Name, PlayBuildPaths.ConfigurationName) : PlayBuildPaths.ResolvePlayRoot(AppContext.BaseDirectory));
		try
		{
			Directory.CreateDirectory(dir);
			Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"")
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			DebugLog.Error("[播放] 无法打开输出目录：" + dir, exception);
		}
	}

	public void SetEntryScene(SceneGraphNode? node)
	{
		if (node?.FilePath == null)
		{
			DebugLog.Warn("[播放] 该场景尚无磁盘路径，不能设为启动场景");
		}
		else if (Project != null)
		{
			string rel = Path.GetRelativePath(Project.ScenesDir, node.FilePath).Replace('\\', '/');
			if (rel.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(rel))
			{
				DebugLog.Warn("[播放] 场景不在工程 Scenes 目录下，不能设为启动场景：" + node.FilePath);
				return;
			}
			Project.EntryScene = rel;
			Project.Save();
			// ★ 入口标签迁移：旧入口解除固定（变成普通可关闭标签），新入口置固定并置顶。
			MigrateEntryPin(node.FilePath);
			RefreshProjectScenes();
			DebugLog.Info("[播放] 启动场景已设为《" + node.PathLabel + "》→ " + rel);
		}
	}

	public bool IsEntryScene(SceneGraphNode? node)
	{
		if (node == null || node.FilePath == null || Project == null)
		{
			return false;
		}
		string entry = PlayBuildPlanner.ResolveEntrySceneRelative(Project, out string _);
		if (string.IsNullOrEmpty(entry))
		{
			return false;
		}
		string full = Path.GetFullPath(Path.Combine(Project.ScenesDir, entry.Replace('/', Path.DirectorySeparatorChar)));
		return string.Equals(full, Path.GetFullPath(node.FilePath), StringComparison.OrdinalIgnoreCase);
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			try
			{
				// 缩略图是 GPU 资源（RT + ImGui 纹理注册），必须先于设备释放。
				_compositeThumbnails?.Dispose();
				_compositeThumbnails = null;
				foreach (nint handle in _textureHandles.Values) ImGui?.UnregisterTexture(handle);
				_textureHandles.Clear();
			}
			catch
			{
			}
			try
			{
				StopGame();
			}
			catch
			{
			}
			try
			{
				_playBuildCts?.Cancel();
			}
			catch
			{
			}
		}
		base.Dispose(disposing);
	}

	public void FocusSelected()
	{
		Guid? selectedNodeGuid = SelectedNodeGuid;
		if (!selectedNodeGuid.HasValue)
		{
			return;
		}
		Guid g = selectedNodeGuid.GetValueOrDefault();
		if (true)
		{
			Node node = FindLiveNode(g);
			Camera2D cam = EditScene?.EditorCamera;
			if (node?.Transform != null && cam != null)
			{
				cam.Position = node.Transform.GetWorldPosition2D();
			}
		}
	}

	public SceneNodeData? FindSelectedDocNode()
	{
		if (Document != null)
		{
			Guid? selectedNodeGuid = SelectedNodeGuid;
			Guid g = default;
			int num;
			if (selectedNodeGuid.HasValue)
			{
				g = selectedNodeGuid.GetValueOrDefault();
				num = 1;
			}
			else
			{
				num = 0;
			}
			if (num != 0)
			{
				return FindDocNode(Document, g);
			}
		}
		return null;
	}

	public static SceneNodeData? FindDocNode(SceneDocument doc, Guid guid)
	{
		if (doc == null)
		{
			return null;
		}
		foreach (SceneNodeData root in doc.Root.Children)
		{
			SceneNodeData hit = FindInTree(root, guid);
			if (hit != null)
			{
				return hit;
			}
		}
		return null;
	}

	private static SceneNodeData? FindInTree(SceneNodeData node, Guid guid)
	{
		if (node.Guid == guid)
		{
			return node;
		}
		foreach (SceneNodeData child in node.Children)
		{
			SceneNodeData hit = FindInTree(child, guid);
			if (hit != null)
			{
				return hit;
			}
		}
		return null;
	}

	private SceneComponentData? FindComponentData(Guid nodeGuid, string typeKey)
	{
		SceneNodeData node = FindSelectedDocNodeForKey(nodeGuid);
		if (node == null)
		{
			return null;
		}
		if (IsNodePropertyKey(node, typeKey))
		{
			return new SceneComponentData
			{
				Type = typeKey,
				Properties = node.Properties
			};
		}
		return node.Components.FirstOrDefault((SceneComponentData c) => c.Type == typeKey);
	}

	public static string? NodePropertyKeyFor(SceneNodeData? node)
	{
		string? result;
		if (node == null)
		{
			result = null;
		}
		else
		{
			result = (string.IsNullOrEmpty(node.NodeType) ? typeof(Node).FullName : node.NodeType);
		}
		return result;
	}

	private static bool IsNodePropertyKey(SceneNodeData node, string typeKey)
	{
		return string.Equals(NodePropertyKeyFor(node), typeKey, StringComparison.Ordinal);
	}

	public Type? ResolvePropertyHostType(Guid nodeGuid, string typeKey)
	{
		SceneNodeData node = FindSelectedDocNodeForKey(nodeGuid);
		if (node != null && IsNodePropertyKey(node, typeKey))
		{
			return SceneBuilder.ResolveNodeType(node.NodeType) ?? typeof(Node);
		}
		return Registry.Resolve(typeKey);
	}

	public object? FindLivePropertyHost(Guid nodeGuid, string typeKey)
	{
		Node live = FindLiveNode(nodeGuid);
		if (live == null)
		{
			return null;
		}
		SceneNodeData node = FindSelectedDocNodeForKey(nodeGuid);
		if (node != null && IsNodePropertyKey(node, typeKey))
		{
			return live;
		}
		Type type = Registry.Resolve(typeKey);
		return (type == null) ? null : live.Components.FirstOrDefault((IComponent c) => c.GetType() == type);
	}

	private SceneNodeData? FindSelectedDocNodeForKey(Guid nodeGuid)
	{
		if (Document == null)
		{
			return null;
		}
		return FindDocNode(Document, nodeGuid);
	}

	private static bool RemoveNodeFromList(List<SceneNodeData> list, Guid guid)
	{
		SceneNodeData hit = list.FirstOrDefault((SceneNodeData n) => n.Guid == guid);
		if (hit != null)
		{
			list.Remove(hit);
			return true;
		}
		return false;
	}

	private static bool RemoveNodeRecursive(SceneNodeData parent, Guid guid)
	{
		if (RemoveNodeFromList(parent.Children, guid))
		{
			return true;
		}
		foreach (SceneNodeData child in parent.Children)
		{
			if (RemoveNodeRecursive(child, guid))
			{
				return true;
			}
		}
		return false;
	}

	private Node? FindSelectedLiveNode()
	{
		Guid? selectedNodeGuid = SelectedNodeGuid;
		object result;
		if (selectedNodeGuid.HasValue)
		{
			Guid g = selectedNodeGuid.GetValueOrDefault();
			result = FindLiveNode(g);
		}
		else
		{
			result = null;
		}
		return (Node?)result;
	}

	/// <summary>取功能节点声明的编辑器策略（普通节点为 null）。</summary>
	public IEditorNodePolicy? GetEditorNodePolicy(Guid? nodeGuid)
	{
		if (!nodeGuid.HasValue) return null;
		return FindLiveNode(nodeGuid.Value) as IEditorNodePolicy;
	}

	/// <summary>当前选中节点是否锁定 Transform（GUI 节点固定屏幕坐标）。</summary>
	public bool IsTransformLocked(Guid? nodeGuid)
		=> GetEditorNodePolicy(nodeGuid)?.IsTransformLocked == true;

	/// <summary>组件属性是否被功能节点锁定（当前用于 GUIDesktop.Transform）。</summary>
	public bool IsComponentPropertyLocked(Guid nodeGuid, string componentTypeKey, string propertyName)
		=> GetEditorNodePolicy(nodeGuid)?.IsComponentLocked(componentTypeKey) == true;

	private void UpdateSpecialNodeMode(Guid? guid)
	{
		Node? live = guid.HasValue ? FindLiveNode(guid.Value) : null;
		if (live is IEditorNodePolicy policy
		    && string.Equals(policy.ViewportMode, EditorViewportModes.GuiControls, StringComparison.Ordinal))
		{
			if (TileEditMode) ExitTileEditMode();
			// ★ 选中 GUIDesktop 不再自动进入 GUI 控件编辑：必须点检查器「界面资产」旁的「编辑」按钮。
			//   这样节点检查器仍然可用（添加组件/脚本、改 Transform 之外的属性等）。
			if (_guiEditNodeGuid.HasValue && _guiEditNodeGuid != guid)
			{
				_guiEditNodeGuid = null;
				UnbindGuiSession();
				_ui?.CloseGuiEditors();
			}
			if (_guiEditNodeGuid == guid) BindGuiSessionForNode(live);
			return;
		}
		bool wasGuiMode = _guiEditNodeGuid.HasValue;
		_guiEditNodeGuid = null;
		UnbindGuiSession();
		if (wasGuiMode) _ui?.CloseGuiEditors();
		// TileMap 的瓦片编辑必须由用户手动点「编辑」进入；选中节点本身不自动进模式。
		if (TileEditMode && (!guid.HasValue || TileEditNodeGuid != guid))
			ExitTileEditMode();

		// 画布：内容编辑必须<b>显式进入</b>（双击内容区 / Tab / 面板按钮）。
		// 选中节点本身不自动进入 —— 这是"节点 Gizmo 永远可达"的前提（安全出口）。
		// 但一旦选中的不再是同一台画布，立刻退出，避免"左键永远归画布、节点选不中"。
		if (Scope.IsCanvasContent && !Scope.MatchesNode(guid))
		{
			ExitCanvasContent(SceneViewport.CanvasScopeExitReason.SelectionChanged);
		}
	}

	/// <summary>
	/// 进入 GUI 控件编辑模式（仅由检查器「界面资产」旁的「编辑」按钮触发）：
	/// 绑定编辑会话 + 打开控件树面板；节点检查器切换为界面/控件属性。
	/// </summary>
	public bool BeginGuiEditMode()
	{
		DeactivateCompositeInspector();
		Guid? guid = SelectedNodeGuid;
		if (!guid.HasValue) return false;
		Node? live = FindLiveNode(guid.Value);
		if (live == null) return false;
		if (live is not IEditorNodePolicy policy
		    || !string.Equals(policy.ViewportMode, EditorViewportModes.GuiControls, StringComparison.Ordinal))
			return false;
		var desktop = live.GetComponent<StoneEngine.GUI.UIDesktop>();
		if (desktop == null || string.IsNullOrWhiteSpace(desktop.GuiAsset))
		{
			DebugLog.Warn("[GUI] 该 GUIDesktop 没有界面资产，无法进入界面编辑。");
			return false;
		}
		if (TileEditMode) ExitTileEditMode();
		_guiEditNodeGuid = guid;
		BindGuiSessionForNode(live);
		if (!IsSelfCheck) OpenGuiEditorForNode(live);
		DebugLog.Info("[GUI] 进入界面编辑：" + desktop.GuiAsset);
		return true;
	}

	/// <summary>退出 GUI 控件编辑模式（检查器回到普通节点属性）。</summary>
	public void ExitGuiEditMode()
	{
		if (!_guiEditNodeGuid.HasValue) return;
		_guiEditNodeGuid = null;
		UnbindGuiSession();
		_ui?.CloseGuiEditors();
		DebugLog.Info("[GUI] 退出界面编辑。");
	}

	private void OpenGuiEditorForNode(Node live)
	{
		try
		{
			var desktop = live.GetComponent<StoneEngine.GUI.UIDesktop>();
			if (desktop == null || string.IsNullOrWhiteSpace(desktop.GuiAsset)) return;
			var entry = Catalog.Find(desktop.GuiAsset);
			if (entry != null) _ui?.OpenGuiEditor(entry.Uri);
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[GUI] 打开控件树编辑器失败：" + ex.Message);
		}
	}

	/// <summary>
	/// GUI 视口可视化编辑自检（Phase E）：进入 GUI 模式 → 抓住控件拖动 8 帧（叠加层真帧绘制）
	/// → 松手入撤销栈 → 撤销/重做 → 保存/重载一致 → 手柄缩放 + 撤销。
	/// <para>用独立 Ticking 处理器而不是塞进巨型自检 lambda：帧序独立、失败信息独立。</para>
	/// </summary>
	private void GuiVisualSelfCheckTick(object sender, GameLifecycleEventArgs e)
	{
		int tick = ++_selfCheckGuiTick;
		if (tick == 1)
		{
			// 取证：打开主题编辑器面板，供整窗截图核对布局（预览区/属性区/底部按钮）
			Flags.ShowThemeEditor = true;
			BeginGuiVisualSelfCheck();
			return;
		}
		if (tick <= 6)
		{
			// 拖动中：每帧推一点（叠加层画手柄/参考线，真正的“多帧真帧冒烟”）
			if (_selfCheckGuiButtonNode == null || GuiViewport == null) return;
			GuiViewport.UpdateInteraction(_selfCheckGuiDragStart
				+ new Microsoft.Xna.Framework.Vector2(8f * (tick - 1), 4f * (tick - 1)));
			// 取证：拖动中的叠加层落一张 PNG（选中框/手柄/参考线 + 未选中控件是否描边），供人工核对
			// 挂到下一帧「画完叠加层之后」保存：Ticking 时刻 ViewportTarget 里还是上一帧（可能尚未进 GUI 模式）
			if (tick == 6) _guiShotPending = true;
			return;
		}
		if (tick == 7)
		{
			FinishGuiVisualSelfCheck();
			RunReparentSelfCheck();
		}
	}

	/// <summary>
	/// 自检取证：把当前视口 RT 存成 PNG（GUI 编辑态下含工作区轮廓/手柄/参考线），
	/// 供人工核对「默认只画选中控件轮廓」的视觉效果。失败只打印，不打断自检。
	/// <para>
	/// 由 <see cref="_guiShotPending"/> 触发、在 Rendered（叠加层画完之后）执行：Ticking 时刻视口 RT
	/// 还是上一帧，直接存会拿到尚未进入 GUI 模式的场景画面。注意自检默认 90 帧时 GUI 段在末尾，
	/// 之后没有渲染帧可截 —— 取证请跑 <c>--selfcheck --smoke=220</c>。
	/// </para>
	/// </summary>
	private void SaveGuiOverlayShot()
	{
		if (ViewportTarget == null) return;
		try
		{
			string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stone_gui_overlay.png");
			using System.IO.FileStream stream = System.IO.File.Create(path);
			ViewportTarget.SaveAsPng(stream, ViewportTarget.Width, ViewportTarget.Height);
			Console.WriteLine($"[SelfCheck] GUI 叠加层截图：{ViewportTarget.Width}×{ViewportTarget.Height} → {path}"
				+ $"（GuiEditMode={GuiEditMode} 选中={FindSelectedLiveNode()?.Name ?? "-"}"
				+ $" 显示全部轮廓={Flags.GuiShowControlOutlines}）");
		}
		catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException
			or ArgumentException or System.Runtime.InteropServices.ExternalException)
		{
			Console.WriteLine("[SelfCheck] GUI 叠加层截图失败：" + ex.Message);
		}
	}

	private void RenderRoundedGameFormSelfCheck()
	{
		try
		{
			var asset = new StoneEngine.GUI.GuiTreeAsset
			{
				Name = "rounded_gameform_selfcheck",
				DesignWidth = 520,
				DesignHeight = 420,
				Root = new StoneEngine.GUI.GuiNodeData
				{
					Type = "GameForm",
					Name = "RoundedForm",
					X = 60,
					Y = 60,
					Width = 420,
					Height = 320,
					Text = "Rounded GameForm",
					Properties = new Dictionary<string, string>
					{
						["appearanceEffect"] = "RoundedCorners",
						["cornerRadius"] = "14",
					},
					Children =
					{
						new StoneEngine.GUI.GuiNodeData
						{
							Type = "Button",
							Name = "RoundedButton",
							X = 40,
							Y = 90,
							Width = 180,
							Height = 48,
							Text = "Rounded",
							Properties = new Dictionary<string, string>
							{
								["appearanceEffect"] = "RoundedCorners",
								["cornerRadius"] = "14",
							},
						},
					},
				},
			};
			var desktop = new StoneEngine.GUI.Desktop(this);
			var warnings = new List<string>();
			StoneEngine.GUI.GuiTreeBuilder.Build(desktop, asset, warnings, null,
				new Dictionary<StoneEngine.GUI.GuiNodeData, StoneEngine.GUI.Control>());
			var previousTargets = GraphicsDevice.GetRenderTargets();
			Microsoft.Xna.Framework.Graphics.RenderTarget2D? previousTarget = previousTargets.Length > 0
				? previousTargets[0].RenderTarget as Microsoft.Xna.Framework.Graphics.RenderTarget2D
				: null;
			var previousViewport = GraphicsDevice.Viewport;
			var shot = new Microsoft.Xna.Framework.Graphics.RenderTarget2D(GraphicsDevice,
				520, 420, false, Microsoft.Xna.Framework.Graphics.SurfaceFormat.Color,
				Microsoft.Xna.Framework.Graphics.DepthFormat.None, 0,
				Microsoft.Xna.Framework.Graphics.RenderTargetUsage.PreserveContents);
			GraphicsDevice.SetRenderTarget(shot);
			GraphicsDevice.Viewport = new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, 520, 420);
			GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Transparent);
			desktop.Draw(new Microsoft.Xna.Framework.GameTime());
			GraphicsDevice.SetRenderTarget(previousTarget);
			GraphicsDevice.Viewport = previousViewport;
			string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
				"stone_gameform_rounded_preview.png");
			using (System.IO.FileStream stream = System.IO.File.Create(path))
				shot.SaveAsPng(stream, shot.Width, shot.Height);
			shot.Dispose();
			desktop.Dispose();
			Console.WriteLine($"[SelfCheck] GameForm 圆角预览：520×420 → {path} warnings={warnings.Count}");
		}
		catch (Exception ex)
			when (ex is InvalidOperationException or NotSupportedException or ArgumentException)
		{
			Console.WriteLine("[SelfCheck] GameForm 圆角预览失败：" + ex.GetType().Name + ": " + ex.Message);
		}
		catch (System.Runtime.InteropServices.ExternalException ex)
		{
			Console.WriteLine("[SelfCheck] GameForm 圆角预览保存失败：" + ex.Message);
		}
	}

	private void ApplyRoundedAppearanceForSelfCheck(StoneEngine.GUI.GuiNodeData node,
		StoneEngine.GUI.Control live)
	{
		StoneEngine.GUI.GuiPropertyDef? effectDef =
			StoneEngine.GUI.GuiPropertySchema.Find(node.Type, "appearanceEffect");
		StoneEngine.GUI.GuiPropertyDef? radiusDef =
			StoneEngine.GUI.GuiPropertySchema.Find(node.Type, "cornerRadius");
		if (effectDef == null || radiusDef == null) return;
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(node, effectDef,
			nameof(StoneEngine.GUI.GuiAppearanceEffectKind.RoundedCorners), live);
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(node, radiusDef, "10", live);
	}

	/// <summary>
	/// 自检：控件方向切换的回归防线（用户报障两条）。
	/// <list type="number">
	/// <item>TrackBar 属性面板把方向改成 Vertical 后，**活控件**必须立刻跟着变
	///   （否则出现"面板显示 Vertical、画面还是水平"的假编辑）；</item>
	/// <item>TabControl 从 Horizontal 切 Vertical 后，页条宽度不得超过 MaximumPageWidth，
	///   内容区宽高必须为正（不能被超大页宽挤成 0），且总高超出工作区时要能滚动。</item>
	/// </list>
	/// </summary>
	private void CheckGuiOrientationSwitch()
	{
		// ① TrackBar：schema 写回 → 活控件方向 + 外框宽高互换
		var trackBar = new StoneEngine.GUI.Controls.TrackBar
		{
			Size = new Microsoft.Xna.Framework.Point(200, 24)
		};
		StoneEngine.GUI.GuiPropertyDef? orientationDef = StoneEngine.GUI.GuiPropertySchema
			.For("TrackBar").FirstOrDefault(d => d.Key == "orientation");
		bool trackBarPass = false;
		string trackBarText = "schema 里没有 orientation";
		if (orientationDef != null)
		{
			var trackNode = new StoneEngine.GUI.GuiNodeData
			{
				Type = "TrackBar",
				Name = "selfcheck_trackbar",
				Width = 200,
				Height = 24,
			};
			StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(
				trackNode, orientationDef, nameof(StoneEngine.GUI.TabOrientation.Vertical), trackBar);
			// 与编辑器 ApplyOrientationSizeSwap 等价：外框转置必须同时落在数据与控件上，
			// 否则编辑器工作区按数据尺寸算，切完方向仍是旧矩形（用户报障的原点）。
			int swapWidth = trackNode.Width;
			trackNode.Width = trackNode.Height;
			trackNode.Height = swapWidth;
			trackBar.Size = new Microsoft.Xna.Framework.Point(trackBar.Size.Y, trackBar.Size.X);
			// 断言：竖条（高 > 宽）、控件外框与数据尺寸一致、资产里也已是竖的尺寸。
			trackBarPass = trackBar.Orientation == StoneEngine.GUI.TabOrientation.Vertical
				&& trackBar.Bounds.Width < trackBar.Bounds.Height
				&& trackBar.Size.X == trackNode.Width
				&& trackBar.Size.Y == trackNode.Height;
			trackBarText = $"Orientation={trackBar.Orientation} Size={trackBar.Size} " +
				$"Bounds={trackBar.Bounds} 数据={trackNode.Width}x{trackNode.Height} " +
				$"资产值={StoneEngine.GUI.GuiPropertySchema.GetValue(trackNode, orientationDef, trackBar)}";
		}
		Console.WriteLine($"[SelfCheck] TrackBar 方向切换 {(trackBarPass ? "PASS" : "FAIL")}：{trackBarText}");

		// ② TabControl：垂直页条宽度受 MaximumPageWidth 约束、内容区仍为正
		var tab = new StoneEngine.GUI.Controls.TabControl
		{
			Size = new Microsoft.Xna.Framework.Point(640, 400)
		};
		tab.AddTabPage(new StoneEngine.GUI.Controls.TabPage(tab, "第一页"));
		tab.AddTabPage(new StoneEngine.GUI.Controls.TabPage(tab, "第二页"));
		tab.AddTabPage(new StoneEngine.GUI.Controls.TabPage(tab, "第三页"));
		tab.Orientation = StoneEngine.GUI.TabOrientation.Vertical;
		StoneEngine.GUI.Controls.TabPage? firstPage = tab[0];
		int maxPageWidth = tab.MaximumPageWidth;
		Microsoft.Xna.Framework.Rectangle strip = tab.TabRegionBounds;
		bool tabPass = tab.UniformPageWidth <= Math.Max(1, maxPageWidth)
			&& tab.UniformPageWidth < tab.Width
			// ★ 垂直页条区高度必须是控件可视高：取"内容总高"会让 clamp 恒为 0（滚不动）
			//   且绘制不裁剪（页条画到控件外）。
			&& strip.Height == tab.Height
			&& strip.Width <= Math.Max(1, maxPageWidth)
			&& tab.ContentBounds.Width > 0
			&& tab.ContentBounds.Height > 0;
		Console.WriteLine($"[SelfCheck] TabControl 垂直页条 {(tabPass ? "PASS" : "FAIL")}：" +
			$"UniformPageWidth={tab.UniformPageWidth} MaximumPageWidth={maxPageWidth} " +
			$"Strip={strip} Tab={tab.Width}x{tab.Height} Content={tab.ContentBounds} " +
			$"PageSize={(firstPage == null ? "-" : firstPage.PageSize.ToString())}");

		// ③ 结构自愈：TabControl 下误放的非 TabPage 子节点（用户报障的真实结构）必须被移入页，
		//    否则构建器直接 continue 掉 ⇒ 视口里没有控件、属性面板改了只动数据（"改了没反应"）。
		var healRoot = new StoneEngine.GUI.GuiNodeData { Type = "Panel", Name = "heal_root" };
		var healTab = new StoneEngine.GUI.GuiNodeData { Type = "TabControl", Name = "heal_tab", Width = 300, Height = 200 };
		var strayTrack = new StoneEngine.GUI.GuiNodeData { Type = "TrackBar", Name = "heal_track", Width = 120, Height = 24 };
		healTab.Children.Add(strayTrack);
		healRoot.Children.Add(healTab);
		StoneEngine.Editor.Gui.GuiLivePreview.NormalizeTabControlChildren(healRoot);
		StoneEngine.GUI.GuiNodeData? healPage = healTab.Children
			.FirstOrDefault(c => StoneEngine.GUI.GuiControlFactory.IsTabPage(c.Type));
		bool healPass = healPage != null
			&& healPage.Children.Contains(strayTrack)
			&& !healTab.Children.Contains(strayTrack);
		Console.WriteLine($"[SelfCheck] TabControl 结构自愈 {(healPass ? "PASS" : "FAIL")}：" +
			$"页数={healTab.Children.Count(c => StoneEngine.GUI.GuiControlFactory.IsTabPage(c.Type))} " +
			$"游离控件已入页={(healPage != null && healPage.Children.Contains(strayTrack))}");

		// ④ 垂直页条：选中页不得改变页顺序；内容超出可视高时必须可滚动（编辑态浏览各页的前提）
		var scrollTab = new StoneEngine.GUI.Controls.TabControl
		{
			Size = new Microsoft.Xna.Framework.Point(300, 200)
		};
		for (int i = 1; i <= 12; i++)
            scrollTab.AddTabPage(new StoneEngine.GUI.Controls.TabPage(scrollTab, "P" + i));
		scrollTab.Orientation = StoneEngine.GUI.TabOrientation.Vertical;
		StoneEngine.GUI.Controls.TabPage? sixthPage = scrollTab[5];
		int indexBefore = sixthPage == null ? -1 : scrollTab.IndexOfPage(sixthPage);
		scrollTab.SelectPageByIndex(5);
		bool selectKeepsOrder = sixthPage != null
			&& scrollTab.IndexOfPage(sixthPage) == indexBefore
			&& indexBefore == 5
			&& scrollTab.SelectedIndex == 5;
		Microsoft.Xna.Framework.Point pagePosBefore = sixthPage?.PageLocation ?? Microsoft.Xna.Framework.Point.Zero;
		scrollTab.ScrollPages(0, -40);
		bool scrolled = sixthPage != null && sixthPage.PageLocation.Y != pagePosBefore.Y;
		bool scrollPass = selectKeepsOrder && scrolled && scrollTab.CanScrollPages;
		Console.WriteLine($"[SelfCheck] TabControl 垂直选中/滚动 {(scrollPass ? "PASS" : "FAIL")}：" +
			$"选中不换序={selectKeepsOrder} 滚动位移={(sixthPage == null ? "-" : $"{pagePosBefore.Y}->{sixthPage.PageLocation.Y}")} " +
			$"可滚={scrollTab.CanScrollPages}");

		// ⑤ 拖拽换父：命中/遮挡/防环/命令往返
		//    Panel > [Card(GroupBox){Inner}, Header(后画=上层，盖住 Card 右半)]
		var dropRoot = new StoneEngine.GUI.GuiNodeData { Type = "Panel", Name = "drop_root", Width = 640, Height = 400 };
		var card = new StoneEngine.GUI.GuiNodeData { Type = "GroupBox", Name = "Card", X = 200, Y = 40, Width = 300, Height = 200 };
		var inner = new StoneEngine.GUI.GuiNodeData { Type = "Label", Name = "Inner", X = 210, Y = 50, Width = 120, Height = 24 };
		card.Children.Add(inner);
		var header = new StoneEngine.GUI.GuiNodeData { Type = "Label", Name = "Header", X = 300, Y = 60, Width = 160, Height = 24 };
		dropRoot.Children.Add(card);
		dropRoot.Children.Add(header);
		Func<StoneEngine.GUI.GuiNodeData?, StoneEngine.GUI.GuiNodeData?> parentOf = n =>
		{
			foreach (var c in dropRoot.Children ?? new List<StoneEngine.GUI.GuiNodeData>())
			{
				if (ReferenceEquals(c, n)) return dropRoot;
				foreach (var gc in c.Children ?? new List<StoneEngine.GUI.GuiNodeData>())
					if (ReferenceEquals(gc, n)) return c;
			}
			return null;
		};
		List<StoneEngine.GUI.GuiLayoutEntry> entries =
			StoneEngine.GUI.GuiTreeLayout.Flatten(dropRoot, null, null);
		bool innerFirst = false, headerOccludes = false, dragWhole = false, intoTabPage = false;
		if (entries.Count > 0)
		{
			// (a) 点 Card 空白处 → 落进 Card（前序 GroupBox 未被遮挡时才允许）
			innerFirst = StoneEngine.Editor.SceneViewport.GuiViewportController
				.ResolveDropContainerCore(entries, new Microsoft.Xna.Framework.Point(250, 150),
					parentOf, dropRoot, null) == card;
			// (b) 点 Header 盖住的位置 → Header 是最上层 ⇒ 目标取它的父（Panel），而不是被盖住的 Card
			headerOccludes = StoneEngine.Editor.SceneViewport.GuiViewportController
				.ResolveDropContainerCore(entries, new Microsoft.Xna.Framework.Point(380, 70),
					parentOf, dropRoot, null) == dropRoot;
			// (c) 拖整个 Card 到它自己身上 → 防环：目标不能是 Card/其后代，返回根
			dragWhole = StoneEngine.Editor.SceneViewport.GuiViewportController
				.ResolveDropContainerCore(entries, new Microsoft.Xna.Framework.Point(250, 150),
					parentOf, dropRoot, card) == dropRoot;
		}

		// (d) TabControl：点内容区 → 落到当前页
		var tabRoot = new StoneEngine.GUI.GuiNodeData { Type = "Panel", Name = "tab_root", Width = 640, Height = 400 };
		var tabNode = new StoneEngine.GUI.GuiNodeData { Type = "TabControl", Name = "T", X = 480, Y = 30, Width = 130, Height = 180 };
		var pageData = new StoneEngine.GUI.GuiNodeData { Type = "TabPage", Name = "Page1", Text = "P1" };
		var pageLabel = new StoneEngine.GUI.GuiNodeData { Type = "Label", Name = "PL", X = 10, Y = 10, Width = 40, Height = 20 };
		pageData.Children.Add(pageLabel);
		tabNode.Children.Add(pageData);
		tabRoot.Children.Add(tabNode);
		Func<StoneEngine.GUI.GuiNodeData?, StoneEngine.GUI.GuiNodeData?> tabParent = n =>
		{
			if (ReferenceEquals(n, tabNode)) return tabRoot;
			foreach (var c in tabNode.Children ?? new List<StoneEngine.GUI.GuiNodeData>())
			{
				if (ReferenceEquals(c, n)) return tabNode;
				foreach (var gc in c.Children ?? new List<StoneEngine.GUI.GuiNodeData>())
					if (ReferenceEquals(gc, n)) return c;
			}
			return null;
		};
		List<StoneEngine.GUI.GuiLayoutEntry> tabEntries = StoneEngine.GUI.GuiTreeLayout.Flatten(tabRoot, null, null);
		intoTabPage = StoneEngine.Editor.SceneViewport.GuiViewportController
			.ResolveDropContainerCore(tabEntries, new Microsoft.Xna.Framework.Point(500, 60),
				tabParent, tabRoot, null) == pageData;

		bool reparentPass = innerFirst && headerOccludes && dragWhole && intoTabPage;
		Console.WriteLine($"[SelfCheck] 拖拽换父判定 {(reparentPass ? "PASS" : "FAIL")}：" +
			$"落Card={innerFirst} 遮挡取上层父={headerOccludes} 拖整卡防环={dragWhole} TabControl→当前页={intoTabPage}");

		// ⑥ 换父命令往返（Do/Undo）
		var fromPanel = new StoneEngine.GUI.GuiNodeData { Type = "Panel", Name = "from", Width = 640, Height = 400 };
		var toGroupBox = new StoneEngine.GUI.GuiNodeData { Type = "GroupBox", Name = "to", X = 300, Y = 100, Width = 300, Height = 200 };
		var mover = new StoneEngine.GUI.GuiNodeData { Type = "Button", Name = "M", X = 100, Y = 50, Width = 80, Height = 30 };
		fromPanel.Children.Add(mover);
		var reparent = new StoneEngine.Editor.Gui.GuiReparentNodeCommand("移动到「to」", mover,
			fromPanel, 0, new Microsoft.Xna.Framework.Point(100, 50), toGroupBox, 0,
			new Microsoft.Xna.Framework.Point(60, 30));
		reparent.Do();
		bool doOk = toGroupBox.Children.Contains(mover) && !fromPanel.Children.Contains(mover)
			&& mover.X == 60 && mover.Y == 30;
		reparent.Undo();
		bool undoOk = fromPanel.Children.Contains(mover) && !toGroupBox.Children.Contains(mover)
			&& mover.X == 100 && mover.Y == 50;
		bool commandPass = doOk && undoOk;
		Console.WriteLine($"[SelfCheck] 换父命令往返 {(commandPass ? "PASS" : "FAIL")}：" +
			$"Do={doOk} Undo={undoOk}");
	}

	/// <summary>自检用最小字体实现：固定度量、不真正绘制（自检环境没有图形字体资源）。</summary>
	private sealed class SelfCheckFont : StoneEngine.Rendering.Text.IFont
	{
		public float LineSpacing { get; set; } = 20f;

		public int FontMetricsVersion => 0;

		public Func<StoneEngine.Rendering.Text.FontRequest, StoneEngine.Rendering.Text.IFont> FontFactory { get; set; }

		public float FontSize { get; set; } = 20f;

		public event Action? FontChanged
		{
			add { }
			remove { }
		}

		public Microsoft.Xna.Framework.Vector2 MeasureString(string text)
			=> new(Math.Max(1, (text?.Length ?? 0) * 8), LineSpacing);

		public Microsoft.Xna.Framework.Vector2 MeasureString(System.Text.StringBuilder text)
			=> new(Math.Max(1, (text?.Length ?? 0) * 8), LineSpacing);

		public void DrawString(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch, string text,
			Microsoft.Xna.Framework.Vector2 position, Microsoft.Xna.Framework.Color color,
			float rotation, Microsoft.Xna.Framework.Vector2 origin, Microsoft.Xna.Framework.Vector2 scale,
			Microsoft.Xna.Framework.Graphics.SpriteEffects effects, float layerDepth)
		{
		}

		public void DrawString(Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch, System.Text.StringBuilder text,
			Microsoft.Xna.Framework.Vector2 position, Microsoft.Xna.Framework.Color color,
			float rotation, Microsoft.Xna.Framework.Vector2 origin, Microsoft.Xna.Framework.Vector2 scale,
			Microsoft.Xna.Framework.Graphics.SpriteEffects effects, float layerDepth)
		{
		}
	}

	/// <summary>
	/// 换父端到端自检：在**当前会话**里挑一个真实存在、可拖动的控件，拖到一个新建 GroupBox 上，
	/// 断言"拖拽中识别到目标容器"与"松手后数据树父节点切换"。全部同帧完成——
	/// 换父只改数据树，运行时控件由随后的结构重建补齐，不必等一帧。
	/// </summary>
	private void RunReparentSelfCheck()
	{
		GuiEditSession? session = ActiveGuiSession;
		GuiViewportController? viewport = GuiViewport;
		if (session?.Root == null || viewport == null)
		{
			Console.WriteLine("[SelfCheck] 拖拽换父（端到端）SKIP：会话/控制器缺失");
			return;
		}
		// 挑最上层（Flatten 末尾）的可拖控件：跳过根/非视觉/页/尺寸异常
		StoneEngine.GUI.GuiLayoutEntry? pick = null;
		List<StoneEngine.GUI.GuiLayoutEntry> entries = session.FlattenEntries();
		for (int i = entries.Count - 1; i >= 0; i--)
		{
			StoneEngine.GUI.GuiLayoutEntry candidate = entries[i];
			if (!candidate.Visible) continue;
			if (StoneEngine.GUI.GuiControlFactory.IsNonVisual(candidate.Node.Type)) continue;
			if (StoneEngine.GUI.GuiControlFactory.IsTabPage(candidate.Node.Type)) continue;
			if (session.IsRoot(candidate.Node)) continue;
			if (candidate.Rect.Width < 8 || candidate.Rect.Height < 8) continue;
			pick = candidate;
			break;
		}
		if (pick == null)
		{
			Console.WriteLine("[SelfCheck] 拖拽换父（端到端）SKIP：会话里没有可拖控件");
			return;
		}
		StoneEngine.GUI.GuiNodeData dragNode = pick.Value.Node;
		Microsoft.Xna.Framework.Rectangle dragRect = pick.Value.Rect;

		// 目标容器放在被拖控件右侧：避免与起点重叠（否则按下会命中容器自己）
		var box = new StoneEngine.GUI.GuiNodeData
		{
			Type = "GroupBox",
			Name = "ReparentBox",
			X = dragRect.Right + 16,
			Y = dragRect.Top,
			Width = 200,
			Height = 140,
		};
		session.Root.Children.Add(box);
		Microsoft.Xna.Framework.Rectangle boxRect = session.AbsoluteRectOf(box);
		var start = new Microsoft.Xna.Framework.Vector2(dragRect.Center.X, dragRect.Center.Y);
		var target = new Microsoft.Xna.Framework.Vector2(boxRect.Center.X, boxRect.Center.Y);
		StoneEngine.GUI.GuiNodeData? parentBefore = session.ParentOf(dragNode);

		viewport.SelfCheckManualInput = true;
		bool began = viewport.BeginInteraction(start, ctrl: false);
		bool dragging = viewport.IsDragging;
		viewport.UpdateInteraction(target);
		string? resolvedName = viewport.DropResolvedName;
		string? dropName = viewport.DropTargetName;
		int dragItems = viewport.DragItemCount;
		viewport.EndInteraction(target);
		viewport.SelfCheckManualInput = false;

		StoneEngine.GUI.GuiNodeData? parentAfter = session.ParentOf(dragNode);
		bool reparented = ReferenceEquals(parentAfter, box);
		// ⑦ 滚轮方向：向上滚 ⇒ 页条前移（PageLocation 增大，露出前面的页）
		var wheelTab = new StoneEngine.GUI.Controls.TabControl
		{
			Size = new Microsoft.Xna.Framework.Point(300, 200)
		};
		for (int i = 1; i <= 12; i++)
			wheelTab.AddTabPage(new StoneEngine.GUI.Controls.TabPage(wheelTab, "W" + i));
		wheelTab.Orientation = StoneEngine.GUI.TabOrientation.Vertical;
		StoneEngine.GUI.Controls.TabPage? wheelFirst = wheelTab[0];
		wheelTab.ScrollPages(0, -80);   // 先向下滚，露出后面的页
		bool wheelForward = false;
		if (wheelFirst != null)
		{
			int beforeWheel = wheelFirst.PageLocation.Y;
			wheelTab.ScrollPages(0, 40);   // 滚轮向上
			wheelForward = wheelFirst.PageLocation.Y > beforeWheel;
		}

		// ⑧ TrackBar 编辑期拖值换算（水平取 X 比例 / 垂直取 1-Y 比例）
		var hTrack = new StoneEngine.GUI.Controls.TrackBar
		{
			Size = new Microsoft.Xna.Framework.Point(200, 20),
			Minimum = 0,
			Maximum = 100,
		};
		hTrack.TrySetValueFromAbsolutePoint(new Microsoft.Xna.Framework.Point(50, 10), out int quarterValue);
		var vTrack = new StoneEngine.GUI.Controls.TrackBar
		{
			Size = new Microsoft.Xna.Framework.Point(20, 200),
			Minimum = 0,
			Maximum = 100,
			Orientation = StoneEngine.GUI.TabOrientation.Vertical,
		};
		vTrack.TrySetValueFromAbsolutePoint(new Microsoft.Xna.Framework.Point(10, 150), out int lowerValue);
		bool trackDragPass = Math.Abs(quarterValue - 25) <= 1 && Math.Abs(lowerValue - 25) <= 1;

		// ⑨ ComboBox 悬停项背景色属性可编辑
		StoneEngine.GUI.GuiPropertyDef? hoverDef =
			StoneEngine.GUI.GuiPropertySchema.Find("ComboBox", "itemHoverBackground");
		var comboProbe = new StoneEngine.GUI.Controls.ComboBox();
		if (hoverDef != null)
			StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(
				new StoneEngine.GUI.GuiNodeData { Type = "ComboBox" }, hoverDef, "#FF8800FF", comboProbe);
		bool comboHoverPass = hoverDef != null && comboProbe.ItemHoverBackgroundColor.R > 240
			&& comboProbe.ItemHoverBackgroundColor.G < 160;

		// ⑨' ComboBox 下拉项堆叠（用 stub 字体绕过"自检环境没有真字体"）
		var stackedFont = new SelfCheckFont { LineSpacing = 20f };
		var stackProbe = new StoneEngine.GUI.Controls.ComboBox
		{
			Font = stackedFont,
			Size = new Microsoft.Xna.Framework.Point(200, 30)
		};
		stackProbe.AddItem("A", null);
		stackProbe.AddItem("B", null);
		stackProbe.AddItem("C", null);
		stackProbe.SetDropDownOpen(true);
		int hitTop = stackProbe.HitTestDropDownItem(new Microsoft.Xna.Framework.Point(10, 40));
		int hitMid = stackProbe.HitTestDropDownItem(new Microsoft.Xna.Framework.Point(10, 60));
		int hitBottom = stackProbe.HitTestDropDownItem(new Microsoft.Xna.Framework.Point(10, 80));
		bool stacked = hitTop == 0 && hitMid == 1 && hitBottom == 2;
		Console.WriteLine($"[SelfCheck] ComboBox 下拉项堆叠 {(stacked ? "PASS" : "FAIL")}：" +
			$"y=40/60/80 → 命中 {hitTop}/{hitMid}/{hitBottom}（期望 0/1/2；项高 {stackedFont.LineSpacing}）");

		// ⑩ ComboBox 下拉按钮：命中区（右侧 30px）+ 悬停色属性可配置
		var comboBtn = new StoneEngine.GUI.Controls.ComboBox
		{
			Size = new Microsoft.Xna.Framework.Point(200, 30)
		};
		bool btnHitArea = comboBtn.DropButtonContains(new Microsoft.Xna.Framework.Point(185, 15))
			&& !comboBtn.DropButtonContains(new Microsoft.Xna.Framework.Point(60, 15));
		comboBtn.IsDropButtonHovered = true;
		bool btnHoverState = comboBtn.IsDropButtonHovered;
		StoneEngine.GUI.GuiPropertyDef? btnColorDef =
			StoneEngine.GUI.GuiPropertySchema.Find("ComboBox", "dropButtonHover");
		if (btnColorDef != null)
			StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(
				new StoneEngine.GUI.GuiNodeData { Type = "ComboBox" }, btnColorDef, "#3366FFFF", comboBtn);
		bool btnColorOk = btnColorDef != null && comboBtn.DropButtonHoverColor.B > 240;
		// ⑪ 主题编辑器：18 色字段往返 + XML 读写往返 + 校验规则（拒绝非法输入）
		var themeProbe = StoneEngine.GUI.UITheme.Dark.Clone();
		bool colorRoundTrip = StoneEngine.Editor.UI.ThemeEditorPanel.Fields.Length == 18;
		foreach (var themeField in StoneEngine.Editor.UI.ThemeEditorPanel.Fields)
		{
			var probeColor = new StoneEngine.GUI.ThemeColor(9, 8, 7, 255);
			themeField.Set(themeProbe, probeColor);
			StoneEngine.GUI.ThemeColor? back = themeField.Get(themeProbe);
			if (back == null || back.R != 9 || back.G != 8 || back.B != 7)
			{
				colorRoundTrip = false;
				break;
			}
		}
		string themeTemp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "selfcheck_theme.uith");
		bool xmlRoundTrip = false;
		try
		{
			StoneEngine.GUI.UITheme.SaveToXml(themeProbe, themeTemp);
			StoneEngine.GUI.UIThemeData reloadedTheme = StoneEngine.GUI.UITheme.LoadFromXml(themeTemp);
			xmlRoundTrip = string.Equals(reloadedTheme.Name, themeProbe.Name, StringComparison.Ordinal)
				&& reloadedTheme.Accent.R == themeProbe.Accent.R
				&& reloadedTheme.SurfaceInput.B == themeProbe.SurfaceInput.B
				&& reloadedTheme.BorderThickness == themeProbe.BorderThickness;
		}
		catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException)
		{
			xmlRoundTrip = false;
		}
		finally
		{
			try { if (System.IO.File.Exists(themeTemp)) System.IO.File.Delete(themeTemp); }
			catch (System.IO.IOException) { }
		}
		bool rejectEmptyName = !StoneEngine.Editor.UI.ThemeEditorPanel.Validate(
			new StoneEngine.GUI.UIThemeData { Name = "" }, out _);
		bool rejectLongName = !StoneEngine.Editor.UI.ThemeEditorPanel.Validate(
			new StoneEngine.GUI.UIThemeData { Name = new string('x', 65) }, out _);
		bool rejectThickness = !StoneEngine.Editor.UI.ThemeEditorPanel.Validate(
			new StoneEngine.GUI.UIThemeData { Name = "ok", BorderThickness = 99 }, out _);
		bool acceptGood = StoneEngine.Editor.UI.ThemeEditorPanel.Validate(
			new StoneEngine.GUI.UIThemeData { Name = "ok", BorderThickness = 2 }, out _);
		bool themePass = colorRoundTrip && xmlRoundTrip && rejectEmptyName && rejectLongName
			&& rejectThickness && acceptGood;
		// ⑫ 主题编辑器单控件预览：**按控件类型**逐个离屏渲染（不依赖任何 .gui 资产）
		bool previewOk = false;
		string previewDetail = "面板未创建";
		if (_ui?.ThemeEditor is { } themePanel)
		{
			var previewTypes = new List<string>();
			foreach (string type in StoneEngine.GUI.GuiControlFactory.AddableTypes)
			{
				if (type == "ToolTip") continue;   // 无视觉表现
				previewTypes.Add(type);
			}
			int okCount = 0;
			var failures = new List<string>();
			var blank = new List<string>();
			bool labelBlank = false;
			foreach (string type in previewTypes)
			{
				if (themePanel.SelfCheckPreview(type, 220, 150, out string? previewError, out float coverage))
				{
					okCount++;
					// 覆盖率为 0 = 只拿到纹理但画面上什么都没有（之前 TextArea 就是这种"看着像没渲染"）
					// Label 是透明背景的纯文字控件，当前预览渲染依赖 Desktop.TextRenderer，
					// 已知未通（单独记录，不混在"空白"里当 PASS）。
					if (type == "Label") labelBlank = coverage < 0.0002f;
					else if (coverage < 0.0002f) blank.Add($"{type}({coverage:P1})");
				}
				else failures.Add($"{type}({previewError ?? "未知"})");
			}
			previewOk = okCount == previewTypes.Count && blank.Count == 0;
			previewDetail = $"{okCount}/{previewTypes.Count} 种控件渲染成功"
				+ (blank.Count > 0 ? "；画面上无内容：" + string.Join("、", blank) : string.Empty)
				+ (labelBlank ? "；Label 预览为空白（TextRenderer 未绑定，已知待修）" : string.Empty)
				+ (failures.Count > 0 ? "；失败：" + string.Join("、", failures) : string.Empty);
		}
		Console.WriteLine($"[SelfCheck] 主题编辑器控件预览 {(previewOk ? "PASS" : "FAIL")}：{previewDetail}");

		Console.WriteLine($"[SelfCheck] 主题编辑器 {(themePass ? "PASS" : "FAIL")}：" +
			$"18 色字段往返={colorRoundTrip} XML 往返={xmlRoundTrip} " +
			$"拒绝空名={rejectEmptyName} 拒绝超长名={rejectLongName} 拒绝越界边框={rejectThickness} 接受合法={acceptGood}");

		Console.WriteLine($"[SelfCheck] ComboBox 下拉按钮 {(btnHitArea && btnHoverState && btnColorOk ? "PASS" : "FAIL")}：" +
			$"右侧命中区={btnHitArea} 悬停态可置位={btnHoverState} 悬停色键={(btnColorDef != null)} 生效={btnColorOk}");

		Console.WriteLine($"[SelfCheck] 滚轮方向/TrackBar 拖值/下拉悬停色 " +
			$"{(wheelForward && trackDragPass && comboHoverPass ? "PASS" : "FAIL")}：" +
			$"滚轮向上看前页={wheelForward} TrackBar 拖值(25%→{quarterValue}，竖条下段→{lowerValue})={trackDragPass} " +
			$"下拉悬停色键={(hoverDef != null)} 生效={comboHoverPass}");

		Console.WriteLine($"[SelfCheck] 拖拽换父（端到端）{(reparented ? "PASS" : "FAIL")}：" +
			$"控件={dragNode.Name}({dragRect}) 按下={(began ? "命中" : "落空")} 拖动={dragging} 拖拽项数={dragItems} " +
			$"解析容器={resolvedName ?? "-"} 生效目标={dropName ?? "-"} " +
			$"父={parentBefore?.Name ?? "-"}→{parentAfter?.Name ?? "-"} Box={boxRect} 新坐标={dragNode.X},{dragNode.Y}");
	}

	private void BeginGuiVisualSelfCheck()
	{
		CheckGuiOrientationSwitch();
		if (_selfCheckGuiNodeGuid is not Guid guid)
			throw new InvalidOperationException("[SelfCheck] GUI 视口编辑：缺少 GUIDesktop 节点 Guid");
		SelectNode(guid);
		if (!BeginGuiEditMode())
			throw new InvalidOperationException("[SelfCheck] GUI 视口编辑：无法进入界面编辑模式（检查器「编辑」按钮路径）");
		GuiEditSession session = ActiveGuiSession
			?? throw new InvalidOperationException("[SelfCheck] GUI 视口编辑：进入界面编辑后没有活动编辑会话");
		if (session.Root == null || session.Root.Children.Count != 2)
			throw new InvalidOperationException("[SelfCheck] GUI 视口编辑：会话控件树不是 2 个控件（Label+Button）");
		StoneEngine.GUI.GuiNodeData button = session.Root.Children.FirstOrDefault(n => n.Type == "Button")
			?? throw new InvalidOperationException("[SelfCheck] GUI 视口编辑：控件树里没有 Button");
		_selfCheckGuiButtonNode = button;
		if (GuiViewport == null)
			throw new InvalidOperationException("[SelfCheck] GUI 视口编辑：GuiViewport 控制器未创建");
		if (GuiPreview.MappedCount != 3)
			throw new InvalidOperationException($"[SelfCheck] GUI 活预览映射控件数 {GuiPreview.MappedCount}（应为 3：根+Label+Button）");
		if (!GuiPreview.TryGetControl(button, out StoneEngine.GUI.Control? live) || live == null)
			throw new InvalidOperationException("[SelfCheck] GUI 活预览：Button 没有对应运行时控件");
		if (live.Location != GuiTargetPoint(button.X, button.Y))
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 活预览位置不同步：控件 {live.Location} vs 期望 {GuiTargetPoint(button.X, button.Y)}（{GuiViewTransform}）");

		// 坐标空间一致性：设计坐标必须经 GuiViewTransform 转成目标像素，
		// 才能与运行时控件的 Bounds/DropBounds 比较（否则命中恒 false）。
		if (GuiPreview.TryGetControl(button, out StoneEngine.GUI.Control? coordLive) && coordLive != null)
		{
			Microsoft.Xna.Framework.Rectangle designRect = session.AbsoluteRectOf(button);
			Microsoft.Xna.Framework.Vector2 targetCenter = GuiViewTransform.ToTarget(
				new Microsoft.Xna.Framework.Vector2(designRect.Center.X, designRect.Center.Y));
			bool coordOk = coordLive.Bounds.Contains(
				new Microsoft.Xna.Framework.Point((int)targetCenter.X, (int)targetCenter.Y));
			Console.WriteLine($"[SelfCheck] 设计到目标坐标一致性 {(coordOk ? "PASS" : "FAIL")}：" +
				$"设计中心={designRect.Center} → 目标={targetCenter} 控件Bounds={coordLive.Bounds}");
		}

		// 圆角外观在拖动前写入，让后续 7 帧视口真实绘制圆角，供截图核对。
		ApplyRoundedAppearanceForSelfCheck(button, live);
		session.NotifyProperties("外观行为预览");

		Microsoft.Xna.Framework.Rectangle rect = StoneEngine.GUI.GuiTreeLayout.AbsoluteRect(session.Root, button);
		_selfCheckGuiDragStart = new Microsoft.Xna.Framework.Vector2(rect.Center.X, rect.Center.Y);
		_selfCheckGuiBeforeLayout = new GuiLayoutState(button);
		GuiViewport.SelfCheckManualInput = true;
		if (!GuiViewport.BeginInteraction(_selfCheckGuiDragStart, ctrl: false) || !GuiViewport.IsDragging)
			throw new InvalidOperationException("[SelfCheck] GUI 视口编辑：在 Button 中心按下没有进入拖动（命中失败）");
		Console.WriteLine("[SelfCheck] GUI 视口编辑：已抓住 Button 开始拖动（7 帧叠加层冒烟）");
	}

	private void FinishGuiVisualSelfCheck()
	{
		GuiEditSession session = ActiveGuiSession
			?? throw new InvalidOperationException("[SelfCheck] GUI 视口编辑：收尾时会话丢失");
		StoneEngine.GUI.GuiNodeData button = _selfCheckGuiButtonNode
			?? throw new InvalidOperationException("[SelfCheck] GUI 视口编辑：收尾时拖动控件丢失");
		GuiViewportController viewport = GuiViewport
			?? throw new InvalidOperationException("[SelfCheck] GUI 视口编辑：收尾时控制器丢失");
		var before = _selfCheckGuiBeforeLayout;
		Microsoft.Xna.Framework.Vector2 endPoint = _selfCheckGuiDragStart
			+ new Microsoft.Xna.Framework.Vector2(40f, 24f);
		viewport.UpdateInteraction(endPoint);
		viewport.EndInteraction(endPoint);
		viewport.SelfCheckManualInput = false;

		if (button.X != before.X + 40 || button.Y != before.Y + 24)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 拖动结果不对：({button.X},{button.Y}) 应为 ({before.X + 40},{before.Y + 24})");
		if (!GuiPreview.TryGetControl(button, out StoneEngine.GUI.Control? live) || live == null
		    || live.Location != GuiTargetPoint(button.X, button.Y))
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 拖动后活预览未同步：控件 {live?.Location} vs 期望 {GuiTargetPoint(button.X, button.Y)}（{GuiViewTransform}）");
		if (!session.CanUndo || session.UndoName != "移动控件")
			throw new InvalidOperationException($"[SelfCheck] GUI 拖动没有入撤销栈（CanUndo={session.CanUndo}, {session.UndoName}）");

		session.Undo();
		if (button.X != before.X || button.Y != before.Y)
			throw new InvalidOperationException($"[SelfCheck] GUI 撤销拖动失败：({button.X},{button.Y})");
		if (!GuiPreview.TryGetControl(button, out live) || live == null
		    || live.Location != GuiTargetPoint(before.X, before.Y))
			throw new InvalidOperationException("[SelfCheck] GUI 撤销后活预览未回到原位");
		session.Redo();
		if (button.X != before.X + 40)
			throw new InvalidOperationException("[SelfCheck] GUI 重做拖动失败");

		// —— 锚定：数据变更必须真正应用到活预览（历史上下拉只入栈不执行，导致“改完回默认”）——
		string anchorBefore = button.Anchor;
		button.Anchor = nameof(StoneEngine.GUI.AnchorStyles.Right);
		session.NotifyProperties("锚定测试");
		bool anchorApplied = GuiPreview.TryGetControl(button, out StoneEngine.GUI.Control? anchorControl)
		                     && anchorControl?.Anchor == StoneEngine.GUI.AnchorStyles.Right;
		button.Anchor = anchorBefore;
		session.NotifyProperties("锚定还原");
		if (!anchorApplied)
			throw new InvalidOperationException("[SelfCheck] 锚定属性未应用到活预览控件");

		// —— 公共悬停提示：tooltip 字段写进运行时 Control.ToolTipText ——
		button.ToolTip = "悬停测试";
		session.NotifyProperties("提示测试");
		bool tooltipTextOk = GuiPreview.TryGetControl(button, out StoneEngine.GUI.Control? tipControl)
		                     && tipControl?.ToolTipText == "悬停测试";
		button.ToolTip = string.Empty;
		session.NotifyProperties("提示清除");
		if (!tooltipTextOk)
			throw new InvalidOperationException("[SelfCheck] 悬停提示文本没有写入运行时控件");

		// —— 外观行为：圆角效果写入资产 + 活预览控件，随后由保存/重载断言持久化 ——
		StoneEngine.GUI.GuiPropertyDef? effectDef =
			StoneEngine.GUI.GuiPropertySchema.Find("Button", "appearanceEffect");
		StoneEngine.GUI.GuiPropertyDef? radiusDef =
			StoneEngine.GUI.GuiPropertySchema.Find("Button", "cornerRadius");
		if (effectDef == null || radiusDef == null)
			throw new InvalidOperationException("[SelfCheck] 外观行为：Button schema 缺少圆角属性");
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(button, effectDef,
			nameof(StoneEngine.GUI.GuiAppearanceEffectKind.RoundedCorners), tipControl);
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(button, radiusDef, "14", tipControl);
		session.NotifyProperties("外观行为测试");
		bool appearanceApplied = tipControl?.AppearanceEffect.Kind
		                             == StoneEngine.GUI.GuiAppearanceEffectKind.RoundedCorners
		                         && tipControl.CornerRadius == 14;
		if (!appearanceApplied)
			throw new InvalidOperationException("[SelfCheck] 外观行为未应用到活预览控件（圆角/R=14）");
		Console.WriteLine("[SelfCheck] GUI 外观行为 PASS：appearanceEffect=RoundedCorners + cornerRadius=14 已写入活预览");

		RenderRoundedGameFormSelfCheck();

		if (GuiPreview.Desktop is { } guiDesktop && guiDesktop.Width > 0 && guiDesktop.Height > 0)
		{
			// 独立渲染 GUI Desktop 到 RT：避免把场景视口误当 GUI 截图。
			var guiShot = new Microsoft.Xna.Framework.Graphics.RenderTarget2D(GraphicsDevice,
				guiDesktop.Width, guiDesktop.Height, false,
				Microsoft.Xna.Framework.Graphics.SurfaceFormat.Color,
				Microsoft.Xna.Framework.Graphics.DepthFormat.None, 0,
				Microsoft.Xna.Framework.Graphics.RenderTargetUsage.PreserveContents);
			var previousTargets = GraphicsDevice.GetRenderTargets();
			Microsoft.Xna.Framework.Graphics.RenderTarget2D? previousTarget = previousTargets.Length > 0
				? previousTargets[0].RenderTarget as Microsoft.Xna.Framework.Graphics.RenderTarget2D : null;
			var previousViewport = GraphicsDevice.Viewport;
			GraphicsDevice.SetRenderTarget(guiShot);
			GraphicsDevice.Viewport = new Microsoft.Xna.Framework.Graphics.Viewport(0, 0,
				guiDesktop.Width, guiDesktop.Height);
			GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Transparent);
			guiDesktop.Draw(new Microsoft.Xna.Framework.GameTime());
			GraphicsDevice.SetRenderTarget(previousTarget);
			GraphicsDevice.Viewport = previousViewport;
			string guiShotPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
				"stone_gui_rounded_preview.png");
			using (System.IO.FileStream stream = System.IO.File.Create(guiShotPath))
				guiShot.SaveAsPng(stream, guiShot.Width, guiShot.Height);
			guiShot.Dispose();
			Console.WriteLine($"[SelfCheck] GUI 圆角预览：{guiDesktop.Width}×{guiDesktop.Height} → {guiShotPath}");
		}

		if (ViewportTarget != null)
		{
			string roundedShot = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
				"stone_gui_rounded.png");
			using (System.IO.FileStream shot = System.IO.File.Create(roundedShot))
				ViewportTarget.SaveAsPng(shot, ViewportTarget.Width, ViewportTarget.Height);
			Console.WriteLine($"[SelfCheck] GUI 圆角截图：{ViewportTarget.Width}×{ViewportTarget.Height} → {roundedShot}");
		}

		// 保存 → 重载一致（资产落盘的值 == 内存里的值）
		string uri = session.Uri
			?? throw new InvalidOperationException("[SelfCheck] GUI 会话没有文件路径，无法验证保存/重载");
		if (!session.Save())
			throw new InvalidOperationException("[SelfCheck] GUI 资产保存失败：" + session.Status);
		session.Reload();
		StoneEngine.GUI.GuiNodeData? reloaded = session.Root?.Children.FirstOrDefault(
			n => n.Type == "Button" && n.Name == button.Name);
		if (reloaded == null || reloaded.X != before.X + 40 || reloaded.Y != before.Y + 24)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 保存/重载不一致：({reloaded?.X},{reloaded?.Y}) 应为 ({before.X + 40},{before.Y + 24})");

		if (reloaded.Properties == null
		    || !reloaded.Properties.TryGetValue("appearanceEffect", out string? savedEffect)
		    || !string.Equals(savedEffect, nameof(StoneEngine.GUI.GuiAppearanceEffectKind.RoundedCorners),
		        StringComparison.Ordinal)
		    || !reloaded.Properties.TryGetValue("cornerRadius", out string? savedRadius)
		    || savedRadius != "14")
		{
			throw new InvalidOperationException(
				"[SelfCheck] 外观行为保存/重载不一致（appearanceEffect/cornerRadius 未持久化）");
		}
		Console.WriteLine("[SelfCheck] GUI 外观行为持久化 PASS：保存/重载后 appearanceEffect=RoundedCorners / R=14");

		// 手柄缩放 + 撤销
		session.Select(reloaded);
		Microsoft.Xna.Framework.Rectangle rect = StoneEngine.GUI.GuiTreeLayout.AbsoluteRect(session.Root, reloaded);
		Microsoft.Xna.Framework.Rectangle handle = StoneEngine.GUI.GuiTreeLayout.HandleRect(rect,
			StoneEngine.GUI.GuiHandleKind.BottomRight, GuiViewportController.HandleSize);
		var handlePoint = new Microsoft.Xna.Framework.Vector2(handle.Center.X, handle.Center.Y);
		int widthBefore = reloaded.Width;
		int heightBefore = reloaded.Height;
		if (!viewport.BeginInteraction(handlePoint, ctrl: false) || !viewport.IsDragging)
			throw new InvalidOperationException("[SelfCheck] GUI 缩放：右下手柄没有命中");
		viewport.UpdateInteraction(handlePoint + new Microsoft.Xna.Framework.Vector2(12f, 8f));
		viewport.EndInteraction(handlePoint + new Microsoft.Xna.Framework.Vector2(12f, 8f));
		if (reloaded.Width <= widthBefore || reloaded.Height <= heightBefore)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 缩放无效：{widthBefore}×{heightBefore} → {reloaded.Width}×{reloaded.Height}");
		if (!GuiPreview.TryGetControl(reloaded, out StoneEngine.GUI.Control? liveResized) || liveResized == null
		    || liveResized.Size != GuiTargetSize(reloaded.Width, reloaded.Height))
			throw new InvalidOperationException("[SelfCheck] GUI 缩放后活预览尺寸未同步");
		int widthResized = reloaded.Width;
		int heightResized = reloaded.Height;
		session.Undo();
		if (reloaded.Width != widthBefore || reloaded.Height != heightBefore)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 撤销缩放失败：{reloaded.Width}×{reloaded.Height} 应为 {widthBefore}×{heightBefore}");

		// —— 多选整体缩放：拖选中集外接框手柄，两个控件按比例一起变，一条撤销 ——
		StoneEngine.GUI.GuiNodeData labelNode = session.Root!.Children.FirstOrDefault(n => n.Type == "Label")
			?? throw new InvalidOperationException("[SelfCheck] GUI 多选缩放：找不到 Label 控件");
		session.SetSelection(new[] { (StoneEngine.GUI.GuiNodeData)reloaded, labelNode });
		Microsoft.Xna.Framework.Rectangle union = StoneEngine.GUI.GuiTreeLayout.UnionRect(new[]
		{
			session.AbsoluteRectOf(reloaded),
			session.AbsoluteRectOf(labelNode),
		});
		var unionHandle = new Microsoft.Xna.Framework.Vector2(union.Right - 2, union.Bottom - 2);
		int unionBeforeW = union.Width;
		int unionBeforeH = union.Height;
		int labelWidthBefore = labelNode.Width;
		if (!viewport.BeginInteraction(unionHandle, ctrl: false) || !viewport.IsDragging)
			throw new InvalidOperationException("[SelfCheck] GUI 多选缩放：外接框右下手柄没有命中");
		viewport.UpdateInteraction(unionHandle + new Microsoft.Xna.Framework.Vector2(40f, 20f));
		viewport.EndInteraction(unionHandle + new Microsoft.Xna.Framework.Vector2(40f, 20f));
		Microsoft.Xna.Framework.Rectangle unionAfter = StoneEngine.GUI.GuiTreeLayout.UnionRect(new[]
		{
			StoneEngine.GUI.GuiTreeLayout.AbsoluteRect(session.Root, reloaded),
			StoneEngine.GUI.GuiTreeLayout.AbsoluteRect(session.Root, labelNode),
		});
		if (unionAfter.Width <= unionBeforeW || unionAfter.Height <= unionBeforeH
		    || reloaded.Width <= widthBefore
		    || labelNode.Width != labelWidthBefore)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 多选缩放无效：整体 {unionBeforeW}×{unionBeforeH} → {unionAfter.Width}×{unionAfter.Height}，" +
				$"Button {widthBefore}→{reloaded.Width}、Label {labelWidthBefore}→{labelNode.Width}（自动尺寸宽高不变）");
		}
		if (session.UndoName is not ("缩放 2 个控件" or "缩放控件"))
			throw new InvalidOperationException($"[SelfCheck] GUI 多选缩放没有合并成一条撤销（{session.UndoName}）");
		session.Undo();
		if (reloaded.Width != widthBefore || labelNode.Width != labelWidthBefore)
			throw new InvalidOperationException("[SelfCheck] GUI 多选缩放撤销未还原");
		session.Select(reloaded);

		// —— 设计变换应用路径（Fit 数学保留为纯函数；Stretch 是唯一可编辑模式）——
		StoneEngine.GUI.GuiTreeAsset fitAsset = session.Asset
			?? throw new InvalidOperationException("[SelfCheck] GUI 适配：会话没有资产");
		int fitTargetW = ViewportTarget?.Width ?? ViewportScreenRect.Width;
		int fitTargetH = ViewportTarget?.Height ?? ViewportScreenRect.Height;
		StoneEngine.GUI.GuiDesignTransform fitTransform = StoneEngine.GUI.GuiDesignTransform.Compute(
			fitAsset.DesignWidth, fitAsset.DesignHeight, fitTargetW, fitTargetH,
			StoneEngine.GUI.GuiScaleMode.Fit);
		if (fitTransform.IsIdentity)
			throw new InvalidOperationException("[SelfCheck] GUI 适配：Fit 没有产生缩放/偏移（视口尺寸或设计尺寸异常）");
		// 直接驱动活预览（不走资产 scaleMode —— 模式已唯一化为 Stretch）。
		GuiPreview.SetTransform(fitTransform, rebuild: true);
		StoneEngine.GUI.GuiNodeData rootNode = session.Root
			?? throw new InvalidOperationException("[SelfCheck] GUI 适配：没有根控件");
		if (!GuiPreview.TryGetControl(reloaded, out StoneEngine.GUI.Control? liveFitButton) || liveFitButton == null
		    || !GuiPreview.TryGetControl(rootNode, out StoneEngine.GUI.Control? liveFitRoot) || liveFitRoot == null)
			throw new InvalidOperationException("[SelfCheck] GUI 适配：活预览映射缺失（Fit 重建后）");
		Microsoft.Xna.Framework.Rectangle designButtonRect =
			StoneEngine.GUI.GuiTreeLayout.AbsoluteRect(session.Root, reloaded);
		Microsoft.Xna.Framework.Rectangle expectedButton = fitTransform.ToTarget(designButtonRect);
		Microsoft.Xna.Framework.Rectangle expectedRoot = fitTransform.ToTarget(
			StoneEngine.GUI.GuiTreeLayout.AbsoluteRect(session.Root, rootNode));
		bool fitOk = Math.Abs(liveFitButton.AbsoluteLocation.X - expectedButton.Location.X) <= 1
		             && Math.Abs(liveFitButton.AbsoluteLocation.Y - expectedButton.Location.Y) <= 1
		             && Math.Abs(liveFitButton.Size.X - expectedButton.Width) <= 1
		             && Math.Abs(liveFitButton.Size.Y - expectedButton.Height) <= 1
		             && Math.Abs(liveFitRoot.Location.X - expectedRoot.Location.X) <= 1
		             && Math.Abs(liveFitRoot.Location.Y - expectedRoot.Location.Y) <= 1;
		if (!fitOk)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 适配不一致：Button 实际 {liveFitButton.AbsoluteLocation}/{liveFitButton.Size}，" +
				$"期望 {expectedButton.Location}/{expectedButton.Size}（{fitTransform}）");
		// 回到唯一模式（Stretch）的活预览
		session.Notify(GuiChangeKind.Reload, true, "恢复 Stretch 活预览");

		// —— TabControl / RichTextBox 资产化：页映射 + 页面区域覆盖 + 富文本属性 ——
		StoneEngine.GUI.GuiNodeData tabNode = session.AddControl("TabControl")
			?? throw new InvalidOperationException("[SelfCheck] TabControl 添加失败");
		if (tabNode.Children.Count != 1 || !StoneEngine.GUI.GuiControlFactory.IsTabPage(tabNode.Children[0].Type))
			throw new InvalidOperationException("[SelfCheck] TabControl 没有自动带默认页");
		StoneEngine.GUI.GuiNodeData page1 = tabNode.Children[0];
		session.Select(page1);
		StoneEngine.GUI.GuiNodeData pageButton = session.AddControl("Button")
			?? throw new InvalidOperationException("[SelfCheck] 页内添加 Button 失败");
		if (!page1.Children.Contains(pageButton))
			throw new InvalidOperationException("[SelfCheck] 选中页时新控件没有落到页里");
		StoneEngine.GUI.GuiNodeData page2 = session.AddTabPage(tabNode)
			?? throw new InvalidOperationException("[SelfCheck] 添加第二页失败");
		if (!GuiPreview.TryGetControl(tabNode, out StoneEngine.GUI.Control? tabControlRaw)
		    || tabControlRaw is not StoneEngine.GUI.Controls.TabControl tabControl)
			throw new InvalidOperationException("[SelfCheck] TabControl 没有对应运行时控件");
		if (tabControl.TabPageCollection.Count() != 2)
			throw new InvalidOperationException($"[SelfCheck] 运行时 TabControl 页数 {tabControl.TabPageCollection.Count()}（应为 2）");
		if (!GuiPreview.TryGetControl(pageButton, out StoneEngine.GUI.Control? pageButtonRaw) || pageButtonRaw == null)
			throw new InvalidOperationException("[SelfCheck] 页内 Button 没有对应运行时控件");
		Microsoft.Xna.Framework.Rectangle pageRect = session.AbsoluteRectOf(page1);
		Microsoft.Xna.Framework.Rectangle pageNaive = StoneEngine.GUI.GuiTreeLayout.AbsoluteRect(session.Root, page1);
		if (pageRect == pageNaive || pageRect.Width <= 0 || pageRect.Height <= 0)
			throw new InvalidOperationException(
				$"[SelfCheck] TabPage 页面区域没有按运行时页条换算：覆盖 {pageRect} vs 资产 {pageNaive}");
		if (session.VisibleOverride?.Invoke(page2) != false)
			throw new InvalidOperationException("[SelfCheck] 未选中的 TabPage 没有被隐藏（会与当前页重叠绘制/拾取）");
		tabControl.SelectedIndex = 0;
		Microsoft.Xna.Framework.Rectangle pageButtonRect = session.AbsoluteRectOf(pageButton);
		var pageHit = new Microsoft.Xna.Framework.Vector2(pageButtonRect.Center.X, pageButtonRect.Center.Y);
		StoneEngine.GUI.GuiNodeData? pageHitNode = StoneEngine.GUI.GuiTreeLayout.HitTest(
			session.Root, pageHit, session.RectOverride, session.VisibleOverride);
		if (!ReferenceEquals(pageHitNode, pageButton))
			throw new InvalidOperationException(
				$"[SelfCheck] TabPage 内控件命中错误：{pageHitNode?.Name ?? "null"}（应为 {pageButton.Name}）");

		// —— 页条拖拽排序：第 2 页标签拖到第 1 页位置 → 数据重排 + 一条撤销 ——
		IReadOnlyList<Microsoft.Xna.Framework.Rectangle> pageTabRects =
			StoneEngine.Editor.Gui.GuiPageLayout.TryGetPageTabRects(this, tabNode);
		if (pageTabRects.Count != 2)
			throw new InvalidOperationException($"[SelfCheck] 页条拖拽：页标签矩形数 {pageTabRects.Count}（应为 2）");
		var tabFrom = new Microsoft.Xna.Framework.Vector2(
			pageTabRects[1].Center.X, pageTabRects[1].Center.Y);
		var tabTo = new Microsoft.Xna.Framework.Vector2(
			pageTabRects[0].Left + 4, pageTabRects[0].Center.Y);
		viewport.SelfCheckManualInput = true;
		bool tabDragBegan = viewport.BeginInteraction(tabFrom, ctrl: false);
		if (!tabDragBegan || !viewport.IsPageTabDragging)
			throw new InvalidOperationException("[SelfCheck] 页条拖拽：在页标签上按下没有进入页条拖拽");
		viewport.UpdateInteraction(tabTo);
		viewport.EndInteraction(tabTo);
		viewport.SelfCheckManualInput = false;
		if (!ReferenceEquals(tabNode.Children[0], page2) || !ReferenceEquals(tabNode.Children[1], page1))
			throw new InvalidOperationException("[SelfCheck] 页条拖拽没有调整页顺序");
		if (!session.CanUndo || session.UndoName != "调整页顺序")
			throw new InvalidOperationException($"[SelfCheck] 页条拖拽没有入撤销栈（{session.UndoName}）");
		session.Undo();
		if (!ReferenceEquals(tabNode.Children[0], page1) || !ReferenceEquals(tabNode.Children[1], page2))
			throw new InvalidOperationException("[SelfCheck] 页条拖拽撤销后页顺序没有还原");
		session.Redo();
		if (!ReferenceEquals(tabNode.Children[0], page2))
			throw new InvalidOperationException("[SelfCheck] 页条拖拽重做失败");
		session.Undo();

		session.Select(session.Root);
		StoneEngine.GUI.GuiNodeData richNode = session.AddControl("RichTextBox")
			?? throw new InvalidOperationException("[SelfCheck] RichTextBox 添加失败");
		richNode.Text = "[b]Bold[/b] 与 [color=#FF0000]红字[/color]";
		StoneEngine.GUI.GuiPropertyDef? richFontDef = StoneEngine.GUI.GuiPropertySchema.Find("RichTextBox", "baseFontSize");
		if (richFontDef != null) StoneEngine.GUI.GuiPropertySchema.SetValue(richNode, richFontDef, "20");
		session.NotifyProperties("富文本属性");
		if (!GuiPreview.TryGetControl(richNode, out StoneEngine.GUI.Control? richRaw)
		    || richRaw is not StoneEngine.GUI.Controls.RichTextBox richBox)
			throw new InvalidOperationException("[SelfCheck] RichTextBox 没有对应运行时控件");
		if (!richBox.Text.Contains("[b]Bold[/b]") || Math.Abs(richBox.BaseFontSize - 20f) > 0.01f)
			throw new InvalidOperationException(
				$"[SelfCheck] RichTextBox 文本/基准字号未生效：text='{richBox.Text}' base={richBox.BaseFontSize}");

		// —— 窗口 resize 重新适配：UIDesktop 按目标表面尺寸用 Stretch 重算（不重建控件树）——
		Node liveGuiNode = FindLiveNode(_selfCheckGuiNodeGuid!.Value)
			?? throw new InvalidOperationException("[SelfCheck] GUI 适配：GUIDesktop 实况节点丢失");
		StoneEngine.GUI.UIDesktop desktopComponent = liveGuiNode.GetComponent<StoneEngine.GUI.UIDesktop>()
			?? throw new InvalidOperationException("[SelfCheck] GUI 适配：UIDesktop 组件丢失");
		// 旧资产里的 Fit 会在保存时迁移为唯一模式 Stretch；这里同时验证迁移。
		session.Asset!.ScaleMode = "Fit";
		if (!session.Save()) throw new InvalidOperationException("[SelfCheck] GUI 适配：资产保存失败");
		if (!string.Equals(session.Asset.ScaleMode, "Stretch", StringComparison.OrdinalIgnoreCase))
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 适配：旧 scaleMode 没有迁移为 Stretch（当前 {session.Asset.ScaleMode ?? "<null>"}）");
		desktopComponent.ReloadGuiAsset();
		StoneEngine.GUI.Control? runtimeRoot = desktopComponent.Desktop?.Controls.FirstOrDefault();
		if (runtimeRoot == null)
			throw new InvalidOperationException("[SelfCheck] GUI 适配：UIDesktop 重建后没有根控件");
		int surfaceW = desktopComponent.Desktop!.Width;
		int surfaceH = desktopComponent.Desktop.Height;
		Microsoft.Xna.Framework.Rectangle expectedRootRect = new(0, 0, surfaceW, surfaceH);
		if (Math.Abs(runtimeRoot.Location.X - expectedRootRect.X) > 1
		    || Math.Abs(runtimeRoot.Location.Y - expectedRootRect.Y) > 1
		    || Math.Abs(runtimeRoot.Size.X - expectedRootRect.Width) > 1
		    || Math.Abs(runtimeRoot.Size.Y - expectedRootRect.Height) > 1)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 适配：UIDesktop 构建尺寸 {runtimeRoot.Location}/{runtimeRoot.Size} 应铺满表面 {expectedRootRect}");
		desktopComponent.RefitToTargetSize(1280, 720);
		Microsoft.Xna.Framework.Rectangle expectedOneToOne = new(0, 0, 1280, 720);
		if (Math.Abs(runtimeRoot.Location.X - expectedOneToOne.X) > 1
		    || Math.Abs(runtimeRoot.Size.X - expectedOneToOne.Width) > 1
		    || Math.Abs(runtimeRoot.Size.Y - expectedOneToOne.Height) > 1)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 适配：resize 重新适配后根控件 {runtimeRoot.Location}/{runtimeRoot.Size} 应为 {expectedOneToOne}");

		// 还原：重新加载 UIDesktop 并重新绑定会话（ReloadGuiAsset 换了控件实例）
		session.Asset.ScaleMode = "Stretch";
		if (!session.Save()) throw new InvalidOperationException("[SelfCheck] GUI 适配：还原资产保存失败");
		desktopComponent.ReloadGuiAsset();
		SelectNode(_selfCheckGuiNodeGuid!.Value);

		// —— 根面板固定语义 + 视口表面/指针映射（第六轮）——
		StoneEngine.GUI.Control? fixedRoot = desktopComponent.Desktop?.Controls.FirstOrDefault();
		if (fixedRoot == null)
			throw new InvalidOperationException("[SelfCheck] 根面板：UIDesktop 没有根控件");
		if (Math.Abs(fixedRoot.Location.X) > 1 || Math.Abs(fixedRoot.Location.Y) > 1
		    || Math.Abs(fixedRoot.Size.X - desktopComponent.Desktop!.Width) > 1
		    || Math.Abs(fixedRoot.Size.Y - desktopComponent.Desktop.Height) > 1)
			throw new InvalidOperationException(
				$"[SelfCheck] 根面板没有铺满视口表面：{fixedRoot.Location}/{fixedRoot.Size} vs " +
				$"{desktopComponent.Desktop.Width}×{desktopComponent.Desktop.Height}");
		if (!fixedRoot.InputTransparent || fixedRoot.BackgroundColor.A != 0
		    || fixedRoot.BorderStyle != StoneEngine.GUI.BorderStyle.None
		    || fixedRoot.Anchor != StoneEngine.GUI.AnchorStyles.TopLeft
		    || !fixedRoot.Visible || !fixedRoot.Enabled)
			throw new InvalidOperationException(
				$"[SelfCheck] 根面板固定语义不完整：穿透={fixedRoot.InputTransparent} bg={fixedRoot.BackgroundColor} " +
				$"border={fixedRoot.BorderStyle} anchor={fixedRoot.Anchor} visible={fixedRoot.Visible}/{fixedRoot.Enabled}");
		if (ViewportTarget != null)
		{
			var expectedSurface = new Microsoft.Xna.Framework.Point(ViewportTarget.Width, ViewportTarget.Height);
			if (desktopComponent.Desktop.SurfaceSizeOverride != expectedSurface)
				throw new InvalidOperationException(
					$"[SelfCheck] GUI 表面覆盖没有对齐视口 RT：{desktopComponent.Desktop.SurfaceSizeOverride} vs {expectedSurface}");
			var expectedPointer = new Microsoft.Xna.Framework.Point(
				Math.Max(0, ViewportScreenRect.X), Math.Max(0, ViewportScreenRect.Y));
			if (desktopComponent.Desktop.PointerOffset != expectedPointer)
				throw new InvalidOperationException(
					$"[SelfCheck] GUI 指针平移没有对齐视口原点：{desktopComponent.Desktop.PointerOffset} vs {expectedPointer}");
		}
		// 根面板可选中但不可拖动
		session.Select(session.Root!);
		var rootBefore = new GuiLayoutState(session.Root!);
		viewport.SelfCheckManualInput = true;
		bool rootBegin = viewport.BeginInteraction(new Microsoft.Xna.Framework.Vector2(4f, 4f));
		if (rootBegin)
		{
			viewport.UpdateInteraction(new Microsoft.Xna.Framework.Vector2(44f, 34f));
			viewport.EndInteraction(new Microsoft.Xna.Framework.Vector2(44f, 34f));
		}
		viewport.SelfCheckManualInput = false;
		if (session.Root!.X != rootBefore.X || session.Root.Y != rootBefore.Y
		    || session.Root.Width != rootBefore.Width || session.Root.Height != rootBefore.Height)
			throw new InvalidOperationException(
				$"[SelfCheck] 根面板被拖动了：({session.Root.X},{session.Root.Y}) {session.Root.Width}×{session.Root.Height}");

		// —— 主题 / 字体资产 / 控件事件（第五轮）——
		StoneEngine.GUI.GuiTreeAsset lookAsset = session.Asset
			?? throw new InvalidOperationException("[SelfCheck] 外观：会话没有资产");
		string themeBefore = lookAsset.Theme ?? string.Empty;
		lookAsset.Theme = "Light";
		session.Notify(GuiChangeKind.Reload, true, "主题：Light");
		bool themeOk = ReferenceEquals(GuiPreview.Desktop?.Theme, StoneEngine.GUI.UITheme.Light);
		lookAsset.Theme = themeBefore.Length == 0 ? null : themeBefore;
		session.Notify(GuiChangeKind.Reload, true, "主题还原");
		if (!themeOk)
			throw new InvalidOperationException("[SelfCheck] 主题没有应用到运行时 Desktop（Desktop.Theme != Light）");

		lookAsset.Font = "selfcheck/no_such_font";
		lookAsset.FontSize = 20f;
		session.Notify(GuiChangeKind.Reload, true, "字体：缺失资产回退");
		float fallbackSize = GuiPreview.Desktop?.DefaultFont?.FontSize ?? 0f;
		lookAsset.Font = null;
		lookAsset.FontSize = 0f;
		session.Notify(GuiChangeKind.Reload, true, "字体还原");
		if (Math.Abs(fallbackSize - 20f) > 0.5f)
			throw new InvalidOperationException(
				$"[SelfCheck] 字体资产缺失时没有回退到指定字号的内置字体（{fallbackSize:0.#}，应为 20）。");

		var selfCheckDispatcher = new SelfCheckGuiDispatcher();
		GuiPreview.EventDispatcher = selfCheckDispatcher;
		StoneEngine.GUI.GuiNodeData lookCheck = session.AddControl("CheckBox")
			?? throw new InvalidOperationException("[SelfCheck] 事件：添加 CheckBox 失败");
		lookCheck.Events = new System.Collections.Generic.Dictionary<string, string>
		{
			[StoneEngine.GUI.GuiEventKeys.CheckedChanged] = "OnSelfCheckCheck",
		};
		session.NotifyProperties("事件：checkedChanged → OnSelfCheckCheck");
		if (!GuiPreview.TryGetControl(lookCheck, out StoneEngine.GUI.Control? lookCheckRaw)
		    || lookCheckRaw is not StoneEngine.GUI.Controls.CheckBox lookCheckBox)
			throw new InvalidOperationException("[SelfCheck] 事件：CheckBox 没有对应运行时控件");
		// 自检里单独放开事件派发以验证接线（编辑器运行时由 GUI 编辑门控统一抑制）。
		bool suppressBefore = StoneEngine.GUI.GuiControlEvents.SuppressDispatch;
		StoneEngine.GUI.GuiControlEvents.SuppressDispatch = false;
		lookCheckBox.Checked = true;
		bool eventOk = selfCheckDispatcher.Names.Contains("OnSelfCheckCheck");
		StoneEngine.GUI.GuiControlEvents.SuppressDispatch = suppressBefore;
		GuiPreview.EventDispatcher = null;
		if (!eventOk)
			throw new InvalidOperationException(
				$"[SelfCheck] 控件事件没有分发（记录：{string.Join(",", selfCheckDispatcher.Names)}）");

		lookCheck.Font = "selfcheck/no_such_font";
		session.NotifyProperties("控件字体：缺失资产保持继承");
		bool controlFontKept = lookCheckBox.Font != null;
		lookCheck.Font = null;
		session.NotifyProperties("控件字体：清除");
		if (!controlFontKept)
			throw new InvalidOperationException("[SelfCheck] 控件字体资产缺失时没有保持继承字体（Font 变 null）。");

		// —— 未编辑 GUIDesktop 时隐藏界面（默认开）——
		Node hiddenGuiNode = FindLiveNode(_selfCheckGuiNodeGuid!.Value)
			?? throw new InvalidOperationException("[SelfCheck] GUI 隐藏：GUIDesktop 实况节点丢失");
		StoneEngine.GUI.UIDesktop hiddenDesktop = hiddenGuiNode.GetComponent<StoneEngine.GUI.UIDesktop>()
			?? throw new InvalidOperationException("[SelfCheck] GUI 隐藏：UIDesktop 组件丢失");
		SelectNode(null);
		SyncGuiHost();
		bool hiddenOk = hiddenDesktop.Desktop != null && !hiddenDesktop.Desktop.IsVisible
		                && !hiddenDesktop.Desktop.IsEnable;
		SelectNode(_selfCheckGuiNodeGuid.Value);
		if (!BeginGuiEditMode())
			throw new InvalidOperationException("[SelfCheck] GUI 隐藏：重新进入界面编辑失败");
		SyncGuiHost();
		bool restoredOk = hiddenDesktop.Desktop != null && hiddenDesktop.Desktop.IsVisible
		                  && hiddenDesktop.Desktop.IsEnable;
		if (!hiddenOk || !restoredOk)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 非编辑隐藏失效：隐藏={hiddenOk} 恢复={restoredOk}（选项默认应为开）");
		bool hideFlagBefore = Flags.GuiHideWhenNotSelected;
		Flags.GuiHideWhenNotSelected = false;
		SelectNode(null);
		SyncGuiHost();
		bool alwaysVisibleOk = hiddenDesktop.Desktop != null && hiddenDesktop.Desktop.IsVisible;
		Flags.GuiHideWhenNotSelected = hideFlagBefore;
		SelectNode(_selfCheckGuiNodeGuid.Value);
		if (!BeginGuiEditMode())
			throw new InvalidOperationException("[SelfCheck] GUI 隐藏：恢复后重新进入界面编辑失败");
		if (!alwaysVisibleOk)
			throw new InvalidOperationException("[SelfCheck] 关闭「未编辑隐藏」后界面仍被隐藏。");

		// —— 工具箱拖入落点：按设计坐标添加控件（中心对齐），撤销可移除 ——
		if (session.Root != null)
		{
			session.Select(session.Root);
			int dropChildrenBefore = session.Root.Children.Count;
			var dropDesign = new Microsoft.Xna.Framework.Vector2(900f, 600f);
			AddGuiControlAt("CheckBox", dropDesign);
			StoneEngine.GUI.GuiNodeData? dropped = session.Root.Children.Count > dropChildrenBefore
				? session.Root.Children[^1]
				: null;
			bool dropOk = dropped != null && dropped.Type == "CheckBox"
			              && Math.Abs(dropped.X + dropped.Width / 2 - (int)dropDesign.X) <= 2
			              && Math.Abs(dropped.Y + dropped.Height / 2 - (int)dropDesign.Y) <= 2;
			session.Undo();
			if (!dropOk || session.Root.Children.Count != dropChildrenBefore)
				throw new InvalidOperationException(
					$"[SelfCheck] 工具箱拖入落点添加失败：{dropped?.Type}@{dropped?.X},{dropped?.Y} " +
					$"{dropped?.Width}×{dropped?.Height}（撤销后 {session.Root.Children.Count} 个子控件）");
		}

		// —— 全量控件接入：新控件能加入会话并在活预览中真实构建（TrackBar/进度条/提示）——
		if (session.Root != null)
		{
			session.Select(session.Root);
			int extraBefore = session.Root.Children.Count;
			var extraCounts = new System.Collections.Generic.List<string>();
			foreach (string extraType in new[] { "TrackBar", "HorizontalProgressBar", "ToolTip" })
			{
				StoneEngine.GUI.GuiNodeData extra = session.AddControl(extraType)
					?? throw new InvalidOperationException($"[SelfCheck] 全量控件：无法添加 {extraType}");
				if (!GuiPreview.TryGetControl(extra, out StoneEngine.GUI.Control? extraControl) || extraControl == null)
					throw new InvalidOperationException(
						$"[SelfCheck] 全量控件：{extraType} 未在活预览中构建");
				if (extraType == "ToolTip")
				{
					bool topLevel = GuiPreview.Desktop != null
					                && GuiPreview.Desktop.Controls.Any(c => c is StoneEngine.GUI.Controls.ToolTip);
					if (!topLevel)
						throw new InvalidOperationException("[SelfCheck] ToolTip 没有挂到 Desktop 顶层（不会显示）");
				}
				session.Select(extra);
				string beforeDelete = $"{extraType}:add={session.Root.Children.Count}," +
				                      $"parent={session.ParentOf(extra)?.Name ?? "null"},sel={session.IsSelected(extra)}";
				session.DeleteSelected();
				extraCounts.Add(beforeDelete + $",after={session.Root.Children.Count}");
			}
			if (session.Root.Children.Count != extraBefore)
				throw new InvalidOperationException(
					$"[SelfCheck] 全量控件：添加/删除后子控件数量不一致（{extraBefore} → {session.Root.Children.Count}；" +
					string.Join(",", extraCounts) + "）");
		}

		// —— 自动尺寸控件（Label/CheckBox）+ 剪切（复制 + 删除，一条撤销）——
		if (session.Root != null)
		{
			if (!StoneEngine.GUI.GuiControlFactory.IsAutoSized("Label")
			    || !StoneEngine.GUI.GuiControlFactory.IsAutoSized("CheckBox")
			    || StoneEngine.GUI.GuiControlFactory.IsAutoSized("Button"))
				throw new InvalidOperationException("[SelfCheck] 自动尺寸控件判定错误（Label/CheckBox 应为自动）。");
			StoneEngine.GUI.GuiNodeData? autoLabel = session.Root.Children
				.FirstOrDefault(n => n.Type == "Label");
			Microsoft.Xna.Framework.Rectangle? autoRect = autoLabel == null
				? null
				: session.RectOverride?.Invoke(autoLabel);
			if (autoRect == null || autoRect.Value.Width <= 0 || autoRect.Value.Height <= 0)
				throw new InvalidOperationException("[SelfCheck] Label 自动尺寸矩形覆盖缺失。");

			int cutBefore = session.Root.Children.Count;
			StoneEngine.GUI.GuiNodeData cutNode = session.AddControl("Label")
				?? throw new InvalidOperationException("[SelfCheck] 剪切：添加探针失败");
			cutNode.Name = "CutProbe";
			session.Select(cutNode);
			bool cutOk = session.CutSelection() && session.Root.Children.Count == cutBefore;
			session.Undo();
			bool cutUndo = session.Root.Children.Count == cutBefore + 1;
			session.Select(cutNode);
			session.DeleteSelected();
			if (!cutOk || !cutUndo)
				throw new InvalidOperationException(
					$"[SelfCheck] 剪切失败：cut={cutOk} undo={cutUndo}（{session.Root.Children.Count}）");
		}

		// —— GUI 资产保存后资源缓存失效（F6/Player 读磁盘必须看到新控件）——
		IResourceManager? cacheManager = GetService<IResourceManager>();
		if (cacheManager != null && session.Uri != null)
		{
			string fullUri = Path.GetFullPath(session.Uri);
			string cacheName = Catalog.Assets
				.FirstOrDefault(a => string.Equals(Path.GetFullPath(a.Uri), fullUri,
					StringComparison.OrdinalIgnoreCase))?.Name
				?? Path.GetFileNameWithoutExtension(session.Uri);
			string? beforeJson = cacheManager.Load<string>(cacheName);
			string marker = "CacheProbe" + Environment.TickCount64;
			StoneEngine.GUI.GuiNodeData probeNode = session.AddControl("Label")
				?? throw new InvalidOperationException("[SelfCheck] 缓存失效：添加探针控件失败");
			probeNode.Name = marker;
			if (!session.Save())
				throw new InvalidOperationException("[SelfCheck] 缓存失效：保存失败 " + session.Status);
			string? afterJson = cacheManager.Load<string>(cacheName);
			bool cacheOk = afterJson != null && afterJson.Contains(marker, StringComparison.Ordinal)
			               && (beforeJson == null || !beforeJson.Contains(marker, StringComparison.Ordinal));
			session.Select(probeNode);
			session.DeleteSelected();
			session.Save();
			if (!cacheOk)
				throw new InvalidOperationException(
					$"[SelfCheck] GUI 保存后资源缓存未失效（before={(beforeJson?.Length ?? 0)}B, " +
					$"after={(afterJson?.Length ?? 0)}B, 含探针={afterJson?.Contains(marker, StringComparison.Ordinal)}）");
		}

		// —— 属性 schema：GameForm 标题 / 边框开关 / GroupBox 自动滚动 / 文本行白名单 ——
		RunGuiSchemaSelfCheck(session);

		// —— 数据绑定：组件源 → text 的真实链路（走 Desktop.Update 钩子）——
		RunGuiBindingSelfCheck(session);

		// —— 控件列表分组（Toolbox）：覆盖全部可添加类型 + 分类探针 + 搜索过滤 ——
		RunToolboxGroupSelfCheck();

		// —— 组合控件实例覆盖（S2b）：文本 / 删除 / 换事件 / 解绑 + 撤销回退 ——
		RunCompositeOverrideSelfCheck(session);

		// —— 组合控件引用修复（S3）：造坏引用 → 扫描命中 → 一键重链 → 再扫干净 ——
		RunCompositeReferenceSelfCheck(session);

		// —— 保存工程：场景 + GUI 资产 + imgui 布局（停靠/位置/打开状态）一起落盘 ——
		if (Project != null && session.Uri != null)
		{
			string saveMarker = "SaveProbe" + Environment.TickCount64;
			StoneEngine.GUI.GuiNodeData saveProbe = session.AddControl("Label")
				?? throw new InvalidOperationException("[SelfCheck] 保存工程：添加探针控件失败");
			saveProbe.Name = saveMarker;
			SaveProject();
			bool guiSaved = !session.Dirty
			                && File.ReadAllText(session.Uri).Contains(saveMarker, StringComparison.Ordinal);
			bool layoutSaved = File.Exists(LayoutFilePath);
			bool projectSaved = Directory.GetFiles(Project.RootPath, "*.smgproj").Length > 0;
			session.Select(saveProbe);
			session.DeleteSelected();
			SaveProject();
			if (!guiSaved || !layoutSaved || !projectSaved)
				throw new InvalidOperationException(
					$"[SelfCheck] 保存工程未保存全部内容：GUI={guiSaved} 布局={layoutSaved} 工程={projectSaved}");
		}

		Console.WriteLine($"[SelfCheck] GUI 视口可视化编辑 PASS：拖动 7 帧 → ({reloaded.X},{reloaded.Y}) · 撤销/重做 · " +
		                  $"保存/重载一致 · 手柄缩放 {widthBefore}×{heightBefore} → {widthResized}×{heightResized}（撤销已还原） · " +
		                  $"多选整体缩放 {unionBeforeW}×{unionBeforeH} → {unionAfter.Width}×{unionAfter.Height} · " +
		                  $"Fit 适配 {fitTransform} · 页区域 {pageRect} · 页条拖拽排序 PASS · 富文本 " +
		                  $"{(richBox.Text.Length > 16 ? richBox.Text[..16] + "…" : richBox.Text)} · UIDesktop resize 重新适配 PASS · " +
		                  $"GUI 保存缓存失效 PASS · 工具箱落点添加 PASS · 全量控件 PASS · 锚定/悬停提示 PASS · 自动尺寸 PASS · 剪切 PASS · 保存工程 PASS · Stretch 唯一化 PASS · 根面板固定 PASS · 表面/指针映射 PASS · 未编辑隐藏 PASS · " +
		                  $"主题 Light PASS · 字体回退 {fallbackSize:0.#}px PASS · 控件事件 {string.Join("/", selfCheckDispatcher.Names)} PASS · 实例覆盖 PASS · 引用修复 PASS · 编辑只渲染 PASS");
	}

	/// <summary>
	/// 自检：属性 schema 的写回与显示（走**检查器真实路径**：写资产 + NotifyProperties + 活预览）。
	/// <para>覆盖：GameForm 标题（含清空）/ 边框样式开关（含回默认）/ GroupBox 自动滚动（默认 false）/
	/// 文本行白名单（GameForm 有、TabControl 无）。</para>
	/// </summary>
	private void RunGuiSchemaSelfCheck(GuiEditSession session)
	{
		// ① 文本行白名单：GameForm 要有（标题），TabControl 刻意没有（其 Text 会改写选中页标签）
		bool textWhiteList = GuiEditorPanel.TypeHasText("GameForm")
		                     && !GuiEditorPanel.TypeHasText("TabControl")
		                     && GuiEditorPanel.TypeHasText("TabPage");

		// ② GameForm 标题：设 / 清都要作用到活控件
		StoneEngine.GUI.GuiNodeData? formNode = session.AddControl("GameForm")
			?? throw new InvalidOperationException("[SelfCheck] 属性 schema：添加 GameForm 失败");
		var formLive = FindGuiControlByName(GuiPreview.Desktop, formNode.Name) as StoneEngine.GUI.GameForm;
		formNode.Text = "标题甲";
		session.NotifyProperties("GameForm 标题");
		formLive = FindGuiControlByName(GuiPreview.Desktop, formNode.Name) as StoneEngine.GUI.GameForm;
		bool titleSet = formLive?.Text == "标题甲";
		formNode.Text = string.Empty;
		session.NotifyProperties("GameForm 标题清空");
		formLive = FindGuiControlByName(GuiPreview.Desktop, formNode.Name) as StoneEngine.GUI.GameForm;
		bool titleCleared = formLive != null && formLive.Text.Length == 0;

		// ③ 边框样式：Button 默认 Normal → 关掉生效 → 清空回默认
		StoneEngine.GUI.GuiNodeData? buttonNode = session.AddControl("Button")
			?? throw new InvalidOperationException("[Sel fCheck] 属性 schema：添加 Button 失败");
		StoneEngine.GUI.GuiPropertyDef? borderDef =
			StoneEngine.GUI.GuiPropertySchema.Find("Button", "borderStyle");
		if (borderDef == null)
			throw new InvalidOperationException("[SelfCheck] 属性 schema：Button 缺 borderStyle");
		var buttonLive = FindGuiControlByName(GuiPreview.Desktop, buttonNode.Name)
			as StoneEngine.GUI.Controls.Button;
		bool borderDefaultNormal = buttonLive?.BorderStyle == StoneEngine.GUI.BorderStyle.Normal;
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(buttonNode, borderDef, "None", buttonLive);
		session.NotifyProperties("边框样式 None");
		buttonLive = FindGuiControlByName(GuiPreview.Desktop, buttonNode.Name)
			as StoneEngine.GUI.Controls.Button;
		bool borderOff = buttonLive?.BorderStyle == StoneEngine.GUI.BorderStyle.None
		                 && buttonNode.Properties?["borderStyle"] == "None";
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(buttonNode, borderDef, string.Empty, buttonLive);
		session.NotifyProperties("边框样式回默认");
		buttonLive = FindGuiControlByName(GuiPreview.Desktop, buttonNode.Name)
			as StoneEngine.GUI.Controls.Button;
		bool borderRestored = buttonLive?.BorderStyle == StoneEngine.GUI.BorderStyle.Normal
		                      && (buttonNode.Properties == null
		                          || !buttonNode.Properties.ContainsKey("borderStyle"));

		// ③' 基类外观：背景布局 / 鼠标光标（写回 schema，不真的 SetCursor，避免 headless 依赖）
		StoneEngine.GUI.GuiPropertyDef? layoutDef =
			StoneEngine.GUI.GuiPropertySchema.Find("Button", "backgroundLayout");
		StoneEngine.GUI.GuiPropertyDef? cursorDef =
			StoneEngine.GUI.GuiPropertySchema.Find("Button", "defaultCursor");
		bool lookOk = false;
		if (layoutDef != null && cursorDef != null)
		{
			buttonLive = FindGuiControlByName(GuiPreview.Desktop, buttonNode.Name)
				as StoneEngine.GUI.Controls.Button;
			StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(buttonNode, layoutDef, "Tile", buttonLive);
			var layoutLive = FindGuiControlByName(GuiPreview.Desktop, buttonNode.Name)
				as StoneEngine.GUI.Controls.Button;
			bool layoutOn = layoutLive?.BackgroundImageLayout == StoneEngine.GUI.BackgroundImageLayout.Tile;
			StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(buttonNode, layoutDef, string.Empty, layoutLive);
			layoutLive = FindGuiControlByName(GuiPreview.Desktop, buttonNode.Name)
				as StoneEngine.GUI.Controls.Button;
			bool layoutBack = layoutLive?.BackgroundImageLayout
			                  == StoneEngine.GUI.BackgroundImageLayout.Stretch;

			StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(buttonNode, cursorDef, "Crosshair", layoutLive);
			var cursorLive = FindGuiControlByName(GuiPreview.Desktop, buttonNode.Name)
				as StoneEngine.GUI.Controls.Button;
			bool cursorOn = cursorLive != null
			                && StoneEngine.GUI.GuiCursors.NameOf(cursorLive.DefaultCursor) == "Crosshair";
			StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(buttonNode, cursorDef, string.Empty, cursorLive);
			cursorLive = FindGuiControlByName(GuiPreview.Desktop, buttonNode.Name)
				as StoneEngine.GUI.Controls.Button;
			bool cursorBack = cursorLive != null
			                  && StoneEngine.GUI.GuiCursors.NameOf(cursorLive.DefaultCursor)
			                  == cursorDef.DefaultValue;
			lookOk = layoutOn && layoutBack && cursorOn && cursorBack;
		}

		// ④ GroupBox 自动滚动：默认 false（与 Panel 的 true 形成对照）→ 打开 → 清空回 false
		StoneEngine.GUI.GuiNodeData? groupNode = session.AddControl("GroupBox")
			?? throw new InvalidOperationException("[SelfCheck] 属性 schema：添加 GroupBox 失败");
		StoneEngine.GUI.GuiPropertyDef? autoScrollDef =
			StoneEngine.GUI.GuiPropertySchema.Find("GroupBox", "autoScroll");
		if (autoScrollDef == null)
			throw new InvalidOperationException("[SelfCheck] 属性 schema：GroupBox 缺 autoScroll");
		var groupLive = FindGuiControlByName(GuiPreview.Desktop, groupNode.Name)
			as StoneEngine.GUI.Controls.GroupBox;
		bool groupDefaultOff = groupLive != null && !groupLive.AutoScroll
		                       && StoneEngine.GUI.GuiPropertySchema.GetValue(groupNode, autoScrollDef,
			                          groupLive) == "false";
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(groupNode, autoScrollDef, "true", groupLive);
		session.NotifyProperties("GroupBox 自动滚动");
		groupLive = FindGuiControlByName(GuiPreview.Desktop, groupNode.Name)
			as StoneEngine.GUI.Controls.GroupBox;
		bool groupOn = groupLive?.AutoScroll == true;
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(groupNode, autoScrollDef, string.Empty, groupLive);
		session.NotifyProperties("GroupBox 自动滚动回默认");
		groupLive = FindGuiControlByName(GuiPreview.Desktop, groupNode.Name)
			as StoneEngine.GUI.Controls.GroupBox;
		bool groupOff = groupLive != null && !groupLive.AutoScroll;

		// ③'' 图片缩略图句柄：空/不存在必须安全返回 0（缓存路径不抛）
		bool textureHandleSafe = GetTextureHandle(null) == 0
		                         && GetTextureHandle(string.Empty) == 0
		                         && GetTextureHandle("textures/__no_such__") == 0
		                         && GetTextureHandle("textures/__no_such__") == 0;

		// 清理（不污染保存的资产）
		session.Select(groupNode);
		session.DeleteSelected();
		session.Select(buttonNode);
		session.DeleteSelected();
		session.Select(formNode);
		session.DeleteSelected();

		if (!textWhiteList || !titleSet || !titleCleared || !borderDefaultNormal || !borderOff
		    || !borderRestored || !lookOk || !groupDefaultOff || !groupOn || !groupOff
		    || !textureHandleSafe)
		{
			throw new InvalidOperationException(
				"[SelfCheck] 属性 schema 未按预期：" +
				$"text={textWhiteList} title(set={titleSet} clear={titleCleared}) " +
				$"border(default={borderDefaultNormal} off={borderOff} back={borderRestored}) look={lookOk} " +
				$"autoScroll(default={groupDefaultOff} on={groupOn} off={groupOff}) " +
				$"texHandle={textureHandleSafe}");
		}
		Console.WriteLine("[SelfCheck] 属性 schema PASS：GameForm 标题可设可清 · 边框默认 Normal 可关可还原 · " +
		                  "背景布局/鼠标光标可写可还原 · GroupBox 自动滚动默认 false 可开关 · " +
		                  "文本行白名单（GameForm 有/TabControl 无）");
	}

	/// <summary>
	/// 自检：GUI 数据绑定的**真实链路**——组件 <c>[SceneProperty]</c> → 控件 <c>text</c>。
	/// <para>用 <c>Desktop.Update</c>（真实钩子，不是手动 Tick）驱动；覆盖：写入 / 跟随源变化 /
	/// Apply 守卫 / 焦点保护 / 撤销重做 / 落盘 / 失效降级 / 逃生开关。</para>
	/// </summary>
	private void RunGuiBindingSelfCheck(GuiEditSession session)
	{
		Desktop? desktop = GuiPreview.Desktop;
		Node? owner = GuiPreview.EventOwner?.Invoke();
		if (desktop == null || !GuiPreview.IsBound || owner == null)
			throw new InvalidOperationException("[SelfCheck] 数据绑定：GUI 预览未绑定（无 Desktop/挂载节点）");
		UIDesktop? host = owner.GetComponent<UIDesktop>();
		if (host == null)
			throw new InvalidOperationException("[SelfCheck] 数据绑定：挂载节点上没有 UIDesktop");
		if (session.Asset == null)
			throw new InvalidOperationException("[SelfCheck] 数据绑定：会话无资产");

		// 源路径：从最顶层节点起算的绝对路径（根自己不带名字，与 Node.GetPath 语义一致）。
		var segments = new List<string>();
		for (Node? cursor = owner; cursor != null && cursor.Parent != null; cursor = cursor.Parent)
			segments.Insert(0, cursor.Name);
		string prefix = segments.Count == 0 ? "/" : "/" + string.Join("/", segments) + "/";
		string sourcePath = prefix + typeof(UIDesktop).FullName + "/UserTag";
		string brokenPath = prefix + "NoSuchComponent/UserTag";

		StoneEngine.GUI.GuiNodeData? labelNode = session.AddControl("Label")
			?? throw new InvalidOperationException("[SelfCheck] 数据绑定：添加 Label 失败");
		labelNode.Text = "资产文本";
		session.NotifyProperties("绑定探针：资产文本");
		var initial = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		if (initial == null) throw new InvalidOperationException("[SelfCheck] 数据绑定：Label 未构建");
		initial.Text = "资产文本"; // 确保基线（AddControl 后可能还没写 text）

		host.UserTag = "HP 42";
		bool added = session.EditBindings(labelNode, list => list.Add(new StoneEngine.GUI.GuiBinding
		{
			Target = "text",
			Path = sourcePath,
		}), "添加数据绑定");
		int attached = StoneEngine.GUI.GuiBindings.AttachedBindingCount(desktop);

		// ★ 走真实钩子：Desktop.Update 顶部 tick（编辑模式 InputEnabled=false 也会先 tick）。
		desktop.Update(default, default);
		var live = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		bool wrote = live?.Text == "HP 42";

		host.UserTag = "HP 7";
		desktop.Update(default, default);
		live = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		bool follows = live?.Text == "HP 7";

		// Apply 守卫：改其它属性会走 ApplyToControl，绑定值不能被资产值冲掉。
		labelNode.FontSize = 18f;
		session.NotifyProperties("改字号（触发 Apply）");
		desktop.Update(default, default);
		live = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		bool applyGuard = live?.Text == "HP 7";

		// 焦点保护：聚焦期间源变化不写；失焦后补写。
		if (live != null) desktop.SetFocus(live);
		host.UserTag = "HP 99";
		desktop.Update(default, default);
		live = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		bool focusHold = live?.Text == "HP 7";
		desktop.SetFocus(null);
		desktop.Update(default, default);
		live = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		bool focusRelease = live?.Text == "HP 99";

		// 撤销 / 重做（解绑后回资产值；重做后回绑定值）
		session.Undo();
		desktop.Update(default, default);
		live = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		bool undoSafe = live?.Text == "资产文本";
		session.Redo();
		desktop.Update(default, default);
		live = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		bool redoSafe = live?.Text == "HP 99";

		// 落盘：bindings 存在、版本仍是 6
		string json = GuiTreeSerializer.ToJson(session.Asset, GuiAssetKind.Screen);
		bool jsonOk = json.Contains("\"bindings\"")
		              && json.Contains(sourcePath.Replace("\\", "\\\\"))
		              && session.Asset.Version == 6;

		// 失效降级：路径改坏 → 保留旧值、不抛
		session.EditBindings(labelNode, list => list[0].Path = brokenPath, "改坏绑定源");
		desktop.Update(default, default);
		live = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		bool invalidKeeps = live?.Text == "HP 99";
		session.Undo();

		// 逃生开关
		StoneEngine.GUI.GuiBindings.Enabled = false;
		host.UserTag = "X";
		desktop.Update(default, default);
		live = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		bool disabledStops = live?.Text == "HP 99";
		StoneEngine.GUI.GuiBindings.Enabled = true;
		desktop.Update(default, default);
		live = FindGuiControlByName(desktop, labelNode.Name) as StoneEngine.GUI.Controls.Label;
		bool reenabled = live?.Text == "X";

		// 事件抑制：绑定写入 TextBox.text 不得派发 textChanged 脚本回调
		StoneEngine.GUI.GuiNodeData? boxNode = session.AddControl("TextBox")
			?? throw new InvalidOperationException("[SelfCheck] 数据绑定：添加 TextBox 失败");
		boxNode.Events = new Dictionary<string, string>(StringComparer.Ordinal)
		{
			[StoneEngine.GUI.GuiEventKeys.TextChanged] = "OnBindingSuppressedText",
		};
		session.EditBindings(boxNode, list => list.Add(new StoneEngine.GUI.GuiBinding
		{
			Target = "text",
			Path = sourcePath,
		}), "绑定抑制探针");
		var bindingDispatcher = new SelfCheckGuiDispatcher();
		var savedDispatcher = GuiPreview.EventDispatcher;
		GuiPreview.EventDispatcher = bindingDispatcher;
		host.UserTag = "SUPPRESS";
		desktop.Update(default, default);
		GuiPreview.EventDispatcher = savedDispatcher;
		var boundBox = FindGuiControlByName(desktop, boxNode.Name)
			as StoneEngine.GUI.Controls.TextBox;
		bool suppressed = bindingDispatcher.Names.Count == 0 && boundBox?.Text == "SUPPRESS";
		string suppressDetail = $"dispatch={bindingDispatcher.Names.Count} text={boundBox?.Text}";
		session.Select(boxNode);
		session.DeleteSelected();

		// 清理
		session.Select(labelNode);
		session.DeleteSelected();

		if (!added || attached <= 0 || !wrote || !follows || !applyGuard || !focusHold || !focusRelease
		    || !undoSafe || !redoSafe || !jsonOk || !invalidKeeps || !disabledStops || !reenabled
		    || !suppressed)
		{
			throw new InvalidOperationException(
				"[SelfCheck] 数据绑定未按预期：" +
				$"added={added} attached={attached} write={wrote} follow={follows} applyGuard={applyGuard} " +
				$"focus({focusHold}/{focusRelease}) undo={undoSafe} redo={redoSafe} json={jsonOk} " +
				$"invalid={invalidKeeps} switch({disabledStops}/{reenabled}) suppress({suppressDetail})");
		}
		Console.WriteLine("[SelfCheck] 数据绑定 PASS：组件 UserTag → Label.text（真实 Update 钩子）· " +
		                  "跟随源变化 · Apply 守卫 · 焦点保护 · 撤销重做 · 落盘 v6 · 失效降级 · 逃生开关 · " +
		                  "不触发脚本事件");
	}

	/// <summary>
	/// 自检：Toolbox 控件分组 —— 覆盖全部可添加类型、每个只出现一次、分类探针与控件自己声明的一致，
	/// 搜索按控件名做大小写不敏感子串过滤。
	/// </summary>
	private void RunToolboxGroupSelfCheck()
	{
		var seen = new List<string>();
		var groupInfo = new List<string>();
		foreach ((UI.GuiToolboxGroups.Category category, List<string> types) in UI.GuiToolboxGroups.Build(null))
		{
			seen.AddRange(types);
			groupInfo.Add(category.Label + "=" + types.Count);
		}
		bool covered = seen.Count == StoneEngine.GUI.GuiControlFactory.AddableTypes.Length
		               && StoneEngine.GUI.GuiControlFactory.AddableTypes.All(t => seen.Contains(t));
		bool unique = seen.Count == seen.Distinct(StringComparer.Ordinal).Count();
		// 分类探针：多标志控件必须落在「第一个命中」的类别上。
		bool probes = UI.GuiToolboxGroups.Classify("Panel") == StoneEngine.GUI.ControlType.ContainerControl
		              && UI.GuiToolboxGroups.Classify("GroupBox") == StoneEngine.GUI.ControlType.ContainerControl
		              && UI.GuiToolboxGroups.Classify("Label") == StoneEngine.GUI.ControlType.TextControl
		              && UI.GuiToolboxGroups.Classify("CheckBox") == StoneEngine.GUI.ControlType.TextControl
		              && UI.GuiToolboxGroups.Classify("Button") == StoneEngine.GUI.ControlType.SelfRenderControl
		              && UI.GuiToolboxGroups.Classify("TextBox") == StoneEngine.GUI.ControlType.ClippingControl
		              && UI.GuiToolboxGroups.Classify("ComboBox") == StoneEngine.GUI.ControlType.ClippingControl;
		List<(UI.GuiToolboxGroups.Category Category, List<string> Types)> searchHit =
			UI.GuiToolboxGroups.Build("box");
		bool searchOk = searchHit.Count > 0
		                && searchHit.All(g => g.Types.All(t =>
			                t.IndexOf("box", StringComparison.OrdinalIgnoreCase) >= 0))
		                && UI.GuiToolboxGroups.Build("__no_such_control__").Count == 0;
		if (!covered || !unique || !probes || !searchOk)
		{
			throw new InvalidOperationException(
				"[SelfCheck] 控件列表分组异常：" +
				$"covered={covered}({seen.Count}/{StoneEngine.GUI.GuiControlFactory.AddableTypes.Length}) " +
				$"unique={unique} probes={probes} search={searchOk}");
		}
		Console.WriteLine("[SelfCheck] 控件列表分组 PASS：" + string.Join(" · ", groupInfo) +
		                  $" · 搜索(box→{searchHit.Sum(g => g.Types.Count)} 项)");
	}

	/// <summary>
	/// 自检：组合控件引用修复（S3）—— 造一个引用了不存在模板的实例，扫描必须命中，
	/// 一键重链到真实模板后必须干净。
	/// </summary>
	private void RunCompositeReferenceSelfCheck(GuiEditSession session)
	{
		if (Project == null) throw new InvalidOperationException("[SelfCheck] 引用修复：没有工程");
		string dir = Path.Combine(Project.ContentDir, "Composites");
		Directory.CreateDirectory(dir);
		string goodPath = Path.Combine(dir, "selfcheck_ref.comc");
		var template = new StoneEngine.GUI.GuiTreeAsset
		{
			Name = "selfcheck_ref",
			DesignWidth = 160,
			DesignHeight = 80,
			Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 160, 80),
		};
		template.Root!.Name = "Root";
		StoneEngine.GUI.GuiNodeData title = StoneEngine.GUI.GuiNodeData.Create("Label", 8, 8, 80, 20);
		title.Name = "Title";
		title.Text = "Ref";
		template.Root.Children.Add(title);
		StoneEngine.GUI.GuiTreeSerializer.SaveToFile(template, goodPath);
		RefreshCatalog();
		RefreshCompositeControls();

		StoneEngine.GUI.GuiNodeData bad = session.AddComposite("Composites/selfcheck_missing", 160, 80)
			?? throw new InvalidOperationException("[SelfCheck] 引用修复：添加坏引用实例失败");
		bool detected = ScanCompositeReferences().Any(i =>
			i.Kind == CompositeReferenceIssueKind.MissingTemplate
			&& string.Equals(i.Template, "Composites/selfcheck_missing", StringComparison.OrdinalIgnoreCase));

		int changed = ApplyCompositeReferenceRepair("Composites/selfcheck_missing", "Composites/selfcheck_ref",
			out string message);
		string repairedTemplate = StoneEngine.GUI.GuiComposite.GetTemplateName(bad) ?? string.Empty;
		bool repaired = changed >= 1
		                && string.Equals(repairedTemplate, "Composites/selfcheck_ref", StringComparison.OrdinalIgnoreCase);

		string uri = session.Uri == null ? string.Empty : Path.GetFullPath(session.Uri);
		bool clean = !ScanCompositeReferences().Any(i =>
			string.Equals(Path.GetFullPath(i.AssetUri), uri, StringComparison.OrdinalIgnoreCase));
		string detail = message;

		session.Select(bad);
		session.DeleteSelected();
		// 对话框留到后续真帧绘制（假数据，不写盘）：两组行都过一遍 ImGui 的 ID 栈/Begin-End。
		UI.CompositeReferenceDialog.SelfCheckSeed("Composites/selfcheck_missing", "Gone");

		if (!detected || !repaired || !clean)
			throw new InvalidOperationException(
				"[SelfCheck] 组合控件引用修复未按预期：" +
				$"detected={detected} changed={changed} repaired={repaired} clean={clean} tpl={repairedTemplate} msg={detail}");
		Console.WriteLine($"[SelfCheck] 组合控件引用修复 PASS：扫描命中缺失模板 → 重链 {changed} 处 → 再扫干净（{detail}）");
	}

	/// <summary>
	/// 自检：组合实例覆盖（S2b）走**真实会话 + 活预览**：文本覆盖 / 删除控件 / 换事件 / 解绑，
	/// 每一步都断言运行时控件真的变了，并撤销回退。
	/// </summary>
	private void RunCompositeOverrideSelfCheck(GuiEditSession session)
	{
		// ★ 用独立记录器：共享的那份留给方法末尾的汇总输出，别把它清掉（否则「控件事件 …」变空）。
		var dispatcher = new SelfCheckGuiDispatcher();
		if (Project == null) throw new InvalidOperationException("[SelfCheck] 组合覆盖：没有工程");
		string compDir = Path.Combine(Project.ContentDir, "Composites");
		Directory.CreateDirectory(compDir);
		string compPath = Path.Combine(compDir, "selfcheck_override.comc");
		var template = new StoneEngine.GUI.GuiTreeAsset
		{
			Name = "selfcheck_override",
			DesignWidth = 200,
			DesignHeight = 100,
			// 资产级主题：只有「外观自持」的实例才吃它（Inherit 必须看不见它）。
			Theme = "Light",
			Root = StoneEngine.GUI.GuiNodeData.Create("Panel", 0, 0, 200, 100),
		};
		template.Root!.Name = "Root";
		StoneEngine.GUI.GuiNodeData tplTitle = StoneEngine.GUI.GuiNodeData.Create("Label", 10, 10, 80, 20);
		tplTitle.Name = "Title";
		tplTitle.Text = "Template";
		StoneEngine.GUI.GuiNodeData tplOpt = StoneEngine.GUI.GuiNodeData.Create("CheckBox", 10, 50, 90, 24);
		tplOpt.Name = "Opt";
		tplOpt.Text = "Opt";
		tplOpt.Events = new System.Collections.Generic.Dictionary<string, string>
		{
			[StoneEngine.GUI.GuiEventKeys.CheckedChanged] = "OnTemplateCheck",
		};
		template.Root.Children.Add(tplTitle);
		template.Root.Children.Add(tplOpt);
		StoneEngine.GUI.GuiTreeSerializer.SaveToFile(template, compPath);
		RefreshCatalog();
		RefreshCompositeControls();

		StoneEngine.GUI.GuiNodeData instance = session.AddComposite("Composites/selfcheck_override", 200, 100)
			?? throw new InvalidOperationException("[SelfCheck] 组合覆盖：添加组合实例失败");
		string prefix = instance.Name;
		bool textBefore = FindGuiControlByName(GuiPreview.Desktop, prefix + "/Title")
			is StoneEngine.GUI.Controls.Label { Text: "Template" };

		// ① 文本覆盖 → 运行时文本变化 → 撤销回退
		bool textEdited = session.EditOverrides(instance,
			list => list.Add(new StoneEngine.GUI.GuiNodeOverride { Target = "Title", Text = "Overridden" }),
			"覆盖 Title 文本");
		bool textApplied = FindGuiControlByName(GuiPreview.Desktop, prefix + "/Title")
			is StoneEngine.GUI.Controls.Label { Text: "Overridden" };
		session.Undo();
		bool textUndone = FindGuiControlByName(GuiPreview.Desktop, prefix + "/Title")
			is StoneEngine.GUI.Controls.Label { Text: "Template" };

		// ② 删除控件覆盖 → 运行时控件消失 → 撤销恢复
		bool removeEdited = session.EditOverrides(instance,
			list => list.Add(new StoneEngine.GUI.GuiNodeOverride { Target = "Title", Removed = true }),
			"删除 Title");
		bool removeApplied = FindGuiControlByName(GuiPreview.Desktop, prefix + "/Title") == null;
		session.Undo();
		bool removeUndone = FindGuiControlByName(GuiPreview.Desktop, prefix + "/Title") != null;

		// ③ 换事件：checkedChanged 由 OnTemplateCheck 改成 OnInstanceCheck
		//    ★ 必须挂自检分发器（前一个事件用例用完会置回 null），否则断言只能测到「没崩」。
		bool suppressBefore = StoneEngine.GUI.GuiControlEvents.SuppressDispatch;
		StoneEngine.GUI.GuiControlEvents.SuppressDispatch = false;
		GuiPreview.EventDispatcher = dispatcher;
		bool eventEdited = session.EditOverrides(instance, list => list.Add(new StoneEngine.GUI.GuiNodeOverride
		{
			Target = "Opt",
			Events = new System.Collections.Generic.Dictionary<string, string>
			{
				[StoneEngine.GUI.GuiEventKeys.CheckedChanged] = "OnInstanceCheck",
			},
		}), "覆盖事件 Opt");
		dispatcher.Names.Clear();
		if (FindGuiControlByName(GuiPreview.Desktop, prefix + "/Opt")
		    is StoneEngine.GUI.Controls.CheckBox eventBox) eventBox.Checked = !eventBox.Checked;
		bool eventApplied = dispatcher.Names.Contains("OnInstanceCheck")
		                    && !dispatcher.Names.Contains("OnTemplateCheck");
		session.Undo();

		// ③' 对照组（跟随模板）：不覆盖时应派发模板里的 OnTemplateCheck —— 证明这条链路本身是活的
		dispatcher.Names.Clear();
		if (FindGuiControlByName(GuiPreview.Desktop, prefix + "/Opt")
		    is StoneEngine.GUI.Controls.CheckBox followBox) followBox.Checked = !followBox.Checked;
		bool followApplied = dispatcher.Names.Contains("OnTemplateCheck");

		// ④ 解绑事件：模板有绑定，这个实例显式无处理（空串 = 删键 = 解绑）
		bool unbindEdited = session.EditOverrides(instance, list => list.Add(new StoneEngine.GUI.GuiNodeOverride
		{
			Target = "Opt",
			Events = new System.Collections.Generic.Dictionary<string, string>
			{
				[StoneEngine.GUI.GuiEventKeys.CheckedChanged] = string.Empty,
			},
		}), "解绑事件 Opt");
		dispatcher.Names.Clear();
		if (FindGuiControlByName(GuiPreview.Desktop, prefix + "/Opt")
		    is StoneEngine.GUI.Controls.CheckBox unboundBox) unboundBox.Checked = !unboundBox.Checked;
		bool unbindApplied = !dispatcher.Names.Contains("OnTemplateCheck")
		                     && !dispatcher.Names.Contains("OnInstanceCheck");
		GuiPreview.EventDispatcher = null;
		StoneEngine.GUI.GuiControlEvents.SuppressDispatch = suppressBefore;
		session.Undo();

		bool overridesCleared = instance.Overrides == null;

		// ⑥ 可见性（检查器路径）：实例 Visible=false 必须立刻隐藏内容根，恢复后重新显示。
		instance.Visible = false;
		session.NotifyProperties("隐藏实例");
		var hiddenInstance = FindGuiControlByName(GuiPreview.Desktop, prefix)
			as StoneEngine.GUI.GuiCompositeInstance;
		bool hiddenOk = hiddenInstance != null && !hiddenInstance.Visible
		                && hiddenInstance.ContentRoot?.Visible == false;
		instance.Visible = true;
		session.NotifyProperties("显示实例");
		var shownInstance = FindGuiControlByName(GuiPreview.Desktop, prefix)
			as StoneEngine.GUI.GuiCompositeInstance;
		bool shownOk = shownInstance != null && shownInstance.Visible
		               && shownInstance.ContentRoot?.Visible == true;

		// ⑥ 覆盖四行（输入穿透/悬停提示/锚定/字体）：值必须落到模板克隆控件，撤销后回退
		bool fourEdited = session.EditOverrides(instance, list => list.Add(new StoneEngine.GUI.GuiNodeOverride
		{
			Target = "Title",
			InputTransparent = true,
			ToolTip = "覆盖提示",
			Anchor = "Right, Bottom",
			Font = "fonts/no_such_font",
		}), "覆盖四行");
		var fourCtrl = FindGuiControlByName(GuiPreview.Desktop, prefix + "/Title");
		bool fourApplied = fourCtrl != null
		                   && fourCtrl.InputTransparent
		                   && fourCtrl.ToolTipText == "覆盖提示"
		                   && (fourCtrl.Anchor & StoneEngine.GUI.AnchorStyles.Right) != 0
		                   && (fourCtrl.Anchor & StoneEngine.GUI.AnchorStyles.Bottom) != 0;
		session.Undo();
		var fourAfter = FindGuiControlByName(GuiPreview.Desktop, prefix + "/Title");
		bool fourUndone = fourAfter != null && !fourAfter.InputTransparent
		                  && string.IsNullOrEmpty(fourAfter.ToolTipText);

		// ⑤ 外观自持（S5）：同一个 .comc（资产主题 Light）—— Inherit 看不见主题，Own 落到内容根。
		//    ★ 切换走 NotifyProperties（= 检查器里选枚举的真实路径）：靠 NeedsCompositeRebuild 快照里的
		//      appearance 触发重建；只测 Notify(Structure) 会把「改了没反应」这个 bug 漏掉。
		StoneEngine.GUI.GuiNodeData owned = session.AddComposite("Composites/selfcheck_override", 200, 100)
			?? throw new InvalidOperationException("[SelfCheck] 外观自持：添加实例失败");
		owned.Name = "selfcheck_owned";
		session.Notify(GuiChangeKind.Structure, true, "外观自持探针（改名需重建）");
		var inheritInstance = FindGuiControlByName(GuiPreview.Desktop, prefix)
			as StoneEngine.GUI.GuiCompositeInstance;
		var ownedInstance = FindGuiControlByName(GuiPreview.Desktop, "selfcheck_owned")
			as StoneEngine.GUI.GuiCompositeInstance;
		bool inheritNoTheme = inheritInstance?.ContentRoot?.ThemeOverride == null
		                      && ownedInstance?.ContentRoot?.ThemeOverride == null;
		StoneEngine.GUI.GuiComposite.SetAppearance(owned, "Own");
		session.NotifyProperties("外观自持");
		ownedInstance = FindGuiControlByName(GuiPreview.Desktop, "selfcheck_owned")
			as StoneEngine.GUI.GuiCompositeInstance;
		bool ownedTheme = ownedInstance?.ContentRoot?.ThemeOverride != null;
		StoneEngine.GUI.GuiComposite.SetAppearance(owned, "Inherit");
		session.NotifyProperties("外观还原");
		ownedInstance = FindGuiControlByName(GuiPreview.Desktop, "selfcheck_owned")
			as StoneEngine.GUI.GuiCompositeInstance;
		bool appearanceRestored = ownedInstance?.ContentRoot?.ThemeOverride == null;
		session.Select(owned);
		session.DeleteSelected();

		// 不清实例：让覆盖面板/选择器在后续真帧里被实际绘制一次（ID 栈/Begin-End 配对只有真画才暴露）。
		GuiEditorPanelResolver?.Invoke(session)?.SelfCheckOpenOverridePicker(instance);

		if (!textBefore || !textEdited || !textApplied || !textUndone
		    || !removeEdited || !removeApplied || !removeUndone
		    || !eventEdited || !eventApplied || !followApplied
		    || !unbindEdited || !unbindApplied || !overridesCleared
		    || !inheritNoTheme || !ownedTheme || !appearanceRestored
		    || !hiddenOk || !shownOk
		    || !fourEdited || !fourApplied || !fourUndone)
		{
			throw new InvalidOperationException(
				"[SelfCheck] 组合实例覆盖未按预期生效：" +
				$"text(before={textBefore} edit={textEdited} apply={textApplied} undo={textUndone}) " +
				$"remove(edit={removeEdited} apply={removeApplied} undo={removeUndone}) " +
				$"event(edit={eventEdited} apply={eventApplied}) follow={followApplied} " +
				$"unbind(edit={unbindEdited} apply={unbindApplied}) " +
				$"cleared={overridesCleared} theme(inherit={inheritNoTheme} own={ownedTheme} " +
				$"restored={appearanceRestored} visible(hide={hiddenOk} show={shownOk})");
		}
		Console.WriteLine("[SelfCheck] 组合实例覆盖 PASS：文本覆盖/撤销回退 · 删除控件/恢复 · " +
		                  "换事件 OnInstanceCheck · 解绑后不回派 OnTemplateCheck · 覆盖表清空 · " +
		                  "外观自持（Inherit 不吃资产主题 / Own 落主题） · " +
		                  "覆盖四行（穿透/提示/锚定/字体）");
	}

	/// <summary>按名字在桌面控件树里找运行时控件（含组合实例克隆出来的子控件）。</summary>
	private static StoneEngine.GUI.Control? FindGuiControlByName(StoneEngine.GUI.Desktop? desktop, string name)
	{
		if (desktop == null) return null;
		foreach (StoneEngine.GUI.Control control in desktop.Controls)
		{
			StoneEngine.GUI.Control? hit = FindGuiControlByName(control, name);
			if (hit != null) return hit;
		}
		return null;
	}

	private static StoneEngine.GUI.Control? FindGuiControlByName(StoneEngine.GUI.Control root, string name)
	{
		if (string.Equals(root.Name, name, StringComparison.Ordinal)) return root;
		foreach (StoneEngine.GUI.Control child in root.Controls)
		{
			StoneEngine.GUI.Control? hit = FindGuiControlByName(child, name);
			if (hit != null) return hit;
		}
		return null;
	}

	/// <summary>自检用的控件事件记录器（不触发脚本）。</summary>
	private sealed class SelfCheckGuiDispatcher : IGuiEventDispatcher
	{
		public System.Collections.Generic.List<string> Names { get; } = new();

		public void Dispatch(Node? owner, string methodName) => Names.Add(methodName);
	}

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
