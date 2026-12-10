# 编辑器 × 引擎功能集成缺口盘点与实施计划

> 目标：把引擎已有的能力**逐个**接进编辑器 —— 先补齐「基本组件能被添加/被编辑」的地基，
> 再做各模块的专用编辑板块。
> 盘点方法：源码实测（引用关系、注册表扫描范围、`[SceneProperty]` 覆盖、构造约束、UI 面板清单），
> 每一条结论都附文件:行号证据；**未实测的一律标注为"待验证"**。

---

## 0. 实施进展

已拍板的四项决策（用户）：**① P3 先做存档测试面板 ② P2 先实现通用容器树编辑器
③ 先给 Trigger 加无参构造（引擎规范：组件应有 public 无参构造以适配 `AddComponent<T>`）
④ GUI 模块整体降级到最后。**

| 阶段 | 状态 | 交付物 | 验证 |
| --- | --- | --- | --- |
| **P0 打通"能添加"** | ✅ **已完成** | 编辑器补 7 个模块引用；`ScanAssembly` 覆盖 10 个程序集；`ScanAssembly` 新增「跳过类型」输出；「添加组件」按模块分组 + 搜索 | 自检两条新断言 **PASS**（见下）；截帧肉眼核对分组菜单 |
| **B1 Trigger 无参构造** | ✅ **已完成** | `Trigger()` + `RectangleTriggerShape()` 默认构造（64×64） | 自检：组件数 26→27、缺无参构造 2→1、触发器分组 1→2、`Registry.Create` 可创建且默认形状非 null |
| **P2a 属性形态契约（引擎侧）** | ✅ **已完成** | `ScenePropertyReflection.ClassifyPropertyType` + `ScenePropertyKind` + `double` 检查器分支 | `verify-scene-property-kinds` 20 条断言 PASS：形态判定 / 拒绝项 / 往返 / 文档级回填 |
| **P2b 检查器容器树 UI** | ✅ **已完成** | `InspectorPanel.DrawContainerProperty`（序列增删 + 嵌套递归 + 深度限制）+ `EditValueInPlace`（8 种标量）+ 粒子渐变/曲线专用转换器 | 自检全 PASS（含 ParticleGradient/Curve 往返）；**UI 尚无截图复核**（需先 P1 标注出容器属性） |
| **P1 首批（属性标注）** | ✅ **已完成** | 25 个标注 / 8 文件：光照 13（含 Spot/Texture/Directional）、AudioListener 3、瓦片功能组件 9（含枚举）；规则=只标「有 setter 且类型受支持」 | 编辑器自检新增「属性标注覆盖」断言 PASS（8 个组件全部可编辑）；**防回归核心交付** |
| **UserTag 取代组件 Name** | ✅ **已完成**（用户设计） | `Component.UserTag`（带 `[SceneProperty]`，进场景资产）；`Name` 保持引擎内部标识不进序列化；4.6L 断言改为 UserTag/Enabled | 自检 PASS；**顺带解释了 4.6L 失败根因**：`Component.Name` 本就没有标注，不该出现在场景属性里 |
| **粒子黑屏** | ✅ **已修复**（用户提供截图后定位） | 根因：`RenderGroup` 调 `BatchRender` **不读返回值**，链式输出用调用方的 renderInfo（OutputTarget = 本层刚 Clear 的纹理）；`ParticleRenderer` 无粒子时**提前 return，跳过把上层输入 blit 到本层输出** → 挂组件后新增 Foreground 图层组 → 链式输出 = 纯黑纹理 → 末层 blit 上屏 = 全黑 | 修复 = 空桶时也先把输入 blit 到输出；验证：视口区域非黑 **40500/40500（100%）**、平均色 (87,58,29)，自检 exit 0 |
| **P3-1 存档测试面板** | ✅ **已完成** | `UI/SavePanel.cs` + 存档系统接线 + 根目录跟随工程 + **完整异步存档**（发起即返回 / 忙时锁定 / 进度条 / 事件回传控制台） | 自检：阻塞往返 + **异步路径 PASS**（Save→Pump→Completed→事件回传槽位 9）；截帧核对面板排版 |
| **P3-2 Tilemap 绘制** | ⬜ 待做 | — | — |
| P1 属性标注 / P3 其余板块 / P5 视口开关 | ⬜ 待做 | — | — |
| GUI 相关（P1 的 GUI 部分 / P3-7） | ⛔ 已降级到最后 | — | — |

