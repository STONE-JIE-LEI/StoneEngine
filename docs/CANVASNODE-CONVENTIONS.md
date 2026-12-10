# CanvasNode 内容编辑约定

> 本文记录两条容易踩错的边界：**图元 vs 引用节点**、**内容编辑作用域**。
> 实现位于 `src/Engine/StoneEngine.Rendering/Canvas/` 与 `src/Editor/StoneEngine.Editor/Canvas/`。

## 1. 两种内容路径：图元 还是 引用节点

| | 图元（`CanvasShape`） | 引用节点（`Sprite` / `Text` 子节点） |
|---|---|---|
| 存储 | `.cvsh` 资产，随资产复用 | 场景文档，随场景保存 |
| 绘制 | 画布批次内（`CanvasRenderer`） | 各自 Renderer 独立批次 |
| 能力 | 轻量矢量（线/矩形/圆/曲线/贝塞尔/纹理…） | 完整节点能力（动画、脚本、物理、图层） |
| 编辑 | 画布编辑器面板（列表 + 属性 + 手柄） | 层级面板 + 检查器（画布面板只读展示） |
| 数量级 | 几十~几百个轻量图元 | 少量"重量级"内容 |

**选型**：需要"整棵节点能力"（动画状态机、脚本行为、碰撞体）→ 引用节点；
需要"轻量、可跨场景复用、能一键烘焙成贴图" → 图元。

## 2. 编辑形态：检查器给控件 + 视口内直接拖

- **没有独立的画布编辑窗口**：控件（新增图元 / 保存 / 吸附 / 图元列表 / 图元属性 / 引用节点）全部在
  检查器的「矢量内容」区块里；编辑本身发生在**视口的烘焙区域**（手柄拖拽、框内平移）。
- 理由：画布的编辑对象就在视口里，编辑时必须"看着内容改内容"；独立窗口会把视线拆成两处。
- 进入/退出见下一节的 `EditorScope`。

### 2.1 面板排版约定（检查器是窄栏）

- **折叠标题就是容器**：`EditorUiKit.SectionHeader(label)` 返回"是否展开"，正文**必须**包在
  `if (...) { ...; SectionEnd(true); }` 里。不要再写「`SeparatorText(标题)` + 空标签 `CollapsingHeader`」——
  箭头指向一个空标题，展开也收不起任何东西（用户原话："点击也不知道在展开什么"）。
- **操作分层**：主操作唯一（`PrimaryButton` = 保存）；次操作成组等宽（预览 / 导出 / 复制纹理名）；
  危险操作隔离（`DangerButton` 红色 + 两步确认 4 秒超时，放在分隔线以下）。
  禁止把"保存 / 放弃 / 导出"三件性质完全不同的事塞进同一个等宽按钮组。
- **只读事实放头部，可编辑属性只留一处**：画布空间 / 烘焙尺寸等一律只在「节点属性」区；
  矢量内容区**不再重复**同一个控件（两处入口必然不同步，且窄栏里挤掉真正的操作）。
- 头部摘要要给出**两个尺寸**：`内容 w×h`（节点工作区域）与 `导出 w×h`（真正写出的像素），
  两者不一致时用户能立刻看出差异来自兜底值还是内边距。

## 3. 内容编辑作用域（`EditorScope`）

- 默认 `Scene`：节点 Gizmo 可拖，**图元不参与拾取**。
- `CanvasContent(node)`：左键全归画布；节点 Gizmo 只画淡色轮廓（不可拖、不 Pick）。

进入方式（三选一，落到同一状态）：
1. **双击画布内容区**（主入口）
2. **Tab**（作用于当前选中的画布节点）
3. 检查器 / 面板按钮

退出方式：`Esc` / 双击内容区之外 / 选中别的节点 / 进入 Play / 关闭面板。

**为什么是"显式进入"**：节点 Gizmo 必须永远可达（安全出口）。
若"选中即进入内容编辑"，用户想移动整个节点时会先命中图元 —— 这正是重构前的实测故障。

**进入那一帧会抑制画布输入**：否则双击的第二次按下会立刻开始拖图元。

## 4. 引用节点排序约定

- `CanvasNode.EnumerateReferencedNodes()`：只收**直接子节点**且带 `Sprite` 或 `Text` 组件的。
- `CanvasNode.AlignReferencedNodeOrdering()`：把这些节点排到"画布之后"（`Order = 本节点 Order + 1 + i`）。
- **一次性操作，不每帧同步**：渲染顺序是用户可见语义（谁盖谁），每帧强制改写会让"我想让某个 Sprite 盖在画布上"变成不可能。
- **幂等**：按当前 Order 稳定排序（同序按 Guid）后重新编号，重复调用结果不变。

## 5. 绘制与烘焙

- 绘制顺序：**资产图元 → `OnDraw` → `Drawing` 事件 → 保留式 `Commands`**（代码绘制压在资产之上）。
- 坐标一律画布局部**绝对坐标**（无每图元变换）；进入画布批次时由节点 Transform × 相机变换统一注入。
- **局部原点 = 画布中心**（v3 起，与 `Sprite` 的 pivot=0.5 一致）：内容应分布在 `(-w/2, -h/2) ~ (w/2, h/2)`；
  设计尺寸框、吸附的画布区域、叠加层十字全部按中心基准绘制。
  v2 及更早是"左上角基准"，`CanvasShapeAssetJson.Load` 会自动把内容平移 `-center` 完成迁移（一次性，写回 v3）。
