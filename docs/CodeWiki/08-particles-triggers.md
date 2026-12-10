# 08. 粒子与触发器

## 粒子系统（StoneEngine.Particles）

CPU 模拟的 2D 粒子：`ParticleEmitter`（发射器组件）+ 曲线/渐变配置 +
`ParticleRendererInstaller`（渲染器注册）。

- 配置数据：
  - `ParticleEmitterData`：发射配置（数量、速率、形状、速度、寿命、尺寸、颜色、纹理等）；
  - `ParticleCurve` + `ParticleCurveKey`（`ParticleCurveInterpolation`）：数值曲线；
  - `ParticleGradient` + `ParticleGradientKey`：颜色渐变；
  - `ParticlePresets`：预设（快速开箱；`ParticlePresets.Presets` 是编辑器下拉数据源）。
- 运行时：`Particle` 个体 + `ParticleLifecycle`；纹理解析 `ParticleTextureResolver`。
- **不序列化 particle buffers**：粒子不存档，加载后由源数据重建。
  存档只存发射器配置。

### 场景资产（M3）

- 组件属性 **`ParticleSystem.EmitterData`**（`List<ParticleEmitterData>`）是发射器配置的可序列化投影：
  - 读 = 每个运行时发射器的深拷贝；
  - 写 = 按索引 `SetData` 同步（数量不变时保留粒子缓冲，调参不清空正在飞的粒子）；
  - 旧场景没有该字段 ⇒ 发射器为空；读取端不做隐式迁移。
- `ParticleEmitterData` 的全部公共属性都带 `[SceneProperty]`，检查器的容器/嵌套树可直接编辑；
  曲线/渐变（`Lifecycle`）不标 `[SceneProperty]`，由粒子编辑面板专门绘制。
- `ParticleLifecycle` / `ParticleCurve` / `ParticleGradient` 的计算属性带 `[JsonIgnore]`；
  关键帧由 `ParticlesSceneSerialization` 注册的专用转换器写入 `{time,value}` / `{time,color}`。
- **纹理引用是 `assets.json` 资产名**（不是文件路径）：`ParticleSystemInitializer` 把
  `ParticleTextureResolver` 接到 `IResourceManager.Load<Texture2D>`；空值 = 内置软圆纹理。
- **图集随机纹理**：`ParticleEmitterData.AtlasAsset`（`.sepa` 资产名，编辑器用）+
  `SourceRects`（区域矩形列表，运行时用）；`Particle.SourceRect` 每粒子独立。
  编辑器导入 `.sepa` 时把 `texture` 写进 `TextureUri`、全部 region 烘焙进 `SourceRects`；
  运行期每个新粒子随机抽一个区域，**Player 不读取 .sepa**（无 Animation 依赖）。
  `ParticleRenderer` 与面板预览都按每粒子 `SourceRect` 计算源宽/中心（不同尺寸帧等比缩放）；
  无图集时回退单 `SourceRect` / 整张纹理。
- **跟随节点缩放/旋转**：`ParticleTransformMath.Apply` 只把节点世界缩放作用到粒子**尺寸**
  （`(|sx|+|sy|)/2`）、节点世界旋转加到粒子**朝向**；粒子位置保持世界模拟坐标。
  节点平移/`Position` 变化只影响后续新粒子，不重定位已有粒子 —— 鼠标拖尾、爆炸飞散依赖这一点。
  `Position` 仍是世界发射原点；面板预览同样使用该口径。
- **颜色回退**：颜色轨道少于 2 个关键帧时，粒子颜色由 `StartColorMin/Max → EndColorMin/Max`
  线性插值；插值用 `Color.Lerp`（早期用 0~1 归一化 `Color` 构造传 0..255，会全变白）。
- **粒子预设 `.sepps`**（Particle Preset）：引擎元数据 JSON
  `{ "version":1, "name":"...", "emitters":[ParticleEmitterData...] }`；
  粒子面板「预设文件…」可导出选中/全部发射器、导入替换或追加。
  复用场景资产转换器（Color/Vector2/Rectangle/曲线/渐变），不包含运行时粒子池；
  `.sepps` 进入 Content 扫描白名单，但不参与运行时依赖。
- **常用预设**：23 个（火焰/烟雾/爆炸/火花/余烬/血液/碎石/尘土/水花/气泡/落叶/魔法/治疗/
  传送门/毒气/烟花/星光/彩带/枪口/拖尾/雨/雪/雾），全部由 `ParticleEmitter` 参数与曲线生成。
- **方法检查器**：`ParticleSystem.Burst` / `Clear` 带 `[SceneMethod]`，检查器「方法」面板
  可直接「爆发粒子」「清除粒子」；Burst 受全局粒子上限预算，Clear 只清存活粒子。
- **编辑器粒子面板**（`ParticleEditorPanel`）：发射器增删/复制/排序、预设、参数、曲线/渐变画布、
  纹理下拉与缺失提示、图集导入/重新导入/编辑图集、面板内 RT 预览、.sepps 预设文件、预览暂停/爆发/清除；
  `ParticleSystem.PreviewPaused` 仅编辑态生效、不进场景。
- **构建预检**：`BuildPreflight` 递归扫描嵌套成员的 `[SceneProperty(AssetType)]`，缺失
  `EmitterData[i].TextureUri` / `EmitterData[i].AtlasAsset` 会在构建前报错（Shader 仍为 warning）。

