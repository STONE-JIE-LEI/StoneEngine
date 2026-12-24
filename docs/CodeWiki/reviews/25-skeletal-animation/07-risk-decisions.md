# 25-skeletal-animation.md 独立审查：许可证、范围承诺、性能预算与人工决策台账

- 审查对象：`docs/CodeWiki/25-skeletal-animation.md`（526 行；`git status --porcelain` 显示为未跟踪新文件 `?? docs/CodeWiki/25-skeletal-animation.md`）
- 审查角色：`risk-decisions`（task-7，owner=risk-decisions）
- 审查日期：2026-12-19；工作树在本次审查开始时已有 **128 项**未提交改动（`git status --porcelain | Measure-Object` 计数 = 128），HEAD = `be7683a`（2026-12-19 18:20:50 +0800）。本次只读 `docs/src/tools`，只写本报告；未回滚、未改 src/docs、未构建。
- 证据分级：**[已确认]** = 本机 `file:line` / 命令输出 / 公开来源已直接复核；**[推断]** = 由已确认事实计算或推导；**[未验证]** = 未实际运行或依赖后续实现；**[团队核对]** = 队友给出、我抽查关键行后引用。
- 约定：`25:` 表示 `docs/CodeWiki/25-skeletal-animation.md` 的行号；其余路径相对仓库根 `D:\StoneEngine`。

## 0. 执行摘要（5 行内）

1. **结论：修订后有条件通过**——不捆绑 Spine Runtimes、自研 L2 可选模块、P0–P4 分阶段的方向与仓库事实相容，文档索引已挂好；但 §9/P0/§11/§12 目前至少有 12 处与代码现状或自身互斥，**不建议按现稿直接承诺 P0/P3**。
2. **最高优先 1（高）**：`.asm` 桥接不是「抽一个 `IAnimationClipHost`」——状态机组件依赖 `Animator.Player` 的 `NormalizedTime`/`PlaybackSpeed`/4 类生命周期事件、`HasClip`、`IsFading`；`SceneStateMachineBinder` 只认 `Animator` 并逐状态装载 `.anim`；循环策略只存在于 `.anim` 的 `LoopMode`（`.asm`/`.skel` 都没有 loop 字段）。P3 验收没有「`.asm` 正向驱动骨架」用例（25:328、487-488）。
3. **最高优先 2（高）**：§12 的 `16 KB/实例` 在文档自己的 SoA 设计下就是 **≥18,880 B**（仅 `deformXY`+`worldXY` 16,384 B + 48 骨 2,496 B）；`300 角色 ≤4 ms` 与 `1024 顶点网格 30 µs/骨架` 互斥；`ConsoleVerify --bench`、DrawCall 统计、`--probe` 骨骼段均不存在；`0 B/frame` 与现有 `Node.cs:811` 每帧快照数组分配冲突（25:457-460 vs Node.cs:811）。
4. **最高优先 3（高）**：§11 把 `skeletal` 加入 `Save.Dependencies` 会让**所有启用 save 的工程**自动拉入 skeletal，与 §1「全部 opt-in / 未启用 skeletal 零变化」（25:17）、P0 验收（25:473）及 docs 计数声明冲突；§9/P0 的 `CatalogVersion 2 → 3` 已过时（现为 3，应为 4，25:392/472 vs EngineModuleCatalog.cs:57）；§8.4 的世界 RT 模板开关**已经存在**（`RenderingSettings.StencilEnabled`），真正缺口是默认关（开箱不裁剪）与验收缺失。
5. **需用户拍板共 6 项**（D1–D6，§6）：Spine 许可/夹具、Save 闭包、16 KB 内存口径、性能门禁与校准权、P3 拆分与 `.asm` 桥接范围、Spine 版本兼容承诺；其余 16 项团队可自行修订（§7）。许可证公开源已复核：方向判断正确，但表述需按 **2026-11-14 版** Spine Runtimes License 补全（§2）。

---

## 1. 最高优先级发现（按严重度）

### H1【高｜已确认】`.asm → SkeletonRenderer` 桥接是跨模块大改，不是「抽接口 + 加分支」

**文档承诺**：25:16「P3 抽 `IAnimationClipHost` 让 `.asm` 状态机同时驱动 `Animator` 与 `SkeletonRenderer`」「`.asm` 资产零改动、现有状态机回归可全额保留」；25:328「`AnimationStateMachineComponent` 从『只认 `Animator`』改为『优先 `Animator`，否则 `SkeletonRenderer`』」；25:444、487-488。

**已确认的源码事实**（`[已确认]`）：
- `AnimationStateMachineComponent` 与 `Animator` 的耦合点：`_animator.Player.NormalizedTime`（AnimationStateMachineComponent.cs:211）、`_animator.Player.PlaybackSpeed`（:380）、`_animator.Player` 的 `Started/Completed/LoopCompleted/EventTriggered`（:230-233，事件名 :248-261）、`_animator.HasClip`（:355）、`_animator.IsFading`（:367）、`_animator.CurrentClipName`（:202、:366）、`Play/CrossFade`（:372-376）、`_animator.Player` 类型本身（:220-235）；类上还有 `[DependsOn(typeof(Animator), isSoftDependency:false)]`（:23）。
- `SceneStateMachineBinder`（Animation 程序集）**只认 Animator**：无 Animator 时只加告警「状态机不会播放」（SceneStateMachineBinder.cs:53-77），并且对每个 state 的 `ClipName` 用 `rm.Load<byte[]>(clipName)` + `AnimatorClipAssets.LoadClipAsset` 当作 `.anim` 资源装入（:56-73）。文档 §9/§7.7 都没提这个 Binder 也要改。
- 循环语义只在 `.anim` 的 `AnimationClip.LoopMode`：`AnimationState` 的注释明确「循环方式由剪辑自身的 LoopMode 决定」（AnimationState.cs:7），字段只有 `Name/ClipName/Speed/RestartOnEnter`（:12-21）；`.asm` 不携带 loop；`.skel` 的 Spine 动画本身也不携带 loop（§6.1 顶层/动画字段 25:136、175-176 无 loop）。而 `SkeletonRenderer.Loop` 默认 true（25:335）。
- 状态机的退出时间/事件条件依赖 `NormalizedTime` 与 4 类事件（`ClipStarted / ClipFinished / ClipLooped / NamedClipEvent`，含 `PlayingClipName`）：AnimationStateMachine.cs:83-118、:152-154；AnimationTransition.cs:90-95；STATE 文档 `docs/CodeWiki/07-animation.md:46-56`。

**推断**（`[推断]`）：要让 `.asm` 零改动驱动骨架，`IAnimationClipHost` 至少要覆盖 `NormalizedTime`、`HasClip`、`IsFading`、带 clip 名的 4 类事件、`PlaybackSpeed` 写入，以及**每状态 loop 策略**（`.asm` 无 loop，`.skel` 无 loop；可能来自 `SkeletonRenderer.Loop`、命名/映射表或新增 `.asm` 可选字段——后者与「`.asm` 零改动」冲突）。仅列 `CurrentClipName / IsPlaying / Play / CrossFade`（25:328）不够。

**验收缺口**（`[已确认]`）：P3 交付列了「`IAnimationClipHost` 抽取 + `.asm` 状态机驱动骨架」，但 P3 验收（25:488）只写「Animation 既有状态机/事件/存档测试逐条 PASS（桥接零回归）」——没有一条**正向**断言（仅挂 `SkeletonRenderer` 的节点被 `.asm` 驱动、`ClipFinished`/`ExitTime`/`NamedEvent` 条件可迁移、既有 Animator 场景行为不变）。

**建议**：列为 P3 最高风险；补齐 host 契约清单与 Binder 改动；在 P3 验收加正向用例；并考虑 D5 拆分 P3a/P3b。已同步 runtime-core / verification / lead。

### H2【高｜已确认 + 计算】§12 预算在文档自身设计下算不平、且度量设施不存在

详见 §4。核心三点：
- 16 KB/实例：按 25:315 的 SoA（`boneIndices[]`、`localXY[]`、`weights[]`、`deformXY[]`、`worldXY[]`）每实例至少 `1024 × 2 × 4B × 2（deformXY+worldXY） + 48 × (7 局部 + 6 世界) × 4B = 16,384 + 2,496 = 18,880 B（18.44 KiB）`，**尚未计** Slot/drawOrder/动画状态/事件队列/约束/对象头。命令输出：`instanceMinBytes=18880 (18.44 KiB)`。
- 300 角色 4 ms ⇒ 13.33 µs/角色；而「1024 顶点加权网格重建 ≤30 µs/骨架」单项 ×300 = 9,000 µs = 9 ms（`perRoleUs=13.33`、`300x30us=9000us`）。除非 300 角色场景的每角色顶点数另定为 ≤256 或不含网格装配，否则两指标互斥。
- `--bench` 不存在：`Select-String -Path tools/StoneEngine.ConsoleVerify/*.cs -Pattern '--bench'` 计数 = 0；`grep DrawCalls|DrawCall` 在 `src/Engine` 命中仅注释（无统计字段）；`SceneProjectGame.DumpRenderProbe`（SceneProjectGame.cs:278-312）只统计 scene/nodes/sprites/textures/renderers，没有骨骼段。

