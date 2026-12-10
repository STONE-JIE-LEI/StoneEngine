using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using XnaIUpdateable = Microsoft.Xna.Framework.IUpdateable;

namespace StoneEngine.Components
{
    /// <summary>
    /// 可更新组件抽象基类：继承 <see cref="Component"/>，并默认实现
    /// <see cref="XnaIUpdateable"/>（每帧 Update）与 <see cref="IFixedUpdateable"/>（固定步长 FixedUpdate）。
    ///
    /// <para>适用场景：</para>
    /// <list type="bullet">
    /// <item>玩家控制、敌人 AI 等需要每帧 Update 的逻辑组件</item>
    /// <item>物理同步、状态轮询等需要固定步长 FixedUpdate 的组件</item>
    /// <item>未来脚本组件、行为驱动组件等只需要写 Update/FixedUpdate 方法的类</item>
    /// </list>
    ///
    /// <para><b>驱动面与业务面已分离</b>（脚本底层边界重构）：</b>
    /// <list type="bullet">
    /// <item><b>业务面</b>（<see cref="IUpdatableSettings"/> / <see cref="IFixedUpdateableSettings"/>）：
    /// <c>Enabled</c> / <c>UpdateOrder</c> 可读写，对脚本<b>完全开放</b>。</item>
    /// <item><b>驱动面</b>（<see cref="IUpdatableDriver"/> / <see cref="IFixedUpdateDriver"/>）：
    /// <c>Update</c> / <c>FixedUpdate</c> 以<b>显式接口实现</b>提供，脚本<b>调用不到</b>。</item>
    /// </list>
    /// 子类覆写 <see cref="UpdateCore(GameTime)"/> / <see cref="FixedUpdateCore(GameTime)"/>（按需），
    /// 无需再手动声明 UpdateOrder 属性、UpdateOrderChanged 事件、Enabled 访问器。
    /// </para>
    /// </summary>
    public abstract class UpdateableComponent : Component, XnaIUpdateable, IFixedUpdateable, IUpdatableSettings, IFixedUpdateableSettings, IUpdatableDriver, IFixedUpdateDriver
    {
        private int _updateOrder;
        private int _fixedUpdateOrder;

       /// <summary>
       /// 获取或设置 Update 的顺序（低数字 = 先执行）。
       /// 值变更会触发 <see cref="UpdateOrderChanged"/>。
       /// </summary>
       [SceneProperty(Category = "UpdateComponent", Label = "更新调用排序")]
       public int UpdateOrder
        {
            get => _updateOrder;
            set
            {
                if (_updateOrder == value) return;
                _updateOrder = value;
                OnUpdateOrderChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// 获取或设置 FixedUpdate 的顺序（低数字 = 先执行）。
        /// 值变更会触发 <see cref="FixedUpdateOrderChanged"/>。
        ///
        /// <para>注：<see cref="IFixedUpdateable"/> 接口本身定义的是 <see cref="UpdateOrder"/>，
        /// 本属性仅为组件侧更直观区分顺序的便利属性；其与 <see cref="IFixedUpdateable.UpdateOrder"/> 同步。</para>
        /// </summary>
        [SceneProperty(Category = "UpdateComponent", Label = "固定更新调用排序")]
        public int FixedUpdateOrder
        {
            get => _fixedUpdateOrder;
            set
            {
                if (_fixedUpdateOrder == value) return;
                _fixedUpdateOrder = value;
                OnFixedUpdateOrderChanged(this, EventArgs.Empty);
            }
        }

        /// <inheritdoc cref="XnaIUpdateable.UpdateOrderChanged"/>
        public event EventHandler<EventArgs> UpdateOrderChanged;

        /// <summary>
        /// FixedUpdate 顺序变更事件。
        /// </summary>
        public event EventHandler<EventArgs> FixedUpdateOrderChanged;

        event EventHandler<EventArgs> XnaIUpdateable.EnabledChanged
        {
            add { EnabledChanged += value; }
            remove { EnabledChanged -= value; }
        }

        /// <summary>
        /// 引擎逐帧驱动调用（<see cref="XnaIUpdateable"/> 与 <see cref="IUpdatableDriver"/> 共用）。
        /// <para>显式接口实现 ⇒ 该方法在类型上不可见，脚本拿到组件实例也调用不到。</para>
        /// </summary>
        void XnaIUpdateable.Update(GameTime gameTime) => UpdateCore(gameTime);

        /// <inheritdoc cref="XnaIUpdateable.Update" />
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            StoneEngine.Core.ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Components.UpdateableComponent.Update",
                StoneEngine.Core.EngineBottomCategory.UpdateLoop,
                "逐帧驱动入口，只能由引擎 Tick/Node 树更新链调用。脚本请改用 IUpdatableSettings 与 Script.OnUpdate。");
            UpdateCore(gameTime);
        }

        /// <summary>
        /// 引擎固定步长驱动调用（<see cref="IFixedUpdateable"/> 与 <see cref="IFixedUpdateDriver"/> 共用）。
        /// </summary>
        void IFixedUpdateable.FixedUpdate(GameTime gameTime) => FixedUpdateCore(gameTime);

        /// <inheritdoc cref="IFixedUpdateable.FixedUpdate" />
        void IFixedUpdateDriver.FixedUpdate(GameTime gameTime)
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            StoneEngine.Core.ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Components.UpdateableComponent.FixedUpdate",
                StoneEngine.Core.EngineBottomCategory.UpdateLoop,
                "固定步长驱动入口，只能由引擎 FixedTick 链调用。脚本请改用 IFixedUpdateableSettings 与 Script.OnFixedUpdate。");
            FixedUpdateCore(gameTime);
        }

        /// <summary>
        /// 子类覆写：实现每帧逻辑。默认空实现。
        /// <para><b>这是子类写逐帧逻辑的入口</b>；驱动面 <c>Update</c> 本身对脚本不可见。</para>
        /// </summary>
        protected virtual void UpdateCore(GameTime gameTime) { }

        /// <summary>
        /// 子类覆写：实现固定步长逻辑（物理/离散模拟等）。默认空实现。
        /// </summary>
        protected virtual void FixedUpdateCore(GameTime gameTime) { }

        /// <summary>
        /// 触发 <see cref="UpdateOrderChanged"/>；子类可覆写追加后处理。
        /// </summary>
        protected virtual void OnUpdateOrderChanged(object sender, EventArgs e)
        {
            UpdateOrderChanged?.Invoke(sender, e);
        }

        /// <summary>
        /// 触发 <see cref="FixedUpdateOrderChanged"/>；子类可覆写追加后处理。
        /// </summary>
        protected virtual void OnFixedUpdateOrderChanged(object sender, EventArgs e)
        {
            FixedUpdateOrderChanged?.Invoke(sender, e);
        }
    }
}
