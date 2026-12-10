# StoneEngine 存档系统（Save/Load）实现方案

> 目标：为 StoneEngine（.NET 8 + MonoGame WindowsDX）实现一套**通用可扩展**的存档框架，交付到**引擎层**，含 Core 契约 + `StoneEngine.Save` 编排模块 + 各模块 `ISaveParticipant` 实现 + Demo 验证场景。

---

## 0. 已确认的设计决策

| 决策项 | 选择 |
| --- | --- |
| 架构定位 | **通用可扩展框架**：Core 立契约，新建 `StoneEngine.Save` 模块编排，各模块实现接口自动参与 |
| 存档格式 | **二进制为主 + JSON 元数据**（沿用 SETMX/STCH 手写 `BinaryReader/Writer` 惯例，含 Magic + 版本号） |
| 覆盖能力 | 多槽位+元数据、地图修改持久化、版本迁移、异步保存（四项全要） |
| 跨对象引用 | **`Node.Guid` + 两阶段重连**（先建全部实体，再回填引用） |
| Guid 保留 | **给 `Node` 新增基于外部 Guid 的构造函数**（唯一必须改动的核心文件） |
| 交付边界 | 引擎层存档框架（游戏业务存档后续再接） |
| 场景重建 | **场景代码建骨架 + 存档覆盖状态**（与现有 `Scene.Initialize` 手写建树的风格一致） |


---

## 1. 设计总纲

**一条主线**：`StoneEngine.Save` 只做"编排"；序列化知识分散在各模块（组件自己实现 `ISaveParticipant`）。Core 只声明契约，不感知任何具体组件 —— 因此未来新模块（含 AI）实现一个接口即获得存档能力，无需改 Save 模块。

**三条铁律**：

1. 二进制为主，JSON 仅用于槽位元数据/缩略图 sidecar。
2. **不序列化派生数据**（瓦片碰撞体、粒子缓冲、物理闭包队列、活动 Tween），加载后由源数据重建。
3. 加载两阶段：先建实体 → 再回填 Guid 引用。

---

## 2. 新建 `StoneEngine.Save` 项目

### 2.1 目录布局

```
src/StoneEngine.Save/
├── StoneEngine.Save.csproj
├── SaveFormat.cs                 # Magic/Version/枚举（仿 SetmxFormat）
├── SaveWriter.cs / SaveReader.cs # ISaveWriter / ISaveReader 的 BinaryWriter/Reader 实现
├── SaveRegistry.cs               # TypeKey ↔ TypeId 注册表 + 参与者工厂
├── SaveParticipantAttribute.cs   # [SaveParticipant("key", order)]（供游戏自定义类型用）
├── SaveSystem.cs                 # ISaveSystem 实现（单例）
├── SaveSystemInitializer.cs      # ISaveSystemInitializer 实现（模块入口）
├── SaveSystemExtensions.cs       # 游戏门面：game.Save(slot)/game.Load(slot)
├── Async/
│   ├── SaveJob.cs                # 一次保存作业（状态机）
│   ├── SaveJobState.cs           # Idle/Snapshotting/Writing/Finalizing/Completed/Faulted
│   └── SavePump.cs               # GameComponent：主线程每帧推进（仿 ResourcePreloadPump）
├── Snapshot/
│   ├── SaveSnapshot.cs           # 纯托管 POCO 快照模型（跨线程安全）
│   ├── SnapshotEntity.cs / SnapshotComponent.cs
│   └── SceneCapture.cs           # 主线程采集：Scene 树 → Snapshot（分帧）
├── Serialization/
│   ├── SnapshotSerializer.cs     # Background：Snapshot → world.sav
│   ├── SaveFileReader.cs         # world.sav → Snapshot + ThunkTable
│   └── EntityTable.cs            # Guid → Node 索引（两阶段回填）
├── Slots/
│   ├── SaveSlotManager.cs        # 枚举/创建/删除槽位
│   ├── SaveSlotMetadata.cs       # slot.meta.json 的 POCO
│   └── ThumbnailCapture.cs       # RenderTarget → PNG（主线程，Draw 后）
├── Migration/
│   ├── SaveMigrationPipeline.cs
│   └── BuiltinMigrations.cs      # 引擎内建迁移（当前空占位）
└── Tilemap/
    └── TilemapSaveBridge.cs      # 接管 .chunk 覆盖块目录
```

