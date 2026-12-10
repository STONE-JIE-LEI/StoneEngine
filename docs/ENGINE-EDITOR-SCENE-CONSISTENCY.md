# StoneEngine：引擎 ↔ 编辑器 场景交互一致性审查

> 2026-12-08 审查基线：P0/P1/P2/P3（标签、模板、引用）落地后的实际源码。
> 目的：把"所有场景相关的编辑器/运行时交互"分类梳理，标出前提、易错环节、当前实现判断与一致性要点。
> 结论先行：**绝大多数不一致都来自同一个根**——"同一份数据被两条不同的装载/保存/装配路径处理，而两条路径各自写死了一份策略"。

---

## 0. 术语与总原则

- **装配期**：按组合图把所有 enabled 场景构建为 `Scene` 实例（`SceneGraphAssembler`）。
- **运行期**：`SceneManager` 只持一棵根场景树，切换靠 `Change`（根）或 `AddSubScene/RemoveSubScene`（槽）。
- **文档态/磁盘态**：内存恒展开（模板/引用已实例化），磁盘恒折叠（只留标记 + 覆盖）。

十条原则（后续每节引用的编号）：

| # | 原则 |
|---|---|
| P1 | **单一装载真源**：任何进程（编辑器 / Player / Scaffold / 无头构建）都必须走同一个 bootstrap（注册表、转换器、模板源、引用展开）。 |
| P2 | **单一保存真源**：磁盘形态只在 `SaveToFile` 产生（克隆 → 引用折叠 → 模板折叠）；其它任何路径序列化都是"内存态"，不得落盘。 |
| P3 | **装配期与运行期分离**：常驻内容用 `SubScenes`；按需内容必须走"槽"（LevelSlot），禁止"先全装配再启用/禁用"。 |
| P4 | **编辑器不得改写内容来方便自己**：编辑器专属状态（视图相机、预览关、展开标记）必须可剥离，不能落进文档。 |
| P5 | **失败必须显式**：缺失/解析失败 → 占位 + 告警 + 可回滚；禁止静默回退到另一条语义不同的路径。 |
| P6 | **跨进程真相在磁盘**：编辑器内存态只能在同进程内共享；F5/F6/打包一律以磁盘快照为准。 |
| P7 | **写盘原子化**：临时文件 + 原子替换；外部改动必须能被发现（戳），不能静默覆盖。 |
| P8 | **依赖可追踪**：运行时需要的任何资产都必须进 Preflight 引用集，否则会被裁剪。 |
| P9 | **编辑器与运行时同构校验**：同一文档在两边装配结果必须可逐项比对（节点数/组件/清屏色/相机）。 |
| P10 | **每类交互都有自动化断言**：只靠手测的交互等于没验证。 |

---

## 1. 场景身份与文件 IO

**前提**：场景 = 文件（`.scene.json`）+ 文档 Guid；编辑器按规范化绝对路径去重；运行时以入口场景文件为根。

| 易错环节 | 现状 | 一致性要点 |
|---|---|---|
| 同一文件被开两次 | 同路径标签去重；子场景用"共享视图"而不是第二份文档（§C） | 去重键必须是规范化绝对路径；共享视图必须 `IsSharedSubSceneTab` 标记，禁止再出现"两份文档" |
| 外部修改场景文件 | **无戳检测**（只有模板有 `TemplateStamps`） | 把戳机制提升到所有 `.scene.json`：激活标签比对 → 脏则提示、净则重载 |
| 写盘崩溃/半写 | `File.WriteAllText` 直接写 | 临时文件 + `File.Replace`；失败保留旧文件 |
| 路径穿越 | 子场景路径允许 `..`；模板源已限制在 Content 内 | 打包产物必须限制在输出根内（`IsUnderRoot` 已有，需统一用于所有资产路径） |
| 文件被删/改名 | 标签有 `Missing` 态；运行期根场景缺失直接失败 | 策略显式化：编辑器占位、运行时失败（已如此），但**F6 会回退内存克隆**（见 §F） |

---

## 2. 静态组合场景（`SubScenes`）

**前提**：`SubScenes` = 常驻组合；`Order` 决定装配顺序；`Enabled` 只影响装配期是否纳入；清屏色沿"最深显式值"继承。

| 易错环节 | 现状 | 一致性要点 |
|---|---|---|
| 编辑器"顺手"给根场景补相机节点 | `LoadTabFromDisk` / 新建场景都会 `EnsureMainCameraNode(doc)` **写进文档** | 违反 P4：应改为"视图相机"，文档不因打开而改变；否则一个本无相机的关卡被打开一次就多出 `MainCameraNode` 并被保存 |
| 禁用子场景 | 编辑器与运行时同用 `SceneGraphAssembler`，装配期一致跳过 | 保持单一装配器；但"禁用"不得被当作运行期切换手段（用户已否决，P3） |
| 缺失子场景 | 编辑器占位 + 告警；运行时装配器跳过并告警 | 两端告警文案/计数需可核对（P9） |
| 同文件两处引用 = 两实例 | 引擎强制一场景一父；装载器复制文本 | 文档中明确"引用 ≠ 复用实例"；编辑器需提示"该文件已在其它组合中" |
| 清屏色/后处理链 | 运行时有链式继承；编辑器预览同一链 | 编辑器与 Player 必须共用同一解析函数（避免两处实现漂移） |
| 编辑器装配相机 | `EditorScene` 只在"编辑器根"声明自由相机 | **共享子场景视图根现在也创建编辑相机**（§C），需保证只影响编辑器、不写文档、不参与 Player |