```csharp
var ps = node.AddComponent<ParticleSystem>();
ps.AddEmitter(ParticlePresets.CreateSmoke());   // 或 CreateFire / CreateExplosion / 自定义 ParticleEmitter
ps.Burst();                                      // 爆发一次；连续发射见 EmitContinuously / 组件 Update

// 代码构造发射器配置（编辑器里走 ParticleSystem.EmitterData 提交）
ps.AddEmitterData(ParticlePresets.CreateData("rain"));
```

参考实现：`ParticleDemoScene`。

### 全局粒子总系统 `ParticleWorld`

由 `IParticleSystemInitializer` / `ParticleSystemInitializer` 创建，挂到
`EngineGame.Components`，可在编辑器「引擎设置 → 粒子总系统」调整：

- `ParticlesEnabled`：全局冻结/恢复粒子更新；
- `EmissionScale`：连续发射与 Burst 数量倍率（0–4）；
- `MaxTotalParticles`：全局存活上限，0 = 不限；
- `ClearOnSceneChange`：切换场景时清空已注册系统；
- `ActiveParticleCount` / `RegisteredSystemCount`：只读状态。

未注册粒子初始化的宿主保持旧行为（`ParticleWorld.Instance == null`）。

---

## 触发器系统（StoneEngine.Triggers）

`Trigger` / `TriggerTarget` 组件：区域触发（Enter / Stay / Exit 三阶段）。

- 面积形状：`ITriggerShape`（矩形/圆形等）+ `TriggerShapeHelper`、
  `TriggerShapeKind`；`TriggerPhase` 阶段枚举。
- 配置：`Layer`（`TriggerLayer.Zone/Player` 等）、`TargetMask`、`OneShot`、
  `ExplicitTargets`（跨对象引用，可存档）。
- 三种**可独立勾选**的接触方式（`Trigger.DetectColliders / DetectTriggerBodies / DetectTriggerShapes`）：
  1. **触发器 + 刚体 vs 普通碰撞体**：目标有 `RigidBody2D`、没有 `Trigger`；
     用双方 RigidBody 碰撞体（Box/Circle/Polygon/Loop）相交。默认关闭。
  2. **触发器 + 刚体 vs 触发器 + 刚体**：目标同时有 `Trigger` 与 `RigidBody2D`；
     仍用双方 RigidBody 碰撞体相交。默认关闭。
  3. **触发器 vs 触发器**：双方都有 `Trigger`，**只按 Trigger 设置的形状**相交；
     目标必须勾 `TriggerTarget.UseTriggerShape`。默认开启（但目标默认未勾选，故旧场景行为不变）。
- **旧的「目标原点进入判定框」点判定已移除**：目标必须属于上述三类之一。
- 碰撞体世界几何由 `RigidBody2D` 实现 `IColliderShape2D` 提供（节点世界位置 + Offset、
  形状偏移/顶点随节点世界旋转、物理不应用节点缩放），触发器模块只面向接口，不依赖 Physics。
- 运行时事件：`TriggerEventArgs`（`ContactPoint` 为碰撞体中心中点或形状接触点）。
- **瞬态 contact 不入档**；Trigger/TriggerTarget 的**区域参数 + 目标 Guid 引用持久化**
  （引用回填见 [13-save-system.md](13-save-system.md) 两阶段模型）。
- **M2 编辑器接入**：
  - `ITriggerShape` 不直接进场景；`ShapeKind / ShapeOffset / ShapeSize / ShapeRadius /
    ShapeSegments / ShapeVertices` 为可序列化镜像字段，逐字段写入时重建 Shape；
  - **判定框默认按世界尺寸**（`ShapeFollowsNodeScale=false`）：80×80 就是 80×80 世界像素，
    不会因为节点 Scale=5 膨胀成 400×400；需要跟随缩放时在 Trigger 勾选“跟随节点缩放”；
  - `Layer / TargetMask / OneShot / Detect*`、`TriggerTarget.Layer / Tag / UseTriggerShape`
    均有 `[SceneProperty]`；
  - `TriggerGizmo` 提供矩形/圆/多边形可视化与偏移/尺寸拖拽；
  - `EnterCallback / StayCallback / ExitCallback` 只存 `[EventCallback]` 方法名，
    `TriggerCallbackBinding` 运行时反射调用，**不序列化 C# delegate**。

```csharp
var t = new Trigger(new RectangleTriggerShape(Vector2.Zero, 100f, 60f))
{
    Layer = TriggerLayer.Zone, TargetMask = TriggerLayer.Player,
    DetectColliders = true,       // 方式1：需要本节点有 RigidBody2D
};
node.Components.Add(t);
```

- 接线：`Services.AddService(typeof(ITriggerSystemInitializer), new TriggerSystemInitializer())`；
  不注册则 Trigger/TriggerTarget 不执行检测。
- 判定入口：`TriggerContactResolver.TryResolve(trigger, target, out kind, out contact)`
  （纯函数，ConsoleVerify 可直接断言），由 `TriggerSystem` 每固定步遍历场景节点调用。

参考实现：`TriggerDemoScene`（方式 1）、Tilemap 同模块 `TileMapEventZone`（事件区随块增量构建）。