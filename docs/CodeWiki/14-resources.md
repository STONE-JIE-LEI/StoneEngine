# 14. 资源加载与管理（StoneEngine.Resources）

> 本文档描述引擎统一的**资源加载与管理**框架：类型化缓存、引用计数释放、
> 异步预载批次与可选清单。模块定位：`StoneEngine.Resources` 提供不依赖任何
> 具体业务模块的资产加载基础设施；任何类型（纹理/Effect/文本/JSON/图集/
> 自定义模型）实现 `IAssetLoader<T>` 即接入。
>
> - 实现：`src/Engine/StoneEngine.Resources/`
> - 契约：`src/Engine/StoneEngine.Core/`（`IResourceManager/IAssetLoader/ResourceContext/ResourceHandle/IResourceManagerInitializer`）
> - 底层 IO：`src/Engine/StoneEngine/ResourceHelper.cs`（全局命名空间的静态工具）
> - 启动接线：`EngineGame.InitializeComponents()` 固定顺序中的 **Resources** 位
>   （Rendering → Audio → InputPipeline → **Resources** → Script → Physics → Triggers → AI → Save）

---

## 1. 顶层设计

**主线**：`Register`（具名资产注册）→ `Load`（带缓存加载）。缓存命中共用同一实例，
引用计数归零才真正释放；IO（`LoadBytes`）与构造（`Construct`）**两阶段分离**，
保证 GPU 对象只在主线程创建。

**四条铁律**：

1. **IO 与构造分离**：`IAssetLoader<T>.LoadBytes` 只做文件/嵌入资源读取，可在后台线程跑；
   `Construct` 构造 GPU/托管对象，**只能在主线程调用**（MonoGame 的 `Texture2D/Effect`
   必须由拥有 GraphicsDevice 的线程创建）。
2. **引用计数释放**：`Load` 引用 +1，`Release` 引用 -1；归零才标记释放并回收底层资源。
   未达 0 的资产即使跨场景也**不会**被卸载。
3. **缓存的条目延迟移除**：释放后条目仍驻留缓存，直到 `UnloadUnreferenced()`
   （场景切换后调用）才真正移出；被释放但未移除的条目会在下次 `Load` 时自动重建。
4. **模块解耦**：Resources 不依赖 Rendering/Audio 等上层模块；仅通过 `ResourceHelper`
   的统一 URI 协议读取字节，各模块（含 Tilemap/TextRenderer）的底层 IO 也复用它。

---

## 2. 工程结构

```
src/Engine/StoneEngine.Core/                    # L0 契约（无引擎依赖）
├── IResourceManager.cs                  # 统一资源管理器契约（IGameService）
├── IAssetLoader.cs                      # 两阶段加载器契约 LoadBytes / Construct / Release
├── IResourceManagerInitializer.cs       # 接线契约（参数 object game）
├── ResourceContext.cs                   # 加载上下文：Uri / BaseDirectory / ResAssembly / GraphicsDevice
└── ResourceHandle.cs                    # 资源句柄：Dispose 时自动 Release（using var 推荐）

src/Engine/StoneEngine/ResourceHelper.cs        # 全局静态工具：按 URI 读字节（文件/嵌入资源）
src/Engine/StoneEngine.Resources/               # 实现
├── ResourceManager.cs                   # 核心：缓存 + 注册表 + 引用计数 + 预载队列
├── ResourceManagerInitializer.cs        # 接线器：注入 game、注册 IResourceManager 服务、挂预载泵
├── ResourceCache.cs                     # ConcurrentDictionary 名称 → ResourceEntry
├── ResourceEntry.cs                     # 单资产记录：Asset / RefCount / IsDisposed / 预载字节
├── ResourcePreloadPump.cs               # GameComponent：每帧主线程冲刷预载构造队列
├── PreloadBatch.cs                      # 预载批次进度/完成信号（PreloadItem + PreloadBatch）
├── AssetLoaderAdapter.cs                # 泛型加载器 → 非泛型 IAssetLoaderBox 适配
├── AssetManifest.cs                     # JSON 清单模型 + ManifestParser（别名解析与注册）
├── Atlas.cs                             # 图集：大纹理 + 帧区域索引（AtlasRegion）
├── AtlasLoader.cs                       # 解析 atlas.json + 同目录 atlas.png
├── Texture2DLoader.cs                   # 文件/嵌入资源 → Texture2D
├── EffectLoader.cs                      # → MonoGame Effect（.mgfxo 字节）
├── ByteArrayLoader.cs                   # → 原样 byte[]
├── StringLoader.cs                      # → UTF-8 文本
└── JsonLoader.cs                        # → 泛型 JSON 反序列化（JsonLoader<T>）
```

