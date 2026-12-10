using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;

namespace StoneEngine.Script.Sandbox
{
    /// <summary>
    /// <b>脚本引用白名单唯一规则源</b>：编译期引用集与运行期程序集加载判定<b>共用本类</b>。
    /// <para>
    /// <b>为什么必须是同一处</b>：两者若各持一份规则，会出现「编译通过但运行期抛
    /// <c>SecurityException</c>」——脚本全挂且错误信息完全指不到根因。本类杜绝这种分叉。
    /// </para>
    /// <para>
    /// <b>修掉的既有缺陷</b>：<c>ScriptCompiler._cachedReferences</c> 是<b>进程级静态缓存且永不失效</b>，
    /// 造成两层后果：① 首次编译后再改 <see cref="ScriptOptions"/> 白名单不生效；
    /// ② <b>引擎新增模块程序集脚本永远引用不到</b>（直接摧毁「脚本全量直连」的目标）。
    /// 本类改为<b>按版本 + 文件时间戳双重键控</b>，未变即命中，变了即重建。
    /// </para>
    /// <para>
    /// <b>判定分两档</b>：引擎程序集 / 允许程序集用<b>精确名</b>集合（不再是 <c>StartsWith</c> 前缀——
    /// 前缀会把 <c>StoneEngineXxx</c> 之类第三方程序集一并放行）；BCL 才用前缀（BCL 程序集名本就以
    /// <c>System</c>/<c>mscorlib</c>/<c>netstandard</c> 开头，前缀是它们的天然语义）。
    /// </para>
    /// </summary>
    public static class ScriptReferencePolicy
    {
        private static int _version;
        private static HashSet<string>? _engineAssemblies;
        private static ImmutableArray<MetadataReference> _cachedReferences = ImmutableArray<MetadataReference>.Empty;
        private static string _cachedKey = "";

        /// <summary>
        /// 白名单版本号。<b>修改 <see cref="ScriptOptions"/> 白名单后必须调用
        /// <see cref="BumpVersion"/>，否则引用集缓存不失效。</b>
        /// </summary>
        public static int Version
        {
            get { lock (Sync) { return _version; } }
        }

        private static readonly object Sync = new object();

        /// <summary>规则版本自增（使引用集缓存失效）。</summary>
        public static void BumpVersion()
        {
            lock (Sync) { _version++; }
        }

        /// <summary>
        /// 引擎程序集名集合（<b>精确匹配</b>）。
        /// <para>
        /// <b>动态发现，不硬编码</b>：① 运行域已加载的 <c>StoneEngine.*</c>；
        /// ② 兜底扫 <c>AppContext.BaseDirectory</c> 下的 <c>StoneEngine.*.dll</c>
        /// （覆盖「已部署但宿主未引用」的模块 —— 只靠①会漏）。
        /// </para>
        /// </summary>
        public static IReadOnlyCollection<string> EngineAssemblies
        {
            get { lock (Sync) { return _engineAssemblies ??= DiscoverEngineAssemblies(); } }
        }