---

## 3. 标签 / 多视图（P0/P2 落地后）

**前提**：一个标签 = 一个 `SceneWorkspace`（或共享视图）；撤销栈按标签；`Workspace/SelectedNodeGuid/Commands` 转发活动标签。

| 易错环节 | 现状 | 一致性要点 |
|---|---|---|
| 同一文件出现两份文档 | 去重 + 共享视图（同一 `SceneWorkspace`） | 禁止任何"独立打开"再引入第二实例；若要支持，必须先设计合并/冲突策略 |
| 共享视图的视图范围 | 新增 `ViewRoot`：只装配该子场景子树；层级/场景面板/状态栏同步收窄 | 快速路径必须以"视图根相同"为条件；否则会残留上一视图（已修） |
| 保存与脏标记 | `SaveAllScenes` 按工作区去重；共享标签不重复保存 | 关闭确认/未保存统计按工作区聚合（已修） |
| 关闭顺序 | 关拥有者会连带关闭共享视图；"关闭其它/右侧"保护同工作区 | 任何新增关闭入口都必须走 `CloseTab`，不得直接 `_tabs.Remove` |
| 活动子场景/相机 | 每标签存 `TabViewState`；共享视图快速路径按 `ActiveScenePathLabel` 恢复 | 视图状态的键必须用**路径面包屑**而非下标（结构重建后下标会漂） |
| 标签会话持久化 | 共享视图不持久化 | 重开工程只恢复拥有者；若要恢复视图需记录"视图根路径 + 相机" |

---

## 4. 模板实例（`.sntpl`）

**前提**：磁盘折叠（只留根 + 覆盖 + 附件）；内存展开；模板是唯一事实源；派生 Id = MD5(实例根, 模板节点)。

| 易错环节 | 现状 | 一致性要点 |
|---|---|---|
| 资产白名单 | `AssetImporter` 曾漏 `.sntpl`（已修） | P1：扩展名/类型/扫描三处应来自**同一张表**，不能三处各写一份 |
| 构建时模板源 | `PlayBuildService` 曾未设置（已修） | P1：构建/预览/编辑器共用一个 `SceneRuntimeBootstrap` |
| 模板内含引用节点 | **保存时只检查模板嵌套，未检查引用**（`ClearTemplateMarkers` 不清 `Reference*`）| 实锤缺陷：从含引用克隆的子树存模板，会把引用标记烘进模板；实例化后这些节点被当成引用根。必须"保存拒绝 或 烘平后剥离引用标记" |
| 模板目标本身是引用实例 | 候选列表过滤，但手写文件可绕过 | 装载侧判定"目标子树含引用/模板实例"即非法（引用侧已做；模板侧需补） |
| 外部改模板 | 编辑期有戳；运行期从磁盘/资源读 | 关卡/模板/场景三类资产的戳策略统一 |
| 派生 Id | 稳定；引用根沿用持久化 Guid | 任何新克隆机制都不得改用"新 Guid"（会破坏存档引用） |

---

## 5. 跨场景节点引用（§21）

**前提**：只引用直接父场景；装载时克隆整子树进子场景；覆盖/临时子节点只存子场景；父节点删除 → 引用自动移除。

| 易错环节 | 现状 | 一致性要点 |
|---|---|---|
| 父场景在编辑器里被改后，子场景的克隆仍是旧的 | **展开只在装载时发生**；同一工作区内改父文档不会刷新子文档的引用克隆 | 重大一致性缺口：父文档修改后应对"持有指向它的引用的子文档"标脏并重新展开（或在切到子视图时重建）；否则编辑器所见 ≠ 保存后重载所见 |
| 父节点删除 | 有引用清单确认 + 自动移除 + 撤销顺序 | 只扫**当前工作区**；同一父文档被其它组合引用时，那些组合下次装载才自动移除（需在文档说明或补全扫描） |
| 引用克隆运行脚本 | 每个场景各自一份克隆 → 同一脚本在父场景与子场景各跑一次 | 这是语义（用户要求），但必须在脚本文档中警示；避免"以为只跑一次" |
| 嵌套 | 装载侧拒绝（含引用/模板） | 编辑器候选过滤 + 装载侧判定必须共用同一函数，避免两处规则漂移 |
| 临时子节点 | `EngineCollection` 只存子场景追加的节点；折叠幂等 | 临时子节点内部的引用/模板需递归校验；折叠顺序（先引用后模板）不可颠倒 |

---

## 6. 运行预览（F6）与独立运行（F5）

**前提**：两者都以**磁盘快照**为源；F6 进程内、F5 独立进程；运行期禁止写盘。

| 易错环节 | 现状 | 一致性要点 |
|---|---|---|
| 静默保存 | `TryFlushForPreview` / `PrepareForRunSnapshot` 直接 `SaveAllScenes()`，**无提示** | 违反"用户以为按 F6 只是看看"的直觉；应至少一次提示"预览会保存"，或提供"预览用内存快照"开关 |
| F6 的回退路径 | 有缺失/未落盘文件时，F6 回退 `CloneGraph(内存)`；F5 直接报错 | 违反 P5/P6：两条路径语义不同；要么 F6 也失败并说明，要么 F5 也支持内存快照（不推荐） |
| 预览对象 | F6 = **当前标签**的根；F5 = **工程入口场景** | 界面必须显式标注"预览：当前标签《X》（≠ 工程入口）"，避免误判 |
| 多标签保存副作用 | F6 保存**所有标签**（按工作区去重） | 与上条一致：提示一次即可；但文档需注明 |
| 运行期状态回滚 | 运行期改的是 live 节点；停止后 `ReloadScene` 从文档重建 | 必须保证运行期绝不写文档（已有 `SetPlayWriteBlock` 闸门），并覆盖新入口（LevelSlot 切关也不能写） |
| 引擎全局状态 | 预览会临时改 EngineSettings/ShaderLibrary | 停止时必须完整还原（建议做成 `using` 作用域，而不是成对调用） |