依赖：Core（契约）← StoneEngine（ResourceHelper）← StoneEngine.Resources。
上层模块（Rendering/Audio/Tilemap/Save）通过 `IResourceManager` 或 `ResourceHelper` 取资源，
不反向依赖 Resources 实现细节。

---

## 3. 快速开始（游戏侧接线）

### 3.1 注册初始化器

```csharp
public class MyGame : EngineGame
{
    public MyGame()
    {
        // 启用资源管理器（不注册则 IResourceManager 服务不存在，相关功能静默退化）
        Services.AddService(typeof(IResourceManagerInitializer), new ResourceManagerInitializer());
    }
}
```

`EngineGame.InitializeComponents()` 消费该 Initializer：构造 `ResourceManager` →
注入运行期 game（此时 `EngineGame.Instance` 尚未赋值，必须显式传入）→
用原生 `Services.AddService` 注册 `IResourceManager`（⚠️ 勿走 GameServiceLocator，
见 [01-architecture.md](01-architecture.md)）→ 注册内置加载器 + 加载可选清单 → 挂载主线程预载泵。

> ⚠️ 若不注册该 Initializer，`EngineGame.GetService<IResourceManager>()` 返回 null。
> 引用方需自行判空兜底（如 [PooledNode2D.cs](../../src/Engine/StoneEngine.Rendering/Nodes/PooledNode2D.cs)
> 的 `LoadSharedTexture` 会回退到 `Texture2D.FromStream` 与单像素白纹理）。

### 3.2 注册 + 加载

```csharp
using StoneEngine.Core;
using Microsoft.Xna.Framework.Graphics;

IResourceManager? rm = Game.GetService<IResourceManager>();
if (rm == null) return;

// 1) 注册具名资产（未提供 loader 时复用该类型的默认加载器）
rm.Register<Texture2D>("player", "Sprites/player.png");
rm.Register<Effect>("lightFx", "Shaders/light.mgfxo");
rm.Register<MyConfig>("config", "Data/config.json", new JsonLoader<MyConfig>());

// 2) 同步加载（带缓存；此后反复 Load 同 key 返回同一实例）
Texture2D tex = rm.Load<Texture2D>("player");
```

编辑器宿主、Player 宿主与示例工程（`templates/EmptyProject/GameEntry.cs`、`templates/EngineFunctionTestProject/2d-windows-dx11/Demo.cs`）
均已注册 `ResourceManagerInitializer`，可直接照上例使用（示例工程仅供演示/回归，不是项目创建入口）。

### 3.3 注册 / 加载 / 卸载完整流程

以一个战场场景为例，演示"注册 → 加载（引用）→ 使用 → 释放 → 卸载"全链路：

