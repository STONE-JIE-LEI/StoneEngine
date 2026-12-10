# StoneEngine 编辑器 2D 开发路线（分阶段计划）

> 定位：2D 游戏引擎编辑器。目标是让用户在不写代码的情况下完成
> **场景编辑 → 引擎配置 → 资源引用 → 构建打包 → 独立运行** 的完整闭环。
>
> 本文只做路线、阶段、依赖与验收标准，不涉及具体代码实现。

## 1. 结论

**推荐路线：B 为主线，A 为前置门禁和后续插入。**

```text
A0 组件收尾与基线冻结（前置）
  → B1 构建/打包/资源输出闭环升级（主线）
  → A1 Trigger / TriggerTarget 完整接入
  → A2 ParticleSystem 粒子创作与预览
  → A3 动画/音频/Canvas/物理可视化收尾
  → A4 GUI 最小编辑器（按需）
  → 3D / AI（独立技术线，不进入 2D 主线）
```

如果只能二选一：**选 B**。当前基础组件接入的广度已经较高，真正的产品级瓶颈是
“能编辑但难以稳定交付”；而 A0 的短周期收尾是 B 的前置条件。

如果未来 4–6 周必须交付可玩内容，且目标游戏强依赖粒子/触发器/GUI，则改成
**A 先行、B 紧随**。

## 1.1 M0 实施记录（2026-10-18）

已完成：

- **可空属性清除**：检查器对 `Nullable<T>` 属性（Sprite.SourceRectangle / Size2?、
  ParticleSystem.Position 等）提供「清除」按钮，写回 `null` 而非 `Rectangle.Empty`。
- **Canvas 标注覆盖**：确认 `Mode/BakeWidth/BakeHeight` 可被 `ScenePropertyReflection` 枚举；
  ConsoleVerify 新增断言，Canvas 已加入编辑器 selfcheck 的「必须可编辑」清单。
- **Text 字体回退**：ConsoleVerify 覆盖“无字体注入内置字体”和“缺失字体回退 + 告警”。
- **RigidBody2D 形状镜像**：ConsoleVerify 覆盖 Box/Circle/Polygon/Loop 关键镜像属性写入、
  多边形顶点 JSON 往返；`IgnoreCollision` 现已支持 CollisionStay 持续穿透语义。
- **物理调试叠加**：视图菜单新增「物理调试绘制」，绘制场景内全部 RigidBody2D 的
  Box/Circle/Polygon/Loop 镜像；选中节点橙色、其余青色，默认关闭。
- **黄金 schema 基线**：ConsoleVerify 覆盖 Sprite/Text/RigidBody2D/Canvas 的 SceneDocument
  JSON 往返（无图形设备），锁住格式版本 v2 与组件字段形态。
- **回归**：编辑器 selfcheck 增加 Canvas 可编辑断言、物理调试叠加 8 帧冒烟；
  ConsoleVerify 新增 `COMPONENTBASE_ALL_PASS`。

仍需收尾：

- 三个黄金工程的显式场景文件与跨编辑/Player 对照基线（当前先用 ConsoleVerify schema
  往返 + 现有 Demo 场景覆盖；后续补独立场景文件）。
- 容器/嵌套属性 UI 的截图级视觉复核（当前有纯数据往返 + 文本 RenderConfiguration 自检）。
- 场景格式冻结已确认：`SceneAssetSerializer.CurrentFormatVersion = 2`；新增组件字段必须
  遵循“旧档缺字段走默认值”，不强制迁移。

## 1.2 M1a 实施记录（2026-10-18）

已完成：

- `StoneEngine.Runtime.BuildProfile`：配置名 / 版本 / 产品名；`.smgproj` 的 `BuildProfiles` +
  `ActiveBuildProfileName` 持久化，旧工程自动补 `Default`。
- 构建面板：工程运行设置内可选构建配置，编辑版本/产品名；显示最近一次构建报告摘要。
- `BuildPreflight`：
  - 入口场景 + 组合场景图完整性；
  - `assets.json` 解析；
  - 场景节点/组件按 `[SceneProperty(AssetType)]` 扫描纹理/音频/字体/TileMap/动画/状态机/Shader 引用；
  - 缺失资产引用 fail-fast（Shader 为 warning）；
  - 脚本 Roslyn 构建前编译校验；
  - 未引用资产统计（M1a 仅报告，不裁剪）。
