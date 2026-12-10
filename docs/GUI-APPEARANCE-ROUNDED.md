# GUI 外观行为：圆角（第一版）

## 1. 数据模型

新增 `StoneEngine.GUI.GuiAppearanceEffect`：

```csharp
public enum GuiAppearanceEffectKind { None, RoundedCorners }

public sealed class GuiAppearanceEffect
{
    public GuiAppearanceEffectKind Kind { get; set; } = GuiAppearanceEffectKind.None;
    public int CornerRadius { get; set; } = 8;
    public bool IsRounded { get; }
    public int EffectiveRadius(Rectangle bounds); // min(CornerRadius, min(w,h)/2)
}
```

每个 `Control` 持有自己的 `AppearanceEffect`；外观行为不是主题的一部分：

- 主题负责颜色 / 字体；
- 外观行为负责几何轮廓（圆角、后续的描边/阴影等）；
- 控件尺寸变化时 `EffectiveRadius` 自动收敛，避免负半径和翻边。

## 2. 资产格式

沿用 `GuiNodeData.Properties`，不新增顶层 JSON 字段，因此自动获得：

- `.gui` / `.comc` 保存与重载；
- 撤销/重做；
- 组合控件 `overrides[].properties`；
- 设计分辨率缩放（`cornerRadius` 标记 `ScalesWithDesign`）。

```json
{
  "type": "Button",
  "name": "Play",
  "x": 40, "y": 30, "width": 180, "height": 44,
  "properties": {
    "appearanceEffect": "RoundedCorners",
    "cornerRadius": "12"
  }
}
```

| 键 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `appearanceEffect` | enum | `None` | `None` / `RoundedCorners` |
| `cornerRadius` | int | `8` | 圆角弧度（设计像素，0~256） |

编辑器属性面板的分组为「外观效果」；`cornerRadius` 只在
`appearanceEffect = RoundedCorners` 时显示（`GuiPropertyDef.VisibleWhenKey/Value`）。
清空 `appearanceEffect` 回到 `None`，清空半径回到 8。

## 3. 渲染链路

```
Control.Render(gameTime, ctx)
  └─ ctx.PushAppearance(AppearanceBounds, EffectiveRadius)
       └─ Control.Draw
            ├─ Panel/GameForm → DrawBackground(SpriteBatch, Bounds) → FillRoundedRectangle
            └─ FillRectangle / DrawRectangle
                 └─ UIDrawContext.TryGetRoundedRadius(rect)
                      ├─ 命中控件外边界（允许边框内缩 ≤16px）
                      │    → SpriteBatch.FillRoundedRectangle / DrawRoundedRectangle
                      └─ 内部子矩形 → 普通 FillRectangle / DrawRectangle
```

关键点：

- **只圆外轮廓**：`TryGetRoundedRadius` 要求四条边都接近当前控件外边界；按钮内部文字、列表项、组合框下拉行不会误圆角。
- **嵌套控件**：`Render` 每次压入自己的外观作用域，`using AppearanceScope` 出栈；子控件不会继承父控件的半径。
- **`AppearanceBounds` 可重写**：
  - 默认 = `Bounds`；
  - `ComboBox` = 主框（下拉展开时不被下拉列表拉高）；
  - `CheckBox` = 左侧方框。
- **几何基元**（`RoundedRectangleMask`）：
  - 按「实际像素矩形 + 半径 + 边框厚度」生成 1px 覆盖率 alpha 遮罩；
  - 背景与边框共用同一 SDF 距离场，圆角严格同形；不再缩放固定圆形纹理，避免边缘被采样成模糊带；
  - 遮罩按尺寸/半径缓存（上限 96 项），绘制时 1:1 采样，不改变 SpriteBatch 批次状态。
- **裁剪**：圆角绘制仍在现有 `PushClip` 矩形裁剪内，不改变 scissor 语义；边框 `clipped:false` 路径也会走圆角。

## 4. 编辑器集成

- `GuiPropertySchema.CommonDefs` 为所有控件增加两个通用属性；
- `GuiEditorPanel.DrawTypeProperties` 支持 `VisibleWhen` 条件显示；
- `GuiTreeAsset` 构建/ApplyAll 自动把 properties 写入 `Control.AppearanceEffect`；
- `GuiLivePreview` 无需额外分支：重建/应用属性后直接按新外观绘制；
- 组合控件覆盖：`overrides[].properties` 已支持这两个键；圆角半径随设计等比缩放。

## 5. 支持范围与已知边界

当前走通外轮廓/边框的控件：

- Panel / GroupBox / TabPage / Composite 根
- Button
- Label（有背景时）
- TextBox / InputBox / TextArea / RichTextBox
- ComboBox 主框
- ListBox / PictureBox
- HorizontalProgressBar（边框）
- CheckBox（左侧方框）
- ToolTip

边界：

- `BackgroundImage` 仍是矩形贴图，暂不做圆角遮罩（颜色背景/边框已经是像素遮罩）；
- GameForm 标题栏已做“上沿圆角 + 下半段矩形”拼接；TabControl 页签等局部装饰仍按原生矩形绘制；
- 本轮补齐：TrackBar 轨道/值条/滑块统一圆角；GameForm 四角总边框 + 关闭按钮悬停区域圆角；
  ListBox 选中/悬停行通过 `RoundedRectangleMask.FillClipped` 裁剪；GameForm 滚动范围按内容区原点计算。
