using System;
using System.IO;

namespace StoneEngine.Editor.Data
{
    /// <summary>
    /// 为玩家工程生成 <c>Directory.Build.props</c>：把当前引擎源码根目录写入工程，使
    /// <c>CSharpProject-*/Scripts.csproj</c> 在没有 <c>STONE_ENGINE_ROOT</c> 环境变量时也能解析
    /// 引擎 ProjectReference（IDE 智能提示 / 独立编译脚本工程）。
    /// <para>
    /// 若工程根目录已有该文件则<b>不覆盖</b>（保留用户自定义）；若当前程序找不到引擎源码目录
    /// （例如仅安装 Editor 二进制），则跳过，不影响工程运行。
    /// </para>
    /// </summary>
    public static class ProjectBuildProps
    {
        /// <summary>生成的文件名。</summary>
        public const string FileName = "Directory.Build.props";

        /// <summary>确保工程根目录存在 <see cref="FileName"/>；实际生成时返回 true。</summary>
        public static bool Ensure(string? projectRoot)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(projectRoot)) return false;
                string path = Path.Combine(projectRoot, FileName);
                if (File.Exists(path)) return false;
                string? engineRoot = EngineRootLocator.Find();
                if (string.IsNullOrWhiteSpace(engineRoot)) return false;
                Directory.CreateDirectory(projectRoot);
                File.WriteAllText(path, BuildContent(engineRoot!));
                return true;
            }
            catch
            {
                // 写配置失败不阻塞工程打开；环境变量仍可作为后备。
                return false;
            }
        }

        /// <summary>构造 props 文件内容（保留环境变量覆盖能力）。</summary>
        public static string BuildContent(string engineRoot)
        {
            string escaped = EscapeXml(engineRoot.TrimEnd('\\', '/'));
            return "<Project>\n"
                 + "  <!-- 由 StoneEngine.Editor 生成：脚本 IDE 工程定位引擎源码根目录；可用 STONE_ENGINE_ROOT 覆盖。 -->\n"
                 + "  <PropertyGroup>\n"
                 + "    <STONE_ENGINE_ROOT Condition=\"'$(STONE_ENGINE_ROOT)' == ''\">" + escaped + "</STONE_ENGINE_ROOT>\n"
                 + "  </PropertyGroup>\n"
                 + "</Project>\n";
        }

        private static string EscapeXml(string text)
        {
            return text.Replace("&", "&amp;")
                       .Replace("<", "&lt;")
                       .Replace(">", "&gt;")
                       .Replace("\"", "&quot;");
        }
    }
}