- `BuildReport`：场景/资产/引用/脚本/输出文件数/体积/耗时，成功/失败均写入报告。
- `PlayBuildService`：先预检再 staging；`build-info.json` 写入 profile/version/product；
  失败不破坏旧输出；`Saves/` 保留语义不变。
- ConsoleVerify：PLAYBUILD 增加构建报告、build-info 字段、缺失纹理预检断言。

M1b 已完成（2026-10-18）：

- `BuildProfile.PruneUnusedAssets`（默认关闭）+ `AssetDependencyGraph` 保守闭包：
  直接引用、`assets.json`、动画/状态机/Tilemap/Sepa 同目录、文本内已知资产名；
  裁剪后重写 `assets.json`，Player 校验通过。
- `BuildProfile.SelfContained`：调用 `dotnet publish -r win-x64 --self-contained true`
  生成自包含 Player；自动补 `StoneEngineBuildTools/mgfxc`；`build-info.json` 记录 selfContained。
- 构建 UI：裁剪与自包含开关；ConsoleVerify 覆盖“未引用纹理不进输出”。

M1b 补齐（2026-10-18）：

- **单文件发布**：`BuildProfile.SingleFile`（仅自包含）；`PublishSingleFile +
  IncludeNativeLibrariesForSelfExtract`；`build-info.singleFile`；`GameProjectValidator`
  对单文件产物只要求 exe。
- **脚本加密包**：`BuildProfile.ScriptMode=EncryptedPackage`；构建期生成 `.spak` 与临时
  `ScriptPackageKey.g.cs`，通过 MSBuild 属性编入 Player；`game.json` 写
  `ScriptMode/ScriptPackageFile`；Player 启动前切到 `ScriptSourceMode.EncryptedPackage`。
  仅允许与自包含发布组合。
- **多 profile UI**：配置名编辑、复制配置。
- **依赖图缓存**：`BuildPreflight` 按 scenes/scripts/assets.json 的路径+大小+mtime 缓存预检结果；
  未实现完整输出增量复制。
- **实测**：单文件+加密包 STEG_PROJ 构建 `BUILD_PASS`，输出约 217MB；Player
  `--validate` exit 0、`--smoke=15` exit 0。

仍待做：

- 完整输出增量复制（当前只是预检缓存）；
- 脚本包运行期热更新/多包分发（不属于 M1b 基础范围）。

## 1.3 M1 验收记录（2026-10-18）

一键入口：

```powershell
dotnet run --project tools/StoneEngine.SelfCheck -- --build
dotnet run --project tools/StoneEngine.SelfCheck -- --m1
```

验收结果：

- `M1ACCEPT_ALL_PASS`（ConsoleVerify 995 PASS / 0 FAIL）：
  - BuildProfile 深拷贝；
  - `.smgproj` 的 BuildProfiles/ActiveBuildProfileName 往返；
  - 资源依赖闭包（atlas 同目录）；
  - 单文件 + 运行时脚本组合被明确拦截；
  - 加密包必须自包含。
- 编辑器 `--selfcheck --smoke=90`：无 FAIL/未处理异常。
- Player 标准 F5 输出：`PLAYER_VALIDATE_PASS`、`PLAYER_SMOKE_PASS frames=60`；
  脚本以明文正常编译（`脚本成功编译并加载`）。
- 历史 M1b 重型验证：
  - 自包含 + 加密包（非单文件）：BUILD_PASS，Player validate/smoke PASS；
  - 单文件（无运行时脚本）：BUILD_PASS，Player validate PASS；
  - 自包含单文件 + 加密包：验证出运行时 Roslyn 缺少 DLL 引用问题，
    当前已在构建期明确拒绝该组合（单文件暂不支持运行时脚本）。

M1 结论：**M1a/M1b 验收通过**，保留两项非阻塞后续（完整输出增量复制、脚本包热更新/多包）。

## 1.4 M2 实施记录（2026-10-18）

已完成 Trigger / TriggerTarget 编辑闭环：

- `TriggerShapeKind`（Rectangle/Circle/Polygon）+ 镜像字段：
  `ShapeOffset / ShapeSize / ShapeRadius / ShapeSegments / ShapeVertices`；
  `ITriggerShape` 本身不序列化，逐字段写入时重建 Shape；旧档缺字段默认矩形 64×64。