```csharp
IResourceManager? rm = Game.GetService<IResourceManager>();
if (rm == null) return;                       // 未启用资源管理器则静默降级

// ===== 1. 注册（启动期/场景构建期做一次，同一 key 后续 Load 复用）=====
rm.Register<Texture2D>("player", "Sprites/player.png");          // 复用默认 Texture2DLoader
rm.Register<Atlas>("ui", "UI/uiAtlas.json");                    // 图集：json + 同目录 png
rm.Register<MyConfig>("config", "Data/config.json", new JsonLoader<MyConfig>());

// ===== 2. 加载（进入场景时，各使用方各持一份引用）=====
// LoadHandle：using 作用域退出自动 Release，精确配对，推荐
using var playerTex = rm.LoadHandle<Texture2D>("player");  // RefCount: 0 → 1
Atlas ui = rm.Load<Atlas>("ui");                            // RefCount: 0 → 1
// 使用：sprite.Texture = playerTex.Asset; ...

// ===== 3. 释放（场景退出 / 组件 Dispose 时配平）=====
// 手动 Load 的必须手动 Release，与 Load 次数对齐（句柄则交给 using）
rm.Release("ui");                                           // RefCount: 1 → 0 → 标记 IsDisposed

// ===== 4. 卸载（场景切换后统一回收）=====
// 只移出“引用归零且已标记释放”的条目；仍被引用（RefCount > 0）的资产原样保留
rm.UnloadUnreferenced();
```

> 配平铁律：**Load 几次就 Release 几次**。`LoadHandle` + `using` 让配平自动化；
> 手动 `Load` 的引用要靠同一处作用域退出时 `Release` 成对，漏配平 = 资产永不卸载。

---

## 4. URI 协议（ResourceHelper）

所有 uri 支持三种形式（[ResourceHelper.cs](../../src/Engine/StoneEngine/ResourceHelper.cs)）：

| 形式 | 示例 | 说明 |
|---|---|---|
| 文件绝对路径 | `C:\data\tex.png` / `/tmp/tex.png` | 直接读取 |
| 文件相对路径 | `Sprites/player.png` | 相对于 `BaseDirectory`（默认 `RunningDirectory\Content`）|
| 嵌入资源 | `res://MyAssembly/MyNs.Shaders.light.mgfxo` | 按**程序集名/资源名**从指定程序集读 |
| 嵌入资源简写 | `res:MyNs.Shaders.light.mgfxo` | 从 `ctx.ResAssembly`（默认调用方程序集）读 |

`ResourceManager` 构造上下文时 `BaseDirectory` 固定为 `<RunningDirectory>/Content`
（运行时无法取 RunningDirectory 时退化为 `AppContext.BaseDirectory`）；该目录即资产搜索根，
引擎要求所有内容目录约定为 `Content/`。

各模块（Tilemap 的 `XmlMapLoader/TiledMapLoader/SetmxMapLoader`、Rendering 的
`FontLoader/TextRenderer`、TilemapRenderer 的贴图集）底层统一走 `ResourceHelper.LoadBytes`，
因此同样遵守上述协议。

---

## 5. 加载器契约：`IAssetLoader<T>`

```csharp
public interface IAssetLoader<T>
{
    byte[] LoadBytes(ResourceContext ctx);          // ① 后台线程：IO 读取
    T Construct(byte[] raw, ResourceContext ctx);   // ② 主线程：构造 GPU/托管对象
    void Release(T asset);                          // ③ 引用归零：释放资源
}
```

设计要点：

- `LoadBytes` 不做任何资源创建，保证后台线程安全（异步预载的 IO 阶段）。
- `Construct` 用 `ctx.GraphicsDevice` 创建 GPU 对象，因此**只会在主线程被调用**：
  同步 `Load` 在主线程执行；异步 `PreloadBatch` 由 `ResourcePreloadPump` 每帧冲刷。
- `Release` 在引用计数归零时调用一次（`Release(asset)` 抛出也会被吞掉并继续）。

### 内置加载器