### H3【高｜已确认】Save 闭包取舍与「全部 opt-in / 零变化」自相矛盾；CatalogVersion、文档清单、Scaffold、Player 均有漏项

- `Save.Dependencies` 现为 Audio/Animation/Particles/Physics/Tilemap/Triggers 六项（EngineModuleCatalog.cs:90-95）；`StoneEngine.Save.csproj:18-23` 静态引用各模块，`SaveSystemInitializer.cs:46-52` 逐个调用 `*SaveRegistration.CreateParticipants()`；`docs/CodeWiki/21-engine-module-config.md:44` 明确「save 的闭包较重（会带 6 个可选模块）」。按 25:443 推荐把 skeletal 加进依赖，则**所有启用 save 的工程自动启用 skeletal**，`docs/21:44,101`、`docs/22:76`、`README.md:209` 的 6→7 / 10→11 / 13→14 都要改；P0 验收「未启用 skeletal 的既有工程/测试零变化」（25:473）不再成立；且 `CatalogVersion` 会从 3 升 4，所有工程的 `GetSignature`（EngineModuleCatalog.cs:243-248）都变。
- 备选「Save 只引用程序集、不做模块目录依赖」（25:443）在现有静态登记 + 按模块裁剪下不免费：save-only 工程会删 `Skeletal.dll` → `CreateParticipants` JIT 缺 DLL；若保留 DLL，其 `[ModuleInitializer]` 自注册会绕过 `EngineModuleHost` 的隔离（module-catalog 核对并告知；见 `.temp/skeletal-review/module-catalog.md`）。要做只能改反射/懒加载并加门禁。
- **§9 遗漏**：`verify-save` 在 `tools/StoneEngine.Scaffold/Program.cs:168-178` 有一份**独立重复**的参与者清单（不含 skeletal 就测不到新参与者），§9 只写了 `SaveSystemInitializer.cs`（25:406）；`Player --probe` 无骨骼统计，§9 未列 `SceneProjectGame` 改动（25:459、478、493）。
- **§9/P0 过期**：`CatalogVersion` 现 = 3（EngineModuleCatalog.cs:57；`docs/CodeWiki/24-video-playback.md:266,357` 写明因 video 升至 3），25:392/472 仍写 2→3；应为 3→4。模块数 13→14、可选 10→11 与 EM02（Program.cs:15928-15933）是对得上的。
- **文档清单不完整**：25:407 只列「本文件、docs/CodeWiki/README.md 索引、根 README.md 特性/目录/文档索引、CHANGELOG.md」。实际至少还要改 21（:27、:44、:101）、22（:76）、07（:79）、13（参与者字段清单 §6.5）、14（:363 别名表）、15（资产种类/面板）、12（verify-save 阶段）。

### H4【中高｜已确认】§8.4 的模板 RT 前提是错的：开关/降级/自检早已存在

- 25:379 说「引擎世界层/多数 RT 默认 `DepthFormat.None`」并要「按需提供项目/渲染设置开关启用模板缓冲的世界 RT（…独立小阶段）」。事实：世界层 RT 走 `RenderTargetDesc.LdrChain` = Color+**Depth24**（RenderTargetDesc.cs:78-88）或 `HdrScene` = HalfVector4+Depth24（:94-101），**不是 `None`**（`None` 是 Canvas/UI/后处理临时 RT）；`RenderManager.cs:963-968` 已按 `RenderingSettings.Current.StencilEnabled` 选择 `LdrChainStencil` / `HdrSceneStencil` = **Depth24Stencil8**（RenderTargetDesc.cs:99-109）；`StencilEnabled` 开关早已存在（RenderingSettings.cs:83，默认 false :135），编辑器 UI 已暴露（EngineSettingsPanel.cs:195-197），自检已覆盖（EditorApp.SelfCheck.cs:1209-1245 验证 false→Depth24、true→Depth24Stencil8），设备不支持时 `GraphicsDeviceCapabilities.cs:109-120` 有降级链。
- 真正的缺口：`StencilEnabled` **默认 false**（RenderingSettings.cs:135），所以「模板可用时启用」在默认工程里永远是「不可用→告警→跳过裁剪」；P3 验收（25:488）没有 clipping 的像素用例、也没有默认关闭降级/告警的用例；25:380 的「按需开关」是重复工作。
- 另一层（render-assets 已复核，`[团队核对]`）：`RenderManager` 的 `IStencilRenderable` 是**按 renderable 整体**套单一 `StencilScope`（RenderManager.cs:1060-1084、1142-1161），表达不了骨架内部按 draw order 的 clip 切换；若 `SkeletonRenderer` 返回非 Disabled，RenderManager 会在整个 batch 外开 scope（1153-1164），而 `BatchRender` 开头的 InputTexture blit 走 `SpriteBatch` 时用 `EffectiveDepthStencilState`（SpriteRenderConfiguration.cs:55-56），StencilDepth>0 会让 blit 带模板测试/写入 → 画面/模板污染。**结论：`SkeletonRenderer` 不要实现 `IStencilRenderable`；骨架在 `BatchRender` 内部按段 `using(new StencilScope(device, mode))`，blit/任何 SpriteBatch 必须在 clip scope 之外，所有 scope try/finally dispose，batch 返回后断言 `StencilDepth==0`。** 限制：现有 `StencilStates` 固定 Reference=1 的 Write/Test/Erase（StencilMode.cs:28-67），仅单级；Spine 4.3 的 clipping `inverse` 现 enum 不支持 → 首期应列不支持（单级是否够用需实测）。

### H5【中高｜已确认】`0 B/frame` 与引擎现有每帧分配冲突

- `Node.Update` 每帧为有可更新组件的节点 `new IComponent[n]` 快照数组（`src/Engine/StoneEngine/Nodes/Node.cs:811`）；`[EventCallback]` 单参派发 `args = new object?[1]`（`src/Engine/StoneEngine.SceneAssets/ScriptEventMethodReflection.cs:297`）。runtime-core 复核并告知：按 25:458 的字面（整帧 `GC.GetAllocatedBytesForCurrentThread` 差为 0）不成立。
- 建议把「0 B/frame」限定为 **Skeletal 自有每帧路径**（逻辑与顶点装配，不含 Node 树快照与事件反射的既有分配），或明确接受引擎级改动（池化 Node 快照/事件参数，超出本模块）。P1 验收「单骨架稳态 0 分配」（25:478）同口径。引擎 `FrameProfiler` 已有 `GC.GetAllocatedBytesForCurrentThread` 用法（FrameProfiler.cs:24、228），但 ConsoleVerify 中 0 处先例。
- render-assets 复核补充（`[团队核对]`）：`SpriteRenderer.BatchRender` 本身每帧有 `ToList`/LINQ（SpriteRenderer.cs:175-179、223-224），骨架 `BatchRender` 不得照抄——这会使「0 B/frame」「300 骨架 4 ms」更难达成，需独立基准验证。

### H6【中｜已确认（公开源）】许可证方向对，但表述不完整；「clean-room」与夹具来源需处理

详见 §2：Spine 现行 Runtimes License 是「每用户自持 Spine Editor 许可」**或**「集成方持 Spine Editor 许可并遵守 Spine Editor License §2」二选一；25:54 只写前者。P2/P3 验收的「真实 Spine 角色」（25:483）与 §6.4 的「自制迷你夹具、不打入真实商业素材」（25:224）之间缺少合法夹具来源。

---

## 2. 许可证与外部引用核查

### 2.1 结论表（公开来源，检索日 2026-12-19）

