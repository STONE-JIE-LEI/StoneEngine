# templates/ — 示例工程（不是项目创建入口）

> **新建游戏项目的唯一入口是 StoneEngine Editor 的「新建项目」向导**
> （启动主页「新建项目」/ 菜单「文件 → 新建 → 工程…」/ `Ctrl+Shift+N`）：
> 填写名称与根目录 → 选择引擎功能模块 → 确认创建。
> `StoneEngine.Scaffold` 已移除 `new`/`create`/`init`/`all` 手动创建入口；
> 本目录只保留已创建好的示例工程，**不会**被脚手架复制用来建项目。

本目录下的工程仅用于演示、回归与使用参考，**不是新建项目的模板来源**：

| 路径 | 说明 |
|---|---|
| `AIDemo/` | AI 示例工程：AI 工作台/调试叠加层、`.ainav` / `.aifsm` 资产与 `GuardBrain` 等脚本（旧 v1 工程，模块语义=全量）|
| `2d-TestProject/` | 渲染实验示例工程：`Data/Scenes/RenderLab.scene.json` |
| `GameWorkExamples/Fruit Ninja/` | 完整玩法示例工程：显式 `EnabledModules` = rendering/script/resources + audio/particles/triggers/gui |
| `EmptyProject/` | 历史最小独立宿主示例（`.csproj`：`Program.cs` + `GameEntry.cs` + `GameScene.cs` + `.Scripts` 示例）；用于构建/脚本回归夹具，不是编辑器工程格式 |
| `EngineFunctionTestProject/` | 历史全量功能演示（`.csproj`，GameDemo 12+ 场景）；用于演示/回归，不是编辑器工程格式 |

## 如何打开

- **`.smgproj` 编辑器示例**（`AIDemo`、`2d-TestProject`、`GameWorkExamples/Fruit Ninja`）：
  启动 `StoneEngine.Editor` → 启动主页「打开项目…」/ 菜单「文件 → 打开工程…」→ 选择对应 `.smgproj` → F5 构建运行
  （构建由编辑器 `PlayBuildService` 驱动，不走独立 csproj）。
- **历史独立宿主示例**（`EmptyProject`、`EngineFunctionTestProject`）：保留 `.csproj`，可用 `dotnet build`/`dotnet run`
  独立构建与运行；它们不在 `StoneEngine.sln` 内，改引擎 API 后需单独构建验证，仅作演示/回归夹具。

不要把这些示例当作手动创建项目的模板，也不要通过脚手架复制它们：新项目统一由编辑器「新建项目」向导创建。
相关文档：[README.md](../README.md)、[docs/CodeWiki/12-tools.md](../docs/CodeWiki/12-tools.md)、
[docs/CodeWiki/20-startup-and-dragdrop.md](../docs/CodeWiki/20-startup-and-dragdrop.md)、
[docs/CodeWiki/21-engine-module-config.md](../docs/CodeWiki/21-engine-module-config.md)。
