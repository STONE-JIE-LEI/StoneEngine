# 36. 编辑器稳定性第六批：7 个实测 Bug 的根因与全局修复（2026-12-22）

## 1 + 7. F6 视口预览控件消失 / 相机取景与 Play 不一致（同一根因）

- **最终版口径（2026-12-22 第三次修正，Stretch 铺满 + 与 Play 同构的相机取景）**：
  - F6 期间 `VirtualResolution` = 工程 PlayWindow 设计分辨率（1280×720），`CameraBoundsOverride=null`、`Camera2D.Zoom/Position` 与 Play 完全相同 ⇒ 相机取景范围/物体屏占比与 Play 同构；
  - 仅把 `AdapterMode` 临时设为 `Stretch`：把整张 1280×720 设计画面映射到视口 RT 整块（presentRect=0,0 全 RT），**无黑边、无额外世界、无裁切**；视口与 Play 同为 16:9 时就是 1:1 等比；视口更宽时只做横向拉伸铺满（世界与 GUI 用同一 Stretch 变换，位置不错位）；
  - 同时修复编辑态“控件往里缩”：`SyncGuiHost` 在编辑态与 F6 都使用 `Stretch`（此前编辑态 Fit → 宽视口下 1280×720 设计画布被缩到 764×430 居中，控件显得向内缩）。`UIDesktop` 设计画布仍取 GUI 资产 DesignWidth/Height。
  - 停止播放由 `RestoreEditVirtualResolution()` 恢复工程 AdapterMode / 设计分辨率；编辑态自由相机仍用 `CameraBoundsOverride=视口RT`。
- 根因链：`EditorApp.SyncCameraSpaceOverride()` 在 `IsPlaying` 时把 `VirtualResolution` 直接改成视口 RT 尺寸（如 899×455）；
  - `Camera2D.Bounds/DesignBounds` = `VirtualResolution` → 预览相机世界范围变成 899×455，而相机取景框/Player 仍按工程 1280×720 → 预览被放大/裁切/比例变化；
  - `SyncGuiHost()` 把 `VirtualResolution` 当 `Desktop` 设计画布 → 1280×720 的控件树被按 899×455 重新排版 → 右侧/底部控件被裁掉“完全消失”；Player 用 GUI 资产自己的 `DesignWidth/DesignHeight`，所以正常。
- 修复：
  - F6 期间 `CameraBoundsOverride=null`；`VirtualResolution` 取 **cover 设计空间**（按视口宽高比延展基准边；不再是视口 RT 原尺寸，也不是固定 16:9 信箱）；`presentRect` 铺满整块 RT；
  - `SyncGuiHost` 按每个 `UIDesktop.DesignWidth/DesignHeight` 配置设计画布（与 Player 同源），F6 用 `Stretch` 让 GUI 铺满视口边缘；
  - 更新 `SelfCheckRuntimeExit`：断言 VR==按封面公式算出的 cover 尺寸、CameraBoundsOverride==null、presentRect=整块视口 RT。
- 验证截图：`templates/SpineSombreroDemo/evidence/F6-preview-camera-gui-fixed.png`（F6 铺满）与 `Edit-viewport-fill-fixed.png`（编辑态视口控件同样贴边、不内缩）。
- Probe：F6 `VR=1280×720 / zoom=0.2 / pos=(1200,-740)` 与 Player probe（virtual=1280×720 / zoom=0.2 / pos=(1200,-740)）一致；视口 875×430 时 presentRect=整块 RT（Stretch）。

## 2. 引擎设置“假保存”

- 根因：`EngineSettingsPanel` 的「渲染管线」页编辑的是运行时 `RenderingSettings.Current`，但主「保存到工程」→ `SaveProject()` 从未把 `Current` 抓成 `Project.Rendering` 快照；只有单独的「保存渲染设置到工程」/F5/Ctrl+Alt+S 会抓。重新打开工程时 `ApplyProjectRenderingSettings()` 用陈旧 `Project.Rendering` 覆盖 Current → 值回退。
- 修复：
  - 新增 `EditorApp.CaptureRenderingSettingsToProject()`；`SaveProject()` 在 `project.Save()` 前总是抓取渲染快照；`SaveRenderingSettingsToProject()` 复用同一 helper；
  - 自动保存保留工程的 `ColorSpace/HdrEnabled`（启动期决定、面板不可编辑），防止用 Legacy 会话打开 Linear 工程后“一保存就悄悄改回 Legacy”；
  - 打开工程补齐 `HdrEnabled/StencilEnabled` 恢复；
  - 「应用工程保存值」同时应用 EngineSettings 与 `Project.Rendering`；「恢复引擎默认」同时重置 `Project.Rendering = new()` 并应用；新增 `ApplyProjectRenderingSettingsForPanel()`（ColorSpace/HDR/Stencil 需重启时返回提示；Ambient 经 Light2DRenderer setter 同步虚拟光）。

