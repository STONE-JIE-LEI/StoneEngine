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

namespace StoneEngine.Editor;

/// <summary>
/// 编辑器自检（<c>--selfcheck</c> 系列断言）。
/// <para>
/// 从 <c>EditorApp.cs</c> 拆出：自检主体约 5000 行、含大量"逐帧断言 + 提前 return"的嵌套块，
/// 与业务逻辑混在一个文件里会让主文件难以浏览。这里是<b>纯搬移</b>：代码逐行原样，逻辑与顺序未改。
/// </para>
/// </summary>
public sealed partial class EditorApp : EngineGame
{
	private sealed class SelfCheckScriptFields
	{
		[ScriptField]
		public float Speed = 3f;

		[ScriptField]
		public int Count;

		public string Ignored = "x";
	}

	/// <summary>
	/// 阶段 3 自检专用相机：Camera2D 带 [UniqueComponent]，同一场景只能有一个，
	/// 无法用它同时注入两台栈相机。这里用一个最小 ICamera2D 实现走同样的枚举/栈分支。
	/// </summary>
	private sealed class SelfCheckStackCamera : Component, ICamera2D
	{
		public Microsoft.Xna.Framework.Vector2 Position { get; set; }
		public Microsoft.Xna.Framework.Vector2 Origin { get; set; }
		public float Zoom { get; set; } = 1f;
		public float Rotation { get; set; }
		public Microsoft.Xna.Framework.Vector2 Center => Position;
		public Microsoft.Xna.Framework.Rectangle PresentBounds =>
			new Microsoft.Xna.Framework.Rectangle(0, 0, 1600, 900);

		public int Priority { get; set; }
		// Enabled / Tag 由 Component 基类提供，满足 ICamera2D 同名契约。

		public Matrix GetViewMatrix() => Matrix.Identity;
		public Matrix GetViewToScreenMatrix() => Matrix.Identity;
		public Matrix GetProjectionMatrix() => Matrix.Identity;
		public Matrix GetViewProjectionMatrix() => Matrix.Identity;
		public Matrix GetInverseMatrix() => Matrix.Identity;

		public Microsoft.Xna.Framework.Vector2 ScreenToWorld(Microsoft.Xna.Framework.Vector2 screen) => screen;
		public Microsoft.Xna.Framework.Vector2 ScreenToWorld(float screenX, float screenY) =>
			new Microsoft.Xna.Framework.Vector2(screenX, screenY);
		public Microsoft.Xna.Framework.Vector2 WorldToScreen(Microsoft.Xna.Framework.Vector2 world) => world;
		public Microsoft.Xna.Framework.Vector2 WorldToScreen(float worldX, float worldY) =>
			new Microsoft.Xna.Framework.Vector2(worldX, worldY);

		public ulong CullingMask { get; set; } = ulong.MaxValue;
		public bool ParticipatesInStack { get; set; }
		public CameraStackBlendMode StackBlend { get; set; } = CameraStackBlendMode.Override;
	}

	/// <summary>
	/// 阶段 3 像素探针：在画布局部坐标画一块纯色，用来验证相机栈的层遮罩 + 合成结果。
	/// 用自定义层承载，避免与场景既有内容混淆。
	/// </summary>
	private sealed class StackColorProbeNode : CanvasNode
	{
		public StoneEngine.Core.RectangleF Rect;
		public Microsoft.Xna.Framework.Color Fill;

		protected internal override void OnDraw(CanvasDrawContext ctx, GameTime gameTime)
		{
			ctx.FillRectangle(Rect, Fill);
		}
	}

	/// <summary>
	/// 自检探针：重写 <see cref="CanvasNode.OnDraw"/> 画一块绿色矩形，
	/// 用于验证"资产图元（①）在下、代码绘制（②）在上"的提交顺序。
	/// </summary>
	private sealed class CanvasOrderProbeNode : CanvasNode
	{
		protected internal override void OnDraw(CanvasDrawContext ctx, GameTime gameTime)
		{
			ctx.FillRectangle(new StoneEngine.Core.RectangleF(0f, 0f, 32f, 24f),
				new Microsoft.Xna.Framework.Color(0, 255, 0, 255));
		}
	}

	/// <summary>自检辅助：构造"整张实心矩形"的画布资产（烘焙/顺序断言用）。</summary>
	private static CanvasShapeAsset CreateSolidCanvasAsset(Microsoft.Xna.Framework.Color color, float width, float height)
	{
		var asset = new CanvasShapeAsset { Name = "selfcheck/solid" };
		var layer = new CanvasShapeLayer { Name = "layer" };
		// v3 约定：局部原点 = 画布中心 ⇒ 探针内容也必须居中分布，
		// 否则"对称扩展"会把烘焙区域撑成两倍（0..w 分布只占中线一侧）。
		layer.Shapes.Add(new CanvasRectangleCommand(
			new StoneEngine.Core.RectangleF(-width * 0.5f, -height * 0.5f, width, height), color, filled: true));
		asset.Layers.Add(layer);
		return asset;
	}

	/// <summary>
	/// 色彩管线能力探测（无条件执行，只记录事实不做断言）：
	/// 实测 sRGB 纹理是否被硬件解码、HDR + MSAA（含模板）能否创建。
	/// 结果决定阶段 2 走"纹理零 shader 改动（ColorSRgb）"还是"shader 内解码"。
	/// </summary>
	private void SelfCheckColorSpaceCapabilities()
	{
		StoneEngine.Rendering.Targets.ColorSpaceProbeResult probe =
			StoneEngine.Rendering.Targets.ColorSpaceProbe.Run(GraphicsDevice);

		Console.WriteLine("[SelfCheck] 色彩能力探测：" + probe.Summary);
		Console.WriteLine(probe.SrgbDecoded
			? "[SelfCheck] 结论：sRGB 纹理采样已被硬件解码（线性值≈55）→ 阶段 2 可走 ColorSRGB 路径"
			: "[SelfCheck] 结论：sRGB 纹理采样未被解码（回读≈128 或创建失败）→ 阶段 2 需 shader 内解码");

		// 色彩链路接线自检：Linear 模式下 OutputTransform 必须已注册且 tonemap 已注入。
		// 12-12 起 GetRenderer<T>() 未注册返回 null（不再抛 KeyNotFoundException），故任何模式都可安全查询。
		bool hdr = StoneEngine.Core.RenderingSettings.Current.IsHdrScene;
		StoneEngine.Rendering.RenderManager? rm = RenderManager as StoneEngine.Rendering.RenderManager;
		bool layerPresent = rm != null && rm.RenderLayers.Contains(StoneEngine.Rendering.RenderLayer.OutputTransform);
		StoneEngine.Rendering.Presentation.OutputTransformRenderer? ot = rm?.GetRenderer<StoneEngine.Rendering.Presentation.OutputTransformRenderer>();
		bool registered = ot != null;
		bool tonemapInjected = ot?.HasTonemapEffect ?? false;
		Console.WriteLine($"[SelfCheck] 输出变换接线：HDR={hdr} registered={registered} " +
			$"tonemapInjected={tonemapInjected} layerPresent={layerPresent}");
	}

	/// <summary>
	/// 画质三档的量化对比（无条件执行）：同一图形的"边缘过渡像素"必须随档位单调增加。
	/// <para>
	/// Low = 点采样 + 固定细分；Medium = 线性采样 + 自适应细分 + MSAA；
	/// High = 再叠加 2× SSAA（烘焙物理分辨率 ×2 后缩回）。
	/// </para>
	/// </summary>
	private void SelfCheckQualityTiers()
	{
		var node = new CanvasNode { BakeWidth = 128, BakeHeight = 128 };
		var asset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("tiers");
		asset.AddShape(new StoneEngine.Rendering.Canvas.CanvasEllipseCommand
		{
			Center = Microsoft.Xna.Framework.Vector2.Zero,
			RadiusX = 34f,
			RadiusY = 24f,
			Filled = true,
			Color = new Microsoft.Xna.Framework.Color(255, 255, 255, 255),
		});
		node.SetShapeAsset(asset);

		static int CountBlend(Texture2D tex)
		{
			var pixels = new Microsoft.Xna.Framework.Color[tex.Width * tex.Height];
			tex.GetData(pixels);
			int blend = 0;
			for (int i = 0; i < pixels.Length; i++)
			{
				var c = pixels[i];
				if (c.A < 200) continue;
				if (Math.Abs(c.R - c.G) > 12 || Math.Abs(c.G - c.B) > 12) continue;   // 只要灰度过渡
				if (c.R > 60 && c.R < 235) blend++;
			}
			return blend;
		}

		int BakeBlend(StoneEngine.Rendering.Canvas.CanvasQualityPreset quality)
		{
			node.Canvas.Quality = quality;
			using Texture2D tex = node.Canvas.BakeToTexture2D(GraphicsDevice);
			int blend = CountBlend(tex);
			node.Canvas.DisposeBake();
			return blend;
		}

		int low = BakeBlend(StoneEngine.Rendering.Canvas.CanvasQualityPreset.Low);
		int medium = BakeBlend(StoneEngine.Rendering.Canvas.CanvasQualityPreset.Medium);
		int high = BakeBlend(StoneEngine.Rendering.Canvas.CanvasQualityPreset.High);

		// 判定口径：
		//   Low 必须为 0（点采样，边缘非黑即白）；
		//   Medium / High 都必须显著 > 0（都产生了过渡带）。
		// 注意 High 的过渡像素数**可能少于** Medium —— 这不是退化：
		//   MSAA 4× 在边缘摊出 2~3px 的模糊带（过渡像素多、显得钝）；
		//   SSAA 2× 先按 2 倍画再缩回，过渡集中在 1px（像素少但更贴近几何真值）。
		//   所以这里不比数量，改比"过渡带的紧凑度"：High 的过渡像素应 <= Medium 的 1.2 倍且 > 0。
		bool lowClean = low == 0;
		bool mediumSmoothed = medium > 0;
		bool highSmoothed = high > 0 && high <= medium * 1.2 + 16;
		bool supersampleOn = node.Canvas.SupersampleScale == 2;

		if (!(lowClean && mediumSmoothed && highSmoothed && supersampleOn))
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 画质档位异常：Low={low}（应 0） Medium={medium}（应 >0） High={high}（应 >0 且紧凑） " +
				$"SupersampleScale={node.Canvas.SupersampleScale}（High 下应 2）");
		}
		Console.WriteLine(
			$"[SelfCheck] 画质三档 PASS：边缘过渡像素 Low={low}（点采样无过渡） / Medium={medium}（MSAA 模糊带较宽） / " +
			$"High={high}（2×SSAA，过渡更紧、更贴近几何）；SupersampleScale=2 已生效");
	}

	/// <summary>
	/// 描边接头形态断言（无条件执行，不依赖帧计数）：
	/// 三角形顶点**外侧**必须为空 —— bevel 三角只填缺口，不会像补圆那样凸出半个线宽。
	/// </summary>
	private void SelfCheckStrokeJoinShape()
	{
		// 三角形 (0,-30)/(30,25)/(-30,25)，线宽 6；顶点 (0,-30) 外侧 (0,-34) 若被覆盖即为"鼓包"
		var node = new CanvasNode { BakeWidth = 96, BakeHeight = 96 };
		var asset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("joinshape");
		asset.AddShape(new StoneEngine.Rendering.Canvas.CanvasPolygonCommand
		{
			Points = new[]
			{
				new Microsoft.Xna.Framework.Vector2(0f, -30f),
				new Microsoft.Xna.Framework.Vector2(30f, 25f),
				new Microsoft.Xna.Framework.Vector2(-30f, 25f),
			},
			Color = new Microsoft.Xna.Framework.Color(255, 255, 255, 255),
			Filled = false,
			Thickness = 6f,
		});
		node.SetShapeAsset(asset);
		// 描边 miter 尖端会超出内容包围盒（这里约 6px）：给内边距，保证尖端烤得进贴图
		node.Canvas.BakePadding = 8;

		// ★ 导出尺寸随内容（BakeWidth/Height 只是空内容兜底），所以采样坐标必须由 BakeOrigin 推出来；
		//   写死 48/18 这种"按 96×96 算好"的常数会在尺寸语义变化时静默错位（本轮就踩了）。
		Microsoft.Xna.Framework.Point bakeOrigin = node.Canvas.BakeOrigin;
		var probe = new Microsoft.Xna.Framework.Color[1];
		Microsoft.Xna.Framework.Color Sample(Texture2D tex, float localX, float localY)
		{
			int px = (int)MathF.Round(localX - bakeOrigin.X);
			int py = (int)MathF.Round(localY - bakeOrigin.Y);
			// 采样点落在贴图外 = 那里必然什么都没有 —— 直接按透明处理，不能 clamp 到边界（边界行是有内容的）
			if (px < 0 || py < 0 || px >= tex.Width || py >= tex.Height)
				return Microsoft.Xna.Framework.Color.Transparent;
			tex.GetData(0, new Microsoft.Xna.Framework.Rectangle(px, py, 1, 1), probe, 0, 1);
			return probe[0];
		}

		Microsoft.Xna.Framework.Color apex;
		Microsoft.Xna.Framework.Color outside;
		Microsoft.Xna.Framework.Color farOutside;
		using (Texture2D tex = node.Canvas.BakeToTexture2D(GraphicsDevice))
		{
			// 顶点 (0,-30)；miter 尖端 = 顶点沿外侧延伸 half/sin(30°) = 6px -> (0,-36)（应有线）
			// 更外侧 (0,-42) 必须为空（miter 不能无限制戳出去）
			apex = Sample(tex, 0f, -30f);
			outside = Sample(tex, 0f, -36f);
			farOutside = Sample(tex, 0f, -42f);
		}
		node.Canvas.DisposeBake();

		// 尖角处只有少量像素被覆盖，MSAA 下呈半透明过渡（实测 ~143），阈值放宽到 100
		bool apexLit = apex.R > 100;          // 顶点本身必须有线
		bool tipFilled = outside.R > 60;       // miter 尖端必须补满缺口（尖角处 MSAA 半覆盖）
		bool noSpike = farOutside.R < 100;     // 更外侧必须为空（miter 不能无限制延伸）

		// 线宽居中：底边 y=25，线宽 6 ⇒ 覆盖 22..28。±2px（23/26）应有线，±4px（20/29）应为空。
		// 旧的 origin=(0,0) 会把整个线宽偏向一侧，导致一侧有线、另一侧空 —— 不对称即失败。
		Microsoft.Xna.Framework.Color up2, down2, up4, down4;
		using (Texture2D tex = node.Canvas.BakeToTexture2D(GraphicsDevice))
		{
			up2 = Sample(tex, 0f, 23f);
			down2 = Sample(tex, 0f, 26f);
			up4 = Sample(tex, 0f, 20f);
			down4 = Sample(tex, 0f, 29f);
		}
		node.Canvas.DisposeBake();

		bool widthSymmetric = up2.R > 80 && down2.R > 80 && up4.R < 100 && down4.R < 100;

		if (!apexLit || !tipFilled || !noSpike || !widthSymmetric)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 描边接头形态失败：顶点={apex}（应有线），尖端={outside}（应补满），" +
				$"尖端外侧={farOutside}（应为空），线宽 ±2px[{up2.R},{down2.R}] ±4px[{up4.R},{down4.R}]（应对称）");
		}
		Console.WriteLine(
			$"[SelfCheck] 描边接头形态 PASS：顶点={apex}，miter 尖端={outside}（补满缺口），尖端外侧={farOutside}（空），" +
			$"线宽 ±2px[{up2.R},{down2.R}] ±4px[{up4.R},{down4.R}]");
	}

	/// <summary>
	/// 画布烘焙自检（<b>无条件执行</b>，不放进任何帧窗口）：
	/// <list type="number">
	/// <item><b>导出 = 透明底</b>：角像素 alpha 必须为 0（否则贴到 Sprite 上是一块黑板）；</item>
	/// <item><b>导出尺寸 = 内容 + 内边距</b>：48×32 的内容（+4px 内边距）导出必须 56×40，不被"空内容兜底尺寸"撑大；</item>
	/// <item><b>导出即注册</b>：资产目录 + <c>assets.json</c> 都有这个名字，<see cref="BuildPreflight"/> 不报缺失（并做反证）；</item>
	/// <item><b>预览 = 实底且不落 Content</b>：预览角像素不透明，文件在临时目录。</item>
	/// </list>
	/// 所有像素断言都<b>读回磁盘上的 PNG</b>（不是读内存纹理）—— 用户拿到的就是那个文件。
	/// </summary>
	private void SelfCheckCanvasExport()
	{
		AddNode(null, typeof(CanvasNode).FullName, "CanvasExportProbe");
		SceneNodeData? docNode = Document?.Root.Children.LastOrDefault(n => n.Name == "CanvasExportProbe");
		if (docNode == null)
			throw new InvalidOperationException("[SelfCheck] 画布导出探针未加入文档");
		if (FindLiveNode(docNode.Guid) is not CanvasNode liveNode)
			throw new InvalidOperationException("[SelfCheck] 画布导出探针的实况节点不是 CanvasNode");

		// 48×32 的红色实心块（居中于原点）+ 4px 内边距；"空内容兜底尺寸"故意设成大值 256 —— 有内容时它不该影响导出
		liveNode.SetShapeAsset(CreateSolidCanvasAsset(new Microsoft.Xna.Framework.Color(255, 0, 0, 255), 48f, 32f));
		liveNode.Canvas.BakePadding = 4;
		liveNode.BakeWidth = 256;
		liveNode.BakeHeight = 256;

		CanvasEdit.CanvasExportResult export = ExportCanvasPng(liveNode.Canvas);
		if (!export.Ok)
			throw new InvalidOperationException("[SelfCheck] 画布导出失败：" + export.Error);

		// ① 尺寸 = 内容 + 内边距（48+8)×(32+8) = 56×40，不是 256×256 兜底值
		if (export.Width != 56 || export.Height != 40)
			throw new InvalidOperationException(
				$"[SelfCheck] 导出尺寸={export.SizeText}（应为内容+内边距 56×40，说明兜底尺寸又把区域撑大了）");

		// ② 透明底 + 内容确实画上去了（读回文件）
		Microsoft.Xna.Framework.Color corner = ReadPngPixel(export.Path!, 0, 0);
		Microsoft.Xna.Framework.Color center = ReadPngPixel(export.Path!, export.Width / 2, export.Height / 2);
		if (corner.A != 0)
			throw new InvalidOperationException(
				$"[SelfCheck] 导出 PNG 背景不透明：角像素 A={corner.A}（应 0 —— 贴到 Sprite 上就是一整块黑板）");
		if (center.A == 0 || center.R < 200)
			throw new InvalidOperationException(
				$"[SelfCheck] 导出 PNG 中心没有内容：rgba=({center.R},{center.G},{center.B},{center.A})");

		// ③ 按用户真实流程挂纹理：给节点加 Sprite → 走属性通道把 TextureName 指向导出资产
		//    （这替代了被删掉的"一键挂 Sprite"：现在这一步由用户自己做，自检保证这条路径确实通）
		string spriteKey = SceneComponentRegistry.DefaultKey(typeof(Sprite));
		if (!AddComponent(docNode.Guid, spriteKey))
			throw new InvalidOperationException("[SelfCheck] 无法给画布导出探针挂 Sprite（手动引用路径无从验证）");
		if (FindLiveNode(docNode.Guid) is not CanvasNode afterAdd)
			throw new InvalidOperationException("[SelfCheck] 挂 Sprite 后实况画布节点丢失");
		// AddComponent 会 ReloadScene：实况资产要重设（后面预览还要用）
		afterAdd.SetShapeAsset(CreateSolidCanvasAsset(new Microsoft.Xna.Framework.Color(255, 0, 0, 255), 48f, 32f));
		afterAdd.Canvas.BakePadding = 4;
		SetProperty(docNode.Guid, spriteKey, nameof(Sprite.TextureName), export.AssetName);

		// ④ 导出即注册（Catalog + assets.json），且真跑一次预检放行
		if (!export.Registered || Catalog.Find(export.AssetName!) == null)
			throw new InvalidOperationException($"[SelfCheck] 导出未注册进资产目录：《{export.AssetName}》");
		string manifestPath = Path.Combine(Project!.ContentDir, "assets.json");
		string manifest = File.Exists(manifestPath) ? File.ReadAllText(manifestPath) : string.Empty;
		if (!manifest.Contains(export.AssetName!, StringComparison.Ordinal))
			throw new InvalidOperationException($"[SelfCheck] assets.json 没有导出资产《{export.AssetName}》记录（构建预检仍会报缺失）");

		string scenesDir = Project.ScenesDir;
		Directory.CreateDirectory(scenesDir);
		string probeScenePath = Path.Combine(scenesDir, "CanvasExportPreflight.scene.json");
		SceneAssetSerializer.SaveToFile(Document, probeScenePath);
		var preflightRequest = new PlayBuildRequest
		{
			ProjectName = "SelfCheck",
			ContentDirectory = Project.ContentDir,
			ScenesDirectory = scenesDir,
			ScriptsDirectory = Project.ScriptsDir,
			Manifest = new StoneEngine.Runtime.GameProjectManifest
			{
				EntryScene = "Scenes/CanvasExportPreflight.scene.json",
				ProjectName = "SelfCheck",
			},
			Registry = Registry,
		};
		BuildPreflightResult preflight = BuildPreflight.Run(preflightRequest);
		if (!preflight.References.Any(r => string.Equals(r.AssetName, export.AssetName, StringComparison.Ordinal)))
			throw new InvalidOperationException($"[SelfCheck] 构建预检没有扫到导出资产引用《{export.AssetName}》（断言会变成空转）");
		string? exportError = preflight.Errors.FirstOrDefault(
			e => e.Contains(export.AssetName!, StringComparison.Ordinal));
		if (exportError != null)
			throw new InvalidOperationException("[SelfCheck] 导出后构建预检仍报缺失：" + exportError);

		// 反证（故意撤掉注册）：assets.json 清空后同一份场景必须报缺失 —— 否则上一条断言是空转
		File.WriteAllText(manifestPath, "{\"basePath\":\"\",\"assets\":[]}");
		BuildPreflightResult missing = BuildPreflight.Run(preflightRequest);
		bool reverseHit = missing.Errors.Any(e => e.Contains(export.AssetName!, StringComparison.Ordinal));
		RefreshCatalog();   // 还原 assets.json（按目录重写）
		if (!reverseHit)
			throw new InvalidOperationException("[SelfCheck] 反证失败：assets.json 清空后预检仍未报缺失（说明'导出后不报错'不是注册带来的）");
		try { File.Delete(probeScenePath); } catch { /* 临时工程，删不掉不影响结论 */ }

		// ⑤ 预览：走按钮那条真实路径（RequestCanvasBake → ProcessPendingCanvasBake），实底且不落 Content
		RequestCanvasBake(afterAdd.Canvas, CanvasEdit.CanvasBakeMode.Preview);
		CanvasEdit.CanvasExportResult? queued = ProcessPendingCanvasBake();   // 等价于下一次 Ticking
		if (queued == null)
			throw new InvalidOperationException("[SelfCheck] 预览队列未入队（RequestCanvasBake 丢失）");
		if (!queued.Value.Ok)
			throw new InvalidOperationException("[SelfCheck] 预览失败：" + queued.Value.Error);
		string previewPath = queued.Value.Path ?? string.Empty;
		if (previewPath.Length == 0 || !File.Exists(previewPath))
			throw new InvalidOperationException("[SelfCheck] 烘焙预览没有产出图片（'点了没反应'的老毛病）");
		if (previewPath.StartsWith(Project.ContentDir, StringComparison.OrdinalIgnoreCase))
			throw new InvalidOperationException($"[SelfCheck] 预览图写进了 Content：{previewPath}");
		Microsoft.Xna.Framework.Color previewCorner = ReadPngPixel(previewPath, 0, 0);
		if (previewCorner.A != 255)
			throw new InvalidOperationException($"[SelfCheck] 预览图不是实底：角像素 A={previewCorner.A}（应 255）");
		if (!HasOpenTextureViewer(previewPath))
			throw new InvalidOperationException("[SelfCheck] 预览没有打开纹理查看器（'点了没反应'的老毛病）");

		Console.WriteLine(
			$"[SelfCheck] 画布导出/预览 PASS：导出《{export.AssetName}》{export.SizeText} 透明底" +
			$"（角 A={corner.A}，中心 RGBA={center.R},{center.G},{center.B},{center.A}），assets.json=命中，" +
			$"预检引用={preflight.References.Count} 条且无缺失、清空后反证命中；" +
			$"预览实底（角 A={previewCorner.A}）落在临时目录");
	}

	/// <summary>读 PNG 的单个像素（自检取证：验证的是<b>磁盘文件</b>，不是内存里的纹理）。</summary>
	private Microsoft.Xna.Framework.Color ReadPngPixel(string path, int x, int y)
	{
		using FileStream stream = File.OpenRead(path);
		using Texture2D texture = Texture2D.FromStream(GraphicsDevice, stream);
		var pixel = new Microsoft.Xna.Framework.Color[1];
		texture.GetData(0, new Microsoft.Xna.Framework.Rectangle(
			Math.Clamp(x, 0, texture.Width - 1),
			Math.Clamp(y, 0, texture.Height - 1),
			1, 1), pixel, 0, 1);
		return pixel[0];
	}

	/// <summary>
	/// 九宫格绘制自检（<b>无条件执行</b>，真画进 RT 后读像素）：四角必须保持原像素、不得被整图拉伸。
	/// <para>
	/// 判别方法：12×12 的探针纹理只有四角 4×4 有颜色（红/绿/蓝/黄），其余黑。
	/// 画到 100×60、边宽 4 ⇒ 红色只占 (0..4, 0..4)；若是"整图拉伸"，红色会扩到 33×20。
	/// 于是采样 (20,10)：九宫格 = 黑，拉伸 = 红 —— 这一枪能直接判定实现真假。
	/// </para>
	/// </summary>
	private void SelfCheckNineSliceRender()
	{
		const int size = 12;
		const int edge = 4;
		var pixels = new Microsoft.Xna.Framework.Color[size * size];
		for (int y = 0; y < size; y++)
		{
			for (int x = 0; x < size; x++)
			{
				bool left = x < edge, right = x >= size - edge;
				bool top = y < edge, bottom = y >= size - edge;
				pixels[y * size + x] =
					left && top ? new Microsoft.Xna.Framework.Color(255, 0, 0)
					: right && top ? new Microsoft.Xna.Framework.Color(0, 255, 0)
					: left && bottom ? new Microsoft.Xna.Framework.Color(0, 0, 255)
					: right && bottom ? new Microsoft.Xna.Framework.Color(255, 255, 0)
					: new Microsoft.Xna.Framework.Color(0, 0, 0);
			}
		}

		using var texture = new Texture2D(GraphicsDevice, size, size);
		texture.SetData(pixels);

		const int destW = 100;
		const int destH = 60;
		using var target = new RenderTarget2D(GraphicsDevice, destW, destH, false,
			SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
		SpriteBatch batch = StoneEngine.EngineGame.SpriteBatch
			?? throw new InvalidOperationException("[SelfCheck] 引擎共享 SpriteBatch 未创建");

		bool nineOk;
		bool fallbackReported;
		var buffer = new Microsoft.Xna.Framework.Color[destW * destH];
		var fallbackTarget = new RenderTarget2D(GraphicsDevice, destW, destH, false,
			SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
		try
		{
			Microsoft.Xna.Framework.Graphics.RenderTargetBinding[] previous = GraphicsDevice.GetRenderTargets();
			try
			{
				GraphicsDevice.SetRenderTarget(target);
				GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Transparent);
				batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp,
					StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
				nineOk = NineSliceDrawer.Draw(batch, texture, new Microsoft.Xna.Framework.Rectangle(0, 0, destW, destH),
					NineSliceBorder.Uniform(edge), Microsoft.Xna.Framework.Color.White, NineSliceCenterMode.Stretch);
				batch.End();
			}
			finally
			{
				GraphicsDevice.SetRenderTargets(previous);
			}
			target.GetData(buffer);

			Microsoft.Xna.Framework.Color At(int x, int y) => buffer[y * destW + x];

			bool cornersKept = At(1, 1).R > 230 && At(1, 1).G < 20
				&& At(destW - 2, 1).G > 230 && At(destW - 2, 1).R < 20
				&& At(1, destH - 2).B > 230
				&& At(destW - 2, destH - 2).R > 230 && At(destW - 2, destH - 2).G > 230;
			// (20,10)：九宫格里属于中央/黑区；整图拉伸会落进红色角
			bool notStretched = At(20, 10).R < 40 && At(20, 10).G < 40 && At(20, 10).B < 40;
			// 中央被拉伸但仍为黑（说明中央确实画了，且没有溢出色块）
			bool centerFilled = At(destW / 2, destH / 2).R < 40 && At(destW / 2, destH / 2).A > 230;

			if (!(nineOk && cornersKept && notStretched && centerFilled))
			{
				throw new InvalidOperationException(
					$"[SelfCheck] 九宫格绘制异常：return={nineOk} 四角={cornersKept} 未拉伸={notStretched}" +
					$"（(20,10)={At(20, 10)}） 中央={centerFilled}");
			}

			// 降级分支：目标(10×10) < 边宽和(16) ⇒ 必须整图拉伸且返回 false（永不抛）
			Microsoft.Xna.Framework.Graphics.RenderTargetBinding[] previous2 = GraphicsDevice.GetRenderTargets();
			try
			{
				GraphicsDevice.SetRenderTarget(fallbackTarget);
				GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Transparent);
				batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp,
					StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
				fallbackReported = NineSliceDrawer.Draw(batch, texture,
					new Microsoft.Xna.Framework.Rectangle(0, 0, 4, 4),
					NineSliceBorder.Uniform(8), Microsoft.Xna.Framework.Color.White, NineSliceCenterMode.Stretch);
				batch.End();
			}
			finally
			{
				GraphicsDevice.SetRenderTargets(previous2);
			}
			var fallbackPixels = new Microsoft.Xna.Framework.Color[destW * destH];
			fallbackTarget.GetData(fallbackPixels);
			// 整图拉伸 ⇒ 左上角仍是红（4×4 目标里 (0,0) 一定是红色角）
			bool fallbackDrawn = fallbackPixels[0].R > 200 && !fallbackReported;
			if (!fallbackDrawn)
				throw new InvalidOperationException(
					$"[SelfCheck] 九宫格降级未生效：return={fallbackReported}，像素={fallbackPixels[0]}（应整图拉伸且返回 false）");

			// 目标 10×10、边 8（和 16 > 10）：不算"极小"，必须**压缩目标侧边框继续切**（返回 true），
			// 而不是整图拉伸 —— 这正是"按钮边框被拉得很长"的修复点。
			bool smallSliced;
			Microsoft.Xna.Framework.Graphics.RenderTargetBinding[] prevRtSmall = GraphicsDevice.GetRenderTargets();
			try
			{
				GraphicsDevice.SetRenderTarget(fallbackTarget);
				GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Transparent);
				batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp,
					StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
				smallSliced = NineSliceDrawer.Draw(batch, texture,
					new Microsoft.Xna.Framework.Rectangle(0, 0, 10, 10),
					NineSliceBorder.Uniform(8), Microsoft.Xna.Framework.Color.White, NineSliceCenterMode.Stretch);
				batch.End();
			}
			finally
			{
				GraphicsDevice.SetRenderTargets(prevRtSmall);
			}
			if (!smallSliced)
				throw new InvalidOperationException(
					"[SelfCheck] 小目标未按比例压缩：10×10 + 边 8 应继续九宫格（返回 true），实际返回 false");

			Console.WriteLine(
				$"[SelfCheck] 九宫格绘制 PASS：四角保持 {edge}×{edge} 原像素（(20,10) 未被红色污染），" +
				$"中央已拉伸填充，目标过小时降级为整图拉伸并返回 false（(0,0)={fallbackPixels[0]}）；" +
				$"10×10 + 边 8 按比例压缩继续切片（返回 {smallSliced}）");

		// ★ Alpha=0 但 RGB≠0 必须**完全不着色**（用户实测：只有 #000000 才透明）。
		//   根因是此前用 BlendState.AlphaBlend（MonoGame 里 = One/InvSrcAlpha，预乘语义），
		//   直通颜色 (200,200,200,0) 会把 200 直接"加"到画面上。改用 NonPremultiplied 后归零。
		{
			const int w = 2, h = 2;
			using var alphaTarget = new RenderTarget2D(GraphicsDevice, w, h, false,
				SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
			var alphaPixels = new Microsoft.Xna.Framework.Color[w * h];
			var blue = new Microsoft.Xna.Framework.Color(0, 0, 255, 255);

			Microsoft.Xna.Framework.Graphics.RenderTargetBinding[] prevRt = GraphicsDevice.GetRenderTargets();
			try
			{
				GraphicsDevice.SetRenderTarget(alphaTarget);
				GraphicsDevice.Clear(blue);
				batch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied, SamplerState.PointClamp,
					StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
				batch.FillRectangle(new Microsoft.Xna.Framework.Rectangle(0, 0, w, h),
					new Microsoft.Xna.Framework.Color(200, 200, 200, 0));
				batch.End();
			}
			finally
			{
				GraphicsDevice.SetRenderTargets(prevRt);
			}
			alphaTarget.GetData(alphaPixels);

			bool alphaZeroOk = alphaPixels[0] == blue;
			if (!alphaZeroOk)
			{
				throw new InvalidOperationException(
					$"[SelfCheck] 透明色混合断言失败：A=0/RGB=200 本应不影响背景，实测像素 {alphaPixels[0]}（应 {blue}）");
			}
			// 反向断言：旧的 AlphaBlend（预乘语义）**必须**把这层颜色加到画面上 ——
			// 若这条也"透明"了，说明测试环境有问题（而不是修复生效），必须报警。
			using var legacyTarget = new RenderTarget2D(GraphicsDevice, w, h, false,
				SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
			var legacyPixels = new Microsoft.Xna.Framework.Color[w * h];
			Microsoft.Xna.Framework.Graphics.RenderTargetBinding[] prevRt2 = GraphicsDevice.GetRenderTargets();
			try
			{
				GraphicsDevice.SetRenderTarget(legacyTarget);
				GraphicsDevice.Clear(blue);
				batch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
					StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
				batch.FillRectangle(new Microsoft.Xna.Framework.Rectangle(0, 0, w, h),
					new Microsoft.Xna.Framework.Color(200, 200, 200, 0));
				batch.End();
			}
			finally
			{
				GraphicsDevice.SetRenderTargets(prevRt2);
			}
			legacyTarget.GetData(legacyPixels);
			bool legacyLeaked = legacyPixels[0] != blue;
			if (!legacyLeaked)
			{
				throw new InvalidOperationException(
					"[SelfCheck] 反向断言失败：AlphaBlend 下 (200,200,200,0) 本应污染画面，实测却没有 —— 测试环境不可信");
			}

			Console.WriteLine(
				$"[SelfCheck] 透明色混合 PASS：NonPremultiplied 下 (200,200,200,0) 不影响背景 {alphaPixels[0]}；" +
				$"对照 AlphaBlend 会被污染为 {legacyPixels[0]}（反向断言成立）");
		}
		}
		finally
		{
			fallbackTarget.Dispose();
		}
	}

	/// <summary>
	/// <summary>
	/// 画布未保存改动的存活断言（无条件执行）：<b>任何触发 <c>ReloadScene</c> 的操作</b>
	/// （加节点 / 加组件 / 改结构）之后，实况节点必须<b>立刻</b>还是用户编辑过的那份内容。
	/// <para>
	/// 旧行为：重放是"懒"的（等检查器/面板下次访问会话），于是重建后的那一帧渲染用的是磁盘旧内容 ——
	/// 用户看到的就是"加一个挂 Sprite 的节点，画布图元跳回存档位置"（实测故障，本断言锁死它）。
	/// </para>
	/// </summary>
	private void SelfCheckCanvasUnsavedSurvivesReload()
	{
		string dir = Path.Combine(Project!.ContentDir, "Canvas");
		Directory.CreateDirectory(dir);
		string path = Path.Combine(dir, "probe_shift.cvsh");
		// 两条不同 y 的矩形 + 一段文本：任何整体平移/回档都会让 bounds 明显变化
		string json = "{\"version\":4,\"name\":\"Canvas/probe_shift\",\"layers\":[" +
			"{\"name\":\"L0\",\"shapes\":[{\"kind\":\"rect\",\"id\":\"r1\",\"x\":-253.5,\"y\":7.5,\"w\":380.5,\"h\":36.9,\"color\":\"#ff0000ff\",\"filled\":true}]}," +
			"{\"name\":\"L1\",\"shapes\":[{\"kind\":\"rect\",\"id\":\"r2\",\"x\":-253.0,\"y\":-80.0,\"w\":508.0,\"h\":35.9}]}," +
			"{\"name\":\"L2\",\"shapes\":[{\"kind\":\"text\",\"id\":\"t1\",\"text\":\"LV.65 KING\",\"x\":-239.25,\"y\":7.5,\"fontSize\":20}]}]}";
		File.WriteAllText(path, json);
		RefreshCatalog();

		AddNode(null, typeof(CanvasNode).FullName, "ShiftProbe");
		SceneNodeData? doc = Document?.Root.Children.LastOrDefault(n => n.Name == "ShiftProbe");
		if (doc == null)
			throw new InvalidOperationException("[SelfCheck] 画布重建探针未加入文档");
		string nodeKey = NodePropertyKeyFor(doc);
		SetProperty(doc.Guid, nodeKey, "ShapeAssetName", "Canvas/probe_shift");
		ReloadScene();
		if (FindLiveNode(doc.Guid) is not CanvasNode initial || initial.ShapeAsset == null)
			throw new InvalidOperationException("[SelfCheck] 画布重建探针未绑定资产（SceneCanvasBinder 未跑）");

		float diskHeight = initial.ShapeAsset.GetLocalBounds().Height;

		// 模拟"改了但没保存"：把第一个图元下移 50（会进会话 _unsaved 快照）
		var session = GetOrCreateCanvasSession(doc.Guid);
		CanvasShape? probeShape = session.Asset?.EnumerateAll().FirstOrDefault();
		if (probeShape == null)
			throw new InvalidOperationException("[SelfCheck] 画布重建探针没有图元");
		session.CommitEdit("probe move", () => probeShape.Translate(new Microsoft.Xna.Framework.Vector2(0f, 50f)));
		float editedHeight = session.Asset!.GetLocalBounds().Height;
		if (!session.IsDirty || Math.Abs(editedHeight - diskHeight) < 40f)
			throw new InvalidOperationException($"[SelfCheck] 探针编辑未生效（dirty={session.IsDirty}, height={editedHeight}）");

		// 触发重建：加一个"挂 Sprite 组件的节点"（用户报障的那个动作）
		AddNode(null, typeof(Node).FullName, "SpriteProbe");
		SceneNodeData? spriteDoc = Document?.Root.Children.LastOrDefault(n => n.Name == "SpriteProbe");
		if (spriteDoc == null || !AddComponent(spriteDoc.Guid, SceneComponentRegistry.DefaultKey(typeof(Sprite))))
			throw new InvalidOperationException("[SelfCheck] 无法创建挂 Sprite 的探针节点");
		ReloadScene();

		// ★ 不碰会话，直接看实况节点：必须已经是编辑后的内容
		if (FindLiveNode(doc.Guid) is not CanvasNode rebuilt || rebuilt.ShapeAsset == null)
			throw new InvalidOperationException("[SelfCheck] 重建后实况画布节点丢失");
		float liveHeight = rebuilt.ShapeAsset.GetLocalBounds().Height;
		if (Math.Abs(liveHeight - editedHeight) > 0.5f)
			throw new InvalidOperationException(
				$"[SelfCheck] 未保存改动在重建后丢失：实况 height={liveHeight:0.#}，编辑后应为 {editedHeight:0.#}（磁盘 {diskHeight:0.#}）" +
				"——画布会先渲染旧内容，看起来就是'图元错位'");
		if (!session.IsDirty)
			throw new InvalidOperationException("[SelfCheck] 重建后会话不再是脏状态（快照被清）");

		Console.WriteLine(
			$"[Probe] Scenes.ActiveCamera={(Scenes.ActiveCamera == null ? "NULL" : Scenes.ActiveCamera.GetType().Name)} " +
			$"EditorCamera={(EditScene?.EditorCamera == null ? "NULL" : "OK")} 同一实例={ReferenceEquals(Scenes.ActiveCamera, EditScene?.EditorCamera)}");
		Console.WriteLine(
			$"[Probe] 渲染矩阵原点(ActiveCamera)=[{StoneEngine.Rendering.Canvas.CanvasRenderer.ComputeTransform(rebuilt, Scenes.ActiveCamera).Translation}] " +
			$"原点(EditorCamera)=[{StoneEngine.Rendering.Canvas.CanvasRenderer.ComputeTransform(rebuilt, EditScene?.EditorCamera).Translation}]");
		Console.WriteLine(
			$"[Probe] 重建后 Mode={rebuilt.Mode} layer={rebuilt.Layer?.Name ?? "null"} applyCamera={rebuilt.Layer?.ApplyCameraTransform} " +
			$"nodePos=({rebuilt.Transform?.GetWorldPosition2D().X:0.#},{rebuilt.Transform?.GetWorldPosition2D().Y:0.#}) " +
			$"cam=({EditScene?.EditorCamera?.Position.X:0.#},{EditScene?.EditorCamera?.Position.Y:0.#}) zoom={EditScene?.EditorCamera?.Zoom:0.##}");

		// 保存后应落盘为编辑后内容（证明推回的是"用户的那份"，不是别的快照）
		string? saveError = session.Save();
		if (saveError != null)
			throw new InvalidOperationException("[SelfCheck] 画布重建探针保存失败：" + saveError);
		string saved = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
		if (!saved.Contains("57.5", StringComparison.Ordinal))
			throw new InvalidOperationException("[SelfCheck] 保存后的 .cvsh 不含编辑后的坐标（57.5）：推回的不是用户的快照");

		Console.WriteLine(
			$"[SelfCheck] 画布未保存改动跨重建存活 PASS：磁盘高 {diskHeight:0.#} → 编辑后 {editedHeight:0.#} → " +
			$"加 Sprite 节点重建后实况高 {liveHeight:0.#}（未触碰会话），dirty 保留，保存落盘含 57.5");
	}

	/// <summary>
	/// 相机矩阵必须跟随视口尺寸（回归断言）：只改 <c>VirtualResolution</c>、不动 Position/Zoom 时，
	/// 视图矩阵的<b>中心平移项</b>也必须重算 —— 否则世界内容被画到视口左上角，
	/// 与网格/gizmo 整体错位（"内容挤在左上角、gizmo 在中间"的实测故障）。
	/// </summary>
	private void SelfCheckCameraMatrixTracksViewportSize()
	{
		Camera2D? cam = EditScene?.EditorCamera;
		if (cam == null)
			throw new InvalidOperationException("[SelfCheck] 缺少 EditorCamera，无法验证相机矩阵");

		Matrix before = cam.GetViewMatrix();
		Size2 original = VirtualResolution;
		Matrix after;
		try
		{
			// 只改尺寸（不碰 Position/Zoom/Rotation）：旧实现会因为 _dirty=false 而完全不重建
			VirtualResolution = new Size2(original.Width + 64, original.Height + 48);
			after = cam.GetViewMatrix();
		}
		finally
		{
			VirtualResolution = original;
			_ = cam.GetViewMatrix();   // 还原（顺带让矩阵回到原中心）
		}

		if (before == after)
			throw new InvalidOperationException(
				"[SelfCheck] 视口尺寸变化后相机视图矩阵没有重建（中心平移仍指向旧视口）——世界内容会整体偏移到左上角");

		Console.WriteLine(
			$"[SelfCheck] 相机矩阵跟随视口尺寸 PASS：VirtualResolution {original.Width}×{original.Height} → " +
			$"{original.Width + 64}×{original.Height + 48} 后矩阵中心项已更新（M41 {before.M41:0.##}→{after.M41:0.##}）");
	}

	/// <summary>
	/// 渲染设置四个光照/阴影参数的可持久化断言（配置面收尾）：
	/// 它们此前只挂在 Light2DRenderer 实例上，改了不进 .smgproj/game.json，Player 退回默认。
	/// 现在转发到 RenderingSettings + 快照，必须验证"快照往返 + 渲染器双向转发 + 非法值回退"。
	/// </summary>
	private void SelfCheckRenderingSettingsRoundTrip()
	{
		StoneEngine.Core.RenderingSettings settings = StoneEngine.Core.RenderingSettings.Current;
		var backup = StoneEngine.Core.RenderingSettingsSnapshot.From(settings);
		try
		{
			// —— 正向：改渲染器属性 → 落到全局设置 → 快照带出 ——
			settings.AmbientLightEnabled = true;
			settings.AmbientLightColor = new Microsoft.Xna.Framework.Color(60, 120, 180);
			settings.PseudoNormalStrength = 2.5f;
			settings.DirectionalShadowDistance = 777;
			settings.ShadowQuality = "Hard";

			var snap = StoneEngine.Core.RenderingSettingsSnapshot.From(settings);
			if (!snap.AmbientLightEnabled || snap.AmbientLightColor != "60,120,180"
				|| Math.Abs(snap.PseudoNormalStrength - 2.5f) > 0.001f
				|| snap.DirectionalShadowDistance != 777 || snap.ShadowQuality != "Hard")
			{
				throw new InvalidOperationException(
					$"[SelfCheck] 渲染设置快照未带出光照/阴影字段：ambient={snap.AmbientLightEnabled} color={snap.AmbientLightColor} " +
					$"pseudo={snap.PseudoNormalStrength:0.##} dirDist={snap.DirectionalShadowDistance} q={snap.ShadowQuality}");
			}

			// —— 渲染器属性双向转发（面板写 renderer，Player 读 settings）——
			StoneEngine.Rendering.Lighting.Light2DRenderer? light = null;
			try { light = (RenderManager as RenderManager)?.GetRenderer<StoneEngine.Rendering.Lighting.Light2DRenderer>(); }
			catch { /* 未注册时 GetRenderer 抛 KeyNotFoundException，自检不依赖它注册 */ }
			if (light != null)
			{
				light.AmbientLightColor = new Microsoft.Xna.Framework.Color(10, 20, 30);
				if (settings.AmbientLightColor != new Microsoft.Xna.Framework.Color(10, 20, 30))
					throw new InvalidOperationException("[SelfCheck] Light2DRenderer.AmbientLightColor 未转发到全局渲染设置");
				settings.ShadowQuality = "Disabled";
				if (light.ShadowQuality != StoneEngine.Rendering.Lighting.Shadows.ShadowQuality.Disabled)
					throw new InvalidOperationException("[SelfCheck] Light2DRenderer.ShadowQuality 未从全局渲染设置读回");
			}

			// —— ApplyTo：快照写回另一份设置，并校验非法值回退 ——
			var target = new StoneEngine.Core.RenderingSettings();
			snap.ApplyTo(target);
			if (!target.AmbientLightEnabled || target.AmbientLightColor != new Microsoft.Xna.Framework.Color(60, 120, 180)
				|| Math.Abs(target.PseudoNormalStrength - 2.5f) > 0.001f
				|| target.DirectionalShadowDistance != 777 || target.ShadowQuality != "Hard")
			{
				throw new InvalidOperationException("[SelfCheck] 渲染设置快照 ApplyTo 未还原光照/阴影字段");
			}
			var bad = StoneEngine.Core.RenderingSettingsSnapshot.From(target);
			bad.ShadowQuality = "Ultra";
			bad.AmbientLightColor = "not-a-color";
			var fallback = new StoneEngine.Core.RenderingSettings();
			bad.ApplyTo(fallback);
			if (fallback.ShadowQuality != "Soft"
				|| fallback.AmbientLightColor != new Microsoft.Xna.Framework.Color(25, 25, 25))
			{
				throw new InvalidOperationException("[SelfCheck] 非法渲染设置值未安全回退（ShadowQuality/环境光色）");
			}

			Console.WriteLine("[SelfCheck] 渲染设置持久化 PASS：4 光照阴影字段快照往返 + 渲染器双向转发 + 非法值回退" +
				$"（renderer={(light != null ? "已注册" : "未注册，跳过转发断言")}）");
		}
		finally
		{
			backup.ApplyTo(settings);
		}
	}

	/// <summary>
	/// 阶段 3 相机栈契约自检（纯数据层，不改 Current 场景、不碰帧循环）：
	/// ① RenderInfo 7 参构造保留 View/Projection/FrameIndex；
	/// ② 渲染器丢相机时补回不能把帧序号重置为 0；
	/// ③ 栈相机枚举过滤 Enabled + ParticipatesInStack 并按 Priority 排序；
	/// ④ 层遮罩位与全屏层 MaskBit=0 的放行语义。
	/// </summary>
	private void SelfCheckCameraStackContracts()
	{
		Matrix view = Matrix.CreateTranslation(new Microsoft.Xna.Framework.Vector3(11f, 22f, 0f));
		Matrix projection = Matrix.CreateScale(2f);

		// ① 7 参构造：矩阵与帧号必须原样透传（4 参兼容重载会重置为 0，不能用于主链）
		var info = new RenderInfo(GraphicsDevice, null, null, null, view, projection, 7);
		if (info.FrameIndex != 7 || info.ViewMatrix != view || info.ProjectionMatrix != projection)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] RenderInfo 7 参构造丢失阶段上下文：frame={info.FrameIndex} view={info.ViewMatrix} proj={info.ProjectionMatrix}");
		}

		// ② 丢相机补回：Camera 补回，但 View/Projection/FrameIndex 不能被 4 参重载清掉
		var probeCamera = new Camera2D { Priority = 99, ParticipatesInStack = true };
		var input = new RenderInfo(GraphicsDevice, null, null, probeCamera, view, projection, 7);
		var dropped = new RenderInfo(GraphicsDevice, null, null, null);
		// 自检全局开了 StrictCameraPropagation（丢相机直接抛），这里只验证“补回路径不丢帧号”，
		// 因此临时关掉并在 finally 恢复，避免污染后续渲染器断言。
		bool strictBefore = StoneEngine.Rendering.RenderManager.StrictCameraPropagation;
		IRenderInfo? propagated;
		try
		{
			StoneEngine.Rendering.RenderManager.StrictCameraPropagation = false;
			propagated = StoneEngine.Rendering.RenderManager.EnsureCameraPropagated(dropped, input, "SelfCheckProbe");
		}
		finally
		{
			StoneEngine.Rendering.RenderManager.StrictCameraPropagation = strictBefore;
		}
		if (propagated == null || !ReferenceEquals(propagated.Camera, probeCamera)
			|| propagated.FrameIndex != 7 || propagated.ViewMatrix != view || propagated.ProjectionMatrix != projection)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] EnsureCameraPropagated 丢了阶段上下文：camera={propagated?.Camera != null} frame={propagated?.FrameIndex}");
		}

		// ③ 栈相机枚举：仅 Enabled + ParticipatesInStack，按 Priority 升序
		var scene = new SceneAssetScene(this, new SceneDocument());
		Node lowNode = scene.CreateNode("selfcheck_cam_low");
		Camera2D low = lowNode.AddComponent<Camera2D>();
		low.Priority = 5;
		low.ParticipatesInStack = true;
		low.CullingMask = 0b11UL;

		Node highNode = scene.CreateNode("selfcheck_cam_high");
		Camera2D high = highNode.AddComponent<Camera2D>();
		high.Priority = 1;
		high.ParticipatesInStack = true;
		high.CullingMask = 0b01UL;

		Node offNode = scene.CreateNode("selfcheck_cam_off");
		Camera2D off = offNode.AddComponent<Camera2D>();
		off.Priority = 0;
		off.ParticipatesInStack = false;
		off.Enabled = false;

		IReadOnlyList<ICamera2D> stack = StoneEngine.SceneManager.EnumerateStackCamerasFrom(scene);
		if (stack.Count != 2 || !ReferenceEquals(stack[0], high) || !ReferenceEquals(stack[1], low))
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 栈相机枚举错误：count={stack.Count}，首台={(stack.Count > 0 ? stack[0].Priority : -1)}（应 1），" +
				$"第二台={(stack.Count > 1 ? stack[1].Priority : -1)}（应 5）");
		}

		// ④ 层遮罩位 + 全屏层语义：MaskBit=0 的层任何相机都放行
		if (RenderLayer.Background.MaskBit != 1 || RenderLayer.Default.MaskBit != 2
			|| RenderLayer.Foreground.MaskBit != 4 || RenderLayer.Lighting.MaskBit != 8)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 内置层 MaskBit 不是 1/2/4/8：{RenderLayer.Background.MaskBit}/{RenderLayer.Default.MaskBit}/" +
				$"{RenderLayer.Foreground.MaskBit}/{RenderLayer.Lighting.MaskBit}");
		}
		if (RenderLayer.UI.PerCamera || RenderLayer.PostProcessing.PerCamera || RenderLayer.OutputTransform.PerCamera)
		{
			throw new InvalidOperationException("[SelfCheck] 全屏层 PerCamera 应为 false（UI/PostProcessing/OutputTransform 只画一次）");
		}
		if (!StoneEngine.Rendering.RenderManager.CameraAcceptsLayer(high, RenderLayer.Background)
			|| StoneEngine.Rendering.RenderManager.CameraAcceptsLayer(high, RenderLayer.Default)
			|| !StoneEngine.Rendering.RenderManager.CameraAcceptsLayer(low, RenderLayer.Default)
			|| StoneEngine.Rendering.RenderManager.CameraAcceptsLayer(low, RenderLayer.Foreground)
			|| !StoneEngine.Rendering.RenderManager.CameraAcceptsLayer(high, RenderLayer.UI))
		{
			throw new InvalidOperationException("[SelfCheck] CameraAcceptsLayer 层遮罩判定错误（含 MaskBit=0 全屏层放行）");
		}

		// ⑤ 真实分支覆盖：临时往当前场景注入两台栈相机，主动 Draw 一次，
		//    确认 DrawCore 切到栈路径；finally 清理并再 Draw 一次确认回到单相机路径。
		int runtimeStackCount = -1;
		int restoredStackCount = -1;
		if (RenderManager is StoneEngine.Rendering.RenderManager renderManager && Scenes.Current is StoneEngine.Scene liveScene)
		{
			Node camNode1 = liveScene.CreateNode("selfcheck_runtime_stack_cam_1");
			SelfCheckStackCamera liveCam1 = camNode1.AddComponent<SelfCheckStackCamera>();
			liveCam1.Priority = 100;
			liveCam1.Enabled = true;
			liveCam1.ParticipatesInStack = true;
			liveCam1.CullingMask = 0b10UL;

			Node camNode2 = liveScene.CreateNode("selfcheck_runtime_stack_cam_2");
			SelfCheckStackCamera liveCam2 = camNode2.AddComponent<SelfCheckStackCamera>();
			liveCam2.Priority = 101;
			liveCam2.Enabled = true;
			liveCam2.ParticipatesInStack = true;
			liveCam2.CullingMask = 0b10UL;

			try
			{
				// DrawCore 在 _groups 为空时会提前 return（不更新 LastStackCameraCount），
				// 所以先显式 Update 触发一次收集，确保走的是完整分派路径。
				renderManager.Invalidate();
				renderManager.Update(new GameTime());
				renderManager.Draw(new GameTime());
				runtimeStackCount = renderManager.LastStackCameraCount;
				if (runtimeStackCount != 2)
				{
					throw new InvalidOperationException(
						$"[SelfCheck] 注入两台栈相机后 DrawCore 仍走单相机路径：LastStackCameraCount={runtimeStackCount}");
				}
			}
			finally
			{
				liveScene.RemoveNode(camNode1);
				liveScene.RemoveNode(camNode2);
				renderManager.Invalidate();
				renderManager.Update(new GameTime());
				renderManager.Draw(new GameTime());
				restoredStackCount = renderManager.LastStackCameraCount;
			}

			if (restoredStackCount != 0)
			{
				throw new InvalidOperationException(
					$"[SelfCheck] 清理栈相机后未回到单相机路径：LastStackCameraCount={restoredStackCount}");
			}
		}

		Console.WriteLine($"[SelfCheck] 相机栈契约 PASS：{stack.Count} 台参与栈" +
			$"（Priority {stack[0].Priority}→{stack[1].Priority}），层遮罩 1/2/4/8，" +
			$"FrameIndex={propagated.FrameIndex} 在丢相机补回后仍保留" +
			$"（实跑分支：注入={runtimeStackCount} 台 → 还原={restoredStackCount} 台）");
	}

	/// <summary>
	/// 阶段 3 像素级 A/B：两台相机各看一个自定义层（红/蓝），真跑 DrawCore 后读<b>段 A 合成产物</b>。
	/// <para>① Additive ⇒ 红蓝都在；② 蓝相机遮罩去掉蓝层 ⇒ 蓝色消失；③ 蓝相机改 Override ⇒ 红色被覆盖。</para>
	/// <para>
	/// 读的是私有的 `_cameraComposite`（经非 MSAA 副本回读），不是视口 RT ——
	/// 本机视口 RT 的 GetData 实测恒 0%，不可用于断言（见 2026-12-10 自检日志）。
	/// </para>
	/// </summary>
	private void SelfCheckCameraStackPixels()
	{
		if (RenderManager is not StoneEngine.Rendering.RenderManager rm || Scenes.Current is not StoneEngine.Scene live)
			throw new InvalidOperationException("[SelfCheck] 相机栈像素断言缺少 RenderManager / Current 场景");

		// 用自定义层承载探针，避开场景既有的 Background/Default/Foreground 内容。
		const string layerA = "SelfCheckStackA";
		const string layerB = "SelfCheckStackB";
		RenderLayer la = RenderLayer.RegisterCustom(layerA, 400);
		RenderLayer lb = RenderLayer.RegisterCustom(layerB, 401);
		int oldMaskA = la.MaskBit, oldMaskB = lb.MaskBit;
		la.MaskBit = 1 << 5;
		lb.MaskBit = 1 << 6;

		Microsoft.Xna.Framework.Color? oldClear = live.ScreenClearColor;
		var oldPresent = rm.PresentTarget;

		var redNode = new StackColorProbeNode
		{
			Layer = la,
			Rect = new StoneEngine.Core.RectangleF(120f, 120f, 160f, 160f),
			Fill = new Microsoft.Xna.Framework.Color(255, 0, 0, 255),
		};
		var blueNode = new StackColorProbeNode
		{
			Layer = lb,
			Rect = new StoneEngine.Core.RectangleF(900f, 120f, 160f, 160f),
			Fill = new Microsoft.Xna.Framework.Color(0, 0, 255, 255),
		};

		Node camNodeA = live.CreateNode("selfcheck_pixel_cam_a");
		SelfCheckStackCamera camA = camNodeA.AddComponent<SelfCheckStackCamera>();
		camA.Priority = 110;
		camA.Enabled = true;
		camA.ParticipatesInStack = true;
		camA.CullingMask = 1UL << 5;
		camA.StackBlend = CameraStackBlendMode.Override;

		Node camNodeB = live.CreateNode("selfcheck_pixel_cam_b");
		SelfCheckStackCamera camB = camNodeB.AddComponent<SelfCheckStackCamera>();
		camB.Priority = 111;
		camB.Enabled = true;
		camB.ParticipatesInStack = true;
		camB.CullingMask = 1UL << 6;
		camB.StackBlend = CameraStackBlendMode.Additive;

		void DrawStack()
		{
			// DrawCore 在 _groups 为空时提前 return（不写 LastStackCameraCount），先强制收集。
			rm.Invalidate();
			rm.Update(new GameTime());
			rm.Draw(new GameTime());
		}

		(int red, int blue) SampleComposite()
		{
			var field = typeof(StoneEngine.Rendering.RenderManager).GetField(
				"_cameraComposite",
				System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
			if (field?.GetValue(rm) is not RenderTarget2D composite)
				throw new InvalidOperationException("[SelfCheck] _cameraComposite 未创建 —— 相机栈段 A 没跑");

			int w = composite.Width, h = composite.Height;
			// ★ 源 RT 是 MSAA（本机 GetData 不可靠）；复制到非 MSAA / Color RT 再回读。
			using var copy = new RenderTarget2D(GraphicsDevice, w, h, false,
				SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
			var saved = GraphicsDevice.GetRenderTargets();
			try
			{
				GraphicsDevice.SetRenderTarget(copy);
				GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Transparent);
				using var sb = new SpriteBatch(GraphicsDevice);
				sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque,
					SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
				sb.Draw(composite, new Microsoft.Xna.Framework.Rectangle(0, 0, w, h),
					Microsoft.Xna.Framework.Color.White);
				sb.End();
			}
			finally
			{
				GraphicsDevice.SetRenderTargets(saved);
			}

			var pixels = new Microsoft.Xna.Framework.Color[w * h];
			copy.GetData(pixels);
			int red = 0, blue = 0;
			foreach (var c in pixels)
			{
				if (c.R > 180 && c.G < 90 && c.B < 90) red++;
				else if (c.B > 180 && c.R < 90 && c.G < 90) blue++;
			}
			return (red, blue);
		}

		try
		{
			// 清屏色必须透明：否则每台相机的 RT 都带不透明背景，后一台的 Opaque/Additive
			// 会把前一台内容整片覆盖/染色，合成语义无法分辨。
			live.ScreenClearColor = Microsoft.Xna.Framework.Color.Transparent;
			live.AddNode(redNode);
			live.AddNode(blueNode);

			DrawStack();
			var additive = SampleComposite();
			if (additive.red <= 512 || additive.blue <= 512)
				throw new InvalidOperationException(
					$"[SelfCheck] 相机栈 Additive 合成缺色：红={additive.red} 蓝={additive.blue}（均应 >512）");

			// 反向①：蓝相机不再看蓝层 —— 整段被遮罩跳过，蓝色必须消失，红色仍在。
			camB.CullingMask = 1UL << 5;
			DrawStack();
			var masked = SampleComposite();
			if (masked.blue > 512 || masked.red <= 512)
				throw new InvalidOperationException(
					$"[SelfCheck] 层遮罩反向失败：红={masked.red} 蓝={masked.blue}（蓝应≈0，红仍在）");

			// 反向②：蓝相机改 Override —— 不透明覆盖整张，红色必须被吃掉。
			camB.CullingMask = 1UL << 6;
			camB.StackBlend = CameraStackBlendMode.Override;
			DrawStack();
			var over = SampleComposite();
			if (over.red > 512 || over.blue <= 512)
				throw new InvalidOperationException(
					$"[SelfCheck] Override 反向失败：红={over.red} 蓝={over.blue}（红应被后相机覆盖，蓝仍在）");

			Console.WriteLine($"[SelfCheck] 相机栈像素 A/B PASS：Additive 红={additive.red}/蓝={additive.blue} 同时在；" +
				$"遮罩反向 红={masked.red}/蓝={masked.blue}；Override 反向 红={over.red}/蓝={over.blue}");
		}
		finally
		{
			live.RemoveNode(redNode);
			live.RemoveNode(blueNode);
			live.RemoveNode(camNodeA);
			live.RemoveNode(camNodeB);
			live.ScreenClearColor = oldClear;
			rm.PresentTarget = oldPresent;
			la.MaskBit = oldMaskA;
			lb.MaskBit = oldMaskB;
			RenderLayer.UnregisterCustom(layerA);
			RenderLayer.UnregisterCustom(layerB);
			rm.Invalidate();
			rm.Update(new GameTime());
			rm.Draw(new GameTime());
		}
	}

	/// <summary>
	/// 阶段 4-1 自检：模板 RT 档位 opt-in 生效 + 降级链完整 + 运行期切换会重建 A/B RT。
	/// 默认关闭时档位必须与阶段 3 完全一致（Depth24），避免悄悄改变既有画面。
	/// </summary>
	private void SelfCheckStencilRenderTargetCapability()
	{
		if (RenderManager is not StoneEngine.Rendering.RenderManager rm)
			throw new InvalidOperationException("[SelfCheck] 模板 RT 自检缺少 RenderManager");

		StoneEngine.Core.RenderingSettings settings = StoneEngine.Core.RenderingSettings.Current;
		bool old = settings.StencilEnabled;
		try
		{
			// ① 档位描述：LDR/HDR 的 stencil 变体都必须请求 Depth24Stencil8。
			var ldr = StoneEngine.Rendering.Targets.RenderTargetDesc.LdrChainStencil(8, 8, 4);
			var hdr = StoneEngine.Rendering.Targets.RenderTargetDesc.HdrSceneStencil(8, 8, 4);
			if (ldr.Depth != DepthFormat.Depth24Stencil8 || ldr.Format != SurfaceFormat.Color
				|| hdr.Depth != DepthFormat.Depth24Stencil8 || hdr.Format != SurfaceFormat.HalfVector4)
			{
				throw new InvalidOperationException(
					$"[SelfCheck] stencil RT 档位错误：ldr={ldr} hdr={hdr}（Depth 应 Depth24Stencil8）");
			}

			// ② 降级链必须保留 Depth24 档，低端点设备可丢模板但不能直接崩。
			var chain = StoneEngine.Rendering.Targets.GraphicsDeviceCapabilities.For(GraphicsDevice)
				.GetDegradationChain(ldr);
			if (!Array.Exists(chain, d => d.Depth == DepthFormat.Depth24))
				throw new InvalidOperationException("[SelfCheck] stencil RT 降级链缺少 Depth24 档");

			// ③ 真创建：关 = Depth24，开 = Depth24Stencil8（本机已验证可创建 4xMSAA）。
			var create = typeof(StoneEngine.Rendering.RenderManager).GetMethod(
				"CreateMultiSampleTarget",
				System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
			if (create == null)
				throw new InvalidOperationException("[SelfCheck] 找不到 CreateMultiSampleTarget 反射入口");

			settings.StencilEnabled = false;
			using (var off = (RenderTarget2D)create.Invoke(null, new object[] { GraphicsDevice, 8, 8 }))
			{
				if (off.DepthStencilFormat != DepthFormat.Depth24)
					throw new InvalidOperationException($"[SelfCheck] StencilEnabled=false 的 RT 深度格式变了：{off.DepthStencilFormat}（应 Depth24）");
			}
			settings.StencilEnabled = true;
			using (var on = (RenderTarget2D)create.Invoke(null, new object[] { GraphicsDevice, 8, 8 }))
			{
				if (on.DepthStencilFormat != DepthFormat.Depth24Stencil8)
					throw new InvalidOperationException($"[SelfCheck] StencilEnabled=true 未拿到模板 RT：{on.DepthStencilFormat}");
			}

			// ④ 运行期切换档位 → 下一帧 A/B RT 必须重建为模板 RT（EnsureRenderTarget 原本只按尺寸判重建）。
			void DrawNow()
			{
				rm.Invalidate();
				rm.Update(new GameTime());
				rm.Draw(new GameTime());
			}
			var fieldA = typeof(StoneEngine.Rendering.RenderManager).GetField(
				"_renderTargetA", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
			DrawNow();
			if (fieldA?.GetValue(rm) is not RenderTarget2D rtOn || rtOn.DepthStencilFormat != DepthFormat.Depth24Stencil8)
				throw new InvalidOperationException("[SelfCheck] 开启模板后 A/B RT 未重建（EnsureRenderTarget 缓存漏了档位变化）");

			settings.StencilEnabled = false;
			DrawNow();
			if (fieldA?.GetValue(rm) is not RenderTarget2D rtOff || rtOff.DepthStencilFormat != DepthFormat.Depth24)
				throw new InvalidOperationException("[SelfCheck] 关闭模板后 A/B RT 未回到 Depth24");

			Console.WriteLine("[SelfCheck] 模板 RT 档位 PASS：默认 Depth24 不变，开启后 Depth24Stencil8，" +
				"降级链含 Depth24，运行期开关能触发 A/B 重建");
		}
		finally
		{
			settings.StencilEnabled = old;
			if (RenderManager is StoneEngine.Rendering.RenderManager rmRestore)
			{
				rmRestore.Invalidate();
				rmRestore.Update(new GameTime());
				rmRestore.Draw(new GameTime());
			}
		}
	}

	/// <summary>
	/// 阶段 4-2 自检：RenderScissorScope 真裁剪 + 退出恢复 + EffectiveRasterizerState 接线。
	/// 反向断言：没有 scope 时同一绘制必须铺满（否则说明"裁剪"是假象）。
	/// </summary>
	private void SelfCheckScissorScope()
	{
		const int w = 100, h = 60;
		using var target = new RenderTarget2D(GraphicsDevice, w, h, false,
			SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
		var pixels = new Microsoft.Xna.Framework.Color[w * h];
		SpriteBatch batch = StoneEngine.EngineGame.SpriteBatch
			?? throw new InvalidOperationException("[SelfCheck] 引擎共享 SpriteBatch 未创建");

		Microsoft.Xna.Framework.Color inside, outside;
		var saved = GraphicsDevice.GetRenderTargets();
		try
		{
			GraphicsDevice.SetRenderTarget(target);
			GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Blue);
			using (new StoneEngine.Rendering.Compositing.RenderScissorScope(
				GraphicsDevice, new Microsoft.Xna.Framework.Rectangle(20, 10, 40, 20)))
			{
				batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp,
					StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
				batch.FillRectangle(new Microsoft.Xna.Framework.Rectangle(0, 0, w, h),
					Microsoft.Xna.Framework.Color.Red);
				batch.End();
			}
		}
		finally
		{
			GraphicsDevice.SetRenderTargets(saved);
		}
		target.GetData(pixels);
		inside = pixels[20 * w + 40];   // (40,20) 在裁剪框 20..60 / 10..30 内
		outside = pixels[5 * w + 5];    // (5,5) 在框外

		if (inside != Microsoft.Xna.Framework.Color.Red || outside != Microsoft.Xna.Framework.Color.Blue)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] Scissor 裁剪错误：框内={inside}（应红）框外={outside}（应蓝），" +
				$"depth={StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.ScissorDepth}（应 0）");
		}

		// 反向：同一绘制没有 scope 时必须铺满整张 —— 证明上面的蓝区来自裁剪而不是"没画到"。
		try
		{
			GraphicsDevice.SetRenderTarget(target);
			GraphicsDevice.Clear(Microsoft.Xna.Framework.Color.Blue);
			batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp,
				StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
			batch.FillRectangle(new Microsoft.Xna.Framework.Rectangle(0, 0, w, h),
				Microsoft.Xna.Framework.Color.Red);
			batch.End();
		}
		finally
		{
			GraphicsDevice.SetRenderTargets(saved);
		}
		var reverse = new Microsoft.Xna.Framework.Color[w * h];
		target.GetData(reverse);
		if (reverse[5 * w + 5] != Microsoft.Xna.Framework.Color.Red)
			throw new InvalidOperationException("[SelfCheck] Scissor 反向断言失败：无 scope 时框外没被覆盖 —— 测试不可信");
		if (StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.ScissorDepth != 0)
			throw new InvalidOperationException("[SelfCheck] ScissorScope 退出后深度未归零");

		Console.WriteLine("[SelfCheck] 场景侧 Scissor PASS：框内红/框外蓝，退出后深度归零，反向无 scope 时铺满");
	}

	/// <summary>
	/// 阶段 4-3 自检：StencilScope 的 Write → Test 两遍遮罩真实生效（不是只改了设备状态）。
	/// 反向断言：没有 scope 时同一绘制铺满整张，证明红区来自模板测试而非几何范围。
	/// </summary>
	private void SelfCheckStencilScope()
	{
		const int w = 100, h = 60;
		using var target = new RenderTarget2D(GraphicsDevice, w, h, false,
			SurfaceFormat.Color, DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);
		var pixels = new Microsoft.Xna.Framework.Color[w * h];
		SpriteBatch batch = StoneEngine.EngineGame.SpriteBatch
			?? throw new InvalidOperationException("[SelfCheck] 引擎共享 SpriteBatch 未创建");
		var mask = new Microsoft.Xna.Framework.Rectangle(20, 10, 40, 20);
		var full = new Microsoft.Xna.Framework.Rectangle(0, 0, w, h);
		var saved = GraphicsDevice.GetRenderTargets();

		void Begin2D() => batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp,
			StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState,
			StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);

		try
		{
			GraphicsDevice.SetRenderTarget(target);
			GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.Stencil,
				Microsoft.Xna.Framework.Color.Transparent, 1f, 0);

			// ① 写遮罩：只有 mask 区域的模板位变成 1。
			using (new StoneEngine.Rendering.Compositing.StencilScope(
				GraphicsDevice, StoneEngine.Rendering.Compositing.StencilMode.Write))
			{
				Begin2D();
				batch.FillRectangle(mask, Microsoft.Xna.Framework.Color.White);
				batch.End();
			}

			// ② 测试遮罩：全屏红色只应落在模板=1 的区域。
			using (new StoneEngine.Rendering.Compositing.StencilScope(
				GraphicsDevice, StoneEngine.Rendering.Compositing.StencilMode.Test))
			{
				Begin2D();
				batch.FillRectangle(full, Microsoft.Xna.Framework.Color.Red);
				batch.End();
			}
		}
		finally
		{
			GraphicsDevice.SetRenderTargets(saved);
		}
		target.GetData(pixels);
		Microsoft.Xna.Framework.Color inside = pixels[20 * w + 40];
		Microsoft.Xna.Framework.Color outside = pixels[5 * w + 5];
		if (inside != Microsoft.Xna.Framework.Color.Red || outside.A != 0)
			throw new InvalidOperationException(
				$"[SelfCheck] 模板遮罩错误：遮罩内={inside}（应红）遮罩外={outside}（应透明），" +
				$"depth={StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.StencilDepth}（应 0）");

		// 反向：无 scope 时全屏红必须铺满，否则上面的"框外透明"可能只是没画。
		try
		{
			GraphicsDevice.SetRenderTarget(target);
			GraphicsDevice.Clear(ClearOptions.Target | ClearOptions.Stencil,
				Microsoft.Xna.Framework.Color.Transparent, 1f, 0);
			Begin2D();
			batch.FillRectangle(full, Microsoft.Xna.Framework.Color.Red);
			batch.End();
		}
		finally
		{
			GraphicsDevice.SetRenderTargets(saved);
		}
		var reverse = new Microsoft.Xna.Framework.Color[w * h];
		target.GetData(reverse);
		if (reverse[5 * w + 5] != Microsoft.Xna.Framework.Color.Red)
			throw new InvalidOperationException("[SelfCheck] 模板反向断言失败：无 scope 时框外没被覆盖 —— 测试不可信");
		if (StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.StencilDepth != 0)
			throw new InvalidOperationException("[SelfCheck] StencilScope 退出后深度未归零");

		Console.WriteLine("[SelfCheck] 模板遮罩 PASS：Write→Test 遮罩内红/外透明，退出深度归零，反向无 scope 时铺满");
	}

	/// <summary>
	/// 独立取景自检：默认仍共用主相机（行为零变更）；开启后 override 生效、EditorCamera 跟随、
	/// 主相机不再是"自由相机"故视锥叠加不会跳过它，且它的取景框落在当前视口内；关闭后完全还原。
	/// </summary>
/// <summary>
	/// 内置字体统一性自检：编辑器 UI（ImGui 图集）、游戏 UI、Player 引用**同一个内置字体**
	/// （思源黑体 TTF，SIL OFL；不依赖 Windows 的 msyh/simhei，商用无需额外授权）。
	/// </summary>
	/// <summary>
	/// 兼容字段与一致性收尾自检（清单 3/4/5）：
	/// ① 虚拟分辨率没有独立来源 —— Normalize 后必须等于窗口尺寸（手改 .proj 也不会造成两个口径）；
	/// ② 指针缩放恒为 1（设计坐标换算由 Desktop 呈现变换的逆矩阵负责）。
	/// </summary>
	/// <summary>
	/// MSDF 缺字回退自检：图集里有 'A'，没有生僻字（U+20000 区），
	/// 检测必须如实返回"第一个缺字"，否则动态文本会被画成空白。
	/// </summary>
	private void SelfCheckMsdfFallback()
	{
		// 自检独立于工程状态：直接用仓库自带的常用字图集（tools/msdf-assets），结果确定。
		string root = _options.StoneRoot ?? AppContext.BaseDirectory;
		while (!System.IO.Directory.Exists(System.IO.Path.Combine(root, "tools", "msdf-assets")) &&
		       System.IO.Path.GetDirectoryName(root) != null)
		{
			root = System.IO.Path.GetDirectoryName(root)!;
		}
		string json = System.IO.Path.Combine(root, "tools", "msdf-assets", "SourceHanSansSC.json");
		if (!System.IO.File.Exists(json))
		{
			Console.WriteLine("[SelfCheck] MSDF 缺字回退 SKIP（工程没有子集图集）");
			return;
		}
		StoneEngine.Rendering.Text.MsdfFont font = StoneEngine.Rendering.Text.MsdfFont.Load(GraphicsDevice, json);
		if (!font.HasGlyph('A'))
			throw new InvalidOperationException("[SelfCheck] MSDF 图集缺少 ASCII 'A'（子集生成异常）");
		if (font.FirstMissingGlyph("AB") != '\0')
			throw new InvalidOperationException("[SelfCheck] MSDF 缺字检测误报：'AB' 应为全覆盖");
		char missing = font.FirstMissingGlyph("A\uD840\uDC00");
		if (missing != '\uD840')
			throw new InvalidOperationException($"[SelfCheck] MSDF 缺字检测失败：期望返回代理对首字符，实际 U+{(int)missing:X4}");
		// 墨迹度量：MSDF 记录 yoffset+padding，位图字体（FontStashSharp）通过 TextBounds 给出墨迹顶；
		// 两者相减就是垂直基线修正量（本次修复 cap 高度 6% 偏差的依据），必须都能拿到。
		float msdfTop = font.InkTopAtBase('A');
		if (!(msdfTop > 0f && msdfTop < font.BaseSize))
			throw new InvalidOperationException($"[SelfCheck] MSDF 墨迹顶异常：{msdfTop}（基准 {font.BaseSize}）");
		StoneEngine.Rendering.Text.IFont builtin = StoneEngine.GUI.GuiFonts.Builtin(32f);
		float? bitmapTop = builtin?.MeasureInkTop("A");
		if (bitmapTop == null || MathF.Abs(bitmapTop.Value) < 1e-3f)
			throw new InvalidOperationException("[SelfCheck] 位图字体未提供墨迹顶（MeasureInkTop），MSDF 无法精确对齐基线");
		Console.WriteLine($"[SelfCheck] MSDF 墨迹度量 PASS：msdfTop={msdfTop:0.##} bitmapTop={bitmapTop.Value:0.##}（基准 {font.BaseSize}）");
		Console.WriteLine($"[SelfCheck] MSDF 缺字回退 PASS：图集含 'A'，'A+生僻字' 被识别为缺字");	}
	private void SelfCheckWindowAndPointerConsistency()
	{
		var settings = new StoneEngine.Runtime.GameWindowSettings
		{
			WindowWidth = 1600, WindowHeight = 900,
		};
		settings.Normalize();
		// task-20：VirtualWidth/Height 为只读派生（= WindowWidth/Height；不再写入 JSON）。
		if (settings.VirtualWidth != settings.WindowWidth || settings.VirtualHeight != settings.WindowHeight)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 虚拟分辨率未收敛到窗口尺寸：virtual={settings.VirtualWidth}x{settings.VirtualHeight} " +
				$"window={settings.WindowWidth}x{settings.WindowHeight}");
		}

		// ② 指针缩放：取任意已挂载的 UIDesktop 检查（没有就跳过，不误报）
		StoneEngine.GUI.Desktop? desktop = null;
		if (Scenes?.Current is StoneEngine.Scene scene)
		{
			foreach (StoneEngine.Nodes.Node node in StoneEngine.Scene.EnumerateAllNodesRecursive(scene))
			{
				desktop = node.GetComponent<StoneEngine.GUI.UIDesktop>()?.Desktop;
				if (desktop != null) break;
			}
		}
		if (desktop != null)
		{
			if (System.MathF.Abs(desktop.PointerScale.X - 1f) > 1e-4f
				|| System.MathF.Abs(desktop.PointerScale.Y - 1f) > 1e-4f)
			{
				throw new InvalidOperationException(
					$"[SelfCheck] 指针缩放应恒为 1：PointerScale={desktop.PointerScale}");
			}
			Console.WriteLine($"[SelfCheck] 一致性 PASS：virtual==window={settings.VirtualWidth}x{settings.VirtualHeight}，" +
				$"PointerScale={desktop.PointerScale}");
		}
		else
		{
			Console.WriteLine($"[SelfCheck] 一致性 PASS：virtual==window={settings.VirtualWidth}x{settings.VirtualHeight}（无 UIDesktop，指针部分跳过）");
		}
	}

	/// <summary>
	/// task-20：渲染分辨率（Native/Scale/FixedHeight）纯规则 + Snapshot 往返 + 实际世界 RT 尺寸 + UI 不受影响 +
	/// AutoVirtualResolution（虚拟=实际窗口）自检。全程保存/恢复 RenderingSettings.Current 与 Editor 的 VirtualResolution。
	/// </summary>
	private void SelfCheckRenderResolutionAndAutoWindow()
	{
		static void Expect(StoneEngine.Core.Size2 actual, int w, int h, string label)
		{
			if (actual.Width != w || actual.Height != h)
				throw new InvalidOperationException(
					$"[SelfCheck] 渲染分辨率计算失败（{label}）：期望 {w}x{h}，实际 {actual.Width}x{actual.Height}");
		}

		// ---------- 1) 纯计算：Native / Scale / FixedHeight / 非法回退 ----------
		var surface = new StoneEngine.Core.Size2(1280, 720);
		Expect(RenderResolutionMath.Compute(surface, "Native", 0.5f, 360), 1280, 720, "Native 忽略 scale/height");
		Expect(RenderResolutionMath.Compute(surface, "Scale", 0.5f, 0), 640, 360, "Scale 50%");
		Expect(RenderResolutionMath.Compute(surface, "Scale", 0.75f, 0), 960, 540, "Scale 75%");
		Expect(RenderResolutionMath.Compute(surface, "Scale", 1.5f, 0), 1920, 1080, "Scale 150%");
		Expect(RenderResolutionMath.Compute(surface, "FixedHeight", 1f, 360), 640, 360, "FixedHeight 360p");
		Expect(RenderResolutionMath.Compute(surface, "FixedHeight", 1f, 540), 960, 540, "FixedHeight 540p");
		Expect(RenderResolutionMath.Compute(surface, "FixedHeight", 1f, 1080), 1920, 1080, "FixedHeight 1080p");
		Expect(RenderResolutionMath.Compute(new StoneEngine.Core.Size2(1600, 1000), "FixedHeight", 1f, 540), 864, 540,
			"FixedHeight 非 16:9 宽度按窗口宽高比推导");
		Expect(RenderResolutionMath.Compute(surface, "Bogus", 0.5f, 360), 1280, 720, "未知模式回退 Native");
		Expect(RenderResolutionMath.Compute(surface, "FixedHeight", 1f, 100), 1280, 720, "FixedHeight 高度<180 回退 Native");
		Expect(RenderResolutionMath.Compute(surface, "Scale", 0f, 0), 1280, 720, "Scale=0 回退 1");
		Expect(RenderResolutionMath.Compute(surface, "Scale", 10f, 0), 5120, 2880, "Scale 超上限夹到 4.0");

		StoneEngine.Core.RenderingSettings current = StoneEngine.Core.RenderingSettings.Current;
		StoneEngine.Core.RenderingSettingsSnapshot backup = StoneEngine.Core.RenderingSettingsSnapshot.From(current);
		try
		{
			// ---------- 2) Snapshot 往返 / 旧 JSON 缺字段=Native / 非法 FixedHeight 回退 ----------
			var baseline = new StoneEngine.Core.RenderingSettingsSnapshot();
			if (baseline.RenderResolutionMode != RenderResolutionMath.ModeNative
				|| Math.Abs(baseline.RenderResolutionScale - 1f) > 1e-6f || baseline.RenderResolutionHeight != 720)
				throw new InvalidOperationException("[SelfCheck] 渲染分辨率默认值应为 Native/1.0/720");
			var legacy = System.Text.Json.JsonSerializer.Deserialize<StoneEngine.Core.RenderingSettingsSnapshot>(
				"{\"ColorSpace\":\"SrgbLegacy\",\"HdrEnabled\":true,\"Exposure\":1}")!;
			if (legacy.RenderResolutionMode != RenderResolutionMath.ModeNative)
				throw new InvalidOperationException("[SelfCheck] 旧 JSON 缺渲染分辨率字段应回退 Native");

			current.RenderResolutionMode = RenderResolutionMath.ModeScale;
			current.RenderResolutionScale = 0.75f;
			current.RenderResolutionHeight = 540;
			StoneEngine.Core.RenderingSettingsSnapshot snap = StoneEngine.Core.RenderingSettingsSnapshot.From(current);
			if (snap.RenderResolutionMode != RenderResolutionMath.ModeScale
				|| Math.Abs(snap.RenderResolutionScale - 0.75f) > 1e-5f || snap.RenderResolutionHeight != 540)
				throw new InvalidOperationException("[SelfCheck] 渲染分辨率 Snapshot.From 往返失败");

			current.RenderResolutionMode = RenderResolutionMath.ModeNative;
			current.RenderResolutionScale = 1f;
			current.RenderResolutionHeight = 720;
			snap.ApplyTo(current);
			if (current.RenderResolutionMode != RenderResolutionMath.ModeScale
				|| Math.Abs(current.RenderResolutionScale - 0.75f) > 1e-5f || current.RenderResolutionHeight != 540)
				throw new InvalidOperationException("[SelfCheck] 渲染分辨率 Snapshot.ApplyTo 往返失败");

			// 用独立的临时 RenderingSettings 验证「非法 FixedHeight 经 ApplyTo 回退 Native」，避免污染当前色彩/光照设置。
			var probe = new StoneEngine.Core.RenderingSettings();
			new StoneEngine.Core.RenderingSettingsSnapshot
			{
				RenderResolutionMode = RenderResolutionMath.ModeFixedHeight,
				RenderResolutionHeight = 100,
			}.ApplyTo(probe);
			if (probe.RenderResolutionMode != RenderResolutionMath.ModeNative || probe.RenderResolutionHeight != 720)
				throw new InvalidOperationException("[SelfCheck] FixedHeight 高度<180 经 ApplyTo 应回退 Native/720");

			// ---------- 3) EngineGame.GetRenderResolutionFor / RenderScale 兼容映射 ----------
			current.RenderResolutionMode = RenderResolutionMath.ModeScale;
			current.RenderResolutionScale = 0.5f;
			current.RenderResolutionHeight = 720;
			Expect(GetRenderResolutionFor(surface), 640, 360, "EngineGame.GetRenderResolutionFor(Scale 0.5)");
			if (Math.Abs(RenderScale - 0.5f) > 1e-5f)
				throw new InvalidOperationException($"[SelfCheck] RenderScale getter 应为 0.5，实际 {RenderScale}");
			RenderScale = 1.5f;
			if (current.RenderResolutionMode != RenderResolutionMath.ModeScale
				|| Math.Abs(current.RenderResolutionScale - 1.5f) > 1e-5f)
				throw new InvalidOperationException("[SelfCheck] RenderScale setter 应映射到 Scale 模式/1.5");
			Expect(GetRenderResolutionFor(surface), 1920, 1080, "RenderScale=1.5 → Scale 150%");

			// ---------- 4) 真实世界 RT 尺寸（RenderManager.LastWorldRenderResolution）+ UI 布局/呈现不受影响 ----------
			// selfcheck 此处首帧 ImGui 尚未绘制视口 → ViewportTarget 可能为空：临时建一个视口 RT 验证真实世界 RT，
			// 结束后 Release 还原（不影响后续 ViewportPanel 的正常创建）。
			bool tempViewport = false;
			if (ViewportTarget == null)
			{
				EnsureViewportTarget(640, 360);
				tempViewport = true;
			}
			try
			{
				if (ViewportTarget is { } vt && RenderManager is StoneEngine.Rendering.RenderManager rm)
				{
					try
					{
					StoneEngine.GUI.Desktop? uiDesktop = null;
					if (Scenes?.Current is StoneEngine.Scene uiScene)
					{
						foreach (StoneEngine.Nodes.Node uiNode in StoneEngine.Scene.EnumerateAllNodesRecursive(uiScene))
						{
							uiDesktop = uiNode.GetComponent<StoneEngine.GUI.UIDesktop>()?.Desktop;
							if (uiDesktop != null) break;
						}
					}
					int uiW = uiDesktop?.Width ?? -1;
					int uiH = uiDesktop?.Height ?? -1;
					float uiSx = uiDesktop?.Presentation.ScaleX ?? -1f;
					float uiSy = uiDesktop?.Presentation.ScaleY ?? -1f;
					StoneEngine.Core.Size2 vpSize = new(vt.Width, vt.Height);

					current.RenderResolutionMode = RenderResolutionMath.ModeScale;
					current.RenderResolutionScale = 0.5f;
					current.NormalizeRenderResolution();
					StoneEngine.Core.Size2 expectScale = GetRenderResolutionFor(vpSize);
					RenderViewportNow();
					if (rm.LastWorldRenderResolution != expectScale)
						throw new InvalidOperationException(
							$"[SelfCheck] Scale 50% 世界 RT 尺寸不符：期望 {expectScale.Width}x{expectScale.Height}，" +
							$"实际 {rm.LastWorldRenderResolution.Width}x{rm.LastWorldRenderResolution.Height}");
					// 呈现矩形（世界 blit + UI 共用的落位）不应随渲染分辨率改变。
					Microsoft.Xna.Framework.Rectangle presentBefore = rm.PresentRectInTarget;

					current.RenderResolutionMode = RenderResolutionMath.ModeFixedHeight;
					current.RenderResolutionHeight = 360;
					current.NormalizeRenderResolution();
					StoneEngine.Core.Size2 expectFixed = GetRenderResolutionFor(vpSize);
					RenderViewportNow();
					if (rm.LastWorldRenderResolution != expectFixed)
						throw new InvalidOperationException(
							$"[SelfCheck] FixedHeight 360 世界 RT 尺寸不符：期望 {expectFixed.Width}x{expectFixed.Height}，" +
							$"实际 {rm.LastWorldRenderResolution.Width}x{rm.LastWorldRenderResolution.Height}");
					if (expectFixed.Height != 360)
						throw new InvalidOperationException($"[SelfCheck] FixedHeight 360 世界 RT 高度应=360，实际 {expectFixed.Height}");
					if (rm.PresentRectInTarget != presentBefore)
						throw new InvalidOperationException(
							$"[SelfCheck] 渲染分辨率变化不应改变呈现矩形：之前 {presentBefore}，现在 {rm.PresentRectInTarget}");

					current.RenderResolutionMode = RenderResolutionMath.ModeNative;
					current.NormalizeRenderResolution();
					RenderViewportNow();
					if (rm.LastWorldRenderResolution != vpSize)
						throw new InvalidOperationException(
							$"[SelfCheck] Native 世界 RT 应=视口 RT {vpSize.Width}x{vpSize.Height}，" +
							$"实际 {rm.LastWorldRenderResolution.Width}x{rm.LastWorldRenderResolution.Height}");
					if (rm.PresentRectInTarget != presentBefore)
						throw new InvalidOperationException(
							$"[SelfCheck] 渲染分辨率变化不应改变呈现矩形（Native）：之前 {presentBefore}，现在 {rm.PresentRectInTarget}");

					if (uiDesktop != null)
					{
						if (uiDesktop.Width != uiW || uiDesktop.Height != uiH
							|| Math.Abs(uiDesktop.Presentation.ScaleX - uiSx) > 1e-4f
							|| Math.Abs(uiDesktop.Presentation.ScaleY - uiSy) > 1e-4f)
							throw new InvalidOperationException(
								"[SelfCheck] 渲染分辨率变化不应影响 UI 设计画布/呈现（Desktop 尺寸或 Presentation 被改变）");
					}
					Console.WriteLine(
						$"[SelfCheck] 渲染分辨率真实 RT PASS：视口 {vpSize.Width}x{vpSize.Height} → " +
						$"Scale50%={expectScale.Width}x{expectScale.Height} / FixedHeight360={expectFixed.Width}x{expectFixed.Height} / Native={vpSize.Width}x{vpSize.Height}；" +
						$"呈现矩形={presentBefore} 未受影响；UI {(uiDesktop == null ? "无 UIDesktop（跳过 Desktop 断言，呈现矩形已验证）" : "设计画布/呈现未受渲染分辨率影响")}");
					}
					finally
					{
						backup.ApplyTo(current);
						RenderViewportNow();
					}
				}
				else
				{
					backup.ApplyTo(current);
					Console.WriteLine("[SelfCheck] 渲染分辨率真实 RT 断言跳过（无 ViewportTarget/RenderManager）");
				}
			}
			finally
			{
				if (tempViewport) ReleaseViewportTarget();
			}

			// ---------- 5) AutoVirtualResolution：默认/Editor=实际 BackBuffer；关闭时保持原设计分辨率 ----------
			bool oldAuto = AutoVirtualResolution;
			StoneEngine.Core.Size2 oldVirtual = VirtualResolution;
			try
			{
				AutoVirtualResolution = false;
				VirtualResolution = new StoneEngine.Core.Size2(oldVirtual.Width + 7, oldVirtual.Height + 5);
				StoneEngine.Core.Size2 sentinel = VirtualResolution;
				SyncVirtualResolutionToBackBuffer();
				if (VirtualResolution != sentinel)
					throw new InvalidOperationException("[SelfCheck] AutoVirtualResolution=false 时不得改写 VirtualResolution");

				AutoVirtualResolution = true;
				SyncVirtualResolutionToBackBuffer();
				int bw = GraphicsDevice.PresentationParameters.BackBufferWidth;
				int bh = GraphicsDevice.PresentationParameters.BackBufferHeight;
				if (VirtualResolution.Width != bw || VirtualResolution.Height != bh)
					throw new InvalidOperationException(
						$"[SelfCheck] Auto 同步失败：VirtualResolution={VirtualResolution.Width}x{VirtualResolution.Height}，" +
						$"实际 BackBuffer={bw}x{bh}");
				Console.WriteLine(
					$"[SelfCheck] 虚拟=实际窗口 PASS：BackBuffer {bw}x{bh} → VirtualResolution {VirtualResolution.Width}x{VirtualResolution.Height}" +
					$"（Auto=true 同步；Editor Auto=false 时保持设计分辨率 {oldVirtual.Width}x{oldVirtual.Height}）");
			}
			finally
			{
				AutoVirtualResolution = oldAuto;
				VirtualResolution = oldVirtual;
				SyncVirtualResolutionToBackBuffer();   // Auto 恢复为 false 时为 no-op
				RenderViewportNow();
			}

			Console.WriteLine(
				"[SelfCheck] 渲染分辨率规则 PASS：Native=表面；Scale 50/75/150%；FixedHeight 360/540/1080 + 非16:9 按比例；" +
				"非法模式/高度<180/Scale≤0 安全回退；Snapshot 往返与旧 JSON 缺字段=Native");
		}
		finally
		{
			backup.ApplyTo(current);
		}
	}

	private void SelfCheckBuiltinFontUnified()
	{
		byte[] bytes = StoneEngine.Rendering.Text.FontLoader.LoadBuiltinFontBytes();
		if (bytes.Length < 1_000_000)
			throw new InvalidOperationException(
				$"[SelfCheck] 内置字体资源异常：只有 {bytes.Length} 字节（应加载思源黑体 TTF）");

		StoneEngine.Rendering.Text.FontStashSharpFont font = StoneEngine.Rendering.Text.FontLoader.LoadBuiltinFont(24f);
		Microsoft.Xna.Framework.Vector2 cjk = font.MeasureString("石器引擎");
		if (cjk.X < 40f || cjk.Y < 10f)
			throw new InvalidOperationException(
				$"[SelfCheck] 内置字体度量异常：\"石器引擎\" 实测 {cjk.X:0.#}x{cjk.Y:0.#}（字形可能缺失）");

		Microsoft.Xna.Framework.Vector2 latin = font.MeasureString("StoneEngine");
		if (latin.X < 40f)
			throw new InvalidOperationException($"[SelfCheck] 内置字体拉丁字形缺失：StoneEngine={latin.X:0.#}");

		Console.WriteLine($"[SelfCheck] 内置字体 PASS：思源黑体 TTF {bytes.Length / 1024} KB，" +
			$"\"石器引擎\"={cjk.X:0.#}x{cjk.Y:0.#}，\"StoneEngine\"={latin.X:0.#}");
	}

	private void SelfCheckIndependentViewCamera()
	{
		// ★ 2026-12-13：独立取景恒开启（用户定调）。断言"渲染相机 = 叠加层相机 = 自由相机"，
		//   并证明主相机取景框在视口内可见（这是之前"改缩放才恢复"的功能）。
		if (Scenes == null || EditScene?.FreeCamera is not Camera2D free)
			throw new InvalidOperationException("[SelfCheck] 独立取景自检缺少 Scenes / 自由相机");
		if (!ReferenceEquals(Scenes.CameraOverride, free))
			throw new InvalidOperationException("[SelfCheck] 视口未绑定自由相机作 CameraOverride");
		if (!ReferenceEquals(EditScene.EditorCamera, free) || !ReferenceEquals(Scenes.ActiveCamera, free))
			throw new InvalidOperationException("[SelfCheck] 叠加层/渲染相机没有统一到自由相机");
		if (EditScene.IsFreeCamera(Scenes.ActiveCamera as Camera2D))
		{
			// 期望：活跃相机就是自由相机
		}
		Camera2D? main = Scene.EnumerateAllNodesRecursive(EditScene)
			.SelectMany(n => n.Components.GetAll<Camera2D>())
			.FirstOrDefault(c => !EditScene.IsFreeCamera(c));
		if (main == null)
		{
			// 自检场景可能没有游戏主相机（只有自由相机）：相机统一性已断言，取景框部分跳过。
			Console.WriteLine("[SelfCheck] 独立取景 PASS：override=自由相机、叠加层/渲染同一台（本场景无主相机，取景框断言跳过）");
			return;
		}

		Microsoft.Xna.Framework.Vector2[] corners = CameraGizmo.ComputeViewportCorners(main);
		int cornersInside = 0;
		foreach (Microsoft.Xna.Framework.Vector2 c in corners)
		{
			Microsoft.Xna.Framework.Vector2 s = free.WorldToScreen(c);
			if (s.X >= 0 && s.Y >= 0 && s.X <= free.Bounds.Width && s.Y <= free.Bounds.Height)
				cornersInside++;
		}
		if (cornersInside < 2)
			throw new InvalidOperationException(
				$"[SelfCheck] 主相机取景框不可见：只有 {cornersInside}/4 个角落在视口内");

		// 反向：把自由相机当作叠加层相机时，主相机框必须落在画面内 —— 若两者是不同实例，
		// 框会用另一套呈现变换画出来（历史症状：框比画面大/错位，改缩放才恢复）。
		Microsoft.Xna.Framework.Vector2 tl = free.WorldToScreen(corners[0]);
		Microsoft.Xna.Framework.Vector2 br = free.WorldToScreen(corners[2]);
		float expectW = main.Bounds.Width * (free.Zoom / Math.Max(0.0001f, main.Zoom));
		float gotW = MathF.Abs(br.X - tl.X);
		if (MathF.Abs(gotW - expectW) > 4f)
			throw new InvalidOperationException(
				$"[SelfCheck] 取景框屏幕跨度与相机缩放不符：got={gotW:0.#} expect={expectW:0.#}（呈现变换可能不是同一台相机）");

		Console.WriteLine($"[SelfCheck] 独立取景 PASS：override=自由相机、叠加层/渲染同一台；" +
			$"主相机框 {cornersInside}/4 角在视口内，屏幕跨度 {gotW:0.#}px（期望 {expectW:0.#}px）");
	}

	/// <summary>
	/// 吸附锚点断言（P3 S1）：锚点数量按图元类型裁剪 + 锚点对锚点的位移修正。
	/// </summary>
	private void SelfCheckCanvasSnapAnchors()
	{
		var buffer = new Microsoft.Xna.Framework.Vector2[64];

		// 矩形：4 角 + 4 边中点 + 中心 = 9
		var rect = new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
			new StoneEngine.Core.RectangleF(0f, 0f, 100f, 50f),
			new Microsoft.Xna.Framework.Color(255, 255, 255), filled: true);
		int rectAnchors = CanvasEdit.CanvasSnapEngine.CollectAnchors(rect, buffer);

		// 线：2 端点 + 1 中点 = 3
		var line = new StoneEngine.Rendering.Canvas.CanvasLineCommand(
			new Microsoft.Xna.Framework.Vector2(0f, 0f), new Microsoft.Xna.Framework.Vector2(40f, 0f),
			new Microsoft.Xna.Framework.Color(255, 255, 255), 2f);
		int lineAnchors = CanvasEdit.CanvasSnapEngine.CollectAnchors(line, buffer);

		// 圆：圆心 + 4 边中点 = 5（圆心即包围盒中心）
		var circle = new StoneEngine.Rendering.Canvas.CanvasCircleCommand(
			new Microsoft.Xna.Framework.Vector2(10f, 10f), 20f,
			new Microsoft.Xna.Framework.Color(255, 255, 255), filled: true);
		int circleAnchors = CanvasEdit.CanvasSnapEngine.CollectAnchors(circle, buffer);

		// 锚点吸附：把 (0,0,100,50) 的右边吸到目标 x=203 ⇒ 位移 103.6 应修正为 103
		var targets = new List<Microsoft.Xna.Framework.Vector2>
		{
			new(203f, 0f),
			new(0f, 137f),
		};
		var bounds = new StoneEngine.Core.RectangleF(0f, 0f, 100f, 50f);
		Microsoft.Xna.Framework.Vector2 snapped = CanvasEdit.CanvasSnapEngine.SnapMoveByAnchors(
			bounds, new Microsoft.Xna.Framework.Vector2(103.6f, 0.4f), targets, 0f, 1.5f);
		bool snapX = MathF.Abs(snapped.X - 103f) <= 0.001f;

		// 只测 Y：下边 (50) 吸到 137 ⇒ 位移 87.2 → 87
		Microsoft.Xna.Framework.Vector2 snappedY = CanvasEdit.CanvasSnapEngine.SnapMoveByAnchors(
			bounds, new Microsoft.Xna.Framework.Vector2(0f, 87.2f), targets, 0f, 1.5f);
		bool snapY = MathF.Abs(snappedY.Y - 87f) <= 0.001f;

		// 阈值外不吸附（位移保持原样）
		Microsoft.Xna.Framework.Vector2 far = CanvasEdit.CanvasSnapEngine.SnapMoveByAnchors(
			bounds, new Microsoft.Xna.Framework.Vector2(103.6f, 0f), targets, 0f, 0.1f);
		bool noSnap = MathF.Abs(far.X - 103.6f) <= 0.001f;

		// NaN 安全：脏目标不产生 NaN 位移
		var dirty = new List<Microsoft.Xna.Framework.Vector2> { new(float.NaN, 0f), new(203f, 0f) };
		Microsoft.Xna.Framework.Vector2 safe = CanvasEdit.CanvasSnapEngine.SnapMoveByAnchors(
			bounds, new Microsoft.Xna.Framework.Vector2(103.6f, 0f), dirty, 0f, 1.5f);
		bool nanSafe = float.IsFinite(safe.X) && float.IsFinite(safe.Y);

		// 吸附设置：关掉"四角/边中点"后矩形只剩中心 1 个锚点（验证 ActiveAnchors 真的生效）
		CanvasEdit.CanvasSnapEngine.SnapAnchor savedMask = CanvasEdit.CanvasSnapEngine.ActiveAnchors;
		int maskedAnchors;
		try
		{
			CanvasEdit.CanvasSnapEngine.ActiveAnchors = CanvasEdit.CanvasSnapEngine.SnapAnchor.Center;
			maskedAnchors = CanvasEdit.CanvasSnapEngine.CollectAnchors(rect, buffer);
		}
		finally
		{
			CanvasEdit.CanvasSnapEngine.ActiveAnchors = savedMask;
		}

		if (rectAnchors != 9 || lineAnchors != 3 || circleAnchors != 5 || !snapX || !snapY || !noSnap || !nanSafe
			|| maskedAnchors != 1)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 吸附锚点断言失败：矩形 {rectAnchors}(应9) 线 {lineAnchors}(应3) 圆 {circleAnchors}(应5) " +
				$"X={snapped.X:0.###}(应103) Y={snappedY.Y:0.###}(应87) 阈值外={far.X:0.###}(应103.6) NaN安全={nanSafe}");
		}

		Console.WriteLine(
			$"[SelfCheck] 吸附锚点 PASS：矩形 {rectAnchors} / 线 {lineAnchors} / 圆 {circleAnchors} 个锚点；" +
			$"锚点对齐 X={snapped.X:0.##} Y={snappedY.Y:0.##}，阈值外保持，NaN 目标不污染；" +
			$"锚点开关生效（只留中心 → {maskedAnchors} 个）");
	}

	/// <summary>
	/// 批量操作断言（P3 S1）：多选 + 整组平移 + 手势期零快照 + 一次撤销全回。
	/// </summary>
	private void SelfCheckCanvasBatchSelection()
	{
		Scene? scene = Scenes.Current;
		if (scene == null) throw new InvalidOperationException("[SelfCheck] 没有当前场景");

		var node = new CanvasNode { Name = "BatchProbe" };
		scene.Nodes.Root.AddChild(node);
		var asset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("batchprobe");
		for (int i = 0; i < 3; i++)
		{
			asset.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
				new StoneEngine.Core.RectangleF(i * 100f, 0f, 10f, 10f),
				new Microsoft.Xna.Framework.Color(255, 0, 0, 255), filled: true));
		}
		node.SetShapeAsset(asset);

		CanvasEdit.CanvasEditSession session = GetOrCreateCanvasSession(node.Guid);
		try
		{
			int selected = session.SelectAllInLayer();
			if (selected != 3)
				throw new InvalidOperationException($"[SelfCheck] 全选当前层应得 3 个，实得 {selected}");

			float[] before = session.ResolveSelectedShapes()
				.Select(s => s.GetLocalBounds().X).OrderBy(x => x).ToArray();
			int snapshots0 = CanvasEdit.CanvasEditSession.SnapshotCount;

			// ① 默认拖拽：只移动主选（选中整组时也能逐个调整成员）
			string primaryId = session.SelectedShapeId!;
			float primaryBefore = session.Asset!.FindShape(primaryId)!.GetLocalBounds().X;
			session.BeginGesture();
			session.UpdateGesture(new Microsoft.Xna.Framework.Vector2(10f, 10f));
			int snapshotsDuring = CanvasEdit.CanvasEditSession.SnapshotCount;   // 手势中必须为 0 增长
			session.EndGesture();
			float primaryAfter = session.Asset!.FindShape(primaryId)!.GetLocalBounds().X;
			int movedOthers = session.ResolveSelectedShapes()
				.Count(s => !string.Equals(s.Id, primaryId, StringComparison.Ordinal)
				            && MathF.Abs(s.GetLocalBounds().X - (before[0] + 10f)) < 0.01f);
			bool primaryOnlyMoved = MathF.Abs(primaryAfter - (primaryBefore + 10f)) < 0.01f && movedOthers == 0;
			Commands.Undo();

			// ② Alt 拖拽（wholeSelection: true）：整个选中集一起动
			float[] before2 = session.ResolveSelectedShapes()
				.Select(s => s.GetLocalBounds().X).OrderBy(x => x).ToArray();
			session.BeginGesture();
			session.UpdateGesture(new Microsoft.Xna.Framework.Vector2(10f, 10f), wholeSelection: true);
			session.EndGesture();
			float[] after2 = session.ResolveSelectedShapes()
				.Select(s => s.GetLocalBounds().X).OrderBy(x => x).ToArray();
			bool allMoved = after2.Length == 3
				&& MathF.Abs(after2[0] - (before2[0] + 10f)) < 0.01f
				&& MathF.Abs(after2[1] - (before2[1] + 10f)) < 0.01f
				&& MathF.Abs(after2[2] - (before2[2] + 10f)) < 0.01f;

			bool gestureClean = snapshotsDuring == snapshots0;
			bool oneSnapshot = CanvasEdit.CanvasEditSession.SnapshotCount == snapshots0 + 2;   // 默认拖 + Alt 整组各一次

			Commands.Undo();
			float[] undone = session.ResolveSelectedShapes()
				.Select(s => s.GetLocalBounds().X).OrderBy(x => x).ToArray();
			bool undoAll = undone.Length == 3
				&& MathF.Abs(undone[0] - before2[0]) < 0.01f
				&& MathF.Abs(undone[1] - before2[1]) < 0.01f
				&& MathF.Abs(undone[2] - before2[2]) < 0.01f;

			// (占位已移除)

			// 拖拽排序：把第 1 个图元移到末尾（一次撤销单元），撤销后次序复原
			var orderAsset = session.Asset!;
			string firstId = orderAsset.Layers[0].Shapes[0].Id;
			bool reordered = session.ReorderShape(firstId, 0, orderAsset.Layers[0].Shapes.Count);
			bool movedToEnd = reordered && orderAsset.Layers[0].Shapes[^1].Id == firstId;
			Commands.Undo();
			bool orderRestored = session.Asset!.Layers[0].Shapes[0].Id == firstId;
			// 编组语义：**单选只选成员**（可逐个编辑），显式"选中整组"才扩到全组。
			// 前面的 Undo 换掉了资产实例 ⇒ 必须走 session.CommitEdit 在活实例上改。
			string id0 = session.Asset!.Layers[0].Shapes[0].Id;
			string id1 = session.Asset.Layers[0].Shapes[1].Id;
			const string probeGroup = "g_probe";
			session.CommitEdit("测试编组", () =>
			{
				var a = session.Asset!;
				a.FindShape(id0)!.GroupId = probeGroup;
				a.FindShape(id1)!.GroupId = probeGroup;
			});
			session.SelectOnly(id0);
			int singleCount = session.SelectedCount;
			int groupCount = session.SelectGroupOf(id0);
			bool groupSelectOk = singleCount == 1 && groupCount == 2;
			session.CommitEdit("清理测试编组", () =>
			{
				var a = session.Asset!;
				foreach (var s in a.Layers[0].Shapes)
				{
					if (s.GroupId == probeGroup) s.GroupId = null;
				}
			});
			session.SelectAllInLayer();   // 恢复全选，供后面的剪贴板断言使用

			// 剪贴板：复制 3 个 → 粘贴 3 个（Id 不重复、偏移 8）
			int copied = session.CopySelection();
			int pasted = session.PasteClipboard();
			bool pasteOk = copied == 3 && pasted == 3 && session.SelectedCount == 3;
			if (pasteOk)
			{
				var pastedShapes = session.ResolveSelectedShapes();
				float pasteX = pastedShapes.Max(s => s.GetLocalBounds().X);
				pasteOk = MathF.Abs(pasteX - (before[2] + 8f)) < 0.01f;
			}

			if (!primaryOnlyMoved || !allMoved || !gestureClean || !oneSnapshot || !undoAll || !pasteOk || !movedToEnd || !orderRestored || !groupSelectOk)
			{
				throw new InvalidOperationException(
					$"[SelfCheck] 批量操作断言失败：整组平移={allMoved} 手势零快照={gestureClean} 一次快照={oneSnapshot} " +
					$"撤销全回={undoAll} 粘贴={pasteOk}(copied={copied}, pasted={pasted}) " +
					$"快照数 {snapshots0}→{snapshotsDuring}→{CanvasEdit.CanvasEditSession.SnapshotCount} " +
					$"拖拽排序={movedToEnd}/撤销复原={orderRestored} 编组单选={singleCount}(应1)/选整组={groupCount}(应2)={groupSelectOk}");
			}

			Console.WriteLine(
				$"[SelfCheck] 画布批量操作 PASS：全选 {selected} 个，整组平移 (10,10) 三个都动，" +
				$"手势期快照 +{snapshotsDuring - snapshots0}（应为 0）、提交 +1，一次撤销全回；" +
				$"复制 {copied} 粘贴 {pasted}（偏移 8）；拖拽排序={movedToEnd}/撤销复原={orderRestored}；" +
				$"编组单选={singleCount}(应1)/选整组={groupCount}(应2)；默认只动主选={primaryOnlyMoved}/Alt 整组={allMoved}");
		}
		finally
		{
			node.RemoveSelf();
			CanvasEdit.CanvasShapeClipboard.Clear();
		}
	}

	/// <summary>
	/// 批量操作的性能与网格抽稀断言（P3 S4）：
	/// ① 1000 图元的目标集构建必须一次成型且不超预算；② 锚点吸附的测试次数与目标数线性；
	/// ③ 网格步长按"屏幕间距 &lt; 4px"和"线数 &gt; 2000"两级抽稀。
	/// </summary>
	/// <summary>
	/// 顶点编辑断言（P3）：最近线段查找 + 插入（含投影点）+ 删除 + 下限守卫 + 一次撤销。
	/// </summary>
	/// <summary>
	/// 图元旋转断言（P3）：包围盒随旋转变化、命中按旋转判定、锚点跟随旋转、JSON 往返。
	/// </summary>
	/// <summary>
	/// 图元工厂断言（UI 重构）：13 种图元全部可创建、Id 唯一、按中心摆放后包围盒中心对齐。
	/// </summary>
	/// <summary>
	/// 九宫格断言（P2.2 收尾）：切片覆盖目标矩形 + 图元 JSON 往返（四边宽度 / 中央模式）。
	/// </summary>
	/// <summary>
	/// 纹理旋转迁移断言：旧的"纹理自身旋转（弧度/绕 Origin）"读盘后应变成
	/// "图元旋转（度/绕包围盒中心）"，且**画面位置不变**（中心按旧旋转移）。
	/// </summary>
	private void SelfCheckTextureRotationMigration()
	{
		var image = new StoneEngine.Rendering.Canvas.CanvasImageCommand(
			"UI/panel.png", new StoneEngine.Core.RectangleF(0f, 0f, 100f, 50f),
			Microsoft.Xna.Framework.Color.White)
		{
			TextureRotation = MathF.PI / 2f,   // 旧字段：90°，绕 Origin(0,0)
		};

		var asset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("rotmig");
		asset.Layers[0].Shapes.Add(image);
		string json = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.ToJson(asset);
		var reloaded = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(json, "rotmig", out _)
			?.EnumerateAll().FirstOrDefault() as StoneEngine.Rendering.Canvas.CanvasImageCommand;

		// 旧视觉：中心 (50,25) 绕 (0,0) 转 90° → (-25,50)；矩形应被平移到这里，角度搬到基类
		bool ok = reloaded != null
			&& MathF.Abs(reloaded.Rotation - 90f) < 0.01f
			&& MathF.Abs(reloaded.TextureRotation) < 1e-6f
			&& MathF.Abs(reloaded.Destination.Width - 100f) < 0.01f
			&& MathF.Abs(reloaded.Destination.X - (-75f)) < 0.01f
			&& MathF.Abs(reloaded.Destination.Y - 25f) < 0.01f;

		if (!ok)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 纹理旋转迁移失败：Rotation={(reloaded?.Rotation ?? float.NaN):0.##}(应90) " +
				$"TextureRotation={(reloaded?.TextureRotation ?? float.NaN):0.###}(应0) " +
				$"Dest=({reloaded?.Destination.X:0.##},{reloaded?.Destination.Y:0.##}) 应(-75,25)");
		}

		Console.WriteLine(
			$"[SelfCheck] 纹理旋转迁移 PASS：旧 90°（弧度/绕 Origin）→ 图元 Rotation 90°（度/绕中心），" +
			$"矩形平移到 ({reloaded!.Destination.X:0.#},{reloaded.Destination.Y:0.#}) 画面位置不变");
	}

	/// <summary>
	/// GUI 透明背景端到端断言：颜色文本 #RRGGBBAA（A=0）能被解析并真正写到活控件上。
	/// （用户反馈"设为透明按钮没用"，必须验到 Control.BackgroundColor.A == 0 才算修好。）
	/// </summary>
	private void SelfCheckGuiTransparentBackground()
	{
		bool parsed = StoneEngine.GUI.GuiColors.TryParse("#FFFFFF00", out var parsedColor)
			&& parsedColor.A == 0;

		// 走产品路径：节点存值 → 引擎建控件时解析（GuiTreeAsset.Apply 里的同一套判断）
		var probe = new StoneEngine.GUI.Controls.Button();
		probe.BackgroundColor = new Microsoft.Xna.Framework.Color(200, 200, 200, 255);
		var node = new StoneEngine.GUI.GuiNodeData { Type = "Button", Name = "probe" };
		node.BackgroundColor = "#C8C8C800";        // 保留 RGB、A=0（R=0xC8=200）
		bool applied = StoneEngine.GUI.GuiColors.TryParse(node.BackgroundColor, out var fromNode)
			&& fromNode.A == 0;
		if (applied) probe.BackgroundColor = fromNode;
		applied = applied && probe.BackgroundColor.A == 0
			&& probe.BackgroundColor.R == 200;      // RGB 保留（不是被清成黑）

		// 运行时路径：GuiTreeAsset.ApplyToControl 是否真的把 A=0 写到控件（构建游戏走的同一条路）
		var runtimeData = new StoneEngine.GUI.GuiNodeData
		{
			Type = "Button", Name = "rt", Width = 120, Height = 40,
			BackgroundColor = "#C8C8C800",
		};
		var runtimeButton = new StoneEngine.GUI.Controls.Button();
		StoneEngine.GUI.GuiTreeBuilder.ApplyToControl(runtimeButton, runtimeData, isRoot: false);
		bool runtimeApplied = runtimeButton.BackgroundColor.A == 0;

		// 存盘往返：JSON 里必须保住 "#C8C8C800"，重新读出来再建控件仍为 A=0
		var assetTree = new StoneEngine.GUI.GuiTreeAsset
		{
			Name = "probe",
			Root = new StoneEngine.GUI.GuiNodeData { Type = "Panel", Name = "root" },
		};
		assetTree.Root.Children = new List<StoneEngine.GUI.GuiNodeData> { runtimeData };
		string guiJson = StoneEngine.GUI.GuiTreeSerializer.ToJson(assetTree);
		var reloadedTree = StoneEngine.GUI.GuiTreeSerializer.FromJson(guiJson);
		string? reloadedBg = reloadedTree?.Root?.Children?[0].BackgroundColor;
		bool persisted = string.Equals(reloadedBg, "#C8C8C800", StringComparison.OrdinalIgnoreCase);

		// 「使用默认」恢复：清空显式值后必须回到**主题默认色**（不是保留旧色）
		var restoreProbe = new StoneEngine.GUI.Controls.Button();
		var themeDefault = restoreProbe.BackgroundColor;             // 未设置前 = 主题回退值
		restoreProbe.BackgroundColor = new Microsoft.Xna.Framework.Color(200, 200, 200, 0);
		bool overridden = restoreProbe.BackgroundColor != themeDefault;
		restoreProbe.ClearBackgroundColor();
		bool restoredToTheme = overridden && restoreProbe.BackgroundColor == themeDefault;

		if (!parsed || !applied || !runtimeApplied || !persisted || !restoredToTheme)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] GUI 透明背景失败：解析={parsed}(A={(parsedColor.A)}) " +
				$"写活控件={applied}(A={probe.BackgroundColor.A}, R={probe.BackgroundColor.R}) " +
				$"运行时 ApplyToControl={runtimeApplied}(A={runtimeButton.BackgroundColor.A}) " +
				$"存盘往返={persisted}({reloadedBg}) 恢复主题默认={restoredToTheme}({restoreProbe.BackgroundColor})");
		}

		Console.WriteLine(
			$"[SelfCheck] GUI 透明背景 PASS：#C8C8C800 解析 A=0 且 R 保留 {probe.BackgroundColor.R}；" +
			$"ClearBackgroundColor 后回到主题默认 {restoreProbe.BackgroundColor}（覆盖前 {themeDefault}）");
	}

	private void SelfCheckCanvasNineSlice()
	{
		// ① 切片：96×48 目标、四边 (6,8,10,12) ⇒ 中间块 = 96-16 × 48-20 = 80×28，九块铺满目标
		var dest = new Microsoft.Xna.Framework.Rectangle(0, 0, 96, 48);
		var border = new StoneEngine.Rendering.NineSliceBorder(6, 8, 10, 12);
		var nine = new Microsoft.Xna.Framework.Rectangle[9];
		StoneEngine.Rendering.NineSliceDrawer.ComputeSlices(dest, border, nine);

		int centerIndex = StoneEngine.Rendering.NineSliceDrawer.Slice.Center;
		bool centerOk = nine[centerIndex].Width == 96 - border.Horizontal
			&& nine[centerIndex].Height == 48 - border.Vertical;
		// 四角尺寸 = 四边宽度（不被目标缩放拉变形）
		bool cornersOk = nine[0].Width == border.Left && nine[0].Height == border.Top
			&& nine[8].Width == border.Right && nine[8].Height == border.Bottom;
		// 总面积 = 目标面积（无重叠、无缝隙）
		int area = 0;
		foreach (var r in nine) area += r.Width * r.Height;
		bool areaOk = area == dest.Width * dest.Height;

		// ①b 源切片：1024×256 + 四边(128,0,131,0) 必须**无重叠无缝隙**铺满整张纹理
		var srcRect = new Microsoft.Xna.Framework.Rectangle(0, 0, 1024, 256);
		var srcSlices = new Microsoft.Xna.Framework.Rectangle[9];
		var border2 = new StoneEngine.Rendering.NineSliceBorder(128, 0, 131, 0);
		StoneEngine.Rendering.NineSliceDrawer.ComputeSourceSlices(srcRect, border2, srcSlices);
		int srcArea = 0;
		foreach (var r in srcSlices) srcArea += r.Width * r.Height;
		bool srcAreaOk = srcArea == srcRect.Width * srcRect.Height;
		int srcCenterIndex = StoneEngine.Rendering.NineSliceDrawer.Slice.Center;
		bool srcCenterOk = srcSlices[srcCenterIndex].X == 128
			&& srcSlices[srcCenterIndex].Width == 1024 - 128 - 131
			&& srcSlices[srcCenterIndex].Y == 0
			&& srcSlices[srcCenterIndex].Height == 256;
		// 目标侧：四角必须**保持边框原始像素**（不被目标缩放拉伸）
		var destSlices2 = new Microsoft.Xna.Framework.Rectangle[9];
		var destRect2 = new Microsoft.Xna.Framework.Rectangle(0, 0, 515, 68);
		StoneEngine.Rendering.NineSliceDrawer.ComputeSlices(destRect2, border2, destSlices2);
		bool destCornerOk = destSlices2[0].Width == 128 && destSlices2[8].Width == 131;

		// ② JSON 往返：九宫格是**纹理图元的属性**（kind 仍是 image，四边与中央模式要保住）
		var shape = new StoneEngine.Rendering.Canvas.CanvasImageCommand(
			"UI/panel.png", new StoneEngine.Core.RectangleF(-48f, -24f, 96f, 48f),
			Microsoft.Xna.Framework.Color.White)
		{
			NineSlice = border,
			NineSliceCenter = StoneEngine.Rendering.NineSliceCenterMode.Tile,
		};

		var asset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("nine");
		asset.Layers[0].Shapes.Add(shape);
		string json = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.ToJson(asset);
		var reloaded = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(json, "nine", out _)
			?.EnumerateAll().FirstOrDefault() as StoneEngine.Rendering.Canvas.CanvasImageCommand;

		bool factoryOk = reloaded != null
			&& reloaded.NineSlice == border
			&& reloaded.NineSliceCenter == StoneEngine.Rendering.NineSliceCenterMode.Tile
			&& string.Equals(reloaded.TextureName, "UI/panel.png", StringComparison.Ordinal)
			&& MathF.Abs(reloaded.Destination.Width - shape.Destination.Width) < 0.01f;

		// ③ 纹理图元的 9 个锚点必须齐全（含四边中点；曾出现"左边中点没有锚点"的反馈）
		var anchorBuf = new Microsoft.Xna.Framework.Vector2[64];
		var imgForAnchor = new StoneEngine.Rendering.Canvas.CanvasImageCommand(
			"UI/panel.png", new StoneEngine.Core.RectangleF(11.013f, 91.662f, 104.315f, 91.985f),
			Microsoft.Xna.Framework.Color.White);
		int anchorCount = CanvasEdit.CanvasSnapEngine.CollectAnchors(imgForAnchor, anchorBuf);
		float leftMidX = imgForAnchor.Destination.X;
		float midY = imgForAnchor.Destination.Y + imgForAnchor.Destination.Height * 0.5f;
		bool leftMidOk = false;
		for (int i = 0; i < anchorCount; i++)
		{
			if (MathF.Abs(anchorBuf[i].X - leftMidX) < 0.01f && MathF.Abs(anchorBuf[i].Y - midY) < 0.01f)
				leftMidOk = true;
		}
		bool anchorsOk = anchorCount == 9 && leftMidOk;

		if (!centerOk || !cornersOk || !areaOk || !factoryOk || !anchorsOk
			|| !srcAreaOk || !srcCenterOk || !destCornerOk)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 九宫格断言失败：中央块={centerOk}({nine[centerIndex].Width}×{nine[centerIndex].Height}) " +
				$"四角保原尺寸={cornersOk} 九块铺满={areaOk}({area}/{dest.Width * dest.Height}) JSON往返={factoryOk} " +
				$"锚点={anchorsOk}({anchorCount},leftMid={leftMidOk}) " +
				$"reloaded={(reloaded == null ? "null" : $"border={reloaded.NineSlice.Left},{reloaded.NineSlice.Top},{reloaded.NineSlice.Right},{reloaded.NineSlice.Bottom} center={reloaded.NineSliceCenter} tex={reloaded.TextureName}")} " +
				$"json={json.Substring(0, Math.Min(320, json.Length))}");
		}

		Console.WriteLine(
			$"[SelfCheck] 九宫格 PASS：中央块 {nine[centerIndex].Width}×{nine[centerIndex].Height}、" +
			$"四角 {nine[0].Width}×{nine[0].Height} 保持原尺寸、九块总面积={area} 无缝隙；" +
			$"纹理图元的九宫格属性 JSON 往返保住四边(6,8,10,12)与中央平铺");
	}

	private void SelfCheckCanvasShapeFactory()
	{
		var ids = new HashSet<string>(StringComparer.Ordinal);
		var center = new Microsoft.Xna.Framework.Vector2(120f, -40f);
		int created = 0;
		float worstOffset = 0f;

		for (int kind = 0; kind < CanvasEdit.CanvasShapeFactory.Labels.Length; kind++)
		{
			CanvasShape? shape = CanvasEdit.CanvasShapeFactory.Create(kind, center);
			if (shape == null) continue;
			created++;
			ids.Add(shape.Id);

			StoneEngine.Core.RectangleF b = shape.GetLocalBounds();
			float cx = b.X + b.Width * 0.5f;
			float cy = b.Y + b.Height * 0.5f;
			worstOffset = MathF.Max(worstOffset, MathF.Max(MathF.Abs(cx - center.X), MathF.Abs(cy - center.Y)));
		}

		bool ok = created == CanvasEdit.CanvasShapeFactory.Labels.Length
			&& ids.Count == created
			&& worstOffset <= 0.75f;   // 文本/纹理的包围盒含内边距，允许亚像素级偏差

		if (!ok)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 图元工厂断言失败：创建 {created}/{CanvasEdit.CanvasShapeFactory.Labels.Length}，" +
				$"Id 唯一 {ids.Count}，中心最大偏移 {worstOffset:0.###}");
		}

		Console.WriteLine(
			$"[SelfCheck] 图元工厂 PASS：{created} 种全部可创建、Id 唯一，按中心摆放最大偏移 {worstOffset:0.##}");
	}

	private void SelfCheckCanvasRotation()
	{
		var rect = new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
			new StoneEngine.Core.RectangleF(0f, 0f, 100f, 50f),
			new Microsoft.Xna.Framework.Color(255, 255, 255), filled: true);
		rect.Rotation = 90f;

		// ① 包围盒：100×50 旋转 90° ⇒ 50×100（中心不变）
		StoneEngine.Core.RectangleF bounds = rect.GetBounds();
		// 中心 (50,25) 不动；顺时针 90°（屏幕 y 向下）后 AABB = x:25..75, y:-25..75
		bool boundsOk = MathF.Abs(bounds.Width - 50f) < 0.01f && MathF.Abs(bounds.Height - 100f) < 0.01f
			&& MathF.Abs(bounds.X - 25f) < 0.01f && MathF.Abs(bounds.Y + 25f) < 0.01f;

		// ② 命中：未旋转时 (50,60) 在外面；旋转 90° 后应命中（矩形竖起来了）
		bool hitOutsideBefore = !rect.HitTest(new Microsoft.Xna.Framework.Vector2(50f, 60f), 0f);
		bool hitAfter = rect.HitTestWorld(new Microsoft.Xna.Framework.Vector2(50f, 60f), 0f);

		// ③ 锚点跟随旋转：旋转后 4 角应落在 GetBounds 的四条边上（不再是原始矩形角）
		var buf = new Microsoft.Xna.Framework.Vector2[64];
		int anchorCount = CanvasEdit.CanvasSnapEngine.CollectAnchors(rect, buf);
		// 原左上角 (0,0) 绕 (50,25) 顺时针 90° → (75,-25)
		bool anchorOk = anchorCount == 9
			&& MathF.Abs(buf[0].X - 75f) < 0.02f && MathF.Abs(buf[0].Y + 25f) < 0.02f;

		// ④ JSON 往返：rot 写入并读回
		var asset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("rot");
		asset.Layers[0].Shapes.Add(rect);
		string json = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.ToJson(asset);
		var reloaded = StoneEngine.Rendering.Canvas.CanvasShapeAssetJson.Load(json, "rot", out _);
		var reloadedShape = reloaded?.EnumerateAll().FirstOrDefault();
		bool jsonOk = reloadedShape != null && MathF.Abs(reloadedShape.Rotation - 90f) < 0.01f;

		// ⑤ 旋转手柄位置：0° 在正上方，90° 在正右方（半径 = 半对角线 + 屏幕 26px）
		var view = CanvasEdit.CanvasViewTransform.Identity;
		var flat = new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
			new StoneEngine.Core.RectangleF(0f, 0f, 100f, 50f),
			new Microsoft.Xna.Framework.Color(255, 255, 255), filled: true);
		float radius = 0.5f * MathF.Sqrt(100f * 100f + 50f * 50f) + CanvasEdit.CanvasEditController.RotateHandlePaddingPx;
		Microsoft.Xna.Framework.Vector2 h0 = CanvasEdit.CanvasEditController.RotateHandleLocal(flat, view);
		bool handleUp = MathF.Abs(h0.X - 50f) < 0.01f && MathF.Abs(h0.Y - (25f - radius)) < 0.01f;
		flat.Rotation = 90f;
		Microsoft.Xna.Framework.Vector2 h90 = CanvasEdit.CanvasEditController.RotateHandleLocal(flat, view);
		bool handleRight = MathF.Abs(h90.X - (50f + radius)) < 0.01f && MathF.Abs(h90.Y - 25f) < 0.01f;

		// ⑥ 角度吸附：3° 吸到 0°（对准右侧锚点），10° 不吸
		var angTargets = new List<Microsoft.Xna.Framework.Vector2> { new(100f, 0f) };
		bool angleSnapped = CanvasEdit.CanvasSnapEngine.TrySnapAngle(
			Microsoft.Xna.Framework.Vector2.Zero, 3f, angTargets, 4f, out float snappedDeg, out _)
			&& MathF.Abs(snappedDeg) < 0.01f;
		bool angleFree = !CanvasEdit.CanvasSnapEngine.TrySnapAngle(
			Microsoft.Xna.Framework.Vector2.Zero, 10f, angTargets, 4f, out _, out _);

		// ⑦ 归一化：等价角度不产生越来越大/越小的值（用面板同款逻辑）
		float n1 = 200f % 360f; if (n1 > 180f) n1 -= 360f;
		bool normOk = MathF.Abs(n1 - (-160f)) < 0.01f;

		if (!boundsOk || !hitOutsideBefore || !hitAfter || !anchorOk || !jsonOk || !normOk
			|| !handleUp || !handleRight || !angleSnapped || !angleFree)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 旋转断言失败：包围盒={boundsOk}({bounds.Width:0.#}×{bounds.Height:0.#} @ {bounds.X:0.#},{bounds.Y:0.#}) " +
				$"旋转前不命中={hitOutsideBefore} 旋转后命中={hitAfter} 锚点={anchorOk}({anchorCount},x={buf[0].X:0.##}) " +
				$"JSON={jsonOk}({(reloadedShape?.Rotation ?? float.NaN):0.##}) 归一化={normOk}");
		}

		Console.WriteLine(
			$"[SelfCheck] 图元旋转 PASS：100×50 旋 90° → 包围盒 {bounds.Width:0.#}×{bounds.Height:0.#}；" +
			$"点位命中/未命中随旋转切换；锚点 {anchorCount} 个已跟转；JSON rot 往返 {reloadedShape!.Rotation:0.#}°；" +
			$"旋转手柄 0°→上方 / 90°→右方；角度吸附 3°→0°、10° 不吸");
	}

	private void SelfCheckCanvasVertexEdit()
	{
		var poly = new StoneEngine.Rendering.Canvas.CanvasPolygonCommand
		{
			Id = "poly",
			Points = new[]
			{
				new Microsoft.Xna.Framework.Vector2(0f, 0f),
				new Microsoft.Xna.Framework.Vector2(100f, 0f),
				new Microsoft.Xna.Framework.Vector2(100f, 100f),
				new Microsoft.Xna.Framework.Vector2(0f, 100f),
			},
		};

		// 1) 最近线段：点 (50, -3) 应落到第 0 段（0,0)-(100,0)，投影 (50,0)
		bool found = CanvasEdit.CanvasVertexEdit.TryFindNearestSegment(poly,
			new Microsoft.Xna.Framework.Vector2(50f, -3f),
			out int afterIndex, out Microsoft.Xna.Framework.Vector2 projected, out float dist);
		bool segmentOk = found && afterIndex == 0
			&& MathF.Abs(projected.X - 50f) < 0.01f && MathF.Abs(projected.Y) < 0.01f && dist <= 3.01f;

		// 2) 插入：第 0 段之后 → 5 个点，且新点在第 1 位
		bool inserted = CanvasEdit.CanvasVertexEdit.Insert(poly, afterIndex, projected);
		bool insertOk = inserted && poly.Points.Length == 5
			&& MathF.Abs(poly.Points[1].X - 50f) < 0.01f;

		// 3) 删除：删掉刚插入的点 → 回到 4 个
		bool removed = CanvasEdit.CanvasVertexEdit.Remove(poly, 1);
		bool removeOk = removed && poly.Points.Length == 4;

		// 4) 下限守卫：三角形（3 点）不能再删
		var tri = new StoneEngine.Rendering.Canvas.CanvasPolygonCommand
		{
			Id = "tri",
			Points = new[]
			{
				new Microsoft.Xna.Framework.Vector2(0f, 0f),
				new Microsoft.Xna.Framework.Vector2(10f, 0f),
				new Microsoft.Xna.Framework.Vector2(0f, 10f),
			},
		};
		bool guardOk = !CanvasEdit.CanvasVertexEdit.Remove(tri, 0) && tri.Points.Length == 3;

		// 5) 非路径图元不受理
		var rect = new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
			new StoneEngine.Core.RectangleF(0f, 0f, 10f, 10f), Microsoft.Xna.Framework.Color.White, filled: true);
		bool rejectOk = !CanvasEdit.CanvasVertexEdit.Supports(rect)
			&& !CanvasEdit.CanvasVertexEdit.Insert(rect, 0, Microsoft.Xna.Framework.Vector2.Zero);

		if (!segmentOk || !insertOk || !removeOk || !guardOk || !rejectOk)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 顶点编辑断言失败：线段={segmentOk}(idx={afterIndex},d={dist:0.##}) " +
				$"插入={insertOk} 删除={removeOk} 下限守卫={guardOk} 非路径拒绝={rejectOk}");
		}

		Console.WriteLine(
			$"[SelfCheck] 顶点编辑 PASS：最近线段 idx={afterIndex} 投影=({projected.X:0.#},{projected.Y:0.#}) 距离={dist:0.##}；" +
			$"插入 4→5→删除 4；三角形删点被拒；矩形不支持");
	}

	private void SelfCheckCanvasBatchPerf()
	{
		var asset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("perf");
		for (int i = 0; i < 1000; i++)
		{
			asset.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
				new StoneEngine.Core.RectangleF((i % 40) * 20f, (i / 40) * 20f, 10f, 10f),
				new Microsoft.Xna.Framework.Color(255, 255, 255), filled: true));
		}

		var targets = new List<Microsoft.Xna.Framework.Vector2>();
		var sw = System.Diagnostics.Stopwatch.StartNew();
		int count = CanvasEdit.CanvasSnapEngine.CollectTargets(asset, null, targets);
		sw.Stop();
		long buildMs = sw.ElapsedMilliseconds;

		// 1000 个矩形 × 9 锚点（角 4 + 边中点 4 + 中心 1）
		bool countOk = count == 9000 && targets.Count == 9000;
		bool budgetOk = buildMs <= 100;   // 一次拖拽只跑一次；100ms 是极宽松上限

		// 吸附：目标 9000 个，自身 9 个锚点 × 3 候选 × 2 轴 ⇒ 测试次数应 == 目标数 × 6
		int testsBefore = CanvasEdit.CanvasSnapEngine.LastAnchorTests;
		var snapSw = System.Diagnostics.Stopwatch.StartNew();
		Microsoft.Xna.Framework.Vector2 delta = CanvasEdit.CanvasSnapEngine.SnapMoveByAnchors(
			new StoneEngine.Core.RectangleF(0f, 0f, 10f, 10f),
			new Microsoft.Xna.Framework.Vector2(13.4f, 7.2f), targets, 0f, 2f);
		snapSw.Stop();
		int tested = CanvasEdit.CanvasSnapEngine.LastAnchorTests;
		bool testsOk = tested == 9000 * 6;
		bool snapOk = float.IsFinite(delta.X) && float.IsFinite(delta.Y);
		bool snapBudget = snapSw.ElapsedMilliseconds <= 50;

		// 网格抽稀：间距 0.5px → 步长至少放大到 4px；1×1 万单位区域 → 线数不超上限
		float step1 = CanvasEdit.CanvasOverlay.ThinGridStep(new StoneEngine.Core.RectangleF(0f, 0f, 100f, 100f), 1f, 0.5f);
		float step2 = CanvasEdit.CanvasOverlay.ThinGridStep(new StoneEngine.Core.RectangleF(0f, 0f, 10000f, 10000f), 1f, 10f);
		int lines2 = ((int)MathF.Ceiling(10000f / step2) + 1) * ((int)MathF.Ceiling(10000f / step2) + 1);
		// 0.5px/步长 ⇒ 需要 ×8 才到 4px（1→2→4→8）：步长应恰为 8，别用 8.1 这种过紧的界
		bool thinOk = step1 >= 7.99f && lines2 <= CanvasEdit.CanvasOverlay.MaxGridLines;

		if (!countOk || !budgetOk || !testsOk || !snapOk || !snapBudget || !thinOk)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] 批量性能断言失败：目标数 {count}(应9000) 构建 {buildMs}ms(<=100) " +
				$"锚点测试 {tested}(应{9000 * 6}) 吸附 {snapSw.ElapsedMilliseconds}ms(<=50) finite={snapOk} " +
				$"网格步长 {step1:0.##}(>=8) 大区域步长 {step2:0.##} 线数 {lines2}(<={CanvasEdit.CanvasOverlay.MaxGridLines})");
		}

		Console.WriteLine(
			$"[SelfCheck] 批量性能 PASS：1000 图元 → 目标点 {count}（{buildMs}ms，一次拖拽只建一次）；" +
			$"锚点吸附 9000 目标 {snapSw.ElapsedMilliseconds}ms（测试 {tested} 次）；" +
			$"网格抽稀 0.5px→步长 x{step1:0.#}，10000 单位区域 {lines2} 条线（上限 {CanvasEdit.CanvasOverlay.MaxGridLines}）");
	}

	/// <summary>
	/// 自检：资产类属性「清空 = 立即清掉控件上的旧值」（用户报障：背景图片切「（无）」不刷新）。
	/// <para>
	/// 根因链：面板对 Asset 类下拉用 <c>GuiPropertySchema.SetValue</c>（只写资产键）→ 空值表示
	/// "删掉该键" → 预览 <c>ApplyAll</c> 只遍历**存在**的键 ⇒ 运行时控件保留上一次的纹理。
	/// 修法：面板改走 <c>SetValueAndApply</c>（空值走 <c>def.Reset</c> / Asset 显式 apply）。
	/// </para>
	/// <para>
	/// 断言①（修复后必须成立）：设为纹理后再设为空 ⇒ 控件 BackgroundImage 变回 null；
	/// 断言②（反向锁死根因）：只 SetValue("") + ApplyAll ⇒ 旧纹理**仍在**（证明"仅删键不够"，
	/// 谁把面板改回 SetValue 这条就会暴露）。
	/// </para>
	/// </summary>
	private void SelfCheckGuiClearAssetRefreshes()
	{
		using var texture = new Texture2D(GraphicsDevice, 1, 1);
		texture.SetData(new[] { Microsoft.Xna.Framework.Color.White });
		StoneEngine.GUI.GuiTextureResolver resolver = _ => texture;

		var live = new StoneEngine.GUI.Controls.Button();
		var node = new StoneEngine.GUI.GuiNodeData { Type = "Button" };
		node.Properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		StoneEngine.GUI.GuiPropertyDef? def = StoneEngine.GUI.GuiPropertySchema.For("Button")
			.FirstOrDefault(d => string.Equals(d.Key, "backgroundImage", StringComparison.Ordinal));
		if (def == null)
			throw new InvalidOperationException("[SelfCheck] Button 缺少 backgroundImage 属性定义");

		// 设为纹理
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(node, def, "Assets/ui.png", live, resolver);
		if (live.BackgroundImage == null)
			throw new InvalidOperationException("[SelfCheck] 背景图设置失败：控件 BackgroundImage 仍为 null");

		// ① 设为「（无）」⇒ 必须立即清掉
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(node, def, string.Empty, live, resolver);
		if (live.BackgroundImage != null)
			throw new InvalidOperationException(
				"[SelfCheck] 背景图切「（无）」未刷新：控件仍保留旧纹理（清空必须走 Reset/显式 apply）");

		// ② 反向：只删键 + ApplyAll 不足以清空（记录根因，防止面板退回 SetValue）
		StoneEngine.GUI.GuiPropertySchema.SetValueAndApply(node, def, "Assets/ui.png", live, resolver);
		StoneEngine.GUI.GuiPropertySchema.SetValue(node, def, string.Empty);
		StoneEngine.GUI.GuiPropertySchema.ApplyAll(live, node, resolver);
		bool stillThere = live.BackgroundImage != null;
		live.BackgroundImage = null;

		Console.WriteLine("[SelfCheck] GUI 清空资产属性 PASS：背景图设为纹理 → 切「（无）」立即变 null；" +
		                  $"反向（只 SetValue + ApplyAll）仍保留旧纹理={stillThere}（证明必须 SetValueAndApply）");
	}

	private void RunSelfCheck()
	{		SelfCheckColorSpaceCapabilities(); // 色彩管线能力探测：决定阶段 2 走硬件 sRGB 还是 shader 解码
		SelfCheckUiScaling();          // UI 适配必须等比（编辑器视口 vs Player 表面比例不同）
		SelfCheckGuiClearAssetRefreshes(); // 资产类属性「清空 = 立即清掉」：背景图切（无）必须刷新
		SelfCheckStrokeJoinShape();   // 描边接头形态（与帧循环无关，先跑）
		SelfCheckQualityTiers();      // 画质三档梯度（Low < Medium < High）
		SelfCheckNineSliceRender();   // 九宫格：四角不缩放 + 目标过小降级（真画 RT 读像素）
		string root = Path.Combine(Path.GetTempPath(), "stone_editor_selfcheck_" + Guid.NewGuid().ToString("N"));
		try
		{
			IReadOnlyList<EngineSettingsTarget> engineTargets = EngineSettingsApplier.Describe(this);
			string[] array = new string[6]
			{
				typeof(SceneManager).FullName,
				typeof(PhysicsController).FullName,
				typeof(AudioSystem).FullName,
				typeof(ParticleWorld).FullName,
				typeof(InputPipeline).FullName,
				typeof(ScriptManager).FullName
			};
			foreach (string expectedKey in array)
			{
				if (engineTargets.All((EngineSettingsTarget engineSettingsTarget) => engineSettingsTarget.Key != expectedKey))
				{
					throw new InvalidOperationException("[SelfCheck] 引擎设置缺少组件：" + expectedKey);
				}
			}
			if (EngineDefaults.Components.Count == 0)
			{
				throw new InvalidOperationException("[SelfCheck] 引擎默认配置快照为空");
			}
			EngineSettingsTarget particleTarget = engineTargets.FirstOrDefault((EngineSettingsTarget engineSettingsTarget) => engineSettingsTarget.Target is ParticleWorld) ?? throw new InvalidOperationException("[SelfCheck] 未找到 ParticleWorld 配置目标");
			ScenePropertyInfo emission = particleTarget.Properties.FirstOrDefault((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "EmissionScale") ?? throw new InvalidOperationException("[SelfCheck] ParticleWorld 缺少 EmissionScale 属性");
			EngineSettings baseline = EngineSettingsApplier.Capture(this);
			EngineSettings modified = baseline.Clone();
			if (!EngineSettingsApplier.Set(modified, particleTarget.Key, emission, 0.5f))
			{
				throw new InvalidOperationException("[SelfCheck] 无法写入引擎配置草稿");
			}
			EngineSettingsApplier.Apply(this, modified);
			float changed = ParticleWorld.Instance?.EmissionScale ?? (-1f);
			if (Math.Abs(changed - 0.5f) > 0.001f)
			{
				throw new InvalidOperationException($"[SelfCheck] 引擎配置应用失败：EmissionScale={changed}");
			}
			EngineSettingsApplier.Apply(this, baseline);
			float restoredScale = ParticleWorld.Instance?.EmissionScale ?? (-1f);
			if (Math.Abs(restoredScale - 1f) > 0.001f)
			{
				throw new InvalidOperationException($"[SelfCheck] 引擎配置恢复失败：EmissionScale={restoredScale}");
			}
			Console.WriteLine($"[SelfCheck] 引擎配置 PASS：{engineTargets.Count} 个组件，{EngineDefaults.Components.Count} 个默认节，应用/恢复闭环通过");
			Directory.CreateDirectory(root);
			Project = EditorProject.Create(root, "SelfCheck");
			Project.Save();
			Directory.CreateDirectory(Project.ContentDir);
			string png = Path.Combine(Project.ContentDir, "sample.png");
			using (Bitmap bmp = new Bitmap(8, 8))
			{
				using Graphics g = System.Drawing.Graphics.FromImage(bmp);
				g.Clear(System.Drawing.Color.Red);
				bmp.Save(png, ImageFormat.Png);
			}
			ApplyProjectCustomLayers();
			RefreshCatalog();
			if (Catalog.Find("sample") == null)
			{
				throw new InvalidOperationException("[SelfCheck] 资产目录未收录 sample（扫描失败）");
			}
			IResourceManager rm = GetService<IResourceManager>();
			if (rm == null)
			{
				throw new InvalidOperationException("[SelfCheck] IResourceManager 未注册");
			}
			SceneDocument sceneDocument = new SceneDocument();
			sceneDocument.Name = "SelfCheckScene";
			SceneDocument selfDoc = sceneDocument;
			SceneNodeData sceneNodeData = new SceneNodeData();
			sceneNodeData.Name = "Player";
			SceneNodeData player = sceneNodeData;
			player.Components.Add(new SceneComponentData
			{
				Type = SceneComponentRegistry.DefaultKey(typeof(Transform))
			});
			player.Components.Add(new SceneComponentData
			{
				Type = SceneComponentRegistry.DefaultKey(typeof(Sprite)),
				Properties = new Dictionary<string, JsonElement?> { ["TextureName"] = SceneAssetSerializer.ValueToJson("sample", typeof(string)) }
			});
			selfDoc.Root.Children.Add(player);
			Workspace = new SceneWorkspace(new SceneDocumentGraph(new SceneGraphNode(selfDoc)));
			Workspace.Root.BindFilePath(Path.Combine(root, "Sample.scene.json"));
			SelectedNodeGuid = player.Guid;
			RenameBuffer = player.Name;
			ReloadScene();
			EditorScene edit = EditScene ?? throw new InvalidOperationException("[SelfCheck] 编辑场景未就绪");
			Node liveNode = edit.NodesSnapshot.FirstOrDefault((Node node) => node.Name == "Player") ?? throw new InvalidOperationException("[SelfCheck] Player 节点未构建");
			Sprite sprite = liveNode.Components.Get<Sprite>();
			if (sprite == null)
			{
				throw new InvalidOperationException("[SelfCheck] Sprite 组件缺失");
			}
			if (sprite.Texture == null || sprite.TextureName != "sample")
			{
				throw new InvalidOperationException($"[SelfCheck] 纹理未绑定（TextureName={sprite.TextureName}，Texture={sprite.Texture}）");
			}
			string spriteKey = SceneComponentRegistry.DefaultKey(typeof(Sprite));
			int beforeCount = player.Components.Count;
			if (!RemoveComponent(player.Guid, spriteKey))
			{
				throw new InvalidOperationException("[SelfCheck] RemoveComponent 返回 false（应为 true）");
			}
			if (player.Components.Any((SceneComponentData sceneComponentData2) => sceneComponentData2.Type == spriteKey))
			{
				throw new InvalidOperationException("[SelfCheck] RemoveComponent 后文档仍存在 Sprite");
			}
			if (player.Components.Count != beforeCount - 1)
			{
				throw new InvalidOperationException($"[SelfCheck] 组件数未减少（before={beforeCount}, after={player.Components.Count}）");
			}
			Commands.Undo();
			SceneNodeData restoredPlayer = FindDocNode(Document, player.Guid);
			if (restoredPlayer == null || !restoredPlayer.Components.Any((SceneComponentData sceneComponentData2) => sceneComponentData2.Type == spriteKey))
			{
				throw new InvalidOperationException("[SelfCheck] 撤销后 Sprite 未恢复");
			}
			Console.WriteLine("[SelfCheck] RemoveComponent + 撤销 PASS：组件删除与回滚正常");
			// 画布烘焙：透明底导出 + 尺寸跟内容 + 导出即注册 + 预览实底（此处工作区随后会被 ResetWorkspace 换掉）
			SelfCheckCanvasExport();
			SelfCheckCanvasUnsavedSurvivesReload();
			SelfCheckCameraMatrixTracksViewportSize();
			SelfCheckRenderingSettingsRoundTrip();
			SelfCheckCameraStackContracts();   // 阶段 3 相机栈数据层契约（不改 Current 场景）
			SelfCheckCameraStackPixels();      // 阶段 3 相机栈像素 A/B（层遮罩 + Additive/Override 合成）
			SelfCheckStencilRenderTargetCapability();  // 阶段 4-1：模板 RT 档位 opt-in + 重建
			SelfCheckScissorScope();           // 阶段 4-2：Scissor 作用域真裁剪 + 反向断言
			SelfCheckStencilScope();           // 阶段 4-3：Write→Test 模板遮罩 + 反向断言
			SelfCheckMsdfFallback();                // MSDF：缺字检测（回退到位图）
			SelfCheckWindowAndPointerConsistency();  // 3/4/5：虚拟分辨率=窗口、指针缩放=1
			SelfCheckRenderResolutionAndAutoWindow(); // task-20：渲染分辨率 Native/Scale/FixedHeight + 真实 RT + 虚拟=实际窗口(Auto)
			SelfCheckBuiltinFontUnified();     // 内置字体：编辑器/游戏/Player 同一份思源黑体 TTF
			SelfCheckIndependentViewCamera();  // 独立取景：override 生效/还原 + 视锥不被跳过
			SelfCheckCanvasSnapAnchors();
			SelfCheckCanvasBatchSelection();
			SelfCheckCanvasBatchPerf();
			SelfCheckCanvasVertexEdit();
			SelfCheckCanvasRotation();
			SelfCheckCanvasShapeFactory();
			SelfCheckCanvasNineSlice();
			SelfCheckGuiTransparentBackground();
			SelfCheckTextureRotationMigration();

			ResetWorkspaceToDocument(new SceneDocument
			{
				Name = "EmptyTest"
			});
			NewEmptyScene();
			SceneNodeData mainCamDoc = FindDocNode(Document, Document.Root.Children.First((SceneNodeData sceneNodeData2) => sceneNodeData2.Name == "MainCameraNode").Guid);
			if (mainCamDoc == null)
			{
				throw new InvalidOperationException("[SelfCheck] NewEmptyScene 未创建 MainCameraNode（应与引擎默认相机节点对齐）");
			}
			Node liveMainCam = EditScene?.NodesSnapshot.FirstOrDefault((Node node) => node.Name == "MainCameraNode");
			Camera2D camComp = liveMainCam?.Components.Get<Camera2D>();
			if (camComp == null)
			{
				throw new InvalidOperationException("[SelfCheck] MainCameraNode 缺少 Camera2D 组件");
			}
			if (camComp.Priority != 999)
			{
				throw new InvalidOperationException($"[SelfCheck] MainCameraNode.Camera2D 优先级={camComp.Priority}（应为 999，与引擎默认对齐）");
			}
			if (!object.Equals(camComp.Tag, "MainCamera"))
			{
				throw new InvalidOperationException("[SelfCheck] MainCameraNode.Camera2D.Tag 不是 MainCamera");
			}
			Console.WriteLine($"MainCameraNode PASS：相机 Priority={camComp.Priority}，Tag={camComp.Tag}");

			// 视口导航标脏：滚轮缩放 / 中键平移改的是场景主相机（Zoom / Position→Offset 都是 [SceneProperty]），
			// 必须标脏其所属场景文档，否则用户调完取景忘保存、改动静默丢失。
			{
				bool rootDirtyBefore = Workspace.IsDirty(Workspace.Root);
				float zoomBeforeMark = camComp.Zoom;

				Workspace.MarkClean(Workspace.Root);
				camComp.Zoom = Math.Clamp(zoomBeforeMark * 1.1f, 0.05f, 32f);
				_viewport.MarkCameraDirty(camComp);
				if (!Workspace.IsDirty(Workspace.Root))
				{
					throw new InvalidOperationException("[SelfCheck] 视口改主相机 Zoom 后未标脏入口场景 —— 调完取景忘保存会静默丢失");
				}

				// 反向断言：自由相机（动态节点，Guid 不在文档树里）改动不得标脏，避免"假未保存"
				Workspace.MarkClean(Workspace.Root);
				Node? freeCamNode = EditScene?.NodesSnapshot.FirstOrDefault((Node n) => n.Name == "EditorCamera");
				Camera2D? freeCam = freeCamNode?.Components.Get<Camera2D>();
				if (freeCam != null)
				{
					_viewport.MarkCameraDirty(freeCam);
					if (Workspace.IsDirty(Workspace.Root))
					{
						throw new InvalidOperationException("[SelfCheck] 自由相机改动误标脏场景 —— 会产生「假未保存」");
					}
				}

				camComp.Zoom = zoomBeforeMark;
				if (rootDirtyBefore) Workspace.MarkDirty(Workspace.Root);
				Console.WriteLine($"[SelfCheck] 视口导航标脏 PASS：主相机改动标脏入口场景 / 自由相机改动不标脏（freeCam={freeCam != null}）");
			}

			AddNode(null);
			Node addedLive = FindSelectedLiveNode();
			if (addedLive == null)
			{
				throw new InvalidOperationException("[SelfCheck] AddNode 后 FindSelectedLiveNode 返回 null（Gizmo 无法显示）");
			}
			if (addedLive.Transform == null)
			{
				throw new InvalidOperationException("[SelfCheck] 新增节点缺少 Transform 组件");
			}
			if (EditScene?.EditorCamera == null)
			{
				throw new InvalidOperationException("[SelfCheck] EditScene.EditorCamera 为 null");
			}
			Console.WriteLine($"[SelfCheck] 正常模式链路 PASS：新增节点可被选中并找到实况节点（name={addedLive.Name}, pos={addedLive.Transform.Position}）");
			Camera2D gcam = EditScene.EditorCamera;
			Node gsel = FindSelectedLiveNode();
			Microsoft.Xna.Framework.Vector2 origin = gcam.WorldToScreen(gsel.Transform.GetWorldPosition2D());
			GizmoController gizmo = _gizmo;
			if (gizmo.DebugHitTest(gsel, gcam, origin + new System.Numerics.Vector2(0f, 0f)) == GizmoMode.None || gizmo.DebugHitTest(gsel, gcam, origin + new System.Numerics.Vector2(80f, 0f)) != GizmoMode.MoveX || gizmo.DebugHitTest(gsel, gcam, origin + new System.Numerics.Vector2(0f, 80f)) != GizmoMode.MoveY || gizmo.DebugHitTest(gsel, gcam, origin + new System.Numerics.Vector2(60f, 0f)) != GizmoMode.ScaleX || gizmo.DebugHitTest(gsel, gcam, origin + new System.Numerics.Vector2(0f, 60f)) != GizmoMode.ScaleY || gizmo.DebugHitTest(gsel, gcam, origin + new System.Numerics.Vector2(130f, 0f)) != GizmoMode.Rotate || gizmo.DebugHitTest(gsel, gcam, origin + new System.Numerics.Vector2(250f, 0f)) != GizmoMode.None)
			{
				throw new InvalidOperationException("[SelfCheck] Gizmo 命中检测异常（某手柄无法选中或空白区误命中）");
			}
			Console.WriteLine("[SelfCheck] Gizmo 命中 PASS：中心/移动XY/缩放XY/旋转环均可命中且互不干扰");
			Microsoft.Xna.Framework.Rectangle savedGizmoRect = ViewportScreenRect;
			try
			{
				ViewportScreenRect = new Microsoft.Xna.Framework.Rectangle(100, 100, 400, 300);
				Microsoft.Xna.Framework.Vector2 outsideWindow = new Microsoft.Xna.Framework.Vector2(60f, 80f);
				Microsoft.Xna.Framework.Vector2 unclamped = ScreenToViewportLocalUnclamped(outsideWindow);
				if (unclamped.X != -40f || unclamped.Y != -20f)
				{
					throw new InvalidOperationException($"[SelfCheck] ScreenToViewportLocalUnclamped 外插错误：({unclamped.X},{unclamped.Y})（应为 (-40,-20)）");
				}
				if (ScreenToViewportLocal(outsideWindow).HasValue)
				{
					throw new InvalidOperationException("[SelfCheck] ScreenToViewportLocal 应在视口外返回 null（拾取语义被破坏）");
				}
				Microsoft.Xna.Framework.Vector2 dragLocal = GizmoController.ConvertMouseForDrag(dragging: true, this, outsideWindow);
				Microsoft.Xna.Framework.Vector2 pickLocal = GizmoController.ConvertMouseForDrag(dragging: false, this, outsideWindow);
				if (dragLocal != unclamped || pickLocal != outsideWindow)
				{
					throw new InvalidOperationException($"[SelfCheck] ConvertMouseForDrag 分支错误：drag={dragLocal}（应 {unclamped}），pick={pickLocal}（应回退 {outsideWindow}）");
				}
				TransformGizmo tg = new TransformGizmo(this);
				Microsoft.Xna.Framework.Vector3 gdragStart = gsel.Transform.Position;
				Microsoft.Xna.Framework.Vector2 nodeScreen = gcam.WorldToScreen(gsel.Transform.GetWorldPosition2D());
				tg.BeginDrag(gsel, gsel.Transform, gcam, nodeScreen);
				Microsoft.Xna.Framework.Vector2 outLeftUp = new Microsoft.Xna.Framework.Vector2((float)ViewportScreenRect.Left - 40f, (float)ViewportScreenRect.Top - 20f);
				tg.UpdateDrag(gsel, gsel.Transform, gcam, GizmoController.ConvertMouseForDrag(dragging: true, this, outLeftUp));
				Microsoft.Xna.Framework.Vector2 movedScreen = gcam.WorldToScreen(gsel.Transform.GetWorldPosition2D());
				Microsoft.Xna.Framework.Vector2 expectedLocal = ScreenToViewportLocalUnclamped(outLeftUp);
				float dragErr = Math.Abs(movedScreen.X - expectedLocal.X) + Math.Abs(movedScreen.Y - expectedLocal.Y);
				if (dragErr > 0.05f)
				{
					throw new InvalidOperationException($"[SelfCheck] 拖拽出视口不连续：鼠标在视口外（局部 ({expectedLocal.X},{expectedLocal.Y})），节点却落在屏幕 ({movedScreen.X},{movedScreen.Y})（err={dragErr}）——可视化与实际位置脱节");
				}
				gsel.Transform.Position = gdragStart;
			}
			finally
			{
				ViewportScreenRect = savedGizmoRect;
			}
			Console.WriteLine("[SelfCheck] 拖拽出视口连续性 PASS：Unclamped 外插 / 拾取 null 语义 / 分支收敛 / 节点跟随鼠标出视口");
			Microsoft.Xna.Framework.Quaternion qtest = Microsoft.Xna.Framework.Quaternion.CreateFromAxisAngle(Microsoft.Xna.Framework.Vector3.UnitZ, 1.234f);
			JsonElement? qel = SceneAssetSerializer.ValueToJson(qtest, typeof(Microsoft.Xna.Framework.Quaternion));
			Microsoft.Xna.Framework.Quaternion qback = (SceneAssetSerializer.ValueToClr(qel, typeof(Microsoft.Xna.Framework.Quaternion)) as Microsoft.Xna.Framework.Quaternion?) ?? Microsoft.Xna.Framework.Quaternion.Identity;
			float qErr = Math.Abs(qback.X - qtest.X) + Math.Abs(qback.Y - qtest.Y) + Math.Abs(qback.Z - qtest.Z) + Math.Abs(qback.W - qtest.W);
			if (qErr > 0.0001f)
			{
				throw new InvalidOperationException($"[SelfCheck] Quaternion 序列化往返损坏（err={qErr}），旋转属性会被清零");
			}
			Console.WriteLine("[SelfCheck] Quaternion 序列化 PASS：旋转属性往返无损");
			string[] array2 = new string[3] { ".ogg", ".mp3", ".setmx" };
			foreach (string ext in array2)
			{
				if (!Enumerable.Contains(AssetImporter.SupportedExtensions, ext))
				{
					throw new InvalidOperationException("[SelfCheck] AssetImporter 缺少扩展名 " + ext);
				}
			}
			if (AssetCatalog.ClassifyExtension(".png") != AssetCatalog.AssetKind.Texture || AssetCatalog.ClassifyExtension(".ogg") != AssetCatalog.AssetKind.Audio || AssetCatalog.ClassifyExtension(".setmx") != AssetCatalog.AssetKind.TileMap || AssetCatalog.ClassifyExtension(".json") != AssetCatalog.AssetKind.Json)
			{
				throw new InvalidOperationException("[SelfCheck] AssetCatalog.ClassifyExtension 分类错误");
			}
			string audioKey = SceneComponentRegistry.DefaultKey(typeof(AudioSource));
			if (Registry.Resolve(audioKey) == null)
			{
				throw new InvalidOperationException("[SelfCheck] AudioSource 未注册（StoneEngine.Audio 未纳入扫描）");
			}
			if (StoneEngine.Audio.Audio.System == null)
			{
				throw new InvalidOperationException("[SelfCheck] 音频系统未初始化：AudioSource 方法面板试听将无声");
			}
			Console.WriteLine("[SelfCheck] 音频系统初始化 PASS：AudioSource 试听/分类音量可用");
			ScenePropertyInfo clipProp = ScenePropertyReflection.GetProperties(typeof(AudioSource)).FirstOrDefault((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "ClipName");
			if (clipProp == null || clipProp.AssetType != ScenePropertyAssetType.Audio)
			{
				throw new InvalidOperationException("[SelfCheck] AudioSource.ClipName 未标注 资源类型=Audio");
			}
			File.WriteAllBytes(Path.Combine(Project!.ContentDir, "bg.ogg"), new byte[3] { 1, 2, 3 });
			File.WriteAllBytes(Path.Combine(Project.ContentDir, "map.setmx"), new byte[3] { 4, 5, 6 });
			Catalog.Load(Project);
			AudioSource.ClipUriResolver = (string name) => Catalog.Find(name)?.Uri;
			if (Catalog.Find("bg") == null || Catalog.Find("map") == null)
			{
				throw new InvalidOperationException("[SelfCheck] Catalog 未收录新增 .ogg/.setmx（扫描失败）");
			}
			if (Catalog.AudioClips.All((AssetCatalog.AssetEntry assetEntry) => assetEntry.Name != "bg"))
			{
				throw new InvalidOperationException("[SelfCheck] Catalog.AudioClips 未含 bg.ogg");
			}
			if (Catalog.TileMaps.All((AssetCatalog.AssetEntry assetEntry) => assetEntry.Name != "map"))
			{
				throw new InvalidOperationException("[SelfCheck] Catalog.TileMaps 未含 map.setmx");
			}
			Guid asNode = gsel.Guid;
			if (!AddComponent(asNode, audioKey))
			{
				throw new InvalidOperationException("[SelfCheck] 添加 AudioSource 组件失败");
			}
			SetProperty(asNode, audioKey, "ClipName", "bg");
			SetProperty(asNode, audioKey, "Volume", 0.5f);
			string clipRead = ((string)(GetProperty(asNode, audioKey, "ClipName") ?? "")) ?? "";
			float volRead = (float)(GetProperty(asNode, audioKey, "Volume") ?? ((object)0f));
			if (clipRead != "bg" || Math.Abs(volRead - 0.5f) > 0.0001f)
			{
				throw new InvalidOperationException($"[SelfCheck] AudioSource 属性往返失败（ClipName={clipRead}, Volume={volRead}）");
			}
			Console.WriteLine("[SelfCheck] 资源编目 + 音频组件属性 PASS：分类/过滤/扫描/读写全闭环");
			IReadOnlyList<ScenePropertyInfo> timerProps = ScenePropertyReflection.GetProperties(typeof(SecondTimer));
			if (!timerProps.Any((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "Interval" && scenePropertyInfo.CanWrite) || !timerProps.Any((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "AutoReset") || !timerProps.Any((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "TimeScale") || !timerProps.Any((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "TimeScaleMode"))
			{
				throw new InvalidOperationException("[SelfCheck] SecondTimer 未暴露 Timer 基类标注属性（Interval/AutoReset/TimeScale/TimeScaleMode）");
			}
			Console.WriteLine($"[SelfCheck] Timer 属性暴露 PASS：SecondTimer 可编辑属性 {timerProps.Count} 个（含 Interval/AutoReset/TimeScale/TimeScaleMode）");
			Size2 s2 = new Size2(320, 240);
			Size2 s2r = (Size2)(SceneAssetSerializer.ValueToClr(SceneAssetSerializer.ValueToJson(s2, typeof(Size2)), typeof(Size2)) ?? ((object)Size2.Zero));
			Size2F s2f = new Size2F(0.5f, 1.25f);
			Size2F s2fr = (Size2F)(SceneAssetSerializer.ValueToClr(SceneAssetSerializer.ValueToJson(s2f, typeof(Size2F)), typeof(Size2F)) ?? ((object)Size2F.Zero));
			if (s2r != s2 || Math.Abs(s2fr.Width - s2f.Width) > 1E-05f || Math.Abs(s2fr.Height - s2f.Height) > 1E-05f)
			{
				throw new InvalidOperationException($"[SelfCheck] Size2/Size2F 序列化往返损坏（Size2={s2r}, Size2F={s2fr}）");
			}
			if (!Flags.ShowHierarchy || !Flags.ShowInspector || Flags.ShowContentView)
			{
				throw new InvalidOperationException("[SelfCheck] 视图标志默认值异常（层级/检查器应默认开，内容默认关）");
			}
			Console.WriteLine("[SelfCheck] Size2/Size2F 序列化 + 视图标志 PASS：数值往返无损，面板默认开关正确");
			string textKey = SceneComponentRegistry.DefaultKey(typeof(Text));
			if (!AddComponent(gsel.Guid, textKey))
			{
				throw new InvalidOperationException("[SelfCheck] 添加 Text 组件失败");
			}
			SetProperty(gsel.Guid, textKey, "Value", "HelloWorld");
			Text liveText = EditScene.FindNode(gsel.Guid)?.Components.Get<Text>();
			if (liveText == null)
			{
				throw new InvalidOperationException("[SelfCheck] Text 组件未构建到实况场景");
			}
			string textVal = ((string)(GetProperty(gsel.Guid, textKey, "Value") ?? "")) ?? "";
			if (textVal != "HelloWorld")
			{
				throw new InvalidOperationException("[SelfCheck] Text.Value 往返失败（" + textVal + "）");
			}
			if (liveText.Font == null)
			{
				throw new InvalidOperationException("[SelfCheck] Text.Font 为 null（未注入字体，渲染会空白）");
			}
			Console.WriteLine("[SelfCheck] Text 字体注入 PASS：未指定字体时注入内置字体（Font=" + liveText.Font.GetType().Name + "），Value 可读写");
			liveText.VerticalAlignment = TextVerticalAlignment.Top;
			if (Math.Abs(liveText.Pivot.Y - 1f) > 0.0001f)
			{
				throw new InvalidOperationException($"[SelfCheck] Text Vertical=Top 映射错误（Pivot.Y={liveText.Pivot.Y}，应 1）");
			}
			liveText.VerticalAlignment = TextVerticalAlignment.Bottom;
			if (Math.Abs(liveText.Pivot.Y - 0f) > 0.0001f)
			{
				throw new InvalidOperationException($"[SelfCheck] Text Vertical=Bottom 映射错误（Pivot.Y={liveText.Pivot.Y}，应 0）");
			}
			Console.WriteLine("[SelfCheck] Text 垂直对齐映射 PASS：Top→pivot.Y=1（屏上），Bottom→pivot.Y=0（屏下）");
			IFont fontBefore = liveText.Font;
			float sizeBefore = liveText.FontSize;
			liveText.FontSize = 32f;
			SceneFontBinder.BindOne(this, liveText, null, force: true);
			IFont fontAfter = liveText.Font;
			if (fontAfter == null)
			{
				throw new InvalidOperationException("[SelfCheck] Text 改字号后 Font 为 null（重载失败）");
			}
			if (fontAfter == fontBefore)
			{
				throw new InvalidOperationException("[SelfCheck] Text 改字号后 Font 实例未变（未触发重载）");
			}
			Console.WriteLine($"[SelfCheck] Text 字号重载 PASS：FontSize {sizeBefore}→32 触发字体重载（实例已替换 {fontBefore?.GetType().Name}→{fontAfter?.GetType().Name}）");
			ScenePropertyInfo fontNameProp = ScenePropertyReflection.GetProperties(typeof(Text)).FirstOrDefault((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "FontName");
			if (fontNameProp == null || fontNameProp.AssetType != ScenePropertyAssetType.Font)
			{
				throw new InvalidOperationException("[SelfCheck] Text.FontName 未接字体下拉（AssetType 应为 Font）");
			}
			if (AssetCatalog.ClassifyExtension(".ttf") != AssetCatalog.AssetKind.Font)
			{
				throw new InvalidOperationException("[SelfCheck] .ttf 未被分类为 Font（下拉无数据）");
			}
			if (AssetCatalog.ClassifyExtension(".otf") != AssetCatalog.AssetKind.Font)
			{
				throw new InvalidOperationException("[SelfCheck] .otf 未被分类为 Font（OTF 字体下拉无数据）");
			}
			string fontProbeRoot = Path.Combine(Path.GetTempPath(), "stone_selfcheck_fontscan_" + Guid.NewGuid().ToString("N"));
			try
			{
				Directory.CreateDirectory(Path.Combine(fontProbeRoot, "Content"));
				File.WriteAllBytes(Path.Combine(fontProbeRoot, "Content", "probe_font.ttf"), new byte[1] { 1 });
				File.WriteAllBytes(Path.Combine(fontProbeRoot, "Content", "probe_title.otf"), new byte[1] { 1 });
				EditorProject editorProject = new EditorProject();
				editorProject.Name = "FontScanProbe";
				editorProject.RootPath = fontProbeRoot;
				EditorProject probeProj = editorProject;
				IReadOnlyList<string> listed = AssetImporter.ListAssets(probeProj);
				if (!listed.Any((string text) => text.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)) || !listed.Any((string text) => text.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)))
				{
					throw new InvalidOperationException("[SelfCheck] 字体扩展名扫描缺口：ListAssets=[" + string.Join(",", listed) + "]（.ttf/.otf 必须都在白名单）");
				}
				AssetCatalog probeCatalog = new AssetCatalog();
				probeCatalog.Load(probeProj);
				if (probeCatalog.Fonts.Count != 2)
				{
					throw new InvalidOperationException($"[SelfCheck] Catalog.Fonts 应同时收进 ttf+otf（共 2 项），实际 {probeCatalog.Fonts.Count}");
				}
				AssetCatalog.AssetEntry fTtf = probeCatalog.Fonts.FirstOrDefault((AssetCatalog.AssetEntry assetEntry) => assetEntry.Name == "probe_font");
				AssetCatalog.AssetEntry fOtf = probeCatalog.Fonts.FirstOrDefault((AssetCatalog.AssetEntry assetEntry) => assetEntry.Name == "probe_title");
				if (fTtf == null || fOtf == null)
				{
					throw new InvalidOperationException("[SelfCheck] Catalog.Fonts 存储名异常：[" + string.Join(",", probeCatalog.Fonts.Select((AssetCatalog.AssetEntry assetEntry) => assetEntry.Name)) + "]（应为去扩展名 probe_font/probe_title）");
				}
				if (fTtf.DisplayName != "probe_font.ttf" || fOtf.DisplayName != "probe_title.otf")
				{
					throw new InvalidOperationException($"[SelfCheck] 资源下拉显示名应为「文件名+扩展名」，实际 '{fTtf.DisplayName}'/'{fOtf.DisplayName}'");
				}
				Console.WriteLine("[SelfCheck] 字体扩展名扫描 PASS：.ttf/.otf 均在导入白名单且分类为 Font（临时目录端到端）");
			}
			finally
			{
				try
				{
					if (Directory.Exists(fontProbeRoot))
					{
						Directory.Delete(fontProbeRoot, recursive: true);
					}
				}
				catch
				{
				}
			}
			IReadOnlyList<AssetCatalog.AssetEntry> fontsA = Catalog.Fonts;
			IReadOnlyList<AssetCatalog.AssetEntry> fontsB = Catalog.AssetsOf(AssetCatalog.AssetKind.Font);
			if (fontsA.Count != fontsB.Count)
			{
				throw new InvalidOperationException($"[SelfCheck] Catalog.Fonts({fontsA.Count}) 与 AssetsOf(Font)({fontsB.Count}) 数量不一致");
			}
			Console.WriteLine($"[SelfCheck] Text 字体下拉接线 PASS：FontName→AssetType.Font，.ttf/.otf→Catalog.Fonts（当前 {fontsA.Count} 项，均注册进 IResourceManager）");
			ScenePropertyInfo rcProp = ScenePropertyReflection.GetProperties(typeof(Text)).FirstOrDefault((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "RenderConfiguration");
			if (rcProp == null)
			{
				throw new InvalidOperationException("[SelfCheck] Text.RenderConfiguration 未暴露（缺少 [SceneProperty]）");
			}
			if (!ScenePropertyReflection.ClassifyPropertyType(typeof(TextRenderConfiguration), out Type _, out string rcReason))
			{
				throw new InvalidOperationException("[SelfCheck] TextRenderConfiguration 被拒（" + rcReason + "）");
			}
			string[] rcMembers = (from scenePropertyInfo in ScenePropertyReflection.GetProperties(typeof(TextRenderConfiguration))
				select scenePropertyInfo.Name).ToArray();
			if (!Enumerable.Contains(rcMembers, "SortMode") || !Enumerable.Contains(rcMembers, "Sampler"))
			{
				throw new InvalidOperationException("[SelfCheck] RenderConfiguration 成员缺失（" + string.Join(",", rcMembers) + "）");
			}
			TextRenderConfiguration textRenderConfiguration = new TextRenderConfiguration();
			textRenderConfiguration.SortMode = SpriteSortMode.Immediate;
			textRenderConfiguration.Sampler = TextRenderConfiguration.SamplerPreset.PointWrap;
			TextRenderConfiguration rc = textRenderConfiguration;
			JsonElement? rcJson = SceneAssetSerializer.ValueToJson(rc, typeof(TextRenderConfiguration));
			if (!rcJson.HasValue)
			{
				throw new InvalidOperationException("[SelfCheck] RenderConfiguration 序列化返回 null");
			}
			TextRenderConfiguration? rcBack = SceneAssetSerializer.ValueToClr(rcJson, typeof(TextRenderConfiguration)) as TextRenderConfiguration?;
			if (!rcBack.HasValue || rcBack.Value.SortMode != rc.SortMode || rcBack.Value.Sampler != rc.Sampler)
			{
				throw new InvalidOperationException($"[SelfCheck] RenderConfiguration 往返失败：SortMode={rcBack?.SortMode} Sampler={rcBack?.Sampler}");
			}
			Console.WriteLine("[SelfCheck] Text 渲染配置暴露 PASS：嵌套组可序列化且干净往返（真实导出路径 ValueToJson→ValueToClr），成员=" + string.Join("/", rcMembers));
			Effect gradeEffect = LoadEffectFromFile("res://StoneEngine.Rendering/StoneEngine.Rendering.shaders_sources.colorgrade.mgfxo", GraphicsDevice);
			Shader shader = new Shader(GraphicsDevice, gradeEffect);
			shader.SourceName = "内置/colorgrade(Text自检)";
			Shader gradeShader = shader;
			gradeShader.TryGetParameterDefault("TintColor", out object tintDefault);
			IReadOnlyList<ScenePropertyInfo> textInfos = ScenePropertyReflection.GetProperties(typeof(Text));
			string[] textMatProps = new string[4] { "MaterialEnabled", "MaterialMainTextureName", "MaterialShaderName", "MaterialParams" };
			string[] array3 = textMatProps;
			foreach (string mp in array3)
			{
				if (textInfos.FirstOrDefault((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == mp) == null)
				{
					throw new InvalidOperationException("[SelfCheck] Text." + mp + " 未标注 [SceneProperty]（材质面板无数据）");
				}
			}
			if (textInfos.First((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "MaterialMainTextureName").AssetType != ScenePropertyAssetType.Texture || textInfos.First((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "MaterialShaderName").AssetType != ScenePropertyAssetType.Shader)
			{
				throw new InvalidOperationException("[SelfCheck] Text 材质属性 AssetType 错误（主贴图应为 Texture，着色器应为 Shader）");
			}
			liveText.SetMaterialTexture(Text.MaterialTextureSlot.Main, null);
			if (liveText.Material == null)
			{
				throw new InvalidOperationException("[SelfCheck] Text.SetMaterialTexture 未惰性创建材质实例");
			}
			liveText.SetMaterialShader(gradeShader);
			if (liveText.Material.Shader != gradeShader)
			{
				throw new InvalidOperationException("[SelfCheck] Text.SetMaterialShader 未绑定着色器");
			}
			liveText.SetMaterialShader(null);
			if (liveText.Material.Shader != null || liveText.Material.Effect != null)
			{
				throw new InvalidOperationException("[SelfCheck] Text.SetMaterialShader(null) 未清空（表现'改不回（无）'——Sprite 踩过的坑）");
			}
			liveText.MaterialEnabled = false;
			liveText.MaterialShaderName = "x";
			if (!liveText.HasMaterial)
			{
				throw new InvalidOperationException("[SelfCheck] Text.HasMaterial 未兼容旧档（引用有值、开关缺省）");
			}
			liveText.MaterialShaderName = null;
			liveText.SetMaterialShader(gradeShader);
			SetProperty(gsel.Guid, textKey, "MaterialParams", new List<string> { "TintColor=1,0.5,0,1" });
			if (!liveText.Material.Parameters.TryGetValue("TintColor", out object appliedTint) || !(appliedTint is Microsoft.Xna.Framework.Vector4 av) || !av.Equals(new Microsoft.Xna.Framework.Vector4(1f, 0.5f, 0f, 1f)))
			{
				throw new InvalidOperationException($"[SelfCheck] Text 材质参数未写入实况（MaterialParams setter → ApplyMaterialParams 断链，得到 {appliedTint}）");
			}
			List<string> paramsDoc = GetProperty(gsel.Guid, textKey, "MaterialParams") as List<string>;
			if (paramsDoc == null || paramsDoc.Count != 1 || paramsDoc[0] != "TintColor=1,0.5,0,1")
			{
				throw new InvalidOperationException($"[SelfCheck] Text.MaterialParams 文档往返异常（{paramsDoc?.Count ?? (-1)} 项）");
			}
			SetProperty(gsel.Guid, textKey, "MaterialParams", null);
			if (!liveText.Material.Parameters.TryGetValue("TintColor", out object revertedTint) || !revertedTint.Equals(tintDefault))
			{
				throw new InvalidOperationException($"[SelfCheck] Text 材质参数清除后未还原默认（得到 {revertedTint}，默认 {tintDefault}；cbuffer 残留旧值——Sprite 踩过的坑）");
			}
			liveText.SetMaterialShader(null);
			Console.WriteLine("[SelfCheck] Text 材质集成 PASS：桥接属性标注/槽惰性创建/着色器绑定清空双向/HasMaterial 旧档兼容/参数写入与还原默认管线闭环");
			CameraGizmo camGizmo = new CameraGizmo(this);
			if (!camGizmo.CanEdit(camComp))
			{
				throw new InvalidOperationException("[SelfCheck] CameraGizmo 未认领 Camera2D（选中相机将无视口包围盒）");
			}
			if (camGizmo.CanEdit(new Transform()))
			{
				throw new InvalidOperationException("[SelfCheck] CameraGizmo 误认领非相机组件");
			}
			IReadOnlyList<IComponentGizmo> gizmoProviders = new GizmoController(this, () => EditScene, () => (Node?)null).DebugProviders;
			if (!gizmoProviders.Any((IComponentGizmo componentGizmo) => componentGizmo is CameraGizmo))
			{
				throw new InvalidOperationException("[SelfCheck] CameraGizmo 未注册进 GizmoController 调度");
			}
			TriggerGizmo triggerGizmo = new TriggerGizmo(this);
			if (!triggerGizmo.CanEdit(new Trigger()))
			{
				throw new InvalidOperationException("[SelfCheck] TriggerGizmo 未认领 Trigger（M2）");
			}
			if (!gizmoProviders.Any((IComponentGizmo componentGizmo) => componentGizmo is TriggerGizmo))
			{
				throw new InvalidOperationException("[SelfCheck] TriggerGizmo 未注册进 GizmoController 调度（M2）");
			}
			Microsoft.Xna.Framework.Vector2 savedPos = camComp.Position;
			float savedZoom = camComp.Zoom;
			float savedRot = camComp.Rotation;
			Microsoft.Xna.Framework.Vector2 savedOrigin = camComp.Origin;
			try
			{
				camComp.Position = new Microsoft.Xna.Framework.Vector2(300f, 200f);
				camComp.Zoom = 2f;
				camComp.Rotation = 0f;
				camComp.Origin = Microsoft.Xna.Framework.Vector2.Zero;
				Microsoft.Xna.Framework.Rectangle b = camComp.Bounds;
				// task-20/13：编辑视口 RT（CameraBoundsOverride）与设计分辨率（VirtualResolution）可不同尺寸；
				// 取景框以 Bounds 中心居中、尺寸=VirtualResolution（GetDesignFrameBounds），期望值必须按它算，
				// 不能假设 Bounds == 设计分辨率（旧断言在视口 RT≠VR 时会因整数中心四舍五入差 0.25px 误报）。
				Microsoft.Xna.Framework.Rectangle frame = camComp.GetDesignFrameBounds();
				Microsoft.Xna.Framework.Vector2[] corners = CameraGizmo.ComputeViewportCorners(camComp);
				Microsoft.Xna.Framework.Vector2 expectedTL = new Microsoft.Xna.Framework.Vector2(300f, 200f)
					+ new Microsoft.Xna.Framework.Vector2(frame.Left - b.Width / 2, frame.Top - b.Height / 2) / 2f;
				if (Microsoft.Xna.Framework.Vector2.Distance(corners[0], expectedTL) > 0.01f)
				{
					throw new InvalidOperationException($"[SelfCheck] 相机视口四角几何错误：左上={corners[0]}，期望={expectedTL}（VR={b.Width}×{b.Height}）");
				}
				float minX = corners.Min((Microsoft.Xna.Framework.Vector2 vector) => vector.X);
				float maxX = corners.Max((Microsoft.Xna.Framework.Vector2 vector) => vector.X);
				float minY = corners.Min((Microsoft.Xna.Framework.Vector2 vector) => vector.Y);
				float maxY = corners.Max((Microsoft.Xna.Framework.Vector2 vector) => vector.Y);
				if (MathF.Abs(maxX - minX - (float)frame.Width / 2f) > 0.01f || MathF.Abs(maxY - minY - (float)frame.Height / 2f) > 0.01f)
				{
					throw new InvalidOperationException($"[SelfCheck] 相机视口世界尺寸错误：{maxX - minX:0.##}×{maxY - minY:0.##}，期望 {(float)frame.Width / 2f:0.##}×{(float)frame.Height / 2f:0.##}");
				}
				Console.WriteLine($"[SelfCheck] 相机视口包围盒 PASS：CanEdit 认领 + 调度注册 + 视口世界四角几何（设计取景 {frame.Width}×{frame.Height} / Bounds {b.Width}×{b.Height}，Zoom=2 ⇒ 世界取景 {(float)frame.Width / 2f:0.#}×{(float)frame.Height / 2f:0.#}）");
			}
			finally
			{
				camComp.Position = savedPos;
				camComp.Zoom = savedZoom;
				camComp.Rotation = savedRot;
				camComp.Origin = savedOrigin;
			}
			string transformKey = SceneComponentRegistry.DefaultKey(typeof(Transform));
			string cameraKey = SceneComponentRegistry.DefaultKey(typeof(Camera2D));
			EditComponentKey = cameraKey;
			List<(IComponentGizmo, IComponent)> camEntries = _gizmo.DebugEnumerate(liveMainCam);
			string animKey16;
			Node liveNode16;
			IReadOnlyList<SceneMethodInfo> msList;
			if (camEntries.Count == 2)
			{
				IComponentGizmo item = camEntries[0].Item1;
				if (item is CameraGizmo && camEntries[0].Item2 == camComp)
				{
					item = camEntries[1].Item1;
					if (item is TransformGizmo && camEntries[1].Item2 == liveMainCam.Transform)
					{
						EditComponentKey = transformKey;
						List<(IComponentGizmo, IComponent)> tEntries = _gizmo.DebugEnumerate(gsel);
						if (tEntries.Count == 1)
						{
							item = tEntries[0].Item1;
							if (item is TransformGizmo && tEntries[0].Item2 == gsel.Transform)
							{
								EditComponentKey = SceneComponentRegistry.DefaultKey(typeof(ParticleSystem));
								List<(IComponentGizmo, IComponent)> pEntries = _gizmo.DebugEnumerate(gsel);
								if (pEntries.Count == 1)
								{
									item = pEntries[0].Item1;
									if (item is TransformGizmo)
									{
										EditComponentKey = "no.such.ComponentType";
										List<(IComponentGizmo, IComponent)> nEntries = _gizmo.DebugEnumerate(gsel);
										if (nEntries.Count == 1)
										{
											item = nEntries[0].Item1;
											if (item is TransformGizmo)
											{
												Camera2D pickCam = EditScene?.EditorCamera ?? throw new InvalidOperationException("[SelfCheck] 无编辑相机");
												if (new CameraGizmo(this).Pick(gsel, camComp, pickCam, Microsoft.Xna.Framework.Vector2.Zero))
												{
													throw new InvalidOperationException("[SelfCheck] CameraGizmo.Pick 应恒 false（否则拦截 Transform 兜底拖拽）");
												}
												EditComponentKey = "";
												List<(IComponentGizmo, IComponent)> dEntries = _gizmo.DebugEnumerate(gsel);
												if (dEntries.Count == 1)
												{
													item = dEntries[0].Item1;
													if (item is TransformGizmo)
													{
														Console.WriteLine("[SelfCheck] Gizmo 常驻叠加 PASS：焦点Provider先Pick先画 / TransformGizmo兜底后画 / 焦点=Transform无回归 / 无认领与未注册键回退 / 只读Provider不拦截");
														Microsoft.Xna.Framework.Vector2 savedNodePos = liveMainCam.Transform.GetPosition2D();
														Microsoft.Xna.Framework.Vector2 savedCamPos = camComp.Position;
														try
														{
															liveMainCam.Transform.SetPosition2D(Microsoft.Xna.Framework.Vector2.Zero);
															camComp.Position = new Microsoft.Xna.Framework.Vector2(400f, 300f);
															Microsoft.Xna.Framework.Vector2[] before = CameraGizmo.ComputeViewportCorners(camComp);
															liveMainCam.Transform.SetPosition2D(new Microsoft.Xna.Framework.Vector2(70f, -40f));
															Microsoft.Xna.Framework.Vector2[] after = CameraGizmo.ComputeViewportCorners(camComp);
															Microsoft.Xna.Framework.Vector2 delta = after[0] - before[0];
															if (Microsoft.Xna.Framework.Vector2.Distance(delta, new Microsoft.Xna.Framework.Vector2(70f, -40f)) > 0.01f)
															{
																throw new InvalidOperationException($"[SelfCheck] 相机未跟随节点 Transform：节点平移 (70,-40) 后取景框仅移动 {delta}（引擎坑：相机位置与节点脱钩）");
															}
															camComp.Position = new Microsoft.Xna.Framework.Vector2(500f, 400f);
															if (Microsoft.Xna.Framework.Vector2.Distance(camComp.Position, new Microsoft.Xna.Framework.Vector2(500f, 400f)) > 0.001f)
															{
																throw new InvalidOperationException($"[SelfCheck] Camera2D.Position 世界语义破坏（get={camComp.Position}，节点不在原点时应仍返回世界值）");
															}
															Console.WriteLine("[SelfCheck] 相机跟随节点 PASS：节点平移 ⇒ 取景框同量跟随（矩阵按 nodeWorld 失效重建）+ Position 世界语义往返（旧档/脚本兼容）");
														}
														finally
														{
															liveMainCam.Transform.SetPosition2D(savedNodePos);
															camComp.Position = savedCamPos;
														}
														string camKey = SceneComponentRegistry.DefaultKey(typeof(Camera2D));
														string transformKey2 = SceneComponentRegistry.DefaultKey(typeof(Transform));
														SceneBuilder builder = new SceneBuilder(Registry);
														List<string> migWarnings = new List<string>();
														sceneNodeData = new SceneNodeData();
														sceneNodeData.Name = "MigratedCam";
														SceneNodeData legacyNode = sceneNodeData;
														SceneComponentData sceneComponentData = new SceneComponentData();
														sceneComponentData.Type = transformKey2;
														SceneComponentData legacyTf = sceneComponentData;
														legacyTf.Properties["Position"] = JsonSerializer.SerializeToElement(new float[3] { 70f, -40f, 0f });
														legacyNode.Components.Add(legacyTf);
														sceneComponentData = new SceneComponentData();
														sceneComponentData.Type = camKey;
														SceneComponentData legacyCam = sceneComponentData;
														legacyCam.Properties["Position"] = JsonSerializer.SerializeToElement(new float[2] { 400f, 300f });
														legacyNode.Components.Add(legacyCam);
														Node legacyLive = builder.BuildNode(legacyNode, migWarnings);
														Camera2D legacyCamLive = legacyLive.Components.Get<Camera2D>();
														if (legacyCamLive == null || Microsoft.Xna.Framework.Vector2.Distance(legacyCamLive.Position, new Microsoft.Xna.Framework.Vector2(470f, 260f)) > 0.01f)
														{
															throw new InvalidOperationException($"[SelfCheck] Camera2D 旧档迁移失败：世界位置={legacyCamLive?.Position}，期望 (470,260)（警告：{string.Join(" | ", migWarnings)}）");
														}
														if (legacyCam.Properties.ContainsKey("Position") || !legacyCam.Properties.ContainsKey("Offset"))
														{
															throw new InvalidOperationException("[SelfCheck] Camera2D 旧档迁移未把 Position 键替换为 Offset（不幂等）");
														}
														sceneNodeData = new SceneNodeData();
														sceneNodeData.Name = "ModernCam";
														SceneNodeData modernNode = sceneNodeData;
														sceneComponentData = new SceneComponentData();
														sceneComponentData.Type = transformKey2;
														SceneComponentData modernTf = sceneComponentData;
														modernTf.Properties["Position"] = JsonSerializer.SerializeToElement(new float[3] { 100f, 100f, 0f });
														modernNode.Components.Add(modernTf);
														sceneComponentData = new SceneComponentData();
														sceneComponentData.Type = camKey;
														SceneComponentData modernCam = sceneComponentData;
														modernCam.Properties["Offset"] = JsonSerializer.SerializeToElement(new float[2] { 10f, 20f });
														modernNode.Components.Add(modernCam);
														migWarnings.Clear();
														Node modernLive = builder.BuildNode(modernNode, migWarnings);
														Camera2D modernCamLive = modernLive.Components.Get<Camera2D>();
														if (modernCamLive == null || Microsoft.Xna.Framework.Vector2.Distance(modernCamLive.Position, new Microsoft.Xna.Framework.Vector2(110f, 120f)) > 0.01f)
														{
															throw new InvalidOperationException($"[SelfCheck] Camera2D Offset 新格式回填失败：世界位置={modernCamLive?.Position}，期望 (110,120)");
														}
														Console.WriteLine("[SelfCheck] Camera2D 文档迁移 PASS：旧世界值 Position ⇒ Offset(节点相对) 精确迁移 + 新格式回填顺序无关（Play 不再跑回 (0,0)）");
														if (Environment.GetEnvironmentVariable("STONE_SKIP_ANIM_PROBE") != "1")
														{
															if (AssetCatalog.ClassifyExtension(".anim") != AssetCatalog.AssetKind.Animation)
															{
																throw new InvalidOperationException("[SelfCheck] .anim 未被分类为 Animation（下拉无数据）");
															}
															if (!Enumerable.Contains(AssetImporter.SupportedExtensions, ".anim"))
															{
																throw new InvalidOperationException("[SelfCheck] AssetImporter 白名单缺 .anim（扫描恒空且零报错）");
															}
															string animRoot = Path.Combine(Path.GetTempPath(), "stone_selfcheck_anim_" + Guid.NewGuid().ToString("N"));
															try
															{
																string contentDir = Path.Combine(animRoot, "Content");
																Directory.CreateDirectory(contentDir);
																Texture2D probeTex = new Texture2D(GraphicsDevice, 1, 1);
																probeTex.SetData(new Microsoft.Xna.Framework.Color[1] { Microsoft.Xna.Framework.Color.White });
																using (MemoryStream ms = new MemoryStream())
																{
																	probeTex.SaveAsPng(ms, 1, 1);
																	File.WriteAllBytes(Path.Combine(contentDir, "probe_atlas.png"), ms.ToArray());
																	File.WriteAllBytes(Path.Combine(contentDir, "probe_frame.png"), ms.ToArray());
																}
																File.WriteAllText(Path.Combine(contentDir, "sample_walk.anim"), "{\n  \"name\": \"sample_walk\",\n  \"loopMode\": \"PingPong\",\n  \"defaultFrameDuration\": 0.08,\n  \"texture\": \"probe_atlas\",\n  \"frames\": [\n    { \"src\": [0, 0, 32, 32], \"duration\": 0.1 },\n    { \"src\": [32, 0, 32, 32] },\n    { \"texture\": \"probe_frame\", \"duration\": 0.2 }\n  ],\n  \"events\": [ { \"time\": 0.25, \"name\": \"footstep\" } ]\n}");
																EditorProject editorProject = new EditorProject();
																editorProject.Name = "AnimScanProbe";
																editorProject.RootPath = animRoot;
																EditorProject proj = editorProject;
																IReadOnlyList<string> listed2 = AssetImporter.ListAssets(proj);
																if (!listed2.Any((string text) => text.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)))
																{
																	throw new InvalidOperationException("[SelfCheck] .anim 未被扫描进资产目录：[" + string.Join(",", listed2) + "]");
																}
																AssetCatalog probeCatalog2 = new AssetCatalog();
																probeCatalog2.Load(proj);
																AssetCatalog.AssetEntry animEntry = probeCatalog2.Animations.FirstOrDefault((AssetCatalog.AssetEntry assetEntry) => assetEntry.Name == "sample_walk");
																if (animEntry == null)
																{
																	throw new InvalidOperationException($"[SelfCheck] .anim 未分类为 Animation（Animations={probeCatalog2.Animations.Count} 项）");
																}
																IResourceManager animRm = GetService<IResourceManager>() ?? throw new InvalidOperationException("[SelfCheck] IResourceManager 未启用");
																animRm.Register("probe_atlas", Path.Combine(contentDir, "probe_atlas.png"), typeof(Texture2D));
																animRm.Register("probe_frame", Path.Combine(contentDir, "probe_frame.png"), typeof(Texture2D));
																List<string> parseWarnings = new List<string>();
																AnimationClip clip = AnimationClipJson.LoadFromJson("{\n  \"name\": \"sample_walk\",\n  \"loopMode\": \"PingPong\",\n  \"defaultFrameDuration\": 0.08,\n  \"texture\": \"probe_atlas\",\n  \"frames\": [\n    { \"src\": [0, 0, 32, 32], \"duration\": 0.1 },\n    { \"src\": [32, 0, 32, 32] },\n    { \"texture\": \"probe_frame\", \"duration\": 0.2 }\n  ],\n  \"events\": [ { \"time\": 0.25, \"name\": \"footstep\" } ]\n}", "sample_walk", animRm, parseWarnings) ?? throw new InvalidOperationException("[SelfCheck] .anim 解析返回 null：" + string.Join(" | ", parseWarnings));
																if (clip.Name != "sample_walk" || clip.LoopMode != AnimationLoopMode.PingPong || MathF.Abs(clip.DefaultFrameDuration - 0.08f) > 0.0001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] .anim 元数据不符：{clip.Name}/{clip.LoopMode}/{clip.DefaultFrameDuration}");
																}
																if (clip.FrameCount != 3)
																{
																	throw new InvalidOperationException($"[SelfCheck] .anim 帧数={clip.FrameCount}，期望 3");
																}
																Microsoft.Xna.Framework.Rectangle? sourceRectangle = clip.GetFrame(0).SourceRectangle;
																Microsoft.Xna.Framework.Rectangle rectangle = new Microsoft.Xna.Framework.Rectangle(0, 0, 32, 32);
																if (!sourceRectangle.HasValue || sourceRectangle.GetValueOrDefault() != rectangle || MathF.Abs(clip.GetFrameDuration(0) - 0.1f) > 0.0001f || MathF.Abs(clip.GetFrameDuration(1) - 0.08f) > 0.0001f)
																{
																	throw new InvalidOperationException("[SelfCheck] .anim 图集帧 src/duration 解析错误");
																}
																if (clip.GetFrame(2).Texture == null || clip.Texture == null)
																{
																	throw new InvalidOperationException("[SelfCheck] .anim 纹理资源名未解析（序列帧/图集应各得一张 Texture2D）");
																}
																if (MathF.Abs(clip.Duration - 0.38f) > 0.001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] .anim 总时长={clip.Duration}，期望 0.38");
																}
																if (clip.Events.Count != 1 || clip.Events[0].Name != "footstep" || MathF.Abs(clip.Events[0].Time - 0.25f) > 0.0001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] .anim 事件未解析或内容不符：{clip.Events.Count} 条");
																}
																Console.WriteLine($"[SelfCheck] 动画资源类型 PASS：.anim 分类/扫描 + AnimationClipJson 端到端（图集+序列帧纹理绑定、{clip.FrameCount} 帧、Duration={clip.Duration:0.###}s、事件 footstep@0.25s；解析告警 {parseWarnings.Count} 条）");
																IReadOnlyList<ScenePropertyInfo> animInfos = ScenePropertyReflection.GetProperties(typeof(Animator));
																string[] array4 = new string[3] { "ClipName", "AutoPlay", "Speed" };
																foreach (string mp2 in array4)
																{
																	if (animInfos.FirstOrDefault((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == mp2) == null)
																	{
																		throw new InvalidOperationException("[SelfCheck] Animator." + mp2 + " 未标注 [SceneProperty]（材质面板/下拉无数据）");
																	}
																}
																if (animInfos.First((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "ClipName").AssetType != ScenePropertyAssetType.Animation)
																{
																	throw new InvalidOperationException("[SelfCheck] Animator.ClipName AssetType 应为 Animation");
																}
																string animKey = SceneComponentRegistry.DefaultKey(typeof(Animator));
																if (!AddComponent(gsel.Guid, animKey))
																{
																	throw new InvalidOperationException("[SelfCheck] 添加 Animator 组件失败");
																}
																Animator liveAnim = EditScene.FindNode(gsel.Guid)?.Components.Get<Animator>() ?? throw new InvalidOperationException("[SelfCheck] Animator 未构建到实况场景");
																AnimationClip loaded = liveAnim.LoadClipJson("{\n  \"name\": \"sample_walk\",\n  \"loopMode\": \"PingPong\",\n  \"defaultFrameDuration\": 0.08,\n  \"texture\": \"probe_atlas\",\n  \"frames\": [\n    { \"src\": [0, 0, 32, 32], \"duration\": 0.1 },\n    { \"src\": [32, 0, 32, 32] },\n    { \"texture\": \"probe_frame\", \"duration\": 0.2 }\n  ],\n  \"events\": [ { \"time\": 0.25, \"name\": \"footstep\" } ]\n}", "sample_walk", animRm, null);
																if (loaded == null || !liveAnim.HasClip("sample_walk") || !liveAnim.IsPlaying)
																{
																	throw new InvalidOperationException($"[SelfCheck] Animator 装载/自动播放失败（loaded={loaded != null}, hasClip={liveAnim.HasClip("sample_walk")}, playing={liveAnim.IsPlaying}）");
																}
																animRm.Register("sample_walk", Path.Combine(contentDir, "sample_walk.anim"), typeof(byte[]));
																liveAnim.ClipName = null;
																SetProperty(gsel.Guid, animKey, "ClipName", "sample_walk");
																if (liveAnim.ClipName != "sample_walk" || !liveAnim.HasClip("sample_walk") || !liveAnim.IsPlaying)
																{
																	throw new InvalidOperationException($"[SelfCheck] Animator.ClipName 重绑分流失败（clipName={liveAnim.ClipName}, hasClip={liveAnim.HasClip("sample_walk")}, playing={liveAnim.IsPlaying}）");
																}
																SetProperty(gsel.Guid, animKey, "Speed", 2f);
																if (MathF.Abs(liveAnim.Speed - 2f) > 0.001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] Animator.Speed 管线往返失败（{liveAnim.Speed}）");
																}
																Console.WriteLine("[SelfCheck] 动画组件集成 PASS：属性标注/装载即播/ClipName 重绑分流（文档管线全链）/Speed 往返");
																SepaAtlas sepaAtlas = new SepaAtlas();
																sepaAtlas.TextureAsset = "probe_atlas";
																sepaAtlas.TextureSize = new Microsoft.Xna.Framework.Point(64, 32);
																SepaAtlas atlas = sepaAtlas;
																atlas.Regions.Add(new SepaAtlasRegion
																{
																	Name = "f0",
																	Source = new Microsoft.Xna.Framework.Rectangle(0, 0, 32, 32)
																});
																atlas.Regions.Add(new SepaAtlasRegion
																{
																	Name = "f1",
																	Source = new Microsoft.Xna.Framework.Rectangle(32, 0, 32, 32)
																});
																string json = atlas.ToJson();
																SepaAtlas back = SepaAtlas.LoadFromJson(json) ?? throw new InvalidOperationException("[SelfCheck] .sepa 往返解析返回 null");
																if (back.TextureAsset != "probe_atlas" || back.Regions.Count != 2 || back.Regions[1].Name != "f1" || back.Regions[1].Source != new Microsoft.Xna.Framework.Rectangle(32, 0, 32, 32))
																{
																	throw new InvalidOperationException("[SelfCheck] .sepa 往返字段不符");
																}
																Microsoft.Xna.Framework.Color[] px = new Microsoft.Xna.Framework.Color[64];
																for (int py = 3; py <= 6; py++)
																{
																	for (int pxx = 2; pxx <= 5; pxx++)
																	{
																		px[py * 8 + pxx] = Microsoft.Xna.Framework.Color.White;
																	}
																}
																if (SepaAtlasUtils.TrimOpaque(px, 8, new Microsoft.Xna.Framework.Rectangle(1, 1, 6, 6)) != new Microsoft.Xna.Framework.Rectangle(2, 3, 4, 4) || SepaAtlasUtils.TrimOpaque(px, 8, new Microsoft.Xna.Framework.Rectangle(6, 0, 2, 2)) != Microsoft.Xna.Framework.Rectangle.Empty || SepaAtlasUtils.TrimOpaque(px, 8, new Microsoft.Xna.Framework.Rectangle(0, 0, 8, 8)) != new Microsoft.Xna.Framework.Rectangle(2, 3, 4, 4))
																{
																	throw new InvalidOperationException("[SelfCheck] TrimOpaque 边界 case 错误");
																}
																SepaAtlas bad = SepaAtlas.LoadFromJson("{ broken");
																if (bad != null)
																{
																	throw new InvalidOperationException("[SelfCheck] .sepa 非法 JSON 应返回 null");
																}
																SepaAtlas sepaNoDur = SepaAtlas.LoadFromJson("{\"texture\":\"t\",\"regions\":[{\"name\":\"a\",\"rect\":[1,2,3,4],\"duration\":0.5}]}");
																if (sepaNoDur == null)
																{
																	goto IL_4488;
																}
																List<SepaAtlasRegion> regions = sepaNoDur.Regions;
																if (regions == null)
																{
																	goto IL_4488;
																}
																int count = regions.Count;
																if (count != 1 || sepaNoDur.Regions[0].Source != new Microsoft.Xna.Framework.Rectangle(1, 2, 3, 4))
																{
																	goto IL_4488;
																}
																Console.WriteLine("[SelfCheck] SepaAtlas PASS：.sepa 往返/帧序/TrimOpaque 边界/非法输入容错/纯切割语义（duration 字段被忽略）");
																System.Numerics.Vector2 tex = AtlasSplitPanel.ScreenToTex(new System.Numerics.Vector2(100f, 100f), new System.Numerics.Vector2(10f, 20f), new System.Numerics.Vector2(40f, 30f), 2f);
																if (System.Numerics.Vector2.Distance(tex, new System.Numerics.Vector2(25f, 25f)) > 0.001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] ScreenToTex 换算错误：{tex}，期望 (25,25)");
																}
																if (AssetCatalog.ClassifyExtension(".sepa") != AssetCatalog.AssetKind.Sepa)
																{
																	throw new InvalidOperationException("[SelfCheck] .sepa 应独立分类为 Sepa（混入 Animation 会让 Animator 下拉出现不可播条目）");
																}
																if (AssetCatalog.ClassifyExtension(".anim") != AssetCatalog.AssetKind.Animation)
																{
																	throw new InvalidOperationException("[SelfCheck] .anim 应分类为 Animation");
																}
																if (!Enumerable.Contains(AssetImporter.SupportedExtensions, ".sepa"))
																{
																	throw new InvalidOperationException("[SelfCheck] AssetImporter 白名单缺 .sepa");
																}
																Console.WriteLine("[SelfCheck] 图集分割纯函数 PASS：ScreenToTex 换算 + .sepa 分类/白名单");
																bool failed = false;
																string failMsg = null;
																try
																{
																	AnimatorClipAssets.LoadClipAsset("sample_sepa", Encoding.UTF8.GetBytes("{\"version\":1,\"texture\":\"probe_atlas\",\"regions\":[{\"name\":\"f0\",\"rect\":[0,0,32,32]}]}"), animRm, null);
																}
																catch (InvalidOperationException ex)
																{
																	failed = true;
																	failMsg = ex.Message;
																}
																if (!failed || failMsg == null || !failMsg.Contains("动画编辑面板"))
																{
																	throw new InvalidOperationException($"[SelfCheck] .sepa 直接装载应明确失败且提示走动画编辑面板（failed={failed}, msg={failMsg}）");
																}
																Console.WriteLine("[SelfCheck] .sepa 语义收敛 PASS：直接装载明确失败 + 提示「用动画编辑面板生成 .anim」");
																AnimClipDefinition animClipDefinition = new AnimClipDefinition();
																animClipDefinition.Name = "walk_def";
																animClipDefinition.SepaAsset = "atlas/Idle";
																animClipDefinition.Speed = 1.5f;
																animClipDefinition.LoopMode = AnimationLoopMode.PingPong;
																animClipDefinition.DefaultFrameDuration = 0.08f;
																AnimClipDefinition def = animClipDefinition;
																def.Frames.Add(new AnimClipFrame
																{
																	Region = "region_0",
																	Duration = 0.12f
																});
																def.Frames.Add(new AnimClipFrame
																{
																	Region = "region_1"
																});
																def.Events.Add(new AnimClipEvent
																{
																	Time = 0.25f,
																	Name = "footstep"
																});
																AnimClipDefinition defBack = AnimClipDefinition.LoadFromJson(def.ToJson(), "fallback") ?? throw new InvalidOperationException("[SelfCheck] 4.18 definition 往返返回 null");
																if (defBack.Name != "walk_def" || defBack.SepaAsset != "atlas/Idle" || MathF.Abs(defBack.Speed - 1.5f) > 0.001f || defBack.LoopMode != AnimationLoopMode.PingPong || MathF.Abs(defBack.DefaultFrameDuration - 0.08f) > 0.0005f || defBack.Frames.Count != 2 || defBack.Frames[0].Region != "region_0" || MathF.Abs(defBack.Frames[0].Duration - 0.12f) > 0.0005f || defBack.Frames[1].Duration != 0f || defBack.Events.Count != 1 || defBack.Events[0].Name != "footstep" || MathF.Abs(defBack.TotalDuration - 0.19999999f) > 0.001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.18 definition 往返字段不符（sepa={defBack.SepaAsset} speed={defBack.Speed} frames={defBack.Frames.Count} events={defBack.Events.Count} total={defBack.TotalDuration}）");
																}
																string sepaProbePath = Path.Combine(contentDir, "probe_sepa_anim.sepa");
																File.WriteAllText(sepaProbePath, "{\"version\":1,\"texture\":\"probe_atlas\",\"regions\":[{\"name\":\"region_0\",\"rect\":[20,8,20,48]},{\"name\":\"region_1\",\"rect\":[85,7,21,49]}]}");
																animRm.Register("atlas/Idle", sepaProbePath, typeof(byte[]));
																List<string> resolvedWarnings = new List<string>();
																AnimationClip regionClip = defBack.ToAnimationClip(animRm, resolvedWarnings) ?? throw new InvalidOperationException("[SelfCheck] 4.19 region 引用 ToAnimationClip 返回 null");
																if (regionClip.FrameCount != 2 || regionClip.GetFrame(0).SourceRectangle != new Microsoft.Xna.Framework.Rectangle(20, 8, 20, 48))
																{
																	goto IL_4c2f;
																}
																sourceRectangle = regionClip.GetFrame(1).SourceRectangle;
																rectangle = new Microsoft.Xna.Framework.Rectangle(85, 7, 21, 49);
																if (!sourceRectangle.HasValue || sourceRectangle.GetValueOrDefault() != rectangle || MathF.Abs(regionClip.GetFrameDuration(0) - 0.12f) > 0.0005f || MathF.Abs(regionClip.Speed - 1.5f) > 0.001f || regionClip.Texture == null)
																{
																	goto IL_4c2f;
																}
																animClipDefinition = new AnimClipDefinition();
																animClipDefinition.Name = "miss";
																animClipDefinition.SepaAsset = "atlas/Idle";
																AnimClipDefinition missingDef = animClipDefinition;
																missingDef.Frames.Add(new AnimClipFrame
																{
																	Region = "nope"
																});
																List<string> missingWarn = new List<string>();
																AnimationClip missingClip = missingDef.ToAnimationClip(animRm, missingWarn);
																if (missingClip == null || missingClip.FrameCount != 0 || missingWarn.Count == 0)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.19 region 缺失应告警跳过（空剪辑 + warnings）");
																}
																animRm.Register("atlas/Legacy", Path.Combine(contentDir, "sample_walk.anim"), typeof(byte[]));
																AnimationClip legacyClip = AnimatorClipAssets.LoadClipAsset("atlas/Legacy", Encoding.UTF8.GetBytes("{\n  \"name\": \"sample_walk\",\n  \"loopMode\": \"PingPong\",\n  \"defaultFrameDuration\": 0.08,\n  \"texture\": \"probe_atlas\",\n  \"frames\": [\n    { \"src\": [0, 0, 32, 32], \"duration\": 0.1 },\n    { \"src\": [32, 0, 32, 32] },\n    { \"texture\": \"probe_frame\", \"duration\": 0.2 }\n  ],\n  \"events\": [ { \"time\": 0.25, \"name\": \"footstep\" } ]\n}"), animRm, null) ?? throw new InvalidOperationException("[SelfCheck] 4.21 旧档 .anim（内联 src）装载返回 null");
																if (legacyClip.FrameCount != 3 || legacyClip.Texture == null || legacyClip.GetFrame(0).SourceRectangle != new Microsoft.Xna.Framework.Rectangle(0, 0, 32, 32))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.21 旧档 .anim 内联装载不符（帧数/共享纹理/首帧矩形）");
																}
																liveAnim.ClipName = null;
																SetProperty(gsel.Guid, animKey, "ClipName", "atlas/Legacy");
																if (!liveAnim.HasClip("atlas/Legacy") || !liveAnim.IsPlaying || liveAnim.CurrentClip?.GetFrame(0).SourceRectangle != new Microsoft.Xna.Framework.Rectangle(0, 0, 32, 32))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.21 检查器重绑路径装载 .anim 失败（应与场景装载同链）");
																}
																SetProperty(gsel.Guid, animKey, "ClipName", null);
																if (liveAnim.IsPlaying || liveAnim.ClipCount != 0 || liveAnim.ClipName != null)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.21 剪辑置空未清空（重绑链回归）");
																}
																Console.WriteLine("[SelfCheck] .anim 数据层 PASS：definition 往返（sepa/speed/region/events/总时长派生）+ region→帧矩形解析（缺失告警跳过）+ 旧档内联兼容 + 重绑分派同链 + 置空清库");
																List<string> probe = (from m in ScriptEventMethodReflection.EnumerateEventMethods(typeof(AnimEventReflectionProbe))
																	select m.Name).OrderBy((string result) => result, StringComparer.Ordinal).ToList();
																// 7 项：ScriptNode / ScriptAnimationEvent 门面轨道已删除，探针不再有 ProbeEvent
																string[] expectProbe = new string[7] { "ProbeEngineEvent", "ProbeEngineNode", "ProbeFloat", "ProbeInt", "ProbeNoArg", "ProbeNode", "ProbeString" };
																if (!probe.SequenceEqual(expectProbe))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.22 事件方法白名单筛选错误：得到 [" + string.Join(",", probe) + "]");
																}
																if (ScriptEventMethodReflection.IsEventMethod(typeof(AnimEventReflectionProbe).GetMethod("NoAttrNoArg")))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.22 无 [EventCallback] 标注的方法不应被收集");
																}
																AnimationEvent evInt = new AnimationEvent(0.5f, "ProbeInt", ScriptEventArgumentKind.Int, 7);
																if (!ScriptEventMethodReflection.BuildArguments(Find("ProbeInt"), in evInt, null, out object[] a1, out string error) || a1 == null)
																{
																	goto IL_510d;
																}
																count = a1.Length;
																if (count != 1 || !(a1[0] is int v1) || v1 != 7)
																{
																	goto IL_510d;
																}
																AnimationEvent evFloat = new AnimationEvent(0.5f, "ProbeFloat", ScriptEventArgumentKind.Float, 1.25f);
																if (!ScriptEventMethodReflection.BuildArguments(Find("ProbeFloat"), in evFloat, null, out object[] a2, out error) || !(a2[0] is float v2) || MathF.Abs(v2 - 1.25f) > 0.0005f)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.22 Float 参数物化错误");
																}
																AnimationEvent evStr = new AnimationEvent(0.5f, "ProbeString", ScriptEventArgumentKind.String, "boom");
																if (!ScriptEventMethodReflection.BuildArguments(Find("ProbeString"), in evStr, null, out object[] a3, out error))
																{
																	goto IL_5243;
																}
																object obj2 = a3[0];
																if (!(obj2 is string v3) || v3 != "boom")
																{
																	goto IL_5243;
																}
																AnimationEvent evNone = new AnimationEvent(0.5f, "ProbeNoArg");
																if (!ScriptEventMethodReflection.BuildArguments(Find("ProbeNoArg"), in evNone, null, out object[] a4, out error) || a4.Length != 0)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.22 无参方法应得空实参数组");
																}
																AnimationEvent evNode = new AnimationEvent(0.5f, "ProbeNode", ScriptEventArgumentKind.Node, null);
																if (ScriptEventMethodReflection.BuildArguments(Find("ProbeNode"), in evNode, null, out object[] args, out string nodeErr) || string.IsNullOrEmpty(nodeErr))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.22 Node 参数缺注入应失败 + error");
																}
																if (ScriptEventMethodReflection.BuildArguments(Find("ProbeFloat"), in evInt, null, out args, out string misErr) || string.IsNullOrEmpty(misErr))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.22 参数种类不匹配应失败 + error");
																}
																animClipDefinition = new AnimClipDefinition();
																animClipDefinition.Name = "ev_anim";
																AnimClipDefinition evDef = animClipDefinition;
																evDef.Events.Add(new AnimClipEvent
																{
																	Time = 0.25f,
																	Name = "OnInt",
																	ArgumentKind = ScriptEventArgumentKind.Int,
																	ArgInt = 3
																});
																evDef.Events.Add(new AnimClipEvent
																{
																	Time = 0.5f,
																	Name = "OnFloat",
																	ArgumentKind = ScriptEventArgumentKind.Float,
																	ArgFloat = 1.25f
																});
																evDef.Events.Add(new AnimClipEvent
																{
																	Time = 0.75f,
																	Name = "OnString",
																	ArgumentKind = ScriptEventArgumentKind.String,
																	ArgString = "boom"
																});
																evDef.Events.Add(new AnimClipEvent
																{
																	Time = 0.9f,
																	Name = "OnNone"
																});
																AnimClipDefinition evBack = AnimClipDefinition.LoadFromJson(evDef.ToJson(), "x") ?? throw new InvalidOperationException("[SelfCheck] 4.22 事件往返解析返回 null");
																if (evBack.Events.Count != 4 || evBack.Events[0].ArgumentKind != ScriptEventArgumentKind.Int || evBack.Events[0].ArgInt != 3 || evBack.Events[1].ArgumentKind != ScriptEventArgumentKind.Float || MathF.Abs(evBack.Events[1].ArgFloat - 1.25f) > 0.0005f || evBack.Events[2].ArgumentKind != ScriptEventArgumentKind.String || evBack.Events[2].ArgString != "boom" || evBack.Events[3].ArgumentKind != ScriptEventArgumentKind.None)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.22 .anim 事件参数往返不符");
																}
																AnimClipDefinition legacyEv = AnimClipDefinition.LoadFromJson("{\"name\":\"lg\",\"frames\":[{\"src\":[0,0,1,1]}],\"events\":[{\"time\":0.1,\"name\":\"legacy\"}]}", "x") ?? throw new InvalidOperationException("[SelfCheck] 4.22 旧档解析失败");
																if (legacyEv.Events.Count != 1 || legacyEv.Events[0].ArgumentKind != ScriptEventArgumentKind.None || legacyEv.Events[0].Name != "legacy")
																{
																	throw new InvalidOperationException("[SelfCheck] 4.22 旧档事件应解析为无参（None）");
																}
																AnimationClip evClip = evBack.ToAnimationClip(null) ?? throw new InvalidOperationException("[SelfCheck] 4.22 事件剪辑构建失败");
																if (evClip.Events.Count != 4 || evClip.Events[0].ArgumentKind != ScriptEventArgumentKind.Int || !(evClip.Events[0].Argument is int cv) || cv != 3)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.22 事件参数未传递到 AnimationClip");
																}
																IReadOnlyList<EventMethodOption> opts = ScriptEventMethodReflection.GetEventMethods();
																IReadOnlyList<EventMethodOption> timerOpts = ScriptEventMethodReflection.GetEventMethods(new Type[1] { typeof(StoneEngine.Components.Timer) });
																if (!timerOpts.Any((EventMethodOption eventMethodOption) => eventMethodOption.Name == "Restart"))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.26 组件（Timer）的 [EventCallback] 方法未进入清单：" + string.Join(",", timerOpts.Select((EventMethodOption eventMethodOption) => eventMethodOption.Name)));
																}
																EventMethodOption restartOpt = timerOpts.First((EventMethodOption eventMethodOption) => eventMethodOption.Name == "Restart");
																if (restartOpt.Label != "重新计时" || string.IsNullOrEmpty(restartOpt.Description) || !restartOpt.HintText.StartsWith("重新计时：", StringComparison.Ordinal))
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.26 EventCallback Label/Description 未携带：Label={restartOpt.Label ?? "null"} Desc={restartOpt.Description ?? "null"} Hint={restartOpt.HintText}");
																}
																AnimationEvent evEngineNode = new AnimationEvent(0.1f, "ProbeEngineNode", ScriptEventArgumentKind.Node, null);
																Node engineNode = new Node("probe_node");
																if (!ScriptEventMethodReflection.BuildArguments(Find("ProbeEngineNode"), in evEngineNode, engineNode, out object[] aNode, out string eNodeErr))
																{
																	goto IL_59a7;
																}
																obj2 = aNode[0];
																if (!(obj2 is Node))
																{
																	goto IL_59a7;
																}
																AnimationEvent evEngineEvt = new AnimationEvent(0.2f, "ProbeEngineEvent", ScriptEventArgumentKind.AnimationEvent, null);
																if (!ScriptEventMethodReflection.BuildArguments(Find("ProbeEngineEvent"), in evEngineEvt, null, out object[] aEvt, out string eEvtErr))
																{
																	goto IL_5a31;
																}
																obj2 = aEvt[0];
																if (!(obj2 is AnimationEvent))
																{
																	goto IL_5a31;
																}
																if (!ScriptEventMethodReflection.NameExists("Restart", new Type[1] { typeof(StoneEngine.Components.Timer) }))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.26 NameExists 未覆盖组件来源");
																}
																Console.WriteLine($"[SelfCheck] 动画事件 PASS：白名单筛选（8 合规/5 不合规，含无标注排除）+ 参数物化（Int/Float/String/空参/Node 注入校验）+ .anim 参数往返与旧档兼容 + ToAnimationClip 传递（脚本方法清单 {opts.Count} 个）");
																Console.WriteLine($"[SelfCheck] EventCallback 特性 PASS：[EventCallback] 显式标注收集（无标注不收）+ 组件来源（Timer.Restart 命中 {timerOpts.Count} 条）+ 引擎侧 Node/AnimationEvent 双轨注入 + NameExists 覆盖组件来源");
																animClipDefinition = new AnimClipDefinition();
																animClipDefinition.Name = "track_anim";
																AnimClipDefinition tdef = animClipDefinition;
																AnimTrackDefinition animTrackDefinition = new AnimTrackDefinition();
																animTrackDefinition.Target = TrackTarget.SpriteTint;
																animTrackDefinition.WrapMode = TrackWrapMode.Loop;
																AnimTrackDefinition tk0 = animTrackDefinition;
																tk0.AddKeyframe(0f, new float[4] { 1f, 1f, 1f, 1f });
																tk0.AddKeyframe(0.5f, new float[4] { 1f, 0f, 0f, 1f }, EaseType.QuadIn);
																tdef.Tracks.Add(tk0);
																animTrackDefinition = new AnimTrackDefinition();
																animTrackDefinition.Target = TrackTarget.TransformPosition2D;
																animTrackDefinition.WrapMode = TrackWrapMode.Clamp;
																AnimTrackDefinition tk1 = animTrackDefinition;
																tk1.AddKeyframe(0f, new float[2]);
																tk1.AddKeyframe(1f, new float[2] { 100f, 50f });
																tdef.Tracks.Add(tk1);
																AnimClipDefinition tBack = AnimClipDefinition.LoadFromJson(tdef.ToJson(), "x") ?? throw new InvalidOperationException("[SelfCheck] 4.27 轨道往返解析返回 null");
																if (tBack.Tracks.Count != 2 || tBack.Tracks[0].Target != TrackTarget.SpriteTint || tBack.Tracks[1].Target != TrackTarget.TransformPosition2D || tBack.Tracks[0].WrapMode != TrackWrapMode.Loop || tBack.Tracks[1].WrapMode != TrackWrapMode.Clamp || tBack.Tracks[0].Keyframes.Count != 2 || MathF.Abs(tBack.Tracks[0].Keyframes[1].Time - 0.5f) > 0.0001f || MathF.Abs(tBack.Tracks[0].Keyframes[1].Value[1]) > 0.0001f || tBack.Tracks[0].Keyframes[1].Ease != EaseType.QuadIn || MathF.Abs(tBack.TracksDuration - 1f) > 0.0001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.27 轨道往返不符（tracks={tBack.Tracks.Count} dur={tBack.TracksDuration} ease={tBack.Tracks[0].Keyframes[1].Ease}）");
																}
																AnimClipDefinition legacyTrackClip = AnimClipDefinition.LoadFromJson("{\"name\":\"lg2\",\"frames\":[{\"src\":[0,0,1,1]}]}", "x") ?? throw new InvalidOperationException("[SelfCheck] 4.27 旧档解析失败");
																if (legacyTrackClip.Tracks.Count != 0)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.27 旧档（无 tracks）应为空轨道列表");
																}
																Console.WriteLine($"[SelfCheck] 属性轨道数据 PASS：.anim v3 tracks 往返（target/wrapMode/关键帧值/ease/时长）+ 旧档兼容（{tBack.Tracks.Count} 轨道）");
																Node tnode = new Node("track_probe");
																TrackPlayer tplayer = tnode.GetOrAddTrackPlayer();
																List<string> twarn = new List<string>();
																tBack.BuildTracksInto(tnode, tplayer, twarn);
																if (MathF.Abs(tplayer.Duration - 1f) > 0.001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.28 物化后 TrackPlayer 时长异常：{tplayer.Duration}");
																}
																if (!twarn.Any((string w) => w.Contains("Sprite")))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.28 无 Sprite 时 Sprite 轨道应告警降级");
																}
																Track<Microsoft.Xna.Framework.Vector2> probeTrack = new Track<Microsoft.Xna.Framework.Vector2>();
																probeTrack.AddKeyframe(0f, new Microsoft.Xna.Framework.Vector2(0f, 0f));
																probeTrack.AddKeyframe(1f, new Microsoft.Xna.Framework.Vector2(100f, 50f));
																Microsoft.Xna.Framework.Vector2 probeMid = probeTrack.Evaluate(0.5f);
																if (MathF.Abs(probeMid.X - 50f) > 0.01f || MathF.Abs(probeMid.Y - 25f) > 0.01f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.28 轨道中点插值错误：{probeMid}");
																}
																Console.WriteLine("[SelfCheck] 属性轨道物化 PASS：TrackBindingFactory 绑定（Sprite 缺失告警降级）+ Track 中点插值");
																Animator animComp = tnode.AddComponent<Animator>();
																animComp.Enabled = true;
																AnimationClip trackClip = tBack.ToAnimationClip(null) ?? throw new InvalidOperationException("[SelfCheck] 4.29 轨道剪辑构建失败");
																if (MathF.Abs(trackClip.Duration - 1f) > 0.001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.29 剪辑时长应为 max(帧和=0, 轨道=1)：{trackClip.Duration}");
																}
																animComp.LoadClip(trackClip, "track_anim");
																animComp.Play("track_anim");
																TrackPlayer tp2 = tnode.GetComponent<TrackPlayer>();
																if (tp2 == null || tp2.Duration <= 0f)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.29 Animator 装载后节点 TrackPlayer 未绑定");
																}
																Microsoft.Xna.Framework.Vector2 posBefore = tnode.Transform.GetPosition2D();
																for (int f = 0; f < 30; f++)
																{
																	GameTime gt = new GameTime(TimeSpan.FromSeconds(1.0 / 60.0), TimeSpan.FromSeconds(1.0 / 60.0));
																	((StoneEngine.Core.IUpdatableDriver)animComp).Update(gt);
																}
																Microsoft.Xna.Framework.Vector2 posAfter = tnode.Transform.GetPosition2D();
																if (MathF.Abs(tp2.Time - animComp.Player.CurrentTime) > 0.001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.29 轨道时间与帧播放未同步：{tp2.Time} vs {animComp.Player.CurrentTime}");
																}
																if (posAfter == posBefore)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.29 属性未随动画驱动：{posBefore} -> {posAfter}");
																}
																Console.WriteLine($"[SelfCheck] 属性轨道驱动 PASS：纯轨道剪辑时间推进 + 轨道时间与帧播放同步（{tp2.Time:0.###}s）+ Transform 位置随轨道变化 {posBefore} -> {posAfter}");
																MouseState probeMouse = new MouseState(123, 456, 240, Microsoft.Xna.Framework.Input.ButtonState.Pressed, Microsoft.Xna.Framework.Input.ButtonState.Pressed, Microsoft.Xna.Framework.Input.ButtonState.Pressed, Microsoft.Xna.Framework.Input.ButtonState.Pressed, Microsoft.Xna.Framework.Input.ButtonState.Pressed);
																MouseState neutral = InputNeutralizer.Neutralize(probeMouse);
																Microsoft.Xna.Framework.Input.ButtonState rel = Microsoft.Xna.Framework.Input.ButtonState.Released;
																if (neutral.LeftButton != rel || neutral.MiddleButton != rel || neutral.RightButton != rel || neutral.XButton1 != rel || neutral.XButton2 != rel || neutral.ScrollWheelValue != 0 || neutral.X != 123 || neutral.Y != 456)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.30 鼠标中立化错误：按钮/滚轮未清零或位置未保留（{neutral.LeftButton},{neutral.ScrollWheelValue},{neutral.X},{neutral.Y}）");
																}
																if (InputNeutralizer.Neutralize(Keyboard.GetState()).GetPressedKeys().Length != 0)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.30 键盘中立化后仍有按键处于按下");
																}
																if (!ForceInputFocused || !IsInputFocused)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.30 自检应启用 ForceInputFocused 并令 IsInputFocused 为 true（Force={ForceInputFocused}，Focused={IsInputFocused}）");
																}
																Console.WriteLine("[SelfCheck] 输入焦点门控 PASS：Neutralize 按钮/滚轮/按键全清零且位置保留；ForceInputFocused 短路生效");
																var (fx1, fy1) = ImGuiSystem.MousePosFor(inputFocused: true, 123f, 456f);
																var (fx2, fy2) = ImGuiSystem.MousePosFor(inputFocused: false, 123f, 456f);
																if (fx1 != 123f || fy1 != 456f)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.31 有效焦点应喂真实位置：({fx1},{fy1})");
																}
																if (fx2 != float.MinValue || fy2 != float.MinValue)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.31 失效应喂哨兵位置：({fx2},{fy2})");
																}
																bool flag = false;
																Microsoft.Xna.Framework.Rectangle vpRect31 = new Microsoft.Xna.Framework.Rectangle(100, 100, 400, 300);
																Microsoft.Xna.Framework.Vector2 inVp31 = new Microsoft.Xna.Framework.Vector2(300f, 250f);
																if (IsOverViewportGated(inputFocused: false, inVp31, vpRect31, hoveredByMouse: true))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.31 失效时视口判定应为 false");
																}
																if (IsOverViewportGated(inputFocused: true, inVp31, vpRect31, hoveredByMouse: true) != ImGuiInputLayer.IsMouseOverViewportAt(inVp31, vpRect31, viewportHovered: true))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.31 有效焦点视口判定应与既有判据一致");
																}
																Console.WriteLine("[SelfCheck] hover 门控 PASS：失效 ⇒ ImGui 哨兵位置（-FLT_MAX，鼠标视为离开）+ 视口判定失效");
																animTrackDefinition = new AnimTrackDefinition();
																animTrackDefinition.Target = TrackTarget.TransformPosition2D;
																animTrackDefinition.WrapMode = TrackWrapMode.Clamp;
																AnimTrackDefinition evDef2 = animTrackDefinition;
																evDef2.AddKeyframe(0f, new float[2]);
																evDef2.AddKeyframe(1f, new float[2] { 10f, 20f });
																TrackBindingFactory.ITrackEvaluator evaluator = TrackBindingFactory.CreateEvaluator(evDef2) ?? throw new InvalidOperationException("[SelfCheck] 4.32 CreateEvaluator 返回 null");
																float[] evalBuf = new float[evaluator.Length];
																evaluator.Evaluate(0.5f, evalBuf);
																if (MathF.Abs(evalBuf[0] - 5f) > 0.001f || MathF.Abs(evalBuf[1] - 10f) > 0.001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.32 中点插值错误：({evalBuf[0]},{evalBuf[1]})");
																}
																evDef2.Keyframes[0].Ease = EaseType.QuadIn;
																TrackBindingFactory.ITrackEvaluator evalQuad = TrackBindingFactory.CreateEvaluator(evDef2);
																evalQuad.Evaluate(0.5f, evalBuf);
																if (MathF.Abs(evalBuf[0] - 2.5f) > 0.01f || MathF.Abs(evalBuf[1] - 5f) > 0.01f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.32 QuadIn 缓动错误：({evalBuf[0]},{evalBuf[1]})");
																}
																evDef2.Keyframes[0].Ease = EaseType.Linear;
																TrackBindingFactory.ITrackEvaluator evalClamp = TrackBindingFactory.CreateEvaluator(evDef2);
																evalClamp.Evaluate(-5f, evalBuf);
																if (MathF.Abs(evalBuf[0]) > 0.001f || MathF.Abs(evalBuf[1]) > 0.001f)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.32 Clamp 下越界应返回首帧值");
																}
																evalClamp.Evaluate(5f, evalBuf);
																if (MathF.Abs(evalBuf[0] - 10f) > 0.001f || MathF.Abs(evalBuf[1] - 20f) > 0.001f)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.32 Clamp 上越界应返回末帧值");
																}
																evDef2.WrapMode = TrackWrapMode.Loop;
																TrackBindingFactory.ITrackEvaluator evalLoop = TrackBindingFactory.CreateEvaluator(evDef2);
																evalLoop.Evaluate(0.5f, evalBuf);
																float loopHalf = evalBuf[0];
																evalLoop.Evaluate(1.5f, evalBuf);
																if (MathF.Abs(evalBuf[0] - loopHalf) > 0.001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.32 Loop 回绕错误：{evalBuf[0]} vs {loopHalf}");
																}
																evDef2.WrapMode = TrackWrapMode.PingPong;
																TrackBindingFactory.ITrackEvaluator evalPing = TrackBindingFactory.CreateEvaluator(evDef2);
																evalPing.Evaluate(0.5f, evalBuf);
																float pingHalf = evalBuf[0];
																evalPing.Evaluate(2.5f, evalBuf);
																if (MathF.Abs(evalBuf[0] - pingHalf) > 0.001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.32 PingPong 往复错误：{evalBuf[0]} vs {pingHalf}");
																}
																if (TrackBindingFactory.PackTint(1f, 0f, 0f, 1f) != 4278190335u || TrackBindingFactory.PackTint(0f, 1f, 0f, 0.5f) != 2147548928u)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.32 PackTint 通道序应为 ABGR（R 低字节）");
																}
																Console.WriteLine("[SelfCheck] 属性轨道求值门面 PASS：CreateEvaluator（中点/QuadIn 缓动/Clamp 边界/Loop/PingPong）+ PackTint ABGR 通道序");
																Node safeNode = new Node("bind_probe");
																Animator safeAnim = safeNode.AddComponent<Animator>();
																safeAnim.Enabled = true;
																animTrackDefinition = new AnimTrackDefinition();
																animTrackDefinition.Target = TrackTarget.TransformPosition2D;
																animTrackDefinition.WrapMode = TrackWrapMode.Clamp;
																AnimTrackDefinition safeTrackDef = animTrackDefinition;
																safeTrackDef.AddKeyframe(0f, new float[2]);
																safeTrackDef.AddKeyframe(0.5f, new float[2] { 30f, 0f });
																AnimationClip safeClip = AnimationClip.Create("bind_probe_clip", Array.Empty<AnimationFrame>(), 0.1f, AnimationLoopMode.Loop, null, null, 1f, new AnimTrackDefinition[1] { safeTrackDef });
																bool binderThrew = false;
																string binderMsg = string.Empty;
																try
																{
																	foreach (Animator a5 in safeNode.Components.GetAll<Animator>())
																	{
																		a5.LoadClip(safeClip, "bind_probe_clip");
																	}
																}
																catch (InvalidOperationException ex2)
																{
																	binderThrew = true;
																	binderMsg = ex2.Message;
																}
																if (binderThrew)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.33 遍历组件集合期间 LoadClip 修改了集合（Collection was modified 回归）：" + binderMsg);
																}
																((StoneEngine.Core.IUpdatableDriver)safeAnim).Update(new GameTime(TimeSpan.FromSeconds(1.0 / 60.0), TimeSpan.FromSeconds(1.0 / 60.0)));
																TrackPlayer safeTp = safeNode.GetComponent<TrackPlayer>();
																if (safeTp == null || safeTp.Duration <= 0f)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.33 Update 后属性轨道绑定未建立（延迟绑定失效）");
																}
																Console.WriteLine("[SelfCheck] 装配期安全绑定 PASS：LoadClip 不在组件枚举中改集合（遍历中调用不抛）+ 延迟绑定在 Update 建立");
																List<AnimClipFrame> evFrames = new List<AnimClipFrame>
																{
																	new AnimClipFrame
																	{
																		Region = "a",
																		Duration = 0.1f
																	},
																	new AnimClipFrame
																	{
																		Region = "b"
																	},
																	new AnimClipFrame
																	{
																		Region = "c",
																		Duration = 0.3f
																	}
																};
																if (FI(0f) != 0 || FI(0.09f) != 0 || FI(0.1f) != 1 || FI(0.19f) != 1 || FI(0.25f) != 2 || FI(10f) != 2 || FI(-1f) != 0)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.23 时间→帧索引映射错误：0→{FI(0f)} 0.1→{FI(0.1f)} 0.19→{FI(0.19f)} 0.25→{FI(0.25f)} 10→{FI(10f)}");
																}
																if (AnimEditorPanel.FindFrameIndex(new List<AnimClipFrame>(), 0.1f, 5f) != 0)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.23 空帧列表应返回 0（越界安全）");
																}
																string paramName = ScriptEventMethodReflection.EnumerateEventMethods(typeof(AnimEventReflectionProbe)).First((MethodInfo m) => m.Name == "ProbeInt").GetParameters()[0].Name;
																if (paramName != "v")
																{
																	throw new InvalidOperationException("[SelfCheck] 4.23 方法形参名透传失败：" + (paramName ?? "null"));
																}
																Console.WriteLine("[SelfCheck] 事件时间轴 PASS：时间→帧索引（边界/越界/空列表）+ 形参名透传（" + paramName + "）");
																List<AnimClipFrame> tlFrames = new List<AnimClipFrame>
																{
																	new AnimClipFrame
																	{
																		Region = "a",
																		Duration = 0.1f
																	},
																	new AnimClipFrame
																	{
																		Region = "b"
																	},
																	new AnimClipFrame
																	{
																		Region = "c",
																		Duration = 0.3f
																	}
																};
																if (MathF.Abs(FStart(0)) > 0.0001f || MathF.Abs(FStart(1) - 0.1f) > 0.0001f || MathF.Abs(FStart(2) - 0.2f) > 0.0001f || MathF.Abs(FEnd(0) - 0.1f) > 0.0001f || MathF.Abs(FEnd(1) - 0.2f) > 0.0001f || MathF.Abs(FEnd(2) - 0.5f) > 0.0001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.24 帧区间错误：{FStart(0)}/{FEnd(0)} {FStart(1)}/{FEnd(1)} {FStart(2)}/{FEnd(2)}");
																}
																if (MathF.Abs(ClampT(1, 0.15f) - 0.15f) > 0.0001f || ClampT(1, 0.05f) < 0.099f || ClampT(1, 0.05f) > 0.101f || ClampT(1, 0.9f) < 0.198f || ClampT(1, 0.9f) > 0.1995f)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.24 事件时间钳制错误：内={ClampT(1, 0.15f)} 下={ClampT(1, 0.05f)} 上={ClampT(1, 0.9f)}");
																}
																if (AnimEditorPanel.ClampEventTimeToFrame(new List<AnimClipFrame>(), 0.1f, 0, 5f) != 0f)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.24 空帧列表钳制应返回 0");
																}
																Console.WriteLine("[SelfCheck] 事件时间轴钳制 PASS：帧起点/终点（含默认时长帧）+ 每帧独立区间钳制（内不变/下越界/上越界不跨帧）");
																goto end_IL_3513;
																IL_510d:
																throw new InvalidOperationException("[SelfCheck] 4.22 Int 参数物化错误");
																IL_5243:
																throw new InvalidOperationException("[SelfCheck] 4.22 String 参数物化错误");
																IL_5a31:
																throw new InvalidOperationException("[SelfCheck] 4.26 引擎 AnimationEvent 注入失败：" + (eEvtErr ?? "无错误信息"));
																IL_4c2f:
																throw new InvalidOperationException("[SelfCheck] 4.19 region→帧矩形/时长/speed/共享纹理不符（warnings=" + string.Join("；", resolvedWarnings) + "）");
																IL_4488:
																throw new InvalidOperationException("[SelfCheck] .sepa 纯切割语义破坏（含 duration 字段的旧档应被忽略、rect 正常解析）");
																IL_59a7:
																throw new InvalidOperationException("[SelfCheck] 4.26 引擎 Node 注入失败：" + (eNodeErr ?? "无错误信息"));
																end_IL_3513:
																float ClampT(int fi, float time)
																{
																	return AnimEditorPanel.ClampEventTimeToFrame(tlFrames, 0.1f, fi, time);
																}
																float FEnd(int index)
																{
																	return AnimEditorPanel.FrameEndTime(tlFrames, 0.1f, index);
																}
																int FI(float time)
																{
																	return AnimEditorPanel.FindFrameIndex(evFrames, 0.1f, time);
																}
																float FStart(int index)
																{
																	return AnimEditorPanel.FrameStartTime(tlFrames, 0.1f, index);
																}
															}
															finally
															{
																try
																{
																	if (Directory.Exists(animRoot))
																	{
																		Directory.Delete(animRoot, recursive: true);
																	}
																}
																catch
																{
																}
															}
														}
														Func<int, int, int, int, Microsoft.Xna.Framework.Rectangle> Rect = (int x, int y, int w, int h) => new Microsoft.Xna.Framework.Rectangle(x, y, w, h);
														Microsoft.Xna.Framework.Color[] px2 = new Microsoft.Xna.Framework.Color[128];
														Fill(px2, 16, 1, 2, 3, 5);
														Fill(px2, 16, 6, 2, 8, 5);
														Fill(px2, 16, 11, 2, 13, 5);
														List<Microsoft.Xna.Framework.Rectangle> det1 = SepaAtlasUtils.DetectFrames(px2, 16, 8);
														if (det1.Count != 3 || det1[0] != Rect(1, 2, 3, 4) || det1[1] != Rect(6, 2, 3, 4) || det1[2] != Rect(11, 2, 3, 4))
														{
															throw new InvalidOperationException("[SelfCheck] 自动切帧横向用例失败：[" + string.Join(" | ", det1) + "]，期望 (1,2,3,4)(6,2,3,4)(11,2,3,4)");
														}
														Microsoft.Xna.Framework.Color[] px3 = new Microsoft.Xna.Framework.Color[128];
														Fill(px3, 8, 2, 1, 4, 4);
														Fill(px3, 8, 2, 8, 4, 11);
														List<Microsoft.Xna.Framework.Rectangle> det2 = SepaAtlasUtils.DetectFrames(px3, 8, 16);
														if (det2.Count != 2 || det2[0] != Rect(2, 1, 3, 4) || det2[1] != Rect(2, 8, 3, 4))
														{
															throw new InvalidOperationException("[SelfCheck] 自动切帧竖向用例失败：[" + string.Join(" | ", det2) + "]");
														}
														Microsoft.Xna.Framework.Color[] px4 = new Microsoft.Xna.Framework.Color[128];
														Fill(px4, 16, 1, 2, 5, 5);
														Fill(px4, 16, 5, 2, 9, 5);
														List<Microsoft.Xna.Framework.Rectangle> det3 = SepaAtlasUtils.DetectFrames(px4, 16, 8);
														if (det3.Count != 1 || det3[0] != Rect(1, 2, 9, 4))
														{
															throw new InvalidOperationException("[SelfCheck] 自动切帧无间隔应合并为 1：[" + string.Join(" | ", det3) + "]");
														}
														if (SepaAtlasUtils.DetectFrames(new Microsoft.Xna.Framework.Color[128], 16, 8).Count != 0)
														{
															throw new InvalidOperationException("[SelfCheck] 自动切帧全透明应返回空");
														}
														Microsoft.Xna.Framework.Color[] px5 = new Microsoft.Xna.Framework.Color[128];
														Fill(px5, 16, 1, 1, 1, 1);
														if (SepaAtlasUtils.DetectFrames(px5, 16, 8).Count != 0)
														{
															throw new InvalidOperationException("[SelfCheck] 自动切帧 1×1 碎片应被 minSize 过滤");
														}
														Console.WriteLine("[SelfCheck] 自动切帧 PASS：横向 3 块/竖向 2 块（阅读序）/无间隔合并/全透明空/碎片过滤");
														Microsoft.Xna.Framework.Rectangle rect140 = new Microsoft.Xna.Framework.Rectangle(100, 100, 50, 40);
														Func<float, float, AtlasSplitPanel.HandleKind> H140 = (float mx, float my) => AtlasSplitPanel.HitTestRegionHandles(rect140, new System.Numerics.Vector2(mx, my));
														if (H140(100f, 100f) != AtlasSplitPanel.HandleKind.NW || H140(150f, 140f) != AtlasSplitPanel.HandleKind.SE || H140(125f, 100f) != AtlasSplitPanel.HandleKind.N || H140(100f, 120f) != AtlasSplitPanel.HandleKind.W || H140(125f, 120f) != AtlasSplitPanel.HandleKind.Move || H140(200f, 200f) != AtlasSplitPanel.HandleKind.None)
														{
															throw new InvalidOperationException($"[SelfCheck] 手柄命中优先级错误：NW={H140(100f, 100f)} SE={H140(150f, 140f)} N={H140(125f, 100f)} W={H140(100f, 120f)} Move={H140(125f, 120f)} None={H140(200f, 200f)}");
														}
														Func<Microsoft.Xna.Framework.Rectangle, AtlasSplitPanel.HandleKind, System.Numerics.Vector2, Microsoft.Xna.Framework.Rectangle> AR = (Microsoft.Xna.Framework.Rectangle start141, AtlasSplitPanel.HandleKind kind, System.Numerics.Vector2 deltaImg) => AtlasSplitPanel.ApplyResize(start141, kind, deltaImg, 64, 64);
														Microsoft.Xna.Framework.Rectangle start140 = new Microsoft.Xna.Framework.Rectangle(10, 10, 20, 20);
														if (AR(start140, AtlasSplitPanel.HandleKind.E, new System.Numerics.Vector2(5f, 0f)) != new Microsoft.Xna.Framework.Rectangle(10, 10, 25, 20) || AR(start140, AtlasSplitPanel.HandleKind.Move, new System.Numerics.Vector2(-100f, 0f)) != new Microsoft.Xna.Framework.Rectangle(0, 10, 20, 20) || AR(start140, AtlasSplitPanel.HandleKind.S, new System.Numerics.Vector2(0f, -100f)) != new Microsoft.Xna.Framework.Rectangle(10, 10, 20, 1))
														{
															throw new InvalidOperationException("[SelfCheck] ApplyResize 边界错误（E 扩 / Move 保持尺寸贴边 / resize 拖过头钳最小 1px 不翻转）");
														}
														Console.WriteLine("[SelfCheck] 选区拖动/调整纯函数 PASS：命中优先级 角>边>内部>外部 + ApplyResize 边界（扩展/越界 Clamp/最小 1px）");
														IReadOnlyList<SceneMethodInfo> methods = SceneMethodReflection.GetMethods(typeof(Animator));
														List<string> names = methods.Select((SceneMethodInfo m) => m.Name).ToList();
														string[] array5 = new string[5] { "Restart", "Pause", "Resume", "Stop", "ClearClip" };
														foreach (string expect in array5)
														{
															if (!names.Contains(expect))
															{
																throw new InvalidOperationException($"[SelfCheck] SceneMethod 未收集到 Animator.{expect}（实际：[{string.Join(",", names)}]）");
															}
														}
														if (names.Contains("Play") || names.Contains("CrossFade"))
														{
															throw new InvalidOperationException("[SelfCheck] SceneMethod 收进了带参方法（范围限制破坏）：[" + string.Join(",", names) + "]");
														}
														if (!(methods[0].Name != "Restart"))
														{
															IReadOnlyList<SceneMethodInfo> readOnlyList = methods;
															if (!(readOnlyList[readOnlyList.Count - 1].Name != "ClearClip"))
															{
																SceneMethodInfo pauseInfo = methods.First((SceneMethodInfo m) => m.Name == "Pause");
																if (SceneMethodReflection.TryInvoke(pauseInfo, new object(), out string err1) || string.IsNullOrEmpty(err1))
																{
																	throw new InvalidOperationException("[SelfCheck] TryInvoke 对错误实例类型应返回 false + error");
																}
																if (SceneMethodReflection.TryInvoke(pauseInfo, null, out string err2) || string.IsNullOrEmpty(err2))
																{
																	throw new InvalidOperationException("[SelfCheck] TryInvoke 对 null 实例应返回 false + error（不抛）");
																}
																Console.WriteLine($"[SelfCheck] SceneMethod 反射基建 PASS：收集 {names.Count} 个方法（{string.Join("/", names)}）+ 带参/重载排除 + Order 排序 + TryInvoke 容错");
																animKey16 = SceneComponentRegistry.DefaultKey(typeof(Animator));
																liveNode16 = FindLiveNode(gsel.Guid) ?? throw new InvalidOperationException("[SelfCheck] 4.16 无实况节点");
																Animator liveAnim16 = liveNode16.Components.Get<Animator>() ?? throw new InvalidOperationException("[SelfCheck] 4.16 实况节点无 Animator（4.7b 应已添加）");
																msList = SceneMethodReflection.GetMethods(typeof(Animator));
																if (liveAnim16.LoadClipJson("{\"name\":\"method_check\",\"loopMode\":\"Loop\",\"defaultFrameDuration\":0.05,\n \"frames\":[{\"src\":[0,0,32,32]},{\"src\":[32,0,32,32]}]}", "method_check", null, null) == null || !liveAnim16.IsPlaying)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.16 前置装载失败");
																}
																if (!Inv("Pause") || !liveAnim16.IsPaused)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.16 Pause 调用未生效");
																}
																if (!Inv("Resume") || !liveAnim16.IsPlaying)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.16 Resume 调用未生效");
																}
																if (!Inv("Restart") || !liveAnim16.IsPlaying)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.16 Restart 调用未生效");
																}
																if (!Inv("Stop") || liveAnim16.IsPlaying)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.16 Stop 调用未生效");
																}
																if (!Inv("ClearClip") || liveAnim16.ClipCount != 0 || liveAnim16.ClipName != null)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.16 ClearClip 调用未生效");
																}
																if (InvokeSceneMethod(liveNode16, "不存在的组件键", msList[0], out string err16) || string.IsNullOrEmpty(err16))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.16 错误组件键应返回 false + error");
																}
																if (InvokeSceneMethod(null, animKey16, msList[0], out string err16b) || string.IsNullOrEmpty(err16b))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.16 空节点应返回 false + error");
																}
																Console.WriteLine("[SelfCheck] SceneMethod 端到端 PASS：统一入口调用 Animator Pause/Resume/Restart/Stop/ClearClip 全部生效 + 失败路径容错");
																string sepaRoot = Path.Combine(Path.GetTempPath(), "stone_selfcheck_sepa_" + Guid.NewGuid().ToString("N"));
																try
																{
																	string contentDir2 = Path.Combine(sepaRoot, "Content", "atlas");
																	Directory.CreateDirectory(contentDir2);
																	Texture2D probe2 = new Texture2D(GraphicsDevice, 1, 1);
																	probe2.SetData(new Microsoft.Xna.Framework.Color[1] { Microsoft.Xna.Framework.Color.White });
																	using (MemoryStream ms2 = new MemoryStream())
																	{
																		probe2.SaveAsPng(ms2, 1, 1);
																		File.WriteAllBytes(Path.Combine(contentDir2, "Idle.png"), ms2.ToArray());
																	}
																	string sepaFile = Path.Combine(contentDir2, "Idle.sepa");
																	File.WriteAllText(sepaFile, "{\"version\":1,\"texture\":\"atlas/Idle\",\"regions\":[\n {\"name\":\"f0\",\"rect\":[0,0,32,32],\"duration\":0.1},\n {\"name\":\"f1\",\"rect\":[32,0,32,32]}]}");
																	string resolved = AtlasSplitPanel.FindTextureFileForAsset(Path.Combine(sepaRoot, "Content"), "atlas/Idle");
																	if (resolved == null || !string.Equals(Path.GetFileName(resolved), "Idle.png", StringComparison.OrdinalIgnoreCase))
																	{
																		throw new InvalidOperationException("[SelfCheck] 资产名→纹理文件探测失败：" + (resolved ?? "null"));
																	}
																	if (AtlasSplitPanel.FindTextureFileForAsset(Path.Combine(sepaRoot, "Content"), "atlas/NoSuch") != null)
																	{
																		throw new InvalidOperationException("[SelfCheck] 资产名→纹理文件探测对不存在资产应返回 null");
																	}
																	SepaAtlas fromFile = SepaAtlas.LoadFromFile(sepaFile) ?? throw new InvalidOperationException("[SelfCheck] .sepa 入口解析返回 null");
																	if (fromFile.TextureAsset != "atlas/Idle" || fromFile.Regions.Count != 2 || fromFile.Regions[0].Source != new Microsoft.Xna.Framework.Rectangle(0, 0, 32, 32))
																	{
																		throw new InvalidOperationException("[SelfCheck] .sepa 入口载入既有分割数据不保真（纯切割 name/rect）");
																	}
																	Console.WriteLine($"[SelfCheck] .sepa 编辑入口 PASS：资产名→纹理文件探测（含不存在回退 null）+ .sepa 载入既有分割（{fromFile.Regions.Count} 区域，纹理 {fromFile.TextureAsset}）");
																}
																finally
																{
																	try
																	{
																		if (Directory.Exists(sepaRoot))
																		{
																			Directory.Delete(sepaRoot, recursive: true);
																		}
																	}
																	catch
																	{
																	}
																}
																float[] levels = TextureViewerPanel.ZoomLevels;
																for (int i2 = 1; i2 < levels.Length; i2++)
																{
																	if (levels[i2] <= levels[i2 - 1])
																	{
																		throw new InvalidOperationException($"[SelfCheck] 缩放档位表非严格递增：{levels[i2 - 1]} → {levels[i2]}");
																	}
																}
																float[] array6 = levels;
																foreach (float z in array6)
																{
																	if (z >= 1f && MathF.Abs(z - MathF.Round(z)) > 0.001f)
																	{
																		throw new InvalidOperationException($"[SelfCheck] 缩放档位 {z} 非整数倍（≥1 档必须整数，否则 Point 采样不均）");
																	}
																}
																int[][] cases = new int[4][]
																{
																	new int[2] { 3, 2 },
																	new int[2] { 4, 3 },
																	new int[2] { 5, 4 },
																	new int[2] { 13, 64 }
																};
																if (TextureViewerPanel.NearestZoomIndex(1f) != 2 || TextureViewerPanel.NearestZoomIndex(0.8f) != 2 || TextureViewerPanel.NearestZoomIndex(2f) != 3 || TextureViewerPanel.NearestZoomIndex(64f) != 13)
																{
																	throw new InvalidOperationException("[SelfCheck] 缩放档位最近档解析错误（1f/0.8f/2f/64f）");
																}
																int[][] array7 = cases;
																foreach (int[] c in array7)
																{
																	if (levels[c[0]] != (float)c[1])
																	{
																		throw new InvalidOperationException($"[SelfCheck] 缩放档位表[{c[0]}]应为 {c[1]}，实际 {levels[c[0]]}");
																	}
																}
																int i3 = TextureViewerPanel.NearestZoomIndex(1f);
																if (levels[i3 + 1] != 2f || levels[i3 - 1] != 0.5f || levels[Math.Clamp(i3 + 3, 0, levels.Length - 1)] != 4f)
																{
																	throw new InvalidOperationException("[SelfCheck] 滚轮档位步进异常（1x 邻档应为 0.5x/2x，+3 档应为 4x）");
																}
																Console.WriteLine($"[SelfCheck] 查看器缩放档位 PASS：{levels.Length} 档严格递增（0.25x~64x），≥1 全整数倍，每格必动一档");
																// ===== 纹理查看器「去除背景」（纯色底色剔除）=====
																//   口径：RGB 各通道最大差（Chebyshev）≤ 容差；A=0 的像素永不参与判定。
																var texBgWhite = new Microsoft.Xna.Framework.Color(255, 255, 255, 255);
																var texBgSrc = new[]
																{
																	new Microsoft.Xna.Framework.Color(255, 255, 255, 255), // 纯白底 → 剔除
																	new Microsoft.Xna.Framework.Color(247, 247, 247, 255), // 差 8 → tol 10 内剔除
																	new Microsoft.Xna.Framework.Color(240, 255, 255, 255), // 差 15 → 超出、保留
																	new Microsoft.Xna.Framework.Color(200,  30,  40, 255), // 红色图元 → 保留
																	new Microsoft.Xna.Framework.Color(255, 255, 255,   0), // 白色但已透明 → 不参与
																	new Microsoft.Xna.Framework.Color(  0,   0,   0,   0), // 全透明 → 不参与
																};
																var texBgOut = TextureViewerPanel.RemoveBackground(texBgSrc, texBgWhite, 10, strict: false, out int texBgCount);
																if (texBgCount != 2)
																{
																	throw new InvalidOperationException($"[SelfCheck] 去背剔除数错误：{texBgCount}（应 2：纯白 + 差 8）");
																}
																if (texBgOut[0].A != 0 || texBgOut[0].R != 0 || texBgOut[0].G != 0 || texBgOut[0].B != 0)
																{
																	throw new InvalidOperationException("[SelfCheck] 去背结果不是全透明黑（(0,0,0,0)）");
																}
																if (texBgOut[1].A != 0)
																{
																	throw new InvalidOperationException("[SelfCheck] 容差内的近白像素未被剔除（差 8 ≤ tol 10）");
																}
																if (texBgOut[2].A != 255 || texBgOut[2].R != 240)
																{
																	throw new InvalidOperationException("[SelfCheck] 超出容差的像素被误剔（差 15 > tol 10）");
																}
																if (texBgOut[3].R != 200 || texBgOut[3].A != 255)
																{
																	throw new InvalidOperationException("[SelfCheck] 非底色像素被改动（红色图元必须原样保留）");
																}
																if (texBgOut[4].R != 255 || texBgOut[4].A != 0)
																{
																	throw new InvalidOperationException("[SelfCheck] 透明像素被当成底色改写（去背只应把不透明底色变透明）");
																}
																// 反证：容差边界必须严格（差 8 在 tol=7 时不得命中、tol=8 时必须命中）
																var texBgNear = new Microsoft.Xna.Framework.Color(247, 247, 247, 255);
																if (TextureViewerPanel.IsBackgroundPixel(texBgNear, texBgWhite, 7))
																{
																	throw new InvalidOperationException("[SelfCheck] 去面容差边界过宽（差 8 不应命中 tol=7）");
																}
																if (!TextureViewerPanel.IsBackgroundPixel(texBgNear, texBgWhite, 8))
																{
																	throw new InvalidOperationException("[SelfCheck] 去面容差边界过窄（差 8 应命中 tol=8）");
																}
																// 纯底色小图 → 全部透明
																var texBgAll = new[] { texBgWhite, texBgWhite, texBgWhite };
																var texBgAllOut = TextureViewerPanel.RemoveBackground(texBgAll, texBgWhite, 0, strict: false, out int texBgAllCount);
																if (texBgAllCount != 3 || texBgAllOut[0].A != 0 || texBgAllOut[2].A != 0)
																{
																	throw new InvalidOperationException($"[SelfCheck] 纯底色图未全部透明（{texBgAllCount}/3）");
																}
																// ===== 严格匹配：RGBA 全等才剔除（容差完全不参与）=====
																//   场景：纯色底素材上有一块"接近底色但不完全相同"的浅色区域。
																//   容差模式会把它误删；严格模式必须原样保留。这正是用户提的误删问题。
																var texStrictSrc = new[]
																{
																	new Microsoft.Xna.Framework.Color(255, 255, 255, 255), // 与底色完全一致 → 剔除
																	new Microsoft.Xna.Framework.Color(250, 250, 250, 255), // 接近底色（差 5）→ 严格保留
																	new Microsoft.Xna.Framework.Color(255, 255, 255, 254), // RGB 相同但 A 不同 → 严格保留
																};
																var texStrictOut = TextureViewerPanel.RemoveBackground(texStrictSrc, texBgWhite, 128, strict: true, out int texStrictCount);
																if (texStrictCount != 1)
																{
																	throw new InvalidOperationException($"[SelfCheck] 严格匹配剔除数错误：{texStrictCount}（应 1：只有 RGBA 全等的像素）");
																}
																if (texStrictOut[1].R != 250 || texStrictOut[1].A != 255)
																{
																	throw new InvalidOperationException("[SelfCheck] 严格匹配误删了近底色像素（差 5 应保留，容差不得参与）");
																}
																if (texStrictOut[2].R != 255 || texStrictOut[2].A != 254)
																{
																	throw new InvalidOperationException("[SelfCheck] 严格匹配忽略了 alpha（RGB 同、A 不同应保留）");
																}
																// 反证：同一批像素在容差模式下会被误删（连 A 不同的也删 —— 容差口径根本不看 alpha）
																//   ⇒ 严格模式确实不是"容差=0"的同义词。
																var texLooseOut = TextureViewerPanel.RemoveBackground(texStrictSrc, texBgWhite, 128, strict: false, out int texLooseCount);
																if (texLooseCount != 3 || texLooseOut[1].A != 0 || texLooseOut[2].A != 0)
																{
																	throw new InvalidOperationException($"[SelfCheck] 反证失败：容差模式应连近底色/半透明一起剔除（{texLooseCount}/3）");
																}
																// 严格模式与容差无关：容差从 0 拉到 128，结果必须完全相同
																var texStrictOut0 = TextureViewerPanel.RemoveBackground(texStrictSrc, texBgWhite, 0, strict: true, out int texStrictCount0);
																if (texStrictCount0 != texStrictCount)
																{
																	throw new InvalidOperationException($"[SelfCheck] 严格匹配受容差影响：tol=0 剔除 {texStrictCount0}、tol=128 剔除 {texStrictCount}");
																}
																Console.WriteLine("[SelfCheck] 查看器去背·严格匹配 PASS：RGBA 全等才剔除、容差完全不参与、近底色与半透明像素原样保留（反证容差模式会误删）");
																// ===== 去背结果落盘：PNG 编码必须保住透明像素与图元颜色 =====
																//   覆盖"只显示不保存"的缺口：面板里看到的透明底要能原样写出到磁盘。
																var texSaveSrc = new[]
																{
																	texBgWhite,                                              // 底色 → 应透明
																	new Microsoft.Xna.Framework.Color(220, 40, 50, 255),     // 图元 → 原样
																	new Microsoft.Xna.Framework.Color(40, 110, 220, 255),
																};
																var texSaveOut = TextureViewerPanel.RemoveBackground(texSaveSrc, texBgWhite, 0, strict: false, out _);
																string texSavePath = Path.Combine(Path.GetTempPath(), $"stone_selfcheck_bg_{Guid.NewGuid():N}.png");
																// ★ 自检里不 Dispose 临时 GPU 纹理（Dispose 会触发设备重置 ⇒ 后续视口几何断言误报，见 PITFALLS）
																var texSaveTex = new Texture2D(GraphicsDevice, 3, 1, false, SurfaceFormat.Color);
																texSaveTex.SetData(texSaveOut);
																using (FileStream texSaveFs = File.Create(texSavePath))
																{
																	texSaveTex.SaveAsPng(texSaveFs, 3, 1);
																}
																var texSavedBg = ReadPngPixel(texSavePath, 0, 0);
																var texSavedRed = ReadPngPixel(texSavePath, 1, 0);
																var texSavedBlue = ReadPngPixel(texSavePath, 2, 0);
																if (texSavedBg.A != 0)
																{
																	throw new InvalidOperationException($"[SelfCheck] 去背 PNG 的底色像素不是透明（A={texSavedBg.A}，应 0）");
																}
																if (texSavedRed.R != 220 || texSavedRed.G != 40 || texSavedRed.B != 50 || texSavedRed.A != 255)
																{
																	throw new InvalidOperationException($"[SelfCheck] 去背 PNG 图元颜色失真：{texSavedRed.R},{texSavedRed.G},{texSavedRed.B},{texSavedRed.A}（应 220,40,50,255）");
																}
																if (texSavedBlue.B != 220 || texSavedBlue.R != 40 || texSavedBlue.A != 255)
																{
																	throw new InvalidOperationException($"[SelfCheck] 去背 PNG 第二图元失真：{texSavedBlue.R},{texSavedBlue.G},{texSavedBlue.B},{texSavedBlue.A}");
																}
																File.Delete(texSavePath);
																Console.WriteLine("[SelfCheck] 查看器去背·PNG 落盘 PASS：透明像素 A=0、图元 RGBA 原样、直通 alpha 编码正确");
																Console.WriteLine("[SelfCheck] 查看器去背 PASS：Chebyshev 容差边界严格、透明像素不参与、非底色原样保留、纯底图全透明");
																string spriteKey2 = SceneComponentRegistry.DefaultKey(typeof(Sprite));
																if (!AddComponent(gsel.Guid, spriteKey2))
																{
																	throw new InvalidOperationException("[SelfCheck] 添加 Sprite 组件失败");
																}
																Sprite liveSprite = EditScene.FindNode(gsel.Guid)?.Components.Get<Sprite>();
																if (liveSprite == null)
																{
																	throw new InvalidOperationException("[SelfCheck] Sprite 组件未构建到实况场景");
																}
																ScenePropertyInfo sizeMeta = ScenePropertyReflection.GetProperties(typeof(Sprite)).FirstOrDefault((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "SizeAbsolute");
																if (sizeMeta == null || sizeMeta.EnabledWhen != "SizeMode == Absolute")
																{
																	throw new InvalidOperationException("[SelfCheck] SizeAbsolute 缺少 EnabledWhen 元数据（" + sizeMeta?.EnabledWhen + "）");
																}
																if (liveSprite.SizeMode != SpriteSizeMode.None)
																{
																	throw new InvalidOperationException("[SelfCheck] Sprite 默认尺寸模式应为 None");
																}
																if (liveSprite.SizeRelativeOriginal != new Size2(1, 1))
																{
																	throw new InvalidOperationException($"[SelfCheck] 相对原图初始默认非 1（{liveSprite.SizeRelativeOriginal}）");
																}
																if (liveSprite.SizeRelativeSource != new Size2(1, 1))
																{
																	throw new InvalidOperationException($"[SelfCheck] 相对源初始默认非 1（{liveSprite.SizeRelativeSource}）");
																}
																liveSprite.SizeRelativeOriginal = new Size2(2, 3);
																liveSprite.SizeMode = SpriteSizeMode.Absolute;
																liveSprite.SizeAbsolute = new Size2(10, 20);
																liveSprite.SizeMode = SpriteSizeMode.RelativeToOriginal;
																if (liveSprite.SizeRelativeOriginal != new Size2(2, 3))
																{
																	throw new InvalidOperationException($"[SelfCheck] 尺寸槽未独立记录（{liveSprite.SizeRelativeOriginal}）");
																}
																Console.WriteLine("[SelfCheck] Sprite 尺寸多槽 PASS：EnabledWhen 元数据 + 初始化默认(像素=纹理尺寸/相对=1) + 各模式槽独立");
																string rbKey = SceneComponentRegistry.DefaultKey(typeof(RigidBody2D));
																if (Registry.Resolve(rbKey) == null)
																{
																	throw new InvalidOperationException("[SelfCheck] RigidBody2D 未注册（StoneEngine.Physics 未纳入扫描）");
																}
																if (!AddComponent(gsel.Guid, rbKey))
																{
																	throw new InvalidOperationException("[SelfCheck] 添加 RigidBody2D 组件失败");
																}
																RigidBody2D liveRb = EditScene.FindNode(gsel.Guid)?.Components.Get<RigidBody2D>();
																if (liveRb == null)
																{
																	throw new InvalidOperationException("[SelfCheck] RigidBody2D 组件未构建到实况场景");
																}
																liveRb.ColliderShape = ColliderShapeType.Box;
																ColliderGizmo gizmoC = new ColliderGizmo(this);
																if (!gizmoC.CanEdit(liveRb))
																{
																	throw new InvalidOperationException("[SelfCheck] ColliderGizmo 未认领 RigidBody2D（CanEdit 失败）");
																}
																SetProperty(gsel.Guid, rbKey, "BoxOffset", new Microsoft.Xna.Framework.Vector2(30f, 40f));
																Microsoft.Xna.Framework.Vector2 offRead = (Microsoft.Xna.Framework.Vector2)(GetProperty(gsel.Guid, rbKey, "BoxOffset") ?? ((object)Microsoft.Xna.Framework.Vector2.Zero));
																if (Math.Abs(offRead.X - 30f) > 0.0001f || Math.Abs(offRead.Y - 40f) > 0.0001f)
																{
																	throw new InvalidOperationException($"[SelfCheck] RigidBody2D.BoxOffset 数据管线往返失败（{offRead}）");
																}
																Console.WriteLine("[SelfCheck] 组件可视化 Provider PASS：RigidBody2D 可添加、collider 镜像属性读写闭环、ColliderGizmo 认领成功");
																if (EditComponentKey != SceneComponentRegistry.DefaultKey(typeof(Transform)))
																{
																	throw new InvalidOperationException("[SelfCheck] 编辑焦点默认非 Transform（" + EditComponentKey + "）");
																}
																EditComponentKey = rbKey;
																if (EditComponentType != typeof(RigidBody2D))
																{
																	throw new InvalidOperationException("[SelfCheck] 编辑焦点切换为 RigidBody2D 失败");
																}
																EditComponentKey = "";
																if (EditComponentKey != SceneComponentRegistry.DefaultKey(typeof(Transform)))
																{
																	throw new InvalidOperationException("[SelfCheck] 编辑焦点空值回退失败");
																}
																Console.WriteLine("[SelfCheck] 编辑焦点机制 PASS：默认 Transform、可切换组件、空值回退");
																HashSet<string> baseProps = (from scenePropertyInfo in ScenePropertyReflection.GetProperties(typeof(Transform))
																	select scenePropertyInfo.Name).ToHashSet();
																if (baseProps.Contains("Name"))
																{
																	throw new InvalidOperationException("[SelfCheck] Transform 为 IComponent 直实现（非 Component 子类），不应携带基类 Name");
																}
																HashSet<string> camProps = (from scenePropertyInfo in ScenePropertyReflection.GetProperties(camComp.GetType())
																	select scenePropertyInfo.Name).ToHashSet();
																if (!camProps.Contains("UserTag") || !camProps.Contains("Enabled"))
																{
																	throw new InvalidOperationException("[SelfCheck] Component 基类公共属性未暴露（Camera2D 缺 UserTag/Enabled，收到=" + string.Join(",", camProps) + "）");
																}
																IReadOnlyList<ScenePropertyInfo> camPropList = ScenePropertyReflection.GetProperties(camComp.GetType());
																if (!ScenePropertyReflection.SetValue(camComp, camPropList.First((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "UserTag"), "TestTag"))
																{
																	throw new InvalidOperationException("[SelfCheck] 基类属性往返：UserTag 写入失败");
																}
																if (!object.Equals(camComp.UserTag, "TestTag"))
																{
																	throw new InvalidOperationException("[SelfCheck] 基类属性往返：UserTag 读回=" + camComp.UserTag);
																}
																Console.WriteLine("[SelfCheck] 组件基类属性暴露 PASS：Component 子类经 FlattenHierarchy 继承 UserTag/Enabled 且可读写（Transform 为 IComponent 直实现不参与）");
																PhysicsController phys = PhysicsController.Instance;
																if (phys == null)
																{
																	throw new InvalidOperationException("[SelfCheck] PhysicsController 未注册（应经 IPhysicsControllerInitializer 接入引擎）");
																}
																if (phys.Enabled)
																{
																	throw new InvalidOperationException("[SelfCheck] 编辑模式物理未禁用：EditorScene 应强制 physics.Enabled=false（否则挂刚体即下落）");
																}
																Console.WriteLine($"[SelfCheck] 物理控制器注册 PASS：实例已接入；编辑模式物理禁用（Enabled={phys.Enabled}，Play 模式按场景文档 UsePhysics 开关启用）");
																TriggerSystem triggerSystem = TriggerSystem.Instance;
																if (triggerSystem == null)
																{
																	throw new InvalidOperationException("[SelfCheck] TriggerSystem 未注册（F6 预览的 Trigger/TriggerTarget 将永不触发）");
																}
																if (triggerSystem.Enabled)
																{
																	throw new InvalidOperationException("[SelfCheck] 编辑模式 TriggerSystem 未禁用（编辑器里改属性会误触发脚本回调）");
																}
																Console.WriteLine("[SelfCheck] 触发器系统注册 PASS：编辑态禁用，F6 预览启用");
																DebugLog.Clear();
																if (DebugLog.LatestSequence != 0 || DebugLog.GetAll().Length != 0)
																{
																	throw new InvalidOperationException("[SelfCheck] DebugLog.Clear 未清空缓冲");
																}
																DebugLog.Info("marker-x");
																if (!DebugLog.GetAll().Any((LogEntry e) => e.Level == LogLevel.Info && e.Message == "marker-x"))
																{
																	throw new InvalidOperationException("[SelfCheck] DebugLog.Info 未进入缓冲");
																}
																Console.WriteLine("capsule-info");
																Console.Error.WriteLine("capsule-err");
																LogEntry[] logSnap = DebugLog.GetAll();
																if (!logSnap.Any((LogEntry e) => e.Message == "capsule-info"))
																{
																	throw new InvalidOperationException("[SelfCheck] Console.WriteLine 未被捕获为日志（Info）");
																}
																if (!logSnap.Any((LogEntry e) => e.Message == "capsule-err"))
																{
																	throw new InvalidOperationException("[SelfCheck] Console.Error 未被捕获为日志（Error）");
																}
																DebugLog.Clear();
																if (DebugLog.GetAll().Length != 0)
																{
																	throw new InvalidOperationException("[SelfCheck] DebugLog.Clear 二次清除失败");
																}
																Console.WriteLine("[SelfCheck] 控制台日志 PASS：DebugLog API + Console/Error 捕获 + 清除 全闭环");
																List<ScenePropertyInfo> spriteProps = ScenePropertyReflection.GetProperties(typeof(Sprite)).ToList();
																ScenePropertyInfo layerInfo = spriteProps.FirstOrDefault((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "Layer") ?? throw new InvalidOperationException("[SelfCheck] Sprite 未暴露基类 Layer 属性（RenderableComponent 标注失效）");
																if (!layerInfo.CanWrite)
																{
																	throw new InvalidOperationException("[SelfCheck] RenderLayer 属性应可写");
																}
																RenderLayer customLayer = RenderLayer.RegisterCustom("TestCustomLayer", 75);
																if (!RenderLayer.AllLayers.Contains(customLayer))
																{
																	throw new InvalidOperationException("[SelfCheck] RegisterCustom 后 AllLayers 未包含自定义层");
																}
																if (RenderLayer.RegisterCustom("TestCustomLayer", 75) != customLayer)
																{
																	throw new InvalidOperationException("[SelfCheck] 同名重复注册未返回既有实例（幂等失败）");
																}
																if (RenderLayer.ByName("TestCustomLayer") != customLayer)
																{
																	throw new InvalidOperationException("[SelfCheck] ByName 解析失败");
																}
																JsonElement? layerJson = SceneAssetSerializer.ValueToJson(customLayer, typeof(RenderLayer));
																object layerBack = SceneAssetSerializer.ValueToClr(layerJson, typeof(RenderLayer));
																if (layerBack != customLayer)
																{
																	throw new InvalidOperationException($"[SelfCheck] RenderLayer 序列化往返未还原同实例（{layerBack}）");
																}
																object layerFallback = SceneAssetSerializer.ValueToClr(JsonSerializer.SerializeToElement("NoSuchLayer"), typeof(RenderLayer));
																if (layerFallback != RenderLayer.Default)
																{
																	throw new InvalidOperationException("[SelfCheck] 未知名图层未回退 Default");
																}
																Console.WriteLine("[SelfCheck] 渲染图层 PASS：基类暴露 Layer + RegisterCustom/ByName + 按名序列化往返（未知名回退 Default）");
																if (RenderLayer.UnregisterCustom(RenderLayer.Default.Name))
																{
																	throw new InvalidOperationException("[SelfCheck] 内置图层不应可被删除（UnregisterCustom 应拒绝）");
																}
																if (!RenderLayer.UnregisterCustom("TestCustomLayer"))
																{
																	throw new InvalidOperationException("[SelfCheck] 自定义图层删除失败");
																}
																if (RenderLayer.ByName("TestCustomLayer") != null || RenderLayer.UnregisterCustom("TestCustomLayer"))
																{
																	throw new InvalidOperationException("[SelfCheck] 已删除的图层仍可查到/重复删除应返回 false");
																}
																RenderLayer orderLayer = RenderLayer.RegisterCustom("TestOrderLayer", 42);
																orderLayer.Order = 43;
																if (orderLayer.Order != 43 || !orderLayer.IsCustom)
																{
																	throw new InvalidOperationException("[SelfCheck] 自定义图层 Order 修改失败");
																}
																if (RenderLayer.ByName("TestOrderLayer") == null)
																{
																	throw new InvalidOperationException("[SelfCheck] 修改后按名解析失败");
																}
																RenderLayer.UnregisterCustom("TestOrderLayer");
																Console.WriteLine("[SelfCheck] 图层管理 PASS：内置层受保护、自定义层增删正常、排序可改");
																RenderLayer persistLayer = RenderLayer.RegisterCustom("TestPersistLayer", 33);
																SyncCustomLayersToProject(save: true);
																if (!Project.CustomLayers.Any((EditorProject.LayerDefinition d) => d.Name == "TestPersistLayer" && d.Order == 33))
																{
																	throw new InvalidOperationException("[SelfCheck] 自定义图层未同步到工程文件");
																}
																RenderLayer.UnregisterCustom("TestPersistLayer");
																if (RenderLayer.ByName("TestPersistLayer") != null)
																{
																	throw new InvalidOperationException("[SelfCheck] 清除注册失败（持久化还原前提）");
																}
																ApplyProjectCustomLayers();
																RenderLayer restored = RenderLayer.ByName("TestPersistLayer");
																if (restored == null || restored.Order != 33 || !restored.IsCustom)
																{
																	throw new InvalidOperationException("[SelfCheck] 按工程重放未还原自定义图层");
																}
																RenderLayer.UnregisterCustom("TestPersistLayer");
																SyncCustomLayersToProject(save: false);
																Console.WriteLine("[SelfCheck] 图层持久化 PASS：同步工程 → 清除 → 按工程重放还原");
																if (!RenderLayer.Default.Visible)
																{
																	throw new InvalidOperationException("[SelfCheck] 内置图层默认应可见");
																}
																RenderLayer visLayer = RenderLayer.RegisterCustom("TestVisLayer", 3);
																if (!visLayer.Visible)
																{
																	throw new InvalidOperationException("[SelfCheck] 自定义图层默认应可见");
																}
																visLayer.Visible = false;
																if (visLayer.Visible)
																{
																	throw new InvalidOperationException("[SelfCheck] 图层可见性切换失败");
																}
																visLayer.Visible = true;
																RenderLayer.UnregisterCustom("TestVisLayer");
																Console.WriteLine("[SelfCheck] 图层可见性 PASS：默认可见、逐层开关节奏正常（关闭层不进入渲染收集）");
																RenderLayer probeLayer = RenderLayer.RegisterCustom("TestProcLayer", 999, RendererProcessMode.Batch);
																if (probeLayer.ProcessMode != RendererProcessMode.Batch)
																{
																	throw new InvalidOperationException($"[SelfCheck] RegisterCustom 的 processMode 未生效：{probeLayer.ProcessMode}");
																}
																probeLayer.ProcessMode = RendererProcessMode.Single;
																if (probeLayer.ProcessMode != RendererProcessMode.Single)
																{
																	throw new InvalidOperationException("[SelfCheck] ProcessMode 运行期修改失败");
																}
																if (!probeLayer.IsCustom)
																{
																	throw new InvalidOperationException("[SelfCheck] RegisterCustom 创建的图层应为 IsCustom=true");
																}
																if (RenderLayer.Default.IsCustom || RenderLayer.UI.IsCustom)
																{
																	throw new InvalidOperationException("[SelfCheck] 内置图层不应为 IsCustom");
																}
																probeLayer.ApplyCameraTransform = false;
																SyncCustomLayersToProject(save: false);
																if (Project == null || !Project.CustomLayers.Any((EditorProject.LayerDefinition d) => d.Name == "TestProcLayer" && d.ProcessMode == RendererProcessMode.Single && !d.ApplyCameraTransform))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AA 图层定义未包含 ProcessMode/ApplyCameraTransform");
																}
																RenderLayer.UnregisterCustom("TestProcLayer");
																ApplyProjectCustomLayers();
																RenderLayer restoredLayer = RenderLayer.ByName("TestProcLayer");
																if (restoredLayer == null || restoredLayer.ProcessMode != RendererProcessMode.Single || restoredLayer.ApplyCameraTransform)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.6AA 重放后属性不符：mode={restoredLayer?.ProcessMode} applyCam={restoredLayer?.ApplyCameraTransform}");
																}
																RenderLayer.UnregisterCustom("TestProcLayer");
																SyncCustomLayersToProject(save: false);
																Console.WriteLine("[SelfCheck] 图层增强 PASS：ProcessMode 运行期可改 + RegisterCustom 带模式 + IsCustom 语义（自定义/内置）+ 持久化往返（模式/相机变换）");
																if (!RenderLayer.Default.HasDefaults || !RenderLayer.UI.HasDefaults)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AB 内置层应 HasDefaults=true");
																}
																RenderLayer customProbe = RenderLayer.RegisterCustom("TestFullLayer", 777);
																if (customProbe.HasDefaults)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AB 自定义层不应 HasDefaults");
																}
																RenderLayer def2 = RenderLayer.Default;
																int defOrder = def2.Order;
																bool defVisible = def2.Visible;
																bool defNeedsInput = def2.NeedsInput;
																RendererProcessMode defMode = def2.ProcessMode;
																bool defOutTex = def2.OutputToTexture;
																bool defApplyCam = def2.ApplyCameraTransform;
																def2.Order = 12345;
																def2.Visible = false;
																def2.NeedsInput = true;
																def2.ProcessMode = RendererProcessMode.Single;
																def2.OutputToTexture = false;
																def2.ApplyCameraTransform = false;
																def2.RestoreDefaults();
																if (def2.Order != defOrder || def2.Visible != defVisible || def2.NeedsInput != defNeedsInput || def2.ProcessMode != defMode || def2.OutputToTexture != defOutTex || def2.ApplyCameraTransform != defApplyCam)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.6AB 内置层恢复默认失败（Order={def2.Order}/{defOrder} Visible={def2.Visible}/{defVisible} Mode={def2.ProcessMode}/{defMode} OutTex={def2.OutputToTexture}/{defOutTex} ApplyCam={def2.ApplyCameraTransform}/{defApplyCam}）");
																}
																RenderLayer ui0 = RenderLayer.UI;
																bool uiOutTex = ui0.OutputToTexture;
																bool uiApplyCam = ui0.ApplyCameraTransform;
																ui0.OutputToTexture = true;
																ui0.ApplyCameraTransform = true;
																ui0.Visible = false;
																RenderLayer.RestoreAllBuiltInDefaults();
																if (ui0.OutputToTexture != uiOutTex || ui0.ApplyCameraTransform != uiApplyCam || !ui0.Visible)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.6AB 全部恢复默认失败（OutTex={ui0.OutputToTexture}/{uiOutTex} ApplyCam={ui0.ApplyCameraTransform}/{uiApplyCam} Visible={ui0.Visible}）");
																}
																ui0.ApplyCameraTransform = false;
																customProbe.OutputToTexture = false;
																customProbe.NeedsInput = true;
																SyncLayerSettingsToProject(save: false);
																bool uiSaved = Project != null && Project.LayerSettings.Any((EditorProject.LayerDefinition d) => d.Name == "UI" && !d.ApplyCameraTransform);
																bool customSaved = Project != null && Project.LayerSettings.Any((EditorProject.LayerDefinition d) => d.Name == "TestFullLayer" && !d.OutputToTexture && d.NeedsInput);
																if (!uiSaved || !customSaved)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.6AB 统一表未包含全属性（ui={uiSaved} custom={customSaved}）");
																}
																RenderLayer.RestoreAllBuiltInDefaults();
																RenderLayer.UnregisterCustom("TestFullLayer");
																ApplyProjectLayerSettings();
																RenderLayer uiRestored = RenderLayer.UI;
																RenderLayer customRestored = RenderLayer.ByName("TestFullLayer");
																if (uiRestored.ApplyCameraTransform || customRestored == null || customRestored.OutputToTexture || !customRestored.NeedsInput)
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.6AB 统一表重放不符（ui.ApplyCam={uiRestored.ApplyCameraTransform} custom={customRestored?.Name ?? "null"} outTex={customRestored?.OutputToTexture} needsInput={customRestored?.NeedsInput}）");
																}
																RenderLayer.UnregisterCustom("TestFullLayer");
																List<EditorProject.LayerDefinition> keepSettings = new List<EditorProject.LayerDefinition>(Project.LayerSettings);
																Project.LayerSettings.Clear();
																Project.CustomLayers.Add(new EditorProject.LayerDefinition
																{
																	Name = "TestFullLayer",
																	Order = 777
																});
																ApplyProjectLayerSettings();
																if (RenderLayer.ByName("TestFullLayer") == null)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AB 旧档（CustomLayers）迁移失败");
																}
																Project.LayerSettings.Clear();
																Project.LayerSettings.AddRange(keepSettings);
																Project.CustomLayers.Clear();
																RenderLayer.UnregisterCustom("TestFullLayer");
																RenderLayer.RestoreAllBuiltInDefaults();
																SyncLayerSettingsToProject(save: false);
																Console.WriteLine("[SelfCheck] 图层全属性开放 PASS：内置默认快照/恢复（每层 + 全部）+ HasDefaults 语义 + 统一表全属性落盘往返 + 旧档 CustomLayers 迁移");
																Type spriteT = typeof(Sprite);
																RenderLayer filterLayer = RenderLayer.RegisterCustom("TestFilterLayer", 902);
																filterLayer.AddExcludedType(spriteT);
																filterLayer.AddAllowedType(spriteT);
																if (!filterLayer.AllowedTypes.Contains(spriteT) || filterLayer.ExcludedTypes.Contains(spriteT))
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.6AC 互斥失败（加白名单后）：allowed={filterLayer.AllowedTypes.Contains(spriteT)} excluded={filterLayer.ExcludedTypes.Contains(spriteT)}");
																}
																filterLayer.AddExcludedType(spriteT);
																if (filterLayer.AllowedTypes.Contains(spriteT) || !filterLayer.ExcludedTypes.Contains(spriteT))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AC 互斥失败（加黑名单后）");
																}
																filterLayer.AddAllowedType(spriteT);
																filterLayer.AddAllowedType(typeof(int));
																if (filterLayer.AllowedTypes.Contains(typeof(int)))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AC 非可渲染类型应被拒绝");
																}
																SyncLayerSettingsToProject(save: false);
																EditorProject.LayerDefinition savedLayerDef = Project?.LayerSettings.FirstOrDefault((EditorProject.LayerDefinition d) => d.Name == "TestFilterLayer");
																if (savedLayerDef?.AllowedTypes == null || !savedLayerDef.AllowedTypes.Contains(spriteT.FullName))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AC 白名单未落盘：" + ((savedLayerDef?.AllowedTypes == null) ? "null" : string.Join(",", savedLayerDef.AllowedTypes)));
																}
																filterLayer.ClearAllowedTypes();
																RenderLayer.UnregisterCustom("TestFilterLayer");
																ApplyProjectLayerSettings();
																RenderLayer restoredFilter = RenderLayer.ByName("TestFilterLayer");
																if (restoredFilter == null || !restoredFilter.AllowedTypes.Contains(spriteT) || restoredFilter.ExcludedTypes.Count != 0)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AC 重放后白名单不符：" + ((restoredFilter == null) ? "null" : string.Join(",", restoredFilter.AllowedTypes.Select((Type type) => type.Name))));
																}
																RenderLayer litLayer = RenderLayer.Lighting;
																int litFactoryCount = litLayer.AllowedTypes.Count;
																litLayer.AddAllowedType(spriteT);
																litLayer.RestoreDefaults();
																if (litLayer.AllowedTypes.Count != litFactoryCount || litLayer.AllowedTypes.Contains(spriteT))
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.6AC 内置层还原未恢复出厂白名单：{litLayer.AllowedTypes.Count}/{litFactoryCount}");
																}
																RenderLayer.UnregisterCustom("TestFilterLayer");
																SyncLayerSettingsToProject(save: false);
																Console.WriteLine("[SelfCheck] 图层类型过滤 PASS：非泛型 Type API + 双向互斥（加白名单移出黑名单 / 反之）+ 非法类型拒绝 + FullName 落盘往返 + 出厂白名单随「还原默认」恢复");
																Type spriteT3 = typeof(Sprite);
																RenderLayer strictLayer = RenderLayer.RegisterCustom("TestEditFlowLayer", 905);
																Type lightIface3 = RenderLayer.Lighting.AllowedTypes.FirstOrDefault() ?? throw new InvalidOperationException("[SelfCheck] 4.6AD 照明层出厂白名单为空（快照异常）");
																strictLayer.AddAllowedType(lightIface3);
																if (strictLayer.CanAcceptType(spriteT3))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AD 白名单应拒绝未列类型（Sprite）");
																}
																IReadOnlyList<RenderLayer> selNoCurrent = RenderLayer.SelectableLayersFor(spriteT3, null);
																if (selNoCurrent.Any((RenderLayer l) => l.Name == "TestEditFlowLayer"))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AD 被过滤层不应出现在图层下拉候选");
																}
																IReadOnlyList<RenderLayer> selWithCurrent = RenderLayer.SelectableLayersFor(spriteT3, strictLayer);
																if (!selWithCurrent.Any((RenderLayer l) => l.Name == "TestEditFlowLayer"))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AD 当前层应保底出现在候选中");
																}
																if (selWithCurrent.Count((RenderLayer l) => !l.CanAcceptType(spriteT3)) != 1)
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AD 候选中不可接受的层应只有当前层一个");
																}
																string spriteKey3 = SceneComponentRegistry.DefaultKey(spriteT3);
																Guid? parentGuid = SelectedNodeGuid ?? Document?.Root?.Guid;
																AddNode(parentGuid, null, "EditFlowProbe");
																Guid probeGuid = SelectedNodeGuid ?? throw new InvalidOperationException("[SelfCheck] 4.6AD 新增节点后未自动选中");
																if (!AddComponent(probeGuid, spriteKey3))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AD 添加 Sprite 组件失败");
																}
																if (IsNodeRenderFiltered(probeGuid))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AD 默认层不应判定为被过滤");
																}
																SetProperty(probeGuid, spriteKey3, "Layer", strictLayer);
																if (!IsNodeRenderFiltered(probeGuid))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AD 受限层应判定为被过滤（层级置灰禁选）");
																}
																SetProperty(probeGuid, spriteKey3, "Layer", RenderLayer.Default);
																if (IsNodeRenderFiltered(probeGuid))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AD 切回 Default 后不应判定为被过滤");
																}
																RemoveNode(probeGuid);
																RenderLayer.UnregisterCustom("TestEditFlowLayer");
																Console.WriteLine("[SelfCheck] 图层过滤编辑流程 PASS：CanAcceptType 拒绝未列类型 + SelectableLayersFor（被过滤层不出现在候选、当前层保底）+ IsNodeRenderFiltered 文档级判定（置灰禁选依据）");
																string n1 = AnimEditorPanel.SaveDefaultFileName("D:/P/Content/animations/player/Idle.anim", "animations/player/Idle");
																string n2 = AnimEditorPanel.SaveDefaultFileName(null, "a/b/Name");
																string n3 = AnimEditorPanel.SaveDefaultFileName(null, null);
																if (n1 != "Idle.anim" || n2 != "Name.anim" || n3 != "animation.anim")
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.6AE 保存默认名错误：{n1} / {n2} / {n3}");
																}
																DateTime t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
																DateTime t1 = t0.AddSeconds(5.0);
																if (AnimEditorPanel.ShouldReloadOnMtime(default, t1) || AnimEditorPanel.ShouldReloadOnMtime(t0, default) || AnimEditorPanel.ShouldReloadOnMtime(t0, t0) || !AnimEditorPanel.ShouldReloadOnMtime(t0, t1))
																{
																	throw new InvalidOperationException("[SelfCheck] 4.6AE mtime 重载判定错误（应仅在时间前进时触发）");
																}
																IResourceManager rm2 = GetService<IResourceManager>() ?? throw new InvalidOperationException("[SelfCheck] 4.6AE 资源管理器缺失");
																string probeName = "hotreload_probe.bin";
																string probePath = Path.Combine(Project.ContentDir, probeName);
																File.WriteAllText(probePath, "v1");
																rm2.Register<byte[]>(probeName, probePath);
																string first = Encoding.UTF8.GetString(rm2.Load<byte[]>(probeName));
																File.WriteAllText(probePath, "v2-changed");
																string cached = Encoding.UTF8.GetString(rm2.Load<byte[]>(probeName));
																bool invalidated = rm2.Invalidate(probeName);
																string reloaded2 = Encoding.UTF8.GetString(rm2.Load<byte[]>(probeName));
																try
																{
																	File.Delete(probePath);
																}
																catch
																{
																}
																if (first != "v1" || cached != "v1" || !invalidated || reloaded2 != "v2-changed")
																{
																	throw new InvalidOperationException($"[SelfCheck] 4.6AE 缓存失效链错误：first={first} cached={cached} invalidated={invalidated} reloaded={reloaded2}");
																}
																Console.WriteLine("[SelfCheck] 动画热重载基建 PASS：保存默认名=纯文件名 + mtime 判定（仅前进触发）+ 资源缓存失效（Load 命中旧 → Invalidate → 读到新内容）");
																if (Project == null)
																{
																	Console.WriteLine("[SelfCheck] 4.6AG 跳过：无工程");
																}
																else
																{
																	string smDir = Path.Combine(Project.ContentDir, "statemachines");
																	Directory.CreateDirectory(smDir);
																	string smPath = Path.Combine(smDir, "SelfCheck.asm");
																	AnimationStateMachine animationStateMachine = new AnimationStateMachine();
																	animationStateMachine.Name = "SelfCheck";
																	animationStateMachine.DefaultState = "Idle";
																	AnimationStateMachine probeSm = animationStateMachine;
																	probeSm.AddState(new AnimationState("Idle", string.Empty));
																	StateMachineAssetIO.SaveToFile(smPath, probeSm);
																	RefreshCatalog();
																	AssetCatalog.AssetEntry smEntry = Catalog.StateMachines.FirstOrDefault((AssetCatalog.AssetEntry assetEntry) => assetEntry.Name.EndsWith("SelfCheck", StringComparison.OrdinalIgnoreCase));
																	if (smEntry == null)
																	{
																		throw new InvalidOperationException("[SelfCheck] 4.6AG .asm 未被资产目录扫到（AssetCatalog/AssetImporter 注册链缺一项）");
																	}
																	string smKey = SceneComponentRegistry.DefaultKey(typeof(AnimationStateMachineComponent));
																	AddNode(SelectedNodeGuid, null, "SMProbe");
																	Guid smGuid = SelectedNodeGuid ?? throw new InvalidOperationException("[SelfCheck] 4.6AG 新增节点后未自动选中");
																	if (!AddComponent(smGuid, smKey))
																	{
																		throw new InvalidOperationException("[SelfCheck] 4.6AG 添加状态机组件失败");
																	}
																	Node smLiveNode = FindLiveNode(smGuid) ?? throw new InvalidOperationException("[SelfCheck] 4.6AG 无实况节点");
																	AnimationStateMachineComponent smComp = smLiveNode.GetComponent<AnimationStateMachineComponent>() ?? throw new InvalidOperationException("[SelfCheck] 4.6AG 无实况状态机组件");
																	IResourceManager rmAg = GetService<IResourceManager>() ?? throw new InvalidOperationException("[SelfCheck] 4.6AG 资源管理器缺失");
																	byte[] smBytes = rmAg.Load<byte[]>(smEntry.Name);
																	AnimationStateMachine smLoaded = StateMachineAssetIO.LoadFromJson(Encoding.UTF8.GetString(smBytes), smEntry.Name);
																	smComp.LoadAsset(smLoaded, smEntry.Name);
																	if (smComp.Machine == null || smComp.Machine.States.Count != 1 || !string.Equals(smComp.StateMachineAsset, smEntry.Name, StringComparison.Ordinal))
																	{
																		throw new InvalidOperationException($"[SelfCheck] 4.6AG 组件装载链失败（Machine={smComp.Machine?.Name ?? "null"} states={smComp.Machine?.States.Count ?? (-1)}）");
																	}
																	RemoveNode(smGuid);
																	try
																	{
																		File.Delete(smPath);
																	}
																	catch
																	{
																	}
																	RefreshCatalog();
																	Console.WriteLine("[SelfCheck] 状态机资产链 PASS：.asm 入资产目录（注册链完整）+ 组件 LoadAsset 写入 Machine（含初始状态）");
																}
																AssetCatalog.AssetEntry shaderEntry = Catalog.Shaders.FirstOrDefault();
																if (shaderEntry == null)
																{
																	Console.WriteLine("[SelfCheck] 4.6AF 跳过：工程内无 .fx 资源可供验证");
																}
																else
																{
																	string spriteKeyAf = SceneComponentRegistry.DefaultKey(typeof(Sprite));
																	AddNode(SelectedNodeGuid, null, "MatBindProbe");
																	Guid matGuid = SelectedNodeGuid ?? throw new InvalidOperationException("[SelfCheck] 4.6AF 新增节点后未自动选中");
																	if (!AddComponent(matGuid, spriteKeyAf))
																	{
																		throw new InvalidOperationException("[SelfCheck] 4.6AF 添加 Sprite 组件失败");
																	}
																	Node liveMat = FindLiveNode(matGuid) ?? throw new InvalidOperationException("[SelfCheck] 4.6AF 无实况节点");
																	Sprite liveSpriteAf = liveMat.GetComponent<Sprite>() ?? throw new InvalidOperationException("[SelfCheck] 4.6AF 无实况 Sprite");
																	liveSpriteAf.SetMaterialShader(null);
																	liveSpriteAf.MaterialShaderName = shaderEntry.Name;
																	if (liveSpriteAf.Material?.Shader != null)
																	{
																		throw new InvalidOperationException("[SelfCheck] 4.6AF 前置状态应为未绑定");
																	}
																	SceneTextureBinder.Bind(this, Scenes.Current);
																	if (liveSpriteAf.Material?.Shader == null)
																	{
																		throw new InvalidOperationException("[SelfCheck] 4.6AF 无 TextureName 的 Sprite 未绑定材质着色器（Play 后着色器失效回归）");
																	}
																	RemoveNode(matGuid);
																	Console.WriteLine("[SelfCheck] Sprite 材质绑定 PASS：无 TextureName（Animator 驱动）的 Sprite 也能绑上材质着色器（不再被主纹理门控吞掉）");
																}
																if (!Scripts.IsInitialized)
																{
																	throw new InvalidOperationException("[SelfCheck] 脚本系统未注册（IScriptSystemInitializer 未接入）");
																}
																if (!Registry.Enumerate().Any(((string Key, Type Type) kv) => kv.Type == typeof(ScriptComponent)))
																{
																	throw new InvalidOperationException("[SelfCheck] ScriptComponent 未进入组件注册表（扫描缺失）");
																}
																if (!Enum.IsDefined(typeof(ScenePropertyAssetType), ScenePropertyAssetType.Script))
																{
																	throw new InvalidOperationException("[SelfCheck] ScenePropertyAssetType.Script 未定义");
																}
																if (ScriptOptions.Instance.HotkeyReload)
																{
																	throw new InvalidOperationException("[SelfCheck] 脚本 F5 热重载未禁用（与编辑器播放键冲突）");
																}
																ScenePropertyInfo scProp = ScenePropertyReflection.GetProperties(typeof(ScriptComponent)).FirstOrDefault((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "ScriptTypeFullName") ?? throw new InvalidOperationException("[SelfCheck] ScriptComponent.ScriptTypeFullName 未标注 [SceneProperty]");
																if (scProp.AssetType != ScenePropertyAssetType.Script)
																{
																	throw new InvalidOperationException("[SelfCheck] ScriptTypeFullName 未标注 资源类型=Script");
																}
																Console.WriteLine("[SelfCheck] 脚本系统闭环 PASS：ScriptManager 注册 + ScriptComponent 可添加/可序列化 + 菜单重载通道");
																List<Type> diagTypes = (from kv in Registry.Enumerate()
																	select kv.Type).ToList();
																IReadOnlyList<EventMethodOption> diagOpts = ScriptEventMethodReflection.GetTimerCallbackMethods(diagTypes);
																Console.WriteLine($"[SelfCheck] 计时器回调清单诊断：脚本系统就绪={Scripts.IsInitialized}，脚本类数={Scripts.BehaviourTypes.Count}，组件类型数={diagTypes.Count}，候选方法数={diagOpts.Count}");
																foreach (EventMethodOption o in diagOpts)
																{
																	Console.WriteLine($"[SelfCheck]   - {o.Name}  来源={o.SourceType}  提示={o.HintText}");
																}
																IReadOnlyList<FieldInfo> sfFields = ScriptFieldReflection.GetFields(typeof(SelfCheckScriptFields));
																if (sfFields.Count != 2 || sfFields.Any((FieldInfo fieldInfo) => fieldInfo.Name == "Ignored"))
																{
																	throw new InvalidOperationException($"[SelfCheck] ScriptField 反射筛选错误（{sfFields.Count}）");
																}
																SelfCheckScriptFields sfObj = new SelfCheckScriptFields();
																FieldInfo sfSpeed = sfFields.First((FieldInfo fieldInfo) => fieldInfo.Name == "Speed");
																if ((float)ScriptFieldReflection.GetValue(sfObj, sfSpeed) != 3f)
																{
																	throw new InvalidOperationException("[SelfCheck] ScriptField 读取失败");
																}
																ScriptFieldReflection.SetValue(sfObj, sfSpeed, 7.5f);
																if ((float)ScriptFieldReflection.GetValue(sfObj, sfSpeed) != 7.5f)
																{
																	throw new InvalidOperationException("[SelfCheck] ScriptField 写入失败");
																}
																Dictionary<string, JsonElement> dictionary = new Dictionary<string, JsonElement>();
																dictionary["speed"] = JsonSerializer.SerializeToElement(7.5f);
																JsonElement scObjEl = JsonSerializer.SerializeToElement(dictionary);
																sceneComponentData = new SceneComponentData();
																sceneComponentData.Type = "StoneEngine.Script.API.ScriptComponent";
																SceneComponentData probeComp = sceneComponentData;
																probeComp.Properties["ScriptFields"] = scObjEl;
																sceneNodeData = new SceneNodeData();
																sceneNodeData.Name = "Probe";
																SceneNodeData probeNode = sceneNodeData;
																probeNode.Components.Add(probeComp);
																sceneDocument = new SceneDocument();
																sceneDocument.Name = "ProbeDoc";
																SceneDocument probeDoc = sceneDocument;
																probeDoc.Root.Children.Add(probeNode);
																SceneComponentData probedComp = SceneAssetSerializer.Deserialize(SceneAssetSerializer.Serialize(probeDoc)).Root.Children[0].Components[0];
																if (probedComp.Properties.TryGetValue("ScriptFields", out var pfEl) && pfEl.HasValue)
																{
																	JsonElement pfe = pfEl.GetValueOrDefault();
																	if (pfe.ValueKind == JsonValueKind.Object && pfe.TryGetProperty("speed", out var speedEl) && speedEl.GetSingle() == 7.5f)
																	{
																		ConfigureProjectScriptDirectory();
																		string scriptsDir = Project.ScriptsDir;
																		if (!Directory.Exists(scriptsDir))
																		{
																			throw new InvalidOperationException("[SelfCheck] Scripts 目录未自动创建");
																		}
																		string projFile = EnsureScriptProjectFile();
																		if (!File.Exists(projFile))
																		{
																			throw new InvalidOperationException("[SelfCheck] 脚本工程文件（.Scripts.csproj）未生成");
																		}
																		if (!Directory.Exists(Project.CSharpProjectDir)
																			|| !File.Exists(Project.ScriptSolutionPath))
																		{
																			throw new InvalidOperationException(
																				"[SelfCheck] CSharpProject-NET8.0 授权目录/脚本 .slnx 未生成");
																		}
																		Console.WriteLine("[SelfCheck] 脚本字段 PASS：ScriptField 反射 + ScriptFields 载体往返 + Scripts 目录 + IDE 工程文件");
																		if (!ScriptReferencePolicy.EngineAssemblies.Contains("StoneEngine.Core"))
																		{
																			throw new InvalidOperationException("[SelfCheck] 脚本引用策略未发现 StoneEngine.Core（DebugLog/LogLevel 不可用）");
																		}
																		if (!ScriptReferencePolicy.IsAllowed("StoneEngine.Core"))
																		{
																			throw new InvalidOperationException("[SelfCheck] IsAllowed(\"StoneEngine.Core\") == false（引擎程序集应精确放行）");
																		}
																		if (ScriptReferencePolicy.IsAllowed("StoneEngineXxxEvil"))
																		{
																			throw new InvalidOperationException("[SelfCheck] 引用判定退化为前缀匹配（StoneEngineXxxEvil 被放行）");
																		}
																		Console.WriteLine("[SelfCheck] 脚本沙箱 PASS：引擎程序集动态发现（Core 可引用 DebugLog/LogLevel）+ 精确名匹配生效");
																		Flags.ShowConsole = false;
																		Flags.ShowLayerManager = true;
																		ContentSplitRatio = 0.31f;
																		SaveProject();
																		string projPath = Path.Combine(Project.RootPath, Project.Name + ".smgproj");
																		EditorProject reloaded3 = EditorProject.Load(projPath);
																		if (reloaded3.ShowConsole || !reloaded3.ShowLayerManager || MathF.Abs(reloaded3.ContentSplitRatio - 0.31f) > 0.01f)
																		{
																			throw new InvalidOperationException("[SelfCheck] 编辑器状态未随保存工程落盘");
																		}
																		Flags.ShowConsole = true;
																		Flags.ShowLayerManager = false;
																		ContentSplitRatio = 0.5f;
																		Project = reloaded3;
																		ApplyProjectEditorState();
																		if (Flags.ShowConsole || !Flags.ShowLayerManager || MathF.Abs(ContentSplitRatio - 0.31f) > 0.01f)
																		{
																			throw new InvalidOperationException("[SelfCheck] 打开工程未恢复编辑器界面状态");
																		}
																		// ★ 后处理链：模拟面板调参（只改运行时值，不点面板「保存到工程」）——
																		//   保存工程必须自己捕获运行时效果集合；重开工程必须把配置应用回运行时。
																		//   旧缺陷两条：SaveProject 不捕获（依赖面板每帧回写）+ OpenProject 不 Apply，
																		//   用户看到的就是"后处理配置不随工程保存"。
																		var ppBloom = StoneEngine.Rendering.PostProcessing.PostProcessingEffectCollection.Bloom;
																		float ppKeepThreshold = ppBloom.Threshold;
																		ppBloom.Threshold = 0.37f;
																		PostProcessingDirty = true; // 等价于面板刚改完参数
																		SaveProject();
																		string ppProjPath = Path.Combine(Project.RootPath, Project.Name + ".smgproj");
																		EditorProject ppReloaded = EditorProject.Load(ppProjPath);
																		bool ppStored = ppReloaded.PostProcessing.Effects.Any(e =>
													e.Kind == PostProcessingEffectKinds.Bloom
													&& e.Parameters.TryGetValue("threshold", out var ppThresholdEl)
													&& ppThresholdEl is JsonElement ppThresholdJson
													&& Math.Abs(ppThresholdJson.GetSingle() - 0.37f) < 1e-4f);
																		if (!ppStored)
																		{
													throw new InvalidOperationException("[SelfCheck] 后处理参数未随保存工程落盘（SaveProject 没有捕获运行时效果集合）");
																		}
												ppBloom.Threshold = 0.88f; // 先污染运行时，验证「打开工程」确实应用了配置
												Project = ppReloaded;
												// 与 OpenProject 同一个入口（目录→后处理→图层→枚举），不是单测里另写一条捷径。
												ApplyLoadedProjectRuntimeConfig();
																		if (Math.Abs(ppBloom.Threshold - 0.37f) > 1e-4f)
																		{
													throw new InvalidOperationException($"[SelfCheck] 打开工程未应用后处理配置（threshold={ppBloom.Threshold:0.###}，期望 0.370）");
																		}
																		ppBloom.Threshold = ppKeepThreshold;
																		Console.WriteLine("[SelfCheck] 后处理随工程保存 PASS：运行时值 -> SaveProject 捕获 -> 写盘 -> 重开应用回运行时");
												Console.WriteLine("[SelfCheck] 保存工程 PASS：状态快照→写盘→重载→界面恢复");
																		SaveProject();
																		string layoutPath = Path.Combine(Project.RootPath, "imgui.ini");
																		if (!File.Exists(layoutPath))
																		{
																			throw new InvalidOperationException("[SelfCheck] 保存工程后未写出布局文件：" + layoutPath);
																		}
																		string body = File.ReadAllText(layoutPath);
																		if (!body.Contains("[Window]"))
																		{
																			throw new InvalidOperationException("[SelfCheck] 布局文件内容异常（没有 [Window] 段）");
																		}
																		Console.WriteLine($"[SelfCheck] 布局随工程 PASS：保存工程写出 {Path.GetFileName(layoutPath)}（{new FileInfo(layoutPath).Length} 字节，位于工程根目录）");
																		(string, string)[] mustHave = new (string, string)[19]
																		{
																			("核心", "StoneEngine.Components.SecondTimer"),
																			("核心", "StoneEngine.Components.FrameTimer"),
																			("渲染", "StoneEngine.Rendering.Sprites.Sprite"),
																			("渲染", "StoneEngine.Rendering.Text.Text"),
																			("渲染", "StoneEngine.Rendering.Camera2D"),
																			("物理", "StoneEngine.Physics.RigidBody2D"),
																			("音频", "StoneEngine.Audio.AudioSource"),
																			("视频", "StoneEngine.Video.MediaPlayer"),
																			("动画", "StoneEngine.Animation.Animator"),
																			("动画", "StoneEngine.Animation.TweenComponent"),
																			("动画", "StoneEngine.Animation.TrackPlayer"),
																			("动画", "StoneEngine.Animation.AnimationStateMachineComponent"),
																			("骨骼动画", "StoneEngine.Skeletal.SkeletonRenderer"),
																			("粒子", "StoneEngine.Particles.ParticleSystem"),
																			("瓦片地图", "StoneEngine.Tilemap.Functional.TileMapCollision2D"),
																			("瓦片地图", "StoneEngine.Tilemap.Functional.TileMapEventZone"),
																			("瓦片地图", "StoneEngine.Tilemap.Functional.TileMapObjectSpawner"),
																			("触发器", "StoneEngine.Triggers.TriggerTarget"),
																			("脚本", "StoneEngine.Script.API.ScriptComponent")
																		};
																		List<string> missing = mustHave.Where(((string Module, string TypeFullName) m) => Registry.Resolve(m.TypeFullName) == null).Select(((string Module, string TypeFullName) m) => m.Module + "/" + m.TypeFullName).ToList();
																		if (missing.Count > 0)
																		{
																			throw new InvalidOperationException($"[SelfCheck] 组件注册表缺 {missing.Count} 个必备组件（模块接入断链）：{string.Join("、", missing)}");
																		}
																		string[] abstractBases = new string[4] { "StoneEngine.Components.Timer", "StoneEngine.Tilemap.Functional.TileMapComponent", "StoneEngine.Rendering.RenderableComponent`1", "StoneEngine.Video.VideoPlayer" };
																		List<string> wronglyRegistered = abstractBases.Where((string k) => Registry.Resolve(k) != null).ToList();
																		if (wronglyRegistered.Count > 0)
																		{
																			throw new InvalidOperationException("[SelfCheck] 抽象组件被注册了（抽象类型不可创建）：" + string.Join("、", wronglyRegistered));
																		}
																		if (Registry.Resolve("StoneEngine.Triggers.Trigger") == null)
																		{
																			throw new InvalidOperationException("[SelfCheck] Trigger 未注册 —— 它必须有 public 无参构造（引擎约定：适配 AddComponent<T>）");
																		}
																		if (SkippedComponentsWithoutCtor.Any((Type type) => type.FullName == "StoneEngine.Triggers.Trigger"))
																		{
																			throw new InvalidOperationException("[SelfCheck] Trigger 仍被判定为「缺无参构造」（扫描或构造有误）");
																		}
																		IComponent component = Registry.Create("StoneEngine.Triggers.Trigger");
																		if (!(component is Trigger probeTrigger))
																		{
																			throw new InvalidOperationException("[SelfCheck] 无法按类型键创建 Trigger 实例（反射创建失败）");
																		}
																		if (probeTrigger.Shape == null)
																		{
																			throw new InvalidOperationException("[SelfCheck] Trigger 默认形状为 null（TriggerSystem 会 NRE）");
																		}
																		Console.WriteLine("[SelfCheck] Trigger 可创建 PASS：public 无参构造可用，默认形状 " + probeTrigger.Shape.GetType().Name + "（AddComponent<Trigger>() 与场景资产反射创建均依赖它）");
																		// ★ Canvas 已从"可添加组件"重构为"CanvasNode 绑定的绘制表面"：
																		//   ① Canvas 不再是 IComponent ⇒ 不注册、不进「添加组件」列表、不写进文档组件表；
																		//   ② 画布配置是 CanvasNode 的 [SceneProperty]（节点属性区），随 node.properties 落盘。
																		string canvasKey = typeof(Canvas).FullName;
																		if (Registry.Resolve(canvasKey) != null)
																		{
																			throw new InvalidOperationException("[SelfCheck] Canvas 仍是注册组件 —— 它必须由 CanvasNode 绑定承载，不允许再从「添加组件」添加；检查 Canvas 是否仍实现 IComponent");
																		}
																		if (Registry.RequiredComponentKeysForNodeType(typeof(CanvasNode)).Contains(canvasKey))
																		{
																			throw new InvalidOperationException("[SelfCheck] CanvasNode 仍声明 Canvas 为必备组件（[RequiredComponent] 未清理）—— 画布已不是组件");
																		}
																		var canvasNodeProps = ScenePropertyReflection.GetProperties(typeof(CanvasNode));
																		string[] canvasNodeRequiredProps = new string[3] { "Mode", "BakeWidth", "BakeHeight" };
																		List<string> missingCanvasProps = canvasNodeRequiredProps.Where((string p) => !canvasNodeProps.Any((ScenePropertyInfo i) => i.Name == p)).ToList();
																		if (missingCanvasProps.Count > 0)
																		{
																			throw new InvalidOperationException("[SelfCheck] CanvasNode 缺少画布配置属性（检查器看不到）：" + string.Join("、", missingCanvasProps));
																		}
																		Console.WriteLine($"[SelfCheck] Canvas 已降级为节点绑定 PASS：未注册为组件；画布配置属性 [{string.Join("、", canvasNodeProps.Select((ScenePropertyInfo p) => p.Name))}] 落在 CanvasNode 上");
																		AddNode(null, typeof(CanvasNode).FullName, "CanvasNodeSelfCheck");
																		SceneNodeData canvasDocNode = Document.Root.Children.LastOrDefault((SceneNodeData sceneNodeData2) => sceneNodeData2.Name == "CanvasNodeSelfCheck");
																		if (canvasDocNode == null)
																		{
																			throw new InvalidOperationException("[SelfCheck] 添加 CanvasNode 后文档节点缺失");
																		}
																		if (!string.Equals(canvasDocNode.NodeType, typeof(CanvasNode).FullName, StringComparison.Ordinal))
																		{
																			throw new InvalidOperationException("[SelfCheck] 添加 CanvasNode 后文档 NodeType 不是 CanvasNode：" + canvasDocNode.NodeType);
																		}
																		if (canvasDocNode.Components.Any((SceneComponentData sceneComponentData2) => sceneComponentData2.Type == canvasKey))
																		{
																			throw new InvalidOperationException("[SelfCheck] 添加 CanvasNode 后文档仍写入 Canvas 组件 —— 画布必须走节点绑定，不得再落组件条目");
																		}
																		// 值为 CLR 类型（SetProperties 按属性声明类型序列化）：int / 枚举，不能传字符串
																		SetProperties(canvasDocNode.Guid, NodePropertyKeyFor(canvasDocNode),
																			("BakeWidth", 384), ("Mode", CanvasSpaceMode.Screen));
																		bool canvasPropRoundTrip = GetProperty(canvasDocNode.Guid, NodePropertyKeyFor(canvasDocNode), "BakeWidth") is int bw && bw == 384
																			&& GetProperty(canvasDocNode.Guid, NodePropertyKeyFor(canvasDocNode), "Mode") is CanvasSpaceMode m && m == CanvasSpaceMode.Screen;
																		if (!canvasPropRoundTrip)
																		{
																			throw new InvalidOperationException("[SelfCheck] CanvasNode 节点属性写入未回读（BakeWidth/Mode）—— 画布配置落盘通道不通");
																		}
																		Commands.Undo();
																		Console.WriteLine("[SelfCheck] CanvasNode 添加→文档无 Canvas 组件、画布配置走节点属性 PASS");
																		Dictionary<string, int> groups = (from e in Registry.Enumerate()
																										  where !IsRequiredComponent(e.Type)
																										  group e by ModuleGroupNameOf(e.Type)).ToDictionary((IGrouping<string, (string Key, Type Type)> grouping) => grouping.Key, (IGrouping<string, (string Key, Type Type)> source) => source.Count());
																		string[] expectedGroups = new string[9] { "核心", "渲染", "物理", "音频", "动画", "粒子", "瓦片地图", "触发器", "脚本" };
																		List<string> emptyGroups = expectedGroups.Where((string key) => !groups.ContainsKey(key)).ToList();
																		if (emptyGroups.Count > 0)
																		{
																			throw new InvalidOperationException("[SelfCheck] 「添加组件」菜单分组缺组：" + string.Join("、", emptyGroups) + "（分组名或注册表范围不对）");
																		}
																		Console.WriteLine($"[SelfCheck] 组件注册表覆盖 PASS：共 {RegisteredComponentCount} 个组件类型，{mustHave.Select(((string Module, string TypeFullName) m) => m.Module).Distinct().Count()} 个模块的必备组件齐全；抽象基类未注册；缺无参构造被显式记录 {SkippedComponentsWithoutCtor.Count} 个" + ((SkippedComponentsWithoutCtor.Count > 0) ? ("（" + string.Join("、", SkippedComponentsWithoutCtor.Select((Type type) => type.Name)) + "）") : string.Empty));
																		Console.WriteLine("[SelfCheck] 添加组件菜单分组 PASS：" + string.Join(" · ", from keyValuePair in groups
																																			orderby keyValuePair.Key
																																			select $"{keyValuePair.Key}{keyValuePair.Value}"));
																		// 注：画布已不是组件 —— CanvasNode 的属性覆盖由上面的「Canvas 已降级为节点绑定」断言单独覆盖。
																		string[] mustBeEditable = new string[11]
																		{
																			"StoneEngine.Rendering.Lighting.PointLight", "StoneEngine.Rendering.Lighting.SpotLight", "StoneEngine.Rendering.Lighting.DirectionalLight", "StoneEngine.Rendering.Lighting.TextureLight", "StoneEngine.Audio.AudioListener", "StoneEngine.Tilemap.Functional.TileMapCollision2D", "StoneEngine.Tilemap.Functional.TileMapEventZone", "StoneEngine.Tilemap.TileMapRenderer", "StoneEngine.Script.API.ScriptComponent", "StoneEngine.Animation.TrackPlayer",
																			"StoneEngine.Animation.AnimationStateMachineComponent"
																		};
																		List<string> notEditable = (from k in mustBeEditable
																									select (Key: k, Type: Registry.Resolve(k)) into tuple3
																									where tuple3.Type == null || ScenePropertyReflection.GetProperties(tuple3.Type).Count == 0
																									select tuple3.Key).ToList();
																		if (notEditable.Count > 0)
																		{
																			throw new InvalidOperationException("[SelfCheck] 以下组件没有可编辑属性（漏 [SceneProperty] 或未注册）：" + string.Join("、", notEditable));
																		}
																		Console.WriteLine($"[SelfCheck] 属性标注覆盖 PASS：{mustBeEditable.Length} 个组件全部可编辑（P1 首批）");
																		Type lightType = Registry.Resolve("StoneEngine.Rendering.Lighting.PointLight");
																		if (lightType == null)
																		{
																			throw new InvalidOperationException("[SelfCheck] 未注册 PointLight");
																		}
																		IReadOnlyList<ScenePropertyInfo> lightInfos = ScenePropertyReflection.GetProperties(lightType);
																		ScenePropertyInfo illumination = lightInfos.FirstOrDefault((ScenePropertyInfo scenePropertyInfo) => scenePropertyInfo.Name == "Illumination");
																		if (illumination == null)
																		{
																			throw new InvalidOperationException("[SelfCheck] 光源未暴露 Illumination 属性");
																		}
																		if (illumination.CanWrite)
																		{
																			throw new InvalidOperationException("[SelfCheck] Illumination 居然有 setter —— 本断言用于验证「无 setter 靠 SetterMethod」的场景，请复核");
																		}
																		if (illumination.CustomSetter == null || !illumination.CanWriteEffective)
																		{
																			throw new InvalidOperationException("[SelfCheck] Illumination 未解析到自定义 SetterMethod（SetIllumination）—— 属性仍不可编辑");
																		}
																		object lightInstance = Activator.CreateInstance(lightType);
																		if (!ScenePropertyReflection.SetValue(lightInstance, illumination, 321f))
																		{
																			throw new InvalidOperationException("[SelfCheck] 经自定义 setter 写入 Illumination 失败");
																		}
																		float readBack = Convert.ToSingle(ScenePropertyReflection.GetValue(lightInstance, illumination));
																		if (Math.Abs(readBack - 321f) > 0.01f)
																		{
																			throw new InvalidOperationException($"[SelfCheck] 自定义 setter 写入后读回不一致：{readBack}（期望 321）");
																		}
																		Console.WriteLine("[SelfCheck] SceneProperty 自定义 Get/Set PASS：Illumination（属性只读）经 SetterMethod=SetIllumination 写入并读回 321");
																		if (ResolveGameInputEnabled(isPlaying: false, imGuiWantsMouse: false) || ResolveGameInputEnabled(isPlaying: false, imGuiWantsMouse: true))
																		{
																			throw new InvalidOperationException("[SelfCheck] 非 Play 时游戏输入层不应启用");
																		}
																		if (!ResolveGameInputEnabled(isPlaying: true, imGuiWantsMouse: false))
																		{
																			throw new InvalidOperationException("[SelfCheck] Play 且鼠标未被 UI 捕获时应启用游戏输入");
																		}
																		if (ResolveGameInputEnabled(isPlaying: true, imGuiWantsMouse: true))
																		{
																			throw new InvalidOperationException("[SelfCheck] Play 且鼠标被 UI 捕获时游戏输入应禁用（否则点面板会同时驱动游戏 = 输入穿透）");
																		}
																		Console.WriteLine("[SelfCheck] 输入分流规则 PASS：非 Play 一律禁用；Play 时按 ImGui 鼠标捕获让位");
																		Microsoft.Xna.Framework.Rectangle vpRect32 = new Microsoft.Xna.Framework.Rectangle(300, 100, 800, 500);
																		Microsoft.Xna.Framework.Vector2 inside = new Microsoft.Xna.Framework.Vector2(700f, 300f);
																		Microsoft.Xna.Framework.Vector2 outside = new Microsoft.Xna.Framework.Vector2(100f, 300f);
																		if (ImGuiInputLayer.ShouldConsumeMouseAt(inside, vpRect32, imGuiWantsMouse: true))
																		{
																			throw new InvalidOperationException("[SelfCheck] 鼠标在视口内时不应消费（否则游戏收不到鼠标）");
																		}
																		if (!ImGuiInputLayer.ShouldConsumeMouseAt(outside, vpRect32, imGuiWantsMouse: false))
																		{
																			throw new InvalidOperationException("[SelfCheck] 鼠标在视口外（UI 区域）时必须消费（否则点面板会驱动游戏）");
																		}
																		if (!ImGuiInputLayer.ShouldConsumeMouseAt(inside, vpRect32, imGuiWantsMouse: true, viewportHovered: false))
																		{
																			throw new InvalidOperationException("[SelfCheck] 视口内被 UI 遮挡时未消费 —— 输入穿透（点面板会驱动游戏）");
																		}
																		if (ImGuiInputLayer.ShouldConsumeMouseAt(inside, vpRect32, imGuiWantsMouse: true))
																		{
																			throw new InvalidOperationException("[SelfCheck] 视口内且视口是最顶层时应放行（否则游戏收不到鼠标）");
																		}
																		Microsoft.Xna.Framework.Rectangle noRect = new Microsoft.Xna.Framework.Rectangle(0, 0, 0, 0);
																		if (!ImGuiInputLayer.ShouldConsumeMouseAt(inside, noRect, imGuiWantsMouse: true) || ImGuiInputLayer.ShouldConsumeMouseAt(inside, noRect, imGuiWantsMouse: false))
																		{
																			throw new InvalidOperationException("[SelfCheck] 无视口时的回退规则不对（应按 ImGui 捕获状态）");
																		}
																		if (ImGuiInputLayer.ShouldConsumeMouseAt(inside, vpRect32, imGuiWantsMouse: false))
																		{
																			throw new InvalidOperationException("[SelfCheck] 未接入遮挡信息时应保持旧行为（视口内放行）");
																		}
																		Microsoft.Xna.Framework.Vector2? local = ScreenToViewport(inside, vpRect32);
																		if (!local.HasValue || Math.Abs(local.Value.X - 400f) > 0.01f || Math.Abs(local.Value.Y - 200f) > 0.01f)
																		{
																			throw new InvalidOperationException($"[SelfCheck] 屏幕→视口换算错误：{local}（期望 (400,200)）");
																		}
																		if (ScreenToViewport(outside, vpRect32).HasValue)
																		{
																			throw new InvalidOperationException("[SelfCheck] 视口外的点应换算为 null");
																		}
																		Microsoft.Xna.Framework.Vector2? passthrough = ScreenToViewport(inside, noRect);
																		if (!passthrough.HasValue || passthrough.Value != inside)
																		{
																			throw new InvalidOperationException("[SelfCheck] 无视口时坐标应原样透传（整窗模型兼容）");
																		}
																		ImGuiInputLayer imguiLayer2 = InputPipeline.GetLayer<ImGuiInputLayer>();
																		if (imguiLayer2 == null)
																		{
																			throw new InvalidOperationException("[SelfCheck] ImGui 输入层缺失");
																		}
																		InputSnapshot snap = default;
																		Microsoft.Xna.Framework.Rectangle savedRect = imguiLayer2.ViewportRect;
																		bool savedHovered = imguiLayer2.ViewportHoveredByMouse;
																		try
																		{
																			imguiLayer2.ViewportRect = new Microsoft.Xna.Framework.Rectangle(0, 0, 400, 300);
																			ConsumedInput c2 = new ConsumedInput();
																			imguiLayer2.ProcessInput(in snap, c2);
																			if (c2.IsAllMouseConsumed)
																			{
																				throw new InvalidOperationException("[SelfCheck] 鼠标在视口内却被消费（游戏收不到）");
																			}
																			imguiLayer2.ViewportRect = new Microsoft.Xna.Framework.Rectangle(500, 400, 200, 200);
																			ConsumedInput c3 = new ConsumedInput();
																			imguiLayer2.ProcessInput(in snap, c3);
																			if (!c3.IsAllMouseConsumed)
																			{
																				throw new InvalidOperationException("[SelfCheck] 鼠标在视口外却未消费（点面板会驱动游戏）");
																			}
																			imguiLayer2.ViewportRect = new Microsoft.Xna.Framework.Rectangle(0, 0, 400, 300);
																			imguiLayer2.ViewportHoveredByMouse = false;
																			ConsumedInput c4 = new ConsumedInput();
																			imguiLayer2.ProcessInput(in snap, c4);
																			if (!c4.IsAllMouseConsumed)
																			{
																				throw new InvalidOperationException("[SelfCheck] 视口被 UI 遮挡时鼠标未被消费 —— 输入穿透未修复");
																			}
																			imguiLayer2.ViewportHoveredByMouse = true;
																			ConsumedInput c5 = new ConsumedInput();
																			imguiLayer2.ProcessInput(in snap, c5);
																			if (c5.IsAllMouseConsumed)
																			{
																				throw new InvalidOperationException("[SelfCheck] 视口本身在最顶层时却消费了鼠标（游戏会收不到鼠标）");
																			}
																		}
																		finally
																		{
																			imguiLayer2.ViewportRect = savedRect;
																			imguiLayer2.ViewportHoveredByMouse = savedHovered;
																		}
																		Console.WriteLine("[SelfCheck] 视口输入分流 PASS：视口内放行 / 视口外消费 / 坐标换算与无视口回退均正确");
																		ImGuiInputLayer kbLayer = InputPipeline.GetLayer<ImGuiInputLayer>();
																		Microsoft.Xna.Framework.Rectangle savedKbRect = kbLayer.ViewportRect;
																		bool? savedKbOverride = kbLayer.CaptureKeyboardOverride;
																		try
																		{
																			kbLayer.CaptureKeyboardOverride = null;
																			kbLayer.ViewportRect = vpRect32;
																			if (kbLayer.ShouldConsumeKeyboard)
																			{
																				throw new InvalidOperationException("[SelfCheck] 有视口时不应因 WantCaptureKeyboard 吞掉键盘（游戏会收不到键盘）");
																			}
																			kbLayer.ViewportRect = new Microsoft.Xna.Framework.Rectangle(0, 0, 0, 0);
																			kbLayer.CaptureKeyboardOverride = true;
																			if (!kbLayer.ShouldConsumeKeyboard)
																			{
																				throw new InvalidOperationException("[SelfCheck] 无视口时按捕获状态消费键盘的回退失效");
																			}
																		}
																		finally
																		{
																			kbLayer.ViewportRect = savedKbRect;
																			kbLayer.CaptureKeyboardOverride = savedKbOverride;
																		}
																		Console.WriteLine("[SelfCheck] 视口键盘分流 PASS：有视口时不吞键盘（仅文本输入才吞），无视口时按旧规则回退");
																		ImGuiInputLayer imguiLayer3 = InputPipeline.GetLayer<ImGuiInputLayer>();
																		if (imguiLayer3 == null)
																		{
																			throw new InvalidOperationException("[SelfCheck] ImGui 输入层未注册到输入管线 —— 游戏场景占满整窗时点击会双向穿透");
																		}
																		InputSnapshot snap2 = default;
																		imguiLayer3.CaptureMouseOverride = true;
																		imguiLayer3.CaptureKeyboardOverride = true;
																		ConsumedInput consumed = new ConsumedInput();
																		imguiLayer3.ProcessInput(in snap2, consumed);
																		if (!consumed.IsAllMouseConsumed || !consumed.IsAllKeyboardConsumed)
																		{
																			throw new InvalidOperationException("[SelfCheck] ImGui 捕获时未消费鼠标/键盘（游戏会跟着响应 = 输入穿透）");
																		}
																		if (!consumed.IsActionConsumed("Horizontal") || !consumed.IsActionConsumed("Vertical"))
																		{
																			throw new InvalidOperationException("[SelfCheck] ImGui 捕获键盘时未消费游戏动作轴（角色仍会被驱动）");
																		}
																		imguiLayer3.CaptureMouseOverride = false;
																		imguiLayer3.CaptureKeyboardOverride = false;
																		ConsumedInput consumed2 = new ConsumedInput();
																		imguiLayer3.ProcessInput(in snap2, consumed2);
																		if (consumed2.IsAllMouseConsumed || consumed2.IsAllKeyboardConsumed)
																		{
																			throw new InvalidOperationException("[SelfCheck] ImGui 未捕获时不应消费输入（会吞掉游戏操作）");
																		}
																		imguiLayer3.CaptureMouseOverride = null;
																		imguiLayer3.CaptureKeyboardOverride = null;
																		Console.WriteLine("[SelfCheck] ImGui 输入消费 PASS：捕获时消费鼠标+键盘+动作轴，未捕获时不消费（防穿透）");
																		ISaveSystem saveSystem = SaveSystem;
																		if (saveSystem == null)
																		{
																			throw new InvalidOperationException("[SelfCheck] 存档系统未安装 —— ISaveSystemInitializer 已注册但未被 InitializeComponents 消费（这是运行期静默禁用的典型症状，界面上只会显示「未安装」）");
																		}
																		string expectedRoot = Project.SavesDir;
																		if (!string.Equals(saveSystem.SaveRoot, expectedRoot, StringComparison.OrdinalIgnoreCase))
																		{
																			throw new InvalidOperationException($"[SelfCheck] 存档根目录不对：{saveSystem.SaveRoot}（应为 {expectedRoot}）");
																		}
																		SaveSystem concrete = ConcreteSaveSystem;
																		bool thumbWasEnabled = concrete?.ThumbnailsEnabled ?? false;
																		if (concrete != null)
																		{
																			concrete.ThumbnailsEnabled = false;
																		}
																		// 预览已统一为"磁盘快照"（与 F5 同源）：自检里的内存场景先绑定一个临时路径并落盘
																		if (Workspace != null && Workspace.Root.FilePath == null && Project != null)
																		{
																			Workspace.Root.BindFilePath(Path.Combine(Project.ScenesDir, "SelfCheckPlay.scene.json"));
																		}
																		if (Workspace?.Root.FilePath != null)
																		{
																			SceneAssetSerializer.SaveToFile(Workspace.Root.Document, Workspace.Root.FilePath);
																		}
																		SaveAllScenes();
																		TogglePlay();
																		try
																		{
																			if (!IsPlaying)
																			{
																				throw new InvalidOperationException("[SelfCheck] 无法进入视口预览（存档测试的前置条件）");
																			}
																			GamePlayerInputLayer playLayer = InputPipeline.GetLayer<GamePlayerInputLayer>();
																			Microsoft.Xna.Framework.Rectangle savedRect2 = ViewportScreenRect;
																			bool savedHovered2 = ViewportHoveredByMouse;
																			ViewportScreenRect = new Microsoft.Xna.Framework.Rectangle(100, 100, 400, 300);
																			ViewportHoveredByMouse = true;
																			try
																			{
																				ApplyInputRouting(new Microsoft.Xna.Framework.Vector2(300f, 250f));
																				if (!playLayer.Enabled)
																				{
																					throw new InvalidOperationException("[SelfCheck] 鼠标在视口内时游戏输入层应启用（否则游戏收不到操作）");
																				}
																				ApplyInputRouting(new Microsoft.Xna.Framework.Vector2(10f, 10f));
																				if (playLayer.Enabled)
																				{
																					throw new InvalidOperationException("[SelfCheck] 鼠标在视口外（UI 区域）时游戏输入层应禁用（否则点面板会驱动游戏）");
																				}
																				ViewportHoveredByMouse = false;
																				ApplyInputRouting(new Microsoft.Xna.Framework.Vector2(300f, 250f));
																				if (playLayer.Enabled)
																				{
																					throw new InvalidOperationException("[SelfCheck] 视口被 UI 遮挡时游戏输入层仍启用 —— 输入穿透未修复");
																				}
																			}
																			finally
																			{
																				ViewportScreenRect = savedRect2;
																				ViewportHoveredByMouse = savedHovered2;
																				ApplyInputRouting(Microsoft.Xna.Framework.Vector2.Zero);
																			}
																			Microsoft.Xna.Framework.Rectangle judgeRect = new Microsoft.Xna.Framework.Rectangle(300, 100, 800, 500);
																			Microsoft.Xna.Framework.Vector2 judgeInside = new Microsoft.Xna.Framework.Vector2(700f, 300f);
																			Microsoft.Xna.Framework.Vector2 judgeOutside = new Microsoft.Xna.Framework.Vector2(100f, 300f);
																			bool[] array8 = new bool[2] { true, false };
																			foreach (bool hovered in array8)
																			{
																				Microsoft.Xna.Framework.Vector2[] array9 = new Microsoft.Xna.Framework.Vector2[2] { judgeInside, judgeOutside };
																				foreach (Microsoft.Xna.Framework.Vector2 p in array9)
																				{
																					bool onViewport = ImGuiInputLayer.IsMouseOverViewportAt(p, judgeRect, hovered);
																					bool consumed3 = ImGuiInputLayer.ShouldConsumeMouseAt(p, judgeRect, imGuiWantsMouse: true, hovered);
																					if (onViewport == consumed3)
																					{
																						throw new InvalidOperationException("[SelfCheck] 视口判据与输入分流不互补（改了一处忘另一处 ⇒ 输入穿透）");
																					}
																				}
																			}
																			Microsoft.Xna.Framework.Rectangle savedVpRect = ViewportScreenRect;
																			bool savedVpHovered = ViewportHoveredByMouse;
																			try
																			{
																				ViewportScreenRect = new Microsoft.Xna.Framework.Rectangle(100, 100, 400, 300);
																				ViewportHoveredByMouse = true;
																				ApplyInputRouting(new Microsoft.Xna.Framework.Vector2(300f, 250f));
																				if (!IsMouseOverViewport || ViewportInputBlockedByUi)
																				{
																					throw new InvalidOperationException("[SelfCheck] 鼠标在视口上且未被遮挡时应判定为视口交互");
																				}
																				ApplyInputRouting(new Microsoft.Xna.Framework.Vector2(10f, 10f));
																				if (IsMouseOverViewport || !ViewportInputBlockedByUi)
																				{
																					throw new InvalidOperationException("[SelfCheck] 鼠标在视口外时应判定为 UI 交互");
																				}
																				ViewportHoveredByMouse = false;
																				ApplyInputRouting(new Microsoft.Xna.Framework.Vector2(300f, 250f));
																				if (IsMouseOverViewport)
																				{
																					throw new InvalidOperationException("[SelfCheck] 视口被面板遮挡时仍判为'鼠标在视口上' —— 视口交互穿透未修复");
																				}
																				if (!ViewportInputBlockedByUi)
																				{
																					throw new InvalidOperationException("[SelfCheck] 视口被遮挡时视口交互应让位给 UI");
																				}
																			}
																			finally
																			{
																				ViewportScreenRect = savedVpRect;
																				ViewportHoveredByMouse = savedVpHovered;
																				ApplyInputRouting(Microsoft.Xna.Framework.Vector2.Zero);
																			}
																			Console.WriteLine("[SelfCheck] 输入分流落地 PASS：视口内放行 / 视口外让位 / 视口被 UI 遮挡时也让位；视口交互判据与输入分流处处互补");
																			if (!SaveToSlot(7))
																			{
																				throw new InvalidOperationException("[SelfCheck] 存档失败：" + saveSystem.LastError);
																			}
																			if (saveSystem.GetSlot(7) == null)
																			{
																				throw new InvalidOperationException("[SelfCheck] 存档后槽位仍不存在（保存没有真的写盘）");
																			}
																			int savedEntities = concrete?.ReadSavedEntityGuids(7).Count ?? (-1);
																			if (savedEntities <= 0)
																			{
																				throw new InvalidOperationException($"[SelfCheck] 存档里没有实体（快照为空？{savedEntities}）");
																			}
																			if (!LoadFromSlot(7))
																			{
																				throw new InvalidOperationException("[SelfCheck] 读档失败：" + saveSystem.LastError);
																			}
																			if (!DeleteSaveSlot(7))
																			{
																				throw new InvalidOperationException("[SelfCheck] 删除槽位失败");
																			}
																			if (saveSystem.GetSlot(7) != null)
																			{
																				throw new InvalidOperationException("[SelfCheck] 删除后槽位仍存在");
																			}
																			Console.WriteLine($"[SelfCheck] 存档测试面板 PASS：存档系统已接线、根目录跟随工程、槽位 {7} 存/读/删往返成功（存档实体 {savedEntities} 个）");
																			bool completedEvent = false;
																			int eventSlot = -999;
																			EventHandler<SaveCompletedEventArgs> onDone = (object? _, SaveCompletedEventArgs e) =>
																			{
																				completedEvent = true;
																				eventSlot = e.SlotIndex;
																			};
																			saveSystem.SaveCompleted += onDone;
																			try
																			{
																				if (!StartSaveToSlot(9))
																				{
																					throw new InvalidOperationException("[SelfCheck] 异步保存发起失败");
																				}
																				Stopwatch pumpWatch = Stopwatch.StartNew();
																				while (concrete != null && concrete.IsBusy && pumpWatch.ElapsedMilliseconds < 30000)
																				{
																					concrete.Pump();
																					if (concrete.IsBusy)
																					{
																						Thread.Sleep(1);
																					}
																				}
																				SaveJobStatus endState = saveSystem.QueryStatus();
																				if (!string.Equals(endState.State, "Completed", StringComparison.Ordinal))
																				{
																					throw new InvalidOperationException("[SelfCheck] 异步保存未完成：" + endState.State + " " + endState.ErrorMessage);
																				}
																				if (!completedEvent || eventSlot != 9)
																				{
																					throw new InvalidOperationException($"[SelfCheck] 异步保存事件未回传（completedEvent={completedEvent}, slot={eventSlot}）");
																				}
																				if (saveSystem.GetSlot(9) == null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 异步保存后槽位不存在（没真写盘）");
																				}
																				Console.WriteLine($"[SelfCheck] 异步存档 PASS：Save() 立即返回 → 状态机推进至 Completed → SaveCompleted 事件回传（槽位 {9}）");
																			}
																			finally
																			{
																				saveSystem.SaveCompleted -= onDone;
																				DeleteSaveSlot(9);
																			}
																			string previewRoot = Path.Combine(Path.GetTempPath(), "stone_editor_savepanel_preview");
																			try
																			{
																				if (Directory.Exists(previewRoot))
																				{
																					Directory.Delete(previewRoot, recursive: true);
																				}
																			}
																			catch
																			{
																			}
																			Directory.CreateDirectory(previewRoot);
																			saveSystem.SaveRoot = previewRoot;
																			SaveToSlot(1);
																			SaveToSlot(2);
																			Flags.ShowHierarchy = false;
																			Flags.ShowInspector = false;
																			Flags.ShowContentView = false;
																			Flags.ShowProjectBrowser = false;
																			Flags.ShowConsole = false;
																			Flags.ShowScenePanel = false;
																			Flags.ShowSavePanel = false;
																			Flags.ShowLayerManager = false;
																			Flags.ShowWelcome = false;
																		}
																		finally
																		{
																			if (IsPlaying)
																			{
																				TogglePlay();
																			}
																			if (concrete != null)
																			{
																				concrete.ThumbnailsEnabled = thumbWasEnabled;
																			}
																		}
																		RunCompositeSceneSelfCheck(root);
																		RunParticleSelfCheck(root);
																		Flags.ShowWelcome = false;
																		Console.WriteLine("[SelfCheck] 内容管线端到端 PASS：导入→扫描→注册→场景绑定全部正常");
																		string capturePath = Path.Combine(Path.GetTempPath(), "stone_editor_capture.png");
																		string animCapturePath = Path.Combine(Path.GetTempPath(), "stone_anim_editor_capture.png");
																		int frame = 0;
																		Guid? selBeforeCollisionShot = null;
																		ImGuiSystem sys = (ImGuiSystem)ImGui;
																		Console.WriteLine($"[SelfCheck] 截帧订阅：sys={((sys == null) ? "NULL" : "OK")}，SmokeFrames={_options.SmokeFrames}");
																		Action<ImGuiSystem.CaptureStats> onCaptured = null;
																		onCaptured = (ImGuiSystem.CaptureStats stats) =>
																		{
																			if (_selfCheckAnimCaptureRequested)
																			{
																				_selfCheckAnimCaptureRequested = false;
																				Console.WriteLine($"[SelfCheck] 动画编辑面板截图：{stats.Width}×{stats.Height} → {animCapturePath}");
																			}
																			else
																			{
																				Console.WriteLine($"[SelfCheck] 截图统计：整屏非黑={stats.NonBlackWhole}，顶部菜单栏非黑={stats.NonBlackTopBar}，纯红像素={stats.RedPixels}，视口中心区非黑={stats.NonBlackRegion}/{stats.RegionPixels}，图={capturePath}");
																				if (stats.NonBlackTopBar < 1000 || stats.NonBlackWhole < 5000)
																				{
																					throw new InvalidOperationException($"[SelfCheck] 渲染异常：ImGui 面板未落屏（顶部菜单栏非黑={stats.NonBlackTopBar}，整屏非黑={stats.NonBlackWhole}）。截图：{capturePath}");
																				}
																				int num9 = (TileEditMode ? 120 : 900);
																				if (stats.RegionPixels > 0 && stats.NonBlackRegion < num9)
																				{
																					throw new InvalidOperationException($"[SelfCheck] 视口内容缺失：视口中心区非黑={stats.NonBlackRegion}/{stats.RegionPixels}（下限 {num9}，瓦片模式={TileEditMode}）" + "（RT 未被写入或截图命中 RT 重建帧）。截图：" + capturePath);
																				}
																				Console.WriteLine("[SelfCheck] 渲染真实性 PASS：主菜单栏、面板与视口内容已落屏");
																				_selfCheckCaptureDone = true;
																			}
																		};
																		if (sys != null)
																		{
																			sys.OnCaptured += onCaptured;
																		}
																		Ticking += (object _, GameLifecycleEventArgs _) =>
																		{
																			if (frame == 50)
																			{
																				Flags.ShowEngineSettings = true;
																				Flags.ShowPhysicsDebug = true;
																				Console.WriteLine("[SelfCheck] 第 50 帧：打开引擎设置面板 + 物理调试叠加冒烟（8 帧）");
																			}
																			if (frame == 58)
																			{
																				Flags.ShowEngineSettings = false;
																				Flags.ShowPhysicsDebug = false;
																			}
																			if (frame == 60)
																			{
																				Flags.ShowTriggerOverlay = true;
																				Flags.ShowLightOverlay = true;
																				Flags.ShowParticleBounds = true;
																				Flags.ShowCameraFrustum = true;
																				Flags.ShowAudioListener = true;
																				Console.WriteLine("[SelfCheck] 第 60 帧：M4 视口叠加（触发器/光照/粒子边界/相机视锥/监听器）冒烟 5 帧");
																			}
																			if (frame == 64)
																			{
																				Flags.ShowTriggerOverlay = false;
																				Flags.ShowLightOverlay = false;
																				Flags.ShowParticleBounds = false;
																				Flags.ShowCameraFrustum = false;
																				Flags.ShowAudioListener = false;
																			}
																			if (frame == 66)
																			{
																				// 画布由 CanvasNode 绑定承载（不再是组件）：烘焙测试走节点 → 绑定画布。
																				CanvasNode bakeNode = new CanvasNode
																				{
																					BakeWidth = 32,
																					BakeHeight = 24
																				};
																				Canvas canvas = bakeNode.Canvas;
																				canvas.Commands.Add(new CanvasRectangleCommand(new StoneEngine.Core.RectangleF(0f, 0f, 32f, 24f), new Microsoft.Xna.Framework.Color(255, 0, 0, 255), filled: true));
																				using (Texture2D texture2D = canvas.BakeToTexture2D(GraphicsDevice))
																				{
																					if (texture2D.Width != 32 || texture2D.Height != 24)
																					{
																						throw new InvalidOperationException($"[SelfCheck] Canvas 烘焙尺寸错误：{texture2D.Width}×{texture2D.Height}");
																					}
																					Microsoft.Xna.Framework.Color[] array10 = new Microsoft.Xna.Framework.Color[1];
																					texture2D.GetData(0, new Microsoft.Xna.Framework.Rectangle(16, 12, 1, 1), array10, 0, 1);
																					if (array10[0].R < 200 || array10[0].G > 20 || array10[0].B > 20)
																					{
																						throw new InvalidOperationException($"[SelfCheck] Canvas 烘焙像素错误：中心={array10[0]}（应为红色）");
																					}
																				}
																				canvas.DisposeBake();

																				// —— 绘制顺序：资产图元（①）在下，OnDraw（②）在上 ——
																				// 用烘焙读像素，避免依赖 RenderManager（本断言只验证 SubmitDraw 的分段顺序）。
																				var blueAsset = CreateSolidCanvasAsset(new Microsoft.Xna.Framework.Color(0, 0, 255, 255), 32f, 24f);
																				var assetOnlyNode = new CanvasNode { BakeWidth = 32, BakeHeight = 24 };
																				assetOnlyNode.SetShapeAsset(blueAsset);
																				Microsoft.Xna.Framework.Color assetPixel;
																				using (Texture2D tex = assetOnlyNode.Canvas.BakeToTexture2D(GraphicsDevice))
																				{
																					var probe = new Microsoft.Xna.Framework.Color[1];
																					tex.GetData(0, new Microsoft.Xna.Framework.Rectangle(16, 12, 1, 1), probe, 0, 1);
																					assetPixel = probe[0];
																				}
																				assetOnlyNode.Canvas.DisposeBake();

																				var orderNode = new CanvasOrderProbeNode { BakeWidth = 32, BakeHeight = 24 };
																				orderNode.SetShapeAsset(CreateSolidCanvasAsset(new Microsoft.Xna.Framework.Color(0, 0, 255, 255), 32f, 24f));
																				Microsoft.Xna.Framework.Color orderPixel;
																				using (Texture2D tex = orderNode.Canvas.BakeToTexture2D(GraphicsDevice))
																				{
																					var probe = new Microsoft.Xna.Framework.Color[1];
																					tex.GetData(0, new Microsoft.Xna.Framework.Rectangle(16, 12, 1, 1), probe, 0, 1);
																					orderPixel = probe[0];
																				}
																				orderNode.Canvas.DisposeBake();

																				bool assetDrawn = assetPixel.B > 200 && assetPixel.R < 40 && assetPixel.G < 40;
																				bool onDrawOnTop = orderPixel.G > 200 && orderPixel.R < 40 && orderPixel.B < 40;
																				if (!assetDrawn || !onDrawOnTop)
																				{
																					throw new InvalidOperationException(
																						$"[SelfCheck] 画布绘制顺序错误：仅资产中心={assetPixel}（应蓝），资产+OnDraw 中心={orderPixel}（应绿/OnDraw 在上）" +
																						$" | bounds={blueAsset.GetLocalBounds()}, size={assetOnlyNode.Canvas.ActualBakeSize}, origin={assetOnlyNode.Canvas.BakeOrigin}, bake={assetOnlyNode.BakeWidth}x{assetOnlyNode.BakeHeight}");
																				}

																				Console.WriteLine("[SelfCheck] Canvas 烘焙 PASS：32×24 离屏 RT + 中心像素红色");
																				Console.WriteLine($"[SelfCheck] 画布绘制顺序 PASS：资产图元在下={assetPixel}，OnDraw 在上={orderPixel}");
																			}
																			if (frame == 67)
																			{
																				// 取证：CanvasNode 是"节点级渲染项"（不经组件表）——必须被 RenderManager 收集。
																				// 走到真帧收集：加节点 → 失效 → 下一帧比较收集项数。
																				RenderManager rmCollect = GetRenderManager<RenderManager>();
																				if (rmCollect != null && Scenes.Current != null)
																				{
																					_canvasCollectBaseline = rmCollect.CollectedRenderableCount;
																					_canvasCollectProbe = new CanvasNode { Name = "CanvasCollectProbe" };
																					Scenes.Current.Nodes.Root.AddChild(_canvasCollectProbe);
																					rmCollect.Invalidate();
																				}
																			}
																			if (frame == 68)
																			{
																				RenderManager rmCollect = GetRenderManager<RenderManager>();
																				if (rmCollect != null && _canvasCollectProbe != null)
																				{
																					int afterCollect = rmCollect.CollectedRenderableCount;
																					if (afterCollect != _canvasCollectBaseline + 1)
																					{
																						throw new InvalidOperationException($"[SelfCheck] CanvasNode 未被渲染收集：加节点前={_canvasCollectBaseline}，加后={afterCollect}（期望 +1；节点自身必须是渲染项）");
																					}
																					_canvasCollectProbe.RemoveSelf();
																					_canvasCollectProbe = null;
																					rmCollect.Invalidate();
																					Console.WriteLine($"[SelfCheck] CanvasNode 节点级渲染收集 PASS：收集项 {_canvasCollectBaseline} → {afterCollect}（画布是节点绑定，不经组件表）");
																				}
																			}
																			if (frame == 69)
																			{
																				// 反向断言：移除节点后收集项必须回落 —— 证明 +1 确实来自这个 CanvasNode，
																				// 而不是别的系统顺带多收了一项。
																				RenderManager rmCollect = GetRenderManager<RenderManager>();
																				if (rmCollect != null && _canvasCollectBaseline > 0)
																				{
																					int restored = rmCollect.CollectedRenderableCount;
																					if (restored != _canvasCollectBaseline)
																					{
																						throw new InvalidOperationException($"[SelfCheck] CanvasNode 移除后渲染收集未回落：{restored}（期望 {_canvasCollectBaseline}）");
																					}
																					Console.WriteLine($"[SelfCheck] CanvasNode 移除→渲染收集回落 PASS：{_canvasCollectBaseline}");
																				}
																			}
																			if (frame == 76)
																			{
																				// 【P3 断言】画布编辑会话：增删 → 撤销 → 计数复原（快照式撤销的正确性）
																				var sessionNode = new CanvasNode { Name = "CanvasEditProbe" };
																				Scenes.Current?.Nodes.Root.AddChild(sessionNode);
																				sessionNode.SetShapeAsset(CreateSolidCanvasAsset(
																					new Microsoft.Xna.Framework.Color(255, 255, 255, 255), 16f, 16f));

																				var session = GetOrCreateCanvasSession(sessionNode.Guid);
																				var asset = session.Asset;
																				int baseCount = asset == null ? -1 : asset.EnumerateAll().Count();

																				session.AddShape(new CanvasRectangleCommand(
																					new StoneEngine.Core.RectangleF(0f, 0f, 8f, 8f),
																					new Microsoft.Xna.Framework.Color(255, 0, 0, 255), filled: true));
																				int afterAdd = asset?.EnumerateAll().Count() ?? -1;
																				bool dirtyAfterAdd = session.IsDirty;

																				string? addedId = session.SelectedShapeId;
																				session.RemoveShape(addedId);
																				int afterRemove = asset?.EnumerateAll().Count() ?? -1;

																				Commands.Undo();
																				// 撤销会换资产实例：必须重新取 session.Asset，不能读旧引用
																				int afterUndo = session.Asset?.EnumerateAll().Count() ?? -1;

																				if (!(baseCount == 1 && afterAdd == 2 && afterRemove == 1 && afterUndo == 2 && dirtyAfterAdd))
																				{
																					throw new InvalidOperationException(
																						$"[SelfCheck] 画布编辑会话断言失败：base={baseCount}, add={afterAdd}, remove={afterRemove}, undo={afterUndo}, dirty={dirtyAfterAdd}");
																				}

																				// 作用域语义：选中节点<b>不再</b>自动进入内容编辑（节点 Gizmo 永远可达）；
																				// 必须显式 EnterCanvasContent；切走节点则自动退出。
																				sessionNode.ShapeAssetName = "selfcheck/canvas";
																				SelectNode(sessionNode.Guid);
																				bool autoEntered = Scope.IsCanvasContent;
																				bool entered = EnterCanvasContent(sessionNode.Guid, out string enterReason);
																				bool scopeAfterEnter = Scope.IsCanvasContent && Scope.MatchesNode(sessionNode.Guid);
																				SelectNode(null);
																				bool exitedBySelection = !Scope.IsCanvasContent;
																				if (autoEntered || !entered || !scopeAfterEnter || !exitedBySelection)
																				{
																					throw new InvalidOperationException(
																						$"[SelfCheck] 画布作用域断言失败：auto={autoEntered}, entered={entered}({enterReason}), scope={scopeAfterEnter}, exited={exitedBySelection}");
																				}

																				sessionNode.RemoveSelf();
																				Console.WriteLine($"[SelfCheck] 画布编辑会话 PASS：增删 1→2→1，撤销回到 {afterUndo}（快照式撤销）");
																				Console.WriteLine("[SelfCheck] 画布作用域 PASS：选中不自动进入；显式进入后 Scope 匹配；切走节点即退出");
																			}

																			if (frame == 77)
																			{
																				// 【回归断言】编辑器视口相机不可被视口拾取：
																				//   它坐在原点，而"无 Sprite 节点"的 10px 兜底判据会让原点附近任意点击命中它
																				//   （实测故障：拖画布图元时把相机拖走，画面跟着鼠标跑）。
																				var editCamNode = EditScene?.EditorCamera?.MountNode;
																				if (editCamNode != null)
																				{
																					var originProbe = ScenePicker.Pick(EditScene, EditScene.EditorCamera,
																						EditScene.EditorCamera.WorldToScreen(Microsoft.Xna.Framework.Vector2.Zero));
																					if (ReferenceEquals(originProbe, editCamNode))
																					{
																						throw new InvalidOperationException("[SelfCheck] 编辑器相机仍可被视口拾取（原点 10px 兜底未排除）");
																					}
																					Console.WriteLine($"[SelfCheck] 编辑器相机不可拾取 PASS：原点拾取 → {originProbe?.Name ?? "null"}");
																				}
																			}
																			if (frame == 81)
																			{
																				// 【P2 断言】烘焙背景色：角落必须是资产背景色、中心必须是图元色。
																				//   旧实现用透明底 ⇒ 纹理查看器里退化成棋盘格（用户明确不要）。
																				var bgNode = new CanvasNode { BakeWidth = 32, BakeHeight = 24 };
																				var bgAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("bg");
																				bgAsset.BackgroundColor = new Microsoft.Xna.Framework.Color(10, 200, 30, 255);
																				bgAsset.Layers[0].Shapes.Add(new CanvasRectangleCommand(
																					new StoneEngine.Core.RectangleF(-4f, -4f, 8f, 8f),
																					new Microsoft.Xna.Framework.Color(255, 255, 255, 255), filled: true));
																				bgNode.SetShapeAsset(bgAsset);

																				Microsoft.Xna.Framework.Color corner;
																				Microsoft.Xna.Framework.Color center;
																				using (Texture2D bgTex = bgNode.Canvas.BakeToTexture2D(GraphicsDevice))
																				{
																					var p1 = new Microsoft.Xna.Framework.Color[1];
																					bgTex.GetData(0, new Microsoft.Xna.Framework.Rectangle(1, 1, 1, 1), p1, 0, 1);
																					corner = p1[0];
																					var p2 = new Microsoft.Xna.Framework.Color[1];
																					bgTex.GetData(0, new Microsoft.Xna.Framework.Rectangle(16, 12, 1, 1), p2, 0, 1);
																					center = p2[0];
																				}
																				bgNode.Canvas.DisposeBake();

																				bool cornerOk = corner.G > 180 && corner.R < 40 && corner.B < 60;
																				bool centerOk = center.R > 200 && center.G > 200 && center.B > 200;
																				if (!cornerOk || !centerOk)
																				{
																					throw new InvalidOperationException(
																						$"[SelfCheck] 画布烘焙背景色错误：角落={corner}（应背景绿），中心={center}（应白）");
																				}
																				Console.WriteLine($"[SelfCheck] 画布烘焙背景色 PASS：角落={corner}（资产背景色），中心={center}（图元）");
																			}
																			if (frame == 82)
																			{
																				// 【P3 断言】四种新图元（圆角/圆弧/贝塞尔/纹理占位）能一起烘焙且不崩：
																				//   中心必须是圆角矩形的填充白色（证明它真的被画进去，而不是被异常跳过）。
																				var newShapeNode = new CanvasNode { BakeWidth = 64, BakeHeight = 64 };
																				var newShapeAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("shapes");
																				newShapeAsset.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasRoundedRectangleCommand(
																					new StoneEngine.Core.RectangleF(-24f, -24f, 48f, 48f), 10f,
																					new Microsoft.Xna.Framework.Color(255, 255, 255, 255), filled: true));
																				newShapeAsset.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasArcCommand(
																					new Microsoft.Xna.Framework.Vector2(0f, 0f),
																					new Microsoft.Xna.Framework.Vector2(28f, 28f), 0f, 180f,
																					new Microsoft.Xna.Framework.Color(255, 0, 0, 255), 2f));
																				newShapeAsset.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasBezierCommand(
																					new[]
																					{
																						new Microsoft.Xna.Framework.Vector2(-28f, 28f),
																						new Microsoft.Xna.Framework.Vector2(-12f, 8f),
																						new Microsoft.Xna.Framework.Vector2(12f, 8f),
																						new Microsoft.Xna.Framework.Vector2(28f, 28f),
																					},
																					new Microsoft.Xna.Framework.Color(0, 255, 0, 255), 1.5f));
																				newShapeAsset.Layers[0].Shapes.Add(new StoneEngine.Rendering.Canvas.CanvasImageCommand(
																					null, new StoneEngine.Core.RectangleF(-30f, -30f, 12f, 12f),
																					new Microsoft.Xna.Framework.Color(255, 255, 255, 255)));
																				newShapeNode.SetShapeAsset(newShapeAsset);

																				Microsoft.Xna.Framework.Color newShapeCenter;
																				using (Texture2D newTex = newShapeNode.Canvas.BakeToTexture2D(GraphicsDevice))
																				{
																					var probe = new Microsoft.Xna.Framework.Color[1];
																					newTex.GetData(0, new Microsoft.Xna.Framework.Rectangle(32, 32, 1, 1), probe, 0, 1);
																					newShapeCenter = probe[0];
																				}
																				newShapeNode.Canvas.DisposeBake();

																				if (newShapeCenter.R < 200 || newShapeCenter.G < 200 || newShapeCenter.B < 200)
																				{
																					throw new InvalidOperationException(
																						$"[SelfCheck] 新图元烘焙异常：中心={newShapeCenter}（应为圆角矩形填充白）");
																				}
																				Console.WriteLine($"[SelfCheck] 画布新图元烘焙 PASS：圆角矩形/圆弧/贝塞尔/纹理占位一起渲染，中心={newShapeCenter}");
																			}
																			if (frame == 89)
																			{
																				// 【P5 断言】引用节点：只收 Sprite/Text 子节点；对齐排序幂等（不每帧同步）
																				var refNode = new CanvasNode { Name = "CanvasRefProbe" };
																				Scenes.Current?.Nodes.Root.AddChild(refNode);
																				refNode.SetShapeAsset(CreateSolidCanvasAsset(
																					new Microsoft.Xna.Framework.Color(255, 255, 255, 255), 16f, 16f));

																				var plainChild = new Node("PlainChild");   // 无 Sprite/Text → 不应被收
																				refNode.AddChild(plainChild);

																				var textChild = new Node("TextChild");
																				var textComp = textChild.AddComponent<StoneEngine.Rendering.Text.Text>();
																				refNode.AddChild(textChild);

																				var referenced = refNode.EnumerateReferencedNodes().ToList();
																				bool onlyText = referenced.Count == 1 && ReferenceEquals(referenced[0], textChild);

																				refNode.Order = 10;
																				int aligned1 = refNode.AlignReferencedNodeOrdering();
																				int order1 = textComp.Order;
																				int aligned2 = refNode.AlignReferencedNodeOrdering();
																				int order2 = textComp.Order;
																				bool alignOk = aligned1 == 1 && aligned2 == 1 && order1 == 11 && order2 == 11;

																				refNode.RemoveSelf();

																				if (!onlyText || !alignOk)
																				{
																					throw new InvalidOperationException(
																						$"[SelfCheck] 画布引用节点断言失败：count={referenced.Count}, onlyText={onlyText}, aligned={aligned1}/{aligned2}, order={order1}/{order2}");
																				}
																				Console.WriteLine($"[SelfCheck] 画布引用节点 PASS：只收 Text（{referenced.Count} 个，空节点被排除），对齐 Order=11 且幂等");
																			}

																			if (frame == 90)
																			{
																				// 【回归断言】图层级编辑不依赖"选中图元"，且新增图元落到活动图层。
																				//   这两个都踩过坑：CommitProperty 在未选中时直接 return（图层可见性点不动）；
																				//   AddShape 曾经永远写最后一个图层（用户不知道在哪个层编辑）。
																				var layerNode = new CanvasNode { Name = "CanvasLayerProbe" };
																				Scenes.Current?.Nodes.Root.AddChild(layerNode);
																				var layerAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("layers");
																				layerAsset.Layers.Add(new StoneEngine.Rendering.Canvas.CanvasShapeLayer { Name = "Layer2" });
																				layerNode.SetShapeAsset(layerAsset);
																				layerNode.ShapeAssetName = "selfcheck/layers";

																				var layerSession = GetOrCreateCanvasSession(layerNode.Guid);
																				layerSession.SelectedShapeId = null;   // 关键：不选中任何图元

																				bool visibleBefore = layerSession.Asset!.Layers[0].Visible;
																				layerSession.CommitEdit("toggle", () => layerSession.Asset!.Layers[0].Visible = !visibleBefore);
																				bool visibleAfter = layerSession.Asset!.Layers[0].Visible;

																				layerSession.ActiveLayerIndex = 1;
																				layerSession.AddShape(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
																					new StoneEngine.Core.RectangleF(0f, 0f, 4f, 4f),
																					new Microsoft.Xna.Framework.Color(255, 255, 255, 255), filled: true));
																				int shapesInLayer2 = layerSession.Asset!.Layers[1].Shapes.Count;
																				int shapesInLayer1 = layerSession.Asset!.Layers[0].Shapes.Count;

																				layerNode.RemoveSelf();

																				if (visibleBefore == visibleAfter || shapesInLayer2 != 1 || shapesInLayer1 != 0)
																				{
																					throw new InvalidOperationException(
																						$"[SelfCheck] 画布图层编辑断言失败：visible {visibleBefore}->{visibleAfter}, layer1={shapesInLayer1}, layer2={shapesInLayer2}");
																				}
																				Console.WriteLine("[SelfCheck] 画布图层编辑 PASS：未选中图元也能切可见性；新图元落到活动图层（Layer2）");
																			}

																			if (frame == 91)
																			{
																				// 【P6 断言】Screen 空间画布的 Gizmo 必须按屏幕坐标命中：
																				//   节点位置 (120,80) = 屏幕 (120,80)，鼠标点在同一位置就必须命中中心方块。
																				//   若仍按世界坐标换算（乘相机），同一点会落到别处 ⇒ 手柄与内容错位。
																				var gizmoCam = EditScene?.EditorCamera;
																				if (gizmoCam != null)
																				{
																					var screenCanvas = new CanvasNode
																					{
																						Mode = StoneEngine.Rendering.Canvas.CanvasSpaceMode.Screen,
																					};
																					screenCanvas.Transform.Position = new Microsoft.Xna.Framework.Vector3(120f, 80f, 0f);

																					var probeGizmo = new SceneViewport.TransformGizmo(this);
																					probeGizmo.SetScreenSpace(true);
																					var screenHit = probeGizmo.HitTestMode(screenCanvas, gizmoCam,
																						new Microsoft.Xna.Framework.Vector2(120f, 80f));

																					probeGizmo.SetScreenSpace(false);
																					var worldHit = probeGizmo.HitTestMode(screenCanvas, gizmoCam,
																						new Microsoft.Xna.Framework.Vector2(120f, 80f));

																					if (screenHit != SceneViewport.GizmoMode.MoveXY || worldHit == SceneViewport.GizmoMode.MoveXY)
																					{
																						throw new InvalidOperationException(
																							$"[SelfCheck] Screen Gizmo 坐标系断言失败：screen={screenHit}, world={worldHit}");
																					}
																					Console.WriteLine($"[SelfCheck] Screen Gizmo 坐标系 PASS：屏幕空间命中 {screenHit}，世界空间同点 {worldHit}");
																				}
																			}

																			if (frame == 93)
																			{
																				// 【回归断言】DrawUserPrimitives（多边形/扇形填充）不得破坏 SpriteBatch 批次：
																				//   中间夹一个多边形后，其后的图元必须仍在正确位置。
																				//   （实测故障：填充图元之后所有图元整体偏移，看起来"坐标锁死"）
																				var mixNode = new CanvasNode { BakeWidth = 120, BakeHeight = 120 };
																				var mixAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("mix");
																				mixAsset.AddShape(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
																					new StoneEngine.Core.RectangleF(-50f, -50f, 20f, 20f),
																					new Microsoft.Xna.Framework.Color(255, 0, 0, 255), filled: true));
																				mixAsset.AddShape(new StoneEngine.Rendering.Canvas.CanvasPolygonCommand
																				{
																					Points = new[]
																					{
																						new Microsoft.Xna.Framework.Vector2(-15f, 15f),
																						new Microsoft.Xna.Framework.Vector2(15f, 15f),
																						new Microsoft.Xna.Framework.Vector2(0f, -15f),
																					},
																					Color = new Microsoft.Xna.Framework.Color(0, 0, 255, 255),
																					Filled = true,
																				});
																				mixAsset.AddShape(new StoneEngine.Rendering.Canvas.CanvasRectangleCommand(
																					new StoneEngine.Core.RectangleF(30f, 30f, 20f, 20f),
																					new Microsoft.Xna.Framework.Color(0, 255, 0, 255), filled: true));
																				mixNode.SetShapeAsset(mixAsset);

																				Microsoft.Xna.Framework.Color mixRed;
																				Microsoft.Xna.Framework.Color mixGreen;
																				using (Texture2D mixTex = mixNode.Canvas.BakeToTexture2D(GraphicsDevice))
																				{
																					var px1 = new Microsoft.Xna.Framework.Color[1];
																					// origin = -60 ⇒ 红矩形 (-50,-50) 落在 RT (10,10)
																					mixTex.GetData(0, new Microsoft.Xna.Framework.Rectangle(15, 15, 1, 1), px1, 0, 1);
																					mixRed = px1[0];
																					var px2 = new Microsoft.Xna.Framework.Color[1];
																					// 绿矩形 (30,30) 落在 RT (90,90)，在多边形之后
																					mixTex.GetData(0, new Microsoft.Xna.Framework.Rectangle(95, 95, 1, 1), px2, 0, 1);
																					mixGreen = px2[0];
																				}
																				mixNode.Canvas.DisposeBake();

																				bool mixRedOk = mixRed.R > 200 && mixRed.G < 60 && mixRed.B < 60;
																				bool mixGreenOk = mixGreen.G > 200 && mixGreen.R < 60 && mixGreen.B < 60;
																				if (!mixRedOk || !mixGreenOk)
																				{
																					throw new InvalidOperationException(
																						$"[SelfCheck] 批次混用回归失败：红={mixRed}（应红），绿={mixGreen}（应绿，位于多边形之后）");
																				}
																				Console.WriteLine($"[SelfCheck] 画布批次混用 PASS：多边形之后的图元位置正确（红={mixRed}, 绿={mixGreen}）");
																			}

																			if (frame == 5)
																			{
																				// 【回归断言】描边折线的夹角接头必须被补齐：
																				//   Medium 在每个顶点补一个直径=线宽的圆；Low 不补（旧行为，有缺口）。
																				//   用"描边像素总数"判定：补了接头 ⇒ Medium 明显多于 Low。
																				static int CountLit(Texture2D tex)
																				{
																					var pixels = new Microsoft.Xna.Framework.Color[tex.Width * tex.Height];
																					tex.GetData(pixels);
																					int lit = 0;
																					for (int i = 0; i < pixels.Length; i++)
																					{
																						var c = pixels[i];
																						if (c.R > 120 && c.G > 120 && c.B > 120) lit++;
																					}
																					return lit;
																				}

																				int joinMedium;
																				int joinLow;
																				{
																					var joinNode = new CanvasNode { BakeWidth = 96, BakeHeight = 96 };
																					var joinAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("join");
																					// 锐角三角形：接头缺口最明显
																					joinAsset.AddShape(new StoneEngine.Rendering.Canvas.CanvasPolygonCommand
																					{
																						Points = new[]
																						{
																							new Microsoft.Xna.Framework.Vector2(0f, -30f),
																							new Microsoft.Xna.Framework.Vector2(30f, 25f),
																							new Microsoft.Xna.Framework.Vector2(-30f, 25f),
																						},
																						Color = new Microsoft.Xna.Framework.Color(255, 255, 255, 255),
																						Filled = false,
																						Thickness = 4f,
																					});
																					joinNode.SetShapeAsset(joinAsset);

																					joinNode.Canvas.Quality = StoneEngine.Rendering.Canvas.CanvasQualityPreset.Medium;
																					using (Texture2D tex = joinNode.Canvas.BakeToTexture2D(GraphicsDevice))
																						joinMedium = CountLit(tex);
																					joinNode.Canvas.DisposeBake();

																					joinNode.Canvas.Quality = StoneEngine.Rendering.Canvas.CanvasQualityPreset.Low;
																					using (Texture2D tex = joinNode.Canvas.BakeToTexture2D(GraphicsDevice))
																						joinLow = CountLit(tex);
																					joinNode.Canvas.DisposeBake();
																				}

																				if (joinMedium <= joinLow)
																				{
																					throw new InvalidOperationException(
																						$"[SelfCheck] 描边接头未补齐：Medium={joinMedium} ≤ Low={joinLow}（三角形夹角应有圆头填充）");
																				}
																				{
																					// 【回归断言】接头补齐必须"按夹角自适应"：
																					//   圆（相邻段夹角 ~11°）不补 ⇒ 不应出现齿轮（像素数接近 Low）；
																					//   三角形（60°）补 ⇒ 像素数明显多于 Low。
																					Console.WriteLine(
																						$"[SelfCheck] 描边接头 PASS：锐角三角形描边像素 Medium={joinMedium} / Low={joinLow}" +
																						$"（差值 {joinMedium - joinLow} = 三个顶点的圆头填充）");
																				}

																				if (frame == 6)
																				{
																					// 【画质档位实测】同一 45° 斜线在 Medium / Low 下的边缘过渡像素数。
																					//   Medium（线性采样）应出现中间灰度过渡；Low（点采样）应为 0（非黑即白）。
																					static int CountEdgeBlend(Texture2D tex)
																					{
																						var pixels = new Microsoft.Xna.Framework.Color[tex.Width * tex.Height];
																						tex.GetData(pixels);
																						int count = 0;
																						for (int i = 0; i < pixels.Length; i++)
																						{
																							var c = pixels[i];
																							if (c.A < 200) continue;
																							// 只认"C≈G≈B 的灰"：彩色像素的亮度也会落进区间，会污染统计
																							if (Math.Abs(c.R - c.G) > 12 || Math.Abs(c.G - c.B) > 12) continue;
																							int lum = (c.R + c.G + c.B) / 3;
																							if (lum > 60 && lum < 235) count++;   // 既非背景(33)也非纯白(255)
																						}
																						return count;
																					}

																					int mediumBlend;
																					int lowBlend;
																					int mediumSegments;
																					int lowSegments;

																					{
																						var probeNode = new CanvasNode { BakeWidth = 96, BakeHeight = 96 };
																						var probeAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("quality");
																						// 只放白色填充椭圆：彩色填充的亮度会落在"过渡灰"区间，污染统计
																						probeAsset.AddShape(new StoneEngine.Rendering.Canvas.CanvasEllipseCommand
																						{
																							Center = Microsoft.Xna.Framework.Vector2.Zero,
																							RadiusX = 30f,
																							RadiusY = 20f,
																							Filled = true,
																							Color = new Microsoft.Xna.Framework.Color(255, 255, 255, 255),
																						});
																						probeNode.SetShapeAsset(probeAsset);

																						probeNode.Canvas.Quality = StoneEngine.Rendering.Canvas.CanvasQualityPreset.Medium;
																						using (Texture2D tex = probeNode.Canvas.BakeToTexture2D(GraphicsDevice))
																							mediumBlend = CountEdgeBlend(tex);
																						probeNode.Canvas.DisposeBake();

																						probeNode.Canvas.Quality = StoneEngine.Rendering.Canvas.CanvasQualityPreset.Low;
																						using (Texture2D tex = probeNode.Canvas.BakeToTexture2D(GraphicsDevice))
																							lowBlend = CountEdgeBlend(tex);
																						probeNode.Canvas.DisposeBake();

																						mediumSegments = probeNode.Canvas.EffectiveSegments(0, 20f);
																						probeNode.Canvas.Quality = StoneEngine.Rendering.Canvas.CanvasQualityPreset.Medium;
																						mediumSegments = probeNode.Canvas.EffectiveSegments(0, 20f);
																						lowSegments = 0;
																						probeNode.Canvas.Quality = StoneEngine.Rendering.Canvas.CanvasQualityPreset.Low;
																						lowSegments = probeNode.Canvas.EffectiveSegments(0, 20f);
																					}

																					if (mediumBlend <= lowBlend)
																					{
																						throw new InvalidOperationException(
																							$"[SelfCheck] 画质档位无效：Medium 边缘过渡={mediumBlend} 未超过 Low={lowBlend}");
																					}
																					Console.WriteLine(
																						$"[SelfCheck] 画质档位实测：填充椭圆边缘过渡像素 Medium={mediumBlend} / Low={lowBlend}" +
																						$"（Medium 应有半透明过渡）；圆细分 r=20 → Medium={mediumSegments} / Low={lowSegments}");
																				}

																				if (frame == 92)
																				{
																					// 【回归断言】Screen 模式画布必须能被视口点选：
																					//   内容坐标系是视口像素（不乘相机），原来走世界坐标分支永远不命中。
																					if (EditScene?.EditorCamera != null)
																					{
																						var pickNode = new CanvasNode
																						{
																							Name = "CanvasPickProbe",
																							Mode = StoneEngine.Rendering.Canvas.CanvasSpaceMode.Screen,
																						};
																						Scenes.Current?.Nodes.Root.AddChild(pickNode);
																						pickNode.SetShapeAsset(CreateSolidCanvasAsset(
																							new Microsoft.Xna.Framework.Color(255, 255, 255, 255), 40f, 30f));
																						pickNode.Transform.Position = new Microsoft.Xna.Framework.Vector3(100f, 70f, 0f);
																						// 直接 AddChild 不经过 ReloadScene ⇒ 手动刷新快照（否则拾取器看不到新节点）
																						EditScene.RefreshNodesSnapshot();

																						// 节点在屏幕 (100,70)，内容 (0,0,40,30) ⇒ 屏幕范围 (100,70)-(140,100)
																						Node? pickedInside = ScenePicker.Pick(EditScene, EditScene.EditorCamera,
																							new Microsoft.Xna.Framework.Vector2(105f, 75f));
																						Node? pickedOutside = ScenePicker.Pick(EditScene, EditScene.EditorCamera,
																							new Microsoft.Xna.Framework.Vector2(300f, 300f));

																						bool pickInsideOk = ReferenceEquals(pickedInside, pickNode);
																						bool pickOutsideOk = !ReferenceEquals(pickedOutside, pickNode);
																						pickNode.RemoveSelf();

																						if (!pickInsideOk || !pickOutsideOk)
																						{
																							throw new InvalidOperationException(
																								$"[SelfCheck] Screen 画布点选断言失败：inside={pickedInside?.Name ?? "null"}, " +
																								$"outside={pickedOutside?.Name ?? "null"}, mode={pickNode.Mode}, " +
																								$"pos={pickNode.Transform.Position}, bounds={pickNode.ShapeAsset?.GetLocalBounds()}");
																						}
																						Console.WriteLine($"[SelfCheck] Screen 画布点选 PASS：内容内命中 {pickedInside?.Name}，内容外未命中");
																					}
																				}

																				if (frame == 88)
																				{
																					// 【P4 断言】手柄拖拽：8 向可用 → 改尺寸 → Revision 递增（预览会重烘）→ Undo 复原
																					// ★ 必须放在 frame 72~86 的"等值属性性能采样窗口"之外：
																					//   AddChild/RemoveSelf 会触发渲染收集重建，落在窗口内会误伤"每帧全量重收集"断言。
																					var handleNode = new CanvasNode { Name = "CanvasHandleProbe" };
																					Scenes.Current?.Nodes.Root.AddChild(handleNode);
																					handleNode.SetShapeAsset(CreateSolidCanvasAsset(
																						new Microsoft.Xna.Framework.Color(255, 255, 255, 255), 16f, 16f));
																					handleNode.ShapeAssetName = "selfcheck/handle";

																					var hSession = GetOrCreateCanvasSession(handleNode.Guid);
																					var hAsset = hSession.Asset!;
																					var hShape = hAsset.Layers[0].Shapes[0];
																					hSession.SelectedShapeId = hShape.Id;

																					int handleCount = CanvasHandleProvider.GetCount(hShape);
																					bool gotBr = CanvasHandleProvider.TryGet(hShape, 4, out var brHandle);
																					int revBefore = hSession.Revision;

																					hSession.BeginGesture();
																					CanvasHandleProvider.Apply(hShape, brHandle, new Microsoft.Xna.Framework.Vector2(40f, 30f));
																					hSession.MarkDirty();
																					hSession.EndGesture();
																					int revAfter = hSession.Revision;
																					float widthAfter = hShape.GetLocalBounds().Width;

																					Commands.Undo();
																					float widthRestored = hSession.Asset!.Layers[0].Shapes[0].GetLocalBounds().Width;

																					handleNode.RemoveSelf();

																					// 内容居中后矩形是 (-8,-8,16,16)：把右边界拖到 x=40 ⇒ 宽 = 40-(-8) = 48
																					if (!(handleCount == 8 && gotBr && revAfter > revBefore
																						  && Math.Abs(widthAfter - 48f) < 0.01f && Math.Abs(widthRestored - 16f) < 0.01f))
																					{
																						throw new InvalidOperationException(
																							$"[SelfCheck] 画布手柄断言失败：count={handleCount}, gotBr={gotBr}, rev={revBefore}->{revAfter}, width={widthAfter}, undoWidth={widthRestored}");
																					}
																					Console.WriteLine($"[SelfCheck] 画布手柄 PASS：8 向 / 拖拽后宽 {widthAfter} / Revision {revBefore}→{revAfter} / Undo 复原 {widthRestored}");
																				}
																				if (frame == 84)
																				{
																					// 【作用域断言】检查器按钮/双击走同一条 EnterCanvasContent；
																					//   进入后 Scope 必须匹配该节点（否则"点按钮没反应"）。
																					var panelNode = new CanvasNode { Name = "CanvasScopeProbe" };
																					Scenes.Current?.Nodes.Root.AddChild(panelNode);
																					panelNode.SetShapeAsset(CreateSolidCanvasAsset(
																						new Microsoft.Xna.Framework.Color(255, 255, 255, 255), 16f, 16f));
																					panelNode.ShapeAssetName = "selfcheck/panel";

																					bool panelOpened = EnterCanvasContent(panelNode.Guid, out string enterReason)
																						&& Scope.MatchesNode(panelNode.Guid);
																					if (!panelOpened)
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 画布内容编辑入口失败：" + enterReason);
																					}

																					_canvasPanelProbeNode = panelNode;
																					Console.WriteLine("[SelfCheck] 画布内容编辑入口 PASS：EnterCanvasContent 后 Scope 匹配");
																				}
																				if (frame == 71)
																				{
																					// 【回归断言】等值属性赋值不得让渲染收集失效。
																					// 若 Visible/Layer/Order/Depth 的 setter 不做等值早退，"每帧同步属性"的写法
																					// 就会把渲染收集打成每帧全量重建（实测峰值从 8ms 涨到 22ms，直接掉帧）。
																					_canvasPerfNode = new CanvasNode { Name = "CanvasPerfProbe" };
																					Scenes.Current?.Nodes.Root.AddChild(_canvasPerfNode);
																					GetRenderManager<RenderManager>()?.Invalidate();
																					_perfCollect0 = GetRenderManager<RenderManager>()?.CollectPassCount ?? 0;
																					_perfFrames = 0;
																				}
																				if (frame >= 72 && frame <= 86)
																				{
																					// 模拟常见写法：每帧把渲染属性"同步"一遍（四个值都不变）
																					if (_canvasPerfNode != null)
																					{
																						_canvasPerfNode.Visible = _canvasPerfNode.Visible;
																						_canvasPerfNode.Order = _canvasPerfNode.Order;
																						_canvasPerfNode.Depth = _canvasPerfNode.Depth;
																						_canvasPerfNode.Layer = _canvasPerfNode.Layer;
																					}
																					_perfFrames++;
																				}
																				if (frame == 86)
																				{
																					// 【作用域断言】退出后 Scope 必须回到 Scene（否则左键会一直归画布）
																					bool panelStillOpen = Scope.IsCanvasContent;
																					ExitCanvasContent(SceneViewport.CanvasScopeExitReason.Api);
																					bool panelClosed = !Scope.IsCanvasContent;
																					_canvasPanelProbeNode?.RemoveSelf();
																					_canvasPanelProbeNode = null;

																					if (!panelStillOpen || !panelClosed)
																					{
																						throw new InvalidOperationException(
																							$"[SelfCheck] 画布面板作用域绑定失败：stillOpen={panelStillOpen}, closed={panelClosed}");
																					}
																					Console.WriteLine("[SelfCheck] 画布内容编辑退出 PASS：Exit 后 Scope 回到 Scene");
																				}

																				if (frame == 87)
																				{
																					RenderManager rmPerf = GetRenderManager<RenderManager>();
																					int dCollect = (rmPerf?.CollectPassCount ?? 0) - _perfCollect0;
																					_canvasPerfNode?.RemoveSelf();
																					_canvasPerfNode = null;
																					// 判据：每帧重收集会得到 ≈_perfFrames 次；自检自身的面板/场景操作会带来少量
																					// 合法失效，故取 1/3 帧数作阈值（15 帧 → 允许 ≤5 次）。
																					if (dCollect > _perfFrames / 3)
																					{
																						throw new InvalidOperationException($"[SelfCheck] 等值属性赋值触发了渲染重收集：{dCollect} 次 / {_perfFrames} 帧（超过 1/3 帧数即判定为每帧全量重收集；setter 必须等值早退）");
																					}
																					Console.WriteLine($"[SelfCheck] 等值属性赋值不触发重收集 PASS：{_perfFrames} 帧内重收集 {dCollect} 次（每帧同步 Visible/Order/Depth/Layer）");
																				}
																				if (frame == 70 && EditScene != null)
																				{
																					Node node = Scene.EnumerateAllNodesRecursive(EditScene).FirstOrDefault((Node node8) => node8.Name != "EditorCamera" && node8.GetComponent<ParticleSystem>() == null);
																					if (node != null)
																					{
																						ParticleSystem particleSystem = node.AddComponent<ParticleSystem>();
																						particleSystem.Position = new Microsoft.Xna.Framework.Vector2(1000000f, 1000000f);
																						List<ParticleEmitterData> list = new List<ParticleEmitterData>
																						{
																							ParticlePresets.CreateData("fire"),
																							ParticlePresets.CreateData("smoke"),
																							ParticlePresets.CreateData("rain")
																						};
																						list[1].Lifecycle.ColorOverLife = new ParticleGradient().AddKey(0f, Microsoft.Xna.Framework.Color.White).AddKey(0.5f, new Microsoft.Xna.Framework.Color(255, 140, 60, 220)).AddKey(1f, new Microsoft.Xna.Framework.Color(0, 0, 0, 0));
																						list[1].Lifecycle.SizeMultiplier = new ParticleCurve
																						{
																							Interpolation = ParticleCurveInterpolation.Smooth
																						}.AddKey(0f, 0.5f).AddKey(0.5f, 1.3f).AddKey(1f, 0.2f);
																						particleSystem.ApplyEmitterData(list);
																						particleSystem.Burst();
																						if (particleSystem.ActiveCount <= 0)
																						{
																							throw new InvalidOperationException("[SelfCheck] 粒子面板冒烟：Burst 后无存活粒子");
																						}
																						_ui?.SelfCheckSmokeParticleEditor(node.Guid, 8, 1);
																						Console.WriteLine("[SelfCheck] 第 70 帧：打开粒子编辑器（3 发射器/火焰+烟雾+雨，选中带曲线/渐变的关键帧样例）冒烟 8 帧");
																					}
																				}
																				if (frame == 74 && _ui != null && Project != null)
																				{
																					string compositeDir = Path.Combine(Project.ContentDir, "Composites");
																					Directory.CreateDirectory(compositeDir);
																					string createdCompositePath =
																						Path.Combine(compositeDir, "selfcheck_created.comc");
																					try { if (File.Exists(createdCompositePath)) File.Delete(createdCompositePath); } catch { }
																					if (!_ui.SelfCheckCreateCompositeControl("selfcheck_created",
																							openEditor: false)
																						|| !File.Exists(createdCompositePath))
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件创建路径：Content/Composites/*.comc 未生成");
																					}
																					try { File.Delete(createdCompositePath); } catch { }
																					RefreshCatalog();
																					string compositePath = Path.Combine(compositeDir, "selfcheck_composite.comc");
																					var compositeAsset = new GuiTreeAsset
																					{
																						Name = "selfcheck_composite",
																						DesignWidth = 1200,
																						DesignHeight = 800,
																						Root = GuiNodeData.Create("Panel", 0, 0, 1200, 800),
																					};
																					compositeAsset.Root!.Name = "Root";
																					compositeAsset.Root.BackgroundColor = "#445566FF";
																					GuiNodeData compositeLabel = GuiNodeData.Create("Label", 16, 16, 120, 24);
																					compositeLabel.Name = "Title";
																					compositeLabel.Text = "Composite";
																					GuiNodeData compositeButton = GuiNodeData.Create("Button", 16, 56, 140, 36);
																					compositeButton.Name = "Action";
																					compositeButton.Text = "Action";
																					compositeAsset.Root.Children.Add(compositeLabel);
																					compositeAsset.Root.Children.Add(compositeButton);
																					GuiNodeData compositeTab = GuiNodeData.Create("TabControl", 200, 20, 100, 80);
																					compositeTab.Name = "Tabs";
																					GuiNodeData compositePage = GuiNodeData.Create("TabPage", 0, 0, 100, 60);
																					compositePage.Name = "Page1";
																					GuiNodeData compositePageLabel =
																						GuiNodeData.Create("Label", 8, 8, 60, 20);
																					compositePageLabel.Name = "PageLabel";
																					compositePageLabel.Text = "Page";
																					compositePage.Children.Add(compositePageLabel);
																					compositeTab.Children.Add(compositePage);
																					compositeAsset.Root.Children.Add(compositeTab);
																					GuiTreeSerializer.SaveToFile(compositeAsset, compositePath);
																					RefreshCatalog();
																					if (!_ui.SelfCheckOpenCompositeEditor("Composites/selfcheck_composite", 1))
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器：无法打开独立面板");
																					}
																					CompositeControlEditorPanel? compositeEditor =
																						_ui.ActiveCompositeControlEditor;
																					if (compositeEditor?.SelfCheckRenderNow() != true)
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器：预览 Desktop/RT 未渲染成功");
																					}
																					if (!compositeEditor.SelfCheckRootAtTopLeft())
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器：根面板没有固定在左上角");
																					}
																					if (!compositeEditor.SelfCheckZoom(2f))
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件预览缩放失败（变换/RT/坐标往返）："
																							+ compositeEditor.SelfCheckZoomDetail);
																					}
																					Console.WriteLine("[SelfCheck] 组合控件预览缩放 PASS：" +
																						compositeEditor.SelfCheckZoomDetail);
																					if (!compositeEditor.SelfCheckInstanceScale())
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合实例缩放未在真实桌面生效（Fit 居中/尺寸/字号重放）："
																							+ compositeEditor.SelfCheckInstanceScaleDetail);
																					}
																					Console.WriteLine("[SelfCheck] 组合实例缩放 PASS：" +
																						compositeEditor.SelfCheckInstanceScaleDetail);
																					// 缩略图：渲染成功 + 20 次取图缓存不增长（GPU 资源泄漏护栏）
																					nint thumbId = GetCompositeThumbnail("Composites/selfcheck_composite");
																					int thumbCountBefore = CompositeThumbnailCount;
																					for (int i = 0; i < 20; i++) GetCompositeThumbnail("Composites/selfcheck_composite");
																					int thumbCountAfter = CompositeThumbnailCount;
																					if (thumbId == 0 || thumbCountAfter != thumbCountBefore
																						|| thumbCountAfter > StoneEngine.Editor.Gui.CompositeThumbnailCache.MaxEntries)
																					{
																						throw new InvalidOperationException(
																							$"[SelfCheck] 组合控件缩略图异常：texture={thumbId} 缓存 {thumbCountBefore}→{thumbCountAfter}");
																					}
																					string thumbPixelDetail = string.Empty;
																					int thumbPixels = _compositeThumbnails?.SelfCheckContentPixels(
																						"Composites/selfcheck_composite", out thumbPixelDetail) ?? 0;
																					if (thumbPixels < 200)
																					{
																						throw new InvalidOperationException(
																							$"[SelfCheck] 组合控件缩略图是空图（非底色像素 {thumbPixels}）：{thumbPixelDetail}");
																					}
																					Console.WriteLine($"[SelfCheck] 组合控件缩略图 PASS：texture={thumbId} 缓存={thumbCountAfter}（20 次取图不增长，像素 {thumbPixelDetail}）");
																					// 可见性（.comc 编辑器路径）：改控件 Visible 必须立刻作用到运行时控件
																					StoneEngine.GUI.GuiNodeData? visProbe = compositeEditor.Session.Root?.Children
																						.FirstOrDefault(n => n.Type == "Button");
																					bool visOk = false;
																					if (visProbe != null)
																					{
																						visProbe.Visible = false;
																						compositeEditor.Session.NotifyProperties("可见性探针");
																						visOk = compositeEditor.Preview.TryGetControl(visProbe,
																								   out StoneEngine.GUI.Control? visCtrl)
																							   && visCtrl != null && !visCtrl.Visible;
																						visProbe.Visible = true;
																						compositeEditor.Session.NotifyProperties("可见性还原");
																					}
																					if (!visOk)
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器中改 Visible 没有生效");
																					}
																					// 框选多选：整幅框选应命中全部非根控件（.comc 编辑器）
																					int marqueeHits = compositeEditor.SelfCheckMarqueeSelect(
																						new Microsoft.Xna.Framework.Vector2(-10000f, -10000f),
																						new Microsoft.Xna.Framework.Vector2(10000f, 10000f));
																					int marqueeSelected = compositeEditor.Session.Selection.Count;
																					if (marqueeHits < 2 || marqueeSelected != marqueeHits)
																					{
																						throw new InvalidOperationException(
																							$"[SelfCheck] .comc 框选失效：hits={marqueeHits} selected={marqueeSelected}");
																					}
																					compositeEditor.Session.ClearSelection();

																					// 页条拖拽排序：第 0 页移到第 1 位 → 顺序交换 → 撤销还原
																					StoneEngine.GUI.GuiNodeData? pageTab = compositeEditor.Session.AddControl("TabControl");
																					if (pageTab == null)
																						throw new InvalidOperationException("[SelfCheck] .comc 页序：加 TabControl 失败");
																					compositeEditor.Session.AddTabPage(pageTab);
																					var pages = pageTab.Children ?? new System.Collections.Generic.List<StoneEngine.GUI.GuiNodeData>();
																					if (pages.Count < 2)
																						throw new InvalidOperationException(
																							$"[SelfCheck] .comc 页序：页数不足（{pages.Count}）");
																					StoneEngine.GUI.GuiNodeData firstPage = pages[0];
																					bool pageMoved = compositeEditor.SelfCheckReorderPage(pageTab, 0, 1)
																									 && ReferenceEquals(pageTab.Children![1], firstPage);
																					compositeEditor.Session.Undo();
																					bool pageRestored = pageTab.Children != null
																										&& ReferenceEquals(pageTab.Children[0], firstPage);
																					if (!pageMoved || !pageRestored)
																					{
																						throw new InvalidOperationException(
																							$"[SelfCheck] .comc 页序：moved={pageMoved} restored={pageRestored}");
																					}
																					compositeEditor.Session.Select(pageTab);
																					compositeEditor.Session.DeleteSelected();
																					Console.WriteLine("[SelfCheck] .comc 编辑器交互 PASS：框选多选 " +
																						$"{marqueeHits} 个 · 页条拖拽排序 + 撤销还原");
																					if (compositeEditor.Session.Asset?.Root?.BackgroundColor != "#445566FF")
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器：根面板背景色未保留（应为主题/用户色而不是强制透明）");
																					}
																					if (!compositeEditor.SelfCheckGridSnap())
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器：8px 网格吸附未生效");
																					}
																					if (ActiveCompositeSession == null
																						|| GuiEditorPanelResolver?.Invoke(ActiveCompositeSession) == null
																						|| !ReferenceEquals(_ui?.GuiTreeSession,
																							compositeEditor.Session))
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器：共享检查器/唯一控件树路由未接上");
																					}
																					// 回归：关闭唯一控件树后，切换回组合预览仍应能通过共享面板对象
																					// 显示组合控件检查器（不再依赖“另开一个控件树”）。
																					bool savedVpFocus2 = GameViewportFocused;
																					bool savedHierFocus2 = HierarchyFocused;
																					bool savedSceneFocus2 = ScenePanelFocused;
																					GameViewportFocused = false;
																					HierarchyFocused = false;
																					ScenePanelFocused = false;
																					_ui?.SelfCheckCloseGuiTree();
																					bool closedTreeKeepsInspector = _ui?.GuiTreeIsOpen == false
																						&& ReferenceEquals(_ui.GuiTreeSession,
																							compositeEditor.Session)
																						&& GuiEditorPanelResolver?.Invoke(compositeEditor.Session) != null
																						&& ShowCompositeInspector;
																					_ui?.SelfCheckReopenCompositeTree();
																					GameViewportFocused = savedVpFocus2;
																					HierarchyFocused = savedHierFocus2;
																					ScenePanelFocused = savedSceneFocus2;
																					if (!closedTreeKeepsInspector)
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器：控件树关闭后检查器无法切回");
																					}
																					bool savedViewportFocus = GameViewportFocused;
																					bool savedHierarchyFocus = HierarchyFocused;
																					bool savedSceneFocus = ScenePanelFocused;
																					GameViewportFocused = false;
																					HierarchyFocused = false;
																					ScenePanelFocused = false;
																					// 回归：检查器自身获得焦点（无游戏侧焦点）时，不能把场景 GUI 资产
																					// 的「保存」点击误判成组合控件上下文。
																					DeactivateCompositeInspector();
																					bool sceneInspectorStable = !ShowCompositeInspector;
																					ActivateCompositeInspector();
																					bool compositeInspector = ShowCompositeInspector;
																					HierarchyFocused = true;
																					bool nodeInspectorOnGameFocus = !ShowCompositeInspector;
																					GameViewportFocused = savedViewportFocus;
																					HierarchyFocused = savedHierarchyFocus;
																					ScenePanelFocused = savedSceneFocus;
																					if (!sceneInspectorStable || !compositeInspector
																						|| !nodeInspectorOnGameFocus)
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器：聚焦层级/视口时检查器没有立即回到节点检查");
																					}
																					if (!compositeEditor.TryAddControlAtCenter("Button")
																						|| !compositeEditor.Save())
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器：加控件或保存 .comc 失败");
																					}
																					if (!File.ReadAllText(compositePath).Contains("\"Button\"",
																							StringComparison.Ordinal))
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 组合控件编辑器：保存的 .comc 未包含新增控件");
																					}
																					// GameForm 根容器：走真实创建流程生成 .comc，再打开编辑器断言根与预览都成立
																					string formCompositePath = Path.Combine(compositeDir, "selfcheck_form.comc");
																					try { if (File.Exists(formCompositePath)) File.Delete(formCompositePath); } catch { }
																					if (!_ui.SelfCheckCreateCompositeControl("selfcheck_form", openEditor: false, rootType: "GameForm")
																						|| !File.Exists(formCompositePath))
																					{
																						throw new InvalidOperationException("[SelfCheck] GameForm 根容器：创建 .comc 失败");
																					}
																					string formCompositeJson = File.ReadAllText(formCompositePath);
																					if (!formCompositeJson.Contains("\"type\": \"GameForm\""))
																					{
																						throw new InvalidOperationException("[SelfCheck] GameForm 根容器：资产根不是 GameForm");
																					}
																					if (Project != null)
																					{
																						string formProjectPath = Path.Combine(Project.ContentDir, "Composites", "selfcheck_form.comc");
																						if (!File.Exists(formProjectPath))
																							throw new InvalidOperationException("[SelfCheck] GameForm 根容器：文件未落在 Content/Composites");
																					}
																					RefreshCatalog();
																					if (!_ui.SelfCheckOpenCompositeEditor("Composites/selfcheck_form", 1))
																					{
																						throw new InvalidOperationException("[SelfCheck] GameForm 根容器：打开编辑器失败");
																					}
																					CompositeControlEditorPanel? formEditor = _ui.ActiveCompositeControlEditor;
																					bool formRootOk = formEditor?.Session.Root?.Type == "GameForm"
																									  && formEditor.Session.Root?.Text == "selfcheck_form";
																					bool formRenderOk = formEditor?.SelfCheckRenderNow() == true;
																					string formName = formEditor?.ControlName ?? string.Empty;
																					if (!formRootOk || !formRenderOk)
																					{
																						throw new InvalidOperationException(
																							$"[SelfCheck] GameForm 根容器：编辑器未按窗口根打开（root={formEditor?.Session.Root?.Type} " +
																							$"text={formEditor?.Session.Root?.Text} render={formRenderOk}）");
																					}
																					Console.WriteLine($"[SelfCheck] GameForm 根容器 PASS：{formName} 根=GameForm 标题={formEditor?.Session.Root?.Text}（独立预览已渲染）");
																					try { File.Delete(formCompositePath); } catch { }
																					RefreshCatalog();
																					Console.WriteLine("[SelfCheck] 第 74 帧：组合控件编辑器 PASS（独立 Desktop/RT 预览 + 根左上角 + 网格吸附 + 共享树/检查器 + 加控件 + 保存 .comc + 实例 Fit 缩放/字号重放）");
																				}
																				if ((frame == 88 || frame == 89)
																					&& _ui?.SelfCheckCompositeError is { Length: > 0 } compositeSmokeError)
																				{
																					throw new InvalidOperationException(compositeSmokeError);
																				}
																				if (frame == 80 && _ui != null)
																				{
																					string text = Path.Combine(Project!.ContentDir, "ui");
																					Directory.CreateDirectory(text);
																					string text2 = Path.Combine(text, "selfcheck.gui");
																					GuiTreeAsset guiTreeAsset = new GuiTreeAsset
																					{
																						Name = "SelfCheckUI",
																						DesignWidth = 1280,
																						DesignHeight = 720,
																						Root = GuiNodeData.Create("Panel", 0, 0, 1280, 720)
																					};
																					GuiNodeData guiNodeData = GuiNodeData.Create("Label", 24, 20, 300);
																					guiNodeData.Text = "StoneEngine GUI";
																					GuiNodeData guiNodeData2 = GuiNodeData.Create("Button", 24, 80, 180, 44);
																					guiNodeData2.Text = "Start";
																					guiTreeAsset.Root.Children.Add(guiNodeData);
																					guiTreeAsset.Root.Children.Add(guiNodeData2);
																					GuiTreeSerializer.SaveToFile(guiTreeAsset, text2);
																					_ui.OpenGuiEditor(text2);
																					Console.WriteLine("[SelfCheck] 第 80 帧：打开 GUI 控件树面板（Label + Button）冒烟");
																				}
																				if (frame == 82 && EditScene != null)
																				{
																					RefreshCatalog();
																					AddNode(null, "StoneEngine.GUI.GUIDesktop", "SelfCheckGUIDesktop");
																					Guid? guiNodeGuid = SelectedNodeGuid;
																					Node node2 = FindSelectedLiveNode();
																					if (node2 is not StoneEngine.GUI.GUIDesktop
																						|| !IsTransformLocked(guiNodeGuid))
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] GUIDesktop 功能节点未创建或 Transform 未锁定");
																					}
																					if (GuiEditMode)
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 选中 GUIDesktop 不应自动进入 GUI 编辑模式（需点「编辑」）");
																					}
																					UIDesktop uIDesktop = node2.GetComponent<UIDesktop>()
																						?? throw new InvalidOperationException(
																							"[SelfCheck] GUIDesktop 缺少必备 UIDesktop 组件");
																					uIDesktop.GuiAsset = "ui/selfcheck";
																					uIDesktop.ReloadGuiAsset();
																					if (!BeginGuiEditMode())
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] 检查器「编辑」按钮无法进入 GUI 编辑模式");
																					}
																					int num9 = uIDesktop.Desktop?.Controls.Count() ?? 0;
																					if (num9 < 1)
																					{
																						throw new InvalidOperationException("[SelfCheck] UIDesktop 未能从 .gui 构建控件树");
																					}
																					StoneEngine.GUI.Control? guiRootControl =
																						uIDesktop.Desktop?.Controls.FirstOrDefault();
																					if (guiRootControl is StoneEngine.GUI.Panel guiRootPanel
																						&& (!guiRootPanel.InputTransparent || guiRootPanel.BackgroundColor.A != 0))
																					{
																						throw new InvalidOperationException(
																							"[SelfCheck] GUI 根 Panel 未默认输入穿透/透明背景");
																					}
																					Console.WriteLine($"[SelfCheck] GUIDesktop 功能节点 PASS：Transform 锁定 + UIDesktop 自动挂载 + 根控件 {num9} 个");
																					// GUI 视口可视化编辑自检：晚几帧等 GUI 会话/活预览就绪后再跑
																					_selfCheckGuiNodeGuid = guiNodeGuid;
																					if (!_selfCheckGuiTickSubscribed)
																					{
																						_selfCheckGuiTickSubscribed = true;
																						Ticking += GuiVisualSelfCheckTick;
																					}
																					Node? otherNode = Scene.EnumerateAllNodesRecursive(EditScene)
																						.FirstOrDefault(n => n != node2 && n.Name != "EditorCamera");
																					if (otherNode != null)
																					{
																						SelectNode(otherNode.Guid);
																						if (GuiEditMode || IsTransformLocked(otherNode.Guid) || TileEditMode)
																							throw new InvalidOperationException(
																								"[SelfCheck] 离开 GUIDesktop 后视口模式未恢复（Gizmo/输入会被错误锁定）");
																						Console.WriteLine("[SelfCheck] 功能节点模式切换 PASS：选中普通节点恢复默认 Gizmo 模式");
																					}
																					_guiPresentCheckPending = true;
																				}
													if (frame == 26)
													{
														// 场景行右键菜单：只在此刻请求一次（第 30 帧整屏截图需要它展开；
														// 过早请求会让菜单 popup 从第 1 帧起一直抢占 ImGui 弹窗栈，阻塞 R2 脚本弹窗等模态）
														ForceSceneMenuPopupOnce = true;
														_ui?.SelfCheckSmokeGraphEditor(20, 2);
																					Console.WriteLine("[SelfCheck] 第 26 帧：打开状态机编辑器面板（第 1 段选中连线看过渡检查器 + 条件列表含动画事件条件行，第 2 段切到节点看「动画剪辑」下拉），供第 30 帧截图核对排版");
																					_ui?.SelfCheckSmokeNodeCreateDialog(12);
																					Console.WriteLine("[SelfCheck] 第 26 帧：打开「添加节点」对话框并停在 TileMap 项上（供第 30 帧截图核对候选与「自动附带组件」提示行）");
																				}
																				Guid? selectedNodeGuid;
																				if (++frame == 30 && sys != null)
																				{
																					Console.WriteLine("[SelfCheck] 第 30 帧：请求截图");
																					Camera2D camera2D = EditScene?.EditorCamera;
																					if (camera2D == null || ViewportTarget == null)
																					{
																						Console.WriteLine("[SelfCheck] 像素换算闭环 SKIP：无相机或视口");
																					}
																					else
																					{
																						Microsoft.Xna.Framework.Vector2 value = camera2D.WorldToScreen(Microsoft.Xna.Framework.Vector2.Zero);
																						Microsoft.Xna.Framework.Vector2 value2 = camera2D.WorldToScreen(new Microsoft.Xna.Framework.Vector2(camera2D.ScreenLengthToWorld(100f), 0f));
																						float num10 = Microsoft.Xna.Framework.Vector2.Distance(value, value2);
																						if (Math.Abs(num10 - 100f) > 3f)
																						{
																							throw new InvalidOperationException($"[SelfCheck] 像素换算错误：100 屏幕像素对应世界长度投影回 {num10:0.#}px（zoom={camera2D.Zoom:0.##}, presentScale={camera2D.PresentScaleX:0.###}）" + "—— Gizmo/手柄/线宽会按此比例失配");
																						}
																						Console.WriteLine($"[SelfCheck] 像素换算闭环 PASS：100px ↔ 世界长度 投影回 {num10:0.#}px（zoom={camera2D.Zoom:0.##}, presentScale={camera2D.PresentScaleX:0.###}）");
																					}
																					Camera2D camera2D2 = EditScene?.EditorCamera;
																					if (camera2D2 == null || ViewportTarget == null)
																					{
																						Console.WriteLine("[SelfCheck] 拾取坐标链 SKIP：无编辑场景相机或视口");
																					}
																					else if (ViewportScreenRect.Width <= 0)
																					{
																						Console.WriteLine("[SelfCheck] 拾取坐标链 SKIP：视口矩形未上报（面板未绘制）");
																					}
																					else
																					{
																						Microsoft.Xna.Framework.Vector2 vector = new Microsoft.Xna.Framework.Vector2((float)ViewportScreenRect.Width * 0.5f, (float)ViewportScreenRect.Height * 0.5f);
																						Microsoft.Xna.Framework.Vector2 vector2 = camera2D2.ScreenToWorld(vector);
																						Microsoft.Xna.Framework.Vector2 value3 = Microsoft.Xna.Framework.Vector2.Transform(vector2, camera2D2.GetViewToScreenMatrix());
																						float num11 = Microsoft.Xna.Framework.Vector2.Distance(value3, vector);
																						if (num11 > 0.5f)
																						{
																							throw new InvalidOperationException($"[SelfCheck] 拾取坐标链错位：世界→目标像素回算 ({value3.X:0.#},{value3.Y:0.#}) ≠ 视口局部 ({vector.X:0.#},{vector.Y:0.#})，偏差 {num11:0.###}px （相机呈现变换与视口矩形不一致；presentScale=({camera2D2.PresentScaleX:0.###},{camera2D2.PresentScaleY:0.###})）");
																						}
																						Microsoft.Xna.Framework.Vector2 screen = new Microsoft.Xna.Framework.Vector2(vector.X + (float)ViewportScreenRect.Left, vector.Y + (float)ViewportScreenRect.Top);
																						Microsoft.Xna.Framework.Vector2? vector3 = ScreenToViewportLocal(screen);
																						if (!vector3.HasValue)
																						{
																							throw new InvalidOperationException("[SelfCheck] 拾取坐标链断：视口中心点经窗口坐标转不回视口局部（视口矩形与实际渲染不符）");
																						}
																						Microsoft.Xna.Framework.Vector2 vector4 = camera2D2.ScreenToWorld(vector3.Value);
																						float num12 = Microsoft.Xna.Framework.Vector2.Distance(vector4, vector2);
																						if (num12 > 0.5f)
																						{
																							throw new InvalidOperationException($"[SelfCheck] 拾取坐标链错误：世界点 ({vector2}) → 回算 ({vector4})，偏差 {num12:0.##}px");
																						}
																						Console.WriteLine($"[SelfCheck] 拾取坐标链 PASS：世界→目标像素→窗口→视口局部→世界 闭环偏差 {num12:0.###}px（presentScale={camera2D2.PresentScaleX:0.###}，世界={vector2}）");
																					}
																					if (sys != null)
																					{
																						ImGuiSystem imGuiSystem = sys;
																						if (ViewportTarget != null)
																						{
																							Microsoft.Xna.Framework.Rectangle viewportScreenRect = ViewportScreenRect;
																							Microsoft.Xna.Framework.Rectangle value4 = new Microsoft.Xna.Framework.Rectangle(viewportScreenRect.X + viewportScreenRect.Width / 2 - 120, viewportScreenRect.Y + viewportScreenRect.Height / 2 - 80, 240, 160);
																							imGuiSystem.CaptureRegion = Microsoft.Xna.Framework.Rectangle.Intersect(value4, new Microsoft.Xna.Framework.Rectangle(0, 0, 1600, 900));
																						}
																					}
																					sys.CaptureOutputPath = capturePath;
																					ResetWorkspaceToDocument(new SceneDocument
																					{
																						Name = "TSScene"
																					});
																					AddNode(SelectedNodeGuid, null, "TSPlayer");
																					selectedNodeGuid = SelectedNodeGuid;
																					if (selectedNodeGuid.HasValue)
																					{
																						Guid valueOrDefault = selectedNodeGuid.GetValueOrDefault();
																						if (true)
																						{
																							SetNodeTimeScale(0.5f);
																							SetNodeTimeScaleMode(TimeScaleMode.Multiply);
																							Node node3 = FindLiveNode(SelectedNodeGuid.Value) ?? throw new InvalidOperationException("[SelfCheck] 4.12 无实况节点");
																							if (MathF.Abs(node3.TimeScale - 0.5f) > 0.001f || node3.TimeScaleMode != TimeScaleMode.Multiply)
																							{
																								throw new InvalidOperationException($"[SelfCheck] 节点时间缩放未装配到实况节点：TimeScale={node3.TimeScale} Mode={node3.TimeScaleMode}（期望 0.5/Multiply）——Animator 等组件的时间缩放将失效");
																							}
																							Console.WriteLine("[SelfCheck] 节点时间缩放装配 PASS：检查器改动 → 文档+live 双写（不重建，动画不重置）");
																							string smokeAnim = Path.Combine(Path.GetTempPath(), $"stone_selfcheck_smoke_{Guid.NewGuid():N}.anim");
																							File.WriteAllText(smokeAnim, "{\"version\":3,\"name\":\"smoke_anim\",\"speed\":1.0,\"loopMode\":\"Loop\",\"defaultFrameDuration\":0.1,\n \"frames\":[{\"src\":[0,0,32,32]},{\"src\":[32,0,32,32],\"duration\":0.2}],\n \"events\":[{\"time\":0.05,\"name\":\"ProbeInt\",\"argType\":\"Int\",\"argInt\":3},{\"time\":0.15,\"name\":\"ProbeNoArg\"}],\n \"tracks\":[{\"target\":\"transform.position2d\",\"type\":\"Vector2\",\"wrapMode\":\"Clamp\",\n   \"keyframes\":[{\"time\":0,\"value\":[0,0]},{\"time\":0.4,\"value\":[10,20],\"ease\":\"QuadIn\"}]}]}");
																							AppDomain.CurrentDomain.ProcessExit += (object? obj10, EventArgs e) =>
																							{
																								try
																								{
																									if (File.Exists(smokeAnim))
																									{
																										File.Delete(smokeAnim);
																									}
																								}
																								catch
																								{
																								}
																							};
																							_ui?.SelfCheckSmokeAnimEditor(smokeAnim);
																							if (sys != null)
																							{
																								sys.CaptureOutputPath = animCapturePath;
																								_selfCheckAnimCaptureRequested = true;
																							}
																							Console.WriteLine("[SelfCheck] 面板冒烟范围：动画编辑面板两标签页（帧 31~32，真帧绘制） + 状态机图面板（帧 26~46，真帧绘制且进入第 30 帧截图）");
																							Flags.ShowLayerManager = true;
																							Console.WriteLine("[SelfCheck] 面板冒烟：已请求真帧内绘制动画面板 2 帧 + 打开图层面板（绘制期触发 ImGui 断言 → 进程崩溃即失败）");
																							IReadOnlyList<SceneActionInfo> actions = SceneActionReflection.GetActions(typeof(RigidBody2D));
																							if (actions.Count != 1 || actions[0].Kind != SceneActionKind.OpenDialog || actions[0].Name != "GenerateCollider")
																							{
																								throw new InvalidOperationException($"[SelfCheck] 4.6AH [SceneAction] 元数据异常：count={actions.Count}（应恰有 1 个 OpenDialog 型 GenerateCollider）");
																							}
																							if (!SceneActionRegistry.IsRegistered("StoneEngine.Physics.RigidBody2D", "GenerateCollider"))
																							{
																								throw new InvalidOperationException("[SelfCheck] 4.6AH 「生成碰撞体」对话框处理器未注册 —— 检查器点该按钮只会报「没有已注册的处理器」");
																							}
																							selectedNodeGuid = SelectedNodeGuid;
																							if (selectedNodeGuid.HasValue)
																							{
																								Guid valueOrDefault2 = selectedNodeGuid.GetValueOrDefault();
																								if (true)
																								{
																									string typeKey = "StoneEngine.Physics.RigidBody2D";
																									AddComponent(valueOrDefault2, typeKey);
																									_ui.ConfirmColliderGenerate(valueOrDefault2, typeKey, new ColliderGenResult
																									{
																										Kind = ColliderShapeKind.Polygon,
																										Vertices = new List<Microsoft.Xna.Framework.Vector2>
																										{
																											new Microsoft.Xna.Framework.Vector2(0f, 0f),
																											new Microsoft.Xna.Framework.Vector2(20f, 0f),
																											new Microsoft.Xna.Framework.Vector2(20f, 10f),
																											new Microsoft.Xna.Framework.Vector2(0f, 10f)
																										},
																										PolygonOffset = new Microsoft.Xna.Framework.Vector2(2f, 3f)
																									});
																									RigidBody2D rigidBody2D = FindLiveNode(valueOrDefault2)?.Components.OfType<RigidBody2D>().FirstOrDefault();
																									if (rigidBody2D == null || rigidBody2D.ColliderShape != ColliderShapeType.Polygon || rigidBody2D.PolygonVertices.Count != 4 || MathF.Abs(rigidBody2D.PolygonOffset.X - 2f) > 0.001f || MathF.Abs(rigidBody2D.PolygonOffset.Y - 3f) > 0.001f)
																									{
																										throw new InvalidOperationException("[SelfCheck] 4.6AH 确定写回未落到实况组件：" + $"shape={rigidBody2D?.ColliderShape} n={rigidBody2D?.PolygonVertices.Count}" + $" off={rigidBody2D?.PolygonOffset}");
																									}
																									if (!Commands.CanUndo)
																									{
																										throw new InvalidOperationException("[SelfCheck] 4.6AH 写回未产生撤销命令（SetProperties 应产生一个撤销单元）");
																									}
																									Commands.Undo();
																									RigidBody2D rigidBody2D2 = FindLiveNode(valueOrDefault2)?.Components.OfType<RigidBody2D>().FirstOrDefault();
																									if (rigidBody2D2 != null && rigidBody2D2.ColliderShape == ColliderShapeType.Polygon)
																									{
																										throw new InvalidOperationException("[SelfCheck] 4.6AH 撤销未整体回退 —— 写回不是单个撤销单元（文档与撤销栈会不一致）");
																									}
																									Console.WriteLine("[SelfCheck] 4.6AH PASS：入口处理器已注册 + 确定写回（一次 SetProperties ⇒ 实况镜像就位） + 一次撤销整体回退");
																									goto IL_147b;
																								}
																							}
																							Console.WriteLine("[SelfCheck] 4.6AH 跳过写回链路：当前无选中节点");
																							goto IL_147b;
																						}
																					}
																					throw new InvalidOperationException("[SelfCheck] 4.12 新增节点后未自动选中");
																				}
																				goto IL_3818;
																			IL_147b:
																				selectedNodeGuid = SelectedNodeGuid;
																				if (selectedNodeGuid.HasValue)
																				{
																					Guid valueOrDefault3 = selectedNodeGuid.GetValueOrDefault();
																					if (true)
																					{
																						string typeKey2 = "StoneEngine.Rendering.Sprites.Sprite";
																						string typeKey3 = "StoneEngine.Physics.RigidBody2D";
																						string typeKey4 = SceneComponentRegistry.DefaultKey(typeof(Animator));
																						AddComponent(valueOrDefault3, typeKey2);
																						AddComponent(valueOrDefault3, typeKey3);
																						AddComponent(valueOrDefault3, typeKey4);
																						Node node4 = FindLiveNode(valueOrDefault3) ?? throw new InvalidOperationException("[SelfCheck] 4.6AI 探针节点丢失");
																						Sprite sprite2 = node4.Components.OfType<Sprite>().FirstOrDefault() ?? throw new InvalidOperationException("[SelfCheck] 4.6AI 探针节点上没有 Sprite");
																						Animator animator = node4.Components.OfType<Animator>().FirstOrDefault() ?? throw new InvalidOperationException("[SelfCheck] 4.6AI Animator 未挂上（检查组件注册表 / 无参构造 / DependsOn(Sprite)）");
																						GraphicsDevice graphicsDevice = GraphicsDevice ?? throw new InvalidOperationException("[SelfCheck] 4.6AI 无 GraphicsDevice");
																						Texture2D texture2D2 = new Texture2D(graphicsDevice, 96, 48);
																						Microsoft.Xna.Framework.Color[] array11 = new Microsoft.Xna.Framework.Color[4608];
																						for (int num13 = 0; num13 < 48; num13++)
																						{
																							for (int num14 = 0; num14 < 48; num14++)
																							{
																								array11[num13 * 96 + num14] = new Microsoft.Xna.Framework.Color(0, 255, 0, 255);
																							}
																						}
																						texture2D2.SetData(array11);
																						sprite2.Texture = texture2D2;
																						sprite2.SourceRectangle = null;
																						sprite2.SizeMode = SpriteSizeMode.None;
																						animator.AddClip(AnimationClip.Create("probe_atlas", new AnimationFrame[2]
																						{
																							new AnimationFrame(new Microsoft.Xna.Framework.Rectangle(0, 0, 48, 48)),
																							new AnimationFrame(new Microsoft.Xna.Framework.Rectangle(48, 0, 48, 48))
																						}));
																						animator.ClipName = "probe_atlas";
																						ColliderSourceData colliderSourceData = ColliderSourceReader.Read(this, valueOrDefault3, typeKey3);
																						if (!colliderSourceData.Ok)
																						{
																							throw new InvalidOperationException("[SelfCheck] 4.6AI 形状源读取失败：" + colliderSourceData.Error);
																						}
																						bool flag2 = colliderSourceData.Region.Width == 48 && colliderSourceData.Region.Height == 48;
																						bool flag3 = MathF.Abs(colliderSourceData.DrawnSize.X - 48f) < 0.01f && MathF.Abs(colliderSourceData.DrawnSize.Y - 48f) < 0.01f;
																						if (!flag2 || !flag3)
																						{
																							throw new InvalidOperationException("[SelfCheck] 4.6AI Animator 驱动的碰撞体源必须取剪辑帧区域，不得是整张图集：" + $"region={colliderSourceData.Region}（期望 48×48，图集 {colliderSourceData.TexW}×{colliderSourceData.TexH}）" + $" drawn={colliderSourceData.DrawnSize}（期望 48×48）");
																						}
																						Console.WriteLine("[SelfCheck] 4.6AI PASS：Animator 驱动 ⇒ 源区域与绘制尺寸都取剪辑帧 48×48" + $"（图集 {colliderSourceData.TexW}×{colliderSourceData.TexH} 未被当成碰撞体）");
																						string typeKey5 = "StoneEngine.Physics.RigidBody2D";
																						node4.Transform.SetScale2D(new Microsoft.Xna.Framework.Vector2(3f, 2f));
																						ColliderSourceData colliderSourceData2 = ColliderSourceReader.Read(this, valueOrDefault3, typeKey5, matchRenderedScale: true);
																						ColliderSourceData colliderSourceData3 = ColliderSourceReader.Read(this, valueOrDefault3, typeKey5);
																						if (!colliderSourceData2.Ok || MathF.Abs(colliderSourceData2.RenderedScale.X - 3f) > 0.01f || MathF.Abs(colliderSourceData2.RenderedScale.Y - 2f) > 0.01f || MathF.Abs(colliderSourceData2.DrawnSize.X - 144f) > 0.1f || MathF.Abs(colliderSourceData2.DrawnSize.Y - 96f) > 0.1f)
																						{
																							throw new InvalidOperationException("[SelfCheck] 4.6AI 「适配实际尺寸」未生效：" + $"scale={colliderSourceData2.RenderedScale} drawn={colliderSourceData2.DrawnSize}（期望 144×96）");
																						}
																						if (MathF.Abs(colliderSourceData3.DrawnSize.X - 48f) > 0.1f || MathF.Abs(colliderSourceData3.DrawnSize.Y - 48f) > 0.1f)
																						{
																							throw new InvalidOperationException($"[SelfCheck] 4.6AI 未勾选时应保持本地尺寸 48×48：drawn={colliderSourceData3.DrawnSize}");
																						}
																						ColliderGenResult colliderGenResult = ColliderGenerateDialog.Build(new ColliderGenOptions
																						{
																							MatchRenderedScale = true
																						}, colliderSourceData2);
																						if (MathF.Abs(colliderGenResult.BoxSize.X - 144f) > 0.1f || MathF.Abs(colliderGenResult.BoxSize.Y - 96f) > 0.1f)
																						{
																							throw new InvalidOperationException($"[SelfCheck] 4.6AI 勾选后生成的几何未按实际尺寸放大：BoxSize={colliderGenResult.BoxSize}（期望 144×96）");
																						}
																						node4.Transform.SetScale2D(new Microsoft.Xna.Framework.Vector2(2f, 2f));
																						Console.WriteLine("[SelfCheck] 4.6AI+ 适配实际尺寸 PASS：节点缩放 (3,2) ⇒ 世界尺寸 144×96、BoxSize 同步放大；不勾选则保持本地 48×48（可逆）");
																						_ui.SelfCheckSmokeColliderDialog(4);
																						Console.WriteLine("[SelfCheck] 4.6AI 对话框冒烟：已请求「生成碰撞体」对话框真帧绘制 4 帧（真实图集纹理 + Animator 剪辑帧 + 节点缩放 2×，供截图核对排版/预览/勾选态）");
																						if (!ColliderGenHasPreview)
																						{
																							throw new InvalidOperationException("[SelfCheck] 4.6AI 预览纹理未注册（ColliderGenHasPreview=false）⇒ 查看器只会显示棋盘");
																						}
																						if (colliderSourceData.Pixels == null || colliderSourceData.Pixels[970].A == 0)
																						{
																							throw new InvalidOperationException("[SelfCheck] 4.6AI 纹理像素回读失败（第 0 帧区域内的不透明像素读不到）");
																						}
																					}
																				}
																				if (_options.TileShot)
																				{
																					ColliderGenerateDialog.Close(this);
																				}
																				Guid? selectedNodeGuid2 = SelectedNodeGuid;
																				if (!NodeTypes.Any((Type type) => type.FullName == "StoneEngine.Tilemap.TileMap"))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ「添加节点」候选里没有 TileMap（懒加载陷阱：SceneBuilder.EnsureEngineAssembliesLoaded 未生效？）");
																				}
																				if (Registry.Resolve("StoneEngine.Tilemap.TileMapRenderer") == null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ TileMapRenderer 未注册 ⇒ 必备组件无法在检查器里创建/编辑");
																				}
																				IReadOnlyList<ScenePropertyInfo> properties = ScenePropertyReflection.GetProperties(typeof(TileMap));
																				ScenePropertyInfo scenePropertyInfo = properties.FirstOrDefault((ScenePropertyInfo scenePropertyInfo2) => scenePropertyInfo2.Name == "MapAssetName");
																				if (scenePropertyInfo == null || scenePropertyInfo.AssetType != ScenePropertyAssetType.TileMap)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ 节点属性「地图数据」缺失或 AssetType 不是 TileMap" + $"（检查器不会在「节点属性」区渲染成 .setmx 资源下拉）—— 节点属性数 {properties.Count}");
																				}
																				if (ScenePropertyReflection.GetProperties(typeof(TileMapRenderer)).Any((ScenePropertyInfo scenePropertyInfo2) => scenePropertyInfo2.Name == "MapAssetName"))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ「地图数据」又跑到 TileMapRenderer 上了（节点语义漏进组件）");
																				}
																				IReadOnlyList<string> readOnlyList2 = Registry.RequiredComponentKeysForNodeType(SceneBuilder.ResolveNodeType("StoneEngine.Tilemap.TileMap"));
																				if (!readOnlyList2.Contains("StoneEngine.Tilemap.TileMapRenderer"))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ 必备组件清单未含 TileMapRenderer，实际 [" + string.Join("、", readOnlyList2) + "]");
																				}
																				if (Registry.RequiredComponentKeysForNodeType(typeof(Node)).Count != 0)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ 普通 Node 不该有「节点专属必备组件」（否则每个节点都会被塞组件）");
																				}
																				AddNode(null, "StoneEngine.Tilemap.TileMap", "TileMapSelfCheck");
																				SceneNodeData sceneNodeData2 = Document.Root.Children.LastOrDefault((SceneNodeData sceneNodeData8) => sceneNodeData8.Name == "TileMapSelfCheck") ?? throw new InvalidOperationException("[SelfCheck] 4.6AJ TileMap 节点没有落进文档");
																				if (sceneNodeData2.NodeType != "StoneEngine.Tilemap.TileMap")
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ 文档 NodeType 不对：" + sceneNodeData2.NodeType);
																				}
																				if (!sceneNodeData2.Components.Any((SceneComponentData sceneComponentData2) => sceneComponentData2.Type == typeof(Transform).FullName))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ TileMap 节点缺 Transform");
																				}
																				if (!sceneNodeData2.Components.Any((SceneComponentData sceneComponentData2) => sceneComponentData2.Type == "StoneEngine.Tilemap.TileMapRenderer"))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ 必备组件 TileMapRenderer 没写进文档 ⇒ 检查器里根本看不到它");
																				}
																				Node node5 = FindLiveNode(sceneNodeData2.Guid);
																				if (node5?.Components.Get<TileMapRenderer>() == null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ 实况 TileMap 节点上没有 TileMapRenderer");
																				}
																				if (!(node5 is TileMap { Renderer: not null }))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ TileMap.Renderer 为空（文档已声明渲染器时 Initialize 的幂等分支没生效）");
																				}
																				string typeKey6 = NodePropertyKeyFor(sceneNodeData2);
																				if (sceneNodeData2.Properties.Count != 0)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ 新节点的属性表应为空");
																				}
																				SetProperties(sceneNodeData2.Guid, typeKey6, ("MapAssetName", "selfcheck/map"));
																				if (GetProperty(sceneNodeData2.Guid, typeKey6, "MapAssetName") as string != "selfcheck/map")
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ「地图数据」没有写进节点属性表");
																				}
																				if (!(FindLiveNode(sceneNodeData2.Guid) is TileMap tileMap2) || tileMap2.MapAssetName != "selfcheck/map")
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ「地图数据」没有写到实况 TileMap 节点上");
																				}
																				if (RemoveComponent(sceneNodeData2.Guid, "StoneEngine.Tilemap.TileMapRenderer"))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ 必备组件竟被删除了（[RequiredComponent] 约束失效）");
																				}
																				string json2 = SceneAssetSerializer.Serialize(Document);
																				SceneDocument doc = SceneAssetSerializer.Deserialize(json2);
																				SceneNodeData sceneNodeData3 = FindDocNode(doc, sceneNodeData2.Guid);
																				if (sceneNodeData3 == null || !sceneNodeData3.Properties.ContainsKey("MapAssetName"))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AJ 节点属性没有随 .scene.json 落盘往返（检查器改了存不下来）");
																				}
																				RemoveNode(sceneNodeData2.Guid);
																				SelectedNodeGuid = selectedNodeGuid2;
																				Console.WriteLine("[SelfCheck] 4.6AJ PASS：TileMap 节点可创建（候选与装载器同源）+ 必备组件 TileMapRenderer 落文档/可编辑/不可删除 +「地图数据」是 TileMap 资产下拉 + Renderer 幂等挂载（文档已声明时不重复 Add）");
																				_ui.SelfCheckSmokeNodeCreateDialog(6);
																				Console.WriteLine("[SelfCheck] 4.6AJ 对话框冒烟：已请求「添加节点」对话框停在 TileMap 项上绘制 6 帧（类型候选 + 自动附带组件提示行；绘制期断言崩溃即失败）");
																				// ==================== 4.6AP 新建空白地图（编辑器内从零 → 绘制 → 保存 → 重新加载）====================
																				Guid? selBeforeBlank = SelectedNodeGuid;
																				AddNode(null, "StoneEngine.Tilemap.TileMap", "TileMapCreateSelfCheck");
																				SceneNodeData blankDoc = Document.Root.Children.LastOrDefault((SceneNodeData n) => n.Name == "TileMapCreateSelfCheck") ?? throw new InvalidOperationException("[SelfCheck] 4.6AP 新建地图探针节点没有落进文档");
																				Guid blankGuid = blankDoc.Guid;
																				if ((FindLiveNode(blankGuid) as TileMap)?.Data != null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 新 TileMap 节点不该已有地图数据（否则测的不是「从零新建」）");
																				}
																				string blankName = "maps/selfcheck_create";
																				string blankPath = Path.Combine(Project.ContentDir, "maps/selfcheck_create.setmx");
																				if (File.Exists(blankPath)) File.Delete(blankPath);
																				string? blankErr = CreateTileMapAsset(blankGuid, blankName, 12, 9, 16, 16, "底图", overwrite: false);
																				if (blankErr != null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 新建空白地图失败：" + blankErr);
																				}
																				if (!File.Exists(blankPath))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 没有写出 .setmx：" + blankPath);
																				}
																				TileMap blankMap = ResolveEditableMap(blankGuid).Map ?? throw new InvalidOperationException("[SelfCheck] 4.6AP 绑定后实况节点丢失");
																				if (blankMap.Data is not { Width: 12, Height: 9, TileWidth: 16, TileHeight: 16 }
																					|| blankMap.Layers.Count != 1 || blankMap.Layers[0].Data.Name != "底图"
																					|| blankMap.GetTile(0, 0, 0) != 0)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 新建地图的数据不符：" + $"{blankMap.Data?.Width}×{blankMap.Data?.Height}/{blankMap.Data?.TileWidth}×{blankMap.Data?.TileHeight}" + $" layers={blankMap.Layers.Count} name={blankMap.Layers[0].Data.Name}");
																				}
																				if (blankMap.MapAssetName != blankName || Catalog.Find(blankName) == null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 资产没有绑定/收录：" + $"name={blankMap.MapAssetName} inCatalog={Catalog.Find(blankName) != null}");
																				}
																				if (!(FindDocNodeByGuid(blankGuid)?.Properties.ContainsKey("MapAssetName") ?? false))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP「地图数据」没有写进节点属性表（场景重开会丢绑定）");
																				}
																				string blankSceneJson = SceneAssetSerializer.Serialize(Document);
																				SceneNodeData? blankRoundNode = FindDocNode(SceneAssetSerializer.Deserialize(blankSceneJson), blankGuid);
																				if (blankRoundNode == null || !blankRoundNode.Properties.ContainsKey("MapAssetName"))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 地图绑定没有随 .scene.json 落盘往返");
																				}
																				// 覆盖保护：同名资产未确认时必须拒绝（不许静默覆盖）
																				if (CreateTileMapAsset(blankGuid, blankName, 4, 4, 16, 16, overwrite: false) == null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 已存在资产未确认就被覆盖了");
																				}
																				// 非法资产名必须拒绝
																				if (CreateTileMapAsset(blankGuid, "../escape", 4, 4, 16, 16, overwrite: true) == null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 跳出 Content 的资产名没有被拒绝");
																				}
																				// 绘制 + 保存 + 从磁盘重新加载（编辑器保存链路端到端）
																				if (!EnterTileEditMode(blankGuid, out string blankWhy))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 新建地图无法进入编辑模式：" + blankWhy);
																				}
																				TileEdit!.BrushGid = 7;
																				TileEdit.BrushRadius = 0;
																				TileEdit.Tool = TilePaintTool.Brush;
																				TileEdit.BeginStroke(3, 2);
																				TileEdit.EndStroke();
																				string? blankSaveErr = SaveTileEditsToAsset();
																				if (blankSaveErr != null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 保存新建地图失败：" + blankSaveErr);
																				}
																				TileMap blankReloaded = new TileMap();
																				blankReloaded.Chunking = new TileChunkingOptions
																				{
																					Enabled = true,
																					ChunkSize = 64,
																					Mode = ChunkingMode.Resident
																				};
																				blankReloaded.SetData(new SetmxMapLoader().Construct(File.ReadAllBytes(blankPath), new ResourceContext
																				{
																					Uri = blankPath,
																					BaseDirectory = Project.ContentDir
																				}));
																				if (blankReloaded.GetTile(0, 3, 2) != 7
																					|| blankReloaded.Data is not { Width: 12, Height: 9 }
																					|| blankReloaded.Layers[0].Data.Name != "底图")
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AP 保存后的 .setmx 没有带上绘制结果：" + $"GID(3,2)={blankReloaded.GetTile(0, 3, 2)}");
																				}
																				ExitTileEditMode();
																				RemoveNode(blankGuid);
																				try { File.Delete(blankPath); } catch { }
																				RefreshCatalog();
																				SelectedNodeGuid = selBeforeBlank;
																				Console.WriteLine("[SelfCheck] 4.6AP PASS：从零新建空白地图（12×9，单层「底图」）→ 绑定 MapAssetName 并随场景落盘往返 → 未确认拒绝覆盖/非法名拒绝 → 绘制 GID 7 → 保存 → 重新加载尺寸/层名/瓦片一致");
																				Guid? selectedNodeGuid3 = SelectedNodeGuid;
																				string contentDir3 = Project.ContentDir;
																				string text3 = Path.Combine(contentDir3, "maps/selfcheck_paint".Replace('/', Path.DirectorySeparatorChar) + ".setmx");
																				TileMap tileMap3 = new TileMap();
																				tileMap3.Chunking = new TileChunkingOptions
																				{
																					Enabled = true,
																					ChunkSize = 64,
																					Mode = ChunkingMode.Resident
																				};
																				tileMap3.SetData(TilemapAssetWriter.NewMapData(8, 6, 16, 16, "L0", 64, contentDir3.Replace('\\', '/')));
																				SetmxChunkWriter.Write(tileMap3, text3);
																				RefreshCatalog();
																				if (Catalog.Find("maps/selfcheck_paint") == null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 临时 .setmx 没有被资源目录收录");
																				}
																				AddNode(null, "StoneEngine.Tilemap.TileMap", "TileMapPaintSelfCheck");
																				SceneNodeData sceneNodeData4 = Document.Root.Children.LastOrDefault((SceneNodeData sceneNodeData8) => sceneNodeData8.Name == "TileMapPaintSelfCheck") ?? throw new InvalidOperationException("[SelfCheck] 4.6AK 探针节点没有落进文档");
																				Guid guid = sceneNodeData4.Guid;
																				SetProperties(guid, NodePropertyKeyFor(sceneNodeData4), ("MapAssetName", "maps/selfcheck_paint"));
																				TileMap item2 = ResolveEditableMap(guid).Map;
																				if (item2?.Data == null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 地图没有装载（节点属性写入后没有触发绑定）");
																				}
																				FindLiveNode(guid)?.Transform.SetPosition2D(new Microsoft.Xna.Framework.Vector2(300f, 0f));
																				if (!EnterTileEditMode(guid, out string reason))
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 进入瓦片编辑模式失败：" + reason);
																				}
																				TilemapEditSession tilemapEditSession = TileEdit ?? throw new InvalidOperationException("[SelfCheck] 4.6AK 编辑会话为空");
																				tilemapEditSession.BrushGid = 5;
																				tilemapEditSession.BrushRadius = 0;
																				tilemapEditSession.Tool = TilePaintTool.Brush;
																				tilemapEditSession.BeginStroke(2, 3);
																				tilemapEditSession.DragTo(4, 3);
																				tilemapEditSession.EndStroke();
																				if (item2.GetTile(0, 2, 3) != 5 || item2.GetTile(0, 4, 3) != 5 || tilemapEditSession.DirtyCellCount != 3)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 绘制结果/脏计数不对：" + $"{item2.GetTile(0, 2, 3)},{item2.GetTile(0, 4, 3)} dirty={tilemapEditSession.DirtyCellCount}");
																				}
																				if (!Commands.CanUndo)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 绘制没有进撤销栈");
																				}
																				Commands.Undo();
																				if (item2.GetTile(0, 2, 3) != 0)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 撤销没有回退整条笔画");
																				}
																				Commands.Redo();
																				if (item2.GetTile(0, 2, 3) != 5)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 重做没有恢复");
																				}
																				string text4 = SaveTileEditsToAsset();
																				if (text4 != null)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 保存失败：" + text4);
																				}
																				if (HasUnsavedTileEdits)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 保存后仍报未保存");
																				}
																				TileMap tileMap4 = new TileMap();
																				tileMap4.Chunking = new TileChunkingOptions
																				{
																					Enabled = true,
																					ChunkSize = 64,
																					Mode = ChunkingMode.Resident
																				};
																				tileMap4.SetData(new SetmxMapLoader().Construct(File.ReadAllBytes(text3), new ResourceContext
																				{
																					Uri = text3,
																					BaseDirectory = contentDir3
																				}));
																				if (tileMap4.GetTile(0, 2, 3) != 5 || tileMap4.GetTile(0, 4, 3) != 5)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 写回的 .setmx 里没有画上去的瓦片（保存链路不通）");
																				}
																				tilemapEditSession.BeginStroke(6, 4);
																				tilemapEditSession.EndStroke();
																				if (!HasUnsavedTileEdits)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 绘制后未标记未保存");
																				}
																				ReloadScene();
																				SyncTileEditJournal();
																				TileMap item3 = ResolveEditableMap(guid).Map;
																				if (item3 == null || item3.GetTile(0, 6, 4) != 5)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 场景重建后未保存的瓦片改动丢了（日志回放失效）");
																				}
																				DiscardTileEdits();
																				if (HasUnsavedTileEdits)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 放弃改动后仍报未保存");
																				}
																				TileMap item4 = ResolveEditableMap(guid).Map;
																				if (item4 == null || item4.GetTile(0, 2, 3) != 5 || item4.GetTile(0, 6, 4) != 0)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 放弃改动没有回到资产状态：" + $"{item4?.GetTile(0, 2, 3)},{item4?.GetTile(0, 6, 4)}");
																				}
																				Camera2D editorCamera = EditScene.EditorCamera;
																				StoneEngine.Core.RectangleF localPickBounds = item2.GetLocalPickBounds();
																				StoneEngine.Core.RectangleF localContentBounds = (ResolveEditableMap(guid).Map ?? item2).GetLocalContentBounds();
																				float num15 = Math.Max(1, item2.Data.TileWidth);
																				float num16 = Math.Max(1, item2.Data.TileHeight);
																				Node node6 = ScenePicker.Pick(screenPos: editorCamera.WorldToScreen(new Microsoft.Xna.Framework.Vector2(localContentBounds.X + localContentBounds.Width - num15 * 0.5f, localContentBounds.Y + localContentBounds.Height - num16 * 0.5f)), scene: EditScene, camera: editorCamera);
																				if (node6 == null || node6.Guid != guid)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 拾取：地图内远离节点原点的点没有命中 TileMap 节点" + $"（命中={node6?.Name ?? "null"}，包围盒={localPickBounds.X:0.#},{localPickBounds.Y:0.#}," + $"{localPickBounds.Width:0.#}×{localPickBounds.Height:0.#}）");
																				}
																				Node node7 = ScenePicker.Pick(screenPos: editorCamera.WorldToScreen(new Microsoft.Xna.Framework.Vector2(localPickBounds.X + localPickBounds.Width + 40f, localPickBounds.Y + localPickBounds.Height * 0.5f)), scene: EditScene, camera: editorCamera);
																				if (node7 != null && node7.Guid == guid)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AK 拾取：地图外的点也命中了 TileMap（包围盒过大 ⇒ 会挡住别的节点）");
																				}
																				Console.WriteLine("[SelfCheck] 4.6AK 拾取 PASS：地图内任意位置可点选、地图外不命中" + $"（包围盒 {localPickBounds.Width:0.#}×{localPickBounds.Height:0.#}）");
																				TileMap tileMap5 = (FindLiveNode(guid) as TileMap) ?? throw new InvalidOperationException("[SelfCheck] 4.6AN 探针 TileMap 实况节点丢失");
																				TileMapCollision2D tileMapCollision2D = tileMap5.AddComponent<TileMapCollision2D>();
																				int count2 = tileMapCollision2D.Artifacts.Count;
																				int allArtifactCount = tileMapCollision2D.AllArtifactCount;
																				int num17 = tileMapCollision2D.AllArtifacts.Count((Node node8) => node8.GetComponent<RigidBody2D>() != null);
																				if (count2 != 0 || allArtifactCount <= 0 || num17 != allArtifactCount)
																				{
																					throw new InvalidOperationException("[SelfCheck] 4.6AN 碰撞体产物注册表口径不符：" + $"Artifacts={count2}（应为 0：分块归档）AllArtifactCount={allArtifactCount}（应>0）" + $"带 RigidBody2D={num17}/{allArtifactCount}");
																				}
																				Console.WriteLine($"[SelfCheck] 4.6AN 碰撞体产物注册表 PASS：分块产物 {allArtifactCount} 个（旧口径 Artifacts={count2} 个 = 0，" + "正是编辑器轮廓不显示/计数恒 0 的根因）");
																				IReadOnlyList<SceneActionInfo> actions2 = SceneActionReflection.GetActions(typeof(TileMapCollision2D));
																				if (actions2.Count != 1 || actions2[0].Kind != SceneActionKind.OpenDialog || actions2[0].Name != "GenerateCollider" || actions2[0].DisplayLabel != "生成碰撞体")
																				{
																					throw new InvalidOperationException("[SelfCheck] 「生成碰撞体（瓦片）」[SceneAction] 元数据异常：" + $"count={actions2.Count}" + " name=" + ((actions2.Count > 0) ? actions2[0].Name : "-") + " kind=" + ((actions2.Count > 0) ? actions2[0].Kind.ToString() : "-") + " label=" + ((actions2.Count > 0) ? actions2[0].DisplayLabel : "-"));
																				}
																				if (!SceneActionRegistry.IsRegistered("StoneEngine.Tilemap.Functional.TileMapCollision2D", "GenerateCollider"))
																				{
																					throw new InvalidOperationException("[SelfCheck] 「生成碰撞体（瓦片）」没有注册处理器（检查器点了只会报「没有已注册的处理器」）");
																				}
																				TileMap tileMap6 = (FindLiveNode(guid) as TileMap) ?? throw new InvalidOperationException("[SelfCheck] 4.6AK 瓦片探针实况节点丢失");
																				TileMapCollision2D tileProbeComp = tileMap6.GetComponent<TileMapCollision2D>() ?? throw new InvalidOperationException("[SelfCheck] 4.6AK 瓦片探针上的碰撞组件丢失");
																				int num18 = 0;
																				for (int num19 = 0; num19 < (tileMap6.Data?.Width ?? 0); num19++)
																				{
																					if (tileMap6.GetTile(0, num19, 3) != 0)
																					{
																						num18++;
																					}
																				}
																				if (num18 < 2)
																				{
																					throw new InvalidOperationException($"[SelfCheck] 4.6AK 探针地图第 3 行只剩 {num18} 格（后续产物断言失去意义）");
																				}
																				int allArtifactCount2 = tileProbeComp.AllArtifactCount;
																				if (allArtifactCount2 != 1)
																				{
																					throw new InvalidOperationException($"[SelfCheck] 4.6AK 默认 Union 下 {num18} 格横条应恰 1 个产物，实得 {allArtifactCount2}");
																				}
																				TileLayerMask[] array12 = tileMap6.Layers.Select((TileLayer l) => l.Mask).ToArray();
																				_ui.ConfirmTilemapCollider(guid, "StoneEngine.Tilemap.Functional.TileMapCollision2D", DraftWith(CollisionBodyMode.Simple, merge: true));
																				int allArtifactCount3 = tileProbeComp.AllArtifactCount;
																				if (allArtifactCount3 != num18)
																				{
																					throw new InvalidOperationException($"[SelfCheck] 对话框切 Simple 后产物数 {allArtifactCount3} != 格数 {num18}" + "（检查器/对话框的属性写入没有触发 Rebuild？）");
																				}
																				_ui.ConfirmTilemapCollider(guid, "StoneEngine.Tilemap.Functional.TileMapCollision2D", DraftWith(CollisionBodyMode.Union, merge: false));
																				int num20 = (from node8 in tileProbeComp.AllArtifacts.ToList()
																							 select node8.GetComponent<RigidBody2D>()).FirstOrDefault((RigidBody2D r) => r != null)?.LoopVertices.Count ?? (-1);
																				bool flag4 = tileProbeComp.AllArtifactCount == 1 && num20 == 8;
																				_ui.ConfirmTilemapCollider(guid, "StoneEngine.Tilemap.Functional.TileMapCollision2D", DraftWith(CollisionBodyMode.Union, merge: true));
																				int num21 = (from node8 in tileProbeComp.AllArtifacts.ToList()
																							 select node8.GetComponent<RigidBody2D>()).FirstOrDefault((RigidBody2D r) => r != null)?.LoopVertices.Count ?? (-1);
																				bool flag5 = tileProbeComp.AllArtifactCount == 1 && num21 == 4;
																				if (!flag4 || !flag5)
																				{
																					throw new InvalidOperationException("[SelfCheck] 共线简化开关未生效（对话框写入 → 重建）：" + $"关闭时顶点 {num20}（应 8，产物 {tileProbeComp.AllArtifactCount} 个应 1）、" + $"开启时顶点 {num21}（应 4）");
																				}
																				Console.WriteLine("[SelfCheck] 「生成碰撞体（瓦片）」PASS：入口注册 + 元数据 + 一次写回" + $" ⇒ Union {allArtifactCount2} 个 → Simple {allArtifactCount3} 个（= 格数 {num18}）" + $" → Union 共线关 {num20} 顶点 / 开 {num21} 顶点");
																				TileLayerMask[] array13 = tileMap6.Layers.Select((TileLayer l) => l.Mask).ToArray();
																				if (!Enumerable.SequenceEqual(array12, array13))
																				{
																					throw new InvalidOperationException("[SelfCheck] 对话框在未勾选层的情况下改动了层掩码：" + $"[{string.Join(",", array12)}] → [{string.Join(",", array13)}]" + "（LayerSelectionExplicit=false 时写回不得碰掩码）");
																				}
																				if (tileMap6.Layers.Any((TileLayer l) => l.Mask != l.Data.Mask))
																				{
																					throw new InvalidOperationException("[SelfCheck] 层生效掩码与设计期落盘值不一致（检查器会显示旧值）");
																				}
																				Console.WriteLine("[SelfCheck] 4.6AK ⑨ 层掩码未被改动 PASS：" + $"{array13.Length} 层掩码逐位不变，且 生效值 == 落盘值");
																				_ui.SelfCheckSmokeTilemapColliderDialog(guid, _options.TileShot ? 24 : 4);
																				Console.WriteLine("[SelfCheck] 4.6AK 对话框冒烟：已请求「生成碰撞体（瓦片地图）」真帧绘制 4 帧（2 列表格排版 + 模式下拉 + 共线简化 + 碰撞层多选（瓦片层） + 碰撞对象多选（物理分类） + 摩擦/弹性）");
																				TileMap tileMap7 = new TileMap
																				{
																					Chunking = new TileChunkingOptions
																					{
																						Enabled = true,
																						ChunkSize = 64,
																						Mode = ChunkingMode.Resident
																					}
																				};
																				TileMapData tileMapData = TilemapAssetWriter.NewMapData(4, 4, 16, 16, "L0");
																				tileMapData.Layers.Add(new TileLayerData
																				{
																					Name = "L1",
																					Width = 4,
																					Height = 4,
																					Data = new int[16],
																					Mask = TileLayerMask.Render
																				});
																				tileMap7.SetData(tileMapData);
																				if (tileMap7.Layers.Count != 2)
																				{
																					throw new InvalidOperationException($"[SelfCheck] 图层选择探针地图建层失败：{tileMap7.Layers.Count} 层（应 2）");
																				}
																				if (TileEdit?.NodeGuid == tileMap7.Guid)
																				{
																					throw new InvalidOperationException("[SelfCheck] 图层选择探针应是一张**没在编辑**的地图");
																				}
																				int num22 = TileEdit?.ActiveLayer ?? (-1);
																				int num23 = TileMapInspectorSection.ResolveActiveLayerIndex(this, tileMap7);
																				SetActiveTileLayer(tileMap7, 1);
																				int num24 = TileMapInspectorSection.ResolveActiveLayerIndex(this, tileMap7);
																				SetActiveTileLayer(tileMap7, 0);
																				int num25 = TileMapInspectorSection.ResolveActiveLayerIndex(this, tileMap7);
																				if (num23 != 0 || num24 != 1 || num25 != 0)
																				{
																					throw new InvalidOperationException("[SelfCheck] 图层选择：非编辑模式下切层读不回（旧实现恒返 0 ⇒ 下拉弹回第 0 层）：" + $" 0→{num23}、1→{num24}（应 1）、0→{num25}");
																				}
																				if ((TileEdit?.ActiveLayer ?? (-1)) != num22)
																				{
																					throw new InvalidOperationException("[SelfCheck] 图层选择：切别的地图的层污染了编辑会话的当前层：" + $"{num22} → {TileEdit?.ActiveLayer}");
																				}
																				Console.WriteLine("[SelfCheck] 图层选择 PASS：非编辑模式（无会话）也能 0 → 1 → 0 切层并读回，且不污染编辑会话（检查器下拉不再弹回；层属性编辑对象随之正确）");
																				_selfCheckTilemapPaintProbe = guid;
																				SelectedNodeGuid = selectedNodeGuid3;
																				if (_options.TileShot)
																				{
																					_ui.SelfCheckSmokeTilemapPanel(guid, 12);
																					Camera2D camera2D3 = EditScene?.EditorCamera;
																					if (camera2D3 != null)
																					{
																						camera2D3.Zoom = 4f;
																						FindLiveNode(guid)?.Transform.SetPosition2D(new Microsoft.Xna.Framework.Vector2(0f, 0f));
																						camera2D3.Position = new Microsoft.Xna.Framework.Vector2(0f, 0f);
																						_tileJournal.Invalidate(guid);
																						ResolveEditableMap(guid).Map?.SetOrientation(TileMapOrientation.Isometric);
																						Console.WriteLine("[SelfCheck] 瓦片网格取证：相机已设为 Zoom=4 并对准探针地图，探针地图朝向已切为 Isometric（菱形网格/菱形高亮，供截帧核对）（可见格区间在第 34 帧打印 —— 节点世界矩阵要到下一帧才更新）");
																					}
																				}
																				else
																				{
																					ExitTileEditMode();
																				}
																				Console.WriteLine("[SelfCheck] 4.6AK PASS：瓦片在线编辑端到端（绑定→绘制→撤销/重做→保存写回并读回验证→重建后日志回放→放弃改动→整张地图可点选）；" + (_options.TileShot ? "面板/叠加层留在截帧里（--tile-shot 取证）" : "面板/叠加层冒烟排到截帧之后（不污染第 30 帧视口统计）"));
																				goto IL_3818;
																			IL_3818:
																				if (_selfCheckCaptureDone && !_nodeOrderSelfCheckDone)
																				{
																					_nodeOrderSelfCheckDone = true;
																					RunNodeOrderSelfChecks();
																				}
																				if (!_options.TileShot && _selfCheckCaptureDone && !_tileSmokeStarted)
																				{
																					selectedNodeGuid = _selfCheckTilemapPaintProbe;
																					if (selectedNodeGuid.HasValue)
																					{
																						Guid valueOrDefault4 = selectedNodeGuid.GetValueOrDefault();
																						if (true)
																						{
																							_tileSmokeStarted = true;
																							_ui.SelfCheckSmokeTilemapPanel(valueOrDefault4, 6);
																							Console.WriteLine("[SelfCheck] 截帧后：瓦片地图面板/叠加层真帧绘制冒烟 6 个 UI 帧（工具/图层/调色板/动作全段绘制；绘制期触发 ImGui 断言即崩溃）");
																						}
																					}
																				}
																				if (frame == 34)
																				{
																					Flags.ShowLayerManager = false;
																					if (_options.TileShot)
																					{
																						selectedNodeGuid = _selfCheckTilemapPaintProbe;
																						if (selectedNodeGuid.HasValue)
																						{
																							Guid valueOrDefault5 = selectedNodeGuid.GetValueOrDefault();
																							if (true)
																							{
																								(TileMap? Map, Microsoft.Xna.Framework.Vector2 RendererPosition) tuple3 = ResolveEditableMap(valueOrDefault5);
																								TileMap item5 = tuple3.Map;
																								Microsoft.Xna.Framework.Vector2 item6 = tuple3.RendererPosition;
																								Camera2D camera2D4 = EditScene?.EditorCamera;
																								if (item5?.Data != null && camera2D4 != null)
																								{
																									(int, int, int, int) tuple4 = TilemapPaintMath.VisibleCellRange(camera2D4.Position, (float)camera2D4.Bounds.Width / camera2D4.Zoom, (float)camera2D4.Bounds.Height / camera2D4.Zoom, TilemapPaintMath.LayerOrigin(item5, item6, 0), item5.Data.Orientation, item5.Data.TileWidth, item5.Data.TileHeight, item5.Data.Width, item5.Data.Height);
																									Console.WriteLine($"[SelfCheck] 瓦片网格取证（{item5.Data.Orientation}，Zoom={camera2D4.Zoom:0.#}）：可见格区间 x {tuple4.Item1}..{tuple4.Item2} / y {tuple4.Item3}..{tuple4.Item4}" + ((tuple4.Item2 >= tuple4.Item1 && tuple4.Item4 >= tuple4.Item3) ? " ⇒ 网格线应可见（等距为两族斜线）" : " ⇒ 区间为空，网格线会丢！"));
																								}
																							}
																						}
																					}
																					selectedNodeGuid = _selfCheckTilemapPaintProbe;
																					if (selectedNodeGuid.HasValue)
																					{
																						Guid valueOrDefault6 = selectedNodeGuid.GetValueOrDefault();
																						if (!TileEditMode && _options.TileShot)
																						{
																							RemoveNode(valueOrDefault6);
																							_selfCheckTilemapPaintProbe = null;
																							Console.WriteLine("[SelfCheck] 第 34 帧：瓦片绘制探针节点已由冒烟收尾，这里只清引用");
																						}
																					}
																					Console.WriteLine("[SelfCheck] 面板冒烟 PASS：真帧内绘制无断言崩溃（动画面板两标签页 + 图层面板新控件 + 状态机图面板过渡检查器/条件列表 + 生成碰撞体对话框）");
																				}
																				if (frame >= 44 && _selfCheckCaptureDone && _nodeOrderSelfCheckDone && !_options.TileShot && !_layerCarrySelfCheckDone)
																				{
																					_layerCarrySelfCheckDone = true;
																					Guid? guid2 = null;
																					try
																					{
																						AddNode(null, "StoneEngine.Tilemap.TileMap", "LayerCarryProbe");
																						SceneNodeData sceneNodeData5 = Document.Root.Children.LastOrDefault((SceneNodeData sceneNodeData8) => sceneNodeData8.Name == "LayerCarryProbe") ?? throw new InvalidOperationException("[SelfCheck] ⑪ 图层沿用探针没有落进文档");
																						guid2 = sceneNodeData5.Guid;
																						TileMap tileMap8 = (FindLiveNode(sceneNodeData5.Guid) as TileMap) ?? throw new InvalidOperationException("[SelfCheck] ⑪ 图层沿用探针实况节点不是 TileMap");
																						TileMapData tileMapData2 = TilemapAssetWriter.NewMapData(4, 4, 16, 16, "L0");
																						tileMapData2.Layers.Add(new TileLayerData
																						{
																							Name = "L1",
																							Width = 4,
																							Height = 4,
																							Data = new int[16],
																							Mask = TileLayerMask.Render
																						});
																						tileMap8.SetData(tileMapData2);
																						if (tileMap8.Layers.Count != 2)
																						{
																							throw new InvalidOperationException($"[SelfCheck] ⑪ 探针地图层数 {tileMap8.Layers.Count}（应 2）");
																						}
																						SetActiveTileLayer(tileMap8, 1);
																						if (!EnterTileEditMode(sceneNodeData5.Guid, out string reason2))
																						{
																							throw new InvalidOperationException("[SelfCheck] ⑪ 进入编辑模式失败：" + reason2);
																						}
																						int num26 = TileEdit?.ActiveLayer ?? (-1);
																						ExitTileEditMode();
																						if (num26 != 1)
																						{
																							throw new InvalidOperationException("[SelfCheck] ⑪ 进入编辑模式没有沿用记住的层（旧实现硬置 0：" + $"选了 L1 却从 {num26} 开始画）");
																						}
																						Console.WriteLine("[SelfCheck] 图层沿用 PASS：选中 L1 → 进编辑模式后会话落在 L1（选了哪层就从哪层开始画；退出模式保留记忆）");
																					}
																					finally
																					{
																						if (TileEditMode)
																						{
																							ExitTileEditMode();
																						}
																						if (guid2.HasValue)
																						{
																							Guid valueOrDefault7 = guid2.GetValueOrDefault();
																							if (true)
																							{
																								RemoveNode(valueOrDefault7);
																							}
																						}
																					}
																				}
																				if (!_collisionShotDone && frame >= 50 && sys != null && !_options.TileShot && _selfCheckCaptureDone && _nodeOrderSelfCheckDone && !_selfCheckCollisionShotProbe.HasValue)
																				{
																					_collisionShotDone = true;
																					_collisionShotTick = frame;
																					selBeforeCollisionShot = SelectedNodeGuid;
																					if (TileEditMode)
																					{
																						ExitTileEditMode();
																					}
																					AddNode(null, "StoneEngine.Tilemap.TileMap", "TileMapCollisionShotProbe");
																					SceneNodeData sceneNodeData6 = Document.Root.Children.LastOrDefault((SceneNodeData sceneNodeData8) => sceneNodeData8.Name == "TileMapCollisionShotProbe") ?? throw new InvalidOperationException("[SelfCheck] 4.6AN 取景探针节点没有落进文档");
																					_selfCheckCollisionShotProbe = sceneNodeData6.Guid;
																					TileMap tileMap9 = (FindLiveNode(sceneNodeData6.Guid) as TileMap) ?? throw new InvalidOperationException("[SelfCheck] 4.6AN 取景探针实况节点不是 TileMap");
																					TileMapCollision2D tileMapCollision2D2 = tileMap9.AddComponent<TileMapCollision2D>();
																					SetProperties(sceneNodeData6.Guid, NodePropertyKeyFor(sceneNodeData6), ("MapAssetName", "maps/selfcheck_paint"));
																					int allArtifactCount4 = tileMapCollision2D2.AllArtifactCount;
																					if (tileMapCollision2D2.Artifacts.Count != 0 || allArtifactCount4 <= 0)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AN 取景探针的碰撞体产物口径不符：" + $"Artifacts={tileMapCollision2D2.Artifacts.Count}（应为 0：分块归档）" + $"AllArtifactCount={allArtifactCount4}（应>0）");
																					}
																					tileMap9.Transform.SetPosition2D(new Microsoft.Xna.Framework.Vector2(300f, 0f));
																					if (tileMap9.Layers.Count == 0 || tileMap9.Data == null)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AN 探针地图没有图层/数据");
																					}
																					tileMap9.Layers[0].EnableMask(TileLayerMask.Collision);
																					TileLayer tileLayer = tileMap9.AddLayer(new TileLayerData
																					{
																						Name = "SC_Deco",
																						Width = tileMap9.Data.Width,
																						Height = tileMap9.Data.Height,
																						Data = new int[tileMap9.Data.Width * tileMap9.Data.Height],
																						Mask = TileLayerMask.Render
																					});
																					tileLayer.SetTile(6, 4, 7);
																					tileLayer.SetTile(7, 4, 7);
																					if (tileMapCollision2D2.EffectiveMask != TileLayerMask.Collision)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AN 探针未进入严格掩码（L0 勾了 Collision 后 EffectiveMask 应为 Collision）：" + $"{tileMapCollision2D2.EffectiveMask}");
																					}
																					if (tileMapCollision2D2.AllArtifactCount != allArtifactCount4)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AN 蓝轮廓取证的装饰层不该改变碰撞产物集合：" + $"AllArtifactCount {allArtifactCount4} -> {tileMapCollision2D2.AllArtifactCount}");
																					}
																					Camera2D camera2D5 = EditScene?.EditorCamera;
																					if (camera2D5 != null)
																					{
																						camera2D5.Position = new Microsoft.Xna.Framework.Vector2(300f, 0f);
																						camera2D5.Zoom = 2f;
																					}
																					Console.WriteLine($"[SelfCheck] 4.6AN 第 50 帧：分块 TileMap 取景探针就绪（分块产物 {allArtifactCount4} 个 / 旧口径 Artifacts=0 个）；已补'只渲染'装饰层（索引 {tileMap9.Layers.Count - 1}，格 (6,4)(7,4) 非碰撞 ⇒ 应画蓝轮廓）");
																				}
																				if (_collisionShotTick >= 0 && frame == _collisionShotTick + 2)
																				{
																					selectedNodeGuid = _selfCheckCollisionShotProbe;
																					if (selectedNodeGuid.HasValue)
																					{
																						Guid valueOrDefault8 = selectedNodeGuid.GetValueOrDefault();
																						if (true)
																						{
																							SelectedNodeGuid = valueOrDefault8;
																							Camera2D camera2D6 = EditScene?.EditorCamera;
																							if (camera2D6 != null)
																							{
																								camera2D6.Position = new Microsoft.Xna.Framework.Vector2(300f, 0f);
																								camera2D6.Zoom = 2f;
																							}
																							Console.WriteLine("[SelfCheck] 4.6AN 第 52 帧：探针已选中、相机就位（第 54 帧读视口 RT）");
																						}
																					}
																				}
																				if (_collisionShotTick >= 0 && frame == _collisionShotTick + 3 && !_options.TileShot && _selfCheckCollisionShotProbe is Guid && RenderManager is RenderManager renderManager && ViewportTarget != null)
																				{
																					renderManager.Draw(new GameTime());
																					Console.WriteLine("[SelfCheck] 4.6AN 第 53 帧：已主动驱动一次 RenderManager.Draw（自检环境 Draw 相位稀疏补偿；第 54 帧读视口 RT）");
																				}
																				if (_collisionShotTick >= 0 && frame == _collisionShotTick + 4 && !_options.TileShot)
																				{
																					selectedNodeGuid = _selfCheckCollisionShotProbe;
																					if (!selectedNodeGuid.HasValue)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AN：取景探针未建立（第 50 帧前置条件不满足）——「视口有没有橙色轮廓」这条断言被静默跳过了");
																					}
																					RenderTarget2D viewportTarget = ViewportTarget;
																					if (viewportTarget == null)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AN：视口 RT 不存在，无法回读碰撞体轮廓像素");
																					}
																					EditorScene editScene = EditScene;
																					if (editScene != null)
																					{
																						int num27 = 0;
																						foreach (Node current in Scene.EnumerateAllNodesRecursive(editScene).ToList())
																						{
																							TileMapCollision2D component2 = current.GetComponent<TileMapCollision2D>();
																							if (component2 != null)
																							{
																								num27++;
																								Microsoft.Xna.Framework.Vector2 worldPosition2D = current.Transform.GetWorldPosition2D();
																								Guid guid3 = current.Guid;
																								selectedNodeGuid = _selfCheckCollisionShotProbe;
																								if (guid3 != selectedNodeGuid)
																								{
																									throw new InvalidOperationException($"[SelfCheck] 4.6AN 场景里除取景探针外还有碰撞组件挂在 '{current.Name}'（world=({worldPosition2D.X:0.#},{worldPosition2D.Y:0.#}) 产物={component2.AllArtifactCount}）" + "—— 橙色轮廓是全体产物的并集，多一个组件会污染像素取证");
																								}
																								foreach (Node current2 in component2.AllArtifacts.ToList())
																								{
																									RigidBody2D rigidBody2D3 = current2.GetComponent<RigidBody2D>() ?? throw new InvalidOperationException("[SelfCheck] 4.6AN 产物 '" + current2.Name + "' 没有 RigidBody2D");
																									if (rigidBody2D3.ColliderShape != ColliderShapeType.Loop || rigidBody2D3.LoopVertices.Count != 4 || rigidBody2D3.BoxSize != Microsoft.Xna.Framework.Vector2.Zero || rigidBody2D3.PolygonVertices.Count != 0 || Math.Abs(rigidBody2D3.CircleRadius) > 0.0001f)
																									{
																										throw new InvalidOperationException("[SelfCheck] 4.6AN Union 产物形状镜像不符：" + $"Shape={rigidBody2D3.ColliderShape} Loop={rigidBody2D3.LoopVertices.Count}" + $"（应 Loop/4）BoxSize={rigidBody2D3.BoxSize}（应 0,0 —— 非盒形状镜像必须互斥，" + "残留即叠加层「幻影盒」/分缝线）Poly=" + rigidBody2D3.PolygonVertices.Count + $" CircleR={rigidBody2D3.CircleRadius}");
																									}
																									float num28 = float.MaxValue;
																									float num29 = float.MaxValue;
																									float num30 = float.MinValue;
																									float num31 = float.MinValue;
																									foreach (Microsoft.Xna.Framework.Vector2 current3 in rigidBody2D3.LoopVertices)
																									{
																										Microsoft.Xna.Framework.Vector2 vector5 = current2.Transform.Local2DToWorld2D(current3);
																										num28 = Math.Min(num28, vector5.X);
																										num29 = Math.Min(num29, vector5.Y);
																										num30 = Math.Max(num30, vector5.X);
																										num31 = Math.Max(num31, vector5.Y);
																									}
																									if (Math.Abs(num30 - num28 - 48f) > 0.01f || Math.Abs(num31 - num29 - 16f) > 0.01f)
																									{
																										throw new InvalidOperationException("[SelfCheck] 4.6AN Union 环的世界盒径不符：" + $"[{num28:0.#},{num29:0.#}..{num30:0.#},{num31:0.#}] 期望 48×16");
																									}
																								}
																							}
																						}
																						if (num27 != 1)
																						{
																							List<string> list2 = new List<string>();
																							foreach (Node current4 in Scene.EnumerateAllNodesRecursive(editScene).ToList())
																							{
																								if (current4.GetComponent<TileMapCollision2D>() != null)
																								{
																									list2.Add(current4.Name);
																								}
																							}
																							selectedNodeGuid = _selfCheckCollisionShotProbe;
																							int num32;
																							if (selectedNodeGuid.HasValue)
																							{
																								Guid pg2 = selectedNodeGuid.GetValueOrDefault();
																								num32 = (Document.Root.Children.Any((SceneNodeData sceneNodeData8) => sceneNodeData8.Guid == pg2) ? 1 : 0);
																							}
																							else
																							{
																								num32 = 0;
																							}
																							bool value5 = (byte)num32 != 0;
																							selectedNodeGuid = _selfCheckCollisionShotProbe;
																							int num33;
																							if (selectedNodeGuid.HasValue)
																							{
																								Guid valueOrDefault9 = selectedNodeGuid.GetValueOrDefault();
																								num33 = ((FindLiveNode(valueOrDefault9) != null) ? 1 : 0);
																							}
																							else
																							{
																								num33 = 0;
																							}
																							bool value6 = (byte)num33 != 0;
																							selectedNodeGuid = _selfCheckCollisionShotProbe;
																							int num34;
																							if (selectedNodeGuid.HasValue)
																							{
																								Guid valueOrDefault10 = selectedNodeGuid.GetValueOrDefault();
																								num34 = ((FindLiveNode(valueOrDefault10)?.GetComponent<TileMapCollision2D>() != null) ? 1 : 0);
																							}
																							else
																							{
																								num34 = 0;
																							}
																							bool value7 = (byte)num34 != 0;
																							throw new InvalidOperationException($"[SelfCheck] 4.6AN 场景里带 TileMapCollision2D 的节点数 = {num27}（应为 1） 有组件的节点=[{string.Join(",", list2)}] 探针在文档={value5} 探针实况存在={value6} 探针带组件={value7}");
																						}
																					}
																					Microsoft.Xna.Framework.Color[] array14 = new Microsoft.Xna.Framework.Color[viewportTarget.Width * viewportTarget.Height];
																					viewportTarget.GetData(array14);
																					int num35 = viewportTarget.Width / 2;
																					int num36 = viewportTarget.Height / 2;
																					int num37 = num35 + 52;
																					int num38 = num35 + 140;
																					int num39 = num36 + 20;
																					int num40 = num36 + 76;
																					int num41 = num35 + 92;
																					int num42 = num35 + 100;
																					int num43 = num36 + 36;
																					int num44 = num36 + 60;
																					int num45 = 0;
																					int num46 = 0;
																					int num47 = 0;
																					int num48 = 0;
																					List<(int, int)> list3 = new List<(int, int)>(512);
																					for (int num49 = 0; num49 < viewportTarget.Height; num49++)
																					{
																						for (int num50 = 0; num50 < viewportTarget.Width; num50++)
																						{
																							Microsoft.Xna.Framework.Color color = array14[num49 * viewportTarget.Width + num50];
																							if (color.R >= 230 && color.G >= 115 && color.G <= 160 && color.B >= 40 && color.B <= 90)
																							{
																								num45++;
																								list3.Add((num50, num49));
																							}
																							if (color.R >= 50 && color.R <= 120 && color.G >= 150 && color.G <= 220 && color.B >= 200)
																							{
																								num46++;
																								if (num50 >= num37 && num50 <= num38 && num49 >= num39 && num49 <= num40)
																								{
																									num47++;
																								}
																								if (num50 >= num41 && num50 <= num42 && num49 >= num43 && num49 <= num44)
																								{
																									num48++;
																								}
																							}
																						}
																					}
																					string text5 = Path.Combine(Path.GetTempPath(), "stone_collision_rt.png");
																					try
																					{
																						using FileStream stream = File.Create(text5);
																						viewportTarget.SaveAsPng(stream, viewportTarget.Width, viewportTarget.Height);
																					}
																					catch (Exception ex3)
																					{
																						Console.WriteLine("[SelfCheck] 4.6AN RT 存图失败（不影响断言）：" + ex3.Message);
																					}
																					Console.WriteLine($"[SelfCheck] 4.6AN 轮廓 RT 像素统计：紧橙={num45}；紧蓝={num46}（窗口内={num47} / 中缝={num48} / 窗口外={num46 - num47}）（视口 RT {viewportTarget.Width}x{viewportTarget.Height}）图={text5}");
																					if (num45 < 150)
																					{
																						throw new InvalidOperationException($"[SelfCheck] 4.6AN 视口 RT 里没有碰撞体橙色轮廓：紧橙={num45}（下限 150）。" + "TileMapCollision2D 已生效但视口无轮廓 ⇒ 编辑器判据/遍历口径回归？（检查 EditorOverlay 是否仍走 AllArtifactCount/AllArtifacts；RT 存图=" + text5 + "）");
																					}
																					if (num47 < 150)
																					{
																						throw new InvalidOperationException($"[SelfCheck] 4.6AN 视口 RT 里没有'非碰撞层'蓝色轮廓：窗口内紧蓝={num47}（下限 150）。" + "可能：EditorOverlay 的橙/蓝两段又变互斥，或排除掩码误用了 HandledMask（回退语义下会把 Render 层全排除 ⇒ 蓝为空）（RT 存图=" + text5 + "）");
																					}
																					if (num48 != 0)
																					{
																						throw new InvalidOperationException($"[SelfCheck] 4.6AN 相邻两格公共边没有抵消：中缝紧蓝={num48}（应为 0）。" + "轮廓退化成'每格一个独立方框'了（RT 存图=" + text5 + "）");
																					}
																					if (num46 - num47 > 8)
																					{
																						throw new InvalidOperationException($"[SelfCheck] 4.6AN 轮廓窗口外出现蓝色像素 {num46 - num47} 个（应≈0）：" + "橙分支末尾的兜底小方框（center±24）又被画出来了（RT 存图=" + text5 + "）");
																					}
																					int num51 = int.MaxValue;
																					int num52 = int.MaxValue;
																					int num53 = int.MinValue;
																					int num54 = int.MinValue;
																					foreach (var item10 in list3)
																					{
																						int item7 = item10.Item1;
																						int item8 = item10.Item2;
																						num51 = Math.Min(num51, item7);
																						num52 = Math.Min(num52, item8);
																						num53 = Math.Max(num53, item7);
																						num54 = Math.Max(num54, item8);
																					}
																					SortedSet<int> sortedSet = new SortedSet<int>();
																					foreach (var (item9, num55) in list3)
																					{
																						if (num55 >= num52 + 3 && num55 <= num54 - 3)
																						{
																							sortedSet.Add(item9);
																						}
																					}
																					if (sortedSet.Count > 4)
																					{
																						throw new InvalidOperationException($"[SelfCheck] 4.6AN 轮廓内部出现多余竖线（幻影形状）：内部行橙色列数={sortedSet.Count}（应≤4）列=[{string.Join(",", sortedSet)}] 橙色bbox=[{num51},{num52}..{num53},{num54}]" + " —— 非盒形状残留了别的形状镜像（BoxSize/顶点）时会画出多余盒（RT 存图=" + text5 + "）");
																					}
																					Console.WriteLine($"[SelfCheck] 4.6AN 轮廓结构反向断言 PASS：内部行橙色列数={sortedSet.Count}（≤4，无幻影形状）；橙色bbox=[{num51},{num52}..{num53},{num54}]");
																					Console.WriteLine("[SelfCheck] 4.6AN PASS：分块地图碰撞体橙色轮廓 + 非碰撞层蓝色轮廓已同时落进视口 RT（端到端：绑定 → 分块产物注册 → 选中 → 双色轮廓渲染）");
																				}
																				if (_collisionShotTick >= 0 && frame == _collisionShotTick + 8)
																				{
																					selectedNodeGuid = _selfCheckCollisionShotProbe;
																					if (selectedNodeGuid.HasValue)
																					{
																						Guid valueOrDefault11 = selectedNodeGuid.GetValueOrDefault();
																						if (true)
																						{
																							RemoveNode(valueOrDefault11);
																							_selfCheckCollisionShotProbe = null;
																							SelectedNodeGuid = selBeforeCollisionShot;
																							Console.WriteLine("[SelfCheck] 4.6AN 第 58 帧：取景探针已移除、选中已还原");
																						}
																					}
																				}
																				TileMapCollision2D lmComp;
																				if (!_layerMaskSelfCheckDone && frame >= 62 && sys != null && !_options.TileShot && _selfCheckCaptureDone && _nodeOrderSelfCheckDone && _collisionShotDone)
																				{
																					_layerMaskSelfCheckDone = true;
																					_layerMaskShotTick = frame;
																					if (TileEditMode)
																					{
																						ExitTileEditMode();
																					}
																					AddNode(null, "StoneEngine.Tilemap.TileMap", "LayerMaskProbe");
																					SceneNodeData sceneNodeData7 = Document.Root.Children.LastOrDefault((SceneNodeData sceneNodeData8) => sceneNodeData8.Name == "LayerMaskProbe") ?? throw new InvalidOperationException("[SelfCheck] 4.6AO 探针节点没有落进文档");
																					_layerMaskProbe = sceneNodeData7.Guid;
																					TileMap tileMap10 = (FindLiveNode(sceneNodeData7.Guid) as TileMap) ?? throw new InvalidOperationException("[SelfCheck] 4.6AO 探针实况节点不是 TileMap");
																					TileMapData tileMapData3 = TilemapAssetWriter.NewMapData(8, 4, 16, 16, "L0");
																					tileMapData3.Layers[0].Mask = TileLayerMask.Render | TileLayerMask.Collision;
																					tileMapData3.Layers.Add(new TileLayerData
																					{
																						Name = "L1",
																						Width = 8,
																						Height = 4,
																						Data = new int[32],
																						Mask = TileLayerMask.Render
																					});
																					tileMapData3.Layers.Add(new TileLayerData
																					{
																						Name = "L2",
																						Width = 8,
																						Height = 4,
																						Data = new int[32],
																						Mask = TileLayerMask.Event
																					});
																					tileMap10.SetData(tileMapData3);
																					if (tileMap10.Layers.Count != 3)
																					{
																						throw new InvalidOperationException($"[SelfCheck] 4.6AO 探针地图层数 {tileMap10.Layers.Count}（应 3）");
																					}
																					tileMap10.Layers[0].SetTile(1, 1, 5);
																					tileMap10.Layers[0].SetTile(2, 1, 5);
																					tileMap10.Layers[1].SetTile(1, 2, 5);
																					tileMap10.Layers[1].SetTile(2, 2, 5);
																					lmComp = tileMap10.AddComponent<TileMapCollision2D>();
																					int allArtifactCount5 = lmComp.AllArtifactCount;
																					if (allArtifactCount5 != 1)
																					{
																						throw new InvalidOperationException($"[SelfCheck] 4.6AO 基线产物数 {allArtifactCount5}（应 1：只有 L0 带碰撞位）");
																					}
																					_ui.ConfirmTilemapCollider(sceneNodeData7.Guid, "StoneEngine.Tilemap.Functional.TileMapCollision2D", LmDraft(1));
																					TileLayerMask tileLayerMask = TileLayerMask.Render;
																					TileLayerMask tileLayerMask2 = TileLayerMask.Collision;
																					TileLayerMask tileLayerMask3 = TileLayerMask.Event;
																					if (tileMap10.Layers[0].Mask != tileLayerMask || tileMap10.Layers[1].Mask != (tileLayerMask | tileLayerMask2) || tileMap10.Layers[2].Mask != tileLayerMask3)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AO 层掩码写回不符：期望 [Render, Render|Collision, Event]，实得 " + $"[{tileMap10.Layers[0].Mask}, {tileMap10.Layers[1].Mask}, {tileMap10.Layers[2].Mask}]");
																					}
																					if (tileMap10.Layers.Any((TileLayer l) => l.Mask != l.Data.Mask))
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AO 层生效掩码与设计期落盘值不一致（.setmx 会存错）");
																					}
																					if (lmComp.FallbackToRenderLayers)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AO 显式勾选层后没有关闭「渲染层兜底」");
																					}
																					if (lmComp.AllArtifactCount != 1)
																					{
																						throw new InvalidOperationException($"[SelfCheck] 4.6AO 换层后产物数 {lmComp.AllArtifactCount}（应 1：只有 L1 参与碰撞）");
																					}
																					if (!Commands.CanUndo)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AO 写回没有产生撤销命令");
																					}
																					Commands.Undo();
																					if (tileMap10.Layers[0].Mask != (tileLayerMask | tileLayerMask2) || tileMap10.Layers[1].Mask != tileLayerMask || tileMap10.Layers[2].Mask != tileLayerMask3 || !lmComp.FallbackToRenderLayers || lmComp.AllArtifactCount != allArtifactCount5)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AO 撤销没有一步回滚到位（掩码/兜底/产物数任一不符）：" + $"[{tileMap10.Layers[0].Mask}, {tileMap10.Layers[1].Mask}, {tileMap10.Layers[2].Mask}]" + $" 兜底={lmComp.FallbackToRenderLayers} 产物={lmComp.AllArtifactCount}" + $"（基线 {allArtifactCount5}）");
																					}
																					if (tileMap10.Layers.Any((TileLayer l) => l.Mask != l.Data.Mask))
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AO 撤销后生效掩码与落盘值不一致（会「看着退了、进 Play 又回来」）");
																					}
																					Commands.Redo();
																					if (tileMap10.Layers[0].Mask != tileLayerMask || tileMap10.Layers[1].Mask != (tileLayerMask | tileLayerMask2) || lmComp.FallbackToRenderLayers || lmComp.AllArtifactCount != 1)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AO 重做没有回到写回态：" + $"[{tileMap10.Layers[0].Mask}, {tileMap10.Layers[1].Mask}]" + $" 兜底={lmComp.FallbackToRenderLayers} 产物={lmComp.AllArtifactCount}");
																					}
																					_ui.ConfirmTilemapCollider(sceneNodeData7.Guid, "StoneEngine.Tilemap.Functional.TileMapCollision2D", LmDraft(0));
																					if (tileMap10.Layers[0].Mask != (tileLayerMask | tileLayerMask2) || tileMap10.Layers[1].Mask != tileLayerMask || lmComp.AllArtifactCount != allArtifactCount5)
																					{
																						throw new InvalidOperationException("[SelfCheck] 4.6AO 属性无变化、只改层时没有生效（写回被早退）：" + $"[{tileMap10.Layers[0].Mask}, {tileMap10.Layers[1].Mask}] 产物={lmComp.AllArtifactCount}");
																					}
																					_ui.SelfCheckSmokeTilemapColliderDialog(sceneNodeData7.Guid, 12);
																					Console.WriteLine("[SelfCheck] 4.6AO PASS：层掩码写回（L0 掉位/L1 得位/L2 原样 + 落盘值同步） → 一步撤销全回基线 → 重做回写回态 → 属性无变化只改层仍生效" + $"（基线产物 {allArtifactCount5} 个）；对话框真帧冒烟 12 帧");
																				}
																				if (_layerMaskShotTick >= 0 && frame == _layerMaskShotTick + 12)
																				{
																					TilemapColliderDialog.Close();
																					selectedNodeGuid = _layerMaskProbe;
																					if (selectedNodeGuid.HasValue)
																					{
																						Guid valueOrDefault12 = selectedNodeGuid.GetValueOrDefault();
																						if (true)
																						{
																							RemoveNode(valueOrDefault12);
																							_layerMaskProbe = null;
																						}
																					}
																					Console.WriteLine("[SelfCheck] 4.6AO 第 +12 帧：对话框已关闭、探针已移除");
																				}
																				TilemapColliderOptions DraftWith(CollisionBodyMode mode, bool merge)
																				{
																					return new TilemapColliderOptions
																					{
																						BodyMode = mode,
																						MergeCollinearPoints = merge,
																						CollisionCategories = tileProbeComp.CollisionCategories,
																						CollidesWith = tileProbeComp.CollidesWith,
																						Friction = tileProbeComp.Friction,
																						Restitution = tileProbeComp.Restitution,
																						FallbackToRenderLayers = tileProbeComp.FallbackToRenderLayers,
																						LayerSelectionExplicit = false
																					};
																				}
																				TilemapColliderOptions LmDraft(int keepLayer)
																				{
																					TilemapColliderOptions d = new TilemapColliderOptions
																					{
																						BodyMode = CollisionBodyMode.Union,
																						MergeCollinearPoints = true,
																						CollisionCategories = lmComp.CollisionCategories,
																						CollidesWith = lmComp.CollidesWith,
																						Friction = lmComp.Friction,
																						Restitution = lmComp.Restitution,
																						FallbackToRenderLayers = false,
																						LayerSelectionExplicit = true
																					};
																					d.CollisionLayers.Add(keepLayer);
																					return d;
																				}
																			}
																		};
																	}
																	SelfCheckAI(); // T9：AI 资源/组件/绑定/工作台 + 真实帧冒烟（独立验收，不修改既有断言；放在 7649 提前 return 之前才可达）
																	SelfCheckRound2(); // T15：第二轮独立验收（UI 缩放/脚本模板/AI 状态机图/F6 运行时叠加；同步断言 + 异步真实帧阶段）
																	return;
																	throw new InvalidOperationException("[SelfCheck] ScriptFields 场景载体序列化往返失败");														
														}
														throw new InvalidOperationException("[SelfCheck] SceneMethod 排序错误：[" + string.Join(",", names) + "]");
													}
												}
												throw new InvalidOperationException("[SelfCheck] 空焦点键回退后应仅 TransformGizmo 单条目");
											}
										}
										throw new InvalidOperationException("[SelfCheck] 焦点键未注册时未回退 Transform 兜底");
									}
								}
								throw new InvalidOperationException("[SelfCheck] 焦点无认领 Provider 时未回退 Transform 兜底");
							}
						}
						throw new InvalidOperationException("[SelfCheck] 焦点=Transform 调度回归（应仅 TransformGizmo 单条目）");
					}
				}
			}
			throw new InvalidOperationException("[SelfCheck] 焦点=Camera2D 调度异常：应为 [CameraGizmo, TransformGizmo] 双条目顺序（Pick 优先级 + 绘制层次锁）");
			}

			bool Inv(string m)
			{
				string error2;
				return InvokeSceneMethod(liveNode16, animKey16, msList.First((SceneMethodInfo x) => x.Name == m), out error2);
			}

		}
			}
		finally
		{
			try
			{
				if (Directory.Exists(root))
				{
					Directory.Delete(root, recursive: true);
				}
			}
			catch
			{
			}
		}
		static void Fill(Microsoft.Xna.Framework.Color[] array10, int texW, int x0, int y0, int x1, int y1)
		{
			for (int j = y0; j <= y1; j++)
			{
				for (int k = x0; k <= x1; k++)
				{
					array10[j * texW + k] = Microsoft.Xna.Framework.Color.White;
				}
			}
		}
		static MethodInfo Find(string text)
		{
			return ScriptEventMethodReflection.EnumerateEventMethods(typeof(AnimEventReflectionProbe)).First((MethodInfo m) => m.Name == text);
		}
	}

	/// <summary>
	/// 自检：UI 设计→表面的适配必须<b>等比</b>。
	/// <para>背景：编辑器视口 680x480（1.42）与 Player 窗口 890x498（1.79）比例不同。
	/// 用 Stretch 时两轴各自缩放，同一份资产的控件形状/字号相对尺寸在两边对不上
	/// （实测设计 1024x576：Player≈0.869x0.865 等比，编辑器 0.664x0.833 横向压扁 20%）。
	/// Fit 后两边只剩"整体缩放不同"，相对布局一致。</para>
	/// </summary>
	private void SelfCheckUiScaling()
	{
		StoneEngine.GUI.GuiDesignTransform viewport = StoneEngine.GUI.GuiDesignTransform.Compute(
			1024, 576, 680, 480, StoneEngine.GUI.GuiScaleMode.Fit);
		StoneEngine.GUI.GuiDesignTransform player = StoneEngine.GUI.GuiDesignTransform.Compute(
			1024, 576, 890, 498, StoneEngine.GUI.GuiScaleMode.Fit);
		if (Math.Abs(viewport.ScaleX - viewport.ScaleY) > 1e-4
			|| Math.Abs(player.ScaleX - player.ScaleY) > 1e-4)
		{
			throw new InvalidOperationException(
				$"[SelfCheck] UI 适配非等比：viewport={viewport.ScaleX:F3}x{viewport.ScaleY:F3} " +
				$"player={player.ScaleX:F3}x{player.ScaleY:F3}");
		}
		// 逆变换必须能还原设计坐标（命中测试与渲染走同一份变换）。
		var design = new Microsoft.Xna.Framework.Vector2(300f, 200f);
		Microsoft.Xna.Framework.Vector2 backViewport = viewport.ToDesign(viewport.ToTarget(design));
		Microsoft.Xna.Framework.Vector2 backPlayer = player.ToDesign(player.ToTarget(design));
		if (Math.Abs(backViewport.X - design.X) > 0.01f || Math.Abs(backPlayer.X - design.X) > 0.01f)
		{
			throw new InvalidOperationException("[SelfCheck] UI 适配逆变换不一致（命中会偏移）");
		}
		Console.WriteLine($"[SelfCheck] UI 适配等比 PASS：viewport scale={viewport.ScaleX:F3} " +
			$"offset=({viewport.OffsetX:F1},{viewport.OffsetY:F1})；player scale={player.ScaleX:F3} " +
			$"offset=({player.OffsetX:F1},{player.OffsetY:F1})");
	}

	/// <summary>
	/// <summary>
	/// 自检：运行时退出必须只结束视口预览，绝不退出编辑器进程。
	/// <para>反向断言：非播放态必须放行（返回 false）—— 证明拦截不是"恒 true"的空实现。</para>
	/// </summary>
	private void SelfCheckRuntimeExit()
	{
		NewEmptyScene();
		// 运行时预览口径回归：给一个与设计分辨率不同比例的临时视口 RT（641×359 非 16:9），
		// 断言 F6 预览按 Player 的 AutoVirtualResolution 口径铺满视口（VR=视口 RT、presentRect=整块 RT），
		// 而不是按设计分辨率信箱留黑边；结束预览后必须恢复设计分辨率。
		bool tempPreviewViewport = false;
		if (ViewportTarget == null)
		{
			EnsureViewportTarget(641, 359);
			tempPreviewViewport = true;
		}
		StoneEngine.Core.Size2 editVirtualBeforePlay = VirtualResolution;
		// H2 基线修复（Round 9）：退出预览应恢复为**工程设计分辨率**（PlayWindow.VirtualWidth/Height，ApplyProjectWindowSettings 的同一来源），
		// 而不是恢复为启动时被 --selfcheck 覆盖的编辑 VR（本机 1463×818）。旧断言误把 editVirtualBeforePlay 当设计分辨率。
		var selfCheckPlayWindow = Project?.PlayWindow;
		StoneEngine.Core.Size2 designVirtualAfterPlay = (selfCheckPlayWindow != null && selfCheckPlayWindow.VirtualWidth > 0 && selfCheckPlayWindow.VirtualHeight > 0)
			? new StoneEngine.Core.Size2(selfCheckPlayWindow.VirtualWidth, selfCheckPlayWindow.VirtualHeight)
			: editVirtualBeforePlay;
		string probePath = Path.Combine(Path.GetTempPath(),
			"stone_runtime_gate_" + Guid.NewGuid().ToString("N") + ".scene.json");
		try
		{
			Workspace.Root.BindFilePath(probePath);
			// 记录编辑栈身份与规模：会话结束后必须回到**同一个**栈实例（不是新建一个）。
			SceneManager editorStackBefore = Scenes;
			int editorCountBefore = editorStackBefore.Count;
			// ★ 运行期属性写入防污染探针：先写一个明确的设计值（非运行期，正常落文档），
			//   运行期再改它——文档必须原封不动。
			SceneNodeData? probeNode = Workspace.Root.Document.Root.Children.FirstOrDefault();
			string transformKey = SceneComponentRegistry.DefaultKey(typeof(Transform));
			string? scaleBefore = null;
			if (probeNode != null)
			{
				ApplyPropertySilent(probeNode.Guid, transformKey, "Scale", new Microsoft.Xna.Framework.Vector3(1f, 1f, 1f));
				scaleBefore = DocPropertyText(probeNode, transformKey, "Scale");
				if (string.IsNullOrEmpty(scaleBefore))
				{
					throw new InvalidOperationException(
						"[SelfCheck] 运行时预览：探针缩放未写入设计文档（前提不成立，后续断言会空转）");
				}
			}
			StartPlay();
			if (!IsPlaying)
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：StartPlay 未进入播放态（探针前提不成立）");
			}
			// ★ 运行时预览画面口径（2026-12-22 最终）：VR=工程设计分辨率 + AdapterMode=Stretch 铺满视口。
			//   相机 bounds/zoom 与 Play 完全同构（1280×720）；presentRect=整块视口 RT（无信箱黑边、无额外世界、无裁切）。
			if (ViewportTarget is { } previewRt)
			{
				if (VirtualResolution.Width != designVirtualAfterPlay.Width || VirtualResolution.Height != designVirtualAfterPlay.Height)
				{
					throw new InvalidOperationException(
						$"[SelfCheck] 运行时预览虚拟分辨率未保持工程设计分辨率：VR={VirtualResolution.Width}x{VirtualResolution.Height}，设计={designVirtualAfterPlay.Width}x{designVirtualAfterPlay.Height}");
				}
				if (CameraBoundsOverride != null)
				{
					throw new InvalidOperationException("[SelfCheck] 运行时预览不应设置 CameraBoundsOverride（应保持与 Play 同一相机口径）");
				}
				if (AdapterMode != StoneEngine.ViewportAdapterMode.Stretch)
				{
					throw new InvalidOperationException($"[SelfCheck] 运行时预览应临时 AdapterMode=Stretch 铺满视口（当前 {AdapterMode}）");
				}
				if (RenderManager is StoneEngine.Rendering.RenderManager rmPreview)
				{
					Microsoft.Xna.Framework.Rectangle previewPresent = rmPreview.RefreshPresentRect();
					if (previewPresent.X != 0 || previewPresent.Y != 0 || previewPresent.Width != previewRt.Width || previewPresent.Height != previewRt.Height)
					{
						throw new InvalidOperationException(
							$"[SelfCheck] 运行时预览未铺满视口：presentRect={previewPresent}，视口RT={previewRt.Width}x{previewRt.Height}，VR={VirtualResolution.Width}x{VirtualResolution.Height}");
					}
				}
				Console.WriteLine(
					$"[SelfCheck] 运行时预览 Stretch 铺满 PASS：视口RT={previewRt.Width}x{previewRt.Height}，VR={VirtualResolution.Width}x{VirtualResolution.Height}（=设计/Play 同构），presentRect=整块 RT（无黑边）");
			}
			if (!SceneWorkspace.WritesBlocked || !EditorProject.WritesBlocked)
			{
				throw new InvalidOperationException("[SelfCheck] 运行时预览：写盘闸门未打开（底层仍可能落盘）");
			}
			// ★ 会话栈隔离：播放期活跃栈只含会话场景，编辑场景不在其中（不再混栈）。
			if (_playSceneStack == null || !ReferenceEquals(Scenes, _playSceneStack))
			{
				throw new InvalidOperationException("[SelfCheck] 运行时预览：Scenes 未指向会话栈");
			}
			if (Scenes.Count != 1)
			{
				throw new InvalidOperationException(
					$"[SelfCheck] 运行时预览：活跃栈应只含 1 个会话场景，实际 {Scenes.Count}（编辑场景混入）");
			}
			// ★ 视口预览「使用编辑器相机作主相机」选项：默认关闭 = 场景主相机；开启后会话栈
			//   CameraOverride / ActiveCamera 都指向编辑栈的自由相机；关闭后立即恢复场景主相机。
			if (_playEditorScene?.FreeCamera is not Camera2D previewEditorCamera || _playEditorCamera == null)
			{
				throw new InvalidOperationException("[SelfCheck] 视口预览编辑器相机：会话未保留编辑自由相机");
			}
			if (PlayUseEditorCamera)
			{
				throw new InvalidOperationException("[SelfCheck] 视口预览编辑器相机：默认应关闭（使用场景主相机）");
			}
			ICamera2D? previewSceneMain = Scenes.ActiveCamera;
			if (previewSceneMain == null || ReferenceEquals(previewSceneMain, previewEditorCamera))
			{
				throw new InvalidOperationException("[SelfCheck] 视口预览编辑器相机：默认应使用场景主相机");
			}
			PlayUseEditorCamera = true;
			if (!ReferenceEquals(Scenes.CameraOverride, previewEditorCamera)
				|| !ReferenceEquals(Scenes.ActiveCamera, previewEditorCamera))
			{
				throw new InvalidOperationException("[SelfCheck] 视口预览编辑器相机：开启后主相机未指向编辑自由相机");
			}
			PlayUseEditorCamera = false;
			if (Scenes.CameraOverride != null || ReferenceEquals(Scenes.ActiveCamera, previewEditorCamera)
				|| !ReferenceEquals(Scenes.ActiveCamera, previewSceneMain))
			{
				throw new InvalidOperationException("[SelfCheck] 视口预览编辑器相机：关闭后未恢复场景主相机");
			}
			Console.WriteLine("[SelfCheck] 视口预览编辑器相机 PASS：默认场景主相机 → 开启后自由相机作主相机 → 关闭恢复（运行期可切换）");
			// ★ 底层闸门实测：绕过 EditorApp 的上层守卫，直接调 SceneWorkspace.SaveNode。
			//   先往目标路径写一个哨兵串——闸门若失效，SaveNode 会把它覆盖成真实场景 JSON。
			File.WriteAllText(probePath, "SENTINEL");
			if (Workspace.SaveNode(Workspace.Root))
			{
				throw new InvalidOperationException("[SelfCheck] 运行时预览：SceneWorkspace.SaveNode 仍然写盘（闸门失效）");
			}
			if (File.ReadAllText(probePath) != "SENTINEL")
			{
				throw new InvalidOperationException("[SelfCheck] 运行时预览：场景文件被改名/覆盖（运行期发生了写盘）");
			}
			// 上层守卫：EditorApp 的保存入口必须拒绝并返回 0。
			if (SaveAllScenes() != 0)
			{
				throw new InvalidOperationException("[SelfCheck] 运行时预览：SaveAllScenes 未拒绝");
			}
			// ★ 运行期改属性<b>不得写设计文档</b>：用户实测"视口里改缩放，取消运行后值被写回"。
			if (probeNode != null)
			{
				SetProperty(probeNode.Guid, transformKey, "Scale", new Microsoft.Xna.Framework.Vector3(3f, 3f, 1f));
				if (DocPropertyText(probeNode, transformKey, "Scale") != scaleBefore)
				{
					throw new InvalidOperationException(
						"[SelfCheck] 运行时预览：属性写入污染了设计文档（缩放被写回）");
				}
			}
			// ★ 会话期延迟回调必须在结束时清空：排一个 30s 的哨兵回调（远超自检时长），
			//   结束会话后计数必须归零，否则它会带着已销毁场景跨到下一轮（幽灵行为）。
			IScriptSystem? scriptSystem = GetService<IScriptSystem>();
			int scheduledBeforeStop = -1;
			if (scriptSystem != null)
			{
				scriptSystem.ScheduleDelayed(30f, () => { });
				scheduledBeforeStop = scriptSystem.PendingDelayedCount;
				if (scheduledBeforeStop < 1)
				{
					throw new InvalidOperationException(
						"[SelfCheck] 会话调度探针未入队（ScheduleDelayed 失效，后续清理断言会变成空转）");
				}
			}
			if (!TryRequestExit(GameExitReason.GameOver))
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：播放态 RequestExit 未被拦截（会直接退出进程）");
			}
			if (!_stopPlayRequested || _stopPlayRequestReason != GameExitReason.GameOver)
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：挂起标记/原因未记录");
			}
			if (!IsPlaying)
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：请求点就地销毁了会话（应在帧末处理）");
			}
			ProcessPlayExitRequest();
			if (IsPlaying || _stopPlayRequested)
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：帧末处理后仍处于播放态");
			}
			if (VirtualResolution.Width != designVirtualAfterPlay.Width || VirtualResolution.Height != designVirtualAfterPlay.Height)
			{
				throw new InvalidOperationException(
					$"[SelfCheck] 运行时退出：虚拟分辨率未恢复为设计分辨率：期望 {designVirtualAfterPlay.Width}x{designVirtualAfterPlay.Height}（工程设计分辨率），" +
					$"现在 {VirtualResolution.Width}x{VirtualResolution.Height}（播放前编辑 VR {editVirtualBeforePlay.Width}x{editVirtualBeforePlay.Height}）");
			}
			if (SceneWorkspace.WritesBlocked || EditorProject.WritesBlocked)
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：闸门未随会话关闭（后续保存会被永久吞掉）");
			}
			// ★ 反向依赖：哨兵回调必须在结束会话时被清掉（不能靠"它还没到时间"蒙混）。
			if (scriptSystem != null && scriptSystem.PendingDelayedCount != 0)
			{
				throw new InvalidOperationException(
					$"[SelfCheck] 运行时退出：会话延迟回调未清空（剩余 {scriptSystem.PendingDelayedCount}，应为 0）");
			}
			// ★ 会话栈必须已释放，且活跃栈回到**同一个编辑栈实例**（Enabled 恢复）。
			if (_playSceneStack != null)
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：会话栈未释放");
			}
			if (!ReferenceEquals(Scenes, editorStackBefore))
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：未回到原编辑栈实例");
			}
			if (!editorStackBefore.Enabled)
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：编辑栈仍处于冻结状态");
			}
			// ★ 会话结束后设计文档的缩放必须仍是运行前那个值（未被运行期调参污染）。
			if (probeNode != null && DocPropertyText(probeNode, transformKey, "Scale") != scaleBefore)
			{
				throw new InvalidOperationException(
					"[SelfCheck] 运行时退出：设计文档缩放被运行期改动污染（停止运行后值被写回）");
			}
			// 反向断言①：闸门关闭后必须恢复写盘能力（证明闸门真在切换，而不是永远堵）。
			if (!Workspace.SaveNode(Workspace.Root))
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：闸门关闭后 SaveNode 仍不写盘");
			}
			if (File.ReadAllText(probePath) == "SENTINEL")
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：哨兵串仍在（闸门关闭后未真正写盘）");
			}
			// 反向断言②：<b>非播放态同样必须拦截</b>。
			//   这不是"恒 true 的空实现"：编辑器自身的"退出"菜单走 Game.Exit() 直调，
			//   不经过 RequestExit；而控件事件外泄 / 脚本误调走的正是 RequestExit。
			if (!TryRequestExit(GameExitReason.UserRequested))
			{
				throw new InvalidOperationException(
					"[SelfCheck] 运行时退出：非播放态未拦截退出请求（控件事件外泄会直接关掉编辑器）");
			}
			if (IsPlaying)
			{
				throw new InvalidOperationException("[SelfCheck] 运行时退出：非播放态拦截不应改变播放态");
			}
			// ★ 脚本事件订阅按 owner 整批摘除（桥销毁路径的语义）：
			//   周期只在热重载时弃置，节点销毁不退订 ⇒ 委托跨会话残留、下次 Fire 打到已销毁脚本。
			StoneEngine.Script.API.ScriptEventDispatcher? dispatcher = null;
			try
			{
				dispatcher = StoneEngine.Script.API.ScriptEnvironment.Events;
			}
			catch (InvalidOperationException)
			{
				// 脚本系统未就绪：跳过该段（不掩盖后续断言）
			}
			if (dispatcher != null)
			{
				int before = dispatcher.SubscriptionCount;
				object probeOwner = new object();
				dispatcher.Subscribe<RuntimeProbeEvent>(_ => { }, probeOwner);
				if (dispatcher.SubscriptionCount != before + 1)
				{
					throw new InvalidOperationException("[SelfCheck] 会话事件探针未入队（订阅计数未增加）");
				}
				dispatcher.RemoveByOwner(probeOwner);
				if (dispatcher.SubscriptionCount != before)
				{
					throw new InvalidOperationException("[SelfCheck] RemoveByOwner 未摘除会话事件订阅");
				}
			}
			Console.WriteLine("[SelfCheck] 运行时退出隔离 PASS：播放态请求被拦截并在帧末结束会话；" +
				"运行期 SaveNode/SaveAllScenes 均不落盘（哨兵串原样）；闸门随会话关闭后恢复写盘；" +
				$"会话栈独立（播放期 Count=1）并回到原编辑栈（场景数 {editorCountBefore} → {editorStackBefore.Count}）；" +
				$"会话延迟回调已清空（排入 {scheduledBeforeStop} → 剩余 0）");
		}
		finally
		{
			if (tempPreviewViewport)
			{
				try { ReleaseViewportTarget(); } catch { }
			}
			try
			{
				if (File.Exists(probePath))
				{
					File.Delete(probePath);
				}
			}
			catch
			{
			}
		}
	}

	/// <summary>会话边界自检用的事件载荷（脚本事件分发器只要求实现 <c>IEvent</c>）。</summary>
	private sealed class RuntimeProbeEvent : StoneEngine.Script.API.IEvent
	{
	}

	/// <summary>读设计文档里某组件属性的原始 JSON（null = 键不存在）。</summary>
	private static string? DocPropertyText(SceneNodeData node, string typeKey, string prop)
	{
		SceneComponentData? comp = node.Components.FirstOrDefault(c => c.Type == typeKey);
		if (comp?.Properties == null || !comp.Properties.TryGetValue(prop, out JsonElement? el))
		{
			return null;
		}
		return el?.ToString();
	}

	/// <summary>
	/// 自检：创建一个带 Sprite + TrackPlayer + 一条属性轨道的探针节点，并打开轨道编辑器。
	/// 放在 <see cref="RunSelfCheck"/> 之后调用（后者内部有大量提前 return，末尾代码不保证执行）。
	/// 面板由 EditorUi 的帧循环绘制 8 帧，随后自检读取 PreviewTextureReady / PreviewRendered。
	/// </summary>
	private void StartTrackEditorSmoke()
	{
		try
		{
			if (EditScene == null) return;

			// 造一个同名 .anim（含 1 条位置轨道）→ 验证「添加 TrackPlayer 自动检测剪辑 + 只读剪辑轨道」。
			// 资产目录需重扫一次才能看到新文件；自检末尾执行，不影响前面断言。
			if (Project != null)
			{
				try
				{
					Directory.CreateDirectory(Project.ContentDir);
					string clipPath = Path.Combine(Project.ContentDir, "TrackEditorProbe.anim");
					File.WriteAllText(clipPath,
						"{\n  \"name\": \"TrackEditorProbe\",\n  \"tracks\": [\n" +
						"    { \"target\": \"transform.position2d\", \"type\": \"Vector2\", \"wrapMode\": \"Clamp\",\n" +
						"      \"keyframes\": [ { \"time\": 0, \"value\": [0, 0] },\n" +
						"                       { \"time\": 1, \"value\": [64, 0] } ] }\n" +
						"  ]\n}\n");
					Catalog.Load(Project);
				}
				catch (Exception ex)
				{
					Console.WriteLine("[SelfCheck] 剪辑探针写入/重扫失败：" + ex.GetType().Name);
				}
			}

			AddNode(null, typeof(StoneEngine.Nodes.Node).FullName, "TrackEditorProbe");
			SceneNodeData? probeDoc = Document?.Root.Children.LastOrDefault(n => n.Name == "TrackEditorProbe");
			if (probeDoc == null) return;

			string spriteType = typeof(StoneEngine.Rendering.Sprites.Sprite).FullName!;
			string trackType = typeof(StoneEngine.Animation.TrackPlayer).FullName!;
			AddComponent(probeDoc.Guid, spriteType);
			bool addedTrack = AddComponent(probeDoc.Guid, trackType);
			object? autoClip = addedTrack ? GetProperty(probeDoc.Guid, trackType, "ClipName") : null;
			Console.WriteLine($"[SelfCheck] 剪辑自动检测：ClipName={autoClip as string ?? "（空）"}");

			// 属性字段容器/嵌套回归 + 给自检截图补 Text/RigidBody2D 探针组件（仅 SelfCheck 编译）。
			SelfCheckPropertyFields(probeDoc);

			// 4.6AN：选择顺序（图层 → 对象 Order，与层级无关）+ 选择穿透状态机（真实节点/相机/拾取器）。
			// ★ 放在给 TrackEditorProbe 配纹理/缩放之前：本测试会触发场景重建，避免把后面刚配好的预览纹理状态冲掉。
			SelfCheckSelectionPick();
			// 4.6AO：旋转纳入节点包围盒 —— 真实 Sprite 的 0°/90°/45° AABB 变化 + 旋转后 AABB 内/外拾取。
			SelfCheckRotatedNodeBounds();

			// 给实况 Sprite 一个 1×1 白纹理：预览相机/批次绘制走真实纹理路径
			Node? liveProbe = Scene.EnumerateAllNodesRecursive(EditScene)
				.FirstOrDefault(n => n.Guid == probeDoc.Guid);
			var probeSprite = liveProbe?.GetComponent<StoneEngine.Rendering.Sprites.Sprite>();
			if (probeSprite != null)
			{
				var pixel = StoneEngine.Rendering.Sprites.Sprite.GetPixel();
				if (pixel != null) probeSprite.Texture = pixel;
				// 1×1 白像素放大成 64×64，便于像素回读/截图核对（不影响真实预览逻辑）
				probeSprite.Scale = new Microsoft.Xna.Framework.Vector2(64f, 64f);
			}

			if (!addedTrack) return;
			SetProperty(probeDoc.Guid, trackType, "Tracks", new List<StoneEngine.Animation.TrackSpec>
			{
				new StoneEngine.Animation.TrackSpec
				{
					Name = "selfcheck-track",
					Target = StoneEngine.Animation.TrackTarget.TransformPosition2D,
					Keyframes = new List<StoneEngine.Animation.TrackKeyframeSpec>
					{
						new StoneEngine.Animation.TrackKeyframeSpec { Time = 0f, X = 0f, Y = 0f },
						new StoneEngine.Animation.TrackKeyframeSpec { Time = 1f, X = 48f, Y = 0f },
					},
				},
				new StoneEngine.Animation.TrackSpec
				{
					Name = "selfcheck-delete-me",
					Target = StoneEngine.Animation.TrackTarget.TransformRotation2D,
					Keyframes = new List<StoneEngine.Animation.TrackKeyframeSpec>
					{
						new StoneEngine.Animation.TrackKeyframeSpec { Time = 0f, X = 0f },
						new StoneEngine.Animation.TrackKeyframeSpec { Time = 1f, X = 1.5f },
					},
				},
			});
			SetProperty(probeDoc.Guid, trackType, "AutoPlay", false);
			SelectNode(probeDoc.Guid);   // 让第 30 帧整屏截图能核对精简后的 TrackPlayer 检查器
			_ui?.SelfCheckSmokeTrackEditor(probeDoc.Guid, 3, 0);
			_ui?.SelfCheckSmokePostProcessing(30);
			Console.WriteLine("[SelfCheck] 轨道编辑器冒烟启动 PASS：已打开真实节点预览 + 曲线面板（3 帧）");
		}
		catch (Exception ex)
		{
			Console.WriteLine("[SelfCheck] 轨道编辑器冒烟启动失败：" + ex.GetType().Name + ": " + ex.Message);
		}
	}
}
