namespace StoneEngine.Script
{
    /// <summary>
    /// 内存脚本源单元：脚本文本 + 虚拟文件路径。
    /// <para>
    /// 用于"脚本不落盘"的投递路径（如 Release 加密包 <c>.spak</c> 解密后直接喂 Roslyn）。
    /// <see cref="VirtualPath"/> 作为 Roslyn 语法树的 path，决定编译错误提示与 PDB 中显示的
    /// 源文件名，通常取"脚本源目录起的相对路径"（如 <c>Scripts/Example.cs</c>）。
    /// </para>
    /// </summary>
    /// <param name="VirtualPath">虚拟文件路径（相对路径，分隔符统一为 <c>/</c>）。</param>
    /// <param name="Text">脚本源码文本（UTF-8 源）。</param>
    public sealed record ScriptSourceUnit(string VirtualPath, string Text);
}
