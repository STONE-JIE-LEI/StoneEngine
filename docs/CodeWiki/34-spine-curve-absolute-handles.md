# 34. UNIT_DELTA_C_QUEEN_SUMMER 姿态错位根因：Spine 4.2 Bezier 控点是绝对时间/绝对数值（2026-12-22）

## 现象

- 导入 UNIT_DELTA_C_QUEEN_SUMMER（Spine 4.2.43，202 骨 / 135 槽 / 15 动画，全部 278 个附件为 mesh）后，ASTAND 中角色关节扭曲、武器与头发拉飞；官方 Spine Viewer（同一 .json / 同一时刻）正常。
- 用官方 `spine-core@4.2.121` 读取源 `.skel` 对比：官方 binary runtime 与官方 JSON runtime 姿态一致；Stone 与原资源的 drawOrder / active attachments 完全一致，但 202 根骨有 **164 根**世界矩阵偏差 >0.2px（BIP01_SPINE 已开始偏离）。

## 真因：Bezier 曲线控制点的坐标系语义不匹配

- **Spine 4.2 JSON / 二进制**：`curve: [cx1, cy1, cx2, cy2]` 中 `cx` 是**绝对时间**（不是 0..1），`cy` 是**绝对数值**（value 空间）；官方 `setBezier(... time1,value1,cx1,cy1,... )` 直接用它们。
- **Stone 内部**：`CurveEvaluator.BezierProgress(u, cx1, cy1, cx2, cy2)` 约定 `cx,cy ∈ [0,1]` 是**段内归一化进度**，返回值乘 `(v1−v0)`。
- `SpineJsonImporter.ReadBezierTuples` 之前只把 `cx` 直接钳制到 [0,1]，`cy` 原样当作进度：
  - UNIT_DELTA 的 ASTAND 长 6.667s，大量关键帧在 t>1 处，`cx=1.162/1.443…` 被钳成 1 → 时间分布全错；
  - `cy=-0.35` 等绝对数值被当作 progress → 插值方向/幅度错误；
  - 两者叠加使骨骼逐级偏离，长链武器被放大到几百像素。
- 之前 UNIT_C_JOO 没有 Bezier 曲线，所以该问题未暴露。

## 修复

- `ReadBezierTuples(..., time1, time2, value1, value2)`：`nx=(cx−t0)/(t1−t0)`，`ny=(cy−v0)/(v1−v0)`（`ny` 允许超调；仅 `nx` 仍钳制 [0,1]）。
- 骨标量/双分量通道调用处传入**当前/下一关键帧的原始 value**：`ReadScalarKeys` / `ReadRotateKeys` / `ReadPairKeys`；`NextKeyTime` / `PeekNextScalarValue` / `PeekNextPairValue` 取下一帧 time/value（末帧安全）。
- `ReadPairCurves` 8 元组按 X/Y 各自端点归一化。
- 同步修正自测夹具 `hero_spine4.2.json` 的 curve 为官方绝对 handle 形式（原 `[0.25,0.1,0.25,1]` → `[0.05,-24,0.05,30]`，归一化后同值），`HERO-19` 断言仍通过。
- **附带修复 4.2 IK 时间轴**：`SpineBinaryToJson.ReadIkTimelineGroup` 之前仅 4.3 输出 `bendPositive/compress/stretch/softness`，4.2 只输出 mix；现按官方 4.2 flags（bit8 bendPositive、bit16 compress、bit32 stretch）输出所有布尔/软度通道。START 在 0.7333s 后膝盖反向弯折 100px 的问题因此修复。

## 验证

- 重新导入 `Data/Content/Skeletal/UNIT_DELTA_C_QUEEN_SUMMER.skel`（保留 `atlas=Skeletal/UNIT_DELTA_C_QUEEN_SUMMER_atlas`、页名 `..._tex`）；原文件备份在 `.temp/delta-old-final/`。
- 对官方 4.2.121：ASTAND 2.504 的 202 骨最大矩阵偏差 **164 根>0.2px → 6 根，最大 0.29px**；ASTAND 0.1/0.5/1/1.5/2/2.504/3/3.567/4.2/5/6s 最大偏差 ≤0.79px。
- 截图恢复：`templates/SpineSombreroDemo/evidence/UNIT_DELTA_C_QUEEN_SUMMER-preview.png`（before/after 各一张）。
- `StoneEngine.SpineImport --self-test`：**159 PASS**。

## 已知剩余（不影响本次 ASTAND 修复）

- 本素材还有 134 条“槽颜色逐通道 Bezier 曲线”在 binary→Stone 转换时降级为线性（Stone 颜色时间轴只支持共享 4 元组）；仅影响淡入淡出/闪色的时间分布，不影响骨骼位置。
- 个别动画在“首关键帧之前”的片段仍与官方存在差异（Stone 取首帧值，官方保留 setup）；以及 START/HYPER_SKILL1 极少数 IK 边界时刻（如恰好 0.7333s）仍有差异，属后续动画前导空帧/IK 边界语义问题，与 UNIT_DELTA ASTAND 的错位根因独立。