---

## 7. 资产、打包与依赖闭包

**前提**：`assets.json` 为运行时清单；`AssetImporter` 白名单决定扫描；`BuildPreflight` 决定错误与引用集；依赖图决定裁剪。

| 易错环节 | 现状 | 一致性要点 |
|---|---|---|
| 白名单/分类/类型三处漂移 | `.sntpl` 事故（分类有、白名单无） | 合并为单一注册表 `AssetKindRegistry`：扩展名 → kind → 运行时类型 → 扫描开关 |
| 预检漏登记 | 模板曾漏（已修）；引用无需资产；**关卡目录（未来）会再犯** | P8：新增任何"运行时按名加载"的东西，都必须同时改 Preflight + 依赖图 + 白名单 |
| 预检的模板源 | 曾未设置（已修） | P1：Preflight 内自带 bootstrap，不依赖调用方 |
| 裁剪掉运行时必需资产 | `UnreferencedAssets` 仅提示；依赖图按引用闭包 | 关卡/模板的"按需"资产必须进引用闭包；建议预检输出"裁剪 dry-run 清单"供核对 |
| 资产类型不一致 | 模板 = `string`；画布 = `byte[]` | 类型由注册表单点定义；Player 端加载器按同一表校验 |

---

## 8. 脚本与生命周期

**前提**：脚本层双层接口；热重载；`ScriptBehaviour` 每实例；编辑器进程内也加载脚本程序集。

| 易错环节 | 现状 | 一致性要点 |
|---|---|---|
| 克隆/引用的脚本重复执行 | 每个场景各一份实例，脚本按场景跑 | 语义正确但要写进文档；调试面板应能按场景分组显示脚本实例 |
| 编辑器的热重载与多标签 | 热重载替换脚本实例；标签只持文档 | 不得用脚本实例承载"设计态数据"（否则切标签/重载丢失） |
| `EventCallback` 绑定 | 反射白名单 + 组件来源 | 编辑器与 Player 必须共用同一反射枚举（P9） |
| 编辑器把 Play 场景与编辑场景混用 | F6 用 `_playBuild` 独立装配 | 任何新功能（关卡槽）不得直接改编辑场景实例 |

---

## 9. 相机 / 时间 / 物理 / 后处理（场景级状态）

**前提**：主相机由 `Scene.DeclaresMainCamera` 选举；编辑器视口相机独立；`UsePhysics`/`TimeScale` 按场景；清屏色链继承。

| 易错环节 | 现状 | 一致性要点 |
|---|---|---|
| 编辑器相机污染场景相机 | 编辑器根场景声明自由相机；文档不写相机节点（除非 §2 的补相机） | 编辑器相机必须带 `EditorOnly` 语义；不得参与玩家场景的相机选举 |
| 子场景声明主相机 | 装配器默认只让根声明；编辑器 `EditorScene` 子场景一律 false | 运行期若关卡槽引入"关卡自带相机"，必须由槽显式声明优先级，不能让两个 100000 打架 |
| 冻结/等待状态 | 运行期瞬时状态；编辑器重建会重置 | 不得持久化；预览停止后必须回到 Active |
| 时间缩放 | 文档字段 + 运行期覆盖 | 编辑器改的是文档；预览改的是运行态；两条路径要分开记录 |
| 后处理/清屏色 | 工程级 + 场景覆盖 | 编辑器预览必须应用与 Player 相同的链（同一 applier） |

---

## 10. 撤销 / 重做与文档替换

**前提**：`DocSnapshotCommand` 保存整文档快照；每标签独立撤销栈；应用快照 = 换文档 + 重建。

| 易错环节 | 现状 | 一致性要点 |
|---|---|---|
| 结构改动不标脏 | 曾有 8 处结构命令漏标脏（已修：`PushStructuralCommand`） | 所有结构命令必须走统一入口；新增命令不得直接 `Commands.Push` |
| 跨文档命令（引用移除） | 用"先压子场景命令、再压父命令"保证撤销顺序 | 更好的做法是 `CompositeCommand` 持有多个文档快照；当前顺序法已可用，但要求"必须先子后父"不可颠倒 |
| 快照替换丢运行时指针 | 模板/引用指针不落盘，`SetDocument` 时重建（已修） | 任何新的 `[JsonIgnore]` 运行时字段，都必须在 `SetDocument`/装载处重建 |
| 结构重建清空撤销栈 | `ApplySceneStructureChange` 会 `Commands.Clear()` | 文档化；或把"结构变更"也纳入命令系统（长期） |

---

## 11. 失败、并发与安全

| 类别 | 风险 | 现状 | 建议 |
|---|---|---|---|
| 并发写 | F5 构建线程读资产时编辑器保存 → 撕裂读 | 构建用 staging 目录 + 增量复制 | 写盘原子化 + 构建前对引用文件做戳快照，若变化则重试 |
| 外部修改 | 场景被外部工具改 | 无检测 | 统一戳机制（§1） |
| 解析失败 | JSON 损坏 / 版本过高 | 抛异常；标签进 Error 态 | 运行期也应有"可读错误"而不是裸异常 |
| 路径逃逸 | 子场景/资产路径 `..` | 部分有根校验 | 所有资产解析统一 `IsUnderRoot`；打包产物拒绝越界 |
| 恶意/不可信场景 | 场景可引用任意本地路径、脚本可加载程序集 | 无沙箱（用户已决定移除沙箱） | 至少在打包/发布流程中对路径与脚本来源做白名单 |
| 磁盘满/权限 | 保存失败 | `File.WriteAllText` 抛异常 | 失败必须保留旧文件并提示（原子写天然满足） |

