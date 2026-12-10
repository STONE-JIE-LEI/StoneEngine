# 后处理效果集成（内置 + .ppef 自定义）

## 1. 分层结构

```
┌──────────────────────────── 编辑器集成层 ────────────────────────────┐
│ AssetCatalog / AssetImporter（.ppef 扫描、分类）                      │
│ PostProcessingPanel（效果链配置、内置参数、.ppef 参数、实时预览）      │
│ EditorProject.PostProcessing / PlayBuildPlanner（工程持久化 / F5）    │
└───────────────────────────────┬──────────────────────────────────────┘
                                │ 同一份 PostProcessingSettings
┌───────────────────────────────▼──────────────────────────────────────┐
│ 运行时调度层                                                         │
│ PostProcessingRenderer（Order 排序 + Source/Destination ping-pong）   │
│ PostProcessingEffectCollection（注册表，内置/自定义完全同路径）       │
│ PostProcessingSettingsApplier（配置 → 效果集合；效果集合 → 配置）     │
└───────────────┬──────────────────────────────────────────────────────┘
                │ IPostProcessingEffect
┌───────────────▼──────────────────┐   ┌───────────────────────────────┐
│ 内置效果模块                      │   │ 自定义效果模块                 │
│ BloomEffect                       │   │ PpefAsset（JSON 解析/校验）    │
│ ColorGradingEffect                │   │ PpefEffect（shader + 参数）    │
│ 继承 PostProcessingEffect         │   │ 同样继承 PostProcessingEffect  │
└──────────────────────────────────┘   └───────────────────────────────┘
```

- **内置效果模块**：C# 类持有自己的 shader、参数与中间 RT；在 `PostProcessingEffectCollection` 构造时静态注册。
- **自定义效果模块**：`.ppef` 只描述“用哪个 shader / technique / 参数 / 顺序”，由 `PpefEffect` 在运行时解释；不包含 C# 代码。
- **编辑器集成层**：只操作 `PostProcessingEffectCollection` 与 `PostProcessingSettings`，不区分内置/自定义（同样的 Enabled/Order/参数路径）。
- **调度层**：`PostProcessingRenderer` 不认识任何具体效果，只按 Order 运行启用的效果。

## 2. `.ppef` 文件格式

扩展名 `.ppef`，UTF-8 JSON（允许 `//` 注释与尾逗号）。定位与 `.sepa` / `.anim` / `.comc` 一致：
文件放在工程 `Content/` 下，由资产目录扫描、`AssetImporter` 导入，运行时按资产名解析。

```json
{
  "schema": 1,
  "name": "Vignette",
  "shader": "Shaders/post_vignette",
  "technique": "PostProcess",
  "inputTexture": "SceneTex",
  "order": 150,
  "enabled": true,
  "parameters": [
    { "name": "Intensity", "type": "float", "value": 0.8 },
    { "name": "Center", "type": "vector2", "value": [0.5, 0.5] },
    { "name": "Tint", "type": "color", "value": [1, 0.8, 0.6, 1] },
    { "name": "Mask", "type": "texture", "value": "Textures/mask" }
  ]
}
```

| 字段 | 必填 | 说明 |
|---|---|---|
| `schema` | 否 | 当前为 1；未知字段忽略。 |
| `name` | 否 | 显示名；缺省 = 文件名。 |
| `shader` | 是 | Content 下的 shader 资源名（去扩展名），如 `Shaders/post_vignette`；加载 `.mgfxo`。 |
| `technique` | 否 | Technique 名；空 = 第一个。 |
| `inputTexture` | 否 | 输入纹理参数名，默认 `SceneTex`。 |
| `order` | 否 | 链内顺序，默认 150。 |
| `enabled` | 否 | 默认 true。 |
| `parameters` | 否 | 参数声明；类型见下表。 |

参数类型：

| `type` | 值示例 | 编辑器控件 |
|---|---|---|
| `float` | `0.8` | DragFloat |
| `int` | `2` | DragInt |
| `bool` | `true` | Checkbox |
| `vector2` | `[0.5, 0.5]` | DragFloat2 |
| `vector3` | `[1, 2, 3]` | DragFloat3 |
| `vector4` | `[1, 2, 3, 4]` | DragFloat4 |
| `color` | `[1, 0.8, 0.6, 1]` 或 `#FFCC99FF` | ColorEdit4 |
| `texture` | `"Textures/mask"` | 资源名输入（运行时按名加载） |

