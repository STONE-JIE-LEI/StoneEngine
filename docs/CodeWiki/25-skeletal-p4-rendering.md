# 骨骼渲染 P4：动态缓冲复用 / 渲染统计 / DebugDraw（task-48，2026-12-20）

> 关联：[25A 数据格式](25-skeletal-format-v1.md) · [25 方案](25-skeletal-animation.md) · [实施验收 §19 P4 收尾状态](reviews/25-skeletal-animation/implementation-status.md) · [SkeletalDemo README](../../templates/SkeletalDemo/README.md)。
> 范围：`src/Engine/StoneEngine.Skeletal/Rendering/**`、`SkeletalMeshRenderer.cs`、新增 `SkeletalDebugDraw.cs`（`StoneEngine.Skeletal` 命名空间）。不改变 Skeleton 数据/运行时语义、旧 probe/渲染数据逐字节一致。

## 1. DynamicVertexBuffer / DynamicIndexBuffer 复用（`SkeletalMeshRenderer`）

- 主段不再走 `DrawUserIndexedPrimitives`：按 `GraphicsDevice` 缓存 `DynamicVertexBuffer`（顶点布局 `SkeletalVertex.Layout`，28B stride）与 `DynamicIndexBuffer`（16 位索引，SixteenBits）。
- 容量策略（纯函数 `SkeletalMeshRenderer.NextDynamicCapacity(required, current, minimum)`）：`current >= required` 不变；否则从 `max(current, minimum)` 起按 2 倍增至 `>= required`。初始最小值：顶点 256 / 索引 384。只增不减（高水位）。
- 每帧只上传有效前缀：`_dynamicVertexBuffer.SetData(0, _frame.VertexArray, 0, _frame.VertexCount, SkeletalVertex.SizeInBytes, SetDataOptions.Discard)`；`_dynamicIndexBuffer.SetData(0, _frame.IndexArray, 0, _frame.IndexCount, SetDataOptions.Discard)` → `BufferUploads += 2`、记录 `UploadedVertexBytes/UploadedIndexBytes`。
- 每段绘制：`gd.SetVertexBuffer(_dynamicVertexBuffer); gd.Indices = _dynamicIndexBuffer;` → `pass.Apply()` → 重绑 → `gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, baseVertex: seg.VertexStart, minVertexIndex: 0, numVertices: seg.VertexCount, startIndex: seg.IndexStart, primitiveCount: seg.TriangleCount)`（索引为段内 0 基；等价于旧 `DrawUserIndexedPrimitives(verts, VertexStart, VertexCount, indices, IndexStart, TriangleCount)`）。
- 状态恢复：`try/finally` 内保存并恢复 `Blend/DepthStencil/Rasterizer/Sampler[0]/Texture[0]`，另保存 `IndexBuffer? oldIndices = gd.Indices`，批结束恢复 `gd.Indices = oldIndices`，并在使用动态缓冲时 `gd.SetVertexBuffer(null)`（沿用 `ImGuiRenderer` 先例）。
- 失败回退：缓冲创建异常 → 一次 `WarnOnce("dynamic-buffer", ...)` 并本帧回退旧 `DrawUserIndexedPrimitives`（`LastFrameUsedDynamicBuffers=false`, `LastFrameDrawUserCalls=DrawCalls`；`ClipMaskDraws` 仍单列）；上传异常（设备丢失等）→ `DisposeDynamicBuffers()` + `WarnOnce("dynamic-buffer-lost", ...)` + 同帧回退。`EnsureDynamicBuffers` 发现 `GraphicsDevice` 变化会先释放旧缓冲再重建；`Dispose()` 释放动态缓冲与 effect/SpriteBatch。
- **clip mask 仍用 `DrawUserIndexedPrimitives`** + `_maskVertices/_maskIndices` 复用数组（只在 stencil clipping 生效的段；不新增缓冲）；主段动态化不影响 clipping 语义。`ClipMaskDraws` 单独统计。
- 旧 P1/P2/P3a probe 的顶点/索引/段/颜色/混合数据完全不变（本改动只在 GPU 提交层）。

## 2. 统计（`Rendering/SkeletalRenderingStats.cs` + `SkeletalMeshRenderer.Stats`）

