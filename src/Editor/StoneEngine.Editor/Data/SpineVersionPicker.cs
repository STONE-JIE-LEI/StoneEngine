using System;

namespace StoneEngine.Editor.Data
{
    /// <summary>导入 Spine 时的版本选择数据（4.0/4.1/4.2/4.3）。
    /// 版本以 .skel 文件头为准，选择值传给 CLI <c>--spine-version</c> 做预期校验；选错会明确报 SPINE_VERSION_MISMATCH。
    /// 2026-12-21：4.3 二进制基础子集已接入（无约束骨架：spineboy-ess-4.3 PASS）；4.3 统一约束/新时间轴仍待后续。</summary>
    public static class SpineVersionPicker
    {
        public static readonly string[] Versions = { "4.0", "4.1", "4.2", "4.3" };
        public static readonly string[] Labels =
        {
            "4.0",
            "4.1",
            "4.2",
            "4.3（JSON / 二进制基础子集）",
        };

        public static string VersionAt(int index) => Versions[Math.Max(0, Math.Min(index, Versions.Length - 1))];
    }
}