---

## 12. 工具链一致性（编辑器 / Player / Scaffold / 无头构建 / ConsoleVerify）

| 事实 | 影响 |
|---|---|
| 三套装载入口各自设置模板源/转换器 | 曾导致 `.sntpl` 在构建期不生效、ConsoleVerify 编译失败、模板脚本 API 陈旧 |
| 断言散落在 3 个自检程序 | 同一语义可能只在一处被覆盖（例如"外部改场景"无人测） |
| 运行时与编辑器各写一份"清屏色/后处理应用" | 出现"编辑器对、Player 不对"的漂移 |

**统一方向**：抽 `SceneRuntimeBootstrap`（注册表 + 序列化转换器 + 模板源 + 引用展开 + 清屏色/后处理应用），编辑器、Player、Scaffold、Preflight 全部调用它；自检用同一 bootstrap 跑真路径。

---

## 13. 改进优先级（按"出事概率 × 修复成本"）

| 优先级 | 项 | 理由 | 预估 |
|---|---|---|---|
| **P0** | 模板保存拒绝/剥离"含引用子树" | 会把引用标记烘进模板，实例化后语义错乱 | 小 |
| **P0** | 父文档改后刷新子场景引用克隆 | 编辑器所见与重载后不一致，直接导致"改了没生效/保存后变了" | 中 |
| **P0** | 关闭/保存/预览三条路径统一"按工作区"语义 | 共享视图引入后的重复保存/重复确认已修，但预览仍需提示 | 小 |
| **P1** | 场景文件外部改动戳 + 原子写 | 静默覆盖是数据丢失级风险 | 中 |
| **P1** | 取消 `EnsureMainCameraNode` 写文档（改视图相机） | 编辑器不得改写内容（P4） | 中 |
| **P1** | `AssetKindRegistry` 单一注册表 | `.sntpl` 事故的根 | 中 |
| **P1** | F6/F5 快照语义统一 + 预览提示 | 两条路径语义不同 | 小 |
| **P2** | LevelSlot / SceneDirector（按需关卡） | 你提的核心需求（P3 原则的落地） | 大 |
| **P2** | 跨文档组合命令 | 撤销顺序约束易被新代码破坏 | 中 |
| **P3** | 安全白名单（路径/脚本来源） | 发布阶段要求 | 中 |

---

## 14. 待拍板的架构选择

1. **关卡槽归属**：引擎核心（推荐，Player 与编辑器共用）还是项目层脚本（实现快、无法在编辑器预览）。
2. **编辑器相机策略**：彻底改为"视图相机不写文档"（推荐）还是保留"根场景补相机节点"。
3. **外部改动检测范围**：只场景文件（推荐）还是场景+资产全量。
4. **PIE 静默保存**：首次提示（推荐）还是改为"预览用内存快照"。
5. **多实例策略**：坚持"一文件一文档"（推荐）还是允许跨工作区两份（需合并语义）。

---

## 附：本次审查中确认的**实锤缺陷**（代码级）

1. `RequestSaveNodeAsTemplate` / `SaveNodeAsTemplate` 只校验模板嵌套，未校验引用 ⇒ 模板可夹带 `ReferenceNodeGuid/ReferenceSourceGuid`；`ClearTemplateMarkers` 也不清引用字段。**（P0）**
2. 引用克隆只在图装载时展开；同一工作区内修改父文档后，子文档中的引用克隆**不会重建**，编辑器显示与保存后重载不一致。**（P0）**
3. 场景文件没有外部改动戳；编辑器会用内存态静默覆盖外部修改。**（P1）**
4. `EnsureMainCameraNode` 在"打开任意根场景"时改写文档（关卡场景会被注入相机并可能被保存）。**（P1）**
5. F6 在文件缺失/未落盘时回退内存克隆，F5 直接失败 —— 同一产品两种语义。**（P1）**
6. 资产扩展名在 `AssetCatalog` / `AssetImporter` / 资产编辑器注册三处重复（`.sntpl` 事故即由此而来）。**（P1）**

---

## 15. 2026-12-08 更新：架构决策已拍板 + P0 两项已修

### 15.1 用户确认的 5 项架构选择（按推荐）

1. **关卡槽归属：引擎核心**（Player 与编辑器共用，可预览）。
2. **编辑器相机：视图相机，不写文档**（后续会取消 `EnsureMainCameraNode` 改写）。
3. **外部改动检测：扩展到场景文件**（与模板戳统一）。
4. **PIE 静默保存：首次提示**（保留"磁盘快照"语义，不做内存预览）。
5. **多实例策略：一文件一文档**（共享视图机制，不引入第二份实例）。

### 15.2 P0 已修（见 §13）

| 项 | 状态 | 断言 |
|---|---|---|
| 模板保存夹带引用 | ✅ 已修（拒收 + 提示） | noderef 5d |
| 父文档改动后引用克隆不刷新 | ✅ 已修（按父场景节点刷新：文档应用/属性写入/结构命令三处） | noderef 5b/5c |