### P1 首批实施记录（属性标注）

用户报障「添加粒子系统组件导致渲染全黑」，按用户排序先做 P1 再修。

**改动**：25 个标注 / 8 个文件（光照 13、AudioListener 3、瓦片功能组件 9）。
脚本规则：**只标「有 setter 且类型受支持」的属性** —— 避免标到 `FinalColor`/`WorldScale`
这类只读计算属性，以及 `TileMapObjectSpawner.GidToFactory: Dictionary<int, Func<Node>>`
这种委托容器（委托绝不可序列化，白名单也会拒绝）。

**坑**：① 8 个文件漏 `using StoneEngine.Core;`（构建报 CS0246 抓住）；
② `Light2DComponent` 是**泛型抽象基类**（`PointLight : Light2DComponent<Light2DRenderer>`），
被我错放进"必须可编辑"清单 —— 断言当场抓住并移除（具体灯经 `FlattenHierarchy` 继承基类属性）；
③ `CollisionCategory` 疑似 `[Flags]`，enum Combo 只能单选，已标注但**有局限**。

**验证**：`[SelfCheck] 属性标注覆盖 PASS：8 个组件全部可编辑（P1 首批）`；6 构建全 0 错误、6 自检 PASS。

### 粒子黑屏：修复（用户提供截图后定位）

**用户的截图给出决定性线索**：视口不是"纯黑"，而是**网格还在、场景内容消失** ——
说明是渲染链断了，不是设备/呈现问题。回看数据：挂 ParticleSystem 后整屏非黑 125.0万→119.0万，
**少的 ~6 万像素正是场景内容** —— 我上一轮把这个信号误判成"没复现"（阈值 60 万设得太松）。
⚠️ 教训：整屏非黑被 ImGui 面板主导，**不该拿它判断视口内容**；要么量视口区域，要么对比差值。

**根因（代码链路）**
- `RenderManager.RenderGroup` 调 `BatchRender` 时**不读取返回值**，链式接力用的是它自己维护的
  `renderInfo` —— 其 `OutputTarget` 是本层**刚被 `Clear(清屏色)` 的离屏纹理**；
- `ParticleRenderer.BatchRender` 在"无存活粒子"时**提前 `return input`**，跳过了
  「把上层输入 blit 到本层输出」的步骤；
- 于是：挂上 `ParticleSystem`（`Layer = Foreground`）→ 场景**多出 Foreground 图层组** →
  本层目标被清黑且什么都不画 → 链式输出 = 纯黑纹理 → 最后一层 blit 上屏 = **全黑**。
- 不挂组件时场景只有 Default 一个图层组 → `isLastLayer` 直接画到屏幕 → 正常。
  这就是「一挂就黑、不挂就好的」的完整解释。

**修复**（`ParticleRenderer.BatchRender`）：空桶时**不提前返回** —— 先把 `input.InputTexture`
blit 到本层输出（保住链），再返回。XML 注释写明整条因果链。

**验证**
- 自检挂 ParticleSystem 后：**视口区域非黑 40500/40500（100%）**，平均色 (87,58,29)（清屏色与内容合成）；
- 编辑器自检 exit 0 / 0 FAIL；回归断言（< 60 万即失败）保留。
- ⚠️ A/B 实验操作失败（临时补丁把构建弄挂 37 错，已恢复源码）——"修复前视口全黑"的直接测量缺失，
  以用户截图 + 代码链路 + 修复后视口 100% 非黑作为证据链。**请用户在 STEG.PROJ 场景里实测确认。**
- 顺带提示：同样的「提前 return 不 blit」模式需要排查其它 Batch 渲染器（Canvas/PostProcessing 等）。

### UserTag 落地（用户设计）+ 粒子黑屏未复现

**用户方案**：去掉「默认组件名称」在编辑器/场景资产中的暴露，改用 `UserTag` 作为组件的语义化字符串标记。

**实施**
- `Component.UserTag`（`[SceneProperty]`，默认空串）—— 可在检查器编辑、随场景文件落盘；
- `Component.Name` **不再带标注**：仍是引擎内部标识，但不进场景资产；
- 自检 4.6L 从「Name/Enabled」改为「UserTag/Enabled」（含写入/读回往返）。

