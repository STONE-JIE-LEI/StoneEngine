using System.Collections.Generic;

namespace StoneEngine.Rendering.Shader
{
    /// <summary>
    /// 通用纹理槽名与寄存器约定（集中管理，避免到处字符串写错）。
    /// </summary>
    /// <remarks>
    /// 命名惯例：{SlotName} = HLSL 中的 register(tN) 对应纹理的参数名；
    ///         {SlotName}_Sampler = 对应采样器 register(sN) 的参数名。
    /// </remarks>
    public static class ShaderTextureSlot
    {
        // —— 标准槽（t0/t1/t2/t3）——
        /// <summary>主颜色/Albedo 纹理（register t0）。默认名 MainTex。</summary>
        public const string MainTex = "MainTex";
        /// <summary>法线贴图纹理（register t1）。默认名 NormalTex。</summary>
        public const string NormalTex = "NormalTex";
        /// <summary>自发光纹理（register t2）。默认名 EmissiveTex。</summary>
        public const string EmissiveTex = "EmissiveTex";
        /// <summary>金属/粗糙度/环境光遮蔽贴图（register t3）。默认名 MRAOTex。</summary>
        public const string MRAOTex = "MRAOTex";

        // —— 对应采样器名（SpriteBatch 默认把 sampler state 绑在 s0 上）——
        public const string MainTex_Sampler = "MainTexSampler";
        public const string NormalTex_Sampler = "NormalTexSampler";
        public const string EmissiveTex_Sampler = "EmissiveTexSampler";

        /// <summary>
        /// 获取所有已知纹理槽名（用于 Shader 初始化时快速判断"是否是纹理参数"）。
        /// </summary>
        public static readonly IReadOnlyList<string> AllSlotNames = new[] { MainTex, NormalTex, EmissiveTex, MRAOTex };
    }
}