| 文档说法（25:52-61） | 公开源核实 | 判定 |
|---|---|---|
| spine-runtimes（spine-csharp / spine-monogame / spine-unity）为 Spine Runtimes License；「可免费集成评估；每个最终用户需持有自己的 Spine Editor 许可；分发含运行时的产品时集成方需相应许可；与 MIT 默认捆绑不兼容」 | 官网现行 `Spine Runtimes License Agreement`（**Last updated November 14, 2026**）：可集成/衍生，前提 (a) 每个用户自持 Spine Editor 许可——**除非**集成方已按 Spine Editor License §2 持证；(b) 产品不替代 Spine Editor 的编辑功能；(c) 任何再分发须附本许可与版权声明；定义「user = 除集成/评估 Spine Runtimes 之外使用产品的人或实体」。仓库 4.2 分支 `LICENSE` 仍是 **April 5, 2025** 版（URL 指向 `spine-editor-license` 的 Section 2 路径）。Spine Editor License（Last updated December 11, 2026）§2 允许持证集成方在满足 2.1(a)(c)/2.2/2.3 时**无需每个用户各自持证**。 | **基本属实但需补全**：25:54 漏了「集成方持 Spine Editor 许可」这条替代路径；未注明版本/日期，且官网版与 4.2 仓库版文字不同。结论「不捆绑、不依赖」正确。 |
| NuGet `Spine` 2.1.18：2015 年发布，.NET Framework 2.0，过时，不使用 | NuGet registration：2.1.18 published **2015-03-13**；`.nuspec` 的 releaseNotes = 「Release build for .NET 2.0 of version 2.1.18 (2015-03-13)」。包列表还有 2.1.18.1（同日）与 3.3.0（2016-09-21）。 | **已确认**（可补一句最新仅到 3.3.0/2016）；结论成立。 |
| DragonBonesCSharp（GitHub）MIT；活跃度/版本需再核实；二期可选导入源；不默认依赖 | GitHub API：`DragonBones/DragonBonesCSharp`，`license.spdx_id = MIT`，`archived=false`，创建 2016-09-02，**最后 push 2026-05-08**，586 stars、52 open issues。 | **已确认**；不是停更项目，「需再核实」可改成上述事实；仍不建议默认依赖（拖入另一套运行时与另一生态）。 |
| OpenBone（`OpenBone.Runtime`/`OpenBone.MonoGame` NuGet）MIT；较新，稳定性/长期维护需评估；观察/参考，不默认依赖 | GitHub API：`UXCentury/open-bone`，MIT，**创建 2026-11-08**，最后 push 2026-12-19，78 stars。NuGet：`OpenBone.Runtime` 首版 0.3.0 于 **2026-11-11**，到 0.4.21 共 **23 个版本**，最新 0.4.21 发布于 **2026-12-19**（预 1.0、五周内 23 版）。`OpenBone.MonoGame 0.4.21` 的 net8.0 依赖含 `MonoGame.Framework.DesktopGL >= 3.8.6.1`、`OpenBone.Scripting.Jint`、`FontStashSharp.MonoGame`；本引擎用 `MonoGame.Framework.WindowsDX`（THIRD-PARTY-NOTICES.md:25）。 | **已确认**「很新、不稳」；「不默认依赖」正确，且若将来考虑依赖，**DesktopGL vs WindowsDX** 的图形后端冲突要先解决（文档未提）。 |
| 引擎内 `SpriteBatchExpansion`/`Lerpers` 自有；算法公开文献自研 | 未逐一核对代码来源；文档自述。 | **未验证**（本次非代码审计重点）。 |
| 「clean-room 自研运行时」（25:11）与「参考 Spine 的公开设计方法与数据模型（不复制源码）」「仅作设计/数学参考」「用 MIT 项目的实现细节做交叉验证」（25:54、61） | 「clean-room」是法律术语，要求规格与实现隔离（实现者未接触目标源码）。文档同时允许用 Spine 数据模型/运行时设计作参考、并说「参考公开设计方法」，与严格 clean-room 的通常含义不一致。 | **风险（推断）**：若无隔离流程，建议去掉「clean-room」措辞，改为「独立实现、不复制源码」，并把参考来源/是否看过源码登记下来；若坚持 clean-room，则需书面流程与人员隔离。非法律意见。 |
| 「许可证文本与来源在启用任何第三方代码前先登记到 `THIRD-PARTY-NOTICES.md`」（25:61） | `THIRD-PARTY-NOTICES.md`（1-42 行）目前只有字体 + Build/运行时 NuGet（MonoGame/SharpDX/FFmpeg 等），**无 Spine/DragonBones/OpenBone 条目**。 | **已确认且自洽**（当前不启用第三方代码，无需登记）。一旦引用任何第三方代码/文档片段，必须新增条目。 |

### 2.2 对许可证段落的修订建议（团队可改，D1 除外）

1. 25:54 改为引用**日期与 URL**：`https://esotericsoftware.com/spine-runtimes-license`（Last updated 2026-11-14），并写明两条合规路径：默认「每个用户自持 Spine Editor 许可」；或「集成方持 Spine Editor 许可 + 遵守 Spine Editor License §2」。注明仓库 4.2 `LICENSE`（2025-04-05）文字不同，实施前按上线日重新核对。
2. 不捆绑不依赖的结论保留；但**导入 Spine 导出数据**的产品仍需在文档/导入菜单/发布说明加用户提示：「使用 Spine 导出的资源需要有效的 Spine Editor 许可证；本引擎不包含 Spine Runtimes」。是否采用「Spine 兼容」文案、是否需商标/法务审查，属 D1。
3. 25:11/61 的「clean-room」措辞按 §2.1 最后一行处理。
4. 25:56 的 DragonBones「活跃度需核实」改成已核实事实；25:57 的 OpenBone 改成「2026-11 新建、预 1.0、活跃但极新，且 MonoGame 绑定依赖 DesktopGL 与本引擎 WindowsDX 不一致」。
5. **取证缺口**：25:483（P2 验收「导入的**真实** Spine 角色」）与 25:224（「测试使用自制的迷你 Spine 导出夹具，不打入真实商业素材」）不一致。需要有人用合法 Spine Editor 制作并提交 1 个原创 4.x 夹具（D1），否则 P2 验收不可执行；或把「真实」改成「自制的 4.x 结构夹具」。

---

## 3. 范围 / 阶段承诺一致性 sweep（P0–P4 交付 vs 验收 vs §9/§12）

### 3.1 已核对为一致（正面清单，`[已确认]`）

| 文档说法 | 证据 |
|---|---|
| 状态「策划/待评审」、无 `StoneEngine.Skeletal` 实现 | `glob **/*Skeletal*` 0 文件；`src/Engine/StoneEngine.sln` 无新工程；`EngineModuleIds` 无 `Skeletal`（EngineModuleCatalog.cs:8-23） |
| 模块数 13 → 14、可选 10 → 11；EM02 断言 `OptionalIds.Count == 10` → 11（25:392、404、472） | EngineModuleCatalog.cs:59-96 共 13 项（3 必需 + 10 可选）；ConsoleVerify Program.cs:15928-15933 断言 `== 10` 且含 `video` |
| 新增文档编号 25 已进索引 | README.md:266；docs/CodeWiki/README.md:33、:48 |
| `--shot`/`--probe` 存在，P1 可用 | StoneEngine.Player/Program.cs:106-119；SceneProjectGame.cs:278-312 |
| ConsoleVerify 允许按主题拆文件（P1 的 `SkeletalTests.cs` 可行） | `tools/StoneEngine.ConsoleVerify/` 已有 `AITests.cs`、`VideoTests.cs` 与 `Program.cs` 并列 |
| `SceneSkeletonBinder` 放在 Skeletal 程序集但用 `StoneEngine.SceneAssets` 命名空间（25:409） | 先例：`StoneEngine.Video/SceneVideoBinder.cs:7` `namespace StoneEngine.SceneAssets`；`SceneStateMachineBinder.cs:8` 同 |
| Save 参与者模式（P3） | Save.csproj:18-23 + SaveSystemInitializer.cs:46-52 的静态注册模式；`ISaveParticipant`/`SaveParticipantBase` 在 Core/Save |
| `[ModuleInitializer]` 自注册 + `OnResourceManagerInitializing` 登记加载器（25:394） | 先例见 docs/CodeWiki/21-engine-module-config.md:201-207（Video 模块） |

### 3.2 互斥 / 漏项清单（需在评审修订中处理）