| 加载器 | 资产类型 | Construct 行为 | Release |
|---|---|---|---|
| `Texture2DLoader` | `Texture2D` | `Texture2D.FromStream` | `Dispose` |
| `EffectLoader` / `FxEffectLoader` | `Effect` | `.mgfxo` 字节构造；`.fx` 自动编译（见下）| `Dispose` |
| `AtlasLoader` | `Atlas` | 解析 atlas.json + 按同目录加载 atlas.png | Dispose 大纹理 |
| `ByteArrayLoader` | `byte[]` | 原样返回 | 无 |
| `StringLoader` | `string` | UTF-8 解码 | 无 |
| `JsonLoader<T>` | `T` | `JsonSerializer.Deserialize<T>` | 无 |

默认注册于 `ResourceManager.Initialize()` 的：`Texture2D / Effect / byte[] / string / Atlas`
（Effect 默认 loader 为 `FxEffectLoader`，`.fx` uri 自动编译、其余委托 `EffectLoader`）。
`JsonLoader<T>` 为泛型，未注册为默认加载器；使用 JSON 资产时应在 `Register<T>` 显式传入，
或先 `rm.RegisterLoader(new JsonLoader<MyConfig>())`。

**Effect 的 `.fx` 自动编译 / 安全加载**：

```csharp
rm.Register<Effect>("glow", "Shaders/glow.fx");   // 直接注册 .fx 源码（构建期自动出 .mgfxo）
Effect fx = rm.TryLoadEffect("glow");             // 安全加载：失败返回 null + 一次警告，不抛异常
```

- 加载时先读构建期产物（同目录 `.mgfxo`，较新则直用，Debug/Release 通用）；
- 缺失/过旧时，仅 `DEBUG` 且运行目录携带编译器（构建期投放的 `StoneEngineBuildTools\mgfxc\`）
  才即时调用 mgfxc 编译落盘；否则（如 Release 玩家包）警告并按"资源异常"回退为 null；
- `.mgfxo` / `res:` uri 全部委托 `EffectLoader`，原行为不变。构建/发布细节见 §12.2。

### 自定义加载器示例

```csharp
public sealed class WavLoader : IAssetLoader<MyWav>
{
    public byte[] LoadBytes(ResourceContext ctx) =>
        ResourceHelper.LoadBytes(ctx.Uri, ctx.BaseDirectory, ctx.ResAssembly);

    public MyWav Construct(byte[] raw, ResourceContext ctx) => MyWav.Decode(raw);

    public void Release(MyWav asset) => asset.Dispose();
}

// 使用：注册为类型默认加载器后，Register/Load 即可省略 loader
rm.RegisterLoader(new WavLoader());
rm.Register<MyWav>("sfx", "Audio/jump.wav");
MyWav wav = rm.Load<MyWav>("sfx");
```

---

## 6. 缓存与引用计数

### 6.1 Load / Release 生命周期

```
Load<T>(name)        → 注册表查名 → 缓存 GetOrAdd(ResourceEntry) → 主线程构造
                       → RefCount++ → 返回实例