### 2.2 csproj

- `net8.0-windows`、`Nullable=enable`、`GenerateDocumentationFile=true`
- 引用（**必须走 `$(STONE_ENGINE_ROOT)` 环境变量，禁止相对路径**）：`StoneEngine.Core`、`StoneEngine`、`StoneEngine.Tilemap`、`StoneEngine.Rendering`、`StoneEngine.Resources`

> 依赖取舍：Save 是最上层编排模块，需直接调 `ChunkManager` / 抓 RenderTarget，故直接引用具体模块（与 `StoneEngine.Tilemap` 已直接引用 Physics 的现状一致）。Animation/Audio/Particles/Triggers/GUI 的参与者落在各自模块内，由属性扫描 + 工厂被发现，Save 无需引用它们。

### 2.3 同步修改

- `src/StoneEngine.sln` 新增项目条目
- `README.md` 架构图 L3 模块清单 + 文档索引新增 `13-save-system.md`
- 新增 `docs/CodeWiki/13-save-system.md`（格式规范 + 组件接入指南）

---

## 3. Core 契约（新增到 `src/StoneEngine.Core/`）

### 3.1 序列化抽象 `ISaveWriter` / `ISaveReader`

```csharp
public interface ISaveWriter
{
    void Write(bool v); void Write(byte v); void Write(short v);
    void Write(int v);  void Write(long v); void Write(float v); void Write(double v);
    void Write(string s);                       // 7-bit 长度前缀 + UTF8
    void WriteVector2(in Vector2 v);
    void WriteVector3(in Vector3 v);
    void WriteQuaternion(in Quaternion q);
    void WriteColor(in Color c);
    void WriteGuid(in Guid g);                  // 16 字节
    void WriteGuidRef(Guid g);                  // 引用表索引（ushort）
    void WriteGuidRefOrEmpty(Guid? g);          // 0xFFFF 表示 null
    void WriteRaw(byte[] data);                 // 无长度前缀
    void BeginRecord(string typeKey);           // 写 typeKey + int 长度占位
    void EndRecord();                           // 回填负载长度
}

public interface ISaveReader
{
    bool ReadBool(); byte ReadByte(); short ReadInt16(); int ReadInt32(); long ReadInt64();
    float ReadFloat(); double ReadDouble(); string ReadString();
    Vector2 ReadVector2(); Vector3 ReadVector3(); Quaternion ReadQuaternion(); Color ReadColor();
    Guid ReadGuid();
    Guid ReadGuidRef(); Guid? ReadGuidRefOrEmpty();
    byte[] ReadBytes(int count);
    bool TryBeginRecord(out string typeKey);
    int  RecordRemaining { get; }               // 当前记录剩余字节
    void SkipRecordRemainder();                 // 跳过未知尾部字段（前向兼容核心）
    void EndRecord();
}
```

`BeginRecord/EndRecord` + `RecordRemaining` + `SkipRecordRemainder` 共同实现**字段级可跳过** —— 这是新旧版本互操作的基础。

### 3.2 参与者契约 `ISaveParticipant`

```csharp
public interface ISaveParticipant
{
    string SaveTypeKey { get; }        // 稳定键，建议 "模块.类名"，发布后不得改名
    int SaveOrder { get; }             // 值小者先写（Transform=0，依赖项优先）
    void OnSave(ISaveWriter w, SaveContext ctx);   // 主线程，只写内存
    void OnLoad(ISaveReader r, SaveContext ctx);   // 回填阶段调用
}
```

- 组件通过**实现接口**自动被发现（`SaveRegistry.ScanAssemblies`），无需改基类 —— 因为 `RigidBody2D` 不继承 `Component`、`TileMap` 是 `Node`，契约必须是独立可实现的接口。
- 实现者建议在负载首字节写 `LocalVersion`，便于单组件独立演进。

