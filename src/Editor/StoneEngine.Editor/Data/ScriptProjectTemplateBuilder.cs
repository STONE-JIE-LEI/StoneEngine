using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using StoneEngine.Core;

namespace StoneEngine.Editor.Data
{
    /// <summary>
    /// 生成 <c>CSharpProject-NET8.0/&lt;工程名&gt;.Scripts.csproj</c> 的纯函数构建器。
    /// <para>
    /// <b>依赖同源</b>：引用的引擎程序集直接来自 <see cref="EngineModuleCatalog.GetScriptAssemblies"/>，
    /// 与运行期 <c>ScriptReferenceScope.FromEnabledModules</c> / Roslyn 引用集是同一份解析结果。
    /// 只包含基础底座（StoneEngine / Core / Utils / Rendering / Script / Resources）与已启用模块的闭包；
    /// 不包含 SceneAssets / Runtime / ImGui / Editor（基础设施与编辑器装配不是脚本 API）。
    /// </para>
    /// <para>
    /// <b>真源</b>：模块选择保存在 <c>.smgproj</c> 的 <c>EnabledModules</c>；本生成物会被
    /// <c>EditorApp.EnsureScriptProjectFile</c> 在内容与期望不一致时整文件覆盖，用户选择不会丢失，
    /// 但手改此文件无法持久（应使用模块配置/向导）。
    /// </para>
    /// </summary>
    public static class ScriptProjectTemplateBuilder
    {
        /// <summary>按工程当前启用模块生成脚本工程文件内容。</summary>
        /// <param name="project">工程（读取 <see cref="EditorProject.GetEnabledModules"/>）。</param>
        /// <param name="safeName">已做文件名净化的工程名（用于 csproj/RootNamespace）。</param>
        public static string Build(EditorProject project, string safeName)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            return Build(project.GetEnabledModules(), safeName);
        }

        /// <summary>按显式启用模块列表生成脚本工程文件内容（供测试/工具复用）。</summary>
        /// <param name="enabledModules">启用模块 ID；<c>null</c> = 旧工程语义（全部模块）。</param>
        /// <param name="safeName">已做文件名净化的工程名。</param>
        public static string Build(IEnumerable<string>? enabledModules, string safeName)
        {
            string name = string.IsNullOrEmpty(safeName) ? "Project" : safeName;
            IReadOnlyList<string> effective = EngineModuleCatalog.ResolveEnabled(enabledModules);
            IReadOnlyList<string> scriptAssemblies = EngineModuleCatalog.GetScriptAssemblies(enabledModules);

            var sb = new StringBuilder();
            sb.Append("<Project Sdk=\"Microsoft.NET.Sdk\">\n\n");
            sb.Append("  <!--\n");
            sb.Append("    脚本子工程：不参与主工程构建与输出，只为 IDE 提供 IntelliSense；实际编译由 StoneEngine.Script 的 Roslyn 在内存中完成。\n");
            sb.Append("    ★ 本文件由编辑器按 .smgproj 的 EnabledModules 自动生成：只引用已接入模块（含依赖闭包），\n");
            sb.Append("      与运行期 ScriptReferenceScope / ScriptReferencePolicy 使用同一份模块解析结果。\n");
            sb.Append("      改模块请用编辑器的模块配置/向导；手改本文件会在下次重新生成（打开工程/保存模块）时被覆盖。\n");
            sb.Append("  -->\n\n");

            sb.Append("  <PropertyGroup>\n");
            sb.Append("    <TargetFramework>net8.0-windows</TargetFramework>\n");
            sb.Append("    <ImplicitUsings>enable</ImplicitUsings>\n");
            sb.Append("    <Nullable>enable</Nullable>\n");
            sb.Append("    <RootNamespace>").Append(name).Append(".Scripts</RootNamespace>\n");
            sb.Append("    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>\n");
            sb.Append("    <!-- 脚本只应看到下方显式列出的已接入模块；阻止 SDK 把引擎模块自身的 ProjectReference 传递进来。 -->\n");
            sb.Append("    <DisableTransitiveProjectReferences>true</DisableTransitiveProjectReferences>\n");
            sb.Append("    <!-- 仅诊断/可读：当前生效的模块 ID（来源 .smgproj 的 EnabledModules）。 -->\n");
            sb.Append("    <StoneEngineEnabledModules>").Append(string.Join(";", effective)).Append("</StoneEngineEnabledModules>\n");
            sb.Append("  </PropertyGroup>\n\n");

            sb.Append("  <ItemGroup>\n");
            sb.Append("    <Compile Include=\"Scripts\\**\\*.cs\" />\n");
            sb.Append("  </ItemGroup>\n\n");

            sb.Append("  <ItemGroup>\n");
            sb.Append("    <!-- 已接入模块的引擎程序集（基础底座 + 必要模块 + 已启用可选模块闭包；顺序由 EngineModuleCatalog 决定）： -->\n");
            foreach (string assembly in scriptAssemblies)
            {
                string projectRelativePath = "src\\Engine\\" + assembly + "\\" + assembly + ".csproj";
                sb.Append("    <ProjectReference Include=\"$(STONE_ENGINE_ROOT)\\" + projectRelativePath
                    + "\" Condition=\"'$(STONE_ENGINE_ROOT)' != ''\" />\n");
            }
            sb.Append("    <!-- 故意不引用：SceneAssets / Editor / ImGui / Runtime（基础设施/编辑器装配，不是脚本 API）。 -->\n");
            sb.Append("  </ItemGroup>\n\n");
            sb.Append("</Project>\n");
            return sb.ToString();
        }
    }
}