**★ 顺带解开了 4.6L 失败的根因**：实测 `Component.cs` 里**只有 `Enabled` 有标注，`Name` 从来没有** ——
所以「Camera2D 缺 Name」不是回归，而是这条断言的假设本来就错了（它一直依赖某种未定义行为通过）。
用户的 UserTag 方案正好把这个假设修正掉。

**粒子黑屏：未复现**
- 自检在截帧前给 SubHero 挂 `ParticleSystem`（`AddComponent`，与编辑器菜单同一 API 路径），
  第 30 帧整屏非黑 = **119 万**（无粒子基线 ~125 万）—— **没有黑屏**；
- 已把「挂 ParticleSystem 后非黑像素 < 60 万即失败」固化成回归断言，
  以后任何导致黑屏的改动都会被抓到；
- 与用户现象的差异：自检在 `OnInitialize`（非帧中途）添加、且场景**没有发射器/真实内容**；
  用户是 **UI 点击（帧中途）** + 真实工程场景（可能有 Tilemap/光源/纹理）。
- **下一步需要复现细节**：① 是在哪个场景内容下黑的（有无 Tilemap/光源）？② 是否给 ParticleSystem
  配了发射器与纹理？③ 控制台面板当时有没有异常输出？—— 有这些我就能把复现条件钉死。

### 粒子黑屏：调查记录（未修复）

- 已读：`ParticleSystem.Initialize` → `ParticleRendererInstaller.EnsureInstalled` →
  `rm.Renderers.Add(renderer)`（追加链尾）；`ParticleRenderer.BatchRender` 在**无存活发射器**时
  提前 `return input`。
- 假设①（最可能）：渲染器链是**输入/输出纹理接力**，`BatchRender` 有粒子时返回
  `new RenderInfo(_graphicsDevice, GetCurrentRT(), GetCurrentRT())`，而 `GetCurrentRT()` 取
  `GetRenderTargets()[0] as RenderTarget2D` —— **当前绑定的是后备缓冲时返回 null**，
  下游把 null 输出当"没有画面" ⇒ 全黑。
- 假设②：`RendererCollection.Add` 发生在**帧中途**（编辑器加组件在 ImGui 帧内）破坏当帧渲染。
- 定位路径：自检加"添加 ParticleSystem → 第 30 帧截帧 → 断言非黑像素数不塌"，
  把黑屏变成可回归断言，再在 `BatchRender` / RenderManager 输出消费处确认。

### P2b 实施记录（容器树编辑器 + 粒子转换器）

**方案 B（粒子关键帧）**
- `SceneAssetSerializer.AddConverter(JsonConverter)`：幂等注入。依赖方向正确 ——
  SceneAssets（L1.5）不能引用 Particles（L2），故由**上层模块持有转换器**并注入；
- `StoneEngine.Particles.ParticlesSceneSerialization`：`ParticleGradientJsonConverter`
  （`[{"time":…,"color":"#RRGGBBAA"}]`）与 `ParticleCurveJsonConverter`
  （`{"interpolation":"…","keys":[…]}`），`RegisterSceneConverters()` 幂等；
- Particles 补对 SceneAssets 的引用（无环）；`SceneAssetSerializer.ColorFromHex`（配合 ToHex）。

**★ 最重要的坑：`JsonSerializerOptions` 首次使用即冻结。**
第一版 `AddConverter` 直接改 `JsonOptions.Converters` ⇒
`This JsonSerializerOptions instance is read-only or has already been used…`。
修正：`JsonOptions` 改为**懒构建**，`AddConverter` 收进 `_pendingConverters`、`CreateOptions()` 收尾并入；
**注册过晚则抛出带原因的异常**（而非让人读一条难懂的运行时错误）。
⇒ 契约：**模块转换器必须在宿主启动阶段注册**。编辑器在 `OnInitialize`；
Scaffold 放在 `Main` 入口（放在验证方法内部时序太脆 —— 实测：往返断言先跑就会把选项冻住）。

**容器树编辑器**（`InspectorPanel.DrawContainerProperty`）
- 序列：折叠头 `标签（数量）` + 逐元素原地编辑 + 每行「移除」+「+ 添加元素」；
- 嵌套：折叠头展开，按同一套 `[SceneProperty]` 规则递归（深度受 `MaxContainerDepth=3` 限制）；
- 提交语义统一为「**整个值作为新值写回** `SetProperty`」（与场景资产快照语义一致，天然进撤销栈）；
- `EditValueInPlace`：float / double / int / bool / string / enum / Color / Vector2 八种；
  其余类型显示只读并给出类型名（**不静默丢弃**）；
