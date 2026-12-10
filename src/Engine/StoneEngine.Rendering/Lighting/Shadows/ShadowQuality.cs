namespace StoneEngine.Rendering.Lighting.Shadows
{
    /// <summary>
    /// 阴影渲染质量档位（决定 light.fx 中遮挡遮罩的步进采样间距预算与最大步数）。
    /// 全局配置位于 <see cref="Light2DRenderer.ShadowQuality"/>。
    /// <para>
    /// 步进为<b>均匀布点</b>：采样间距 ≈ 本档位的间距预算，因此"厚度 ≥ 间距"的遮挡体
    /// 必然被至少一个采样命中——这是光线不穿透遮挡物的硬保证。间距越小越不容易漏光，成本越高。
    /// </para>
    /// </summary>
    public enum ShadowQuality
    {
        /// <summary>禁用动态阴影（采样间距预算为 0，GPU 零成本，遮挡 RT 也不会烘焙）。</summary>
        Disabled = 0,
        /// <summary>
        /// 硬阴影：采样间距预算 <see cref="Light2DRenderer.HardShadowStepPixels"/>（默认 10px）、
        /// 最大步数 <see cref="Light2DRenderer.HardShadowSteps"/>（默认 48）。性能优先，
        /// 配合 ShadowSoftness=0 可得到锐利硬边。
        /// </summary>
        Hard = 1,
        /// <summary>
        /// 软阴影：采样间距预算 <see cref="Light2DRenderer.SoftShadowStepPixels"/>（默认 6px）、
        /// 最大步数 <see cref="Light2DRenderer.SoftShadowSteps"/>（默认 96）。质量优先（默认），
        /// 可可靠捕获 8px 量级的细遮挡体。
        /// </summary>
        Soft = 2
    }
}