- `SkeletalMeshRenderer.Stats`（值类型快照；每次 `BatchRender` 末尾刷新）：`LastFrameSkeletons/Vertices/Triangles/Segments/DrawCalls/RebuiltMeshes/SkippedItems/OversizedMeshItems/ClipMaskCount/ClippedSegments/ClipMaskDraws/ClipFallback/ClipFallbackSegments/NestedClipsIgnored/InvalidClipRanges/UsedDynamicBuffers/DynamicDrawCalls/DrawUserCalls/AllocatedBytes`；累计 `Frames/Skeletons/Vertices/Triangles/Segments/DrawCalls/RebuiltMeshes/ClipMaskDraws/AllocatedBytes`；动态缓冲 `DynamicBuffersAvailable/VertexBufferCapacity/IndexBufferCapacity/VertexBufferBytes/IndexBufferBytes/VertexBufferAllocations/IndexBufferAllocations/VertexBufferReallocations/IndexBufferReallocations/BufferUploads/UploadedVertexBytes/UploadedIndexBytes/DynamicDrawCalls/DrawUserDrawCalls`。
- 既有 `LastFrameSkeletons/Vertices/Triangles/Segments/DrawCalls/RebuiltMeshes/SkippedDrawItems/OversizedMeshItems/...` 属性保留不变。`ResetCumulativeStats()` 清累计（不清当前缓冲容量/LastFrame*）。
- `LastFrameAllocatedBytes` = `BatchRender` 范围内 `GC.GetAllocatedBytesForCurrentThread()` 差（含 MonoGame 内部/引擎委托；**仅诊断**，不是 SKELB05 的 0B 口径）。
- **无 GPU bench**：`SkeletalRenderingStats.FromFrame(SkeletalFrameBuffer frame, int skeletonCount = 0)`（静态）→ 单帧计划口径：`LastFrameDrawCalls = frame.SegmentCount`（每段 1 次提交；真实 GPU batch 后以 `renderer.DrawCalls` 为准）、`LastFrameVertices/Triangles/Segments/Skeletons/RebuiltMeshes/ClipMaskCount/ClippedSegments/NestedClipsIgnored/InvalidClipRanges`，`Frames=1`；GPU 专属字段为 0/false。例：`FromFrame(hero_mesh frame,1)`→12v/6tri/1seg/1dc；`FromFrame(hero_clip frame,2)`→4seg/2clipped/2mask。

### 2.1 0 分配实测（300 帧，预热 20 帧 + `GC.Collect(2, Forced, blocking)+WaitForPendingFinalizers+Collect(2)`，`GC.GetAllocatedBytesForCurrentThread` 差）

| 路径 | 分配 | 备注 |
|---|---|---|
| `BuildInto + AppendSkeleton`（`hero.skel`，region-only，复用 `SkeletalAssemblyInput`+`SkeletalFrameBuffer`） | **0 B** | 12v 等非空断言；fixture `DrawItemCount>0, VertexCount>0` |
| `AppendSkeleton` only（`hero_mesh` 默认，含 mesh） | **0 B** | 装配层不再 new |
| `BuildInto` only（`hero_mesh` 默认，2 mesh） | **0 B**（修后） | 修前为 80 B/frame（runtime `DeformKey` 字符串拼接；lead 已改 `MeshAttachment` 缓存 deform key / `Skeleton.DeformKey` internal，重跑 = 0 B）。 |

- 因此 **SKELB05**：`BuildInto+AppendSkeleton` 在无 mesh（`hero.skel`/`bench_64b_ik`）与带 mesh（`hero_mesh`，2 mesh）上均实测 **0 B/frame**（lead 修 runtime deform-key 缓存后）；`bench_mesh1024` 的 assembly 预计同样 0 B（尚未由 bench 实测；`Update/Apply` 等 runtime 路径是否另有分配以 verification SKELB05 为准）。
- `SkeletalAssemblyInput.MeshWorldVertexBuffers`（P4 新增，`Vector2[][]`）为 mesh 世界顶点高水位复用缓冲；`MeshItem.WorldVertices` 跨帧同一数组、`Length >= VertexCount`（有效数看 `VertexCount`；`VertexCount` 为 0 的旧测试语义仍用数组长度）。