### 3.3 上下文 `SaveContext`

```csharp
public sealed class SaveContext
{
    public SavePhase Phase { get; }
    public Scene? Scene { get; }
    public ushort InternGuid(Guid g);                       // 写阶段：登记引用表
    public Node? ResolveNode(Guid g);                       // 读阶段：解析已重连节点
    public T? ResolveComponent<T>(Guid nodeGuid, string key) where T : class;
    public IDictionary<string, object?> Scratch { get; }    // 延迟回填暂存
    public IList<string> Warnings { get; }                  // 缺失资源/未知组件告警
}
```

### 3.4 系统契约 `ISaveSystem` / `ISaveSystemInitializer` / `SaveMetadata`

```csharp
public interface ISaveSystem
{
    bool IsBusy { get; }
    string SaveRoot { get; set; }
    IReadOnlyList<SaveSlotInfo> EnumerateSlots();
    SaveSlotInfo? GetSlot(int slotIndex);      // -1 = 快速存档槽
    void Save(int slotIndex, SaveMetadata metadata);
    void Load(int slotIndex);
    void DeleteSlot(int slotIndex);
    SaveJobStatus QueryStatus();
    void RegisterMigration(ISaveMigration m);
    event EventHandler<SaveCompletedEventArgs>? SaveCompleted;
    event EventHandler<SaveFailedEventArgs>? SaveFailed;
}

public interface ISaveSystemInitializer { void Initialize(object game); }

public sealed class SaveMetadata               // 供 UI 读取
{
    public DateTime CreatedUtc { get; set; }
    public TimeSpan PlayTime { get; set; }
    public string SceneName { get; set; } = "";
    public string PlayerName { get; set; } = "";
    public Vector2 PlayerPosition { get; set; }
    public string? ThumbnailFile { get; set; }
    public int SaveVersion { get; set; }
    public string? GameVersion { get; set; }
}
```

---

## 4. 存档文件二进制布局（小端）

槽位目录结构：

```
<SavesRoot>/Slot3/
├── slot.meta.json      # 元数据（JSON，可读）
├── thumbnail.png       # 缩略图
├── world.sav           # 主存档（二进制）
└── chunks/             # Tilemap 覆盖块（L{layer}_C{cx}_{cy}.chunk）
```

### 4.1 `world.sav` 整体

```
[0]  Global Header（32 字节）
     byte[4] Magic = 'S','S','A','V'
     byte    Version = 1
     byte    Flags（bit0 有缩略图 / bit1 有子场景 / bit2 Tilemap 参与）
     byte[2] Reserved
     int     CreatedUnixTime
     long    PlayTimeTicks
     ushort  SceneSectionCount
     ushort  TypeTableCount
     byte[12] Reserved（对齐 32）
[32] Metadata Section    int jsonLen + UTF8(json)
[..] Type Table          逐条 ushort TypeId + string TypeKey
[..] Guid Ref Table      ushort RefCount + 逐条 byte[16] Guid
[..] Scene Sections[]    见 4.2
[..] Tilemap Section     （Flags.bit2）见 §8
[..] Chunk Manifest      （若存在覆盖块）
[..] Footer              'E','N','D','!' + uint32 CRC32
```

### 4.2 Scene / Entity / Component 段

```
Scene Section:   string SceneTypeFullName, string SceneName, int SceneId,
                 float TimeScale, byte UnloadPolicy, int EntityCount, EntityRecord[]

Entity Record:   byte[16] NodeGuid, long Node.Id, string Name, bool Enabled,
                 float TimeScale, byte TimeScaleMode, int UpdateOrder,
                 byte[16] ParentGuid（Guid.Empty=场景根）, string NodeTypeFullName,
                 ushort SiblingIndex, ushort ComponentCount, ComponentRecord[]

Component Record: ushort TypeId, int PayloadLength, byte[PayloadLength] Payload
```

