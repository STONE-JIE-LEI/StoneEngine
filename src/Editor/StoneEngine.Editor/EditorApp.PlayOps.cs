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
	/// <summary>
	/// 失焦重绘：世界重画 + ImGui 面板重画（MonoGame 在窗口不活跃时会跳过 Draw，
	/// 不续帧的话切到 Player/其它窗口后编辑器面板会"冻住"）。
	/// </summary>
	protected override void InactiveRepaint(GameTime gameTime)
		=> RenderInactiveFrame(gameTime, () => (ImGui as StoneEngine.ImGui.ImGuiSystem)?.RenderFrame(gameTime));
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

		string badge = PlayUseEditorCamera && _playEditorCamera != null ? "运行时预览 · 编辑器相机" : "运行时预览";
		System.Numerics.Vector2 badgeSize = ImGuiNET.ImGui.CalcTextSize(badge);
		System.Numerics.Vector2 bp0 = new System.Numerics.Vector2(p0.X + 12f, p0.Y + 12f);
		System.Numerics.Vector2 bp1 = new System.Numerics.Vector2(
			bp0.X + badgeSize.X + 20f, bp0.Y + badgeSize.Y + 12f);
		dl.AddRectFilled(bp0, bp1,
			ImGuiNET.ImGui.GetColorU32(new System.Numerics.Vector4(0f, 0f, 0f, 0.85f)), 6f);
		dl.AddText(new System.Numerics.Vector2(bp0.X + 10f, bp0.Y + 6f),
			ImGuiNET.ImGui.GetColorU32(new System.Numerics.Vector4(0.98f, 0.78f, 0.38f, 1f)), badge);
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

	// ==================== 独立取景（始终开启）====================
	// ★ 2026-12-13 用户定调：视口**始终独立取景**（自由相机），不再提供"兼容性开关"。
	//   理由：编辑视口本来就需要"看场景 + 看主相机取景框"；与运行时共用主相机会让视口只能看到
	//   主相机画面，反而看不清取景范围。运行时（F5/F6/打包）默认仍用游戏主相机；
	//   F6 可选择「视口预览使用编辑器相机作主相机」（PlayUseEditorCamera）来自由观察运行结果。
	/// <summary>独立取景恒为 true（保留成员是为了兼容旧代码/自检；setter 不再改变行为）。</summary>
	public bool IndependentViewCamera
	{
		get => !IsPlaying;
		set { /* 恒开启：忽略写入（历史开关已废弃） */ }
	}

	/// <summary>
	/// 把当前编辑场景的自由相机挂到 <see cref="SceneManager.CameraOverride"/>（每帧 Rendered 调用）。
	/// 切标签/切场景后 EditScene 换了实例，override 必须跟着换绑。
	/// <para>
	/// 编辑态始终使用自由相机独立取景；F6 视口预览默认仍由场景主相机渲染，
	/// 仅当 <see cref="PlayUseEditorCamera"/> 开启时才把编辑栈里的自由相机挂到会话栈作主相机。
	/// F5 独立运行与打包产物是另一个进程，不受此选项影响。
	/// </para>
	/// </summary>
	private void SyncIndependentViewCamera()
	{
		if (Scenes == null) return;
		if (IsPlaying)
		{
			Camera2D? editorCamera = PlayUseEditorCamera ? _playEditorCamera : null;
			if (editorCamera != null)
			{
				if (!ReferenceEquals(Scenes.CameraOverride, editorCamera))
					Scenes.CameraOverride = editorCamera;
			}
			else if (Scenes.CameraOverride != null)
			{
				Scenes.CameraOverride = null;
			}
			return;
		}

		Camera2D? free = EditScene?.FreeCamera;
		if (free == null)
		{
			Scenes.CameraOverride = null;
			return;
		}
		if (ReferenceEquals(Scenes.CameraOverride, free)) return;

		// 首次挂绑：把自由相机放到主相机当前取景处并拉远一档（看得见主相机框），避免画面跳到原点。
		ICamera2D? previous = Scenes.CameraOverride;
		Scenes.CameraOverride = null;
		Camera2D? main = Scenes.ActiveCamera as Camera2D;
		Scenes.CameraOverride = previous;

		if (main != null && !ReferenceEquals(main, free))
		{
			free.Position = main.Position;
			free.Origin = main.Origin;
			free.Rotation = main.Rotation;
			free.Zoom = Math.Max(0.05f, main.Zoom * 0.6f);
		}
		Scenes.CameraOverride = free;
	}

	/// <summary>F6 会话对应的编辑场景/自由相机（播放期间 EditScene 为 null，编辑栈仍保留在进程中）。</summary>
	private EditorScene? _playEditorScene;
	private Camera2D? _playEditorCamera;

	/// <summary>
	/// 视口预览（F6）运行时是否使用编辑器自由相机作为主相机。
	/// <para>
	/// 默认关闭（使用场景主相机，与 Player 行为一致）；开启后会话栈的
	/// <see cref="SceneManager.CameraOverride"/> 指向编辑场景的自由相机，
	/// 渲染、脚本与输入读取的 <see cref="SceneManager.ActiveCamera"/> 都是这台相机。
	/// 运行期间可随时切换，退出预览后恢复编辑视口取景。
	/// </para>
	/// </summary>
	public bool PlayUseEditorCamera
	{
		get => Flags.PlayUseEditorCamera;
		set
		{
			if (Flags.PlayUseEditorCamera == value) return;
			Flags.PlayUseEditorCamera = value;
			SyncIndependentViewCamera();
		}
	}

	public void StartPlay()
	{
		if (IsPlaying || Workspace == null)
		{
			return;
		}
		// ★ 进入 F6 前先摘掉编辑栈上的 override（编辑栈会被冻结）；会话栈是否重新挂编辑器自由相机
		//   由 PlayUseEditorCamera 显式决定，绝不把编辑栈的 override 状态隐式带进运行场景。
		if (Scenes != null) Scenes.CameraOverride = null;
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
			// 记录编辑栈的自由相机：预览期间 EditScene 为 null，但开启「使用编辑器相机」时仍需引用它。
			EditorScene? playEditorScene = EditScene;
			IsPlaying = true;
			_playEditorScene = playEditorScene;
			_playEditorCamera = playEditorScene?.FreeCamera;
			// F6 运行时预览：虚拟分辨率跟随视口 RT 表面（与 Player AutoVirtualResolution 同口径，铺满无信箱）。
			SyncCameraSpaceOverride();
			// 运行期 AI 叠加诊断按「每次 F6 播放会话」重新计数（供自检断言本次会话确实绘制；StopPlay 后保留最后值）。
			AIOverlay.ResetRuntimeStats();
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
			SyncIndependentViewCamera();
			InputPipeline.GetLayer<GamePlayerInputLayer>().Enabled = true;
		}
		catch (Exception exception)
		{
			IsPlaying = false;
			_playEditorScene = null;
			_playEditorCamera = null;
			RestoreEditVirtualResolution();
			SyncCameraSpaceOverride();
			SetPlayWriteBlock(false);
			if (TriggerSystem.Instance != null)
			{
				TriggerSystem.Instance.Enabled = false;
			}
			EndPreviewEngineSettings();
			DisposePlaySceneStack();
			SyncIndependentViewCamera();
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
		// 自检 / 播放态取证（--play-shot）无交互：视为确认（真实用户仍会看到一次提示）
		if (IsSelfCheck || _options.PlayShot)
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
			if (!FlushDirtyTileMaps(out string tileError, refreshCatalog: false) && !string.IsNullOrEmpty(tileError))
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

	public void StopPlay()
	{
		if (!IsPlaying)
		{
			return;
		}
		try
		{
			IsPlaying = false;
			_playEditorScene = null;
			_playEditorCamera = null;
			// 退出 F6 预览：虚拟分辨率恢复为工程设计分辨率（编辑视口再由 SyncCameraSpaceOverride 设自由空间覆盖）。
			RestoreEditVirtualResolution();
			SyncCameraSpaceOverride();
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
			// 回到编辑态：若独立取景仍开着，重新把自由相机挂回 override（ReloadScene 换了场景实例）。
			SyncIndependentViewCamera();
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
		// ★ 专用后台线程 + 低于正常优先级：自包含 publish / Roslyn / 压缩是长重任务，
		//   不能放线程池抢 UI 线程，也不能与编辑器争抢 CPU（否则编辑器明显卡顿，像被"堵住"）。
		_playBuildTask = Task.Factory.StartNew(() =>
		{
			try { Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; } catch { }
			return PlayBuildService.Build(request, token);
		}, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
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
		if (!FlushDirtyTileMaps(out string tileError, refreshCatalog: false))
		{
			error = tileError;
			return false;
		}
		// 目录刷新只做一次（此前是「显式 1 次 + 每个脏瓦片地图各 1 次 + 显式再 1 次」，
		// 每张瓦片地图保存都会触发全量目录扫描/写 assets.json/刷新引用问题 ⇒ F5 点下去明显卡顿）。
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

	private bool FlushDirtyTileMaps(out string error, bool refreshCatalog = true)
	{
		if (RejectWriteDuringPlay("保存瓦片地图"))
		{
			error = "运行时预览期间不写盘";
			return false;
		}
		error = string.Empty;
		_tileEdit?.EndStroke();
		var savedAssetNames = new List<string>();
		foreach (Guid guid in _tileJournal.DirtyNodes.ToList())
		{
			TileMap map = ResolveEditableMap(guid).Map;
			if (map == null)
			{
				_tileJournal.Forget(guid);
				continue;
			}
			string? mapAssetName = map.MapAssetName;
			// ★ 批量保存：单张保存不各自触发 NotifyAssetChanged（每次都会全量 RefreshCatalog）；
			//   统一在这里失效资源缓存，并在循环后只刷新一次目录。
			string err = SaveTileMapAsset(map, notifyAssetChanged: false);
			if (err == null)
			{
				if (!string.IsNullOrEmpty(mapAssetName)) savedAssetNames.Add(mapAssetName);
				continue;
			}
			error = "瓦片地图《" + (map.MapAssetName ?? map.Name) + "》无法落盘：" + err;
			return false;
		}
		if (savedAssetNames.Count > 0)
		{
			IResourceManager? rm = GetService<IResourceManager>();
			foreach (string assetName in savedAssetNames)
				rm?.Invalidate(assetName);
			if (refreshCatalog) RefreshCatalog();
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
			// 安全三包构建的 ExecutablePath 是 <SafeName>.exe（Launcher 自解压引擎包），
			// 无需参数：Launcher 自动发现同目录同名 .gpkg/.spak，解包后启动引擎缓存里的 Player，
			// 并等待 Player 退出后透传退出码（StopGameProcessOnly 的 Kill(entireProcessTree:true) 会连带结束子进程）。
			// CreateNoWindow=true：Launcher 是 console Exe，F5 时别弹出多余的黑框；日志/错误看 userData\Logs 与 launcher.log。
			ProcessStartInfo psi = new ProcessStartInfo(result.ExecutablePath)
			{
				WorkingDirectory = result.OutputDirectory,
				UseShellExecute = false,
				CreateNoWindow = true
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
		// ★ 不阻塞 UI 线程：旧实现 process.WaitForExit(3000) 在按 Shift+F5 / 重按 F5 / 退出编辑器时
		//   最多把主线程堵 3 秒（被杀进程慢/带子进程时尤其明显）。这里只发 Kill，等待/释放丢后台。
		try
		{
			if (!process.HasExited)
			{
				process.Kill(entireProcessTree: true);
			}
		}
		catch (Exception ex)
		{
			DebugLog.Warn("[播放] 停止游戏进程失败：" + ex.Message);
		}
		Task.Run(() =>
		{
			try { process.WaitForExit(3000); } catch { }
			try { process.Dispose(); } catch { }
		});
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
				// 文件树/图标纹理同样必须在 ImGui/设备释放前注销并释放。
				_ui?.DisposeFileIcons();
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

}
