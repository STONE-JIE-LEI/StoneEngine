using System.Text;
using StoneEngine.Core;
using StoneEngine.Script.Sandbox;

namespace StoneEngine.Script.Packaging
{
    /// <summary>
    /// 脚本包 <c>.spak</c> 构建器：把脚本源目录下的 <c>*.cs</c> 收集、构建期校验（fail-fast）
    /// 后逐条 AES-GCM 加密，输出单一二进制容器。
    /// <para>
    /// 校验复用运行期同一份 <c>ScriptCompiler.CompileFromMemory</c> 完整管线
    /// （语法 + 引用集），保证构建期与运行期一致：<b>编译不过的脚本</b>在构建阶段即中断
    /// （MSBuild Exec 非零退出），不会流到玩家机器上才报错。
    /// </para>
    /// <para>
    /// ★ 2026-11-30：<b>不再做任何代码内容检查</b>（沙箱扫描器与黑名单已移除），
    /// 这里的 "校验" 只等于 "能否编译通过"。
    /// </para>
    /// </summary>
    public static class ScriptPackageBuilder
    {
        /// <summary>
        /// 收集源目录下所有 <c>*.cs</c>（递归，按相对路径稳定排序），相对路径分隔符统一为 '/'
        /// 并去掉源目录前缀，作为包内虚拟文件名（Roslyn 语法树的 path）。
        /// </summary>
        public static List<ScriptSourceUnit> CollectSources(string sourceDir)
        {
            var result = new List<ScriptSourceUnit>();
            if (!Directory.Exists(sourceDir)) return result;

            var root = Path.GetFullPath(sourceDir);
            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(file);
                string rel = Path.GetRelativePath(root, full).Replace('\\', '/');
                string text = File.ReadAllText(full);
                result.Add(new ScriptSourceUnit(rel, text));
            }
            result.Sort(static (a, b) => string.CompareOrdinal(a.VirtualPath, b.VirtualPath));
            return result;
        }

        /// <summary>
        /// 打包（含构建期校验 fail-fast）。
        /// <para>
        /// 校验走 <c>ScriptCompiler.CompileFromMemory</c> 完整管线：
        /// 危险 API 语法扫描 + <b>语义级成员访问链逐段扫描</b>（全限定名/别名 using/类型限定名均不逃逸）
        /// + 沙箱引用白名单编译——语法错误与违规 API 在构建期一并中断（MSBuild Exec 非零退出），
        /// 不会流到玩家机器上才报 <c>SE9104</c>。
        /// </para>
        /// </summary>
        public static bool TryBuild(string sourceDir, byte[] key, out byte[]? package,
            out IReadOnlyList<ScriptCompileError> errors)
            => TryBuild(sourceDir, key, null, out package, out errors);

        /// <summary>
        /// 打包（含构建期校验 fail-fast），并显式指定脚本引用范围。
        /// <para>
        /// 与生成脚本 csproj / 运行期 Roslyn 使用同一份 <see cref="ScriptReferenceScope"/>：
        /// 已启用模块的程序集与模块额外程序集（如 Physics → Aether.Physics2D）才能被脚本引用；
        /// 在编辑器后台构建中显式传入可避免与 UI 线程热重载改写全局 <see cref="ScriptOptions.ReferenceScope"/> 的竞态。
        /// </para>
        /// </summary>
        /// <param name="sourceDir">脚本源目录。</param>
        /// <param name="key">AES-GCM 密钥（32 字节）。</param>
        /// <param name="package">成功时输出的包字节；空目录为空数组。</param>
        /// <param name="errors">编译失败时的错误集合。</param>
        /// <param name="scope">
        /// 引用范围；<c>null</c> = 取 <see cref="ScriptOptions.ReferenceScope"/>
        /// （也为 null 时保持旧行为：全部动态发现）。
        /// </param>
        public static bool TryBuild(string sourceDir, byte[] key, ScriptReferenceScope? scope,
            out byte[]? package, out IReadOnlyList<ScriptCompileError> errors)
        {
            package = null;
            var sources = CollectSources(sourceDir);
            if (sources.Count == 0)
            {
                errors = Array.Empty<ScriptCompileError>();
                return true;   // 空脚本目录：允许打空包（运行时视为空编译）
            }

            var compilation = new ScriptCompiler().CompileFromMemory(sources, scope);
            if (!compilation.Success)
            {
                errors = compilation.Errors;
                return false;
            }

            errors = Array.Empty<ScriptCompileError>();
            package = Build(sources, key);
            return true;
        }

        /// <summary>纯打包（不做扫描）：逐条加密写入容器。</summary>
        /// <remarks>
        /// 加密载荷 = UTF8(虚拟路径 + '\n' + 源码文本)——<b>路径一并加密</b>，
        /// 包内不含任何可读的文件名/源码信息（文件名本身也属于游戏结构信息）。
        /// </remarks>
        public static byte[] Build(IReadOnlyList<ScriptSourceUnit> sources, byte[] key)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);

            bw.Write(ScriptPackageFormat.Magic);
            bw.Write(ScriptPackageFormat.Version);
            bw.Write(ScriptPackageFormat.FlagAesGcm);
            bw.Write(ScriptPackageFormat.KdfEmbeddedKey);
            bw.Write(sources.Count);

            foreach (var s in sources)
            {
                byte[] plain = Encoding.UTF8.GetBytes(s.VirtualPath + '\n' + s.Text);
                byte[] nonce = ScriptPackageCrypto.GenNonce();
                ScriptPackageCrypto.Encrypt(key, nonce, plain, out byte[] cipher, out byte[] tag);

                bw.Write(plain.Length);
                bw.Write(nonce.Length);
                bw.Write(nonce);
                bw.Write(cipher.Length);
                bw.Write(cipher);
                bw.Write(tag.Length);
                bw.Write(tag);
            }

            bw.Flush();
            return ms.ToArray();
        }
    }
}
