using System.IO;
using System.Reflection;

namespace StoneEngine.TilemapEditor.IO;

/// <summary>
///  把「引擎程序集依赖缺失」这类看不懂的运行时异常翻译成可操作的中文提示。
///  <para>典型场景：本工程未随引擎一起重新还原 NuGet 依赖（例如引擎升级 MonoGame 之后），
///  输出目录里留着旧版 <c>MonoGame.Framework.dll</c>；一旦调用引擎代码（导出 .setmx 会走
///  <c>XmlMapLoader</c>/<c>SetmxWriter</c>），运行时便抛出
///  <see cref="FileNotFoundException"/>「Could not load file or assembly 'MonoGame.Framework, Version=x.y.z'」。</para>
///  <para>该异常只在「引擎 DLL 要求的版本 &gt; 输出目录里的版本」时出现，是 NuGet 依赖图陈旧的信号，
///  不是导出逻辑本身的缺陷。</para>
/// </summary>
internal static class DependencyDiagnostics
{
    /// <summary>给异常信息追加针对性处置建议；无法识别为依赖问题时原样返回 <see cref="Exception.Message"/>。</summary>
    public static string Describe(Exception ex)
    {
        if (!IsEngineDependencyFailure(ex)) return ex.Message;

        return ex.Message + Environment.NewLine + Environment.NewLine +
               "原因：本工程与引擎 DLL 所依赖的 MonoGame.Framework 版本不一致。" + Environment.NewLine +
               "当前输出目录：" + DescribeLocalMonoGame() + Environment.NewLine +
               "处置：在 StoneEngine.TilemapEditor 目录执行 dotnet restore 后重新构建。" + Environment.NewLine +
               "注意：本工程不在主解决方案里，用 --no-restore 构建会一直沿用旧的依赖图。";
    }

    private static bool IsEngineDependencyFailure(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
            if (e is FileNotFoundException or FileLoadException)
                return true;
        return false;
    }

    private static string DescribeLocalMonoGame()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "MonoGame.Framework.dll");
        if (!File.Exists(path)) return "MonoGame.Framework.dll 缺失";
        try
        {
            return "MonoGame.Framework.dll = " + AssemblyName.GetAssemblyName(path).Version;
        }
        catch (Exception)
        {
            return "MonoGame.Framework.dll 版本读取失败";
        }
    }
}
