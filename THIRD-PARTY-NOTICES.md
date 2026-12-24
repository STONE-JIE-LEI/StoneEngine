# 第三方组件与字体许可

本仓库自身采用 [MIT License](LICENSE)。随引擎分发或构建时使用的第三方组件如下。
各 NuGet 包的完整许可文本以对应包版本内的 LICENSE / nuspec 为准。

## 字体

### Source Han Sans SC（思源黑体）Regular

- 文件：`src/Engine/StoneEngine.Rendering/font_sources/SourceHanSansSC-Regular.ttf`
  （由同目录 `SourceHanSansSC-Regular-2.otf` 用 `tools/otf2ttf.py` 转换而来；OTF 仅作转换源保留，不随包发布）
- 用途：引擎唯一内置默认字体 —— 编辑器 ImGui UI、游戏 UI（FontStashSharp）、Player 运行时**同一份文件**
- 许可：SIL Open Font License 1.1（OFL-1.1），允许商用、允许随软件分发、允许嵌入；
  要求保留版权声明与许可文本，且不得单独出售字体本体
- 版权：Copyright 2014-2021 Adobe (http://www.adobe.com/), with Reserved Font Name 'Source'

> 之前的实现会在缺失内置字体时回退到 Windows 系统字体（msyh.ttc / simhei.ttf / simsun.ttc）；
> 那些字体**商用需授权**，因此回退路径仅作为"字体损坏时的兜底"，正式发布不应依赖它
> （自检 `SelfCheckBuiltinFontUnified` 会在内置字体缺失时直接失败）。

## Build / 运行时 NuGet 依赖

| 组件 | 许可（依包元数据） |
|---|---|
| MonoGame.Framework.WindowsDX / MonoGame.Content.Builder.Task / MonoGame.Framework.Content.Pipeline | MS-PL |
| Aether.Physics2D | MS-PL |
| FontStashSharp.MonoGame | Zlib |
| ImGui.NET / Dear ImGui | MIT |
| NVorbis | MIT |
| FFmpeg.AutoGen 8.1.0 | MIT（托管 P/Invoke 绑定） |
| FFmpeg 8.1 动态库（`Joshooaj.FFmpeg.LGPL.win-x64` 8.1.2，NuGet 分发包） | **LGPL-3.0**（FFmpeg 本身；NuGet 包元数据为 MIT）。仅随启用 `StoneEngine.Video` 的构建输出分发 |
| SharpDX.MediaFoundation | MIT |
| Microsoft.CodeAnalysis.CSharp (Roslyn) | MIT |
| Microsoft.Windows.CsWin32 | MIT |

具体版本在各 `.csproj` 的 `PackageReference` 中声明。发布二进制包时，请同时附带本文件、
`LICENSE` 以及相应 NuGet 包内的许可文本。

FFmpeg 许可文本副本保存在 `licenses/FFmpeg/LICENSE.LGPLv3.txt`，由 `StoneEngine.Video.csproj` 复制到输出
`licenses/FFmpeg/LICENSE.LGPLv3.txt`；FFmpeg 原生库以独立 DLL 形式随引擎包分发（动态链接、未修改 FFmpeg 源码），
详见 `docs/CodeWiki/24-video-playback.md`。FFmpeg 项目：https://ffmpeg.org/ ；
本仓库使用的原生包：https://github.com/joshooaj/Joshooaj.FFmpeg.Packages 。

## 测试夹具 / 示例素材

### Spineboy essential / pro 二进制测试夹具（Spine 4.2）

- 路径：`tools/StoneEngine.SpineImport/Fixtures/Binary/`（`spineboy-ess.skel`、`spineboy-pro.skel`、`spineboy.atlas`、`LICENSE-spineboy.txt`、`SOURCE.md`）。
- 来源：EsotericSoftware/spine-runtimes 4.2 分支 `examples/spineboy/export/`；仅作为自研二进制导入器的回归样本，不参与产品运行时资产。
- 许可：Spineboy 项目文件为 public domain；图片/图集仅许可以非商业用途分发（见该目录 `LICENSE-spineboy.txt`）。本目录不包含 PNG 页图。
