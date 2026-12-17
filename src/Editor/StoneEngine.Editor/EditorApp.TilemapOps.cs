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

	public string? SaveTileMapAsset(TileMap map) => SaveTileMapAsset(map, notifyAssetChanged: true);

	/// <summary>保存瓦片地图资产；<paramref name="notifyAssetChanged"/>=false 时只落盘+清日志，
	/// 由调用方在批量保存结束后统一失效资源缓存并刷新目录（F5/F6 批量落盘避免每张图全量刷新目录）。</summary>
	private string? SaveTileMapAsset(TileMap map, bool notifyAssetChanged)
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
		if (notifyAssetChanged)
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

}