## 3. DebugDraw（新 `SkeletalDebugDraw.cs`，`StoneEngine.Skeletal`）

- 数据结构：`SkeletalDebugSegment { Vector2 Start, End; Color Color; SkeletalDebugLayer Layer; }`；`[Flags] enum SkeletalDebugLayer { None, Bones=1, Joints=2, BoneAxes=4, MeshWireframe=8, IkTargets=16, PathControls=32, BoundingBoxes=64, All }`；`SkeletalDebugOptions`（class）`{ Layers=All, Root=Identity, JointSize=3, AxisLength=10 }`。
- API：`SkeletalDebugDraw.Build(Skeleton skeleton, SkeletalDebugOptions? options = null)` → `SkeletalDebugSegment[]`（skeleton 空间 × options.Root）；`Build(SkeletonRenderer renderer, options)` → 自动 `Root = Scale(FlipX?-1:1, FlipY?-1:1, 1) * MountNode.Transform.GetWorldMatrix()`（与 `SkeletalMeshRenderer` 的 root 一致）；`BuildInto(Skeleton, List<SkeletalDebugSegment>, options)` 先 Clear、可逐帧复用；`Draw(DebugDraw g, Skeleton|SkeletonRenderer, options, thickness=1, layerDepth=0)` 直接画。只读当前姿态（调用前 `UpdateWorldTransform`/`Apply` 已执行），不修改 skeleton，不影响正常渲染。
- **接入引擎 DebugDraw**（编辑器 `RenderManager.Rendered` 叠层；一个作用域画多个/选中骨架）：

```csharp
using var g = DebugDraw.World(e.SpriteBatch, camera);
foreach (var sr in selectedOrAllVisibleSkeletonRenderers)
    SkeletalDebugDraw.Draw(g, sr, new SkeletalDebugOptions { Layers = SkeletalDebugLayer.All }, 1.5f);
```

  选中只画一个：只把选中的 renderer 传进去；可选图层用 `Layers = SkeletalDebugLayer.Bones | SkeletalDebugLayer.Joints`。Editor 叠层接线已由 task-52 完成（见下 §4 Editor 视口骨骼调试叠加；Round 9 P4D01–06 6/6 PASS）。
- 图层与段数公式（按当前 `Skeleton.DrawOrder`）：
  - `Bones`：父骨原点→子骨原点，每非 root 骨 1 条（BonesCount−1）。
  - `Joints`：每骨原点十字（±JointSize，两条正交线）→ 2×BonesCount。
  - `BoneAxes`：每骨原点→骨局部 (AxisLength,0) → BonesCount 条。
  - `MeshWireframe`：当前 DrawOrder 上每个 `MeshAttachment`：逐三角形 3 边（`(v0,v1),(v1,v2),(v2,v0)`，重复边不合并）→ 3×TriangleCount；顶点为 `mesh.WorldVertices(slot)`（含 deform，再 ×Root）。
  - `IkTargets`：每 `IkConstraintInstance`：末受约束骨原点→目标骨原点 1 条 + 目标点十字（half=JointSize×1.5）2 条 → 3×IK 数。
  - `PathControls`：每当前 `PathAttachment`：每控制点十字（2×N）+ 相邻控制点连线（N−1）→ 2N+(N−1)（控制点 = `PathAttachment.WorldVertices`，含 3N+1 布局）。
  - `BoundingBoxes`：每当前 `BoundingBoxAttachment` 闭合边（顶点数条）。
  - 颜色常量：`BoneColor (255,230,120,255)`、`JointColor (255,90,90,255)`、`BoneAxisColor (255,170,60,255)`、`MeshColor (80,255,140,255)`、`IkColor (0,220,255,255)`、`PathColor (255,90,255,255)`、`BoundingBoxColor (140,180,255,255)`。
- 无头实测（probe）：hero_mesh default `Build`=23（bones2+joints6+axes3+mesh12；骨段 (0,0)->(40,8)；root 十字 (-3,0)-(3,0)/(0,-3)-(0,3)；axis (0,0)->(10,0)；mesh 首边=cloak v0→v1）；hero_fx=25（3+8+4+6+4；hitbox 4 边）；hero_ik 每 IK 3 条；hero_path 2N+(N−1) 且首 cross/首连线=cp0→cp1；`Root=Translate(100,50)` → 骨段 (100,50)->(140,58)。

