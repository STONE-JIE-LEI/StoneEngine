# 20. 启动主页、最近项目与纹理拖拽

本文覆盖编辑器近期的入口体验与纹理拖拽工作流。

## 1. 启动主页

没有打开工程时，编辑器显示整窗启动主页：

- 「新建项目」：打开三步向导：项目名称/根目录 → 引擎功能模块配置 → 确认创建。
- 「打开项目…」：选择 `.smgproj`（快捷键 `Ctrl+O`）。
- 「最近的项目」：显示最近打开的工程，可单独移除或清空列表。
- 新建快捷键：`Ctrl+Shift+N`。

> **项目创建的唯一入口就是上述编辑器向导**：`StoneEngine.Scaffold` 已移除 `new`/`create`/`init`/`all`
> （调用会提示「请通过 StoneEngine Editor 新建项目」并返回非 0）；`templates/` 下的工程仅作演示/回归，
> **不是创建入口**：`.smgproj` 示例（AIDemo / 2d-TestProject / Fruit Ninja）用编辑器「打开项目…」打开，
> `EmptyProject` / `EngineFunctionTestProject` 是可用 `dotnet build` 构建的历史独立宿主示例。详见 [12-tools.md](12-tools.md) 与
> [21-engine-module-config.md](21-engine-module-config.md)。

最近项目由 `RecentProjectsStore` 保存到：

```text
%LocalAppData%\StoneEngine\recent-projects.json
```

该文件属于本机用户配置，不属于仓库或工程内容。打开工程后进入正常的编辑器工作区。

向导的具体校验、模块闭包和模块设置见 [21-engine-module-config.md](21-engine-module-config.md)。

## 2. 纹理拖拽创建 Sprite

纹理有三种编辑器内拖拽源和一种系统拖入源：

| 来源 | 说明 |
|---|---|
| 「内容」面板纹理列表行 | 按住纹理条目拖到视口 |
| 「内容」面板纹理预览大图 | 对已选中的纹理直接拖拽预览图 |
| 「项目文件」面板纹理文件 | `.png/.jpg/.jpeg` 文件条目也可作为源 |
| Windows 资源管理器 | 拖入视口后自动导入 Content，再创建 Sprite |

落点即 Sprite 的初始世界位置（默认中心 Pivot）。节点会：

- 包含 `Transform`（落点 Position）与 `Sprite`（绑定纹理名 + 绘制 Order）；
- 自动选中新节点；
- 使用单条 `DocSnapshotCommand`，可以一次撤销/重做；
- 节点名自动避让已有名称，不覆盖同名节点。

支持的外部图片格式为 `.png/.jpg/.jpeg`。从资源管理器拖入会先由 `AssetImporter` 导入
Content，再刷新目录并绑定。已位于 Content 内的文件直接按现有资产处理，不会出现
“自己复制自己”的异常。

### 实现要点（维护者）

- 拖拽 payload 使用 `AssetDragDrop.PayloadId`（`STONE_ASSET`），载荷是资产名。
- 源端调用 `ImGui.BeginDragDropSource()`，设置静态的 `AssetDragDrop.PendingAssetName` 用于预览；
  取消拖拽时下一帧清理。
- 目标端必须用 `AcceptDragDropPayload(...).NativePtr != null` 判断实际被接受的载荷，
  不能只相信静态名字。
- **关键**：拖拽期间源 item 处于 Active 状态，普通 `IsItemHovered()` 会被 ImGui 判为 false。
  视口目标必须使用：

  ```csharp
  ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)
  ```

  否则不会进入 `BeginDragDropTarget()`，表现就是“拖了但没有反应”。

此前场景标签、节点模板的拖入共用同一目标分支，因此该修正也一并恢复了它们的落点检测。

## 3. 工程文件格式版本

`.smgproj` 包含 `FormatVersion`，当前 `CurrentFormatVersion = 2`（v2 新增 `EnabledModules` 引擎功能模块清单）：

- 保存时写入当前版本；
- 读取旧文件时缺少版本按兼容旧格式处理；
- 高于当前版本的未来文件被拒绝，避免旧编辑器静默写坏新工程。
- v1 旧文件没有 `EnabledModules` → 兼容语义为启用全部模块；新工程向导写入显式模块闭包列表。

## 4. 构建环境

仓库根 `Directory.Build.props` 会把 `STONE_ENGINE_ROOT` 自动推导为当前仓库路径。
不再要求运行环境变量工具或手动设置环境变量；只有引擎源码与工程不在同一仓库时才需要覆盖。
仓库根和 `src/Engine`、`src/Editor` 均带 `global.json`（SDK `8.0.422`）。

## 5. 相关文件

- `src/Editor/StoneEngine.Editor/UI/HomePanel.cs`
- `src/Editor/StoneEngine.Editor/Data/RecentProjectsStore.cs`
- `src/Editor/StoneEngine.Editor/Scenes/AssetDragDrop.cs`
- `src/Editor/StoneEngine.Editor/UI/ContentPanel.cs`
- `src/Editor/StoneEngine.Editor/UI/ProjectExplorerPanel.cs`
- `src/Editor/StoneEngine.Editor/UI/ViewportPanel.cs`
- `src/Editor/StoneEngine.Editor/EditorApp.AssetDrop.cs`
- `src/Editor/StoneEngine.Editor/EditorApp.FileDrop.cs`
- `src/Engine/StoneEngine/IMEWindowHook.cs`