| # | 位置 | 问题（已确认） | 严重度 | 归属 |
|---|---|---|---|---|
| S1 | 25:392、472 vs EngineModuleCatalog.cs:57、docs/24:266 | `CatalogVersion` 现为 **3**，文档写「2→3」「版本 3」；应为 **3→4**，P0 条目同步 | 高（直接写错） | 团队修 |
| S2 | 25:17、473 vs 25:443、EngineModuleCatalog.cs:90-95、Save.csproj:18-23 | 加入 `Save.Dependencies` 后 save 工程自动带 skeletal → 「全部 opt-in / 未启用 skeletal 零变化」只在「未启用 save」时成立；P0 验收与 EM02 改写（Program.cs:15928）也自相矛盾 | 高（口径） | D2 用户 + 团队改文 |
| S3 | 25:443 vs 25:406、487 | §11 推荐把 skeletal 加入 Save.Dependencies，但 §13 **没有任何阶段**明确何时加；§9 只写 `SaveSystemInitializer`。若 P0 加 → P0「零变化」失败；若 P3 加 → 需在 P3 重跑零变化/裁剪断言 | 中高 | 团队修（建议标 P3） |
| S4 | 25:406 vs tools/StoneEngine.Scaffold/Program.cs:168-178 | §9 漏了 Scaffold `verify-save` 自己的重复参与者清单与 Scaffold.csproj 的 ProjectReference；不改则新参与者永远不被 verify-save 测到 | 中高 | 团队修（补 §9） |
| S5 | 25:459、478、493 vs SceneProjectGame.cs:278-312；`--bench` 0 处、DrawCalls 仅注释 | P1/P4 验收依赖 `--probe` 的骨骼统计与 `--bench`，§9 无 Player/`--probe` 改动项，也无骨架统计字段的产出阶段 | 高 | 团队修 + §4 |
| S6 | 25:407 文档行 vs docs/21:27,44,101、docs/22:76、README:4,100,209、docs/07:79、docs/13:215、docs/14:363、docs/15、docs/12 | 文档行只列 4 个文件；实际至少 8 个文档会失真/漏新内容（21 的可选模块数 10→11、「已启用 N / 13」→14、save 闭包 6→7；22 的「10 个可选模块」；README 的功能表/分层图/「其余 10 个可选模块」；07 状态机「依赖 Animator」等） | 中 | 团队修 |
| S7 | 25:259 vs 25:317 vs 25:482 | `LinkedMesh` 归属矛盾：§7.3 写 **P3**，§7.6 写 **（P2）**；P2 交付（25:482）未列 LinkedMesh，P2 导入只承诺 region/mesh/约束/基础时间轴。建议统一 **P3** | 中 | 团队修 |
| S8 | 25:259 vs 25:482-483、25:285-288 | `PathAttachment`（§7.3 列 **P3**）与 P2 交付「Path 求解器」+ P2 验收「Path 采样对照参考点」矛盾：没有 PathAttachment 数据 P2 无法实现/验收。建议 **PathAttachment 数据归 P2**（完整导入仍 P3），或把 Path 整体挪 P3 | 中高 | 团队修（diagram 同报） |
| S9 | 25:304 vs 25:482 | §7.5 把 `Inherit` 时间轴标 P2，但 P2 交付清单没有它；需补进 P2 或改标 P3 | 低中 | 团队修 |
| S10 | 25:99 vs 25:492 | `templates/SkeletalDemo/` 在 §5.1 写「P3+ 演示/回归工程」，P4 交付才要求；P3 交付/验收均无 demo。建议统一 P4（或删 P3+） | 低 | 团队修 |
| S11 | 25:477、483、487、492-493 | SKEL 编号只给 P1 `SKEL01–12`、P2 `SKEL13–30`；P3/P4 未预留区间。P3 已要求 `SKEL_ALL_PASS`，P4 又新增 `--bench` 与测试，却没有 P4 的聚合 PASS 标记/编号规则 | 中 | 团队修（verification） |
| S12 | 25:117 vs 25:265（diagram） | §5.2 写死「Transform → IK → Path → Physics」，§7.4 却按 `(updateOrder, 数据顺序)` 稳定排序。应把类型顺序降为「常见默认配置示例」，显式 tie-break；`IkChainSolver`（25:278）不进约束链 | 中 | 团队修 |
| S13 | 25:110、232 vs 25:196、337、340（diagram） | Atlas 归属矛盾：§5.2/§7.1 说 `SkeletonData` 含 Atlas 区域表；§6.2 说 `SkeletonAtlas` 是独立 CPU 数据、§7.8 用 `rm.Load<SkeletonAtlas>` 并暴露 `Atlas` 成员。建议：`SkeletonData` 仅存 `AtlasName`，区域表归 `SkeletonAtlas`（加载器、池化、存档边界更清楚） | 中 | 团队修 |
| S14 | 25:379-380 vs RenderingSettings.cs:83,135、RenderManager.cs:963-968 | §8.4 的「需提供模板 RT 开关 / 默认 `DepthFormat.None`」与现状不符（见 H4） | 中高 | 团队修 |
| S15 | 25:483 vs 25:224 | P2 验收「真实 Spine 角色」vs「自制迷你夹具、不打入真实商业素材」；缺合法夹具来源（见 D1） | 中 | D1 用户 + 团队改验收 |
| S16 | 25:444 | §11 承诺 `ScriptApiDocGen` 按 XML 文档生成脚本 API，但 P1–P4 交付/验收都没提它；`ScriptApiDocGen` 是否覆盖可选模块（skeletal）需确认 | 低中 | 团队修（补阶段/验收或删承诺） |
| S17 | 25:478 vs Node.cs:811、ScriptEventMethodReflection.cs:297 | P1 验收「单骨架稳态 0 分配」若按真实场景/事件派发测，与引擎既有每帧分配冲突（见 H5）；需限定口径 | 中高 | 团队改口径（D4 一并） |
| S18 | 25:394、404 | `EngineModuleCatalog`「Dependencies=[animation]」正确；但 P0 清单里「更新 EM02 为 11」与 EM06（Program.cs:15945-15949）缺 skeletal 正向断言；`MB08/MB16` 的未启用模块裁剪清单（Program.cs:16339、16390）需扩展以覆盖 skeletal（P3 提到 MBV，但没点名 08/16） | 低中 | 团队修（verification） |
| S19 | 25:475-493 vs 25:468 | 每阶段收尾都要求 `verify-save`/ConsoleVerify/构建；但未给 P2/P3 的 `--probe` 用例、像素对拍工具（见 §8 M6） | 中 | 团队修（verification） |

### 3.3 按阶段核对（交付 → 验收 → §9/§12）

| 阶段 | 交付 vs 验收是否齐全 | §9 / §12 对齐 | 缺口 |
|---|---|---|---|
| **P0**（25:472-473） | 交付含「版本 3」→ 错（应 4）；验收「未启用 skeletal 的既有工程/测试零变化」与 EM02 改写/未来 Save 闭包冲突 | §9 的模块、EM02 对上；缺 Save.Dependencies 决定的阶段标注 | S1、S2、S3；`verify-save` 新增参与者在 P3 而非 P0（可） |
| **P1**（25:477-478） | 交付覆盖 Region 闭环、单轨状态、renderer、binder、installer；验收含视口/Player、像素对拍、0 分配、既有测试 | `--shot/--probe` 存在；但 §9 无 `SceneProjectGame` 探针改动；`--bench` 不在 P1 | S5、S17；像素对拍无工具/夹具（M6）；无 `SceneSkeletonBinder`/Player 装配的硬验收（只有「动起来」） |
| **P2**（25:482-483） | 交付覆盖 Mesh/约束/皮肤/多轨/最小导入；验收有 IK 容差、Path 参考点、混合/事件边界、0 分配、既有 Animation PASS | 与 §7.3/§7.6/§7.5 的 LinkedMesh/PathAttachment/Inherit 冲突；`--probe` 像素对拍依赖 P1 未列探针；`真实 Spine 角色` 夹具无来源；SKEL13–30 已预留 | S7、S8、S9、S15；M11 |
| **P3**（25:487-488） | 交付 9 大块（物理、裁剪、混合、状态机桥、事件、存档、完整导入、导入菜单、MBV）；验收只覆盖 Animation 回归、物理确定性、混合像素、存读档、三包裁剪、verify-save | §9 的 Save 行、导入行、MBV 行有；缺 Scaffold、Player、`--probe`；CatalogVersion 文案过时 | **验收缺**：`.asm` 正向驱动（M1）、`[EventCallback]` E2E（M2）、clipping 像素/降级（M3）、完整导入转换报告（M4）；P3 体量风险（D5）；未定义 P3 的 SKEL 编号；`SKEL_ALL_PASS` 后 P4 再加测试的聚合语义未定 |
| **P4**（25:492-493） | 交付：面板、DebugDraw、.skelb、缓冲优化、SkeletalDemo、--bench、文档；验收：面板自检、.skelb 往返、§12 全预算、压力场景、全量回归 | §9 无 `--bench`/`--probe`/Player 改动；docs 清单不全；SkeletonDemo 归阶段冲突；`--bench` 尚无实现 | **验收缺**：面板功能（皮肤/插槽/事件/时间轴/开关）与 DebugDraw（M5）；§12 协议（M7/M8）；文档索引实际更新项的检查 |

---

## 4. 性能预算与内存目标：逐项可验证性

