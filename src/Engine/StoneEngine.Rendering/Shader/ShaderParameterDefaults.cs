using System.Collections.Generic;

namespace StoneEngine.Rendering.Shader
{
    /// <summary>
    /// 常见内置参数名集中声明，减少拼写错误。
    /// </summary>
    public static class ShaderParameterDefaults
    {
        // —— Transform 相关（SpriteBatch 自动传 WorldViewProj；如果用户自定义 shader
        //    需要自己命名 matrix，可参照下方常量）——
        public const string WorldViewProj = "WorldViewProj";
        public const string ViewProjection = "ViewProjection";
        public const string World          = "World";
        public const string View           = "View";
        public const string Projection     = "Projection";

        // —— 训练假人（Sprite/自定义着色器）常用参数名 ——
        public const string OutlineEnabled    = "OutlineEnabled";
        public const string OutlineThickness  = "OutlineThickness";
        public const string OutlineColorR     = "OutlineColorR";
        public const string OutlineColorG     = "OutlineColorG";
        public const string OutlineColorB     = "OutlineColorB";
        public const string OutlineColorA     = "OutlineColorA";
        public const string OutlineColor      = "OutlineColor";     // 单 Vector4 版本（如果平台支持）

        /// <summary>
        /// 默认 Technique 名称。如果 .fx 里 technique 未命名该名称，
        /// Shader 类会回退到 Techniques[0]。
        /// </summary>
        public const string DefaultTechniqueName = "SpriteOutline";
        public const int DefaultPassIndex = 0;

        /// <summary>用于日志去重的键。</summary>
        internal const string _missingPrefix     = "[Shader] MISSING:";
        internal const string _typeMismatchPrefix = "[Shader] TYPE_MISMATCH:";
        internal const string _applyErrPrefix    = "[Shader] APPLY_ERROR:";
    }
}
