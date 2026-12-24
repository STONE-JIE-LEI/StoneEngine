using StoneEngine.Core;
using StoneEngine.Save.Async;

namespace StoneEngine.Save
{
    /// <summary>
    /// 存档系统桥接初始化器（与 <c>RenderManagerInitializer</c> / <c>TriggerSystemInitializer</c> 同模式）。
    /// <para>
    /// 用户游戏在构造函数中注册：
    /// <code>Services.AddService(typeof(ISaveSystemInitializer), new SaveSystemInitializer());</code>
    /// <c>EngineGame.InitializeComponents()</c> 取出并调用 <see cref="Initialize"/>。
    /// </para>
    /// <para>
    /// 初始化内容：
    /// <list type="number">
    /// <item>构造 <see cref="SaveSystem"/>（含 <see cref="SaveRegistry"/>）并注册到 <c>Services</c>，
    ///       使 <c>engine.GetService&lt;ISaveSystem&gt;()</c> 可用；</item>
    /// <item>注册引擎内置参与者（当前为 <c>Transform</c>），模块参与者由各模块自行追加；</item>
    /// <item>接入 <see cref="SavePump"/>：每帧由引擎循环驱动状态机（阶段 6 启用异步保存）。</item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class SaveSystemInitializer : ISaveSystemInitializer
    {
        /// <summary>
        /// 创建 <see cref="SaveSystem"/> 并接入引擎。
        /// </summary>
        /// <param name="game">宿主游戏实例（必须为 <see cref="EngineGame"/>）。</param>
        public void Initialize(object game)
        {
            if (game is not EngineGame engineGame)
                throw new System.ArgumentException("game must be an EngineGame instance", nameof(game));

            // 宿主访问抽象：活动场景 + 图形设备（缩略图用，延迟解析以避开初始化期空引用）
            var accessor = new ObjectGameAccessor(
                getActiveScene: () => engineGame.Scenes?.Current,
                getGraphicsDevice: () => engineGame.GraphicsDevice);

            var registry = new SaveRegistry();
            var system = new SaveSystem(accessor, registry);

            // 引擎内置参与者（模块参与者由各模块自行 Register）
            registry.Register(new Components.TransformSaveParticipant());

            // 各模块参与者：模块（L2/L3）不能反向引用 Save（L3），故各模块提供静态清单，此处统一登记
            RegisterAll(registry,
                Rendering.Save.RenderingSaveRegistration.CreateParticipants(),
                Physics.Save.PhysicsSaveRegistration.CreateParticipants(),
                Animation.Save.AnimationSaveRegistration.CreateParticipants(),
                Audio.Save.AudioSaveRegistration.CreateParticipants(),
                Triggers.Save.TriggersSaveRegistration.CreateParticipants(),
                Particles.Save.ParticlesSaveRegistration.CreateParticipants(),
                Skeletal.Save.SkeletalSaveRegistration.CreateParticipants());

            System.Diagnostics.Debug.WriteLine($"[Save] 已注册 {registry.RegisteredKeys.Count} 个内置参与者。");

            // 派生节点过滤：Tilemap 功能产物（碰撞体/事件区/生成物）不入档，加载时重建
            system.DerivedNodeFilter = Components.DerivedNodeTag.IsDerived;

            // 接入 Services：engine.GetService<ISaveSystem>() 可用
            engineGame.Services.AddService(typeof(ISaveSystem), system);

            // 主线程泵：每帧推进保存状态机（分帧采集 → 后台写出 → 收尾）
            engineGame.Components.Add(new SavePump(engineGame, system.Pump));

            // 缩略图：必须在「Draw 之后」读后备缓冲，故挂在渲染完成事件上
            engineGame.Rendering += (_, _) => system.OnFrameRendered();
        }

        /// <summary>把若干参与者序列登记进注册表（忽略重复键，键冲突不影响其它参与者）。</summary>
        /// <param name="registry">目标注册表。</param>
        /// <param name="groups">参与者分组。</param>
        private static void RegisterAll(SaveRegistry registry, params System.Collections.Generic.IEnumerable<ISaveParticipant>[] groups)
        {
            foreach (var group in groups)
                foreach (ISaveParticipant p in group)
                    registry.Register(p);
        }
    }
}