LoadHandle<T>(name)  → 等价 Load，但包一层句柄；using var 作用域结束自动 Release
Release(name)        → RefCount--；归零且未释放 → 标记 IsDisposed + 调用 Loader.Release
```

- 已释放但仍驻留缓存的条目，下次 `Load` 自动重建新实例（见 [ResourceManager.cs](../../src/Engine/StoneEngine.Resources/ResourceManager.cs) 的 Load）。
- `Release` 幂等：对未加载/已释放名字调用安全；过度释放（计数 < 0）会被回退忽略。
- `LastUsedUtc` 记录最近使用时间（供未来 LRU 扩展，当前未启用自动回收）。

### 6.2 句柄托管（推荐精确生命周期）

```csharp
using var h = rm.LoadHandle<Texture2D>("player");
Sprite sprite = node.AddComponent<Sprite>();
sprite.Texture = h.Asset;
// using 块结束 → 自动 Release 一次引用
```

### 6.3 卸载策略

| API | 行为 | 适用 |
|---|---|---|
| `UnloadUnreferenced()` | 移除**引用计数 ≤ 0 且已标记释放**的条目 | **常规场景切换后调用**，避免误杀仍被引用的资产 |
| `Clear()` | 强制释放并清空全部资产 | ⚠️ 危险：可能释放仍被持有的句柄（悬空资源），仅进程退出/显式重载 |

> 场景切换（`SceneManager` 换场景）后建议调用 `rm.UnloadUnreferenced()`，配合各资产
> 引用方在自己 `Exit`/`Dispose` 时 `Release`，即可实现"闲置即回收、在用即保留"。

---

## 7. 异步 / 多线程加载（PreloadBatch）

### 7.1 场景加载入口的完整用法

```csharp
// 场景加载画面：await 预载完成后才切入场，避免加载卡顿
private async Task PreloadBattleScene(IResourceManager rm, LoadingBar progress)
{
    // 1) 注册本场景资产（name → uri；uri 可指向 Content 松散文件或 res: 嵌入资源）
    rm.Register<Texture2D>("ground", "Sprites/ground.png");
    rm.Register<Texture2D>("player", "Sprites/player.png");
    rm.Register<Atlas>("tiles", "Tileset/tiles.json");
    rm.Register<Effect>("blurFx", "Shaders/blur.mgfxo");

    // 2) 异步预载：每条资产的 IO（LoadBytes）在后台线程并行执行；
    //    返回的 Task 在全部资产于主线程 Construct 完成后才完成
    await rm.PreloadBatch(new[] { "ground", "player", "tiles", "blurFx" }, progress);

    // 3) 预载只是“预热缓存”，正式使用前仍需 Load 建立引用计数
    using var ground = rm.LoadHandle<Texture2D>("ground");  // 命中缓存，零成本 RefCount++
    // ... 随后进入正式场景逻辑
}
```

### 7.2 执行模型与线程边界

```
异步侧（PreloadBatch 调用后立即返回）                        主线程侧
───────────────────────────────                      ─────────────────────────
Task.Run × N（ThreadPool 后台）                           ResourcePreloadPump.Update 每帧
  └─ reg.Loader.LoadBytes(ctx)   ── 原始字节入队 ──→        └─ PumpConstruct：
       （纯 IO，不许碰 GraphicsDevice）                         出队 → lock(entry) → Construct(GPU/托管对象)
                                                                → batch.ReportOne()（进度/完成）
```

| 阶段 | 线程 | 并发语义 |
|---|---|---|
| 同步 `Load<T>` | **主线程**（Construct 需要 GraphicsDevice）| 多线程并发调用安全（条目内 `lock` 只构造一次）|
| `PreloadBatch` 的 `LoadBytes` | ThreadPool 后台，每条资产一个 `Task.Run` | 互相并行，只做纯 IO |
| `PreloadBatch` 的 `Construct` | 主线程预载泵，**每帧排队冲刷** | 单线程串行，绝不跨线程建 GPU 对象 |
| `Register / RegisterLoader` | 调用线程（注册表为普通字典）| **建议仅启动期/主线程注册**，运行期并发注册有竞态 |
| `Release / UnloadUnreferenced / Clear` | 调用线程，推荐主线程 | 缓存 `ConcurrentDictionary` + `Interlocked`，线程安全 |

### 7.3 预载 ≠ 引用：三条容易被忽略的语义

1. **预载不增加引用计数**：预载完成的条目 `RefCount == 0`；正式使用前必须 `Load<T>(name)`
   （命中缓存，直接 `RefCount++` 返回实例，无 IO 无构造）。
2. **对“只预载未 Load”的条目调 `Release` 是安全 no-op**：`RefCount` 从 0 减为 -1 触发过度释放
   保护（回退忽略），既不清除条目也不释放资源；要清场请 `Clear()` 或在 `Load` 后成对 `Release`。
3. **预载条目不会被 `UnloadUnreferenced` 清理**：清理条件为“`RefCount <= 0` **且** `IsDisposed`”，
   预载条目未标记释放，会一直驻留缓存（设计意图是预载资产随后都会被 Load 使用）。

### 7.4 多批次并发与失败语义

```csharp
// 多个批次可同时进行（各自独立的进度 / 完成信号）
var t1 = rm.PreloadBatch(new[] { "ground", "tiles" }, progressA);
var t2 = rm.PreloadBatch(new[] { "player", "ui" }, progressB);
await Task.WhenAll(t1, t2);

