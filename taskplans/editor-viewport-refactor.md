# 编辑器视口化改造（RT 视口 + 视口 rect 输入分流）

> 用户提出的架构：**游戏更新/渲染到一张画布（RenderTarget）作为视口**，视口尺寸随编辑器 UI 占比自动增减；  
> **所有输入/渲染都在视口内处理**；ImGui 拥有自己的输入层并**优先级最高**。  
> 目标：编辑器视口成为**真正的视口**，编辑器得以使用引擎的全部核心模块。



---

## 0. 可行性核查结论（已读代码确认）

| 需要的能力                 | 现状                                                                             | 结论                         |
| --------------------- | ------------------------------------------------------------------------------ | -------------------------- |
| 把 MonoGame 纹理交给 ImGui | `IImGuiSystem.RegisterTexture(Texture2D) → nint` / `UnregisterTexture` **已存在** | ✅ 引擎直接支持                   |
| 场景渲染到指定目标             | `RenderManager` 按 `DrawOrder=999` 绘制，绘制目标由当前 `GraphicsDevice` 的 RT 决定          | ✅ 可在其前后包一层 SetRenderTarget |
| 输入消费模型                | `InputPipeline` 按优先级升序处理层，层可 `ConsumedInput.Consume*` 标记消费                     | ✅ 已有正确模型                   |
| 视口 rect 概念            | **当前没有** —— 编辑器视口控制器直接用窗口鼠标坐标（`mouse.X, mouse.Y`）                              | ⚠ 需新建                      |

### ★ 必须先纠正的设计点（否则新架构下输入必然坏）

上一轮我实现的 `ImGuiInputLayer` 以 **`WantCaptureMouse`** 判断是否消费。  
在「RT 视口」架构下这**不成立**：视口本身也是一个 ImGui 窗口，  
鼠标悬停视口就会让 `WantCaptureMouse = true` ⇒ **游戏永远收不到鼠标**。

**新规则必须按视口 rect 判断**：

```
鼠标在视口 rect 内  → 不消费（交给游戏/编辑器视口处理），并把坐标换算为视口局部坐标
鼠标在视口 rect 外  → 消费鼠标（面板区域，游戏不得响应）
键盘               → 仅当 ImGui 真正要文本输入（WantTextInput）或模态时消费；否则放行给游戏
```

---

## 1. 阶段拆分（每阶段独立可构建、可验证）

### 阶段 A：视口 RT（渲染侧）

- 编辑器持有 `_viewportRT`（尺寸 = 视口面板的像素尺寸；面板 resize 时重建，带最小尺寸钳制）；
- 绘制顺序：`SetRenderTarget(_viewportRT)` → 引擎 `RenderManager` 绘制场景 → `SetRenderTarget(null)`  
  → ImGui 帧内用 `RegisterTexture(_viewportRT)` + `ImGui.Image(...)` 显示；
- 新增 `ViewportPanel`（或把现有视口窗口改造）承载 Image 与交互；`editor overlay`（网格/Gizmo）  
  画进 RT（与游戏同坐标系）还是画在 ImGui 层，二选一 —— 建议**画进 RT**，保证与场景像素对齐；
- **验收**：游戏画面只出现在视口面板内；改变布局/拖拽面板 → RT 分辨率随动且不拉伸；  
  自检截帧可见「面板区 + 视口区」分区。

### 阶段 B：输入按视口 rect 分流（输入侧）

- 引擎侧新增「视口 rect」概念（建议放 `IImGuiSystem` 或编辑器的输入层）：  
  `ViewportRect`（屏幕像素）+ `ScreenToViewport(Vector2)`（纯函数，可断言）；
- `ImGuiInputLayer` 改为**视口外消费 / 视口内放行**；键盘按 `WantTextInput` 判断；
- 输入层优先级设为**最高**（建议 50，高于 DebugConsole 100）—— 用户要求；
- 编辑器视口控制器 / Gizmo / 拾取 / 相机平移缩放全部改用**视口局部坐标**；
- **验收**：真值表断言（视口内→不消费、视口外→消费、坐标换算）+ 集成断言（注入 rect 后输入层行为正确）。

### 阶段 C：Play 与编辑共用同一视口

