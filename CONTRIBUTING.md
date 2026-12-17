# 贡献指南

感谢你考虑参与 StoneEngine 的开发。

## 环境

- Windows 10/11
- [.NET SDK 8.0.422](https://dotnet.microsoft.com/download/dotnet/8.0)
- 带有桌面会话的环境（编辑器和 Player 的图形测试需要）

仓库根的 `global.json` 固定 SDK 版本；`Directory.Build.props` 会自动定位引擎根目录，
通常不需要设置 `STONE_ENGINE_ROOT`。如需从仓库外引用引擎源码，可在自己的构建进程中覆盖该变量。

## 构建

```powershell
# 引擎与 Player
dotnet build src\Engine\StoneEngine.sln -c Debug

# 编辑器与自检工程
dotnet build src\Editor\StoneEngine.Editor.sln -c Debug

# 工具
dotnet build tools\StoneEngine.ConsoleVerify\StoneEngine.ConsoleVerify.csproj -c Debug
dotnet build tools\StoneEngine.Scaffold\StoneEngine.Scaffold.csproj -c Debug
```

## 验证

提交前请至少运行：

```powershell
# 无头引擎回归
.\tools\StoneEngine.ConsoleVerify\bin\Debug\net8.0-windows\StoneEngine.ConsoleVerify.exe

# 编辑器自检（需要桌面会话）
.\src\Editor\StoneEngine.Editor.SelfCheck\bin\Debug\net8.0-windows\StoneEngine.Editor.exe --selfcheck --smoke=90

# 完整验证（指定一个可运行工程）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify-all.ps1 -Project <你的工程目录>
```

CI 会在 Windows Runner 上执行上述构建、`ConsoleVerify` 和编辑器自检。

## 提交规范

- 不要提交日志、截图、临时验证脚本、构建产物（`bin/`、`obj/`、`Builds/`、`verifyout*/`）。
- 本地临时材料放 `_temp/`，该目录已加入 `.gitignore`。
- 不要写死本机绝对路径、用户名、邮箱或其他环境专属配置。
- 修改引擎公共 API 后，请同步更新 `docs/CodeWiki` 与脚本文档，并重新构建相关模板工程。
- 变更受 MIT LICENSE 约束；提交即表示你同意按该项目许可证分发你的贡献。