- `Trigger` 的 `Layer / TargetMask / OneShot` 与 `TriggerTarget.Layer / Tag` 加 `[SceneProperty]`，
  检查器可直接编辑。
- `TriggerGizmo`：矩形/圆/多边形可视化、中心偏移拖拽、矩形尺寸/圆半径拖拽；
  统一走 `EditorApp.SetProperty` 提交；已注册进 `GizmoController`。
- 事件绑定：`EnterCallback / StayCallback / ExitCallback` 只存方法名（`EventCallback` 资产类型），
  Inspector 从脚本/组件 `[EventCallback]` 清单选择；`TriggerCallbackBinding` 运行时反射调用，
  不序列化任何 C# delegate。
- ConsoleVerify：`M2TRIGGER_ALL_PASS`（总计 1003 PASS / 0 FAIL）覆盖形状/层/掩码/OneShot、
  TriggerTarget、旧档默认、场景 JSON 往返、字符串事件绑定、Inspector 回调字段发现。
- 验收：无代码构造的 Trigger + TriggerTarget 场景通过 `PlayBuildService` 构建，
  Player `--validate` / `--smoke=30` 均 PASS。
- **命中语义修正**：默认保持“目标原点进入框内”；只有 `TriggerTarget.UseTriggerShape=true`
  时才用两个 Trigger 形状相交（体积级感应 opt-in）。避免缩放后的判定框体积在
  “看起来没接触”时误触发；需要边缘重叠判定时在目标组件上勾选。
  最小复现实测：`TRIGGER_OVERLAP_FIRED` 正常输出。
- **F6 预览接线**：编辑器原来缺少 `ITriggerSystemInitializer`，Trigger 能装配但
  `TriggerSystem` 不存在 ⇒ 编辑/F6 都不派发。已注册到 EditorApp：
  编辑态禁用、`StartPlay` 启用、`StopPlay`/异常回退禁用。
- **判定框尺寸语义**：`Trigger.ShapeFollowsNodeScale` 默认 false —— `ShapeSize` 即世界像素，
  避免 Node Scale=5 时 80×80 判定框被放大成 400×400 导致“没接触也触发”；
  需要缩放跟随的场景显式勾选。
- **Transform 可编辑性**：Trigger Gizmo 只在 Trigger 焦点时绘制；Transform 手柄拾取优先，
  不再遮挡节点移动/旋转/缩放。

M2 仍需人工视觉复核：视口 Gizmo 截图级确认（自动化已验证 Provider 认领/注册；
拖拽提交走现有 SetProperty 通道）。

## 2. 当前基线

### 2.1 已具备

- 编辑器扫描 10 个引擎程序集；组件注册表只剩 `DerivedNodeTag`
  （内部标记组件）因无参构造被跳过，不影响场景创作。
- P0（模块引用/扫描/分组）、P1 首批属性标注、P2a/P2b（属性形态 + 容器树 UI）、
  P3-1 存档面板、P3-2 Tilemap 绘制、动画时间轴/状态机图、EngineSettings 已落地。
- Sprite 22 处、Text 18 处、RigidBody2D 27 处 `[SceneProperty]`，基础编辑能力较完整。
- F5 独立 Player、F6 视口预览、`game.json`、PlayerHost、原子替换输出、
  `Saves/` 保留、着色器/脚本/资源校验均已存在。

### 2.2 组件状态与收尾目标

