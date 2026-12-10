# 交接：图层 ↔ 瓦片集 显式绑定（方案 A）

> **给下一轮接手的 agent/我自己的任务说明书。**
> 上一轮我已把问题定位到根因并定稿实现规格，但因上下文预算耗尽**没有动任何代码**。
> 本文件是唯一权威入口：先读完它，再读 `.workbuddy/memory/MEMORY.md`、`.workbuddy/memory/PITFALLS.md`、
> `.workbuddy/memory/2026-10-11.md`（含本轮之前 19 轮的完整流水）。

---

## 0. 一句话目标

让 `.setmx` / 引擎运行时**显式记录"每个图层用哪个瓦片集"**，取代当前的"全局 GID 查找"，
使多层各自拥有局部 GID 相同（1,2,4 / 1,2）的瓦片集时不再互相污染。**一步到位，编辑器与引擎统一标准。**

---

## 1. 现象与根因（已定位，勿重复排查）

**用户实测**：`D:\STEG_PROJ\Content\tilemaps\xmlSources\new_map.xml`（WinForms 编辑器产出）分两层：

| 图层 | 局部 GID | 内容 | 瓦片集 |
|---|---|---|---|
| Ground | 1, 2, 4 | 泥土 / 草块 / 石头 | `Ground_Tileset` |
| Surface | 1, 2 | 树木 / 树叶 | `Surface_Tileset` |

WinForms 导出的 `.setmx` 正常；引擎编辑器打开后 **Ground 的 1、2 被画成 Surface 的树/叶**，调色板把两层的瓦片集全摊出来（"污染"）。

**根因：图层与瓦片集之间根本没有关联字段。**

| 证据 | 位置 |
|---|---|
| GID → 瓦片集是**全局**查找：`public Tileset? FindTilesetForGid(int gid) => _tilesets.FindByGid(gid);` | `src/StoneEngine.Tilemap/TileMap.cs:479` |
| `.setmx` 图层记录**无瓦片集引用**：`Opacity / Visible / OffsetX / OffsetY / FirstGid / Mask / UserTag / OffsetUnit` | `src/StoneEngine.Tilemap/Setmx/SetmxChunkWriter.cs:159-168` |
| 读取端字段完全一致 | `src/StoneEngine.Tilemap/Setmx/SetmxMapLoader.cs:332-343`（`ReadLayerProperties`） |
| XML 加载器"每层独立 Tileset"的注释是**错的**（只保证非负，不保证不冲突） | `src/StoneEngine.Tilemap/XmlParsing/XmlMapLoader.cs:19-20, 72-76, 110, 162, 173` |

两层瓦片集的 `FirstGid` 都是 1 ⇒ `FindByGid` 返回先排序到的那个 ⇒ 必然错配。

---

## 2. 已定稿的实现规格（按顺序做）

### ① 数据模型：图层持有"瓦片集名"
`TileLayerData`（定义在 `src/StoneEngine.Tilemap/TileMapData.cs`，**没有单独的 TilesetData.cs/TileLayerData.cs**）新增：
```csharp
/// <summary>本图层使用的瓦片集名（空 = 老数据/未绑定 ⇒ 走全局查找回退）。</summary>
public string TilesetName { get; set; } = string.Empty;
```
选**名字**而不是索引：`TilesetData.Name` 已存在且已持久化；索引在瓦片集重排/增删后会静默错配，名字稳定可读、用户可见可改。
（规格里唯一的开放点：见 §4 问题 2。）

### ② 解析：按图层优先 + 老数据回退（**唯一入口**）
```csharp
// TileMap.cs —— 新增
public Tileset? FindTilesetForGid(int layerIndex, int gid)
{
    var layer = GetLayer(layerIndex);
    var named = string.IsNullOrEmpty(layer?.Data?.TilesetName) ? null : FindTileset(layer!.Data!.TilesetName);
    if (named != null && GidInRange(named, gid)) return named;   // 区间判定用现有 FirstGid/LastGid/TileCount
    return FindTilesetForGid(gid);                               // 回退：现状全局查找（老资产 / 未绑定）
}
```
**所有调用方必须改用带 layerIndex 的重载**（逐个查，别漏）：
- `src/StoneEngine.Tilemap/TileMapRenderer.cs`：`LoadContent`(≈L486+) 之后的**逐层渲染分支**（图集/Per-Tile 两条路径，逐格 `DrawTile` 前解析瓦片集，≈L700-770）；
- `src/StoneEngine.Tilemap/TileMap.cs:649` 附近的 `TryGetProfileForGid`（**碰撞剖面也必须按层解析**，否则两层同 GID 的剖面互串）；
- 编辑器调色板 / `TilemapPaintMath` / `TilemapEditSession` 里任何"由 GID 找瓦片集"的地方；
- 保留旧的无参重载（老调用方 + 回退路径使用），并在 XML 注释里写清差异。