## 3. 节点重命名只有回车生效

- 根因：`InspectorPanel` 的 `InputText(..., EnterReturnsTrue)` 只在回车时返回 true，失焦/点别处不提交。
- 修复：同时检查 `IsItemDeactivatedAfterEdit()`，回车或失焦都调用 `RenameNode`（内部 oldName==name 幂等，不会双撤销）。

## 4. 光源组件未启用，运行时被强制启用

- 根因不在 Light：`Component.InitializeCore()` 无条件 `Enabled = true`。SceneBuilder 在挂树前已把存档 `Enabled=false` 写入组件，挂树触发初始化时又被覆盖。Node 之前修过同样问题（显式 Enabled 记忆），Component 没有。
- 修复：`Component` 增加 `_enabledExplicitlySet`（Enabled setter 置位）；`InitializeCore` 改为 `if (!_enabledExplicitlySet) Enabled = true;`。所有组件受益（不只光）。

## 5. 所有光源禁用/隐藏后，后面所有图层不显示

- 根因（`Light2DRenderer.BatchRender`）：
  - 早退条件用 `realCount`（集合里的灯数）而不是 `effectiveRealCount`（Enabled+Visible）；灯存在但全部禁用+环境光关时仍进入 light.fx，0 盏有效灯 → accumLight=0 → 把当前层 RT 覆盖黑；
  - 早退 `return input` 返回的是 `input.OutputTarget` = RenderManager 刚 Clear 的空 RT，下游后处理/输出变换/后续图层拿到空纹理 → 全黑；
  - 阴影计数与 shader 写槽循环未过滤 disabled/hidden；`AmbientLightEnabled` 被快照直接改 Current 时 `_ambientVirtualLight.Enabled` 可能陈旧。
- 修复：
  - 早退条件改为 `effectiveRealCount == 0 && !AmbientLightEnabled`；
  - 新增 `PassThroughLighting(input)`：返回 `new RenderInfo(gd, srcRT, srcRT, input.Camera, view, proj, frame)`，把上游纹理当本层输出交给下游（与 PostProcessingRenderer 同模式）；
  - 阴影计数、写槽循环均过滤 disabled/visible；BatchRender 入口同步 `_ambientVirtualLight.Enabled`；
  - Editor 面板应用渲染快照时经 `Light2DRenderer.AmbientLightEnabled` setter 写 Ambient。

## 6. 第一次移到回收站卡顿数秒

- 根因：`FileOperationDialog.TryDelete()` 在 ImGui 帧内同步调用 `Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile/Directory(..., SendToRecycleBin)`；首次还叠加 JIT/程序集加载/Shell 回收站初始化 → 主线程卡住数秒。
- 修复：改为专用 STA 后台线程（`StoneEngine.RecycleBinDelete`）执行回收站删除；结果放入 `ConcurrentQueue`，**在 modal 内部的下一帧 DrawBody 收口**（保证 `CloseCurrentPopup` 在 popup 上下文内），期间显示“正在移到回收站…”并禁用按钮；`Completed`/RefreshCatalog 仍在 UI 线程执行。失败仍报错，绝不回退永久删除。

## 验证

- Editor 构建：**0 error**；ConsoleVerify：**PASS 2455 / FAIL 5**（仅既有 SD01/02/05/09/10）。
- F6 实时预览截图验证：相机取景与 Play 一致（16:9 信箱）、GUI 控件恢复显示。
- 说明：引擎设置与回收站异步为代码/构建级验证（未做人工 UI 点击全链路）；下一轮可补编辑器自检中的 SaveProject→EditorProject.Load 往返与异步删除 E2E。