- null 的嵌套对象提供「创建实例」。

**验证（全绿）**
```
verify-scene-property-kinds PASS（含 往返：ParticleGradient / ParticleCurve = True）
6 个构建 0 错误；6 个脚手架自检 PASS；编辑器自检 exit 0 / 渲染真实性 PASS
```

**如实记录**：容器树 UI **尚无截图复核** —— 编辑器里还没有被标注的容器属性可展示。
这是 P1（补标注）的自然验证点：给某个组件标一个 `List<float>` 后在界面上核对增删/展开。

### P2a 实施记录（属性形态契约，引擎侧）

**前置调研（实测）推翻了原计划的两个预估**：
1. 多数组件（Animator / TweenComponent / TilemapCollision2D / PointLight）属性以**标量 + 枚举**为主，
   而枚举白名单本来就支持 ⇒ 它们真正的卡点是 P1（补标注），不是 P2；
2. 真正需要容器树的主要是**粒子**：`ParticleSystem.Emitters => List<ParticleEmitter>`
   → `ParticleEmitter`（代理属性）→ `ParticleEmitterData` → `ParticleGradient.Keys => List<ParticleGradientKey>`。

**两个静默数据丢失陷阱（必须显式拒绝而非放行）**
- `SceneAssetSerializer.JsonOptions` **未启用 `IncludeFields`** ⇒ `ParticleGradientKey` 这类
  **只有公共字段的结构体**会被序列化成 `{}`，用户改完保存再打开就没了；
- `double` 被反射白名单放行，但 `InspectorPanel.DrawProperty` 没有对应分支 ⇒ 退化成只读文本（已补 `InputDouble`）。
- 另注：`Canvas.BakedTexture`（`RenderTarget2D`）是 GPU 资源，已明确排除；
  `Animator.Output`（`IAnimationOutput`）是多态接口，属 B2 类问题。

**契约**：放行 `List<T>` / `T[]`（T 本身可序列化）与嵌套 class/struct（非抽象、有 public 无参构造）；
拒绝项均**给出原因文案**（多态接口 / GPU 资源 / 纯字段结构体 / 编译器生成类型 / 开放泛型），便于界面提示。

**验证**：新增 `verify-scene-property-kinds`（20 条断言全 PASS）。断言当场抓到我两次笔误：
漏算基类 `Name`/`Enabled`（`FlattenHierarchy` 会带进来）、把 `Values` 元素数写成 3（实际 2）。

**⛔ 待拍板**：粒子关键帧要走通，需决定是否在 `JsonOptions` 启用 `IncludeFields`
（会改变**所有**场景文件的序列化契约），或为 `ParticleGradient`/`ParticleCurve` 写专用转换器。
这是引擎侧决策，未擅自改动。

### P3-1 实施记录（存档测试面板）

**接线**：编辑器构造函数补 `ISaveSystemInitializer`（必须走「接口 + InitializeComponents 消费」
这条正式路径；漏接是运行期静默禁用，界面上只会显示"未安装"）。

**面板**（`UI/SavePanel.cs`）：存档根目录（跟随工程 + 打开目录）、槽位表
（槽位/场景/时间/存档版本/体积/操作）、存档与读取（槽位号可填，**-1 是引擎的快速存档槽**）、
删除槽位、详情（元数据 + 已存实体数 + Tilemap 覆盖块数）、状态（State/进度/LastError）。

**★ 存档/读档只在播放模式可用**，并在 UI 里写明原因：编辑场景含 `EditorCamera` 这类
**随机 Guid** 的非游戏节点，读档会不断新建它们（真写下去就是数据污染）。

**实测踩到的三个坑（都已在面板/自检里处理，已写入 CodeWiki 15）**
1. `Save()` 是**异步三阶段**流水线 → 面板必须用 `SaveBlocking`，终态判定 `State == "Completed"`；
2. `Load()` **同步且内部吞异常** → 必须查 `LastError` 判成败；
3. **缩略图会让收尾阶段停住**等 `OnFrameRendered` —— 自检在 `OnInitialize` 里跑、此时没有渲染过任何帧，
   `SaveBlocking` 会一直等到 60 秒超时。自检显式 `ThumbnailsEnabled = false` 再恢复
   （无图形设备时引擎会自动跳过，不卡）。