// 失败语义：未知名称跳过、IO/构造失败仅 Debug 记录 —— 批次永远“完成”，不抛异常。
// 若需要“全部成功才继续”，请在预载前用已注册名称自校验，或用后续 Load 兜底重试。
```

要点汇总：

- 未知名称会**跳过而非抛异常**（逐个 `ReportOne`）；IO/构造失败仅 `Debug.WriteLine`
  记录，批次照常完成，代码注释务必按“预载是尽力而为”来写。
- 进度 `0..1` 由 `PreloadBatch` 按"已处理项 / 总数"上报（未知/失败项也计入）。
- **永不跨线程构造 GPU 对象**：后台线程只产生原始字节；`Construct` 全部发生在主线程预载泵。
- 同步 `Load` 与预载对同一资产并发时，`ResourceEntry` 内 `lock` 保证只构造一次。

---

## 8. 可选 JSON 清单（Content/assets.json）

引擎启动时若存在 `<RunningDirectory>/Content/assets.json`，`ResourceManager.Initialize()`
自动反序列化并按条目注册（失败不影响启动，清单为可选项）。

```json
{
  "basePath": "Sprites",
  "assets": [
    { "name": "player", "type": "Texture2D", "uri": "player.png" },
    { "name": "uiAtlas", "type": "Atlas", "uri": "TinyBattle/atlas.json" },
    { "name": "story", "type": "string", "uri": "res:MyGame.Data.story.txt" }
  ]
}
```

- `type` 为别名字符串，内置映射：`Texture2D / Effect / byte[] | bytes / string | text / Atlas`
  （不区分大小写）。自定义类型用 `ManifestParser.RegisterAlias("MyType", typeof(MyType))` 注册，
  且该类型须已有默认加载器。
- `uri` 相对路径会拼接 `basePath`（绝对路径或 `res:` 协议不做拼接）。
- 清单内资产不可用别名时 `Apply` 抛 `InvalidOperationException`（启动容错：整个清单被忽略，
  引擎继续运行）。

---

## 9. 图集 Atlas

`AtlasGeneratorTool` 产出 `atlas.png` + `atlas.json`，由 `AtlasLoader` 加载：

```csharp
rm.Register<Atlas>("ui", "UI/uiAtlas.json");   // json 与同名 png 放同一目录
Atlas atlas = rm.Load<Atlas>("ui");
AtlasRegion region = atlas["btn_play"];        // 按帧名校区；未找到返回 null
Sprite s = node.AddComponent<Sprite>();
s.Texture = atlas.Texture;
s.SourceRectangle = new Rectangle(region.X, region.Y, region.Width, region.Height);
```

- `atlas.json` 字段：`imageFile / width / height / spriteCount / padding / frames[]`；
  frames 为 `{ x, y, width, height, index, name }`。
- png 路径相对 json 所在目录解析；`Release` 释放大纹理（GPU 资源）。

---

## 10. 线程安全与生命周期铁律

1. **GPU 对象只主线程创建**：`Construct`（Textures/Effects/Atlas）一律在主线程
   （同步 Load 在调用线程——调用方须保证是主线程；异步走预载泵）。
2. **后台线程禁止触碰资源管理器**：存档系统的后台写盘线程也遵循此规则
   （见 [13-save-system.md](13-save-system.md) §7：后台访问 Node/GPU/ResourceManager 属硬性违规）。
3. **引用计数为释放的唯一依据**：不要依赖 `Clear()` 释放"忘掉 Release 的资产"——
   修正引用泄漏请检查不再使用的句柄/加载点是否 `Release`。
4. **句柄悬空**：`Clear()` 或显式 `Release` 到 0 后，仍持有的 `ResourceHandle<T>`/缓存实例
   指向已释放资源（GPU 对象已 Dispose）——精确生命周期请用 `LoadHandle` + using，并让
   卸载走 `UnloadUnreferenced`。
5. **注册表的 key 唯一性**：`Register` 同名覆盖旧注册；`Load` 按名称解析注册表，
   未注册名称抛 `KeyNotFoundException`。
6. **`Release`/`Clear` 建议主线程**：`Loader.Release` 内部会 `Dispose` GPU 资源
   （`Texture2D/Effect`），虽 MonoGame 对调用线程宽容，仍建议统一在主线程释放，
   避免与后台 IO 并发回收期悬空。

---

## 11. 已知边界与约定

- **内容根目录为 `Content/`**：相对 uri 一律相对 `<RunningDirectory>/Content`；
  引用绝对盘符路径虽可用（`ResourceHelper` 支持），但不推荐——破坏可移植性。
- **`JsonLoader<T>` 未内置默认**：注册 JSON 资产需显式传 loader 或预先
  `RegisterLoader(new JsonLoader<T>())`。
- **清单解析不可复用加载器覆盖行为**：清单只做"注册"，不做预载；预载仍需显式
  `PreloadBatch`。
- **`Texture2D.FromStream` 不持有流**：构造即完全解码，流可安全释放
  （`Texture2DLoader.Construct` 用 `using var ms` 已体现）。
- **与对象池/存档的配合**：面板纹理等共享资源建议统一走 `IResourceManager` 单例加载，
  避免各节点各自 `FromStream` 造成 GPU 纹理重复与失联（`PooledNode2D.LoadSharedTexture`
  即该模式的参考）。

---

## 12. 发布与打包

### 12.1 资产落地方式（三种）

| 方式 | csproj 配置 | 适用 | 运行时访问 |
|---|---|---|---|
| **Content 松散文件** | 手动放置 / 自行拷贝到输出目录 | 大体积、需热更、非敏感资产 | 相对 uri `Sprites/player.png` |
| **Assets → 输出拷贝** | `<None Include="Assets\**\*" CopyToOutputDirectory="PreserveNewest" />`（BeastKing 即此模式）| 由 MSBuild 托管拷贝的松散文件 | 相对 uri |
| **嵌入资源** | `<EmbeddedResource Include="Assets\UIThemes\**\*.xml" />` | 体积小、防篡改、单文件化 | `res://Assembly/Name` / `res:Name` |

