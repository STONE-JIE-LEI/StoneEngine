# 01. 架构与启动流程

## 分层

```
L4  游戏工程        编辑器工程（.smgproj，由编辑器「新建项目」向导创建）；templates/* 仅为示例工程
L3  编排层          StoneEngine.Save        跨模块能力（存档）
L2  功能模块        Rendering Physics Audio Animation Particles Triggers
                   Resources Tilemap GUI ImGui Script AI
L1  宿主+运行时     StoneEngine              EngineGame / SceneManager / Scene / Node / Component / InputPipeline
L0  基础            StoneEngine.Core (契约)  StoneEngine.Utils (工具)
```

依赖约束：**上层引用下层，模块间不互相反向依赖**。
- `StoneEngine.Core` 只放契约与元类型：`I*Initializer`、`ISave*`、`InputCode`、`Size2` 等，不引用宿主。
- `StoneEngine.Rendering` 等 L2 模块引用 Core + StoneEngine。
- `StoneEngine.Save` 是编排层，直接引用各模块（收拢参与者），**不反向依赖游戏**。
- 模板工程经 `$(STONE_ENGINE_ROOT)` 引用引擎项目，禁止相对路径；仓库根
  `Directory.Build.props` 会自动把该属性推导为仓库路径，仅在引擎位于仓库外时才需手动设置。

## 子系统接线（I*Initializer 模式）

三处代码协作，缺一即静默禁用：

```csharp
// ① Core 声明契约（参数 object game，避免 Core 反向依赖宿主）
public interface IXxxInitializer { void Initialize(object game); }

// ② 游戏构造函数注册
Services.AddService(typeof(IXxxInitializer), new XxxInitializer());

// ③ EngineGame.InitializeComponents() 消费（顺序固定）
```

`EngineGame.InitializeComponents()`（[EngineGame.Design.cs](../../src/Engine/StoneEngine/EngineGame.Design.cs)）
按以下顺序接线，全部走 `?.`（未注册则跳过）：

```
Rendering → Audio → InputPipeline → Resources → Script → Physics → Triggers → AI → Save
```

> **新增子系统铁律**：必须在此追加消费，否则对应子系统静默禁用。
> `Scaffold verify-save` 阶段 0 会反射枚举 Core 全部 `I*Initializer` 并核对源码接线，
> 遗漏直接 FAIL —— 这是一道防"接口写了、注册了、但没人消费"的护栏。

> ⚠️ **勿用 `GameServiceLocator.ScanAssembly`**：存在已知 bug（`iface.GetType()` 应为
> `iface`）。一律用原生 `Services.AddService/GetService`。

## 启动流程

```
Program: RuntimeHost.RunCustom<MyGame>(config)
  → new MyGame(config)：构造函数 RegisterServices()（AddService 各 I*Initializer）
  → Game.Run()
    → EngineGame.Initialize()
        ① InitializeComponents()：场景管理器 + 各子系统 Initializer（上述顺序）
        ② ScanGameService()：扫描主程序集 IGameService（GameServiceLocator）
        ③ 初始化各服务、输入系统（InitializeInput：键盘鼠标设备 + GamePlay 上下文 + 四个轴动作）
        ④ OnInitialize()：游戏回调（通常 Scenes.Push(首个场景)）
    → 每帧主循环（EngineGame.Update / Draw）
  → OnLoadContent() 游戏回调
```

## 每帧循环

`EngineGame.Update(gameTime)`：
- 固定步长循环驱动 `FixedTick`（物理等固定步进逻辑）
- `SceneManager.Update` 派发到当前场景栈（活动场景 + 子场景），事件 `Ticking`

`EngineGame.Draw(gameTime)`：
- 处理窗口视口 / 信箱适配 → 清屏（`Scenes.Current.EffectiveScreenClearColor`）→
  `RenderManager` 渲染管线 → blit 到窗口；事件 `Rendering` / `RenderManager.Rendered`

## 场景栈语义

- **Push（叠加）**：新场景压栈，旧场景受 `UnloadPolicy` 控制冻结（Frozen）——冻结场景
  不再 Update，但仍参与显示（见 [02-core-model.md](02-core-model.md) 的 VisibleSubScene）。
- **Pop（退出）**：弹栈并恢复下层场景。
- **Change / Goto（替换）**：切换当前场景（旧场景按策略卸载）。
- 子场景（SubScene）：挂在父场景上的场景对象，作为场景层参与绘制，
  `ActiveSubScene`（更新语义）与 `VisibleSubScene`（显示语义）分离。

参考实现：`templates/EngineFunctionTestProject/2d-windows-dx11/Demo.cs`（MainScene 为根，
F4/F5 切关、Esc 暂停递归冻结到子场景）。
示例工程仅供演示/回归，不是项目创建入口——创建统一走 StoneEngine Editor「新建项目」向导。