**关键**：`TypeId + PayloadLength` 实现紧凑存储 + 未知组件可整段跳过（读到未知 TypeId 直接按长度跳过），是版本兼容的核心。

---

## 5. 序列化 / 反序列化算法

### 5.1 采集（主线程，`SceneCapture`，分帧）

1. `nodes = scene.Nodes.GetNodes()`，过滤掉派生节点 `IsDerivedNode`。
2. 第一遍：为每个持久节点 `InternGuid` 填引用表。
3. 第二遍：逐节点写 Entity Record；组件按 `SaveOrder` 排序后写 Component Record。
4. 子场景递归写成独立 Scene Section。

`IsDerivedNode(n)`：节点带 `TilemapDerivedTag` 即 true（在 Tilemap 三个 Functional 组件生成产物子节点时打标，见 §8.4）。

### 5.2 加载（主线程，`SceneDeserializer`）

**采用「场景代码建骨架 + 存档覆盖」**：

- 加载流程：`SceneManager.Change(newScene)` → 场景 `Initialize()` 用代码建好节点/组件骨架。
- 存档反序列化时，按 `Node.Guid` **匹配已存在的节点**，把存档状态覆盖到骨架上；存档中不存在于骨架的节点才新建。

**Phase A（构建）**：

1. 读 Header、迁移、Type Table、Guid Ref Table。
2. 读 Scene 段；按 Guid 在骨架中查找节点；未找到则用 `new Node(Guid)` 系列构造重建。
3. 设置 Id/Name/Enabled/TimeScale/TimeScaleMode/UpdateOrder。
4. 组件：**先 `node.GetComponent(type)` 找已存在的唯一组件**（Transform 等 `[UniqueComponent]`），找到就复用，否则 `new` 并 `Components.Add`。挂载顺序按 `SaveOrder`。
5. 记录每个 Component 的 `(PayloadOffset, PayloadLength)`，不立即读字段。

**Phase B（回填）**：

6. 再次遍历，重新 seek 读负载，调 `participant.OnLoad(r, ctx)`；此时 `ReadGuidRef` 可解析为真实引用。
7. 场景收尾：Tilemap 覆盖块应用（§8）、跨节点引用（Trigger→Target）回填、物理 Body 由 `PhysicsController` 懒创建路径自动建立。

> **唯一核心改动**：`Node.Guid` 是只读（构造时 `Guid.NewGuid()`）。需在 `Node.cs` 新增 `protected Node(Guid guid)`（现有 `Node()` 转发到它），并让派生类可透传，供加载时以存档 Guid 重建节点。

### 5.3 各组件持久化字段清单

| 组件 | SaveTypeKey | 持久化字段 |
| --- | --- | --- |
| `Transform` | `Core.Transform` | Position, Rotation, Scale |
| `FrameTimer`/`SecondTimer` | `Core.*Timer` | Interval, AutoReset, 累计进度, Enabled |
| `Sprite` | `Rendering.Sprite` | 资源名+URI, Color, Origin/Pivot, SourceRect, Effects, Size/SizeMode, Layer/Order/Depth/Visible |
| `Text` | `Rendering.Text` | FontKey, 文本, Color, Layer/Order/Depth/Visible |
| `Camera2D` | `Rendering.Camera2D` | Position, Zoom, Rotation, Origin, PixelSnap, Priority, Zoom 范围, Tag |
| `Canvas` | `Rendering.Canvas` | 尺寸/缩放等配置 |
| `PointLight`/`SpotLight`/`DirectionalLight`/`TextureLight` | `Rendering.*Light` | 颜色/强度/半径/角度等（`AmbientVirtualLight` 排除） |
| `TileMapComponent` 派生 | `Tilemap.Collision2D` 等 | **仅配置**（HandledMask/BodyMode/层级），产物节点重建 |
| `RigidBody2D` | `Physics.RigidBody2D` | BodyType, Offset, IgnoreGravity, Mass, FixedRotation, 速度, 阻尼, Awake（**不存 Body/Fixture**） |
| `Box/Circle/PolygonCollider2D` | `Physics.*Collider2D` | 形状参数 + 碰撞层 + 摩擦/弹性（随 RigidBody2D 重建） |
| `Animator` | `Animation.Animator` | CurrentClipName, 播放进度, 循环（**不存 Clips**） |
| `AnimationStateMachineComponent` | `Animation.StateMachine` | 当前状态名, 参数黑板, 过渡进度（**不存状态图**） |
| `TweenComponent` | `Animation.Tween` | **仅 Enabled**（活动 Tween 由代码重建） |
| `TrackPlayer` | `Animation.TrackPlayer` | 轨道名, 当前时间, 播放状态 |
| `AudioSource` | `Audio.AudioSource` | ClipName, Category, Loop, Volume, Pitch, Pan, 3D 参数（**不存 `_pendingPlayOnStart`**） |
| `ParticleSystem` | `Particles.ParticleSystem` | 发射器配置（**不存 particle buffers**） |
| `Trigger` / `TriggerTarget` | `Triggers.Trigger` / `.TriggerTarget` | 区域参数 + 目标 Guid 引用（**不存瞬态 contact**） |
| `ScriptBehaviourBridge` | `Script.Bridge` | 仅 `ScriptTypeFullName`（反射桥接，见下） |