| 指标（25:452-462） | 文档口径 | 可验证性判定（已确认/推断） | 问题与修订建议 |
|---|---|---|---|
| 数据加载 200KB `.skel` JSON 解析+构建 <15 ms | 预热后中位数 | **部分可验证**；无夹具内容定义、无 N/方差/参考机 | 指定固定 200KB 夹具（生成脚本或入库）与 N（如 ≥20 次中位数）、流程（GC 前后、是否含文件 IO）；与「实现首版后校准」绑定 |
| 单骨架 Update 64 骨+2 IK+1 Transform+1 Path 无网格 ≤20 µs | 10k 次 Stopwatch | **可验证，但预算偏紧**；无参考机 | 明确 warm-up/JIT、迭代内不分配、取中位数/分位；把 20 µs 与 300 角色场景的 13.3 µs/角色预算并列做可行性复核 |
| 加权网格重建 1024 顶点 ×≤4 影响 ≤30 µs/骨架 | 同上 | **可验证**；但与 300 角色 4 ms 冲突（见下） | 300 角色场景必须写明每角色顶点数；若 300 个都是 1024 顶点，重建单项=9 ms，须删该组合 |
| 300 个 48 骨角色同屏（单图集）CPU 合计 ≤4 ms/帧（只算 Update+顶点装配） | 无头逻辑基准 | **不可验证**（场景未定义）；**与 30 µs 指标互斥**（已计算） | 固定 fixture：每角色骨数（48）、顶点数/影响数、约束数、是否含状态机；删「只算」的歧义；给出目标机 |
| 稳态分配 **0 B/frame**（600 帧 `GC.GetAllocatedBytesForCurrentThread` 差为 0） | 无头回归断言 | **与现有引擎实现冲突**（`Node.cs:811` 每帧 `new IComponent[n]`；`ScriptEventMethodReflection.cs:297` `new object?[1]`）；裸 0 也受 JIT/诊断/首帧影响 | 改为「Skeletal 自有逐帧路径 0 B」并以独立计数/仅包住骨架 Update+装配；预热 ≥600 帧后再测；或者接受引擎级池化作为前置任务（超出本模块）；不要用 `Console.WriteLine` 等混入测量 |
| GPU 提交：相邻同键合 1 段；整屏示例 ≤2 draw call | `SkeletalMeshRenderer` 统计 + Player `--probe` | **不可验证**（无计数设施、无 fixture 定义） | 在 `SkeletalMeshRenderer` 加 `LastFrame*` 计数（25:364）并由 Player `--probe` 打印（§9 补）；定义 fixture：单图集/单混合/无裁剪/N 个骨架同屏 → 断言段数=1、draw=1（或 ≤2）；多页/裁剪/不同混合另立断言与上限；当前 `DumpRenderProbe` 无此输出 |
| 实例内存：`SkeletonData` 100 实例共享；每实例 ≤16 KB（48 骨+1024 顶点网格缓冲） | 内存快照/计算断言 | **在文档自身设计下不可达**（≥18,880 B，见 H2）；计算依赖 `worldXY[]` 是否 per-instance | 二选一口径：① 拆成「逻辑状态 ≤16 KB（不含网格缓冲）」+「顶点缓冲按 B/顶点另计」；② 保留 16 KB 并改数据结构（worldXY 移入 renderer 共享暂存、bone/slot 全 SoA、deform 仅按需分配）。另补「100 实例只 1 份 SkeletonData」的引用计数/共享断言 |
| 物理子步：每帧 ≤4×(1/120s)，30/60/144Hz 终态误差 ≤1e-2 | 确定性回归 | **不可验证**：无参照基准、无量纲、无对齐协议；且「溢出丢弃」（25:296）意味着丢时间，与确定性自相矛盾 | 定义协议：同一模拟时长 T、末帧 flush 余量（或同一整数步数）、比较变量（骨世界变换？通道 u/ω？）与单位；用 120Hz 步进解或解析解作 reference；说明 30Hz=4 步无余量、60Hz 累加、144Hz 余量如何对齐。runtime-core 指出「丢步即时间被丢，30/60/144Hz 不可能一致」；`FixedStepAlpha` 是 EngineGame 60Hz 固定步余量（EngineGame.cs:157-167）不是骨架 1/120 累积器 |
| 压力场景：300 骨架 60 FPS，托管内存 <250 MB | 沿用引擎 F3/Profiler 基线 | **不可验证**：无参考机/分辨率/测量方法（GC.GetTotalMemory? WorkingSet? 何时采样？）；与「300 角色 ≤4 ms」是否同一场景未说明 | 固定 SkeletalDemo 场景、窗口/分辨率、VSync/帧率测量窗口（如 10s 平均）；写明内存定义与基线（空场景/无骨骼时）；与 4 ms CPU 断言对齐 |

**预算治理（`[已确认]` 文档缺口）**：
- 25:450 说「由 `ConsoleVerify --bench` 实测打印，超预算即失败」：`--bench` 在 ConsoleVerify 0 处（命令输出）、没有 skeleton bench 断言代码；`Check(...)` 的 PASS/FAIL 机制需要把 budget 断言并入且要非零退出码。
- 25:450「数值在实现首版后可按实测校准一次，但不得放宽数量级」：没有校准批准人、记录位置、是否可下调/上调、与 P4 验收先后关系。属 D4。
- 25:450「Release / x64 桌面」不是可复现硬件口径；至少记录 CPU 型号/内存/OS/.NET 8/电源模式/无调试器。

---

## 5. 跨模块兼容风险（摘要，证据见上）

| 风险 | 触发点 | 影响 | 缓解 |
|---|---|---|---|
| `.asm` 桥接改 Animation 模块内部 | AnimationStateMachineComponent 的 9 处 Animator 内部依赖 + SceneStateMachineBinder + loop 策略缺失 | P3 工期、既有状态机回归、`.asm` 语义（ClipFinished/ExitTime） | 扩 `IAnimationClipHost` 契约；改 Binder；加正向验收；D5 拆 P3b；先做设计 RFC 再改代码 |
| RT 模板与 `IStencilRenderable` | `RenderManager` 按 renderable 套 scope（1060-1084），骨架需段内状态 | clipping 行为/批次边界；默认 StencilEnabled=false 导致不生效 | 段内 scope；测试两态；文档告知要开 `StencilEnabled`；不改 RenderManager 的全局 scope 语义 |
| Save 闭包 | Save.Dependencies 或静态引用 | save-only 工程删 DLL → 缺 DLL/或隔离被绕过；依赖闭包计数/文档/测试 | D2 用户拍板；无论哪种要补 EM06 正向、MBV、docs |
| CatalogVersion 3→4 | 所有工程 `GetSignature` 改变（EngineModuleCatalog.cs:243-248） | 下次构建缓存失效；「零变化」不是字面成立 | 文档写明；构建缓存重建可接受；测试不要写死 3 |
| `--probe`/`--bench` 新设施 | Player 是宿主（Player.csproj 全量引用模块），`SceneProjectGame.DumpRenderProbe` 需加骨骼段 | P1/P4 验收无法取证 | 走模块 hook（`IEngineModule.OnTick`/静态统计接口）避免 Player 直接引用 Skeletal 类型；或 Player 已引用全部模块（Player.csproj:7-25 含 Video 等）可接受的方案需确认（不要给必要模块加可选 ref，docs/21:230） |
| 文档漂移 | 见 S6 表 | 实现后文档与代码不一致（当前就已知 21/22/README 三处数字将过期） | 把 §9 文档清单扩为 21/22/07/13/14/15/12 + README + 根 README + CHANGELOG；P0 就更新计数 |

---

## 6. 需用户拍板的决策台账（仅 6 项；其余见 §7）

> 每项：推荐 / 替代 / 后果 / 若默认不拍板的暂定选择 / 最晚决定时点。团队可自行核查或修正的问题一律不在本表（见 §7）。

### D1 — Spine 生态姿态：许可声明、品牌文案与合法测试夹具来源

- **为什么必须用户定**：涉及法务/商标/采购（Spine Editor 许可）与商业承诺，团队无权决定；不是代码能查出的结论。
- **已确认事实**：现行 Spine Runtimes License（2026-11-14）：默认每用户自持 Spine Editor 许可，**或**集成方持 Spine Editor 许可并满足 Editor License §2；再分发须附许可/版权声明（§2.1）。本仓库不捆绑时仅作为导入格式兼容，但使用 Spine 导出数据的用户仍需有效 Spine Editor 许可；P2 验收要「真实的 Spine 角色」夹具（25:483），而 §6.4 只承诺自制迷你夹具（25:224）。
- **推荐**：维持「不捆绑 Spine Runtimes」；保留导入但加「用户需自备 Spine Editor 许可」的文档/菜单/发布说明声明，并让法务审一次「Spine 兼容」文案；由团队用合法许可的 Spine 4.x 制作 1 个原创夹具入库（或把验收改成「自制 4.x 结构夹具」，不写「真实」）。删「clean-room」表述或落实隔离流程。
- **替代**：(a) 集成官方运行时（不兼容 MIT，需采购/法务审查，分发条件变化——不推荐）；(b) v1 不做 Spine 导入，只做自研格式（法务/夹具成本最低，但失去生态卖点）；(c) 只是文档用「Spine 4.x 兼容导入」但不提供官方跳转/许可提示（法律风险高）。
- **后果**：推荐=法务成本小、保留卖点、增加一份许可提示与 1 个夹具；选 (a) 会改变许可/分发模型；选 (b) 抽掉 v1 核心卖点。
- **不拍板的暂定选择**：按推荐执行（不捆绑 + 补声明 + 用合法原创夹具）；P2 的「真实 Spine 角色」验收暂缓，直到夹具来源确定。
- **最晚决定时点**：P2 开始前（夹具与导入实现）；发布前完成文案/法务。