**另外两个坑**
- 自检断言抓到：自检里 `Project` 是**直接赋值**的（不走 `NewProject`），所以 `SyncSaveRootToProject()`
  没被调到，存档根目录落在 bin 目录。修法不是到处补调用 —— 改成 **`Project` 的 setter 自动同步**
  （消掉"忘了调"这一类错误），并在 `OnInitialize` 里兜一次。
- 视觉验证踩到：`RunSelfCheck` 的 `finally` 在返回时就**删除整个自检工程目录**，而截帧在第 30 帧
  ⇒ 面板显示"0 个槽位"。预览槽位改放独立目录（不被清理）。

**验证**
```
[SelfCheck] 存档测试面板 PASS：存档系统已接线、根目录跟随工程、槽位 7 存/读/删往返成功（存档实体 4 个）
```
6 个构建 0 错误；5 个脚手架自检 PASS；编辑器自检 exit 0；截帧显示 2 个槽位、体积 1.8 KB、状态 Idle。

### B1 实施记录（Trigger 无参构造）

**背景**：`Trigger` 只有 `Trigger(ITriggerShape shape)`（`Trigger.cs`），缺 public 无参构造 ⇒
`SceneComponentRegistry` 反射创建失败 ⇒ 静默跳过 ⇒ 编辑器「添加组件」里永远没有 Trigger。
用户拍板的规范：**组件应有无参构造以适配 `AddComponent<T>`**。

**改动**
- `RectangleTriggerShape()`：新增无参构造，默认 `Vector2.Zero + DefaultSize(64) × DefaultSize(64)`；
- `Trigger()`：新增无参构造，`Shape = new RectangleTriggerShape()`（`Shape` 文档承诺不可为 null，
  而 `TriggerSystem` 会直接解引用它，因此默认形状必须真的就位）；
- 两处 XML 文档写明"引擎约定：组件应有 public 无参构造"，并列出依赖它的两条路径
  （`AddComponent<T>` 的 `new()` 约束 / 编辑器与场景资产的反射创建）。

**验证**（自检输出，逐条实测）
```
组件注册表覆盖 PASS：共 27 个组件类型（原 26）… 缺无参构造被显式记录 1 个（DerivedNodeTag，原 2 个）
添加组件菜单分组 PASS：触发器2（原 1） · 动画4 · …
Trigger 可创建 PASS：public 无参构造可用，默认形状 RectangleTriggerShape
```

最后一条是关键：**「注册上了」≠「能用」** —— 它额外验证了按类型键反射创建成功、且默认形状非 null。

### P0 实施记录

**改动**

1. `StoneEngine.Editor.csproj` 增加 7 个 `ProjectReference`（Animation / Particles / Tilemap / Triggers /
   Save / GUI / Runtime）—— 全部 `net8.0-windows`，与编辑器一致，无框架冲突；
2. `EditorApp.OnInitialize` 的扫描从 5 个程序集扩到 10 个，并把"因缺无参构造被跳过"的类型**收集并显式告警**
   （`ScanAssembly(assembly, out List<Type> skipped)` 新重载）—— 这类组件此前是**静默消失**的，
   正是 `Trigger` 一直没被发现的原因；
3. 「添加组件」菜单改为**按模块分组 + 搜索过滤**（`InspectorPanel.DrawAddComponentMenu`）：
   分组名由 `EditorApp.ModuleGroupNameOf` 按命名空间前缀推导，菜单与自检共用一份映射。

**实测结果**（自检输出）

```
[SelfCheck] 组件注册表覆盖 PASS：共 26 个组件类型，9 个模块的必备组件齐全；
            抽象基类未注册；缺无参构造被显式记录 2 个（DerivedNodeTag、Trigger）
[SelfCheck] 添加组件菜单分组 PASS：渲染8 · 动画4 · 瓦片地图3 · 核心2 · 音频2 · 触发器1 · 粒子1 · 脚本1 · GUI1
```

**新增断言的价值**：这两条把「模块接入断链」和「分组名写错」都变成可回归的错误。
实测中它立刻抓到两次笔误 —— 第一次我把 `Timer`（抽象基类）当成必备组件、第二次漏了
`SecondTimer`/`FrameTimer` 这对具体子类；**如果没有这条断言，这两个错误都会悄无声息地留在代码里**。

**顺带发现**：`DerivedNodeTag` 也缺 public 无参构造（第 2 个被静默跳过的类型）。
它是内部标记组件、不面向用户添加，优先级低，已记录在案。