> 修复细节与实测见 `EDITOR-TABS-AND-NODE-TEMPLATES-PLAN.md` §24。
> 顺带修的相邻缺陷见同文件 §23（禁用子场景 + 共享标签编辑的三处根因）。

---

## 16. P1 落地记录（2026-12-08）

| 项 | 实现 | 验证 |
|---|---|---|
| ① 场景外部改动戳 + 原子写 | `SceneTab.SceneFileStamps`（mtime^size，覆盖工作区全部场景）；`RefreshSceneFileStamps`/`DetectSceneExternalChange`：干净 → 激活即重载；脏 → `ExternalChangeDetected`，`SaveAllScenes` **跳过**该标签、`SaveScene` 二次确认（`ExternalConflictSaveOverride` 供自检）。写盘走 `SceneAssetSerializer.WriteAtomically`（同目录临时文件 + `File.Replace`） | `--selfcheck-stamp` **7/7**：干净重载 / 脏冲突不覆盖 / 确认后写盘并清标记 / 无残留临时文件 |
| ② 编辑器不再改写文档来"方便自己" | 删除 `LoadTabFromDisk` 里的 `EnsureMainCameraNode`；取景由 `EditorScene` 视图相机负责（新建场景仍显式生成相机节点） | stamp **5**：打开无相机场景后文档无 `MainCameraNode`，`EditorCamera` 仍存在 |
| ③ 资产种类单一注册表 | 新增 `Data/AssetKindRegistry.cs`：扩展名→种类→运行时类型→清单类型；`AssetCatalog.ClassifyExtension` / `RegisterAll` / `MapType` 与 `AssetImporter.SupportedExtensions` 全部委托 | CV **ASSETREG 4/4**（表一致性、21 个扩展名有分类、`.sntpl` 三处同源 string、Catalog 委托） |
| ④ F6/F5 快照语义统一 + 预览提示 | `TryBuildPreviewGraph`：全部场景必须落盘且可装载，失败**中止并说明**（删除内存克隆回退）；`ConfirmPreviewSave` 每会话首次提示"预览会先保存"（自检无交互视为确认）。自检存档用例改为先绑定临时路径并落盘 | stamp **6/6/7/7**：落盘可预览、缺文件中止并说明 |

结果：`--selfcheck` 114 PASS；tabs/disabled/tpl/noderef 全 PASS；CV **1442 PASS / 0 FAIL**；6 目标 + Scaffold 4 verify 全绿。

> 注：F6 现在与 F5 同源（磁盘快照 + 全量落盘），**未落盘场景会被明确拒绝**，不再"预览能跑、打包跑不了"。

---

## 17. P2 落地：关卡槽（LevelSlot / SceneDirector）2026-12-08

### 17.1 数据

| 项 | 内容 |
|---|---|
| `LevelCatalogAsset`（`.lvlset`） | `Levels[] { Id, ScenePath(相对目录), DisplayName, Default }`；`Find/DefaultLevel/ResolveScenePath/Load/Save` |
| `SceneDocument` | `LevelSlotCatalog`（Content 下资产名，无扩展）+ `LevelSlotDefault`；**不写进 `SubScenes`** |
| 资产注册 | `AssetKind.LevelCatalog` + `AssetKindRegistry` 注册 `.lvlset`（string），预检/清单可识别 |

### 17.2 运行期 `SceneDirector`（引擎 `StoneEngine.SceneAssets`）

- 状态机 `Idle→Unmounting→Loading→Mounting→Active/Failed`；`RequestLevel(id)` = 卸载旧关 → 装载关卡文档 → 单文档装配 → `slotScene.AddSubScene`。
- 关卡场景**不声明主相机**（`SceneAssetScene(declaresMainCamera:false, isRootScene:false)`），相机归外壳。
- 事件：`LevelWillLoad / LevelLoaded / LevelUnloaded / TransitionFailed`；失败回滚到空槽并保留 `LastError`。
- 未选中的关卡**不产生场景实例**（这是与"全装配 + 启用/禁用"的本质区别）。

### 17.3 编辑器

- 场景面板「关卡槽」区：目录名、更换/清除、预览关卡下拉、设为默认、打开关卡标签；显示"其余 N 关未装配"。
- `ReloadScene` 只装配**预览关卡**（`MountEditorPreviewLevel`），切预览 = 卸载旧关卡场景 + 装载新关卡；聚焦子场景视图不挂。
- 层级场景区显示只读行「预览关卡：X（按需挂载，编辑请开它的标签）」。
- 打包预检：目录资产必须存在且在清单；目录内每个关卡场景文件必须存在；目录资产登记为引用。

### 17.4 实测

| 项 | 结果 |
|---|---|
| `--selfcheck-levelslot` | **6/6 PASS**，`LEVELSLOT_ALL_PASS`：只挂 1 关 / 切预览隔离（旧场景 `ParentScene=null`）/ Director 挂切卸（子场景数 2→1）/ 字段持久化 |
| ConsoleVerify | **1445 PASS / 0 FAIL**；新段 **LEVELCAT 3/3**（目录往返、路径解析、`.lvlset` 类型注册），`LEVELCAT_ALL_PASS` |
| 其余 | 6 套编辑器自检全 PASS；`--selfcheck` 114；6 目标 + Scaffold 4 verify 全绿 |
| UI 取证 | `_levelslot.png`：场景面板「关卡槽 → 目录 Levels/Set → 预览 D（其余 1 关未装配）」+ 层级只读预览行 |

### 17.5 边界与下一步