- GameForm 整体圆角：背景/标题/内容边框都取整窗遮罩；标题右对齐扣除关闭按钮；子控件位置只限制工作区顶部（标题栏底部），左右下允许溢出以触发滚动；带边框子控件的边框改为遵循父级裁剪。
- 圆角半径是设计像素；非等比缩放时按 `min(sx,sy)` 缩放（与其他像素型 schema 属性一致）。

## 6. 调试验证矩阵

| 场景 | 断言 |
|---|---|
| Button（有/无边框） | 外框四角透明或背景色穿透，边框弧线连续 |
| Panel + 子 Button | 父/子圆角互不污染；子控件仍可命中/拖动 |
| TextBox / InputBox | 背景与边框圆角，文本不越出圆角区域 |
| ComboBox 展开 | 主框圆角保持，下拉列表不强行套用主框半径 |
| CheckBox 勾选/未勾选 | 方框圆角，内部勾选色填充同步圆角 |
| ToolTip | 弹出层圆角，未弹出时不占工作区 |
| 组合控件实例 | `cornerRadius` 随缩放；`overrides[].properties` 可覆盖 |
| 半径 0 / None | 完整回退矩形，像素与旧版本一致 |
| 半径大于短边一半 | 自动收敛，不出现负半径/翻边 |
| 保存/重载 | `appearanceEffect`、`cornerRadius` 持久化并恢复 |
| 撤销/重做 | 切换效果/改半径各成一条可撤销命令 |

## 7. 统一 RT 工作区公式（最新实现）

最终方案改为：**对每个启用圆角的控件，把整个最终 `Bounds` 渲染进同尺寸 RT，再乘工作区 alpha 遮罩后合成回父表面。**

```text
Control.Render
  └─ RoundedControlRenderer.Render(control, bounds, radius)
       ├─ 暂停父 SpriteBatch
       ├─ SetRenderTarget(bounds.Width × bounds.Height)
       ├─ localTransform = Translate(-bounds.X, -bounds.Y)
       ├─ control.Draw(...)      // 背景/边框/BackgroundImage/子控件/装饰全部进入同一表面
       ├─ Draw(RoundedRectangleMask, BlendState: dest × maskAlpha)
       └─ 恢复父 RT → 用父变换/裁剪合成
```

因此以下场景不再需要独立分支：

- `BackgroundImage`：随整张 RT 被 alpha 遮罩裁剪；
- `ListBox` 选中/悬停行：随整张 RT 裁剪；
- `GameForm` 标题栏/关闭按钮/内容边框：随整窗 RT 裁剪；
- `TabControl` 页签等局部装饰：随整张 RT 裁剪；
- 组合控件内部子控件：`CompositeControl.SyncAppearanceToChildren()` 把外观传播给内部控件。

RT 的局部变换只做 `Translate(-bounds)`，不再乘父缩放；缩放统一留给合成阶段，避免嵌套控件双倍缩放/错位/黑屏。

## 8. RT 验证

- 自检会额外渲染一个合成 GameForm（`appearanceEffect=RoundedCorners` + 内部 Button）到
  `%TEMP%\stone_gameform_rounded_preview.png`；
- 已验证 GameForm 主表面色存在（`Theme.SurfaceWindow`），不再整窗透明/黑屏；
- GUI 预览中的 Button RT 路径验证：圆角、文本、背景均正常。

## 9. 黑窗修复与选中框遮挡

- RT 池目标改为 `RenderTargetUsage.PreserveContents`。
  - 原因：嵌套圆角控件会把父 RT 暂时切走；若父 RT 是 DiscardContents，切回后内容可能变成未定义，
    表现为“最前面的圆角控件正常，其它同级控件/父容器黑掉”。
  - 现在父 RT 恢复时保留已有背景/标题/兄弟控件。
- 编辑器选中框遮挡从“完全包含”升级为“后绘控件与选中矩形有任何正面积交叠即不画选中框/手柄”；
  但选中父控件时，其子控件不被视为遮挡者。

## 10. InputBox 高亮线

- 圆角模式下，底部高亮线由直线改为胶囊形（两端圆角）；
- 非圆角模式保留原直线行为；
- 线色/聚焦色、宽度位置语义不变。

## 11. GUI 编辑命中选择口径

- `GuiTreeLayout.HitTest` 改为与 `Desktop.FindDeepestHoveredControl` 同口径：
  按绘制顺序倒序扫描，返回**最上层**命中控件；后绘控件阻断下层，不再取“最深子控件”。
- `InputTransparent` 容器只有在子控件未命中时才允许继续向下穿透。
- 叠加层：任何被后绘控件交叠的控件都不画选中框/悬停框/工作区轮廓；选中父控件时其子孙不算遮挡者。

## 12. 悬停轮廓语义（编辑器）

- 非选中控件正常绘制工作区轮廓；
- 悬停轮廓只在悬停控件**没有被任何上层非子孙控件交叠**时显示；
- 选中框/手柄仍按上层遮挡收起；
- 不再因为某个控件被遮挡就全局清除所有轮廓。

## 13. 悬停轮廓最终语义

- `HitTest` 返回的是悬停点最上层控件；因此 `Hover` 本身一定在该点无遮挡。
- 悬停轮廓不再做“整矩形与后绘控件交叠”二次过滤，直接显示 `Hover` 控件的工作区轮廓。
- 选中框/手柄仍按上层遮挡收起；其他控件轮廓不受影响。