## 4. bench SKELB05/06 用法

- **SKELB06（无 GPU）**：`SkeletalVertexAssembler.Build/AppendSkeleton` 的 `frame.SegmentCount` = 期望 draw call 数（每段 1 次提交）；同页同 blend 同 sampler 连续骨架并 1 段（300 骨架 → 1）；中间夹不同页/blend/sampler 的段不跨段合并；`SkeletalRenderingStats.FromFrame(frame, skeletonCount)` 直接取 vertices/triangles/segments/drawcalls；整屏示例 = 300 单页骨架 1 draw + 1 Sprite 背景 = 2（合成示例，需 Player/人工复核）。真 GPU 后 `renderer.Stats.DrawCalls/Segments` 为实际值。
- **SKELB05**：见 2.1；无 mesh fixture 已 0 B；带 mesh 的 runtime deform-key 分配已由 lead 修复（`hero_mesh` 300 帧 **0 B**；bench-release-4/5 SKELB05=0B/600f）。每次 bench 断言 fixture 非空（如 `FromFrame(...).LastFrameVertices>0`、`DrawItemCount>0`）防空跑。
- **SKELB09（证据校验，task-55）**：`--bench` 不启动 Player。Bench09 先做静态检查（300 `Hero_` 节点、smgproj EnabledModules 含 skeletal、hero48.skel），再读取 `templates/SkeletalDemo/evidence/run<N>.metrics.log` **最新一轮**的 `SKELETAL_DEMO_FINAL`，要求 `result=PASS`/`fpsPass=true`/`memoryPass=true`、`avgFps>=fpsPassThreshold`（59）、`peakManagedMB<memoryBudgetMB`（250）、`activeSkeletons=300`、`distinctSkeletonData=1`、`sharedData=true`，并核对 `validate-r9.log` 含 `PLAYER_VALIDATE_PASS`。run7：avgFps=61.94、peak 24.1MB、windows 69.19/58.58/61.68/60.08 → PASS；证据缺失/不达标 → FAIL，静态缺失 → BLOCKED。F3/Profiler 留图仍为人工待办。

## 5. 验证与限制

- 本任务 log：probe（`.temp/skeletal-render-probe`，旧 216 + P4 19）**235/235 PASS**；Skeletal 单工程 build 0 error。写本文件时 ConsoleVerify build 被别的 agent 的 `SkeletonViewerTests.cs` 半成品挡住（未跑全量 SKEL），其后应由 verification 复跑。0B 修后实测：hero_mesh combined/BuildIntoOnly/AppendOnly = 0/0/0 B（300 帧）。
- **未验证（需 GPU 人工）**：DynamicVertexBuffer/DynamicIndexBuffer + `DrawIndexedPrimitives(baseVertex)` 的真实像素结果、`LastFrameUsedDynamicBuffers=true`/`BufferUploads` 增长、clip mask 与动态缓冲混用、`SkeletalDebugDraw.Draw` 的屏幕叠加对齐（Editor/Player 叠层）。无头仅能断言容量策略、统计字段、CPU 计划、DebugDraw 数据与 0B 数据。
- 未做：Player 运行态的 DebugDraw 接线（编辑器视口叠层已在 §4 接入）；F3/Profiler 展示；动态缓冲逐帧增量上传（目前每帧整批 `Discard` 有效前缀）；clip mask 动态缓冲化（保持 DrawUser）。
- **Round 9 终局（2026-12-20，lead 当前树）**：ConsoleVerify **PASS 2405 / FAIL 5**（仅既有 SD01/02/05/09/10）；**SKEL 439/0、SKELBIN 29/0、P3B 7/7、P4V 17/17、SKELDBG 6/6（P4D01–06）**；五标记全 PASS；`--bench` Release **`SKELBENCH_ALL_PASS`（pass=9/fail=0/blocked=1；唯一 blocked=SKELB06G GPU draw call 无头）**；SKELB09=evidence run7 PASS；render probe 235/235。**H2 已修复**（Editor selfcheck exit 0 / 8.6s / 57 PASS / 0 FAIL）；H1 既有 5 条 SD 基线与 GPU 真帧/DebugDraw 真帧/F3 为人工项（不写全量回归全绿）。详见 [implementation-status §19](reviews/25-skeletal-animation/implementation-status.md) 与 [06-verification](reviews/25-skeletal-animation/06-verification.md)。

