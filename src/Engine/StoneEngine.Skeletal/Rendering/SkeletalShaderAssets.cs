using System;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 内置骨骼着色器资源的发现/加载入口（纯自研；无 Spine/第三方）。
    /// <para>
    /// <c>shaders_sources/skeletal.fx</c> 由 <c>tools/StoneEngine.Shaders</c> 的 EngineBuiltin 目标在构建期以
    /// mgfxc 编译为同目录 <c>skeletal.mgfxo</c>，再由 <c>StoneEngine.Skeletal.csproj</c> 的
    /// <c>&lt;EmbeddedResource&gt;</c> 嵌入（资源名 <c>StoneEngine.Skeletal.shaders_sources.skeletal.mgfxo</c>）。
    /// 无头测试可只调 <see cref="TryLoadBytes"/> 断言「构建期确实编译并嵌入」，无需 GraphicsDevice。
    /// </para>
    /// </summary>
    public static class SkeletalShaderAssets
    {
        /// <summary>嵌入资源 URI（程序集名/清单资源名）。</summary>
        public const string ResourceUri = "res://StoneEngine.Skeletal/StoneEngine.Skeletal.shaders_sources.skeletal.mgfxo";
        /// <summary>着色器技术名（单 pass：VS 行向量 View/Projection + 直通 alpha PS）。</summary>
        public const string TechniqueName = "SkeletalNormal";
        /// <summary>Effect 参数名（必须与 skeletal.fx 的 cbuffer/纹理声明一致）。</summary>
        public const string ParamView = "View";
        /// <summary>Effect 参数名：投影矩阵。</summary>
        public const string ParamProjection = "Projection";
        /// <summary>Effect 参数名：页纹理。</summary>
        public const string ParamMainTex = "MainTex";
        /// <summary>Effect 参数名：混合模式参数（P3a-1；<c>BlendParams.x</c> = 0 Normal / 1 Additive / 2 Multiply / 3 Screen）。</summary>
        public const string ParamBlendParams = "BlendParams";

        /// <summary>读取嵌入式 skeletal.mgfxo 字节（不创建 GPU 资源；可无头断言）。</summary>
        /// <param name="bytes">成功时为嵌入的字节；失败为空数组。</param>
        /// <param name="error">失败原因（null = 成功）。</param>
        /// <returns>找到并读取成功返回 true。</returns>
        public static bool TryLoadBytes(out byte[] bytes, out string? error)
        {
            try
            {
                byte[] raw = ResourceHelper.LoadBytes(ResourceUri);
                if (raw == null || raw.Length == 0)
                {
                    bytes = Array.Empty<byte>();
                    error = "skeletal.mgfxo 嵌入资源为空。";
                    return false;
                }
                bytes = raw;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                bytes = Array.Empty<byte>();
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 在指定 GraphicsDevice 上构造 Effect（需真实 GPU 设备；无头测试不要调用）。
        /// 失败返回 null 并给出原因（不抛异常，由渲染器一次性告警后跳过绘制、保持图层链）。
        /// </summary>
        public static Effect? TryCreateEffect(GraphicsDevice? device, out string? error)
        {
            if (device == null)
            {
                error = "GraphicsDevice 为空。";
                return null;
            }
            if (!TryLoadBytes(out byte[] bytes, out error)) return null;
            try
            {
                var effect = new Effect(device, bytes);
                if (effect.Techniques == null || effect.Techniques.Count == 0)
                {
                    effect.Dispose();
                    error = "skeletal.mgfxo 不含任何 technique（构建产物过期/损坏？）。";
                    return null;
                }
                error = null;
                return effect;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }
    }
}