| 组件 | 当前状态 | 收尾目标 | 优先级 |
|---|---|---|---|
| Sprite | 属性/材质/纹理/尺寸/锚点基本完整 | 可空 `SourceRectangle`/`Size2` 支持清除；纹理/材质缺失回退；MaterialParams 告警；尺寸槽默认值稳定；Gizmo 与 pivot/size 一致 | P0 |
| Text | 字体/文本/对齐/轴心/效果/材质基本完整 | 字体缺失回退；FontSize 重载稳定；Effects/RenderConfiguration 往返与可视验证；MRT 限制诊断；材质参数清理 | P0 |
| RigidBody2D | 镜像属性/碰撞形状/Gizmo/物理初始化已接 | 四种形状往返；编辑/Play Body 生命周期；Polygon/Loop Gizmo 或明确限制；单向碰撞语义；单位标注；物理调试绘制 | P0 |
| Camera2D | 属性与 Gizmo 已接 | 视口边界/主相机/像素对齐/平滑跟随的编辑期反馈 | P1 |
| Tilemap | 绘制、碰撞剖面、`.setmx`、功能组件已接 | isometric/staggered 验证；旧注释清理；大图性能基线 | P1 |
| Animation | Animator/TrackPlayer/StateMachine/时间轴/状态机图已接 | 容器属性 UI 截图复核；Tween 瞬态语义明确；边界回归 | P1 |
| Audio | AudioSource/AudioListener 属性已接 | 编辑器试听/停止/音量预听；Listener 可视化 | P2 |
| Canvas | 有 3 个标注，但自检 TODO 指出 `GetProperties(Canvas)` 返回 0 的疑点 | 复现并修复标注异常；验证 Mode/BakeWidth/BakeHeight 往返 | P2 |
| 光照/后处理 | 光照属性已标注；后处理 Pass 为内部触发体 | 光照范围叠加；后处理参数编辑或明确归图层配置 | P2 |
| Trigger / TriggerTarget | 已注册，基本无可编辑属性 | 形状投影、层/掩码/OneShot/Tag、Gizmo、事件绑定 | A1 |
| ParticleSystem | 只有 `Position` 可编辑 | Emitter/Gradient/Curve 编辑、预设、预览、纹理引用 | A2 |
| UIDesktop/GUI | 可添加，控件树不可序列化/无编辑 UI | 最小控件树属性编辑；完整布局设计器另立项 | A4 |
| Camera3D/Renderer3D | 渲染测试存在，无 3D 编辑器 | 独立 3D 技术线 | 延后 |
| AI | 空模块 | 等设计明确后再接 | 延后 |
| DerivedNodeTag | 无参构造被跳过 | 内部标记，不进入创作入口 | 不处理 |

### 2.3 当前需要优先验证的小问题

- Canvas 标注覆盖异常。
- Sprite/Text 可空属性无法清除。
- `Trigger.Shape` 是接口 `ITriggerShape`，反射不可序列化。
- `ParticleSystem.Emitters` 是运行期对象列表，不可编辑。
- `UIDesktop` 控件树没有场景资产格式。
- TextRenderer 叠加路径的 MRT 限制。
- `RigidBody2D.IgnoreCollision` 只对首次接触生效。
- 容器/嵌套属性 UI 缺少截图级视觉复核。

## 3. 两种路线对比

| 维度 | A：优先补齐组件 | B：优先升级闭环 |
|---|---|---|
| 直接收益 | 能编辑更多组件，创作面完整 | 能稳定构建、校验、打包、交付 |
| 当前瓶颈 | Trigger/Particle/GUI 专用编辑器成本高 | 仍是“复制目录 + 运行期编译脚本”，缺资源依赖/预检/发布配置 |
| 对数据契约影响 | 继续扩展 schema | 强制冻结并验证 schema，暴露引用缺失 |
| 风险 | 专用编辑器范围膨胀；做完仍难交付 | 基础设施重；资源裁剪有动态引用风险 |
| 适合 | 强依赖粒子/触发器/GUI，短期不发布 | 需要外部试玩/发布，或先稳定内容流程 |
| 建议 | B 之后的插入阶段 | 作为主线 |

## 4. 里程碑

### M0 — 组件收尾与基线冻结（约 1–2 周）

**交付**

- Sprite/Text/RigidBody2D 的边界修复清单与黄金场景往返。
- Canvas 标注异常结论。
- 容器/嵌套 UI 截图复核。
- 场景 schema 版本与旧档兼容规则。

**验收**：三个黄金场景保存 → 重开 → F6 → F5 → Player 行为一致；现有回归不降级。

**风险**：容器 UI 隐藏缺陷、可空属性写入路径、编辑/运行物理差异。

### M1 — 构建/打包/资源输出闭环（约 2–4 周）

拆成两个可独立验收的子阶段。

#### M1a 构建配置与预检（约 1–2 周）

- 项目级 `BuildProfile`：Debug/Release、目标 RID（先 win-x64）、自包含/框架依赖、
  单文件、脚本模式（明文/加密包）、是否裁剪资源、版本/产品名/图标、输出方式（文件夹/ZIP）。
- `.smgproj` 新增 `BuildProfiles` + `ActiveBuildProfile`，旧工程缺省等于当前行为。
- 构建前预检：场景/子场景完整性、入口场景、基于 `[SceneProperty(AssetType)]` 的
  纹理/字体/音频/Tilemap/动画/状态机/Shader 引用、脚本编译/危险 API、assets.json 一致性。