### Shader 约定

- 全屏 Pass 的顶点着色器由引擎 `SpriteBatch` 提供；`.fx` 只需写 **PixelShader**。
- 输入纹理参数（默认 `SceneTex`）+ 输出到 `PostProcessingContext.Destination`。
- 参数通过 `Effect.Parameters[name].SetValue(...)` 写入；参数名区分大小写。
- shader 编译产物 `.mgfxo` 必须存在；缺失时效果在编辑器中显示 `LoadError` 并跳过绘制。

## 3. 编辑器中的可配置项与预览

打开：菜单「工具/视图 → 后处理」（或以后从资源面板双击 `.ppef` 进入）。

- **内置效果**
  - Bloom：启用、Order、Quality、Threshold、Intensity、Radius。
  - Color Grading：启用、Order、Exposure、Contrast、Saturation、Vignette、TintColor。
- **自定义效果**
  - 从 `Content/**/*.ppef` 下拉添加；列表显示启用/Order/移除。
  - 按 `.ppef` 参数声明自动生成控件（float/int/bool/Vector2..4/Color/Texture）。
- **预览**：改动直接写入当前编辑器的 `PostProcessingRenderer.Effects`，视口即时重绘；UI/ImGui 不受后处理影响。
- **保存**：面板「保存到工程」写入 `EditorProject.PostProcessing` 并保存 `.smgproj`；未保存时也会先写回内存，保证 F5/F6 使用当前链。

## 4. 运行时应用

- F5 构建：`PlayBuildPlanner.CreateManifest` 把 `EditorProject.PostProcessing.Clone()` 写入 `game.json`。
- Player：`SceneProjectGame` 在设置 shader 搜索根后调用
  `PostProcessingSettingsApplier.Apply(postRenderer.Effects, manifest.PostProcessing, ContentRoot)`。
- 内置效果：按 kind 设置静态单例的 Enabled/Order/参数。
- 自定义效果：按 asset 名解析 `Content/<asset>.ppef` → `PpefEffect` → `Add`，与内置效果同一 Order 链。

## 5. 新增效果时的扩展点

### 自定义效果（推荐，无需改引擎代码）

1. 在 `Content/Shaders/` 写 `.fx`（仅 PixelShader），编译为同名 `.mgfxo`；
2. 在 `Content/` 新建 `.ppef`，填 `shader` / `technique` / `parameters`；
3. 编辑器「后处理」面板点「刷新资产」→ 添加 `.ppef` → 调参 → 保存到工程；
4. F5/Player 自动从 `game.json` 应用。

### 内置效果（引擎级）

1. 继承 `PostProcessingEffect`，实现 `OnLoadCore` / `Render`；
2. 在 `PostProcessingEffectCollection` 注册静态单例，并在 `PostProcessingEffectKinds` / `PostProcessingSettingsApplier` 增加配置读写；
3. 编辑器面板增加对应控件（或按已有 Builtin 模式扩展）。

## 6. 关键文件

- `StoneEngine.Rendering/PostProcessing/IPostProcessingEffect.cs` / `PostProcessingEffect.cs`
- `StoneEngine.Rendering/PostProcessing/PostProcessingRenderer.cs` / `PostProcessingEffectCollection.cs`
- `StoneEngine.Rendering/PostProcessing/PpefAsset.cs`（格式解析）
- `StoneEngine.Rendering/PostProcessing/PpefEffect.cs`（自定义效果运行时）
- `StoneEngine.Rendering/PostProcessing/PostProcessingSettingsApplier.cs`（配置 ↔ 效果）
- `StoneEngine.Core/PostProcessingSettings.cs`（工程/game.json 数据契约）
- `Editor/StoneEngine.Editor/UI/PostProcessingPanel.cs`
- `Editor/StoneEngine.Editor/Data/AssetCatalog.cs` / `AssetImporter.cs`
- `Editor/StoneEngine.Editor/Data/EditorProject.cs` / `Play/PlayBuildPlanner.cs`
- `StoneEngine.Player/SceneProjectGame.cs`