        private static HashSet<string> DiscoverEngineAssemblies()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // ① 运行域已加载
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string? n = asm.GetName().Name;
                    if (!string.IsNullOrEmpty(n) && n!.StartsWith("StoneEngine", StringComparison.Ordinal))
                        set.Add(n);
                }
            }
            catch { /* 反射受限环境：退回② */ }

            // ② 部署目录兜底（覆盖"已部署但宿主未引用"的模块）
            try
            {
                string baseDir = AppContext.BaseDirectory;
                if (Directory.Exists(baseDir))
                {
                    // ★ 必须是 "StoneEngine*.dll"，不能写成 "StoneEngine.*.dll"：
                    //   后者漏掉主程序集 StoneEngine.dll 本身（`Node`/`Scene` 等核心类型都在这里），
                    //   裸宿主（ScriptPackager 只引 Script/Core）走 ② 时就会缺引用 ⇒
                    //   Release 脚本扫描报 CS0012「类型 Node 在未引用的程序集中定义」并中止打包。
                    foreach (var path in Directory.EnumerateFiles(baseDir, "StoneEngine*.dll"))
                    {
                        string n = Path.GetFileNameWithoutExtension(path);
                        if (n.StartsWith("StoneEngine", StringComparison.Ordinal))
                            set.Add(n);
                    }
                }
            }
            catch { /* 目录不可读：仅用①的结果 */ }

            // 门面程序集必在（脚本唯一必需引用），兜底补上
            set.Add("StoneEngine.Script");
            return set;
        }

        /// <summary>
        /// <b>必需基础程序集</b>的精确名集合：名字既不含 <c>StoneEngine</c> 前缀，
        /// 也不属 <see cref="ScriptOptions.BclAssemblyPrefixes"/> 族，但脚本必须能引用
        /// （MonoGame 的 <c>Vector2</c>/<c>Color</c>/<c>GameTime</c> 是脚本 API 的基础值类型）。
        /// <para>
        /// ★ <b>为什么不能用编译期"硬加路径"的后门</b>：那样编译期能过、运行期 ALC 判定却不认，
        /// 抛 <c>SecurityException</c> 并表现为 <c>FileLoadException</c>——
        /// 正是"编译期与运行期判定分叉"最隐蔽的一种。列入本集合后，
        /// <see cref="IsAllowed"/> 会同时作用于编译期引用集与运行期 ALC，**结构上不可能分叉**。
        /// </para>
        /// </summary>
        public static IReadOnlyCollection<string> AllowedBaseAssemblyNames { get; } = new[]
        {
            "MonoGame.Framework",            // 引擎自身的宿主程序集名（非 Microsoft.Xna.Framework）
            "MonoGame.Framework.Content.Pipeline", // 构建期类型，脚本用不到但部分 TTF 引用链会带上
        };

        /// <summary>解析必需基础程序集的实际位置（运行域优先，部署目录兜底）。</summary>
        private static IEnumerable<string> ResolveBaseAssemblyLocations()
        {
            foreach (var name in AllowedBaseAssemblyNames)
            {
                string? loc = null;
                try
                {
                    var loaded = AppDomain.CurrentDomain.GetAssemblies()
                        .FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
                    if (loaded != null && !string.IsNullOrEmpty(loaded.Location)) loc = loaded.Location;
                }
                catch { /* 反射受限 */ }

                if (string.IsNullOrEmpty(loc))
                {
                    try
                    {
                        string candidate = Path.Combine(AppContext.BaseDirectory, name + ".dll");
                        if (File.Exists(candidate)) loc = candidate;
                    }
                    catch { /* 目录不可读 */ }
                }

                if (!string.IsNullOrEmpty(loc)) yield return loc!;
            }
        }

        /// <summary>
        /// 判定程序集是否允许脚本引用 / 加载。<b>编译期与运行期 ALC 共用此判定。</b>
        /// </summary>
        /// <param name="assemblyName">程序集简单名（不含 .dll）。</param>
        /// <returns>允许返回 true。</returns>
        public static bool IsAllowed(string? assemblyName)
        {
            if (string.IsNullOrEmpty(assemblyName)) return false;

            var options = ScriptOptions.Instance;
            if (EngineAssemblies.Contains(assemblyName)) return true;
            if (AllowedBaseAssemblyNames.Contains(assemblyName)) return true;   // ★ MonoGame 等
            if (options.AllowedAssemblyNames.Contains(assemblyName)) return true;

            // BCL 才用前缀匹配（见类注释「判定分两档」）
            foreach (var prefix in options.BclAssemblyPrefixes)
            {
                if (assemblyName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <inheritdoc cref="IsAllowed(string)" />
        public static bool IsAllowed(AssemblyName? assemblyName)
            => assemblyName != null && IsAllowed(assemblyName.Name);

        /// <summary>
        /// 构建脚本可用的元数据引用集。
        /// <para><b>缓存键 = 版本号 + 各 DLL 的最后写入时间</b> ⇒ 白名单改了或引擎 DLL 更新了都会重建。</para>
        /// </summary>
        public static ImmutableArray<MetadataReference> GetReferences()
        {
            lock (Sync)
            {
                var paths = CollectReferencePaths();
                string key = BuildCacheKey(paths);
                if (_cachedReferences.Length > 0 && key == _cachedKey) return _cachedReferences;

                var refs = paths
                    .Where(File.Exists)
                    .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
                    .ToImmutableArray();

                _cachedReferences = refs;
                _cachedKey = key;
                return refs;
            }
        }

        /// <summary>收集候选引用文件路径（去重；不含 .dll 存在性过滤，留给调用方）。</summary>
        private static List<string> CollectReferencePaths()
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var options = ScriptOptions.Instance;

            // ① BCL：TRUSTED_PLATFORM_ASSEMBLIES 按前缀过滤
            var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
            if (!string.IsNullOrEmpty(tpa))
            {
                foreach (var path in tpa.Split(Path.PathSeparator))
                {
                    if (string.IsNullOrEmpty(path)) continue;
                    if (IsAllowed(Path.GetFileNameWithoutExtension(path)))
                        paths.Add(path);
                }
            }

            // ② 必需基础程序集（MonoGame 等）：名字不含 StoneEngine 前缀，也不属 BCL 前缀族，
            //    因此必须走**同一份 IsAllowed 判定**（列入 AllowedBaseAssemblyNames）。
            //    ★ 这正是 2026-10-10 修掉的崩溃根因：此前本行是「硬加路径」的后门，
            //      编译期能过但运行期 ALC 判定不认⇒ 抛 SecurityException，
            //      表现为编辑器 Play 时 FileLoadException（MonoGame.Framework 3.8.6.0）。
            foreach (var asmPath in ResolveBaseAssemblyLocations())
                paths.Add(asmPath);

            // ③ 引擎程序集（动态发现的全集）
            foreach (var name in EngineAssemblies)
            {
                string? loc = TryResolveAssemblyLocation(name);
                if (!string.IsNullOrEmpty(loc)) paths.Add(loc!);
            }

            // ④ 额外放行的程序集：名字与路径**都要落地**，否则运行期 ALC 会拒（与 MonoGame 同源的分叉风险）。
            //    ④a 用户给了完整路径 ⇒ 直接用（路径本身即位置，名字是否放行由 IsAllowed 独立判定）
            foreach (var extra in options.AdditionalReferencePaths)
            {
                if (!string.IsNullOrEmpty(extra)) paths.Add(extra);
            }
            //    ④b 用户只给了名字 ⇒ 按引擎程序集的方式解析位置（运行域 / 部署目录），
            //        保证「放行了就一定引用得到」，不出现"运行期放行但编译期缺引用"或反之。
            foreach (var name in options.AllowedAssemblyNames)
            {
                if (string.IsNullOrEmpty(name)) continue;
                string? loc = TryResolveAssemblyLocation(name);
                if (!string.IsNullOrEmpty(loc)) paths.Add(loc!);
            }

            return paths.ToList();
        }

        /// <summary>解析程序集的实际 dll 路径（先看运行域已加载，再看部署目录）。引擎程序集与额外放行程序集共用。</summary>
        private static string? TryResolveAssemblyLocation(string name)
        {
            try
            {
                var loaded = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
                if (loaded != null && !string.IsNullOrEmpty(loaded.Location)) return loaded.Location;
            }
            catch { /* 反射受限 */ }

            try
            {
                string candidate = Path.Combine(AppContext.BaseDirectory, name + ".dll");
                if (File.Exists(candidate)) return candidate;
            }
            catch { /* 目录不可读 */ }
            return null;
        }

        /// <summary>
        /// 缓存键：版本号 + 每个候选 dll 的「路径 + 最后写入时间」。
        /// ★ 这是"静态缓存永不失效"缺陷的正解：引擎重新构建后 DLL 时间戳变化 ⇒ 自动重建。
        /// </summary>
        private static string BuildCacheKey(List<string> paths)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("v").Append(ScriptOptions.Instance.WhiteListRevision).Append('|').Append(_version).Append('|');
            paths.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (var p in paths)
            {
                sb.Append(p);
                try
                {
                    if (File.Exists(p))
                        sb.Append('@').Append(File.GetLastWriteTimeUtc(p).Ticks);
                }
                catch { /* 忽略 */ }
                sb.Append(';');
            }
            return sb.ToString();
        }
    }
}