- **导出尺寸严格贴合内容**：`ActualBakeSize = ceil(内容右/下) - floor(内容左/上) + 内边距×2`，
  `BakeOrigin = floor(内容左/上) - 内边距`（把内容平移到贴图左上角）；
  `BakeWidth/BakeHeight` **只在内容为空时兜底**。
  > 曾经"以节点原点为中心做对称扩展"（`2×max(|left|,|right|)`）：内容一旦偏离原点就会白留一倍
  > —— 509×37 的内容导成 511×89，看起来"导出区域永远比内容大一圈"（用户实测反馈）。
  > 代价：节点原点不再等于贴图中心，用这张贴图做 Sprite 时 pivot 要自己按需设置。
  > 描边 miter 尖端会超出内容包围盒（约 `线宽/2 ÷ sin(θ/2)`）：需要它进图时给 `BakePadding`（自检里用 8）。
- **节点工作区域 = 内容包围盒**：叠加层里内容框是青色主色亮线（选中框/拾取/gizmo 边界都走
  `GetLocalContentBounds()`）；导出区域是**黄色**提示线，且只有"真的有内边距、比内容大"时才画
  （尺寸相同时两根线完全重合，画了只会糊）。
- 烘焙时的平移**必须传给 `SpriteBatch.Begin(transformMatrix:)`**：只设 `CanvasDrawContext.Transform`
  只对走 CPU 预变换的 `FillPolygon` 生效，矩形/圆/线会完全不平移 ⇒ 输出整体错位。
- **两种底色，别混**：
  - **导出纹理 = 透明底**（`BakeToTexture2D(..., clearColor: Color.Transparent)`）——
    产物要贴到 Sprite/GUI/粒子上，实底会是一整块不透明黑板（实测反馈）。
  - **编辑器预览 = 资产 `BackgroundColor`（深灰实底）** —— 边缘不对着棋盘格才看得清。
- `.cvsh` 版本：`1`（初版）→ `2`（增加 `background`）→ `3`（原点从左上角改为中心，读入时自动迁移）。读取宽容：未知 kind 只告警、高版本尽力读、缺 `id` 自动补。
- **导出即注册**：`Content/Exports/<画布名>_bake.png` → 资产名 `Exports/<画布名>_bake`
  （相对 Content 去扩展名，与 `AssetCatalog` 索引同口径）。导出后**必须 `RefreshCatalog()`**：
  资产名是 Sprite/GUI/粒子/动画唯一的引用方式，不刷新就没有 `assets.json` 记录，
  `BuildPreflight` 会判"资产缺失"挡住构建（文件明明在，属于假 error）。
- **不自动挂节点**：导出只产出纹理 + 资产名（面板可一键「复制纹理名」），挂到哪个 Sprite 由用户决定。
  曾经做过"导出并挂 Sprite"（自动新建子节点），实测产物是实底 + 落到了根节点下 ⇒ **已删除**，
  不做"猜用户想要哪种挂法"的自动化。

## 5.5 脚本侧批量写入（运行时操作）

编辑器与脚本走**同一套门面**（`CanvasShapeAsset`），没有第二套 API：

```csharp
if (node.As<CanvasNode>()?.ShapeAsset is { } asset)
{
    // 1) 批量写入：循环 + 一次通知（BatchScope 把 N 次 Changed 合成 1 次，Revision 仍然每次递增）
    var ids = asset.EnumerateAll()
        .Where(s => s.Name.StartsWith("hud_"))
        .Select(s => s.Id)
        .ToList();

    using (asset.BatchScope("隐藏 HUD 图元"))
    {
        asset.SetVisibleMany(ids, false);
        asset.SetLockedMany(ids, true);       // 锁定后任何非 force 写入都会被拒
    }

    // 2) 批量删除（force = 逃生门：忽略图元锁/图层锁）
    int removed = asset.RemoveShapes(ids, force: true);
}
```

规则（与单个方法完全一致，不做批量特例）：

| 方法 | 行为 | 返回 |
|---|---|---|
| `RemoveShapes(ids, force)` | 逐个删；锁定/图层锁拒绝的计入失败 | 实际删除数 |
| `SetVisibleMany(ids, visible)` | 不可见图元不绘制、不拾取 | 实际改动数 |
| `SetLockedMany(ids, locked)` | 锁定后门面写入被拒（`IsEditable`） | 实际改动数 |
| `MoveToLayerMany(ids, layer, force)` | 按传入顺序追加到目标图层 | 实际迁移数 |

**变更通知**：`Revision` 是"内容变了"的唯一判据（只升不降、全局单调）。编辑器按它重绘/重烤；
脚本侧建议总用 `BatchScope` 包住批量写入，避免监听者被打成 N 次。

**断言**：`CANVASBATCHAPI_ALL_PASS`（ConsoleVerify）覆盖批量写入 + BatchScope 只发 1 次 `Changed` +
锁定守卫（`RemoveShapes` 不 force 返回 0，force 才删）。

## 6. 已知取舍

- `ScenePicker` 不理解 `CanvasSpaceMode.Screen`：Screen 模式画布在视口里只能靠层级面板选中，
  内容编辑走 `CanvasViewTransform`（正确处理两种模式）。
- 编辑器相机节点**不参与视口拾取**（它坐在原点，10px 兜底判据会让原点附近任意点击命中它）。
- 内容编辑态下点空白**不会**切换节点（左键全归画布），靠 `Esc` 退出。
