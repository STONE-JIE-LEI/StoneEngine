namespace StoneEngine.Rendering.Lighting
{
    /// <summary>
    /// 环境光遮蔽（AO）配置。
    /// <para>
    /// 注意归属：AO 不是后处理 Pass——它由 <c>Light2DRenderer</c> 在光照阶段
    /// 把参数写进 <c>light.fx</c>（<c>AOGlobalParams</c>），在 shader 里只乘进
    /// 环境光基项（<c>ambient * ao</c>），因此<b>物理正确</b>：不压暗直接受光面与自发光。
    /// 所以本配置由光照模块自持（<see cref="Light2DRenderer.AOSettings"/>），
    /// 不进入 <c>PostProcessing</c> 效果链。
    /// </para>
    /// <para>
    /// 复用光照的屏幕空间遮挡遮罩（OcclusionRT / <c>BakeOccluders</c>），
    /// 与动态阴影共用同一张 RT，不重复烘焙。
    /// </para>
    /// </summary>
    public sealed class AmbientOcclusionSettings
    {
        /// <summary>
        /// 是否启用 AO（默认关，需场景主动开启）。
        /// ⚠️ 可见前提：<see cref="Light2DRenderer.AmbientLightEnabled"/>=true
        /// 且 <see cref="Light2DRenderer.AmbientLightColor"/> 非纯黑
        /// （黑环境光 × 任何遮挡系数仍 = 黑，AO 接触阴影会不可见）。
        /// </summary>
        public bool Enabled { get; set; } = false;

        /// <summary>AO 采样半径（屏幕像素），控制接触阴影/墙根压暗的范围。</summary>
        public float Radius { get; set; } = 24f;

        /// <summary>AO 强度（0~1）：1 = 完全遮蔽处全黑，0 = 无效果。</summary>
        public float Strength { get; set; } = 0.8f;

        /// <summary>
        /// 屏幕空间圆盘采样 tap 数（golden-angle 螺旋分布）。
        /// 参考：4 = 低 / 8 = 中 / 12 = 高；越大接触阴影越平滑、开销越高。
        /// </summary>
        public int TapCount { get; set; } = 8;
    }
}
