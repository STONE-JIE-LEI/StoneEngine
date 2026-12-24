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
		// ★ 构建器只能拿**布局变换**（缩放恒等 + 目标 = 设计画布）：
		//   GuiTreeBuilder 会把每个控件的 X/Y/W/H 乘上 transform.Scale（GuiTreeAsset.cs:1121/1197），
		//   随后 Desktop 再乘一次呈现变换 ⇒ 传带缩放的变换会二次缩放
		//   （实测 UI 编辑态标题被画到 0.695² 的位置，这正是"编辑界面与控件范围脱节"的根因）。
		GuiPreview.SetTransform(LayoutGuiTransform(ActiveGuiSession.Asset), rebuild: true);
	}

	/// <summary>布局变换（构建器用）：缩放恒等、目标 = 设计画布 —— 布局永远在设计坐标里。</summary>
	private static GuiDesignTransform LayoutGuiTransform(GuiTreeAsset asset)
		=> new(1f, 1f, 0f, 0f, Math.Max(1, asset.DesignWidth), Math.Max(1, asset.DesignHeight));

	/// <summary>
	/// 计算设计变换。目标尺寸优先取**视口 RT**（编辑器里 UI 实际绘制的地方，WYSIWYG），
	/// 无视口时退回运行时桌面尺寸（与 Player 同一口径）。
	/// </summary>
	public GuiDesignTransform ComputeGuiDesignTransform()
	{
		GuiTreeAsset? asset = ActiveGuiSession?.Asset;
		if (asset == null) return GuiDesignTransform.Identity;
		int designW = Math.Max(1, asset.DesignWidth);
		int designH = Math.Max(1, asset.DesignHeight);
		// ★ 单一真源：叠加层的"设计→视口像素"变换**直接取自运行时 Desktop 的呈现变换**。
		//   绝不在这里另算一份（那正是"UI 与选择框各走一套"的根源）：
		//   UI 是 Desktop 用这个矩阵画出来的，叠加层用同一个矩阵换算，两者不可能分叉。
		Desktop? live = GuiPreview.Desktop;
		if (live != null)
		{
			GuiDesignTransform p = live.Presentation;
			return new GuiDesignTransform(p.ScaleX, p.ScaleY, p.OffsetX, p.OffsetY, designW, designH);
		}
		Microsoft.Xna.Framework.Rectangle pr = (RenderManager as StoneEngine.Rendering.RenderManager)?.PresentRectInTarget
			?? Microsoft.Xna.Framework.Rectangle.Empty;
		if (pr.Width < 1 || pr.Height < 1) return GuiDesignTransform.Identity;
		return new GuiDesignTransform(pr.Width / (float)designW, pr.Height / (float)designH,
			pr.X, pr.Y, designW, designH);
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

	/// <summary>相机取景数值诊断（<c>--probe-camera</c>）：打印主相机与自由相机的坐标系/矩阵来源。</summary>
	private bool _cameraProbed;
	private bool _guiEditShotApplied;

	/// <summary>--panel=ai 的一次性打开标记（只调一次 OpenAIWorkbench，避免每帧重置面板页签/选中资产）。</summary>
	private bool _aiPanelShotOpened;
	/// <summary>--panel=script-template / new-script 的一次性打开标记（避免每帧重置弹窗状态）。</summary>
	private bool _scriptTemplatePanelShotOpened;
	private bool _newScriptPanelShotOpened;

	/// <summary>
	/// 打印「主相机取景框」的全部输入，用于核对取景框与实际渲染范围是否一致。
	/// <para>
	/// 关键量：<c>Bounds</c>（相机坐标系 = 设计分辨率）、<c>Zoom</c>、<c>presentScale/Offset</c>
	/// （设计空间→呈现表面的变换）、<c>ComputeViewportCorners</c>（编辑器画的框）、
	/// 以及自由相机的 <c>Bounds/Zoom</c>（世界在编辑视口里的放大倍数）。
	/// </para>
	/// </summary>
	/// <summary>
	/// 刷新呈现矩形，并把同一份"设计→呈现表面"变换写给<b>场景里每一台相机</b>。
	/// <para>
	/// ★ 只写给活跃相机不够：独立取景后活跃相机是自由相机，而主相机仍被取景框/拾取用
	///   <c>WorldToScreen</c> 换算；它若停在旧变换（首帧窗口尺度）就会"取景框永远错、改缩放才恢复"。
	/// </para>
	/// </summary>
	[DllImport("user32.dll")]
	private static extern uint GetDpiForWindow(nint hwnd);

	/// <summary>Windows 每窗口 DPI → 缩放系数（96 DPI = 1.0）；取不到时返回 1。</summary>
	private float QueryWindowsDpiScale()
	{
		try
		{
			nint hwnd = Window?.Handle ?? nint.Zero;
			if (hwnd == nint.Zero) return 1f;
			uint dpi = GetDpiForWindow(hwnd);
			if (dpi == 0) return 1f;
			return Math.Clamp(dpi / 96f, 0.75f, 3f);
		}
		catch { return 1f; }
	}

	/// <summary>
	/// MSDF 取证：把同一段文字按 24/48/96/192/384 五档字号画进一张 RT 并存 PNG。
	/// 用于肉眼核对"任意缩放都锐利"，并与位图字体同尺寸对照。
	/// </summary>
	/// <summary>MSDF 图集路径（编辑器 UI 开关用；null = 未配置）。</summary>
	public string? MsdfAtlasPath { get; private set; }

	/// <summary>开关 MSDF GUI 文本（返回是否成功）。</summary>
	public bool ToggleMsdfUi(bool enable)
	{
		if (!enable)
		{
			StoneEngine.GUI.GuiFonts.MsdfFont = null;
			return true;
		}
		// 优先用工程自己的按需子集图集（tools/gen-msdf-subset.ps1 生成），其次回退到仓库自带的常用字图集。
		string msdfDir = System.IO.Path.Combine(Project?.RootPath ?? string.Empty,
			"Data", "Content", "EngineContent", "Fonts", "MSDF");
		string json = System.IO.Path.Combine(msdfDir, "UI.msdf");
		if (!System.IO.File.Exists(json)) json = System.IO.Path.Combine(msdfDir, "UI.json");
		DebugLog.Info("[MSDF-UI] 候选：" + json + " exists=" + System.IO.File.Exists(json)
			+ " project=" + (Project?.RootPath ?? "<null>"));		if (!System.IO.File.Exists(json))
		{
			string root = _options.StoneRoot ?? AppContext.BaseDirectory;
			while (!System.IO.Directory.Exists(System.IO.Path.Combine(root, "tools", "msdf-assets")) &&
			       System.IO.Path.GetDirectoryName(root) != null)
			{
				root = System.IO.Path.GetDirectoryName(root)!;
			}
			json = System.IO.Path.Combine(root, "tools", "msdf-assets", "SourceHanSansSC.json");
		}
		if (!System.IO.File.Exists(json))
		{
			DebugLog.Warn("[MSDF-UI] 找不到图集：" + json + "（Project=" + (Project?.RootPath ?? "<null>") + "）");
			return false;
		}
		try
		{
			StoneEngine.GUI.GuiFonts.MsdfFont = StoneEngine.Rendering.Text.MsdfFont.Load(GraphicsDevice, json);
			MsdfAtlasPath = json;
			DebugLog.Info("[MSDF-UI] 已启用：" + json);
			return true;
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[MSDF-UI] 加载失败：" + ex.Message);
			return false;
		}
	}
	private void SaveMsdfDemo(string outPath)
	{
		string root = _options.StoneRoot ?? EngineRootLocator.Find() ?? AppContext.BaseDirectory;
		string json = System.IO.Path.Combine(root, "tools", "msdf-assets", "SourceHanSansSC.json");
		if (!System.IO.File.Exists(json))
		{
			Console.Error.WriteLine("[MSDF] 找不到图集：" + json);
			return;
		}

		StoneEngine.Rendering.Text.MsdfFont msdf = StoneEngine.Rendering.Text.MsdfFont.Load(GraphicsDevice, json);
		using Effect effect = StoneEngine.Rendering.Text.MsdfFont.CreateEffect(GraphicsDevice);

		const int W = 1600;
		const int H = 900;
		using var rt = new RenderTarget2D(GraphicsDevice, W, H, false, SurfaceFormat.Color, DepthFormat.None);
		GraphicsDevice.SetRenderTarget(rt);
		GraphicsDevice.Clear(new Color(18, 18, 22));

		var batch = new SpriteBatch(GraphicsDevice);
		// ★ 自定义 Effect 必须 SpriteSortMode.Immediate：Deferred 下 SpriteBatch 直接丢弃该批（实测零像素）。
		batch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp,
			DepthStencilState.None, RasterizerState.CullNone, effect);
		float y = 10f;
		foreach (float size in new[] { 24f, 48f, 96f })
		{
			msdf.Draw(batch, "MSDF 石器引擎 0123 视口预览", new Microsoft.Xna.Framework.Vector2(20f, y), size, Color.White);
			y += size * 1.6f;
			if (y > H - 40f) break;
		}
		batch.End();

		GraphicsDevice.SetRenderTarget(null);

		using (var fs = System.IO.File.Create(outPath))
			rt.SaveAsPng(fs, W, H);
		Console.WriteLine("[MSDF] 取证图已保存：" + outPath);
	}

	private void MakeRequestedCameraPresent(StoneEngine.Rendering.RenderManager? rm)
	{
		if (rm == null) return;
		Microsoft.Xna.Framework.Rectangle presentRect = rm.RefreshPresentRect();
		Scene? scene = Scenes?.Current;
		if (scene == null) return;
		var design = CameraBoundsOverride is StoneEngine.Core.Size2 freeOv
			&& freeOv.Width > 0 && freeOv.Height > 0
			? freeOv
			: VirtualResolution;
		foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
		{
			foreach (StoneEngine.Rendering.Camera2D cam in node.Components.GetAll<StoneEngine.Rendering.Camera2D>())
				StoneEngine.Rendering.RenderManager.ApplyPresentTransform(cam, presentRect, design);
		}
		// 自由相机不一定在当前场景的子节点枚举里（组合场景根持有），单独补一次。
		if (EditScene?.FreeCamera is { } free)
			StoneEngine.Rendering.RenderManager.ApplyPresentTransform(free, presentRect, design);
	}
	private void DumpCameraProbe()
	{
		EditorScene? scene = EditScene;
		if (scene == null) return;
		Console.WriteLine($"[相机探针] VirtualResolution={VirtualResolution.Width}x{VirtualResolution.Height} " +
		                  $"适配={AdapterMode} 视口RT={ViewportTarget?.Width}x{ViewportTarget?.Height} " +
		                  $"呈现矩形={(RenderManager is RenderManager rmp ? rmp.PresentRectInTarget.ToString() : "-")}");
		StoneEngine.Rendering.Camera2D? free = scene.EditorCamera;
		if (free != null)
			Console.WriteLine($"[相机探针] 自由相机 Bounds={free.Bounds} Zoom={free.Zoom:0.####} Pos={free.Position} " +
			                  $"W2S(0,0)={free.WorldToScreen(Microsoft.Xna.Framework.Vector2.Zero)} " +
			                  $"W2S(100,0)={free.WorldToScreen(new Microsoft.Xna.Framework.Vector2(100, 0))}");
		// ===== 视口/呈现链路取证（2026-12-12 加：排查"取景框比画面大数倍""UI 与 Play 不一致"）=====
		// 关键不变式：**世界 blit 用的 presentRect** 与 **叠加层用来画 gizmo 的相机 present 变换**
		// 必须是同一份。任一方用了窗口尺寸（PresentTarget == null 那一帧的旧值 / 自由相机的默认 1.0）
		// 就会出现"框比画面大"。
		{
			var rm = RenderManager as RenderManager;
			var rt = ViewportTarget;
			var desk = FindSelectedLiveNode()?.GetComponent<StoneEngine.GUI.UIDesktop>()?.Desktop;
			Console.WriteLine($"[相机探针] 呈现链路：视口RT={rt?.Width}x{rt?.Height} " +
			                  $"PresentTarget={(rm?.PresentTarget == null ? "null" : $"{rm.PresentTarget.Width}x{rm.PresentTarget.Height}")} " +
			                  $"PresentRectInTarget={(rm?.PresentRectInTarget.ToString() ?? "-")} " +
			                  $"ViewportScreenRect={ViewportScreenRect} " +
			                  $"窗口Client={Window.ClientBounds.Width}x{Window.ClientBounds.Height} " +
			                  $"后备缓冲={GraphicsDevice.PresentationParameters.BackBufferWidth}x{GraphicsDevice.PresentationParameters.BackBufferHeight} " +
			                  $"DPI={CurrentDpi}({CurrentDpiScale:0.##}x)");
			var io = ImGui is null ? default : ImGuiNET.ImGui.GetIO();
			if (ImGui != null)
				Console.WriteLine($"[相机探针] ImGui：DisplaySize={io.DisplaySize.X}x{io.DisplaySize.Y} " +
				                  $"FramebufferScale={io.DisplayFramebufferScale.X:0.##}x{io.DisplayFramebufferScale.Y:0.##}");
			if (rt != null && rm != null)
			{
				var pr = rm.PresentRectInTarget;
				float sx = pr.Width / (float)Math.Max(1, VirtualResolution.Width);
				float sy = pr.Height / (float)Math.Max(1, VirtualResolution.Height);
				var active = Scenes?.ActiveCamera as StoneEngine.Rendering.Camera2D;
				Console.WriteLine($"[相机探针] 应然变换：由 PresentRectInTarget 推得 scale={sx:0.####}x{sy:0.####} " +
				                  $"offset=({pr.X},{pr.Y})；活跃相机实际 PresentScale=" +
				                  $"{(active == null ? "-" : $"{active.PresentScaleX:0.####}x{active.PresentScaleY:0.####}")}");
			}
			if (desk != null)
			{
				var root = desk.Controls.Count > 0 ? desk.Controls[0] : null;
				Console.WriteLine($"[相机探针] UI：Desktop={desk.Size} 设计={desk.DesignSize} " +
				                  $"根={(root == null ? "-" : $"{root.Location}/{root.Size}")} " +
				                  $"SurfaceOverride={desk.SurfaceSizeOverride} PointerOffset={desk.PointerOffset} " +
				                  $"PointerScale={desk.PointerScale} " +
				                  $"RuntimeMode={StoneEngine.GUI.GuiDesignTransform.RuntimeMode}");
			}
		}
		foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
		{
			foreach (StoneEngine.Rendering.Camera2D cam in node.Components.GetAll<StoneEngine.Rendering.Camera2D>())
			{
				string corners;
				try
				{
					Microsoft.Xna.Framework.Vector2[] c = SceneViewport.CameraGizmo.ComputeViewportCorners(cam);
					corners = string.Join(" ", Array.ConvertAll(c, v => $"({v.X:0.#},{v.Y:0.#})"));
				}
				catch (Exception ex) { corners = "EX " + ex.Message; }
				Microsoft.Xna.Framework.Vector2 screenCorner = cam.WorldToScreen(cam.Position + new Microsoft.Xna.Framework.Vector2(cam.Bounds.Width * 0.5f, 0));
				Console.WriteLine($"[相机探针] 相机《{node.Name}》Bounds={cam.Bounds} Zoom={cam.Zoom:0.####} " +
				                  $"Pos={cam.Position} 自由相机?={scene.IsFreeCamera(cam)} " +
				                  $"四角={corners} 世界半宽->屏幕={screenCorner}");
			}
		}
	}

	/// <summary>
	/// 把编辑器宿主信息同步给场景里的 UIDesktop：
	/// 排版表面 = <b>设计分辨率</b>（VirtualResolution）——UI 由 UIRenderer 按呈现矩形缩放叠加，
	/// 因此编辑器里同一份 .gui 的布局与 Player 逐项相同；
	/// 指针 = 窗口像素 → 设计坐标（减面板原点与呈现矩形原点、除呈现缩放）；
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
				var designRes = VirtualResolution;
		// ★ 2026-12-12 深夜（UI 统一绘制模型）：UI 只配一次"呈现表面 + 设计画布 + 缩放模式"，
		//   之后所有缩放/居中都由 Desktop 的呈现变换完成 —— 编辑器视口、GUI 编辑预览、Player
		//   用的是**同一套绘制逻辑**，差别只有表面尺寸。
		var surfaceSize = new Microsoft.Xna.Framework.Point(
			Math.Max(1, target.Width), Math.Max(1, target.Height));
		var designSize = new Microsoft.Xna.Framework.Point(
			Math.Max(1, designRes.Width), Math.Max(1, designRes.Height));
		// 2026-12-22 最终：编辑态视口与 F6 预览统一用 Stretch 铺满视口（GUI 与相机/世界同一呈现比例）。
		// 旧行为编辑态 Fit 设计画布 → 宽视口下控件整体向内缩/留黑边（用户实测：未运行时控件明显往里缩）；
		// 现在编辑态也铺满；视口与设计/Play 同为 16:9 时即 1:1 等比。
		StoneEngine.GUI.GuiScaleMode scaleMode = StoneEngine.GUI.GuiScaleMode.Stretch;
		bool rectValid = ViewportScreenRect.Width > 0 && ViewportScreenRect.Height > 0;
		// 指针：窗口像素 → 视口 RT 像素只差一个面板原点；设计坐标换算交给 Desktop 的呈现变换逆矩阵。
		var pointerOffset = new Microsoft.Xna.Framework.Point(
			Math.Max(0, ViewportScreenRect.X), Math.Max(0, ViewportScreenRect.Y));
		var pointerScale = Microsoft.Xna.Framework.Vector2.One;		// ★ 选项语义是「未选中 GUIDesktop 时隐藏界面」⇒ 选中了 GUIDesktop 就该显示。
		//   旧实现只看 GuiEditMode，选中节点根本不参与判断：选中 GUIDesktop 后视口仍然空着，
		//   与菜单项承诺不符（也让"想看这份界面长什么样"必须先点「编辑」）。
		bool guiNodeSelected = FindSelectedLiveNode() is StoneEngine.GUI.GUIDesktop;
		bool show = IsPlaying || !Flags.GuiHideWhenNotSelected || GuiEditMode || guiNodeSelected;
		foreach (Node node in Scene.EnumerateAllNodesRecursive(current))
		{
			UIDesktop? uid = node.GetComponent<UIDesktop>();
			Desktop? desktop = uid?.Desktop;
			if (desktop == null) continue;
			// 2026-12-22：设计画布必须与 Player 同源 —— 取 GUI 资产自己的设计尺寸（uid.DesignWidth/Height），
			// 而不是全局 VirtualResolution。旧逻辑在 F6 把 VR 改成视口 RT 后，1280×720 的控件树被按 899×455
			// 排版 → 右侧/底部控件整体消失；Player 用资产设计尺寸所以正常。
			Microsoft.Xna.Framework.Point desktopDesign = designSize;
			if (uid != null && uid.DesignWidth > 0 && uid.DesignHeight > 0)
				desktopDesign = new Microsoft.Xna.Framework.Point(uid.DesignWidth, uid.DesignHeight);
			desktop.ConfigurePresentation(surfaceSize, desktopDesign, scaleMode);
			if (rectValid)
			{
				desktop.PointerOffset = pointerOffset;
				desktop.PointerScale = pointerScale;
			}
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
		GuiPreview.Bind(desktop, session.Asset, ResolveGuiTexture, LayoutGuiTransform(session.Asset));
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

}