**`ScriptBehaviourBridge` 特例**：internal 类型，Save 模块无法直接 new。方案：在 `StoneEngine.Script` 内新增 public 参与者 `ScriptBridgeSaveParticipant`，`OnSave` 写 `ScriptTypeFullName`，`OnLoad` 通过反射请求 `ScriptHost` 在节点上按类型名重建桥（与 `Node.cs` 现有反射通知 `RigidBody2D.NotifySceneOwnerAvailable` 手法一致）。

---

## 6. 异步保存设计

三阶段：**主线程 Snapshotting → 后台 Writing → 主线程 Finalize**

1. **Snapshotting**（主线程，分帧）：遍历场景树把节点/组件状态拷成纯托管 POCO；引用只用 Guid；资源只记录名字+URI。分帧预算 `MaxEntitiesPerFrame`（默认 512）。
2. **Writing**（`Task.Run` 后台）：持不可变 `SaveSnapshot`，用 `SaveWriter` 写到临时文件 `world.sav.tmp`。期间主线程照常运行。
3. **Finalize**（主线程下一 Tick）：`File.Replace(tmp, world.sav, backup)` 原子替换 → 抓缩略图（Draw 后）→ 写 `slot.meta.json` → 触发 `SaveCompleted`。

**状态机**：`Idle → Snapshotting → Writing → Finalizing → Completed`，异常路径 → `Faulted`；`IsBusy` 作并发门禁（保存中禁止加载/再保存）。

**线程安全规则**（硬性）：

- 后台线程**禁止**访问任何 `Node`/`Component`/GPU 资源/`ResourceManager`/`ChunkManager` 活动对象 —— 只读快照 POCO。
- 快照完成即冻结为只读。

---

## 7. 多槽位 + 元数据 + 缩略图

- 目录：`<SavesRoot>/Slot{n}/`，`-1` 为快速存档槽；`SaveRoot` 默认 `<RunningDirectory>/Saves`，可覆盖。
- `slot.meta.json`：`formatVersion / createdUtc / playTimeSeconds / sceneName / playerName / playerPosition / thumbnailFile / saveVersion / gameVersion / worldSeed / custom{}`，用 `System.Text.Json`（`WriteIndented=true`）。
- 缩略图：`ThumbnailCapture.Capture(...)` 默认 320×180，`GetBackBufferData` → 缩放 → `SaveAsPng`；**必须主线程且 Draw 之后**。
- UI 集成点：`SaveSlotManager.Enumerate()` 返回数据集合 + 缩略图文件路径；**Save 模块不依赖 GUI**，读档界面在游戏项目里消费。

---

## 8. Tilemap 集成

### 8.1 关键时序点

进入场景时（**不是保存时**）就必须 `tileMap.SetSaveDirectory(<slotDir>/chunks/)`，否则游玩期间的脏块卸载不会落盘 —— 这是最容易踩的坑。