- 构建报告：错误/警告、文件数、体积、耗时、缺失引用列表。

#### M1b 资源依赖与发布包（约 2–3 周）

- 资源依赖图：场景/子场景/组件资产/atlas/font/shader/tilemap/anim/asm 依赖闭包。
- 脚本动态引用：默认保留全部 Content；裁剪 opt-in + allowlist + 未识别引用报告。
- 输出模式：完整复制（默认）/裁剪复制/可选 `.spak`/可选自包含 Player（先 win-x64）。
- 版本、构建信息、文件哈希写入 `build-info.json`。
- `PlayBuildService` 阶段化：预检 → 依赖解析 → 脚本/着色器 → 复制宿主/资源 →
  manifest/build-info → 校验 → 原子替换。

**验收**：同一工程产出 Debug 完整包、Release 裁剪包、Release 自包含包；
缺失引用/脚本失败 fail-fast；裁剪包通过 Player `--validate`/`--smoke`；
未启用裁剪时行为与当前一致。

**风险**：脚本动态资源名误裁、自包含体积/原生依赖、构建时间、编译环境差异。

### M2 — Trigger / TriggerTarget 完整接入（约 1–2 周）

- 可序列化形状投影：矩形/圆/多边形，不直接序列化 `ITriggerShape`。
- `Layer`/`TargetMask`/`OneShot`、`TriggerTarget.Layer/Tag` 属性。
- 视口 Gizmo：绘制/拖拽/属性双向同步。
- 事件绑定：脚本事件可发现绑定，不序列化 C# delegate。
- 旧档缺字段走默认；TriggerDemo 回归。

**验收**：不写代码即可创建“传送门 + 玩家 TriggerTarget”，Player 中 Enter/Stay/Exit 正常。

**依赖**：M0 容器/嵌套属性、M1 资产预检。

### M3 — ParticleSystem 粒子创作与预览（约 2–3 周）

- 可序列化 Emitter 数据：发射率、数量、形状、速度/寿命/尺寸/颜色曲线、Gradient、
  Additive、纹理引用；运行期仍用现有 `ParticleEmitter`。
- 粒子编辑器：Emitter 增删/复制、曲线/渐变、预设、视口实时预览、播放/暂停/清除/爆发、
  纹理选择与缺失提示。
- 与 `ParticleWorld` 全局设置协同。
- 大量发射器/全局上限的性能回归。

**验收**：编辑器内创建“火焰/烟雾/雨”并保存，F6/F5 一致；缺失纹理构建预检可见。

**依赖**：M0 容器 UI、M1 资源引用、M2 的“形状 + Gizmo + 投影”经验。

### M4 — 动画/音频/Canvas/物理可视化收尾（约 1–2 周）

- AudioSource 试听/停止/分类音量预听；AudioListener 可视化。
- Canvas 标注修复、Bake 往返、烘焙预览。
- Animation 容器 UI 截图复核；Tween 瞬态说明；边界回归。
- 视口叠加：碰撞体（含 Polygon/Loop）、触发器、光照范围、粒子发射器边界、相机视锥。
- 叠加开关统一进入 `UiFlags`，默认不影响编辑。

### M5 — GUI 最小编辑器（约 3–5 周，按需）

- 控件树场景资产格式（根/子控件 + 常见属性）。
- 控件树面板：增删/重排/选择；属性检查器编辑常用属性。
- F6/F5 按资产重建 Desktop。
- 暂不做拖拽自由布局、锚点吸附、主题可视化、复杂绑定图。
- 若目标游戏不用 StoneEngine.GUI，降级为只读控件树 + 代码配置说明。

### M6 — 持续项

构建缓存/增量复制、性能预算（帧率/内存/包体）、文档/模板/Scaffold 同步、
平台扩展（非 Windows/移动端）、3D/AI 独立技术线。

## 5. 依赖关系

```text
A0(M0) ──► B1(M1) ──► Trigger(M2) ──► Particle(M3)
   │           │
   │           ├──► Polish(M4)
   │           └──► GUI(M5，按需)
   └──► schema / 黄金场景 / 属性 UI 基础
```

- M2/M3 都依赖 M0 的容器/嵌套属性和 M1 的资产预检。
- M3 额外依赖 M1 的纹理/字体引用扫描。
- M5 依赖 M1 的 GUI 资源输出和 M4 的属性编辑体验。
- 3D/AI 不占主线资源。

