# 32. 骨骼预览“手臂贴图变大”的真正根因：预览 Skeleton 未绑定 atlas（2026-12-22）

## 现象

- 蓝图：UNIT_C_JOO 的 `ASTAND` 在骨骼预览中右臂皮肤/袖层明显变宽、被拉大；实际场景渲染正常。
- 之前疑因 drawOrder（已修 ReadDrawOrder offsets 与 ApplyDrawOrderOffsets 回绕/原始索引算法）——那些修复仍然有效，但不是“手臂变大”的根因；官方 4.2.121 与 Stone 运行时在 ASTAND 2.583/3.217 的 drawOrder、active attachments、骨骼世界矩阵、region quad/UV、mesh 世界顶点/UV 已逐项一致；viewer geometry 与 runtime builder 也逐项一致。

## 真因

- `SkeletonViewerPanel.Load()` 之前用 `new SkeletonViewerState(r.Data, ...)`；其构造函数 `new Skeleton(data)` **没有传 atlas**。
- `RegionAttachment` 的 trim 几何在构造时依赖 `AtlasRegion.OriginalWidth/Height/Offset` 调整局部四边形；无 atlas → `region == null` → 使用**未裁剪原图整尺寸四边形**。
  - 例：`front_right_arm_2` 的 data width/height = 155×59（原图），atlas 实际内容 151×41（offset 3,7）→ 预览用 155×59 拉伸显示 151×41 的 UV，比真实大 44% → 手臂明显变大。
  - 场景由 `SkeletonRenderer` 用 `new Skeleton(data, atlas)` 构造 → 裁剪几何正确 → 正常。
- 已验证：viewer `SkeletonViewerGeometry.Build` 与 `SkeletalRenderDataBuilder` 在同一 ASTAND 2.583 的 51 项（37 mesh + 14 region）顶点/UV/三角形逐项一致；官方骨骼与 arm mesh 世界顶点一致 → 问题纯在预览 Skeleton 构造时缺少 atlas（region.LocalVertices 未裁剪）。

## 修复

- `SkeletonViewerState` 构造函数新增可选 `SkeletonAtlas? atlas = null`，内部 `_skeleton = new Skeleton(data, atlas)`。
- `SkeletonViewerPanel.Load()` 在创建预览 State 前先解析对应 `.skatlas`（Catalog / FindAtlasPath），把 `geometryAtlas` 传入 State；纹理错误仍由 `LoadTexturePreview` 统一报。
- 新增回归 `P4V17x`：trim region(32×16 orig，20×10 内容，offset 2,3) 的预览四边形必须为 x[-14,6] × y[-5,5]（未裁剪时会是 32×16 → 放大）。

## 验证

- 临时输出目录构建新 Editor（避开用户正在运行的 Editor/VS 锁）→ 预览 ASTAND 2.883 截图：右臂恢复细长，与场景/官方一致（证据 `templates/SpineSombreroDemo/evidence/UNIT_C_JOO-texture-preview.png`）。
- 新 `StoneEngine.Editor.dll` 已写入正式 bin（哈希与临时构建一致）；**正在运行的旧 Editor 进程仍持旧 DLL，重启后生效**。
- ConsoleVerify：**PASS 2452 / FAIL 5**（新增 P4V17x；仅既有 SD 基线）、P4V 51/51、self-test 159。