### 8.2 保存

- **不调用** `ChunkManager.Save()`（同步 IO 卡主线程）。
- 主线程调 `grid.GetChunkGidCopy` 收集脏块 GID → 进快照 → 后台按 STCH 格式写 `.chunk`。
- 分帧预算 `MaxChunkWritesPerFrame`（默认 4）。

### 8.3 加载

- `TileMap.SetData` 完成之后、相机开始驱动 `ChunkManager.Update` 之前，执行 `tileMap.Chunks.LoadOverrides()`（已有 API）应用覆盖块。
- **未加载的流式块无需特殊处理**：未修改则无 `.chunk` 文件，加载后从 v6 源按偏移还原（`LoadChunkInternal` 已有优先级：override > 源 > 零填充）。
- Chunk Manifest 段精确记录覆盖块清单，免扫目录。

### 8.4 Tilemap 侧需要的改动

- `ChunkManager` 新增 `public IEnumerable<(int Layer,int Cx,int Cy)> EnumerateDirtyChunks()`
- `ChunkManager` 新增 `public static byte[] BuildChunkBytes(ushort[]? data, int cw, int ch)`（从 `SaveChunk` 抽出，供后台复用）
- `TilemapCollision2D`/`TilemapEventZone`/`TilemapObjectSpawner` 生成产物子节点时打 `TilemapDerivedTag`（新增轻量标记类型，用于 `IsDerivedNode`）

---

## 9. 注册与生命周期接线

**注册**（游戏构造函数）：

```csharp
Services.AddService(typeof(ISaveSystemInitializer), new SaveSystemInitializer());
```

`SaveSystemInitializer.Initialize`：创建 `SaveSystem` → `engine.Services.AddService(typeof(ISaveSystem), system)` → `SaveRegistry.ScanAssemblies(各已实现参与者的程序集)` → `engine.Components.Add(new SavePump(engine, system))`。

> ⚠️ **规避 `GameServiceLocator` 已知 bug**（`ScanAssembly` 中 `iface.GetType()` 应为 `iface`）：存档系统一律用原生 `Services.AddService`/`GetService`，不走该路径，也不改动它。

**挂钩点**：`EngineGame.OnLoadContent` 设 `SaveRoot`；`SavePump.Update` 驱动状态机；暂停菜单调 `Save/Load`；加载时 `SceneManager.Change` + 存档覆盖。

**游戏门面**：`SaveSystemExtensions` 提供 `game.Save(slot, meta)` / `game.Load(slot)` / `QuickSave()` / `QuickLoad()` / `GetSaveSystem()`。

---

## 10. 实施阶段（每阶段独立可构建/测试）

| 阶段 | 内容 | 验收 |
| --- | --- | --- |
| 1 | Core 契约 + Save 项目骨架 + `SaveWriter/Reader` 原语 | `dotnet build src/StoneEngine.sln -c Debug` 通过；原语读写往返测试 |
| 2 | `SaveRegistry` + Transform 参与者 + 节点/组件序列化骨架；**`Node(Guid)` 构造** | 3 层节点树 → 序列化 → 反序列化 → 结构/Guid/Transform 一致 |
| 3 | 全组件参与者（Rendering/Physics/Animation/Audio/Particles/Triggers/Script）+ `TilemapDerivedTag` | 各 Demo 场景往返一致性 |
| 4 | 两阶段 Guid 回填 + 引用类型（流式 seek，非内存切片） | Trigger↔Target 互相引用往返正确 |
| 5 | Tilemap 统一存档 + Chunk Manifest + `TilemapSaveBridge` | 大世界改块→存档→重进→通过 ChunkManager 读回 |
| 6 | 异步保存 + 状态机 + `SavePump` | 保存期间主线程 FPS ≥ 55；状态流转正确 |
| 7 | 多槽位 + 元数据 + 缩略图 + `SaveLoadDemoScene` | 3 槽位独立存取；缩略图正确；`EnumerateSlots` 正确 |
| 8 | 版本迁移管道 + 文档 | 手工构造 v0 存档 → 迁移 → 加载成功 |


