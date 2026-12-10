# 九宫格绘制（NineSlice / 9-patch）

> 核心实现：`src/Engine/StoneEngine.Rendering/NineSliceDrawer.cs`
> 消费方：`Sprite`（世界内节点）、GUI `Control` 背景（界面）。
> 断言：ConsoleVerify `NINESLICE_ALL_PASS` + 编辑器自检 `SelfCheckNineSliceRender`。

## 1. 它是什么 / 不是什么

**是**：把一张图按四边切分，**四角保持原始像素**、四边只在一个轴上拉伸、中央按模式填充。
用于"圆角面板 / 窗框 / 按钮底 / 对话框边框"——这些图用普通拉伸会把圆角拉成椭圆、把描边拉粗。

**不是**：
- 不是九宫格布局（`Grid` 那种排版）：它是**单张纹理的绘制策略**。
- 不处理旋转/翻转：这两种变换会把四角映射错位，适配层会**安静降级**为普通绘制（不是抛异常）。
- 不做 GPU 平铺：中央 Tile 是多次 `Draw`，片数上限 `MaxTileRepetitions = 64`，超了降级为拉伸。

## 2. 接口与参数

```csharp
enum NineSliceCenterMode { Stretch, Tile, None }

readonly struct NineSliceBorder            // 四边宽，单位 = 源纹理像素（负数构造时钳 0）
{
    NineSliceBorder(int left, int top, int right, int bottom);
    static NineSliceBorder Uniform(int all);   // 四边等宽（圆角边框最常用）
    static NineSliceBorder Zero;               // 全 0 = 未启用
    bool IsZero; int Horizontal; int Vertical; // 左+右 / 上+下
    static bool TryParse(string?, out NineSliceBorder);   // "l,t,r,b"（GUI 属性表用）
}

static class NineSliceDrawer
{
    const int MaxTileRepetitions = 64;
    static class Slice { TopLeft=0, Top=1, TopRight=2, Left=3, Center=4, Right=5, BottomLeft=6, Bottom=7, BottomRight=8 }

    static void ComputeSlices(Rectangle dest, NineSliceBorder b, Span<Rectangle> nine);        // 纯函数：目标 9 块
    static void ComputeSourceSlices(Rectangle src, NineSliceBorder b, Span<Rectangle> nine);   // 纯函数：源 9 块（图集）
    static bool TryComputeTileRepetitions(Rectangle dest, Rectangle src, NineSliceBorder b,
                                          out int columns, out int rows);
    static bool Validate(Rectangle dest, Rectangle src, NineSliceBorder b, NineSliceCenterMode mode, out string reason);
    static bool Draw(SpriteBatch batch, Texture2D tex, Rectangle dest, NineSliceBorder b, Color color,
                     NineSliceCenterMode center = Stretch, Rectangle? source = null, float depth = 0f);
}
```

### 关键参数语义

| 参数 | 语义 | 易错点 |
|---|---|---|
| `border` | **源纹理像素**（不是目标像素）。目标变大时四角仍是原尺寸 | 写成目标像素会让不同的控件尺寸下边框粗细不一致 |
| `source` | 纹理上的源矩形；`null` = 整张纹理 | 用图集子区域时必须显式给，否则会从整张图边缘取角 |
| `center` | 中央填充：`Stretch` / `Tile` / `None`（中空，只画四角四边） | Tile 片数超 64 会降级为 Stretch（不会报错） |
| `depth` | 层深（`SpriteSortMode` 需要时生效） | 九宫格是 9 次 `Draw`，深度必须一致，否则块与块之间会被别的精灵插进来 |
| 返回值 | `true` = 按九宫格画了；`false` = **已降级整图拉伸**（像素也画了） | 别把 `false` 当"没画"再补一次普通 Draw（会重影） |

### 位置语义（Sprite 适配层）

九宫格**沿用 Sprite 的锚点语义**：`X/Y` 是轴心点，矩形按 `Pivot × 目标尺寸` 向左上偏移
（见 `Sprite.ToTopLeftDestination`，纯函数、可单测）。所以切到九宫格**不会让图片跳位**。

## 3. 降级规则（永不抛、永不画破）

`Validate` 依次挡：

