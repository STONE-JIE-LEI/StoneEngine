# Spineboy essential 二进制夹具（Spine 4.2.22）

- 来源：EsotericSoftware/spine-runtimes，4.2 分支，`examples/spineboy/export/spineboy-ess.skel` 与 `spineboy.atlas`。
  - https://github.com/EsotericSoftware/spine-runtimes/tree/4.2/examples/spineboy/export
  - 下载镜像：https://cdn.jsdelivr.net/gh/EsotericSoftware/spine-runtimes@4.2/examples/spineboy/export/
- `spineboy-pro.skel`（64 KB）：67 骨 / 52 槽 / 15 约束（7 IK + 8 transform）/ 11 动画 / 12 mesh + 1 bbox + 1 clipping；用于约束/网格/deform 兼容回归（best-effort 会跳过 clipping、加权 deform、atlas rotate 等既有不支持项）。
- 新增版本回归：`spineboy-ess-4.0.skel`、`spineboy-ess-4.1.skel`、`spineboy-ess-4.3.skel` 及对应 `spineboy-4.0.atlas` / `spineboy-4.1.atlas` / `spineboy-4.3.atlas`（Spine 4.0/4.1/4.3 分支导出；4.3 目前只用于校验“明确拒绝/待支持”）。
- `spineboy-ess.skel`（20 KB，4.2）：18 骨 / 20 槽 / default 皮肤（26 region + 1 boundingbox）/ 8 个动画（aim、death、hit、idle、jump、run、shoot、walk）/ 1 事件 footstep。
- 用途：自研 Spine 4.2 binary → Spine JSON 转换器的真实样本回归；不参与运行时资产。
- 许可：Spineboy 项目文件为 public domain；图片/图集仅许可以非商业用途分发，见 `LICENSE-spineboy.txt`。本目录不包含 PNG 页图。
- 重新生成：用法见 `docs/CodeWiki/26-spine-import.md` 的二进制导入章节。
