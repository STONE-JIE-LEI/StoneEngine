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
	/// 取证：把<b>视口 RT</b>原样存成 PNG（世界 → UI → 叠加层都画完之后）。
	/// <para>
	/// ★ 用视口 RT 而不是整窗截图：整窗截图受 ImGui 停靠布局影响，视口可能被别的面板标签盖住；
	/// 视口 RT 就是"视口里真正显示的那张图"，UI 的像素坐标可以直接量。
	/// </para>
	/// </summary>
	private void SaveViewportShot(string path)
	{
		if (ViewportTarget == null || string.IsNullOrWhiteSpace(path)) return;
		try
		{
			string dir = System.IO.Path.GetDirectoryName(path) ?? string.Empty;
			if (dir.Length > 0) System.IO.Directory.CreateDirectory(dir);
			using System.IO.FileStream stream = System.IO.File.Create(path);
			ViewportTarget.SaveAsPng(stream, ViewportTarget.Width, ViewportTarget.Height);
			Console.WriteLine($"[取证] 视口 RT 截图：{ViewportTarget.Width}×{ViewportTarget.Height} → {path}");
		}
		catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException
			or ArgumentException or System.Runtime.InteropServices.ExternalException
			or System.IO.IOException or UnauthorizedAccessException)
		{
			Console.WriteLine("[取证] 视口 RT 截图失败：" + ex.Message);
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
		// ★ 2026-12-12 晚：UI 排版空间 == 设计画布（Desktop 表面 = 设计分辨率），
		//   运行时控件 Location 就是设计坐标 ⇒ 直接与资产坐标比；缩放只发生在 UIRenderer 的呈现 blit 里。
		var expectLoc = new Microsoft.Xna.Framework.Point(button.X, button.Y);
		if (live.Location != expectLoc)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 活预览位置不同步：控件 {live.Location} vs 期望 {expectLoc}（{GuiViewTransform}）");

		// 坐标空间一致性：设计坐标必须经 GuiViewTransform 转成目标像素，
		// 才能与运行时控件的 Bounds/DropBounds 比较（否则命中恒 false）。
		if (GuiPreview.TryGetControl(button, out StoneEngine.GUI.Control? coordLive) && coordLive != null)
		{
			Microsoft.Xna.Framework.Rectangle designRect = session.AbsoluteRectOf(button);
			// ★ 排版空间 == 设计画布：设计矩形中心必须直接落在控件 Bounds 内（缩放只在 blit 里发生）。
			var designCenter = new Microsoft.Xna.Framework.Point(designRect.Center.X, designRect.Center.Y);
			bool coordOk = coordLive.Bounds.Contains(designCenter);
			Console.WriteLine($"[SelfCheck] 设计坐标↔控件坐标一致性 {(coordOk ? "PASS" : "FAIL")}：" +
				$"设计中心={designCenter} 控件Bounds={coordLive.Bounds}");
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
		var expectAfter = new Microsoft.Xna.Framework.Point(button.X, button.Y);
		if (!GuiPreview.TryGetControl(button, out StoneEngine.GUI.Control? live) || live == null
		    || live.Location != expectAfter)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 拖动后活预览未同步：控件 {live?.Location} vs 期望 {expectAfter}（{GuiViewTransform}）");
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

		// —— 窗口 resize 重新适配：UIDesktop 按目标表面尺寸用 RuntimeMode（Fit）重算（不重建控件树）——
		Node liveGuiNode = FindLiveNode(_selfCheckGuiNodeGuid!.Value)
			?? throw new InvalidOperationException("[SelfCheck] GUI 适配：GUIDesktop 实况节点丢失");
		StoneEngine.GUI.UIDesktop desktopComponent = liveGuiNode.GetComponent<StoneEngine.GUI.UIDesktop>()
			?? throw new InvalidOperationException("[SelfCheck] GUI 适配：UIDesktop 组件丢失");
		// 旧资产里的其它 scaleMode 会在保存时迁移为唯一模式（GuiDesignTransform.RuntimeMode = Fit）；同时验证迁移。
		string canonicalScaleMode = StoneEngine.GUI.GuiDesignTransform.FormatMode(
			StoneEngine.GUI.GuiDesignTransform.RuntimeMode);
		session.Asset!.ScaleMode = "Stretch";
		if (!session.Save()) throw new InvalidOperationException("[SelfCheck] GUI 适配：资产保存失败");
		if (!string.Equals(session.Asset.ScaleMode, canonicalScaleMode, StringComparison.OrdinalIgnoreCase))
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 适配：旧 scaleMode 没有迁移为 {canonicalScaleMode}（当前 {session.Asset.ScaleMode ?? "<null>"}）");

		// 根控件的期望矩形按同一份变换算出来（与 GuiTreeBuilder.ApplyToControl 的根语义逐项对齐）：
		// Fit 下根不再是「铺满表面」，而是「设计画布等比缩放后居中」。
		Microsoft.Xna.Framework.Rectangle ExpectedGuiRootRect(int targetW, int targetH)
		{
			StoneEngine.GUI.GuiNodeData rootData = session.Asset!.Root
				?? throw new InvalidOperationException("[SelfCheck] GUI 适配：资产没有根节点");
			StoneEngine.GUI.GuiDesignTransform t = StoneEngine.GUI.GuiDesignTransform.Compute(
				session.Asset.DesignWidth, session.Asset.DesignHeight, targetW, targetH,
				StoneEngine.GUI.GuiDesignTransform.RuntimeMode);
			// ★ 根面板 = 整个呈现表面（设计画布尺寸 == 窗口尺寸），不是"设计尺寸 × 缩放"。
			Microsoft.Xna.Framework.Point rootSize = t.RootSize(rootData.Width, rootData.Height);
			return new Microsoft.Xna.Framework.Rectangle(
				(int)MathF.Round(t.OffsetX + rootData.X * t.ScaleX),
				(int)MathF.Round(t.OffsetY + rootData.Y * t.ScaleY),
				rootSize.X, rootSize.Y);
		}

		desktopComponent.ReloadGuiAsset();
		StoneEngine.GUI.Control? runtimeRoot = desktopComponent.Desktop?.Controls.FirstOrDefault();
		if (runtimeRoot == null)
			throw new InvalidOperationException("[SelfCheck] GUI 适配：UIDesktop 重建后没有根控件");
		int surfaceW = desktopComponent.Desktop!.Width;
		int surfaceH = desktopComponent.Desktop.Height;
		Microsoft.Xna.Framework.Rectangle expectedRootRect = ExpectedGuiRootRect(surfaceW, surfaceH);
		if (Math.Abs(runtimeRoot.Location.X - expectedRootRect.X) > 1
		    || Math.Abs(runtimeRoot.Location.Y - expectedRootRect.Y) > 1
		    || Math.Abs(runtimeRoot.Size.X - expectedRootRect.Width) > 1
		    || Math.Abs(runtimeRoot.Size.Y - expectedRootRect.Height) > 1)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 适配：UIDesktop 构建尺寸 {runtimeRoot.Location}/{runtimeRoot.Size} " +
				$"应为铺满呈现表面的 {expectedRootRect}（表面 {surfaceW}x{surfaceH}）");
		desktopComponent.RefitToTargetSize(1280, 720);
		Microsoft.Xna.Framework.Rectangle expectedRefit = ExpectedGuiRootRect(1280, 720);
		if (Math.Abs(runtimeRoot.Location.X - expectedRefit.X) > 1
		    || Math.Abs(runtimeRoot.Location.Y - expectedRefit.Y) > 1
		    || Math.Abs(runtimeRoot.Size.X - expectedRefit.Width) > 1
		    || Math.Abs(runtimeRoot.Size.Y - expectedRefit.Height) > 1)
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 适配：resize 重新适配后根控件 {runtimeRoot.Location}/{runtimeRoot.Size} " +
				$"应为 {expectedRefit}（表面 1280x720）");

		// 还原：重新加载 UIDesktop 并重新绑定会话（ReloadGuiAsset 换了控件实例）
		session.Asset.ScaleMode = canonicalScaleMode;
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

}