### D2 — 是否把 `skeletal` 加入 `Save.Dependencies`（save 工程是否自动带骨骼）

- **已确认事实**：现 `Save.Dependencies` = 6 个可选模块（EngineModuleCatalog.cs:90-95）；Save.csproj:18-23 静态引用 + SaveSystemInitializer.cs:46-52 静态调用，依赖表是它们的闭包；docs/21:44 写「save 闭包会带 6 个可选模块」。加入 skeletal 后变 7，所有 save 工程自动启用 skeletal（Animation 已在内，故只多 skeletal 及其产物）。备选「只引用程序集、不加依赖」会导致 save-only 裁剪删除 Skeletal.dll → `CreateParticipants` 缺 DLL；若保留 DLL 则 ModuleInitializer 绕过 `EngineModuleHost` 隔离（module-catalog 核对）。
- **推荐**：**加入 `Save.Dependencies`**（与文档 §11 推荐一致；保持「静态登记 + 依赖闭包」的现架构），并把 `Save.Dependencies`/EM06 改动明确标在 **P3**（不是 P0，避免 P0「零变化」提前失败）；同步改 docs/21:44,101、docs/22:76、README:209、EM06 正向断言（Program.cs:15945-15949）、MBV/MB08/MB16。
- **替代**：(a) 不加依赖，Save 的 Skeletal 参与者改反射/条件登记（`Type.GetType`/懒加载）并加隔离门禁——skeletal 保持严格 opt-in，但破坏「不反射扫描可选模块」的约定、代码更复杂；(b) v1 不提供骨骼存档（P3 砍掉 Save 部分；状态由脚本存）——save 不带 skeletal，但文档 §4/§11 范围要缩。
- **后果**：加入→save 用户多 1 个托管程序集 + 内嵌 shader（体积待 P3 实测；不是 native/FFmpeg 级）；「未启用 skeletal 零变化」只对未启用 save 的工程成立。不加→需额外机制或砍功能。
- **不拍板的暂定选择**：**加入**（采用推荐），并在 P3 完成闭包/裁剪/文档更新；P0 不改 Save 依赖。
- **最晚决定时点**：P3 开始前（若要严格 opt-in，应在进入 P3 前改为反射方案）。

### D3 — 每实例 16 KB 内存预算：重定义口径还是改数据结构

- **已确认事实 + 计算**：按 25:315 的 SoA，1024 顶点 × 2 数组 × 2 float × 4 B = 16,384 B；+ 48 骨 × (7 局部 + 6 世界) × 4 B = 2,496 B → **≥18,880 B（18.44 KiB）**，尚未计 Slot/drawOrder/状态/约束/对象头（命令输出 `instanceMinBytes=18880 (18.44 KiB)`）。若 `worldXY` 改放 renderer 共享暂存则可能落回 16 KB；当前文字没有说明。
- **推荐**：把 §12 行拆成两个可验证预算：①「每实例逻辑状态（骨+槽+drawOrder+状态/轨道+约束+事件队列，不含网格顶点缓冲）≤16 KB」；②「网格缓冲按顶点单列（例如 ≤24 B/顶点，1024 顶点 ≤24 KB；worldXY 若入共享暂存则不计）」；合计 1024 顶点满配角色 ≤约 48 KB/实例，仍可满足 300 角色 <250 MB。
- **替代**：(a) 保留 16 KB 硬上限并改造数据（全 SoA、worldXY 写共享暂存、按需 deform、限制每实例 1 网格）——工作量/复杂度上升，且 1024 顶点 + deform 仍可能爆； (b) 把预算改成「按实测中位数 + ≤32 KB/48 骨无网格」等可实现数值（需要一次基准）。
- **后果**：拆口径→改文档与断言（团队可随 P2 做）；不改→P4 必失败或被迫临时放水，破坏「超预算即失败」的公信力。
- **不拍板的暂定选择**：按推荐口径改写（逻辑状态 ≤16 KB + 顶点缓冲另计）；P2 加权网格实现前以实测收紧/确认顶点单价。
- **最晚决定时点**：P2 加权网格实现前。

### D4 — 性能门禁口径、参考机与「校准一次」的权限

- **已确认事实**：`--bench` 不存在（ConsoleVerify 0 处）；无 DrawCall 统计；`--probe` 无骨骼段；`GC.GetAllocatedBytesForCurrentThread` 仅在 FrameProfiler（FrameProfiler.cs:24,228）有用例；「Release / x64 桌面」无型号/OS/.NET/调试器；「预热后中位数」无 N/方差；300 角色场景无每角色顶点数；「整屏示例」无 fixture；「30/60/144Hz 终态误差 1e-2」无 reference/单位/对齐协议；「0 B/frame」与 Node.cs:811 冲突；「可校准一次」无批准规则。
- **推荐**：在 §12 前增加「基准协议」小节：(1) 参考机型号（CPU/内存/OS/.NET 8/Release x64/无调试器）；(2) 固定 fixture 与 300 角色场景（48 骨 + 每角色 ≤N 顶点，例如 256，或明确不含网格）；(3) 每项 ≥20 次、预热 ≥50 次、取中位数与最差（p95），打印机器名与原始样本；(4) `ConsoleVerify --bench` 超限时打印 `SKEL_BENCH_FAIL` 并以非零退出；通过 `SKEL_BENCH_PASS`；(5) 校准只允许**下调/收紧**或在 P4 首版前经用户书面批准并记入 CHANGELOG（不得放宽数量级）；(6) 0 B/frame 限定为 Skeletal 自有路径。
- **替代**：(a) 预算仅作目标、不做 CI 硬门禁（降低可信度，但省基准设施）；(b) 原样硬上（P4 高风险失败/无法复现）；(c) 用「同机同次相对基线」代替绝对毫秒（可移植但验收语义变弱）。
- **后果**：硬门禁→需固定参考机/CI 时长；软目标→失去「超预算即失败」承诺；相对基线→阈值不再是绝对毫秒但可比。
- **不拍板的暂定选择**：采用推荐（硬门禁 + 参考机 + 仅收紧校准）；若短期无参考机，暂用「同一台开发机记录型号与原始样本 + 相对基线」。
- **最晚决定时点**：P4 前；其中 300 角色场景定义最好在 P2 性能设计前定。

### D5 — P3 范围与 `.asm` 桥接的交付方式

- **已确认事实**：P3 同时包含 9 大块（Physics、Clipping、全混合/双色、IAnimationClipHost/.asm、EventDispatcher+[EventCallback]、存档、完整导入、编辑器导入菜单、MBV+SKEL_ALL_PASS；25:487）。其中 `.asm` 桥接需要改 Animation 的 `AnimationStateMachineComponent`（9 处 Animator 依赖）、`SceneStateMachineBinder`（只认 Animator、逐状态载 `.anim`）、`IAnimationClipHost` 契约（缺 NormalizedTime/HasClip/IsFading/事件/loop），并新增 loop 策略；属于跨模块大改。P3 验收却没有正向 `.asm→骨架` 用例。
- **推荐**：保持 v1 范围，但把 P3 拆为 **P3a**（Physics、Clipping、混合/双色、EventDispatcher、存档、完整导入、导入菜单）与 **P3b**（`IAnimationClipHost` + `.asm` 桥接，独立验收：仅 `SkeletonRenderer` 的节点由 `.asm` 驱动、ClipStarted/ClipFinished/ExitTime/NamedEvent 迁移、既有 Animator 回归不变）；或把桥接降为 P4/v1.1，v1 先只交付 `SkeletalAnimationState` 的多轨/交叉淡化（对多数项目已足够）。
- **替代**：(a) 按现表硬做 P3（集中风险，可能拖期且联调才暴露桥接缺口）；(b) 彻底砍掉 `.asm` 桥接（缩小 v1 承诺，但少一块『深度集成』卖点）；(c) 保留桥接但只支持 loop 状态（不支持 one-shot/事件条件）——需明确并在验收中写明。
- **后果**：拆阶段→多一个验收门/里程碑，但风险可控、可独立回滚；不拆→P3 成为大爆炸阶段，影响「每阶段独立可构建、可验证」（25:466）。
- **不拍板的暂定选择**：拆 P3a/P3b（桥接归 P3b，仍属 v1）；同步扩 `IAnimationClipHost` 契约、改 Binder、补 M1 验收。
- **最晚决定时点**：P2 结束前。

### D6 — v1 对 Spine 版本兼容的承诺范围（4.0–4.3 全量 vs 4.2/4.3 优先）

