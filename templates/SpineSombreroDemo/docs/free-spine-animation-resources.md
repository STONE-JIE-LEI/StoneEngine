# 免费、免授权的 2D 骨骼动画（Spine）资源清单

> 整理日期：2026-12-20
> 目标工程：`templates/SpineSombreroDemo`
> 筛选标准：**作者明确声明免费且无需事先授权**（CC0 / MIT / CC-BY / 作者自述"免费商用、无需署名"）。每条都附许可证原文出处；要求购买 Spine 许可才能使用运行时/导出数据的来源单独列在第 4 节，避免踩坑。

---

## 1. 已下载到本地（`assets_src/free/`）

| 目录 | 文件 / 格式 | 许可 | 说明 |
|---|---|---|---|
| `assets_src/free/SuperBoxBot/` | `SuperBotBox_v02.spine`（Spine 工程，二进制）+ 22 张拆件 PNG + SVG/PDF 角色表 | **CC0**（无需署名、可商用） | 作者 SpriteAttack；来源 [OpenGameArt](https://opengameart.org/content/superboxbot-character-sheet-and-spine-setup) |
| `assets_src/free/SurvivorSpine/` | `Survivor Spine/survivor.spine`、`survivor_legs.spine`（Spine 工程，二进制）+ 22 张拆件 PNG | **CC-BY 3.0**（可商用，**需署名 Riley Gombart**） | 作者 Riley Gombart；来源 [OpenGameArt](https://opengameart.org/content/animated-top-down-survivor-player) |
| `assets_src/free/Bone2D-legacy42/` | `legacy42.json`（**Spine 4.2.43 JSON**） | **MIT** | 30 骨骼 / 7 插槽 / 2 皮肤 / 动画 `idle`、`still`；Bone-2D 自建合成测试骨架；来源 [GitHub](https://github.com/iamgatz/Bone-2D/blob/main/tests/fixtures/legacy42.json) |
| `assets_src/free/spine-json-lib/` | `original.json`（**Spine 3.8.59 JSON**）、`json_test.json`（**Spine 3.6.38 JSON**） | **MIT** | 各 7 骨骼 / 8 插槽 / 3 皮肤；测试夹具；来源 [GitHub](https://github.com/socialpoint-labs/spine-json-lib) |
| `assets_src/free/SpineSlim-minimal/` | `minimal_38.json`（**Spine 3.8.99 JSON**，442 B） | **MIT** | 最小骨架冒烟样例（1 骨骼 / 1 插槽 / 空动画）；来源 [GitHub](https://github.com/Alone9898/SpineSlim/blob/main/tests/fixtures/spine/minimal_38.json) |

每个目录内的 `SOURCE.md` 记录了作者、原始 URL、下载日期与 SHA256；`LICENSE-*.txt` 为对应仓库的许可原文。

**说明**

- 两个 OpenGameArt 资源只有 `.spine` 工程文件（Spine 编辑器私有二进制格式），没有导出 `.json/.atlas`，要用进 StoneEngine 需要先用 Spine 编辑器打开并导出；同时它们都**不缺贴图拆件**。
- 三个 JSON 样例只有骨架数据、**没有贴图 / atlas**，适合做解析器、版本兼容、动画求值测试，不能直接当"可渲染素材"。
- 本次**没有**把任何需要登录、需要付费或来源不明（饭制/拆包）的文件落盘。

---

## 2. 许可速查

| 许可 | 需要署名 | 需要授权 | 备注 |
|---|---|---|---|
| CC0 1.0 | 否 | 否 | 最干净，可商用可修改 |
| MIT | 保留版权与许可声明即可 | 否 | 代码/样例常用 |
| CC-BY 3.0 | **是**（署名作者） | 否 | 转载/发行需保留署名与许可链接 |
| 作者自述"免费商用，无需署名" | 否 | 否 | 以页面原文为准，注意附加限制（如"不可再分发素材包"） |

---

## 3. 明确免费、但当前环境无法直接下载的页面 / 视频 / 文章（仅存链接）

> 说明：本机命令行网络无法访问 itch.io（直连超时、代理 502），因此下列 itch.io 资源只能登记链接；页面与许可证已逐条核对。

### 3.1 itch.io — 免费 Spine 素材包

| 资源 | 作者 | 许可（页面原文要点） | 文件 | 链接 |
|---|---|---|---|---|
| **Animated Halloween Goobers (Spine 2D)** | cgortz | 素材 **CC0 1.0**，代码 **MIT**；含 witch / skull / pumpkin / frankenstein 四个 Spine 动画角色，zip 内有 Godot 接入说明与 C# 控制器脚本 | `HalloweenCreature.zip`（1.2 MB） | 页面：https://cgortz.itch.io/animated-halloween-goobers<br>Jam 页：https://itch.io/jam/cosmichorrorsjam3/rate/3043784<br>接入教程视频：https://vimeo.com/1015085952 |
| **Coronavirus Spine 2D animations** | SbaDany | "can be used in both free and commercial projects... Credit is not necessary... You cannot redistribute this asset pack."（免费商用、无需署名、**不可再分发素材包**）；含 `.spine` + `.json` + atlas.txt + images，6 动画 / 4 皮肤，Spine 3.7.94 与 3.8.77 双版本 | `coronavirus_spine_v3877.zip`（572 kB）、`coronavirus_spine_v3794.zip`（567 kB） | https://sbadany.itch.io/coronavirus-spine-animations |
| **Azure Will-o’-Wisp – 2D Spine Free Character Pack** | RGame | 免费，个人/商用均可；"don't resell or redistribute the files on their own"（不可单独转售/再分发）；Spine 4.2.43 导出 `character.atlas/json/png`，6 动画（Idle/Attack/Skill/Hit/Stun/Die） | `Azure Will-o’-Wisp.rar`（662 kB） | https://itch.io/jam/folklorejam25/rate/3991579 |
| **2d spine character_warrior（FREE ver）** | drawinguy | 免费版（Spine 4.1） | `warrior.zip`（71 MB） | https://drawinguy.itch.io/2d-spine-character-warrior |
| **Free Pirate Cat Captain - Animated 2D Slot Character (Spine)** | RetroStyle Games | 免费；⚠ 页面写明 "Spine playback needs a Spine runtime under your own Spine licence"（运行时需自备 Spine 许可），仅建议看美术/学习用 | 页面下载 | https://retrostylegames.itch.io/free-pirate-captain-animated-2d-slot-character-spine |
| **Skeleton Sprite (Spine) CC0** | TriksyKun | 标题标注 CC0，含 Spine JSON 导出（attack/idle/move/die/dead/dance）；⚠ 页面现显示 **$1**，下载前确认是否仍可免费获取（Jam 页历史记录为 403 kB `Skeleton.zip`） | `Skeleton.zip`（403 kB） | 现页：https://triksykun.itch.io/skeleton-sprite-spine<br>Jam 页：https://itch.io/jam/3310jam/rate/365557 |

更多免费包可在这里继续翻：
- https://itch.io/game-assets/free/tag-spine-2d
- https://itch.io/game-assets/tag-spine-animation
- https://itch.io/game-assets/tag-spine

> 本机打开 itch 页面后：点 "Download now" → 免费包会给出 "No thanks, just take me to the downloads" 或直接进入下载列表，不需要付费。

### 3.2 Unity Asset Store 免费 Spine 角色（需 Unity 账号登录下载）

| 资源 | 作者 | 内容 | 链接 |
|---|---|---|---|
| Elena - Free 2D Animated Spine Character | Gamelauncher Studio | 3.4 MB，29 个动画，含完整 `.spine` / `.json` 源文件，Spine 4.0 runtime | https://www.gameassetdeals.com/asset/400200/elena-free-2d-animated-spine-character |
| Derek - Free 2D Animated Spine Character | Gamelauncher Studio | 3.6 MB，29 个动画，含 `.spine` / `.json` | https://www.gameassetdeals.com/asset/400196/derek-free-2d-animated-spine-character |
| Character Free Set | drawinguy | 3.1 MB，6 动画 / 6 皮肤，含 Spine 工程文件 | https://www.gameassetdeals.com/asset/278583/character-free-set |
| FREE - Spine 2D Character Animation | DucVu FX | Knight 角色 12 个动画，含 Json + Atlas 导出（78.8 MB） | https://www.gameassetdeals.com/asset/177560/free-spine-2d-character-animation |

### 3.3 文章 / 聚合页

| 内容 | 链接 | 备注 |
|---|---|---|
| Godot 免费游戏素材库 — "800+ 套 Spine 特效技能合集（Free Commercial）" | https://godotlab.org/assets | 第三方聚合页，百度网盘领取；许可未逐项核实，使用前请自行确认 |
| GitCode "13 套 spine 骨骼动画资源库" 介绍文 | https://blog.gitcode.com/263b1d29a02df708be335e97a8209848.html<br>仓库：https://gitcode.com/Premium-Resources/b0427 | ⚠ 内容实为 **Spine 官方示例**（alien / coin / dragon / goblins / hero / powerup / raptor / speedy / spineboy / spinosaurus / stretchyman / tank / vine）的转载，**不是免授权素材**，见第 4 节 |
| Spine 官方示例项目介绍页 | https://esotericsoftware.com/spine-examples | 同上，仅可作学习参考，导出数据受 Spine 许可约束 |

---

## 4. 明确不满足"免授权"的来源（不要当免费素材用）

| 来源 | 链接 | 原因 |
|---|---|---|
| Spine 官方示例项目（Spineboy、Raptor、Goblins、Owl、Dragon…） | https://esotericsoftware.com/spine-examples<br>https://github.com/EsotericSoftware/spine-runtimes | **Spine Runtimes License** 原文："provided that each user of the Products must obtain their own Spine Editor license"。官方论坛版主亦确认：运行时仅可无许可用于评估，集成进产品需要 Spine 许可。论坛说明：https://zh.esotericsoftware.com/forum/d/23845-unity-workflow-support-for-animations-that-havent-been-made-yet/3 |
| OpenGameArt `[cge] Dragon animated in Spine`、`[cge] Trees in Spine` | https://opengameart.org/content/cge-dragon-animated-in-spine<br>https://opengameart.org/content/cge-trees-in-spine | **GPL 2.0**：不是"免授权"，有传染性许可义务 |
| 解包/提取自商业游戏的 Spine 资源（Nikke-db、Ark-Models、Blue Archive、Brown Dust 2、NIKKE 等） | — | 版权归游戏公司所有，不属于免费素材 |
| 二创 / 饭制角色（如粉丝制作的 miHoYo 角色 Spine 模型） | — | 角色 IP 归原公司，素材许可声明为非商用，不可再分发 |

---

## 5. 复现下载（本次实际可用的通道）

- **OpenGameArt**：直接 `curl` 下载 `https://opengameart.org/sites/default/files/<file>` 即可（本机可用）。
- **GitHub**：`raw.githubusercontent.com` 在本机需绕过代理（`curl --noproxy '*'`）；`api.github.com` 亦可浏览仓库树。
- **itch.io**：本机不可达；仅登记链接（第 3.1 节）。若要走命令行，需要在能访问 itch.io 的网络里操作。