## 4. Editor 视口骨骼调试叠加（`SkeletalDebugOverlay.cs`，`StoneEngine.Editor.SceneViewport`）

- **接线位置**：`EditorOverlay.Draw`（`RenderManager.Rendered` 叠加链）在 AI 调试之后、选中框之前调用 `SkeletalDebugOverlay.DrawForEditor(app, spriteBatch, scene, selected)`；仅编辑态视口（`!IsPlaying`）。复用 `DebugDraw.World(spriteBatch, scene.EditorCamera)` 与 `SkeletalDebugDraw.Draw(g, renderer, options, 1.5f)`（`Root` 自动 `Flip × NodeWorld`，与渲染出的骨架对齐）；一个作用域画多个目标。
- **菜单**：`视图 → 视口叠加 → 骨骼调试`（总开关，默认关）；`骨骼调试范围 → 仅选中节点 / 全部骨架`（默认仅选中）；`骨骼调试图层 → 骨骼层级连线 / 关节十字 / 骨骼轴 / 网格线框 / IK 目标 / Path 控制点 / 包围盒边框 / 全部图层 / 清空图层`（默认 `SkeletalDebugLayer.All`）。`视图预设 → 调试（全部叠加层）` 会同时打开骨骼调试（全部骨架）；其它预设关闭它。
- **范围语义**：`ShowSkeletonDebugAll=false`（默认）→ 只画**当前选中节点自身**的 `SkeletonRenderer`（无选中/选中节点无骨架 → 不画）；`true` → `Scene.EnumerateAllNodesRecursive` 内所有已绑定（`Skeleton != null`）的 `SkeletonRenderer`。未绑定/无 Data 的骨架被跳过，不抛。
- **配置**：`UiFlags.ShowSkeletonDebug` / `ShowSkeletonDebugAll` / `SkeletonDebugLayers`（`SkeletalDebugLayer` 位掩码）；随工程保存到 `EditorProject.ShowSkeletonDebug` / `ShowSkeletonDebugAll` / `SkeletonDebugLayers`（旧工程缺字段回落到 `All`）。颜色取 `SkeletalDebugDraw` 图层固定色，`SkeletalDebugOptions` 由 `SkeletalDebugOverlay.BuildOptions(layers)` 生成。
- **纯逻辑（可无头断言）**：`SkeletalDebugOverlay.BuildPlan(flags, nodes, selected)` → `SkeletalDebugOverlayPlan { Enabled, AllSkeletons, Layers, Targets }`；`CollectTargets(nodes|scene, selected, all)`（已绑定过滤）；`NormalizeLayers` / `BuildOptions` / `DrawTargets` / `DrawForEditor`。`DrawTargets` 对单个骨架异常只 `DebugLog.Warn` 一次（按节点 Guid 去重）并继续，不影响其它叠加或选中框。
- **快捷键**：无专门快捷键（走 视图 菜单；菜单项会随工程保存开关状态）。
- **限制/验证**：GPU 真帧绘制（`DebugDraw.World` 在视口 RT 上）属无头环境不可测项，由 Editor 视口手工验证（选一个 SkeletonRenderer 节点 → 视图→视口叠加→骨骼调试；切「全部骨架」、逐图层开关）；无头只断言配置/选择器/图层→线段映射（`SkeletalDebugOverlayTests.cs` P4D01–P4D06，Round 9 **6/6 PASS / `SKELDBG_ALL_PASS`**；2 骨夹具：Bones=1 / Joints=4 / BoneAxes=2 / Bones|Joints=5 / None=0 / All=7，Bones 段 Layer 全为 Bones）。仅编辑态视口；F6 运行态不叠加（不改变引擎运行语义）。不改 `SkeletalDebugDraw.cs`/`SkeletonRenderer`/Reader。

