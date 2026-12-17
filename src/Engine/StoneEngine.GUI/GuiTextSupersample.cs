using StoneEngine.Rendering.Text;

namespace StoneEngine.GUI
{
    /// <summary>GUI 侧转发到 <see cref="TextSupersample"/>（世界文本与 UI 文本共用同一套缓存/公式）。</summary>
    public static class GuiTextSupersample
    {
        /// <summary>取证/调试覆盖：0 = 自动；&lt;0 = 关闭补偿（旧行为）；&gt;0 = 强制过采样倍率。</summary>
        public static float ForcedOversample
        {
            get => TextSupersample.ForcedOversample;
            set => TextSupersample.ForcedOversample = value;
        }

        /// <summary>清空派生字体缓存。</summary>
        public static void Clear() => TextSupersample.Clear();

        /// <summary>缓存条目数（诊断）。</summary>
        public static int CachedCount => TextSupersample.CachedCount;
    }
}