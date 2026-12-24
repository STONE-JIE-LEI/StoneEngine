using System;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

// ★ 内部驱动面（IUpdatableDriver / IFixedUpdateDriver）只对引擎各模块与官方工具开放。
//   `StoneEngineScripts`（脚本程序集）与模板游戏（EmptyProject / GameDemo）**刻意不在名单里** ——
//   这是「内部接口对外不可访问」的硬约束来源：脚本编译时根本看不到这两个类型。
//   ⚠ 不要为了"让某个工具用上"把脚本程序集加进来，那会让整套可见性隔离失效。
[assembly: InternalsVisibleTo("StoneEngine")]
[assembly: InternalsVisibleTo("StoneEngine.Animation")]
[assembly: InternalsVisibleTo("StoneEngine.Audio")]
[assembly: InternalsVisibleTo("StoneEngine.GUI")]
[assembly: InternalsVisibleTo("StoneEngine.Particles")]
[assembly: InternalsVisibleTo("StoneEngine.Physics")]
[assembly: InternalsVisibleTo("StoneEngine.Rendering")]
[assembly: InternalsVisibleTo("StoneEngine.Resources")]
[assembly: InternalsVisibleTo("StoneEngine.Runtime")]
[assembly: InternalsVisibleTo("StoneEngine.Save")]
[assembly: InternalsVisibleTo("StoneEngine.SceneAssets")]
[assembly: InternalsVisibleTo("StoneEngine.Script")]
[assembly: InternalsVisibleTo("StoneEngine.Skeletal")]
[assembly: InternalsVisibleTo("StoneEngine.Tilemap")]
[assembly: InternalsVisibleTo("StoneEngine.Triggers")]
[assembly: InternalsVisibleTo("StoneEngine.Video")]
[assembly: InternalsVisibleTo("StoneEngine.Editor")]
[assembly: InternalsVisibleTo("StoneEngine.ConsoleVerify")]
[assembly: InternalsVisibleTo("StoneEngine.Scaffold")]

namespace StoneEngine.Core
{
    // ==================================================================================
    //  更新契约的三层结构（2026-11-30 架构调整）
    //
    //   ① 业务配置面（public，脚本可读写）      IUpdatableSettings / IFixedUpdateableSettings
    //        —— 只回答「是否参与、按什么顺序参与」，不构成对驱动循环的接管。
    //   ② 外部兼容面（public，外部可实现）      IUpdatable / IFixedUpdatable
    //        —— 脚本或游戏代码写自定义组件时实现它；引擎在内部驱动**全部跑完之后**再调用。
    //   ③ 内部驱动面（internal，引擎专用）      IUpdatableDriver / IFixedUpdateDriver
    //        —— 引擎组件的真正驱动入口。脚本看不到类型、具体类型上也调不到方法（显式实现）。
    //
    //  为什么要分 ②③ 而不是只留一个接口：
    //    驱动入口一旦对外可见，脚本就能伪造帧驱动（同帧重入、绕过 Enabled/时间缩放）。
    //    旧方案靠 Roslyn 语义扫描 + [EngineBottom] 拦（编译期），漏一个标注就是一个洞，
    //    且误伤频发。改成 internal 后由 C# 类型系统保证：**不是标注正确，而是根本看不见**。
    // ==================================================================================

    /// <summary>
    /// <b>逐帧更新的业务语义面</b>（外部可自由读写）：控制"自己的组件是否参与逐帧更新、
    /// 按什么顺序参与"。纯配置能力，不构成对引擎驱动循环的接管。
    /// </summary>
    public interface IUpdatableSettings
    {
        /// <summary>是否参与逐帧更新。禁用后引擎不再驱动它。</summary>
        bool Enabled { get; set; }

        /// <summary>逐帧更新顺序（数值越小越先执行）。</summary>
        int UpdateOrder { get; set; }
    }

    /// <summary>
    /// <b>固定步长更新的业务语义面</b>：见 <see cref="IUpdatableSettings"/> 的同类说明。
    /// </summary>
    public interface IFixedUpdateableSettings
    {
        /// <summary>是否参与固定步长更新。</summary>
        bool Enabled { get; set; }

        /// <summary>固定步长更新顺序（数值越小越先执行）。</summary>
        int UpdateOrder { get; set; }
    }

