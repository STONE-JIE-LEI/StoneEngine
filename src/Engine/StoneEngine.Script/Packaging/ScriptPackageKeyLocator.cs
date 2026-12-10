using System.Reflection;

namespace StoneEngine.Script.Packaging
{
    /// <summary>
    /// 脚本包密钥定位器：取得 <c>.spak</c> 解密所需的 AES-256 密钥。
    /// <para>
    /// 取值顺序：<see cref="ScriptOptions.PackageKeyOverride"/> → 反射读取入口程序集中
    /// 构建期生成的 <c>StoneEngine.Script.Packaging.ScriptPackageKey.Key</c>
    /// （由 <c>ScriptPackageKey.g.cs</c> 提供，internal 静态属性，避免被业务代码误用）。
    /// </para>
    /// </summary>
    public static class ScriptPackageKeyLocator
    {
        /// <summary>生成常量类的完整名（打包器生成的 <c>.g.cs</c> 必须与此一致）。</summary>
        public const string KeyTypeName = "StoneEngine.Script.Packaging.ScriptPackageKey";

        /// <summary>密钥属性名。</summary>
        public const string KeyPropertyName = "Key";

        /// <summary>
        /// 尝试取得密钥。
        /// </summary>
        /// <param name="key">密钥（32 字节）；失败为 null。</param>
        /// <param name="error">失败原因（成功时为空）。</param>
        /// <returns>成功返回 true。</returns>
        public static bool TryGetKey(out byte[]? key, out string error)
        {
            var overrideKey = ScriptOptions.Instance.PackageKeyOverride;
            if (overrideKey is { Length: > 0 })
            {
                key = overrideKey;
                error = string.Empty;
                return true;
            }

            key = null;
            var entry = Assembly.GetEntryAssembly();
            if (entry == null)
            {
                error = "SE9102 无法定位入口程序集，取不到脚本包密钥。";
                return false;
            }

            var type = entry.GetType(KeyTypeName, throwOnError: false);
            var prop = type?.GetProperty(KeyPropertyName,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (prop == null)
            {
                error = "SE9102 未找到脚本包密钥 ScriptPackageKey。Release 构建应由 ScriptPackager 生成 "
                      + "ScriptPackageKey.g.cs 并编入程序集；也可通过 ScriptOptions.PackageKeyOverride 注入。";
                return false;
            }

            if (prop.GetValue(null) is not byte[] k || k.Length != ScriptPackageCrypto.KeySize)
            {
                error = $"SE9102 脚本包密钥无效（期望 {ScriptPackageCrypto.KeySize} 字节）。";
                return false;
            }

            key = k;
            error = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// 脚本包定位器：取得 <c>.spak</c> 的原始字节。
    /// <para>
    /// 取值顺序：<see cref="ScriptOptions.ScriptPackagePath"/>（显式文件） → 入口程序集的
    /// <c>.spak</c> 嵌入资源（构建期由 <c>PackScriptSources</c> Target 嵌入）。
    /// </para>
    /// </summary>
    public static class ScriptPackageLocator
    {
        /// <summary>
        /// 仅探测脚本包是否存在（不读取、不解密）——供模式解析（Auto）判定使用。
        /// </summary>
        public static bool HasPackage()
        {
            if (!string.IsNullOrWhiteSpace(ScriptOptions.Instance.ScriptPackagePath))
                return true;   // 显式指定：即便文件缺失也让包模式接管，由 TryGetPackage 给出 SE9101

            var entry = Assembly.GetEntryAssembly();
            if (entry == null) return false;
            return entry.GetManifestResourceNames()
                .Any(n => n.EndsWith(".spak", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// 尝试取得脚本包字节。
        /// </summary>
        /// <param name="bytes">包字节；失败为 null。</param>
        /// <param name="source">实际来源描述（用于诊断日志）。</param>
        /// <param name="error">失败原因（成功时为空）。</param>
        /// <returns>成功返回 true。</returns>
        public static bool TryGetPackage(out byte[]? bytes, out string source, out string error)
        {
            bytes = null;
            source = string.Empty;

            string explicitPath = ScriptOptions.Instance.ScriptPackagePath;
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                if (File.Exists(explicitPath))
                {
                    bytes = File.ReadAllBytes(explicitPath);
                    source = explicitPath;
                    error = string.Empty;
                    return true;
                }
                error = $"SE9101 指定的脚本包不存在：{explicitPath}";
                return false;
            }

            var entry = Assembly.GetEntryAssembly();
            if (entry == null)
            {
                error = "SE9101 无法定位入口程序集，找不到脚本包。";
                return false;
            }

            foreach (var name in entry.GetManifestResourceNames())
            {
                if (!name.EndsWith(".spak", StringComparison.OrdinalIgnoreCase)) continue;
                using var stream = entry.GetManifestResourceStream(name);
                if (stream == null) continue;
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                bytes = ms.ToArray();
                source = name;
                error = string.Empty;
                return true;
            }

            error = "SE9101 未找到脚本包（.spak）。Release 构建应生成并嵌入 ScriptPackage.spak；"
                  + "若手动分发，请设置 ScriptOptions.ScriptPackagePath 指向包文件。";
            return false;
        }
    }
}
