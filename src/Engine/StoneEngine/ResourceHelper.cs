using System;
using System.IO;
using System.Reflection;

/// <summary>
/// 资源加载工具（全局命名空间，避免全引擎到处 using）：按 URI 读取字节，
/// 支持文件路径（绝对/相对）与嵌入资源（<c>res://Assembly/Name</c>、<c>res:Name</c>）。
/// 为 <see cref="StoneEngine.Core.IAssetLoader{T}"/> 与引擎各模块提供统一的底层 IO。
/// </summary>
public static class ResourceHelper
{
    /// <summary>
    /// 从 URI 或路径加载字节数组。
    /// 支持：
    /// 1. 文件绝对路径（如 "C:\data.bin" 或 "/tmp/data.bin"）
    /// 2. 文件相对路径（如 "Content/Shaders/light.mgfxo"，相对于 CurrentDirectory 或 baseDirectory）
    /// 3. 嵌入式资源（如 "res://MyAssembly/MyNamespace.Shaders.light.mgfxo" 或 "res:MyNamespace.Shaders.light.mgfxo"）
    /// </summary>
    /// <param name="uri">资源标识符</param>
    /// <param name="baseDirectory">相对路径的基目录（可选，默认 Environment.CurrentDirectory）</param>
    /// <param name="assembly">用于嵌入式资源的程序集（可选，默认调用方的程序集）</param>
    /// <returns>字节数组</returns>
    public static byte[] LoadBytes(string uri, string baseDirectory = null, Assembly assembly = null)
    {
        if (uri == null) throw new ArgumentNullException(nameof(uri));
        uri = uri.Trim();

        // 1. 嵌入式资源协议：res:// 或 res:
        if (uri.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
        {
            // 格式：res://AssemblyName/ResourceName
            var trimmed = uri.Substring(6);
            int slashIndex = trimmed.IndexOf('/');
            if (slashIndex < 0)
                throw new ArgumentException("无效的嵌入式资源 URI，格式应为 res://AssemblyName/ResourceName");
            string assemblyName = trimmed.Substring(0, slashIndex);
            string resourceName = trimmed.Substring(slashIndex + 1);
            Assembly targetAssembly = Assembly.Load(assemblyName);
            return LoadEmbeddedResource(targetAssembly, resourceName);
        }
        else if (uri.StartsWith("res:", StringComparison.OrdinalIgnoreCase))
        {
            string resourceName = uri.Substring(4);
            Assembly targetAssembly = assembly ?? Assembly.GetCallingAssembly();
            return LoadEmbeddedResource(targetAssembly, resourceName);
        }

        // 2. 文件路径（绝对或相对）
        string fullPath = uri;
        if (!Path.IsPathRooted(uri))
        {
            // 相对路径：使用 baseDirectory 或当前工作目录
            string dir = baseDirectory ?? Environment.CurrentDirectory;
            fullPath = Path.Combine(dir, uri);
        }
        return File.ReadAllBytes(fullPath);
    }

    private static byte[] LoadEmbeddedResource(Assembly assembly, string resourceName)
    {
        using (Stream stream = assembly.GetManifestResourceStream(resourceName))
        {
            if (stream == null)
                throw new FileNotFoundException($"嵌入式资源 '{resourceName}' 未找到。可用资源: {string.Join(", ", assembly.GetManifestResourceNames())}");

            // ★ 2026-12-03 修正：不能用 "new byte[Length] + 单次 Read"。
            //   Stream.Read 只保证返回 >=1 字节，不保证读满；ManifestResourceStream 在资源被
            //   重新嵌入期间/大文件上可能短读，剩余部分为 0 ⇒ Effect.ReadHeader 读到错误的 chunk 长度，
            //   抛 ArgumentOutOfRangeException（startIndex）。CopyTo 会循环读到 EOF。
            using var buffer = new MemoryStream(stream.CanSeek ? (int)stream.Length : 0);
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
}