### 验证计划

- **扩展 `TilemapChunkStressTestScene` 的 F8**：写标记 → 整存档 `Save(0)` → `Load(0)` → 校验标记存在 + 玩家位置恢复 + 块数一致；保留原自检为 F7。
- **新增 `SaveLoadDemoScene`**：F5 保存 / F9 读取 / 方向键选槽 / 显示缩略图列表。
- **性能基线**（对齐既有 60FPS + managed memory <250MB）：保存期间平均帧耗时 < 20ms；快照单帧 CPU 增量 < 4ms；进程工作集 < 250MB。

---

## 11. 风险与边界

| 风险 | 对策 |
| --- | --- |
| **对象池 `IPoolable`**：池复用节点的 Guid 会重复 | 加载**不从池租用**（直接 new）；文档约定"需存档的节点禁用池化" |
| `[RequiredComponent]`/`[UniqueComponent]` 重复添加 | 加载时先 `GetComponent(type)` 取已有的复用（Transform 等），不重复 new；按 `SaveOrder` 挂载 |
| 物理"双真相源"（Body vs Transform） | `OnLoad` 顺序：Position → Rotation → 速度 → BodyType；Transform(0) 早于 RigidBody2D(10)；首帧 Step 前 `SyncNodeToBody` 已有逻辑 |
| 遍历期安全 | 加载不在遍历期（`SceneManager` 切换阶段），`AddChild` 直接执行；加载期间暂停 Update |
| 资源无 GUID，重命名后失效 | 缺失资源记 `ctx.Warnings`，字段置 null，不抛异常 |
| 派生节点重复 | `TilemapDerivedTag` 标记 + `IsDerivedNode` 过滤 + 加载后由 Tilemap 按块重建 |
| 大世界快照内存峰值 | 分帧快照 + 后台写完立即释放 + 低分辨率缩略图 |
| 并发保存/加载 | `IsBusy` 门禁；提供 `Cancel()`（仅 Snapshotting 阶段） |
| 流式未加载块 | 未修改则不落 `.chunk`，加载后从源还原；前提是进入场景时就设 saveDirectory |


---

## 12. 改动文件清单

**新增（Core）**：`ISaveWriter.cs`、`ISaveReader.cs`、`ISaveParticipant.cs`、`SaveContext.cs`、`ISaveSystem.cs`、`ISaveSystemInitializer.cs`、`SaveMetadata.cs`、`SavePhase.cs`、`ISaveMigration.cs`

**新增（Save 模块）**：§2.1 全部文件

**新增（各模块参与者）**：`StoneEngine/Components/TransformSaveParticipant.cs` 等；`StoneEngine.Rendering/Save/*.cs`；`StoneEngine.Tilemap/Save/*.cs`；`StoneEngine.Physics/Save/*.cs`；`StoneEngine.Animation/Save/*.cs`；`StoneEngine.Audio/Save/*.cs`；`StoneEngine.Particles/Save/*.cs`；`StoneEngine.Triggers/Save/*.cs`；`StoneEngine.Script/Save/ScriptBridgeSaveParticipant.cs`

**修改**：

- `src/StoneEngine/Nodes/Node.cs` —— 新增 `protected Node(Guid guid)` 构造（**唯一核心改动**）
- `src/StoneEngine.Tilemap/Chunking/ChunkManager.cs` —— `EnumerateDirtyChunks()` / `BuildChunkBytes()`
- `src/StoneEngine.Tilemap/Functional/*.cs` —— 产物节点打 `TilemapDerivedTag`
- `src/StoneEngine.sln`、`README.md`、`docs/CodeWiki/README.md`
- `templates/EngineFunctionTestProject/2d-windows-dx11/Demo.cs` —— 注册 `SaveSystemInitializer`
- `templates/EngineFunctionTestProject/2d-windows-dx11/TilemapChunkStressTestScene.cs` —— F7/F8 往返自检

**新增文档**：`docs/CodeWiki/13-save-system.md`