## 6. 数据与公共契约

- `.smgproj` 新增 BuildProfiles/ActiveBuildProfile；旧工程缺省当前行为。
- `game.json`/`build-info.json` 增加构建 profile、版本、文件哈希、裁剪摘要；保持旧字段兼容。
- Trigger 增加形状投影；Particle 增加 Emitter 数据投影；运行期类保持不变。
- Sprite/Text/RigidBody2D 不破坏已有字段；可空清除要定义 null/空值语义。
- GUI 控件树资产单独 schema 版本。
- 构建预检与运行时绑定共用 `[SceneProperty(AssetType)]` 元数据。
- 资源依赖报告要能定位“场景/节点/组件/属性”。

## 7. 测试与验收

- ConsoleVerify：组件属性往返、Trigger 形状/掩码、资源依赖闭包、BuildProfile 序列化、
  构建报告/错误分类。
- Scaffold verify-*：宿主接线、存档、场景属性契约。
- Editor selfcheck：组件添加/编辑/保存/重开、容器 UI 截图、新面板绘制冒烟、视口叠加开关。
- Player：`--validate` 扩展为构建产物验收；`--smoke` 覆盖完整包/裁剪包/自包含包。
- 黄金工程：2D 基础、玩法（物理+Trigger+脚本）、VFX/发布（Particle+动画+引擎设置+Release）。
- 非功能：现有 ConsoleVerify 全 PASS；selfcheck 无 FAIL/异常；构建失败不破坏上一次输出；
  `Saves/` 保留；性能不劣化基线。

## 8. 主要风险

| 风险 | 影响 | 缓解 |
|---|---|---|
| schema 漂移 | 旧场景/构建包不兼容 | M0 冻结关键 schema；版本字段 + 旧档默认值 + 黄金场景 |
| 资源裁剪误删动态引用 | Player 缺资源 | 默认完整复制；裁剪 opt-in + allowlist + 未识别引用报告 |
| 自包含体积/原生依赖 | 发布失败/包过大 | 单独 profile；先 win-x64；发布 smoke；保留框架依赖模式 |
| 构建期脚本编译与运行期不一致 | 构建通过、运行失败 | 构建期 Roslyn 校验 + Player smoke；脚本包模式单独验收 |
| Trigger 形状投影过度设计 | 拖慢主线 | 只支持现有三种形状；不做通用多态序列化 |
| Particle 编辑器范围膨胀 | 工期失控 | 先 Emitter/Gradient/Curve + 预设 + 预览；不做节点式 VFX 图 |
| GUI 可视化设计器成本高 | 拖垮主线 | 最小控件树编辑；完整设计器另立项/按需 |
| 容器 UI 隐藏缺陷 | 属性编辑不可靠 | M0 截图复核 + 纯函数往返测试 |
| 编辑/运行行为不一致 | 用户信任下降 | 共享元数据/绑定器；黄金场景 F6/F5 对照 |
| 3D/AI 分散资源 | 2D 主线延期 | 明确非目标；独立排期 |

## 9. 假设与非目标

**假设**

- 主平台 Windows x64；跨平台后续立项。
- 目标游戏以 2D 为主；3D 是渲染储备，不是当前编辑器主线。
- GUI 是否进入主线取决于实际游戏是否使用 StoneEngine.GUI。
- 资源裁剪默认关闭，避免脚本动态资源名误删。
- 工期按一名资深工程师/小团队估算；可并行但遵守门禁。

**非目标**

- 通用可视化脚本/节点编程。
- 完整 3D 编辑器/3D 资源管线。
- AI 模块设计。
- 纹理压缩/音频压缩/内容管线大改（B 之后再立项）。
- 安装器、自动更新、代码签名（发布链后续）。

## 10. 头两周执行清单

1. 建立 3 个黄金工程与场景往返基线。
2. 完成 Sprite/Text/RigidBody2D 边界修复清单（可空清除、字体回退、形状往返、
   单向碰撞、物理调试方案）。
3. 复现并结论化 Canvas 标注覆盖 TODO。
4. BuildProfile/预检/资源依赖扫描技术 spike（不进入正式 UI）。
5. Trigger 形状投影 1 页设计（类型/字段/旧档兼容/Gizmo 命中）。
6. M0 门禁通过后启动 M1a：BuildProfile 数据模型 + 构建预检 + 构建报告。
