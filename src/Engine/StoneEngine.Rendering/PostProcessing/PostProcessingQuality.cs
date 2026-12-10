namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 后处理质量档：各效果<b>各自持有</b>一个质量档属性（例如 <see cref="BloomEffect.Quality"/>），
    /// 用以在不同硬件上权衡画质与性能，不存在全局总开关——效果的启停由其自身
    /// <see cref="IPostProcessingEffect.Enabled"/> 决定。
    /// </summary>
    public enum PostProcessingQuality
    {
        /// <summary>关闭（效果应自行跳过自身 Pass；如需彻底停用请直接设 Enabled=false，开销归零）。</summary>
        Off = 0,
        /// <summary>低画质：以 Bloom 为例 = 1 级降采样、模糊 1 迭代。</summary>
        Low = 1,
        /// <summary>中画质：以 Bloom 为例 = 2 级降采样、模糊 2 迭代。</summary>
        Medium = 2,
        /// <summary>高画质：以 Bloom 为例 = 3 级降采样、模糊 3 迭代。</summary>
        High = 3,
    }
}
