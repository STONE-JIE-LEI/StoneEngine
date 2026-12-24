# socialpoint-labs/spine-json-lib 测试样例（Spine 3.x JSON）

- **来源仓库**：https://github.com/socialpoint-labs/spine-json-lib（MIT License，Copyright (c) Social Point Labs）
- **许可**：**MIT**（保留 `LICENSE-spine-json-lib.txt` 即可）
- **下载日期**：2026-12-20

## 文件

| 文件 | 来源路径 | SHA256 | 骨架信息 |
|---|---|---|---|
| `original.json` | `spine_json_lib/test/data/original/original.json` | `44fafd6fafad9f83d9ada39821cabe778296289507be66d7274b712a5ce4099d` | Spine **3.8.59**，7 骨骼 / 8 插槽 / 3 皮肤，动画 `anim1`、`anim2` |
| `json_test.json` | `spine_json_lib/test/data/json_test.json` | `3bd02e3c12e0907c85acbb02ffd8e0746f292fcf43579051778f1b39f6d07fff` | Spine **3.6.38**，7 骨骼 / 8 插槽 / 3 皮肤，动画 `anim2` |

## 备注

- 这两个文件是该仓库的 JSON 解析/改写测试夹具，**未包含贴图与 atlas**。
- 仓库整体声明 MIT；测试数据为仓库自带样例（未单独标注其他许可）。若要用于正式发行内容，建议先确认素材来源。
- 适合做 Spine 3.6 / 3.8 JSON 的解析器回归测试；同仓库还有 `elvira_original.json`（3.1 MB）、`masquerade_skeleton.json`（1 MB）等大样例，未收录。