> **内容目录约定**：游戏工程统一由 StoneEngine Editor「新建项目」向导创建，资源放在
> `<工程根>/Data/Content`；F5 构建时由 `PlayBuildService` 复制到输出目录的 `Content/`
> （引擎默认 `Content/` 是**运行时松散目录**，相对 uri 的资产就放在 `<exe目录>/Content/...`，
> 其中 `EngineGame.RunningDirectory` = `AppContext.BaseDirectory`）。
> 历史独立宿主示例 `templates/EmptyProject/EmptyProject.csproj` 仍保留
> `<None Remove="Content\**" />` 约定（`Content/` 不嵌入/不拷贝，UIThemes/Scenes 由
> `Directory.Build.targets` 嵌入），仅作演示/回归，**不是项目创建入口**。

### 12.2 不需要 XNA / mgcb 编译管线

引擎**不吃 `.xnb`**：所有资产按原始字节加载（`.png/.json/.mgfxo/.ttf/.wav/.spak...`），
发布过程就是"拷贝内容目录 + 程序集"，**无需 MonoGame Content Builder（mgcb）参与构建**。
着色器亦已自动化（[tools/StoneEngine.Shaders](../../tools/StoneEngine.Shaders/) 共享 MSBuild，
Debug/Release 一视同仁）：