---

## 1. 缺口结论

引擎有 **17 个模块**，编辑器（本计划制定时）只引用了 **7 个**（`StoneEngine.Editor.csproj:15-21`：
Rendering / Resources / SceneAssets / ImGui / Audio / Physics / Script）。
⇒ **动画、粒子、瓦片地图、触发器、GUI、存档、运行时** 这 7 个模块当时在编辑器里**零入口**
（P0 已把引用与扫描补齐，"能添加"这条链已通）。

编辑器当时等价于：**场景图 + 属性检查器 + 变换/碰撞体 Gizmo + 组合场景 + 资产编目 + 脚本字段**。

---

## 2. 五层根因（"组件在编辑器里不存在"的完整链条）

要"能添加 + 能编辑"一个组件，必须同时穿过五层。任何一层断了，用户在编辑器里就看不到它。

| 层 | 机制 | 现状 |
|---|---|---|
| **① 模块引用** | `StoneEngine.Editor.csproj` 的 `ProjectReference` | ✅ **P0 已修**：补齐 7 个模块（Animation/Particles/Tilemap/Triggers/Save/GUI/Runtime） |
| **② 注册表扫描** | `Registry.ScanAssembly(...)`（`EditorApp.OnInitialize`） | ✅ **P0 已修**：5 → 10 个程序集；并新增「跳过类型」输出，不再静默遗漏 |
| **③ 可实例化** | `SceneComponentRegistry.Register` 要求 **public 无参构造**、非抽象（`SceneComponentRegistry.cs`） | ✅ `Trigger` 已修（B1）；仅剩 `DerivedNodeTag` 缺无参构造（内部标记组件，优先级低）；抽象基类（`Timer`/`TileMapComponent`）被拒是**正确行为** |
| **④ 属性可读** | `[SceneProperty]` 标注 + `ScenePropertyReflection`（`ScenePropertyInfo.cs:61-111`） | ❌ 只有 9 个类型有标注；**未标注的属性完全不进检查器**（`:88-89` 直接 continue） |
| **⑤ 值可编辑** | `InspectorPanel.DrawProperty` 的类型分支（`InspectorPanel.cs:308-467`） | ⚠️ 支持标量/enum/Vector2/3/Color/Rectangle/Quaternion/RenderLayer/string；**不支持集合与嵌套对象**；`double` 反射放行但无分支 → 退化为只读文本 |

**"能添加"只取决于 ①②③**，"能编辑"取决于 ④⑤。这条分层是后面排期的基础。

---

## 3. 缺口矩阵（按模块）

图例：✅ 已可用 · ⚠️ 部分 · ❌ 无 · — 不适用

| 模块 | 引擎能力 | 编辑器入口 | 注册 | 属性标注 | 专用编辑 UI |
|---|---|---|---|---|---|
| **Rendering** | 精灵 / 文本 / 相机 / 2D 光照（`Light2DComponent`+4 光源）/ Canvas / 后处理 | ✅ | ✅ P0 已验证（渲染组 8 个：Camera2D/Canvas/4 光源/Sprite/Text） | ❌ 光照全部 0、Canvas 0、PostProcessingPass 0 | ❌ 无光照调参、无后处理面板 |
| **Physics** | `RigidBody2D` + 碰撞形状 | ✅ | ✅ | ✅ 6 条 | ⚠️ `ColliderGizmo` 能拖 Box/Circle；**物理调试绘制无、Play 无物理可视化** |
| **Audio** | `AudioSource` / `AudioListener` | ⚠️ | ✅ | ⚠️ AudioSource 8 / **AudioListener 0** | ❌ 无试听、无音量总控 |
| **Animation** | `Animator` / `TweenComponent` / `TrackPlayer` / `AnimationStateMachineComponent` / `AnimationClip` | ✅ 可添加（P0 已接） | ✅ | ❌ 全部 0 | ❌ 无时间轴、无状态机图 |
| **Particles** | `ParticleSystem` + Emitter/Gradient/Curve/预设 | ✅ 可添加（P0 已接） | ✅ | ❌ 0 | ❌ 无预览、无曲线编辑 |
| **Tilemap** | `TileMap`/`Grid`/分块流式/`.setmx`/渲染器；`TileMapCollision2D`、`TileMapEventZone`、`TileMapObjectSpawner` | ⚠️ **仅把 `.setmx` 当资产编目**（`AssetCatalog.cs:65-73`） | ✅ 可添加（P0 已接） | ❌ 0 | ❌ **无瓦片绘制**（最大的板块缺口） |
| **Triggers** | `Trigger` / `TriggerTarget` / 3 种形状 / `TriggerSystem` | ✅ 可添加（P0+B1） | ✅ 2 个组件均可注册 | ❌ 0，且 `Shape` 是接口 → 白名单不过 | ❌ 无形状可视化与拖拽 |
| **GUI** | `UIDesktop` + ~20 种控件 + Binding | ✅ 可添加（P0 已接） | ✅ | ❌ 0 | ❌ 无布局编辑 |
| **Save** | 槽位/异步流水线/缩略图/版本迁移 | ✅ 可添加（P0 已接） | — | — | ❌ **无存/读档测试面板**（做游戏必需） |
| **Runtime** | `RuntimeHost` / `IGameLauncher` | ❌ | — | — | ❌ 无"以独立运行时启动"入口 |
| **AI** | （空模块） | — | — | — | — |
| **编辑器自身** | 视口叠加 / 性能 | — | — | — | ❌ `EditorOverlay` 只有网格+选中框且**无任何开关**（`EditorOverlay.cs:22-108`）；无 FPS/节点数/内存面板（正是 60FPS + <250MB 基线的观测手段） |

