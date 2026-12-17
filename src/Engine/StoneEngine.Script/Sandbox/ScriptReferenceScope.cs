using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Core;

namespace StoneEngine.Script.Sandbox
{
    /// <summary>
    /// 脚本引用范围：当前工程/构建允许脚本编译引用的引擎程序集与模块额外程序集。
    /// <para>
    /// <b>为什么需要</b>：运行时 <see cref="ScriptReferencePolicy"/> 过去动态发现进程/输出目录中的全部
    /// <c>StoneEngine*.dll</c>。编辑器进程总是加载全部模块，导致「工程未启用某模块」的脚本在 IDE
    /// （生成的 .Scripts.csproj 不含该 ProjectReference）编译失败，但运行时 Roslyn 仍能引用，两侧可见性分叉。
    /// 宿主把与生成脚本工程相同的模块解析结果（<see cref="EngineModuleCatalog.GetScriptAssemblies"/> /
    /// <see cref="EngineModuleCatalog.GetScriptExtraAssemblies"/>）写入本 scope 后，编译期引用集与
    /// 运行期 ALC 放行集合同样受它约束。
    /// </para>
    /// <para>
    /// 不可变；<see cref="Key"/> 是稳定缓存键（排序后的名字集合），供 <see cref="ScriptReferencePolicy"/>
    /// 判断 MetadataReference 缓存是否失效。引擎程序集（<c>StoneEngine*</c>）是硬上限；额外程序集是
    /// 启用模块公开 API 暴露的第三方程序集（例如 Physics 的 <c>Aether.Physics2D</c>）。
    /// </para>
    /// </summary>
    public sealed class ScriptReferenceScope
    {
        private readonly HashSet<string> _engineAssemblies;
        private readonly HashSet<string> _extraAssemblies;

        private ScriptReferenceScope(string[] engineAssemblies, string[] extraAssemblies)
        {
            EngineAssemblyNames = engineAssemblies;
            ExtraAssemblyNames = extraAssemblies;
            _engineAssemblies = new HashSet<string>(engineAssemblies, StringComparer.OrdinalIgnoreCase);
            _extraAssemblies = new HashSet<string>(extraAssemblies, StringComparer.OrdinalIgnoreCase);
            Key = "E[" + string.Join(",", engineAssemblies.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                + "]X[" + string.Join(",", extraAssemblies.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)) + "]";
        }

        /// <summary>允许脚本引用的引擎程序集简单名（基础底座 + 启用模块；保留输入顺序，去重）。</summary>
        public IReadOnlyList<string> EngineAssemblyNames { get; }

        /// <summary>随已启用模块一并放行的第三方程序集简单名（如 <c>Aether.Physics2D</c>）。</summary>
        public IReadOnlyList<string> ExtraAssemblyNames { get; }

        /// <summary>稳定缓存键（引擎/额外程序集名排序后拼接；用于引用集缓存失效）。</summary>
        public string Key { get; }

        /// <summary>该引擎程序集是否在范围内（精确名、忽略大小写）。</summary>
        public bool AllowsEngineAssembly(string? assemblyName)
            => !string.IsNullOrEmpty(assemblyName) && _engineAssemblies.Contains(assemblyName!);

        /// <summary>该第三方程序集是否随模块放行（精确名、忽略大小写）。</summary>
        public bool AllowsExtraAssembly(string? assemblyName)
            => !string.IsNullOrEmpty(assemblyName) && _extraAssemblies.Contains(assemblyName!);

        /// <summary>
        /// 由程序集名单构造范围。<paramref name="engineAssemblyNames"/> 为可引用的引擎程序集，
        /// <paramref name="extraAssemblyNames"/> 为可引用的第三方程序集（可为 null）。空白项忽略。
        /// </summary>
        public static ScriptReferenceScope FromAssemblyNames(
            IEnumerable<string>? engineAssemblyNames,
            IEnumerable<string>? extraAssemblyNames = null)
        {
            return new ScriptReferenceScope(
                NormalizeNames(engineAssemblyNames),
                NormalizeNames(extraAssemblyNames));
        }

        /// <summary>
        /// 由启用模块 ID 构造范围：与生成脚本 csproj 使用同一份 <see cref="EngineModuleCatalog"/> 解析结果。
        /// <c>null</c> = 旧工程/未配置 = 全部模块启用（catalog 语义），仍会排除 SceneAssets/Runtime/ImGui/Editor。
        /// </summary>
        public static ScriptReferenceScope FromEnabledModules(IEnumerable<string>? enabledModules)
        {
            return FromAssemblyNames(
                EngineModuleCatalog.GetScriptAssemblies(enabledModules),
                EngineModuleCatalog.GetScriptExtraAssemblies(enabledModules));
        }

        private static string[] NormalizeNames(IEnumerable<string>? names)
        {
            if (names == null) return Array.Empty<string>();
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in names)
            {
                string name = raw?.Trim() ?? string.Empty;
                if (name.Length == 0) continue;
                if (seen.Add(name)) list.Add(name);
            }
            return list.ToArray();
        }

        /// <inheritdoc />
        public override string ToString() => Key;
    }
}