- **引擎内置**：`shaders_sources/*.fx` 构建时自动编译为同目录 `.mgfxo`，随后照常作为
  `EmbeddedResource` 嵌入 `StoneEngine.Rendering` 程序集 —— 改 `.fx` 后直接 `dotnet build` 即可，
  无需再手动跑脚本。
- **游戏工程**：`Content/Shaders/**/*.fx` 构建时自动编译到 `bin/Content/Shaders/` 同名 `.mgfxo`
  （编辑器 F5 构建由 `PlayBuildService` 自动编译工程 `Content/Shaders/**/*.fx`；历史模板
  `EmptyProject`/`EngineFunctionTestProject` 通过共享 props/targets 接入；`Scaffold new` 已移除，
  无需手工 Import 或运行脚本）。
- **失败降级**：构建时编译失败默认仅高亮警告不中断（`StoneEngineShaderCompileFatal` 可切严格）；
  Debug 构建会把编译器运行包（`StoneEngineBuildTools\mgfxc\`）随输出投放，供运行时缺失产物时
  即时编译兜底；Release 不投放（玩家包零编译器）。失败最终统一按"资源异常"警告回退。
- 旧脚本 [tools/recompile-shaders.sh](../../tools/recompile-shaders.sh) 保留为手工全量重编/诊断工具
  （`.bak` 备份、Git Bash 兼容），常规流程不再需要。

### 12.3 发布命令

```bash
dotnet publish demos/MyGame -c Release -o dist
```

- **框架依赖发布**：`dist/` 已含全部托管程序集与 `runtimes/` 原生库（SharpDX、
  assimp、freetype 等），把 `dist/` 整体分发即可；再把 `Content/` 目录拷到
  `dist/Content`（若走松散文件方案）。
- **单文件发布**：`-p:PublishSingleFile=true`。嵌入资源（`res:`）在单文件内依然可用；
  MonoGame WindowsDX 的原生库（SharpDX）默认不进单文件，自包含需加
  `-p:IncludeNativeLibrariesForSelfExtract=true`。
- **存档目录无需发布**：`<RunningDirectory>/Saves/` 由 SaveSystem 运行时自动创建
  （见 [13-save-system.md](13-save-system.md) §4）。
- **脚本**：Release 构建时 `Scripts/*.cs` 会被 StoneEngine.ScriptPackager 加密打包为
  `scripts.spak` 编入程序集，输出零明文（详见 [11-script.md](11-script.md)）；
  因此发布固定用 `Release` 配置。

### 12.4 发布检查清单

- [ ] 松散资产已就位：相对 uri 引用的文件存在于 `<exe目录>/Content/` 对应子路径
- [ ] 嵌入资源命名正确：`res://程序集名/全限定资源名`（资源名缺失时
      `ResourceHelper` 的报错会列出程序集内全部 `GetManifestResourceNames()`，可直接照抄）
- [ ] 图集配对被带上：`atlas.json` 与 `atlas.png` 同目录（AtlasLoader 按其相对位置找 png）
- [ ] 着色器产物已生成：`.fx` 由构建期自动编译（含 `bin/Content/Shaders/*.mgfxo`），无需手动脚本
      （`recompile-shaders.sh` 仅留作诊断）
- [ ] `.fx` 分发策略已定：开发者机器/测试用 Debug 包（含 `StoneEngineBuildTools\mgfxc\` 可即时编译）；
      Release 玩家包零编译器、只分发 `.mgfxo`
- [ ] 使用 `Release` 配置发布（脚本加密、无明文调试产物）
- [ ] 目标机验证：正式启动一次，确认纹理/效果/图集均正常加载（可在日志查
      `ResourceManager` 预载失败 `Debug.WriteLine` 输出）