- **已确认事实**：25:72、216、224 承诺 4.0–4.3 字段子集+每版本黄金夹具；不同版本字段差异需要 4 套夹具与导入适配（4.3 已发布，站点有 Spine 4.3）。这是测试矩阵/维护成本，不是纯技术问题。
- **推荐**：对外承诺「**4.2、4.3 为主支持（有黄金夹具/验收）**；4.0/4.1 为 best-effort，未知/不支持的字段在转换报告显式列出」；版本矩阵写进导入文档与转换报告，避免 4 个版本×全字段的 QA 爆炸。
- **替代**：(a) 全量 4.0–4.3（4 倍夹具/测试，需要更多合法素材与时间）；(b) 只支持 4.3（矩阵最小，但旧项目无法导入）。
- **后果**：缩小承诺→验收可执行、夹具可控；全量→工作量与失败面增加；只 4.3→兼容面窄。
- **不拍板的暂定选择**：4.2+4.3 承诺，4.0/4.1 best-effort；转换报告标注未支持字段。
- **最晚决定时点**：P2 开始前（夹具/导入器设计）。

---

## 7. 团队可自行核查/决定的事项（不推给用户）

| # | 事项 | 建议/默认 | 证据 |
|---|---|---|---|
| T1 | CatalogVersion 应为 3→4（不是 2→3），P0 条目同步 | 直接修 | EngineModuleCatalog.cs:57；docs/24:266,357；25:392,472 |
| T2 | 扩充 §9 文档清单并在 P0/P3 同步：docs/21（:27,44,101）、22（:76）、07（:79）、13（§6.5）、14（:363）、15、12、README（:4,100,209）；索引已好（README:266、docs/README:33,48） | 直接修 | 见 §3.2 S6 |
| T3 | 模板 RT：复用现有 `RenderingSettings.StencilEnabled`（默认 false）、`LdrChainStencil`；§8.4 改写为「开启该设置后使用模板；关闭/设备不支持→一次告警+跳过并在调试叠加标红」；P3 加两态验收；在文档/检查器提示用户打开设置 | 直接修（是否自动开启可团队定：不建议自动改全局设置） | RenderingSettings.cs:83,135；RenderManager.cs:963-968；RenderTargetDesc.cs:78-109；EditorApp.SelfCheck.cs:1209-1245 |
| T4 | 统一 LinkedMesh=P3、PathAttachment 数据=P2；Inherit 时间轴补进 P2 交付或改标；SkeletalDemo 统一 P4；§5.2 约束排序改成 `(updateOrder, 数据顺序)`，类型顺序仅示例；Atlas 归属：`SkeletonData` 仅 `AtlasName`，区域表归 `SkeletonAtlas` | 直接修 | 25:259,317,482,304,99,117,265,110,232,196,337,340 |
| T5 | 扩 `IAnimationClipHost` 契约：`NormalizedTime`、`HasClip`、`IsFading`、`PlaybackSpeed`（写）、`CurrentClipName`、`IsPlaying`、`Play/CrossFade`、`ClipStarted/Finished/Looped/NamedClipEvent`（带 clip 名）、每状态 loop 策略；同时改 `SceneStateMachineBinder`（不能再把骨架状态 ClipName 当 `.anim` 资源加载）；`[DependsOn(typeof(Animator))]` 处理 | 设计 RFC 后实现；loop 策略推荐在 `.asm` 增加可选 `loop`（缺省由 `SkeletonRenderer.Loop` 或 clip 约定）+ 迁移说明，或明确「骨架状态统一按 SkeletonRenderer.Loop / 每个动画 loop 映射」 | 见 H1；AnimationStateMachineComponent.cs:23,202,211,230-233,248-261,355,367,380；SceneStateMachineBinder.cs:53-77；AnimationState.cs:7 |
| T6 | §9 增补：Scaffold `verify-save` 参与者（Scaffold/Program.cs:168-178 与 csproj ProjectReference）、Player `--probe` 骨骼统计（SceneProjectGame.cs:278-312）、`--bench` 新入口、EM06 正向断言（Program.cs:15945-15949）、MB08/MB16 的 skeletal 裁剪清单（Program.cs:16339,16390） | 直接修，明确归 P3/P4 | 见 S4/S5/S18 |
| T7 | 资产类型/只读预览：`AssetKind.Skeleton/SkeletonAtlas` 插在 `Other` 之前（现末尾是 Other，AssetCatalog.cs:23；未见 int 持久化）；只读预览不要加入『可编辑并保存』的 Capabilities（AssetEditorRegistry.cs:13-21,40-61,72-84），另设只读查看/ContentPanel 打开，P4 再注册；P0 不要先标 IsEditable | 按 editor-save/module-catalog 结论直接修 | `.temp/skeletal-review/editor-save.md`、`.temp/skeletal-review/module-catalog.md` |
| T8 | 资产命名：`hero.skel` 与 `hero.skatlas` 同名不同扩展的 ResourceManager 键/资产分类冲突（editor-save/render-assets 提示） | 团队定：资源名以 `.skel` 的资产名为准（去扩展名）；`.skatlas` 由 `skeleton.atlas` 字段引用、不与骨骼共享同一键；或强制图集名≠骨骼名；在 `.skel` 规范里写死 | editor-save 消息 |
| T9 | 删除「clean-room」措辞或落实隔离流程；许可证段落补日期/URL/两条路径；更新 DragonBones/OpenBone 已核实事实 | 团队修（D1 之外） | §2 |
| T10 | 补验收项（§8 M1–M13）与 P3/P4 的 SKEL 编号区间/聚合 PASS 标记；修 P2 「真实 Spine」措辞（D1 决定后） | verification 负责，团队定 | §8 |
| T11 | 「未启用 skeletal 的既有工程/测试零变化」（25:473）改写为可判定口径：未显式启用 skeletal 且未启用 save（或不含依赖它的模块）的工程，其 DLL 集/场景/脚本引用零变化；EM02 属测试代码按计划变化；CatalogVersion bump 导致签名/缓存变化不算行为变化 | 直接修 | 25:17,473；EngineModuleCatalog.cs:57,243-248；EM02 Program.cs:15928 |
| T12 | 25:478「--shot/--probe 像素对拍」目前无自动对比工具（tools 中 grep 0 处）、无像素容差算法/fixture；需定义（P1 前）或改为人工截图+probe 数值验收 | 团队定：加轻量 PNG 像素对比脚本（容差 ≤1px/色阶）或放宽为人工检查并在验收写明 | §8 M6；`--shot` Program.cs:110-119；`--probe` SceneProjectGame.cs:278-312 |
| T13 | Spine 物理「4.2 风格」应声明为自研模型（runtime-core 核对：Spine 用 skeleton.time+step、世界空间偏移、channel x/y/rotate/shearX/scaleX、referenceScale、yDown，PhysicsConstraint.cs:134-191）；IK compress 仅 1 骨、inherit!=Normal 的 2 骨直接 return（IkConstraint.cs:93-100,239）；非均匀缩放是运行时可动画量不能推给导入器——建议在 §7.4/§4 明说「自研、非与 Spine 4.2 逐比特一致」 | 团队修（文档承诺） | runtime-core 消息 + 对应源码行 |
| T14 | 0 B/frame 口径限定（H5）以及 `Node.cs:811`、`ScriptEventMethodReflection.cs:297` 是否池化：推荐先限定 Skeletal 自有路径，不把引擎级池化放进 v1；若要做，另立前置任务 | 团队修（与 D4 联动） | Node.cs:811；ScriptEventMethodReflection.cs:297 |
| T15 | §11:444 的 ScriptApiDocGen 承诺：要么在 P1/P3 交付里写明生成与验收，要么删；确认只读/公开 API 范围与 XML doc 约定 | 团队修 | 25:444；无阶段条目 |
| T16 | 缺 P0 的 `docs` 更新与 CHANGELOG 的具体条目模板（按阶段列出将改动的文档，避免 P4 集中改） | 团队修 | 25:468、407 |

---

## 8. 明显缺失的验收项（建议补进 §13）