- 关卡场景目前按"自包含"处理；关卡内对**外壳节点**的跨场景引用尚未接（需要把 shell 文档作为 parent 传入装载器），列为 P3。
- 关卡切换为同步（一帧内完成）；大关卡再扩展分帧/异步，接口不变（`RequestLevel` + 状态事件）。
- Player 侧尚未接 `SceneDirector`（脚本调用入口与关闭/重载流程留待 P3）。

---

## 17. P2 落地：关卡槽（LevelSlot / SceneDirector）2026-12-08

### 17.1 数据

| 项 | 内容 |
|---|---|
| `LevelCatalogAsset`（`.lvlset`） | `Levels[] { Id, ScenePath(相对目录), DisplayName, Default }`；`Find/DefaultLevel/ResolveScenePath/Load/Save` |
| `SceneDocument` | `LevelSlotCatalog`（Content 下资产名，无扩展）+ `LevelSlotDefault`；**不写进 `SubScenes`** |
| 资产注册 | `AssetKind.LevelCatalog` + `AssetKindRegistry` 注册 `.lvlset`（string），预检/清单可识别 |

### 17.2 运行期 `SceneDirector`（引擎 `StoneEngine.SceneAssets`）

- 状态机 `Idle→Unmounting→Loading→Mounting→Active/Failed`；`RequestLevel(id)` = 卸载旧关 → 装载关卡文档 → 单文档装配 → `slotScene.AddSubScene`。
- 关卡场景**不声明主相机**（`SceneAssetScene(declaresMainCamera:false, isRootScene:false)`），相机归外壳。
- 事件：`LevelWillLoad / LevelLoaded / LevelUnloaded / TransitionFailed`；失败回滚到空槽并保留 `LastError`。
- 未选中的关卡**不产生场景实例**（这是与"全装配 + 启用/禁用"的本质区别）。

### 17.3 编辑器

- 场景面板「关卡槽」区：目录名、更换/清除、预览关卡下拉、设为默认、打开关卡标签；显示"其余 N 关未装配"。
- `ReloadScene` 只装配**预览关卡**（`MountEditorPreviewLevel`），切预览 = 卸载旧关卡场景 + 装载新关卡；聚焦子场景视图不挂。
- 层级场景区显示只读行「预览关卡：X（按需挂载，编辑请开它的标签）」。
- 打包预检：目录资产必须存在且在清单；目录内每个关卡场景文件必须存在；目录资产登记为引用。

### 17.4 实测

| 项 | 结果 |
|---|---|
| `--selfcheck-levelslot` | **6/6 PASS**，`LEVELSLOT_ALL_PASS`：只挂 1 关 / 切预览隔离（旧场景 `ParentScene=null`）/ Director 挂切卸（子场景数 2→1）/ 字段持久化 |
| ConsoleVerify | **1445 PASS / 0 FAIL**；新段 **LEVELCAT 3/3**（目录往返、路径解析、`.lvlset` 类型注册），`LEVELCAT_ALL_PASS` |
| 其余 | 6 套编辑器自检全 PASS；`--selfcheck` 114；6 目标 + Scaffold 4 verify 全绿 |
| UI 取证 | `_levelslot.png`：场景面板「关卡槽 → 目录 Levels/Set → 预览 D（其余 1 关未装配）」+ 层级只读预览行 |

### 17.5 边界与下一步

- 关卡场景目前按"自包含"处理；关卡内对**外壳节点**的跨场景引用尚未接（需要把 shell 文档作为 parent 传入装载器），列为 P3。
- 关卡切换为同步（一帧内完成）；大关卡再扩展分帧/异步，接口不变（`RequestLevel` + 状态事件）。
- Player 侧尚未接 `SceneDirector`（脚本调用入口与关闭/重载流程留待 P3）。

---

## 18. P3 第一片：Player 关卡接线 + 关卡引用外壳 + 产物清理命令（2026-12-08）

### 18.1 运行期

- `SceneProjectGame`：`Scenes.Change(build.Root)` **之后**读取入口场景的 `LevelSlotCatalog`，从
  `Content/<目录>.lvlset` 装载目录，创建 `SceneDirector` 并挂默认关（`LevelSlotDefault` → 目录默认）。
  未选中的关卡不产生场景实例。
- 脚本访问点：`SceneDirectors.Ambient`（宿主创建后登记），脚本可 `SceneDirectors.Ambient?.RequestLevel("e")` 切关。
- 关卡内的**跨场景节点引用**：`SceneDocumentGraphLoader.LoadFromFile(path, externalParent)` 支持把外壳文档作为
  "图根的父文档"用于引用展开（引用只在本关卡场景内生效）；`SceneDirector` 新增可选 `referenceParent`；
  编辑器预览同样传入外壳文档。
- 实测：夹具无头构建 `HEADLESS_BUILD_PASS`；Player 运行日志
  `关卡槽：已挂载《d》（候选 2 关，其余未装配）` + `PLAYER_SMOKE_PASS frames=30`。

### 18.2 `--clean-artifacts` 清理命令

| 参数 | 行为 |
|---|---|
| `--clean-artifacts` | **dry-run**：列出候选（路径/类别/大小）与合计，不删任何文件 |
| `--clean-artifacts --clean-apply` | 真正删除候选，输出释放空间与 `CLEAN_APPLY_PASS` |
| `--older-than=N` | 只处理最后写入早于 N 天的项（默认 1 天；0 = 全部） |

白名单：`%TEMP%/StoneEngineSelfCheck/*`（自检临时工程）与编辑器 bin 下历史 `selfcheck-*`；
不触碰项目源、`Builds`、回收站。实测：6 项 / 158.1 MB / 失败 0。

