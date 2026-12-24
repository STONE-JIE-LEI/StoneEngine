# Bone-2D `legacy42.json`（Spine 4.2 JSON 骨架样例）

- **来源仓库**：https://github.com/iamgatz/Bone-2D（MIT License，Copyright (c) 2026 iamgatz and Bone 2D contributors）
- **原始文件**：https://github.com/iamgatz/Bone-2D/blob/main/tests/fixtures/legacy42.json
- **许可**：**MIT**（保留 `LICENSE-Bone-2D.txt` 版权与许可声明即可，可商用/修改/再分发）
- **下载日期**：2026-12-20
- **SHA256**：`721d38461219f6189274560e809de5f64a873eb90e621a9f2c85d5c33d864e2a`（17,873 字节）

## 内容

Bone-2D 为"与官方 spine-core 做差分对比"而自建的合成测试骨架（不是任何商业游戏素材），是标准的 **Spine 4.2.43 JSON 导出**：

- 30 根骨骼 / 7 个插槽 / 2 个皮肤（`default`、`alt`）
- 动画：`idle`、`still`
- 约束：IK、transform、path；含 weighted mesh、deform 关键帧、事件
- 文件结构：`skeleton / bones / slots / ik / transform / path / skins / events / animations`

## 备注

- 只有骨架 JSON，**没有附带贴图/atlas**；插槽附件为 region/mesh 定义（用于逻辑/动画解析测试）。
- 仓库内另外两个 `path-halfturn.json` / `transform-parity.json` 是 Bone-2D 自有格式（非 Spine JSON），未收录。