1. 目标宽/高 ≤ 0 → 不画；
2. 源宽/高 ≤ 0 → 不画；
3. 边框全 0 → 整图拉伸（"没配"的正常情况）；
4. `左+右 ≥ 源宽` 或 `上+下 ≥ 源高` → 整图拉伸（边框吃掉了中央）；
5. `目标宽 < 左+右` 或 `目标高 < 上+下` → 整图拉伸（图太小，塞不下四个角）；
6. `Tile` 且 `ceil(中央/源中央)` 超 `64` 块 → 整图拉伸。

> 第 5 条还有一个"半降级"分支：`ComputeSlices` 本身不抛，目标比边框小时会把左右/上下按剩余空间裁剪
> （先保左/上），9 块仍**恰好铺满**目标、不重叠 —— 这条被 `NINESLICE` 的面积/重叠断言锁住。

## 4. 使用示例

### 4.1 GUI：控件背景（编辑器里改，不用写代码）

`.gui` 属性（检查器「外观」组，仅当 `背景布局 = NineSlice` 时出现）：

| 键 | 含义 |
|---|---|
| `backgroundLayout = NineSlice` | 选九宫格 |
| `backgroundBorderLeft/Top/Right/Bottom` | 四边宽（源像素） |
| `backgroundCenterMode` | `Stretch` / `Tile` / `None` |

```csharp
// 代码里同样直接设（控件已挂到桌面，绘制时每帧读）
var panel = new Panel { BackgroundImage = skin, BackgroundImageLayout = BackgroundImageLayout.NineSlice };
panel.BackgroundImageBorder = NineSliceBorder.Uniform(16);
panel.BackgroundImageCenterMode = NineSliceCenterMode.Stretch;
```

旧资产零影响：`backgroundLayout` 缺省是 `Stretch`，新键缺省不落盘。

### 4.2 Sprite：世界内节点

检查器「九宫格」组（四项全 0 = 关闭）：

```csharp
var sprite = new Sprite();
sprite.Texture = skin;                 // 或 TextureName 走资产名
sprite.SizeMode = SpriteSizeMode.Absolute;
sprite.SizeAbsolute = new Size2(320, 96);   // 目标尺寸（也可以设 DestinationRectangle）
sprite.NineSliceLeft = sprite.NineSliceTop = sprite.NineSliceRight = sprite.NineSliceBottom = 16;
sprite.NineSliceCenter = NineSliceCenterMode.Stretch;
```

生效条件（不满足就**安静**走普通绘制）：
- 有明确目标矩形（`DestinationRectangle` 或 `SizeMode != None`）；
- `Rotation == 0`、`SpriteEffects == None`、没有自定义 `Effect` 材质。

### 4.3 直接调绘制器（自定义渲染/工具）

```csharp
// 必须在已 Begin 的 SpriteBatch 内
NineSliceDrawer.Draw(batch, atlas, new Rectangle(40, 30, 300, 120),
    new NineSliceBorder(12, 12, 12, 12), Color.White,
    NineSliceCenterMode.Tile, source: new Rectangle(256, 0, 64, 64), depth: 0.5f);
```

几何先算后画的写法（需要自己插批处理/合批时）：

```csharp
Span<Rectangle> dst = stackalloc Rectangle[9];
Span<Rectangle> src = stackalloc Rectangle[9];
NineSliceDrawer.ComputeSlices(dest, border, dst);
NineSliceDrawer.ComputeSourceSlices(source, border, src);
```

## 5. 验收口径（已落地）

| 断言 | 内容 |
|---|---|
| `NINESLICE_ALL_PASS`（ConsoleVerify，纯逻辑） | 9 块面积和 == 目标面积且两两不重叠；中央 `68×68`；图集源切片；三条降级各返回 false 且 reason 非空；Tile 3×3；上限拒绝；边框负数钳 0 / 解析往返 / 坏串拒绝；Sprite 锚点换算与 5 个 `[SceneProperty]` 存在 |
| `SelfCheckNineSliceRender`（编辑器，真画 RT） | 12×12 探针（四角红/绿/蓝/黄、其余黑）画到 100×60：四角保持 4×4 原像素、`(20,10)` 未被红色污染（若整图拉伸会是红）、中央已填充；目标 10×10 < 边宽 16 ⇒ 整图拉伸且 `Draw` 返回 false |