### 18.3 同时修复

- 自检临时根从 `bin/selfcheck-*` 迁到 `%TEMP%/StoneEngineSelfCheck/...`（避免工程盘被夹具的 PlayerHost 副本占满）。
- 空目录/截断着色器导致的启动崩溃：`.mgfxo` 恢复（磁盘满时被截断为 0 字节）后构建恢复正常。

---

## 19. P3 第二片：关卡切换事务化 + 预览关卡引用跟随（2026-12-08）

### 19.1 事务式切关

旧实现"先卸旧关再装载"：新关卡文件缺失/装配失败 ⇒ 玩家被踢回空槽。
现改为 **load-before-swap**：先把新关卡装配成场景（未挂树 = 不初始化、不更新、不渲染），成功后才卸旧、挂新；
失败保留当前关卡并返回 `false`（`LastError` 带原因）。

断言（`--selfcheck-levelslot` 4b）：切到缺失文件的关卡 → `failed=True`，`ActiveLevelId` 仍为 `e`，
`ActiveLevelScene.ParentScene == 外壳`，错误信息含"不存在"。

### 19.2 预览关卡的引用跟随外壳

关卡预览不在组合图里，`RefreshReferenceClonesForScene` 的循环扫不到它。现在：
外壳根文档被改（属性/结构）且预览关卡含"指向外壳的引用"时，打 `_previewLevelRefreshPending`，
`Ticking` 每帧最多重建一次预览（`FlushPendingPreviewLevelRefresh`）——不会在属性拖动时每 tick 重建。

断言：**2b** 预览关卡里的 `HudRef` 按外壳文档展开为 `HudAnchor`；**2c** 外壳给 HudAnchor 加子节点后，
预览里的克隆同步出现 `HudChild`。

### 19.3 回归

| 项 | 结果 |
|---|---|
| `--selfcheck-levelslot` | **9/9 PASS**（新增 2b/2c/4b） |
| 其余 6 套编辑器自检 | 全 PASS；`--selfcheck` 114 |
| ConsoleVerify | **1447 PASS / 0 FAIL** |
| 6 目标 + Scaffold 4 verify | 全绿 |

### 19.4 仍未做

- 大关卡分帧/异步切关（接口已按 `RequestLevel` + 状态事件预留）。
- Additive（叠加关卡，如教程/UI 层）仅设计预留，未实现。
- 关卡切换的加载界面/过度动画接到 `LevelWillLoad/LevelLoaded` 事件即可（未内置 UI）。

---

## 20. P3 第三片：异步/分帧切关（2026-12-09）

### 20.1 接口

```csharp
var handle = SceneDirector.RequestLevelAsync("e");   // 立即返回，不阻塞
// 宿主每帧：SceneDirector.Pump();
handle.State      // Queued → Loading → Mounting → Completed / Failed / Cancelled
handle.Progress   // 0.05 / 0.15~0.45 / 0.65 / 1（粗粒度）
SceneDirector.CancelPending();                       // 取消：保留当前关卡
```

- **三拍分工**：`Queued` → 后台线程 `ReadAllText + Deserialize`（大 JSON 不卡主线程）；
  `Loading` → 主线程 `SceneDocumentGraphLoader.Load`（模板展开/引用展开，必须主线程）；
  `Mounting` → 主线程 `SceneGraphAssembler.Build` + 卸载旧关 + 挂载新关。
- **失败/取消**都保留当前关卡（与同步事务化一致）；`FailPending` 回填 `handle.Error` 并触发 `TransitionFailed`。
- 宿主接线：Player 在 `Ticking` 每帧 `Pump()`；编辑器不驱动（用同步挂载做预览）。

### 20.2 实测

| 项 | 结果 |
|---|---|
| 自检 **7** | 异步切到 d：`Completed`、`Progress=1`、`ActiveLevelId=d`、场景已挂到外壳（同步挂载的 e 预览仍在，共 2 个子场景） |
| 自检 **8** | 发起切 e → 立即 `CancelPending()`：`Cancelled`、`ActiveLevelId` 仍为 d、d 场景仍挂在外壳 |
| `--selfcheck-levelslot` | **11/11 PASS** |
| Player 端到端 | 夹具（含坏关卡文件）先被预检拦下（`关卡场景缺失`）；补齐后 `BUILD_PASS` + `关卡槽：已挂载《d》（候选 3 关，其余未装配）` + `PLAYER_SMOKE_PASS` |
| 其余 | 7 套编辑器自检全 PASS；CV **1447/0**；6 目标 + Scaffold 4 verify 全绿；清理命令 158.1MB/0 失败 |

### 20.3 边界

- 装配（Loader+Builder）仍单帧完成：只有"读盘/反序列化"与"装配"分帧；真正的大关卡若构建本身超帧，需要进一步把节点创建分片（未做）。
- `Progress` 是粗粒度（按阶段），不是按节点数。
- Additive（叠加关卡）仍未实现；接口上 `Pump` 与 `RequestLevel` 可扩展成多 slot。

---

## 21. P3 收尾：Additive 叠加关卡 + 跨文档组合命令 + 发布路径白名单（2026-12-09）

### 21.1 Additive（叠加关卡）

