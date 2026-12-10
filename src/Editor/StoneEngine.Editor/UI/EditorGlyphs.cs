namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 编辑器 UI 里可安全使用的符号常量，以及「哪些符号不能用」的约定。
    /// <para>
    /// ★ 字体图集由 <c>ImGuiSystem</c> 用 ImGui 的 <c>GetGlyphRangesChineseFull()</c> 构建，
    /// 覆盖范围是固定的几段：
    /// <list type="bullet">
    /// <item><c>0x0020-0x00FF</c> 拉丁字母 + Latin-1 补充</item>
    /// <item><c>0x2000-0x206F</c> 通用标点</item>
    /// <item><c>0x3000-0x30FF</c> CJK 标点 + 假名（<c>0x31F0-0x31FF</c> 假名扩展）</item>
    /// <item><c>0xFF00-0xFFEF</c> 全角字符</item>
    /// <item><c>0x4E00-0x9FAF</c> CJK 汉字</item>
    /// </list>
    /// </para>
    /// <para>
    /// ⇒ 下列区块<b>不在范围内，写进 UI 字符串会渲染成 <c>?</c>（豆腐块）</b>，禁止使用：
    /// 几何图形 <c>▣▸◀●◆▲■□</c>（<c>U+25A0-25FF</c>）、箭头 <c>←↑→↓</c>（<c>U+2190-21FF</c>）、
    /// 勾选/星形 <c>✓✔★☆</c>（<c>U+2713/2714/2605/2606</c>）、各种 emoji。
    /// </para>
    /// <para>
    /// 替代方案：本类里的常量，或 <c>—</c>（U+2014）、<c>« »</c>（U+00AB/00BB）、<c>‹ ›</c>（U+2039/203A）、
    /// 或直接用中文 / ASCII。
    /// </para>
    /// </summary>
    internal static class EditorGlyphs
    {
        /// <summary>项目符号（U+2022，通用标点，安全）。</summary>
        public const string Bullet = "•";

        /// <summary>破折号，用于「无 / 不可用」占位（U+2014，通用标点，安全）。</summary>
        public const string Dash = "—";

        /// <summary>未保存改动的标记（纯 ASCII，安全）。</summary>
        public const string Dirty = "*";

        /// <summary>上移 / 下移按钮文案（箭头 U+2191/2193 不在图集内，用中文）。</summary>
        public const string MoveUp = "上移";

        /// <summary>下移按钮文案。</summary>
        public const string MoveDown = "下移";
    }
}
