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
| SharpDX.MediaFoundation | MIT |
| Microsoft.CodeAnalysis.CSharp (Roslyn) | MIT |
| Microsoft.Windows.CsWin32 | MIT |

具体版本在各 `.csproj` 的 `PackageReference` 中声明。发布二进制包时，请同时附带本文件、
`LICENSE` 以及相应 NuGet 包内的许可文本。