### ③ 格式：`.setmx` 版本 +1，图层记录追加字段（向后兼容）
- 写：`SetmxChunkWriter.cs:159-168` 在 `OffsetUnit` 之后追加 `bw.Write(ld.TilesetName ?? "");`
- 读：`SetmxMapLoader.cs:332-343` 按**文件头里的版本**决定是否读该字段；旧版本 ⇒ 留空 ⇒ 自动走 ② 的回退。
- 版本常量/头解析在 `src/StoneEngine.Tilemap/Setmx/`（`SetmxFormat`；**本轮未读**，实现前先读一遍确认版本位与 flags 约定，别拍脑袋）。
- `SetmxWriter.cs`（v5 老路径，L61/L146）：**本方案只支持 chunked 新版本**。写 v5 时：
  - 若存在非空 `TilesetName` ⇒ 输出告警（说明该格式无法承载图层绑定），保持老行为；
  - v5 读取路径不变（天然兼容）。
  - （若用户后来要求 v5 也支持，再单独升级，动更大。）

### ④ 统一标准：所有产出方都要写这个字段
- **`XmlMapLoader`**（WinForms `.xml` 入口）：它逐层建 `TilesetData`，**天然知道**该层用哪个 ⇒ 建层时 `layer.TilesetName = ts.Name`。这是"老工作流继续可用"的关键：WinForms 不必改。
- **`StoneEngine.Editor/Tilemap/TilemapAssetWriter.cs`**：保存 `.setmx` 时把当前绑定写下去（已有 `SaveToAsset`/`CanSaveToAsset`/`MakeRelativeImageUri`/`AddTileset`/`NextFirstGid`/`ResizeMap`/`NewMapData` 等）。
- 编辑器"新建图层 / 添加瓦片集"流程：新层默认绑定到刚创建的那个瓦片集。

### ⑤ 编辑器 UI（检查器 + 调色板）
- **检查器**（`StoneEngine.Editor/Tilemap/TileMapInspectorSection.cs`）：图层行内新增**「瓦片集」下拉**，选项 = 地图内全部瓦片集 + `（未绑定）`；改动即落盘。
- **调色板**（`StoneEngine.Editor/Tilemap/TilemapPalette.cs`）：**只列当前图层绑定瓦片集的瓦片**（"污染"的直接来源）。未绑定时保留现状（列全部）并给一行提示。
- **落盘走已有通路**：`EditorApp.SaveTileMapAsset(TileMap)`（在 `EditorApp.cs` 的 `SaveTileEditsToAsset` 之后，≈L5159-5178）+
  `TileMapInspectorSection.PersistLayerData(app, map)`（带**内容签名 + 300ms** 双防抖；新增字段**必须计入签名**
  `LayerDataSignature`，否则改了绑定不会写盘）。

### ⑥ 兼容策略（已与用户确认选 A，未确认 v5 细节）
- 引擎**保证**读得懂无绑定的老文件（②回退）；
- WinForms **不强制**改：它导出的 `.xml` 经 `XmlMapLoader` 自动补绑定（④）；
- 若用户后续希望 WinForms 直接产出带绑定的 `.setmx`，给该程序字段规格即可（不在本仓库）。

### ⑦ 回归（必须用"两层局部 GID 相同"这个真实场景钉死）
`tools/StoneEngine.ConsoleVerify/Program.cs` 追加：
1. 两层、局部 GID 相同（Ground 1,2,4 / Surface 1,2）⇒ 断言 `FindTilesetForGid(ground, 1) == Ground_Tileset`、`FindTilesetForGid(surface, 1) == Surface_Tileset`；
2. `.setmx` 写→读往返：绑定保留；
3. **旧版本字节**（无绑定字段）读入 ⇒ 不崩、绑定为空、走回退；
4. 碰撞剖面按层解析（两层同 GID、不同剖面时各取各的）；
5. 调色板过滤（可以做成对"该层可见瓦片集列表"的纯函数断言）。

---

## 3. 上一轮已交付、**不要回退**的相关能力（同一片代码，改动时别碰坏）