- Play 场景同样渲染到该 RT（编辑/运行一致，不再"整窗渲染"）；
- 删除上一轮为「整窗模型」打的补丁：`ResolveGameInputEnabled` / `ApplyInputRouting`  
  被视口规则取代（保留纯函数做兼容？建议**直接删除**，避免两套规则并存）；
- **验收**：Play 时点面板 → 游戏无响应；点视口内 → 游戏响应且坐标正确。

### 阶段 D：验收口径与清理

- **自检截帧**：现在「视口内容」在 RT 里、仍需落屏可见 → 断言从「整屏非黑」改为  
  **「视口区域非黑 + 面板区域非黑」分区断言**（同时也解决了此前"面板暗色主题稀释整屏统计"的度量混淆）；
- 黑屏回归断言（粒子那条）改为盯**视口区域**，比整屏更精确；
- 文档：CodeWiki 15 补「视口化架构」章节 + 五层模型里补一条「视口 rect 与输入坐标换算」的约定。

---

## 2. 风险与取舍

| 风险           | 说明                                           | 对策                          |
| ------------ | -------------------------------------------- | --------------------------- |
| RT 每帧 resize | 拖拽面板时分辨率频繁变化会重建纹理（昂贵）                        | 变化超过阈值才重建；帧内缓存              |
| 后处理/光照在 RT 内 | 引擎管线按当前 RT 工作，理论上无影响                         | 阶段 A 后用现有光照/后处理 Demo 场景回归   |
| 输入层优先级冲突     | 与 `StoneEngine.GUI` 的 `UIInputLayer`(200) 并存 | 二者模型相同（都消费），顺序无冲突；ImGui 层更高 |
| 旧补丁残留        | 两套输入规则并存会让行为难预测                              | 阶段 C 明确删除旧规则，不留兼容分支         |
| 自检断言口径       | 视口化后整屏统计失去意义                                 | 阶段 D 改为分区断言（更严格）            |

---

## 3. 我的建议

**按 A → B → C → D 顺序做，每阶段跑一次自检 + 截帧目视。**  
其中**阶段 B 的「按视口 rect 分流 + 坐标换算」是新架构的关键正确性节点** ——  
它是"视口真正成为视口"的判据，也是上一轮我修错的那个点。

建议先做 **阶段 A**（渲染侧）：它单独就能看出架构是否成立（画面是否被正确限制在视口内），  
且不触碰输入逻辑，风险最低、收益立即可见。

---

## 4. 落地记录（2026-09，全部完成 ✅）

| 阶段 | 状态 | 落点 |
|---|---|---|
| A 视口 RT | ✅ | `EditorApp.EnsureViewportTarget`（2px 抖动阈值 + 最小尺寸钳制）、`RenderManager.PresentTarget`、`ViewportPanel`（RegisterTexture + ImGui.Image）、overlay 画进 RT |
| B 输入分流 | ✅ | `ImGuiInputLayer.ShouldConsumeMouseAt`（纯函数真值表断言）、`ScreenToViewportLocal` / 相机 `ScreenToVirtual` |
| C 共用视口 | ✅ | `EditorApp.ApplyInputRouting` 每帧喂 `ViewportScreenRect` + 按 rect 门控 `GamePlayerInputLayer`；Play 与编辑同一 RT |
| D 验收口径 | ✅ | 分区断言（主菜单栏 + 视口中心区 240×160 非黑 ≥1000）替代整屏统计；`docs/CodeWiki/15-editor.md` 补「视口化架构」章节 |

**回归基线**：编辑器自检 48 PASS / 0 FAIL；视口中心区非黑 15646/38400（≈41%）、整屏非黑 130570；
7 个无图形设备脚手架自检全 PASS。

**计划外修复 —— RT 重建内容搬运**（对应风险表第 1 行的实际代价）：
ImGui 首帧停靠落位使视口 avail 跳变 836→812（Δ24 > 2px 阈值）→ 触发 RT 重建；旧实现重建即得
空纹理，叠加 MonoGame 固定步长启动追赶（"第 30 帧"实为第 2 个真实绘制帧），截图命中重建帧 → 视口全黑。
修复：`EnsureViewportTarget` 重建时把旧 RT 缩放 blit 进新 RT（PreserveContents）再注销旧纹理。
另证：`GetData` 在本后端不可靠，验证一律以截图分区像素统计为准。
