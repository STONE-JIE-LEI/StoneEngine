using System;

namespace StoneEngine.Components
{
    /// <summary>
    /// 物理/渲染帧间插值（<b>opt-in，默认关</b>）的全局状态机。
    /// <para>
    /// 固定步长（60Hz）与渲染帧率（60/120/144Hz）不同步时，Dynamic 刚体位置只在固定步更新；
    /// 直接按最后一步的 Transform 绘制会在高刷屏上表现为"台阶"式抖动。开启后：
    /// <list type="number">
    /// <item>物理回写 Transform 时（<c>RigidBody2D.SyncBodyToNode</c>）登记本固定步前/后的世界位姿；</item>
    /// <item><c>RenderManager.Draw</c> 期间开启渲染作用域，<c>Transform</c> 的世界矩阵按
    ///       <see cref="Alpha"/>（固定步余量 / 步长）在上一步与当前步之间插值；</item>
    /// <item>渲染作用域之外（逻辑 Update/FixedUpdate/脚本/编辑器 Gizmo）读取的始终是真实 Transform，
    ///       插值<b>不改变</b>任何逻辑状态。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 渲染作用域与 <see cref="FrameGeneration"/> 仅主线程使用；渲染器在单次 Draw 内多次读取同一
    /// Transform 会命中帧缓存，不会重复插值计算。
    /// </para>
    /// </summary>
    public static class RenderInterpolation
    {
        /// <summary>是否启用帧间插值（opt-in，默认 <c>false</c>；由 <c>PhysicsController.InterpolationEnabled</c> 转发）。</summary>
        public static bool Enabled { get; set; }

        /// <summary>当前渲染帧的插值系数（0..1 = 固定步余量 / 固定步长）。</summary>
        public static float Alpha { get; private set; }

        /// <summary>是否处于渲染作用域（<c>RenderManager.Draw</c> 内）。</summary>
        internal static bool IsRendering { get; private set; }

        /// <summary>渲染帧代次：每次 <see cref="BeginRenderFrame"/> 自增，用于 Transform 渲染矩阵的帧内缓存。</summary>
        internal static int FrameGeneration { get; private set; } = 1;

        /// <summary>固定步代次：每次 <see cref="BeginFixedStep"/> 自增；位姿登记带此代次，过期位姿自动失效。</summary>
        internal static int FixedStepGeneration { get; private set; }

        /// <summary>插值是否正在生效（已启用且处于渲染作用域）。</summary>
        internal static bool IsActive => Enabled && IsRendering;

        /// <summary>固定步开始（每个 <c>FixedTick</c> 之前调用）：递增固定步代次，使上一轮未刷新的位姿失效。</summary>
        internal static void BeginFixedStep()
        {
            FixedStepGeneration++;
        }

        /// <summary>渲染帧开始（<c>RenderManager.Draw</c> 进入时调用）：记录 α 并递增帧代次。</summary>
        /// <param name="alpha">插值系数（NaN/越界自动钳制到 0..1）。</param>
        internal static void BeginRenderFrame(float alpha)
        {
            Alpha = float.IsNaN(alpha) ? 0f : Math.Clamp(alpha, 0f, 1f);
            FrameGeneration++;
            IsRendering = true;
        }

        /// <summary>渲染帧结束（<c>RenderManager.Draw</c> 的 finally 中调用）：恢复逻辑读取口径。</summary>
        internal static void EndRenderFrame()
        {
            IsRendering = false;
        }
    }
}