### 2.1 属性标注明细（④ 层）

有标注（9 个类型）：`Sprite`14 · `Text`9 · `AudioSource`8 · `RigidBody2D`6 · `Camera2D`5 · `Timer`4 ·
`RenderableComponent`4（基类）· `Transform`3 · `Component`2（基类）· `ScriptComponent`1

**标注数为 0 的组件**（全部不可编辑）：
`Canvas` · `Light2DComponent` · `DirectionalLight` · `PointLight` · `SpotLight` · `TextureLight` ·
`PostProcessingPass` · `AudioListener` · `Animator` · `TweenComponent` · `TrackPlayer` ·
`AnimationStateMachineComponent` · `ParticleSystem` · `TileMapCollision2D` · `TileMapEventZone` ·
`TileMapObjectSpawner` · `Trigger` · `TriggerTarget` · `UIDesktop` · `DerivedNodeTag`

---

## 4. 已确认的硬阻塞（必须先解决，否则后面白做）

| # | 阻塞 | 证据 | 处理方向 |
|---|---|---|---|
| **B1** | `Trigger` 无法被注册表创建（缺 public 无参构造） | `Trigger.cs:155` 只有 `Trigger(ITriggerShape)` | 引擎侧加无参构造（默认 `RectangleTriggerShape`）**或**给注册表加"工厂委托"支持。倾向后者更通用（未来还有别的需要参数的组件） |
| **B2** | `Trigger.Shape` 是接口 `ITriggerShape`，反射白名单不过 ⇒ 形状无法编辑 | `Trigger.cs:46`；白名单见 `ScenePropertyInfo.cs:61-76` | 需要一个**可序列化的形状投影**（形状类型 + 参数），或把 3 个具体形状做成可嵌套对象（依赖 P2 的嵌套编辑能力） |
| **B3** | `TileMapComponent` 是抽象类（`TilemapComponent.cs:27`），其抽象成员 `HandledMask`/`OnApplyToLayer` | 同上 | 抽象类型**不应**注册（现行为正确）。要确认 3 个具体子类都能被注册、且**继承来的基类属性**能被检查器显示（`FlattenHierarchy` 已覆盖，自检有"组件基类属性暴露 PASS"可参照） |

---

## 5. 实施计划（每阶段独立可构建、可验证）

### P0 — 打通"能添加"（地基，收益最大、成本最低）

1. `StoneEngine.Editor.csproj` 增加 `ProjectReference`：Animation / Particles / Tilemap / Triggers / GUI / Save / Runtime；
2. `EditorApp.cs:188-192` 的 `ScanAssembly` 覆盖上述程序集；
3. 「添加组件」菜单按**模块分组**（否则一次列出 40+ 组件无法使用）。

**验证**：自检新增「组件注册表覆盖」断言 —— 断言注册表里存在每个模块的关键组件键；
断言 `TileMapComponent` 这类抽象类型**未被注册且不抛异常**；断言 `Trigger` 的情况（P0 时预期失败或显式跳过，作为 B1 的可视标记）。
**产出**：全部引擎组件立刻能在检查器里添加到节点上（即使属性暂时不可编辑）。