- **瓦片集只认 `.sepa`**：`Catalog.Sepas` 建档；`Tileset.AtlasRegions` / `UsesAtlasRegions`，`GetSourceRect` **按区域原始矩形**切片（不读网格/间隔）；`TileMapRenderer.ResolveAtlasImage` 读 `.sepa` 的 `texture` + `regions[{x,y,w,h}]`（**只用 JsonDocument，不引用 `SepaAtlas` 模型** —— 瓦片模块不得反向依赖动画模块）。
- **图集合并面板**：`StoneEngine.Editor/UI/AtlasMergePanel.cs`（多图 → 图集 / 整图 → `.sepa`，默认导出 `.sepa`）；引擎侧 `Texture2DAtlas.FromExistingAtlas/ClampRegion/GetRegion`。
- **节点缩放一致性**：`TileMapRenderer.DrawTile` + `ScaleShadowRect`（阴影遮挡）按 `nodePos + (p − nodePos) × scale` 变换；缩放节点的**可见剔除退化为整图**（≤512×512，更大用补边）。
- **编辑器叠加层/画笔**：统一走 `TilemapPaintMath`（`NodeScale/NodeOrigin/ScaledLayerOrigin/ScaledTileSize/ScaleWorld/UnscaleWorld`）。
- **拾取与选中框**：`IWorldBoundsProvider.ContainsLocalPoint`（TileMap 按"该格非空"判定）、`GetLocalContentOutline()`（**阶梯轮廓**折线，含空洞边界）、`GetLocalContentBounds()`。
- **掩码必须落盘**：`SaveTileMapAsset` + `PersistLayerData`（否则"勾了碰撞，进 Play 又变回渲染"）。
- **TileMapCollision2D**：`EffectiveMask` + `FallbackToRenderLayers`（无碰撞层时退化为用渲染层）；`TileMapComponent` 订阅 `DataChanged` 做数据到齐后重建；稠密层 `OnTileChanged` 即时整层重建；产物节点是**运行期节点**（层级面板看不到）⇒ 用 `TileMapComponent.Artifacts` + `EditorOverlay` **橙色碰撞体轮廓** + 检查器"碰撞体：N 个"来调试。

---

## 4. 动手前需要用户拍板的两点

1. **v5 支持范围**：按"只有 chunked 新版本支持绑定，写 v5 时告警"实现（推荐，动静最小）；还是把 v5 也升级？
2. **字段名**：`TilesetName`（推荐：稳定、可读、用户可见可改）还是 `TilesetIndex`（紧凑但怕重排）？

（用户已明确选**方案 A**，这两点是实现细节，问一句即可，不要自行扩大范围。）

---

## 5. 硬规则与验证门（务必遵守）

**硬规则**
- 改瓦片/保存只在 `Chunking.Mode == Resident` 下进行；写文件必须 `SetmxChunkWriter.Write(...)` 到 tmp + `File.Replace`；
  **绝不用 `SetmxWriter.Write`**（源数据释放时会抛，会静默丢数据）。
- 仓库**没有 git**：任何破坏性改动前先备份。
- 只做本任务范围内的改动，不做无关重构；UI 文案**见名知意、不加防御性说明**（属性名白、只读值灰）。

**构建/验证**
```powershell
$env:MSBUILDDISABLENODEREUSE=1; $env:DOTNET_CLI_USE_MSBUILD_SERVER=0; $env:STONE_ENGINE_ROOT='D:\StoneEngine'
dotnet build src\StoneEngine.sln -c Debug -m:1 -nodeReuse:false -v:q
dotnet build StoneEngine.Editor\StoneEngine.Editor.slnx -c Debug -m:1 -nodeReuse:false -v:q
dotnet build tools\StoneEngine.Scaffold\StoneEngine.Scaffold.slnx -c Debug -m:1 -nodeReuse:false -v:q
# 用户正在运行编辑器/VS 时 bin 会被锁（MSB3021/MSB3027）：
#   不要杀他们的进程；用 -p:OutDir=D:\StoneEngine\StoneEngine.Editor\verify-out\ 复核，完事删除该目录。
```
- **ConsoleVerify**：`dotnet tools\StoneEngine.ConsoleVerify\bin\Debug\net8.0-windows\StoneEngine.ConsoleVerify.dll`
  → 期望 **24 段全 `*_ALL_PASS`、FAIL=0**（含本任务新增段）。
- **Scaffold**：`verify-save / verify-scene / verify-sceneassets / verify-scene-graph / verify-scene-workspace /
  verify-scene-property-flags / verify-scene-frozen / verify-node-types / verify-sprite-pivot / verify-component-timing /
  verify-shaders / smoke`（`verify-scene-property-kinds` 是**既有失败**，与本任务无关）。
- **编辑器自检**：`StoneEngine.Editor.exe --selfcheck --smoke=90`（可加 `--tile-shot`）；需要用户先关闭运行中的编辑器/VS。

---

## 6. 收尾动作

- 更新 `.workbuddy/memory/2026-10-11.md`（追加本轮）+ `MEMORY.md`（长期事实）+ `PITFALLS.md`（若踩新坑）。
- 给用户一份**实机验证清单**：打开 `new_map.setmx` ⇒ Ground 的 1/2/4 = 泥土/草块/石头、Surface 的 1/2 = 树/叶；
  调色板只显示当前层瓦片；保存后重开绑定仍在；进 Play 后掩码/绑定不丢。