- 数据：`LevelDefinition.Additive`（教程/UI/特效层）。
- 运行期 `SceneDirector` 改为**关卡栈**：`MountedLevels`（按挂载顺序，后挂 = 子场景链更靠后 = 后绘制/后更新）。
  - `RequestLevel(id)`：`Additive=false` → Replace（卸掉**全部**已挂，再挂新）；`Additive=true` → 只叠加（已挂则幂等）。
  - `UnmountLevel(id)`：单独卸某一层（基础关也可卸）；`Unload()`：全部卸（后挂先卸）。
  - 异步 `Pump` 同样遵守 additive：只有 Replace 才在挂载前卸旧。
- 编辑器：关卡下拉把叠加项标为 `[叠加]`；勾选「叠加预览」后选择叠加项**不卸载基础预览**；
  「清空叠加（N）」移除所有叠加层；统计行显示"已装配 N 关"。

### 21.2 跨文档组合命令

- 复用 `CompositeCommand`（Do 正序 / Undo 逆序）：删除父节点时把「各子场景的引用移除命令」+「父节点删除命令」
  合成**一条**撤销单元——一次 Ctrl+Z 同时恢复父节点与所有子场景引用。
- 断言：noderef **8b** `parent=True ref=True`。

### 21.3 发布期路径白名单

`BuildPreflight` 对关卡槽新增：
- 目录资产名不允许绝对路径 / 含 `..`；
- 每个关卡解析出的绝对路径必须位于工程根内（`IsPathInside`），越界即 error。
- 实测：把目录指向 `../../../../outside_d.scene.json` 并在工程外放置文件 ⇒
  `[Preflight] 关卡路径越界（必须位于工程根内）` + `HEADLESS_BUILD_FAIL`。

### 21.4 回归

| 项 | 结果 |
|---|---|
| `--selfcheck-levelslot` | **15/15 PASS**（新增 2d 编辑器叠加、4c/4d/4e 运行期叠加/卸载/Replace 清理） |
| `--selfcheck-noderef` | **12/12 PASS**（新增 8b 一步撤销） |
| 其余 5 套 + 全量自检 | 全 PASS；CV **1447/0**；6 目标 + Scaffold 4 verify 全绿 |
| 预检负向 | 越界路径被拦截（见 21.3） |

### 21.5 边界

- 叠加层是**完整场景**（有自己的生命周期/更新/渲染），不是特效通道；基座不会因叠加层自动暂停。
- 叠加顺序 = 挂载顺序；没有"层优先级"字段（需要时用卸载/重挂调整顺序）。
- 预检白名单目前覆盖关卡目录/关卡路径；脚本来源与资产路径的同类校验仍待补（P3 剩余）。

### 21.6 修正：新建关卡目录对话框的非法默认文件名（2026-12-09 用户反馈）

**问题**：`SaveFileDialog.FileName = "Levels/Set.lvlset"` —— Windows 保存对话框不接受含 `/` 的文件名
（`/` 是非法字符，会被吞掉或导致保存失败）。

**修正**：子目录改用 `InitialDirectory` 表达：
- 初始目录 = `<工程>/Content/Levels`（自动创建，不存在则回落 Content）；
- 文件名 = `Set.lvlset`（纯文件名）。
- 抽成 `LevelCatalogSaveDialogDefaults(project)` 便于自检；`--selfcheck-levelslot` 新增断言 **0**：
  文件名不含 `/`、`\`，初始目录存在且等于 `Content/Levels`。

回归：levels **16/16**；`--selfcheck` 114；CV **1447/0**。

---

## 22. P3 收尾：脚本/资产路径白名单（2026-12-09）

### 22.1 发布期（BuildPreflight）

| 检查 | 规则 |
|---|---|
| 资产清单 `assets.json` | `uri` 必须非空、相对 Content、不含 `..`/盘符/绝对路径；解析后必须落在 Content 内，否则 error |
| 关卡目录/关卡路径 | 目录名不得绝对/`..`；关卡场景必须位于工程根内（§21.3） |
| 脚本源码 | 脚本目录必须在工程根内；根外 `.cs` 计入错误并忽略 |

负向实测：
- `assets.json` 注入 `uri="../../outside.txt"` → `[Preflight] 资产路径非法（绝对路径/上跳）` + `HEADLESS_BUILD_FAIL`。
- 关卡目录指向工程外文件 → `关卡路径越界（必须位于工程根内）`（§21.3）。

### 22.2 运行期（ResourceManager）

`Register` 增加 URI 白名单：默认拒绝绝对路径 / `..` / 盘符；`SceneDirectors`/Player 清单装载走默认（严格）。
编辑器本地资产目录需要注册**临时工程里的绝对路径**，因此提供显式开关 `AllowAbsoluteUris`
（只由 `AssetCatalog.RegisterAll` 打开；Player 从不打开）。

CV 断言 **SECURITY**：默认实例拒绝 `../outside.png` 与 `C:/outside.png`，正常相对 URI 可用；`SECURITY_ALL_PASS`。

### 22.3 回归

| 项 | 结果 |
|---|---|
| `--selfcheck` | 114 PASS / 0 FAIL（修复了白名单导致的编辑器资产注册失败：编辑器改回绝对 URI + 开关） |
| ConsoleVerify | **1448 PASS / 0 FAIL**（新增 SECURITY 1 条） |
| 7 套编辑器自检 | 全 PASS |
| 6 目标 + Scaffold 4 verify | 全绿 |
| 清理命令 | apply PASS |

### 22.4 说明

- "编辑器允许绝对路径"不是漏洞：它只用于**本地工程目录**的编辑器资源注册；打包产物的清单是相对 URI，
  Player 永远使用严格模式。
- P3 至此无未做的明确项；下一步建议在实际游戏工程验收 a→b→c(d/e/f) 全流程。