| ID | 缺失验收 | 应补到 | 建议断言/动作 |
|---|---|---|---|
| M1 | `.asm` → `SkeletonRenderer` 正向驱动 | P3 | 仅挂 SkeletonRenderer 的节点 + `.asm`：初始状态播放、参数条件过渡、ExitTime、ClipStarted/ClipFinished/ClipLooped/NamedEvent 条件、RestartOnEnter=false 保留进度；`Animator` 既有测试全 PASS；`.asm` 文件字节不变 |
| M2 | `SkeletonEventDispatcher` + `[EventCallback]` 端到端 | P3 | 事件名/int/float/string 载荷按白名单映射；0/1 参方法；热重载；同节点脚本/组件方法；miss 告警按名去重 |
| M3 | Clipping 像素/降级 | P3 | `StencilEnabled=true`（Depth24Stencil8）时裁剪区域像素对照（参考图/CPU 预期）；`StencilEnabled=false` 或设备不支持时：一次告警 + 不裁剪（不静默画错）+ 调试标红；含多 clipping 覆盖链/结束恢复 |
| M4 | 完整导入转换报告 | P3 | 4.2/4.3 黄金夹具快照；不支持的附件/曲线显式列在报告（数量+名称），不静默丢弃；4.0/4.1 best-effort 标注；`.atlas` 页名改写/多页；报告被断言 |
| M5 | P4 面板功能与 DebugDraw | P4 | 不只是「打开/切换/拖动/路由」：皮肤下拉、插槽/附件列表、事件标记、时间轴拖动/倍速/循环、调试叠加开关（骨骼/包围盒/网格线框/IK/path）、选中节点层级连接；Inspector 分组字段读写 |
| M6 | 像素对拍工具/容差 | P1（P2 扩展） | `--shot` 产出 PNG，与参考图/同位置 Sprite 对比：定义容差（≤1px 位移、≤1 色阶）与比较脚本；无现成工具（tools grep 0 处）需补 |
| M7 | §12 bench 协议与退出码 | P4 | `ConsoleVerify --bench` 存在、打印每项实测/阈值/中位数/机器信息、超限非零退出并打印 `SKEL_BENCH_FAIL`/通过 `SKEL_BENCH_PASS`；记录校准批准 |
| M8 | 300 角色压力场景定义与测量 | P4 | 固定 fixture（48 骨 ×300、每角色顶点数、约束数、单图集）、窗口/分辨率、10s 平均 FPS、托管内存采样时机与定义；可重复 |
| M9 | 物理确定性协议 | P3 | 30/60/144Hz 与 reference 的定义、终态 metric/单位、末帧 flush/对齐；溢出丢弃计数；interpolation 只影响渲染不改逻辑状态 |
| M10 | 存档细节 | P3 | 轨道时间/皮肤/附件一致；物理偏移默认重置；版本字段/向后兼容；`verify-save` 阶段新增 skeletal 往返；Scaffold 注册 |
| M11 | 「真实 Spine 角色」夹具来源 | P2（D1 决定后） | 有合法许可的原创夹具或用「自制 4.x 结构夹具」替代；验收文字同步；不打入商业素材 |
| M12 | 脚本 API 与文档生成 | P1/P3 | `ScriptApiDocGen` 覆盖 `StoneEngine.Skeletal`；脚本工程引用由 `EngineModuleCatalog` 自动获得；XML doc 公开 API 稳定集；`ScriptApiDocGen` 输出检查 |
| M13 | P0 零变化口径的可执行断言 | P0 | 定义「未显式启用 skeletal 且未启用 save」的工程集合，比较 DLL 集/脚本引用/场景加载结果；EM02 变更作为预期变化白名单；CatalogVersion 4 签名属于预期 |

---

## 9. 未验证 / 局限与说明

- **未构建、未运行测试、未跑基准**：共享工作树有 128 项既有未提交改动，本次为只读评审；性能/内存均为算术推演而非实机测量（标注为推断/计算）。若后续要实测，建议先记录 `dotnet build` 输出，但不要在本次评审中动共享构建产物。
- **公开源核查**：Spine 页面/仓库 LICENSE、Spine Editor License、GitHub API、NuGet registration/nuspec 均已抓取（2026-12-19）；非法律意见，最终以法务/用户决定为准。Spine 官网许可 2026-11-14 更新，需上线前复核。
- **未逐一验证**：25:3 之前的内容以外的代码级细节（IK/物理/网格算法可行性）由 runtime-core/render-assets 报告覆盖；本文引用其结论时标 `[团队核对]`；我抽查了他们给出的关键行（AnimationStateMachineComponent、SceneStateMachineBinder、AnimationState.cs、RenderManager、RenderingSettings、Node.cs:811、ScriptEventMethodReflection.cs:297）。
- **未覆盖**：各子代理报告中的具体编辑器/存档/构建接线逐项（module-catalog、editor-save、render-assets、diagram、verification 的完整清单以各自文件为准）；本报告只收与许可证/范围/预算/跨模块/决策相关的部分。
- **文档状态**：`docs/CodeWiki/25-skeletal-animation.md` 未跟踪（新建），`CHANGELOG.md` 无 skeletal 条目、`THIRD-PARTY-NOTICES.md` 无 Spine 条目——与「策划/待评审、无实现」一致（不是缺陷）。根 README/docs 索引已收录 25（README:266、docs/README:33,48），但根 README 的模块数字/分层图尚未含 skeletal（属 S6，待 P0 更新）。
- **给 lead 的结论**：建议评审结论写为「**修订后通过（有条件）**」：先修 S1/S6/S7/S8/S10/S11/S12/S13/S14 等可直接修的文档项与 §8 验收缺口；D1–D6 在对应阶段前由用户确认；P3 的 `.asm` 桥接单独立项/拆分后再承诺。

---

## 10. 关键证据索引（均为本机只读复核）

- 文档：`docs/CodeWiki/25-skeletal-animation.md`（526 行；关键行 11,16-17,54-61,72,99,110,117,196,224,232,259,265,304,315,317,328,337,340,379-380,392,406-407,443-444,450-462,468,472-473,477-478,482-483,487-488,492-493）
- 模块：`src/Engine/StoneEngine.Core/EngineModuleCatalog.cs:57,59-96,104-105,243-248`；`docs/CodeWiki/24-video-playback.md:266,357`；`tools/StoneEngine.ConsoleVerify/Program.cs:15926-15949,16339,16390,16368`
- Save：`src/Engine/StoneEngine.Save/StoneEngine.Save.csproj:18-23`；`src/Engine/StoneEngine.Save/SaveSystemInitializer.cs:46-52`；`tools/StoneEngine.Scaffold/Program.cs:168-179`
- 动画：`src/Engine/StoneEngine.Animation/StateMachine/AnimationStateMachineComponent.cs:23,202,211,230-233,248-261,355,367,380`；`SceneStateMachineBinder.cs:50-77`；`AnimationState.cs:7-21`；`StateMachine/AnimationStateMachine.cs:83-118,152-154`；`AnimationTransition.cs:90-95`；`docs/CodeWiki/07-animation.md:46-56,79`
- 渲染：`src/Engine/StoneEngine.Rendering/RenderManager.cs:820-823,963-968,985-995,1060-1084,1142-1161`；`Targets/RenderTargetDesc.cs:78-109`；`Targets/GraphicsDeviceCapabilities.cs:109-120`；`src/Engine/StoneEngine.Core/RenderingSettings.cs:83,135`；`src/Editor/StoneEngine.Editor/UI/EngineSettingsPanel.cs:195-197`；`src/Editor/StoneEngine.Editor/EditorApp.SelfCheck.cs:1209-1245`
- 测量设施：`src/Engine/StoneEngine.Player/SceneProjectGame.cs:278-312`；`Program.cs:106-119`；`src/Engine/StoneEngine/Diagnostics/FrameProfiler.cs:24,228`；`src/Engine/StoneEngine/Nodes/Node.cs:811`；`src/Engine/StoneEngine.SceneAssets/ScriptEventMethodReflection.cs:297`；`src/Engine/StoneEngine/EngineGame.cs:49,139-167`；`grep DrawCalls` 仅注释；`--bench` 0 处
- 文档面：`docs/CodeWiki/README.md:33,48`；`README.md:4,100,209,266`；`docs/CodeWiki/21-engine-module-config.md:27,31-40,44,101`；`docs/CodeWiki/22-secure-packaging.md:76`；`docs/CodeWiki/13-save-system.md:215`；`docs/CodeWiki/14-resources.md:363`；`THIRD-PARTY-NOTICES.md:1-42`；`CHANGELOG.md:6-46`（无 skeletal）
- 公开源：<https://esotericsoftware.com/spine-runtimes-license>（Last updated 2026-11-14）；<https://esotericsoftware.com/spine-editor-license>（Last updated 2026-12-11）；<https://raw.githubusercontent.com/EsotericSoftware/spine-runtimes/4.2/LICENSE>（2025-04-05）；<https://api.github.com/repos/DragonBones/DragonBonesCSharp>；<https://api.github.com/repos/UXCentury/open-bone>；<https://nuget.azure.cn/v3/registration5-gz-semver2/openbone.runtime/index.json>；<https://nuget.azure.cn/v3/registration5-gz-semver2/openbone.monogame/index.json>；<https://nuget.azure.cn/v3-flatcontainer/spine/2.1.18/spine.nuspec>
- 工作树：`git status --porcelain | Measure-Object` = 128；HEAD `be7683a`；`glob **/*Skeletal*` = 0；`docs/CodeWiki/25-skeletal-animation.md` = `??`（未跟踪）