### P1 — 补齐 `[SceneProperty]` 标注（按模块分批，可增量交付）

顺序建议：**Rendering（光照/Canvas/后处理）→ Audio（Listener）→ Tilemap（3 个具体组件）→
Animation（4 个）→ Particles → Triggers（依赖 B2）→ GUI**。

**验证（防回归的关键）**：Scaffold 增加一条**标注覆盖率断言** ——
维护一份「必须可编辑」的组件清单，断言 `ScenePropertyReflection.GetProperties(type).Count > 0`。
没有这条，以后新增组件漏标注不会有人发现（正是本次盘点的成因）。

### P2 — 检查器能力扩展（属性类型）

现状缺口（`InspectorPanel.cs:308-467` / `ScenePropertyInfo.cs:61-76`）：
1. **集合/数组/List**（粒子发射器参数、TrackPlayer 的轨道、状态机的状态与转移几乎都是列表）；
2. **嵌套对象**（粒子 Emitter/Gradient/Curve）；
3. `double` 被反射白名单放行但无控件分支 → 目前退化成只读文本（**明确的 bug**）。

**前置调研**：先统计 P1 各组件里"集合/嵌套"属性的实际占比，再决定值不值得做通用容器编辑。
**验证**：自检加 double / List<float> / 嵌套对象的往返断言。

### P3 — 各模块专用编辑板块（按收益排序）

| 顺序 | 板块 | 主要内容 | 备注 |
|---|---|---|---|
| 1 | **存档测试面板** | 槽位列表 / 存档 / 读档 / 缩略图 / 跨进程重启验证 | 成本低、做游戏必需，且能立刻验证 13-save-system 的集成 |
| 2 | **Tilemap 绘制** | 瓦片笔刷/填充/矩形/橡皮、层选择、碰撞剖面可视化、`.setmx` 读写 | 成本最高，但是 Terraria-like 的核心 |
| 3 | **粒子预览** | ParticleSystem 调参 + 视口实时预览 + 预设套用 | 依赖 P2 的集合/嵌套编辑 |
| 4 | **光照调参** | 光源类型/强度/颜色/阴影质量 + 视口叠加显示光照范围 | 编辑期光照需要 Play 预览（编辑模式 physics 已禁用，光照是否可见待验证） |
| 5 | **触发器可视化** | 3 种形状绘制/拖拽/参数编辑、事件目标连线 | 依赖 B2 |
| 6 | **动画时间轴 / 状态机** | AnimationClip 关键帧、TrackPlayer 轨道、状态机转移图 | 成本高 |
| 7 | **GUI 布局** | UIDesktop 控件树 + 属性 | 控件种类多（~20），量大 |
| 8 | **运行时性能面板** | FPS / 节点数 / 绘制调用 / managed 内存 | 对应 60FPS + <250MB 基线，成本低 |

### P5 — 视口调试可视化开关

`EditorOverlay` 目前**无任何开关**（`EditorOverlay.cs:22-108`）。
加一组 `UiFlags` 级别的叠加开关：网格 / 选中框 / 碰撞体 / 触发器形状 / 光照范围 /
瓦片碰撞剖面 / 粒子发射器边界 / 相机视锥。

---

## 6. 建议的起步顺序

**P0 → P1(Rendering+Audio+Tilemap) → P2 调研 → 再排 P3。**

理由：P0+P1 成本低、立刻改变"能添加/能编辑"的体感；P2 需要先有 P1 的属性清单才能判断集合/嵌套编辑的投入产出比；
P3 里**存档测试面板**性价比最高（成本低、必需、能立刻验证一个完整子系统），**瓦片绘制**最贵但最重要，应先单独做技术方案。

---

## 7. 待确认（需要拍板）

1. **P3 的顺序**：先做「存档测试面板」（快、必需）还是直接上「Tilemap 绘制」（贵、核心）？
2. **P2 集合/嵌套编辑**：是否只做 `List<标量>` + 一层嵌套这种"够用"的最小闭环，还是做通用的容器树编辑器？
3. **B1 的解法**：给 `Trigger` 加无参构造（快，但引擎侧多一个约定），还是给注册表加工厂委托（通用，改动面稍大）？
4. **GUI 模块**是否需要编辑器集成？（`StoneEngine.GUI` 是一套自绘控件体系，与 ImGui 编辑器并存；如果游戏 UI 不用它，可以整体降级到最后）