    /// <summary>
    /// <b>逐帧更新 · 外部兼容接口</b>：脚本 / 游戏代码的自定义组件实现它即可被引擎驱动，
    /// 与引擎内部组件的行为<b>完全一致</b>（同样参与 UpdateOrder 排序、同样受 Enabled 控制）。
    /// <para>
    /// <b>调用时机</b>：节点更新时先跑完全部内部驱动面（<c>IUpdatableDriver</c>，引擎组件），
    /// 再跑外部兼容面。同一组件若同时实现两者，只走内部通道（不会驱动两次）。
    /// </para>
    /// <para>
    /// ★ 与 MonoGame <c>Microsoft.Xna.Framework.IUpdateable</c> 的区别：后者是游戏框架自己的
    /// 组件契约（携带 EnabledChanged/UpdateOrderChanged 事件），本接口是引擎节点树的更新契约，
    /// 语义更窄、无事件。新代码请用本接口。
    /// </para>
    /// </summary>
    public interface IUpdatable
    {
        /// <summary>是否参与逐帧更新。</summary>
        bool Enabled { get; }

        /// <summary>逐帧更新顺序（数值越小越先执行）。</summary>
        int UpdateOrder { get; }

        /// <summary>逐帧更新回调。</summary>
        /// <param name="gameTime">当前帧游戏时间（已应用节点时间缩放）。</param>
        void Update(GameTime gameTime);
    }

    /// <summary>
    /// <b>固定步长更新 · 外部兼容接口</b>：见 <see cref="IUpdatable"/> 的同类说明。
    /// </summary>
    public interface IFixedUpdatable
    {
        /// <summary>是否参与固定步长更新。</summary>
        bool Enabled { get; }

        /// <summary>固定步长更新顺序（数值越小越先执行）。</summary>
        int UpdateOrder { get; }

        /// <summary>固定步长更新回调。</summary>
        /// <param name="gameTime">固定步长游戏时间。</param>
        void FixedUpdate(GameTime gameTime);
    }

    /// <summary>
    /// <b>引擎逐帧驱动面</b>（内部）。只能由 <c>Node.Update</c> / 节点树更新链调用。
    /// <para>
    /// <b>对外不可访问是结构性的，不是靠检查</b>：
    /// <list type="number">
    /// <item>接口是 <c>internal</c> ⇒ 脚本程序集编译期看不到这个类型（CS0246）；</item>
    /// <item>实现方以<b>显式接口实现</b>提供方法（<c>void IUpdatableDriver.Update(...)</c>）
    ///        ⇒ 即使拿到组件实例，具体类型上也没有这个方法可调。</item>
    /// </list>
    /// </para>
    /// </summary>
    [EngineBottom(EngineBottomCategory.Driver,
        "引擎内部逐帧驱动入口。外部请实现 IUpdatable（外部兼容接口），行为完全一致，由引擎在内部驱动之后调用。")]
    internal interface IUpdatableDriver
    {
        /// <summary>逐帧驱动调用（引擎内部专用）。</summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        void Update(GameTime gameTime);
    }

    /// <summary>
    /// <b>引擎固定步长驱动面</b>（内部）。见 <see cref="IUpdatableDriver"/> 的可见性说明。
    /// </summary>
    [EngineBottom(EngineBottomCategory.Driver,
        "引擎内部固定步长驱动入口。外部请实现 IFixedUpdatable（外部兼容接口），行为完全一致，由引擎在内部驱动之后调用。")]
    internal interface IFixedUpdateDriver
    {
        /// <summary>固定步长驱动调用（引擎内部专用）。</summary>
        /// <param name="gameTime">固定步长游戏时间。</param>
        void FixedUpdate(GameTime gameTime);
    }

    /// <summary>
    /// 【兼容期保留】旧的固定步长契约（业务面 + 驱动面合体）。
    /// <para>
    /// 新代码请改用：业务配置 <see cref="IFixedUpdateableSettings"/> +
    /// 外部实现 <see cref="IFixedUpdatable"/>（脚本/游戏组件）或引擎内部驱动面（引擎组件）。
    /// </para>
    /// </summary>
    [Obsolete("兼容期保留。外部请实现 IFixedUpdatable（+ IFixedUpdateableSettings 调开关/顺序）；引擎组件实现 IFixedUpdateDriver。")]
    public interface IFixedUpdateable
    {
        /// <summary>是否启用。禁用后引擎不再调用 <see cref="FixedUpdate"/>。</summary>
        bool Enabled { get; }

        /// <summary>固定更新顺序，数值越小越先执行（用于依赖排序）。</summary>
        int UpdateOrder { get; }

        /// <summary>固定步长更新回调。</summary>
        /// <param name="gameTime">当前游戏时间（含已缩放时间）。</param>
        void FixedUpdate(GameTime gameTime);
    }
}
