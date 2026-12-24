# 13. 存档系统（StoneEngine.Save）

> 本文档描述引擎层存档框架的**格式规范**与**组件接入指南**。框架定位：`StoneEngine.Save`
> 只做"编排"，序列化知识分散在各模块 —— 任意组件/节点/模块实现一个接口即自动参与存档，
> 无需修改任何基类或 Save 模块。

- 模块：`src/Engine/StoneEngine.Save/`
- 契约：`src/Engine/StoneEngine.Core/`（`ISaveWriter/ISaveReader/ISaveParticipant/SaveContext/ISaveSystem/ISaveMigration/...`）
- 契约速查：[CoreAPI：存档契约](../CoreAPI/02-contracts.md#6-存档契约)
- 文件主格式：二进制（`world.sav`），元数据/缩略图为 JSON/PNG sidecar
- 验证工具：`tools/StoneEngine.Scaffold verify-save`（无需图形设备，CI 回归）

---

## 1. 顶层设计：一条主线 + 三条铁律

**主线**：Save 模块不感知任何具体组件。参与者（`ISaveParticipant`）在各模块内实现，
由注册表发现；未来新模块（含 AI）实现接口即获得存档能力。

**三条铁律**：

1. **二进制为主，JSON 仅用于槽位元数据/缩略图 sidecar**。
2. **不序列化派生数据**：瓦片碰撞体、粒子缓冲、物理闭包队列、活动 Tween、瞬态 contact
   均不写入；加载后由源数据重建。
3. **加载两阶段**：先建实体（骨架复用）→ 再回填 Guid 引用。

---

## 2. 工程结构

```
src/Engine/StoneEngine.Save/
├── SaveFormat.cs                 # Magic / 全局版本 / Flags / 文件布局常量
├── SaveWriter.cs / SaveReader.cs # ISaveWriter / ISaveReader 的 BinaryWriter/Reader 实现
├── SaveRegistry.cs               # 类型键 ↔ TypeId 双向映射 + 参与者按运行时类型解析
├── SaveParticipantAttribute.cs   # [SaveParticipant]（可选，供游戏标记自定义类型）
├── SaveSystem.cs                 # 编排实现（异步三阶段 + 加载 + 迁移入口）
├── SaveSystemInitializer.cs      # 模块入口：注册 + 泵 + 渲染钩子
├── SaveMigrationPipeline.cs      # 版本迁移管道（逐级 +1）
├── TilemapSaveBridge.cs          # Tilemap 覆盖块进出 world.sav
├── Async/SavePump.cs             # GameComponent：主线程每帧推进状态机
├── Snapshot/                     # 纯托管 POCO 快照（跨线程安全）
├── Serialization/                # 快照→world.sav；world.sav→读取模型；流式子流
└── Slots/                        # 槽位管理 + 元数据 JSON + 缩略图
```

依赖：`StoneEngine.Save` 直接引用 Core / StoneEngine / Tilemap / Rendering / Resources
（最上层编排模块）；各模块参与者由属性扫描/静态清单发现，Save 不反向引用它们。

---

## 3. 快速开始（游戏侧接线）

```csharp
public class MyGame : EngineGame
{
    public MyGame()
    {
        // 1) 注册初始化器（EngineGame.InitializeComponents 消费）
        Services.AddService(typeof(ISaveSystemInitializer), new SaveSystemInitializer());
        // 2) （可选）挂载点：设置 SaveRoot、游玩时长/游戏版本提供者
    }
}
```

> ⚠️ **规避 `GameServiceLocator` 已知 bug**（`ScanAssembly` 中 `iface.GetType()` 应为
> `iface`）：存档系统一律用原生 `Services.AddService`/`GetService`，不走该路径。

游戏门面扩展（`EngineGameSaveExtensions`）：

```csharp
ISaveSystem? sys = game.GetSaveSystem();
game.Save(0, metadata);          // 异步提交（分帧采集 → 后台写出 → 收尾）
game.Load(0);                    // 骨架覆盖式读档
game.QuickSave();  game.QuickLoad();   // 槽位 -1
game.EnumerateSaveSlots();       // IReadOnlyList<SaveSlotInfo>
game.QuerySaveStatus();          // SaveJobStatus
```

`SaveSystemInitializer.Initialize` 完成：构造 `SaveSystem` + `SaveRegistry` →
注册内置参与者（Transform）与各模块参与者清单 → 设派生节点过滤器 →
`engine.Services.AddService(typeof(ISaveSystem), system)` →
`SavePump` 接入引擎循环 → `Rendering` 事件接缩略图抓取（必须在 **Draw 之后**读后备缓冲）。

---

## 4. 槽位目录布局

```
<SavesRoot>/Slot3/               # -1 = quicksave/
├── slot.meta.json               # 元数据（JSON，可读）
├── thumbnail.png                # 缩略图（320×180 默认）
├── world.sav                    # 主存档（二进制，自包含 Tilemap 覆盖块）
└── chunks/                      # Tilemap 覆盖块工作副本（流式卸载/重载读取）
```

- `SaveRoot` 默认 `<RunningDirectory>/Saves`；由 `SaveSystem.SaveRoot` 覆盖。
- 槽位生命周期：`EnumerateSlots()` / `GetSlot(index)` / `DeleteSlot(index)`。

---

## 5. `world.sav` 二进制布局（小端）

```
[0]   Global Header（32 字节）
       byte[4] 'S','S','A','V'
       byte    Version              ← 迁移管道的输入（当前 = SaveFormat.Version）
       byte    Flags（bit1 子场景 / bit2 Tilemap 段）
       byte[2] Reserved
       int     CreatedUnixTime
       long    PlayTimeTicks
       ushort  SceneSectionCount
       ushort  TypeTableCount
       byte[12] Reserved
[32]  Metadata Section   int jsonLen + UTF8(json)
[..]  Type Table         逐条 string TypeKey（数组下标 == TypeId）
[..]  Guid Ref Table     ushort 数量 + 逐条 byte[16]
[..]  Scene Sections     逐场景：全名/名/Id/TimeScale/UnloadPolicy/实体数 + EntityRecord[]
       EntityRecord: Guid, Id, Name, Enabled, TimeScale, TimeScaleMode, UpdateOrder,
                     ParentGuid, NodeTypeFullName, SiblingIndex, ComponentCount,
                     ComponentRecord[]
         ComponentRecord: ushort TypeId + int PayloadLength + byte[PayloadLength]
[..]  Chunk Manifest     覆盖块清单（Flags.bit2 时存在）
[..]  Footer             'E','N','D','!' + uint32 CRC32（小端；覆盖文件尾之前的全部字节）
```

> **完整性校验（2026-12-15 启用）**：写出时由 `Crc32WriteStream` 边写边算正文 CRC32 并写入文件尾；
> 读取时 `SaveFileReader.VerifyFooter` 校验文件长度/魔数，并对 CRC≠0 的新档重算比对（不匹配抛
> `InvalidDataException`）。**旧档兼容**：占位 CRC=0（含手造迁移测试档）视为未保护旧档，跳过 CRC 比对。
> 读取代价为一次顺序回读（仅可寻址流；CRC=0 旧档不重算）。

**版本兼容核心**：ComponentRecord 用 `TypeId + 定长 Payload`，读取器读到未知 TypeId
可整段跳过；参与者负载建议首字节写 **LocalVersion**，便于单组件独立演进。

**两种读取模式**（`SaveFileReader`）：

| 模式 | 用途 | 内存 |
|---|---|---|
| `Read(path/stream)` | 缓冲模式，负载拷入内存 | 文档、诊断、枚举 Guid |
| `Open(path)` | **流式模式**，只记偏移按需 seek | **加载路径必须用它**（内存与存档大小解耦）|

---

## 6. 组件接入指南（核心）

### 6.1 实现参与者

任何想参与存档的组件/节点/模块系统，实现 `ISaveParticipant`（必要时再实现
`ISaveTargetProvider` 声明被存对象类型）：

```csharp
using StoneEngine.Core;

public sealed class WeaponSaveParticipant : ISaveParticipant, ISaveTargetProvider
{
    public string SaveTypeKey => "Game.Weapon";   // ★ 稳定键：发布后不得改名
    public int SaveOrder => 50;                    // 小者先写；Transform=0，依赖项优先
    public Type TargetType => typeof(Weapon);      // 被存档对象类型（供注册表关联）

    public void OnSave(object target, ISaveWriter w, SaveContext ctx)
    {
        var weapon = (Weapon)target;
        w.Write((byte)1);                          // ★ LocalVersion 前导
        w.Write(weapon.Name);
        w.Write(weapon.Damage);
        w.WriteGuidRef(weapon.Owner?.Guid ?? Guid.Empty);   // 跨对象引用走引用表
    }

    public void OnLoad(object target, ISaveReader r, SaveContext ctx)
    {
        var weapon = (Weapon)target;
        r.ReadByte();                              // 跳过 LocalVersion（可按版本分支）
        weapon.Name = r.ReadString();
        weapon.Damage = r.ReadInt32();
        Guid owner = r.ReadGuidRef();              // 两阶段回填后取真实节点
        ctx.DeferBackpatch("Weapon.Owner", _ =>
        {
            weapon.Owner = ctx.ResolveNode(owner) as Character;
            if (weapon.Owner == null) ctx.WarnUnresolvedRef("Weapon.Owner", owner);
        });
    }
}
```

### 6.2 注册

| 方式 | 说明 |
|---|---|
| `registry.Register(participant)` | 显式注册（推荐，顺序可控） |
| `registry.ScanAssemblies(asm)` | 自动发现：公开无参构造 + 实现接口且经 `ISaveTargetProvider` 声明目标类型 |
| 模块静态清单 | 模块不能反向引用 Save → `XxxSaveRegistration.CreateParticipants()` 只 new 实例，由 `SaveSystemInitializer.RegisterAll` 汇总 |

### 6.3 序列化原语

`ISaveWriter`：`Write(bool/byte/short/int/long/float/double/string)`、
`WriteVector2/3/Quaternion/Color/Rectangle`、`WriteGuid`（16 字节）、
`WriteGuidRef`（引用表 ushort 索引）、`WriteGuidRefOrEmpty`（0xFFFF = null）、
`WriteRaw`、`BeginRecord/EndRecord`（定长记录，前向兼容）。

`ISaveReader` 对应读取（注意方法名为 `ReadFloat/ReadBool/ReadInt32/...`，无
`ReadSingle/ReadBoolean`），另有 `TryBeginRecord/RecordRemaining/SkipRecordRemainder`
实现**未知尾部字段可跳过**。

### 6.4 两阶段回填（跨对象引用）

`SaveContext` 三阶段：`Capturing`（采集）→ `Applying`（应用自包含字段）→
`Backpatching`（回填引用）。参与者只写"自包含字段 + 引用 Guid"，跨对象引用一律：

1. `OnSave` 记 `WriteGuidRef`；
2. `OnLoad` 读 Guid → `ctx.DeferBackpatch(...)` 登记回调；
3. Phase B 全部实体就绪后统一执行，`ctx.ResolveNode(guid)` 拿到重建后的节点。

失败不抛异常：`ctx.WarnUnresolvedRef(...)` 入 `ctx.Warnings`，由
`SaveSystem.LastLoadWarnings` 暴露给 UI/调试。

### 6.5 各模块参与者字段清单（速查）

| 组件 | SaveTypeKey | 持久化内容 | 不存 |
|---|---|---|---|
| Transform | `Core.Transform` | Position/Rotation/Scale | — |
| Sprite/Text/Camera2D/各 Light | `Rendering.*` | 渲染配置与显示状态 | 纹理引用 |
| RigidBody2D / 各 Collider2D | `Physics.*` | BodyType/Offset/速度/阻尼/形状参数/层级 | **Body/Fixture**（物理世界懒重建）|
| Animator/StateMachine | `Animation.*` | 当前剪辑/状态名 + 进度 | Clips/状态图 |
| AudioSource | `Audio.AudioSource` | ClipName/Category/音量/3D 参数 | `_pendingPlayOnStart` |
| ParticleSystem | `Particles.ParticleSystem` | 发射器配置 | particle buffers |
| Trigger/TriggerTarget | `Triggers.*` | 区域参数 + 目标引用 | 瞬态 contact |

> **画布不在运行时快照里**：`Canvas` 已从组件改为 `CanvasNode` 绑定的绘制表面，不是 `IComponent`，
> 快照采集（`SceneCapture` 只遍历 `node.Components`）不会命中它，`Rendering.Canvas` 参与者已移除。
> 画布配置（画布空间 / 烘焙尺寸 / 图层 / 排序 / 深度 / 可见）是节点属性，随 `.scene.json` 的
> `node.properties` 持久化 —— 与 `TileMap.MapAssetName` 等节点属性同一口径（作者期数据，不进二进制快照）。

约定：先写 LocalVersion，值变更时做组件级迁移（见 §8）。

---

## 7. 异步保存（三阶段流水线）

| 阶段 | 线程 | 内容 |
|---|---|---|
| Snapshotting | **主线程分帧** | `SceneCapture.Step(MaxEntitiesPerFrame=512)` 把运行时状态拷成纯托管 POCO；完成后采集 Tilemap 覆盖块；类型表冻结（`KeysById`）|
| Writing | **后台** `Task.Run` | 只读快照 → `world.sav.tmp`；主线程仅一次 `IsCompleted` 检查 |
| Finalizing | **主线程** | `File.Replace(tmp, save, null)` 原子替换 → 缩略图（Draw 后）→ 写 `slot.meta.json` → `SaveCompleted` |

- `Save()` 立即返回；要同步结果用 `SaveBlocking(slot, meta, timeoutMs)`（测试/退出保存）。
- 状态机 `Idle → Snapshotting → Writing → Finalizing → Completed`，异常 → `Faulted`；
  `IsBusy` 作并发门禁（保存中禁再存/禁加载）。
- **线程安全（硬性）**：后台线程禁止访问任何 Node/Component/GPU 资源/ResourceManager/
  ChunkManager/注册表 —— 只读快照 POCO。

---

## 8. 版本迁移（Stage 8）

### 8.1 模型

- 全局版本 `SaveFormat.Version`（当前 1）。`world.sav` 头字节即版本。
- 迁移作用于**读出的托管模型**（`SaveFileReader`）而非磁盘文件；磁盘旧档**不被修改**，
  加载成功后再次存档即自然落盘升级。
- 迁移**逐级 +1**：v0→v1→v2…，中间缺级 → `InvalidDataException`（加载优雅失败）。

### 8.2 实现迁移

```csharp
public sealed class MigrateV0ToV1 : ISaveMigration
{
    public int FromVersion => 0;
    public int ToVersion => 1;

    public void Migrate(ISaveMigrationContext ctx)
    {
        // 负载整体改写（长度可变；oldKey 是**迁移前**的键）
        int n = ctx.RewriteComponentPayloads("Game.Weapon",
            old => old.Length switch
            {
                4 => old.Concat(new byte[] { 0 }).ToArray(),   // v0 无 LocalVersion → 补
                _ => null                                       // null = 原样保留
            });
        // 类型键改名（参与者 SaveTypeKey 变更时）
        ctx.RenameTypeKey("Game.WeaponOld", "Game.Weapon");
        // 元数据修补
        ctx.MetadataJson = ctx.MetadataJson.Replace("\"v\":0", "\"v\":1");
    }
}
```

注册：`system.RegisterMigration(new MigrateV0ToV1());`（后注册覆盖同起点迁移）。
管道自动完成 `read.Version` 推进，Loader 侧零改动。

### 8.3 迁移期间的读取模型细节

- 首次改写组件负载时，读取器自动从**流式晋升为缓冲**（`PromoteToBuffered`）——迁移只发生
  在旧档上，属一次性成本；当前版本存档保持流式加载不受影响。
- 迁移告警（如"已迁移 v0 → v1"）进 `LastLoadWarnings`；失败信息进 `LastError`。
- 自检：`verify-save` 阶段 8 手工构造 v0 旧档 → 注册 v0→v1 迁移 → `Load` → 断言
  负载被改写、告警入列、**磁盘旧档字节未变**；再以未注册迁移的干净系统加载同一档 →
  断言优雅失败（组件状态不被污染）。

---

## 9. Tilemap × 存档

- **时序铁律**：进入场景时（不是保存时）就 `tileMap.SetSaveDirectory(system.GetSlotChunksDirectory(slot))`
  ——否则游玩期间的脏块卸载不会落盘。
- `CaptureOverrides()`（磁盘 ∪ 内存脏块，内存优先）在快照收尾收进 world.sav →
  **每个存档槽的地图状态自包含、可复现**（不依赖目录残留）。
- `ApplyChunks(read, scene, chunksDir)` 在加载时把清单写回槽位目录 + 应用到网格；
  流式未加载块由 `LoadChunkInternal` 的"覆盖块 > 源 > 零填充"优先级天然恢复。
- 诊断 API：`system.ReadSavedChunkManifest(slot)`、`system.ReadSavedEntityGuids(slot)`。

---

## 10. 已知边界与约定

- **骨架稳定身份**：跨进程读档靠 `Scene.SkeletonGuid(key)` / 稳定 Guid 对齐；随机 Guid 的
  节点会在读档后变成"游离副本"（优先级症状：玩家位置不恢复）。需存档的节点**禁用对象池**。
- **Component 复用**：加载时先 `node.GetComponent(type)` 找已存在组件（Transform 等
  `[UniqueComponent]`）复用，不重复 new；按 `SaveOrder` 挂载。
- **加载不做派生节点重建**：Tilemap 派生产物（碰撞体/事件区/生成物）由 Tilemap 按块重建，
  由 `DerivedNodeTag.IsDerived` 过滤不入档。
- **删除"存档里没有"的节点**是不支持的：Load 是覆盖语义，`AddChild` 不执行删除；
  验证"未写入"请查 `ReadSavedEntityGuids(slot)`，勿查内存。
