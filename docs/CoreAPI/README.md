# StoneEngine Core API 参考

本目录面向 **引擎扩展者与游戏代码作者**，说明 StoneEngine 宿主核心的公开 C# API：如何启动游戏、组织场景与节点、接入服务、扩展存档/资源加载，以及使用公共数据与诊断设施。文档基线为 2026-12-24 的 `main` 分支（`v1.0.0` 之后的开发状态）。

## 与其它文档的分工

| 文档 | 回答的问题 |
|---|---|
| 本目录（CoreAPI） | **有哪些公开类型与契约、调用关系和扩展点是什么？** 覆盖 `StoneEngine.Core`、宿主 `StoneEngine` 与运行配置 `StoneEngine.Runtime` |
| [CodeWiki 索引](../CodeWiki/README.md) | **某个子系统如何工作、怎样使用与验证？** 覆盖渲染、物理、Tilemap、GUI、AI、视频、骨骼动画、编辑器、打包等完整主题 |
| [脚本 API 参考](../CodeWiki/11-script-api.md) | 运行时 C# 脚本可见的成员速查、脚本基类与宿主侧脚本接口 |
| [骨骼动画 API 参考](../CodeWiki/25-skeletal-animation-api.md) | `StoneEngine.Skeletal` 的完整公开类型与签名 |

`CodeWiki` 是概念与操作指南，`CoreAPI` 是核心契约参考；`CoreAPI/05-type-index.md` 提供三个核心程序集全部公开类型的导航表。具体参数、默认值和内部实现细节以源码及其 XML 文档注释为准。

## 文档地图

| 文档 | 内容 |
|---|---|
| [01-runtime-lifecycle.md](01-runtime-lifecycle.md) | `EngineGame` 启动与帧循环、`SceneManager`/`Scene`、`Node`/`Component`、时间缩放、对象池 |
| [02-contracts.md](02-contracts.md) | 服务注册与初始化器、输入契约、资源与存档契约、更新契约、相机与渲染契约 |
| [03-metadata-and-diagnostics.md](03-metadata-and-diagnostics.md) | `[SceneProperty]` 等元数据特性、几何/设置数据、日志、异常守卫、性能采样 |
| [04-modules-and-assets.md](04-modules-and-assets.md) | 功能模块目录、可选模块运行时协议、资产加载器的两阶段流程、常见扩展配方 |
| [05-type-index.md](05-type-index.md) | `StoneEngine` / `StoneEngine.Core` / `StoneEngine.Runtime` 公开导出类型索引 |

## 程序集与命名空间

| 程序集 | 职责 | 主要命名空间 |
|---|---|---|
| `StoneEngine.Core` | 最内层契约与共享数据；不引用宿主或可选玩法模块 | `StoneEngine.Core`、`StoneEngine.Core.Pooling`、`StoneEngine.Animation`（事件载荷类型） |
| `StoneEngine` | 宿主与核心运行时：窗口、帧循环、场景/节点/组件、输入、事件总线、诊断 | `StoneEngine`、`StoneEngine.Nodes`、`StoneEngine.Components`、`StoneEngine.Events`、`StoneEngine.Modules`、`StoneEngine.Diagnostics` |
| `StoneEngine.Runtime` | 独立运行配置与校验：`game.json`、窗口、引擎设置、启动器 | `StoneEngine.Runtime`、`StoneEngine.Runtime.Launchers` |
| `StoneEngine.Utils` | 基础小工具，非核心扩展的稳定入口 | 以源码为准 |

渲染、物理、音频、动画、GUI、Tilemap、AI、Save、视频、骨骼动画分别位于同名 `StoneEngine.*` 程序集；其中除必要模块外都可按工程模块配置裁剪。它们的使用方法见 [CodeWiki 各主题](../CodeWiki/README.md)，本目录只描述扩展它们所需的公共边界。

## 约定

- 目标框架为 `net8.0-windows`，图形依赖 MonoGame WindowsDX；Core 类型本身尽量仅依赖基元类型、`System.*` 与少量 MonoGame 值类型。
- 项目开启可空引用类型；示例中的 `?` 表示可空返回值/参数，并非忽略。
- **原生服务容器优先**：新代码使用 `EngineGame.Services.AddService/GetService` 或 `RegisterService<T>`/`GetService<T>`。`GameServiceLocator` 是遗留静态门面，不用于新的子系统接线。
- **外部只实现公开契约**：脚本或游戏自定义组件可实现 `IUpdatable` / `IFixedUpdatable` 等公开接口；`IUpdatableDriver`、`IInitializableDriver`、`IEngineDisposable` 等为 `internal`，是引擎驱动面，不属于外部扩展 API。
- 事件订阅可能跨帧存活时，保存返回的 `IDisposable` 并及时释放；场景切换、运行会话结束时清理订阅。
- 修改公开 API 时同步更新本目录与相关 CodeWiki 页面，并运行 [CONTRIBUTING](../../CONTRIBUTING.md) 中列出的验证。

## 最小宿主示例

下面的示例只依赖核心程序集：定义游戏宿主和场景，注册到当前 `SceneManager`。渲染/音频等服务由实际工程的模块初始化器补齐。

```csharp
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Runtime;

public sealed class MyGame : EngineGame
{
    public MyGame() { }
    public MyGame(GameStartConfig config) : base(config) { }

    protected override void OnInitialize()
    {
        Scenes.Push(new MyScene(this));
    }
}

public sealed class MyScene : Scene
{
    public MyScene(EngineGame game) : base(game) { }

    protected override void LoadContentCore()
    {
        Node player = CreateNode("Player");
        Console.WriteLine($"玩家节点 Guid={player.Guid}");
    }
}

RuntimeHost.RunCustom<MyGame>(GameStartConfig.Default);
```

> 编辑器 F5 生成的独立游戏通常不手写上述宿主；它由 `game.json`、`SceneProjectGame` 与已启用模块驱动。该示例用于说明核心职责边界，不代替工程模板与模块接线。

## 相关入口

- 从零了解引擎：[架构与启动流程](../CodeWiki/01-architecture.md)、[核心模型](../CodeWiki/02-core-model.md)
- 工程模块接入：[引擎功能模块接入配置](../CodeWiki/21-engine-module-config.md)
- 存档格式与接入：[存档系统](../CodeWiki/13-save-system.md)
- 资源与清单：[资源加载与管理](../CodeWiki/14-resources.md)
- 引擎级配置：[EngineGame 组件检查器](../CodeWiki/18-engine-settings.md)
- 贡献与验证：[CONTRIBUTING](../../CONTRIBUTING.md)
