using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Script.API;
using StoneEngine.Script.Sandbox;

namespace StoneEngine.Script
{
    /// <summary>
    /// 脚本编译结果（内部）。成功时携带内存程序集字节；失败时携带错误集合。
    /// </summary>
    public sealed class ScriptCompilation
    {
        /// <summary>是否编译成功（含沙箱校验通过）。</summary>
        public bool Success { get; set; }

        /// <summary>错误集合（失败时非空）。</summary>
        public IReadOnlyList<ScriptCompileError> Errors { get; set; } = Array.Empty<ScriptCompileError>();

        /// <summary>编译出的程序集字节（成功且存在脚本源时非空）。</summary>
        public byte[]? PeBytes { get; set; }

        /// <summary>编译出的便携 PDB 字节（成功时可能为空）。</summary>
        public byte[]? PdbBytes { get; set; }

        /// <summary>参与编译的源文件数。</summary>
        public int SourceFileCount { get; set; }

        /// <summary>是否为空编译（目录无脚本源，视为一次成功的空重载）。</summary>
        public bool IsEmpty => PeBytes == null;
    }

    /// <summary>
    /// 脚本编译器。负责：读取 Scripts 目录的 .cs 源 → Roslyn 内存编译
    /// → Emit 到内存流（不落盘）。
    /// <para>
    /// <b>不再做任何代码内容检查</b>（2026-11-30 架构调整）：沙箱扫描器、
    /// 类型/命名空间黑名单、<c>[EngineBottom]</c> 编译期拦截全部移除 ——
    /// 脚本与普通 C# 代码等价，命名空间、反射、IO、线程、unsafe 一律开放。
    /// 底层访问限制改由 <b>C# 语言可见性</b>承担（internal 驱动接口 + 集合属性内部化），
    /// 见 <c>StoneEngine.Core</c> 的更新契约与 <c>StoneEngine.API</c> 的集合静态 API。
    /// </para>
    /// </summary>
    public sealed class ScriptCompiler
    {
        private const string DefaultAssemblyName = "StoneEngineScripts";

        /// <summary>
        /// 编译指定源文件集合。
        /// </summary>
        /// <param name="filePaths">脚本源文件绝对路径。</param>
        /// <returns>编译结果（成功或失败，绝不抛异常）。</returns>
        public ScriptCompilation Compile(IReadOnlyList<string> filePaths)
            => Compile(filePaths, null);

        /// <summary>编译指定源文件集合，并显式指定脚本引用范围。</summary>
        /// <param name="filePaths">脚本源文件绝对路径。</param>
        /// <param name="scope">
        /// 引用范围（引擎模块程序集 + 模块额外第三方程序集）；<c>null</c> = 取
        /// <see cref="ScriptOptions.ReferenceScope"/>（也为 null 时保持旧行为：全部动态发现）。
        /// </param>
        public ScriptCompilation Compile(IReadOnlyList<string> filePaths, ScriptReferenceScope? scope)
        {
            try
            {
                // 空目录：视为一次成功的空编译（不产生程序集）。
                // 必须在添加引擎全局 using 树之前判定（trees 至少包含 1 棵合成树）。
                if (filePaths.Count == 0)
                {
                    return new ScriptCompilation { Success = true };
                }

                var sources = new List<(SyntaxTree Tree, string File)>();
                var parseOptions = CSharpParseOptions.Default
                    .WithLanguageVersion(LanguageVersion.CSharp12)
                    .WithKind(SourceCodeKind.Regular);

                foreach (var path in filePaths)
                {
                    string text;
                    try
                    {
                        text = File.ReadAllText(path);
                    }
                    catch (Exception ex)
                    {
                        return Failed(new ScriptCompileError
                        {
                            File = path,
                            ErrorCode = "SE9001",
                            Message = $"无法读取脚本文件：{ex.Message}"
                        });
                    }
                    var tree = CSharpSyntaxTree.ParseText(text, parseOptions, path, System.Text.Encoding.UTF8);
                    sources.Add((tree, path));
                }

                return CompileCore(sources, scope);
            }
            catch (Exception ex)
            {
                return Failed(new ScriptCompileError
                {
                    ErrorCode = "SE9000",
                    Message = $"脚本编译内部错误：{ex.Message}"
                });
            }
        }

        /// <summary>
        /// 编译内存脚本源（加密包 / 任意非磁盘来源）：文本 + 虚拟路径直接喂 Roslyn。
        /// <para>与 <see cref="Compile(IReadOnlyList{string})"/> 共用同一条管线
        /// （危险 API 扫描 → 引用白名单 → 内存 Emit），保证两种来源行为一致。</para>
        /// </summary>
        /// <param name="sources">内存脚本源集合（<see cref="ScriptSourceUnit.VirtualPath"/> 作为语法树 path）。</param>
        /// <returns>编译结果（成功或失败，绝不抛异常）。</returns>
        public ScriptCompilation CompileFromMemory(IReadOnlyList<ScriptSourceUnit> sources)
            => CompileFromMemory(sources, null);

        /// <summary>编译内存脚本源，并显式指定脚本引用范围。</summary>
        /// <param name="sources">内存脚本源集合（<see cref="ScriptSourceUnit.VirtualPath"/> 作为语法树 path）。</param>
        /// <param name="scope">
        /// 引用范围（引擎模块程序集 + 模块额外第三方程序集）；<c>null</c> = 取
        /// <see cref="ScriptOptions.ReferenceScope"/>（也为 null 时保持旧行为：全部动态发现）。
        /// 显式传入可避免后台构建校验与编辑器热重载并发时互相改写全局 scope。
        /// </param>
        public ScriptCompilation CompileFromMemory(IReadOnlyList<ScriptSourceUnit> sources, ScriptReferenceScope? scope)
        {
            try
            {
                if (sources.Count == 0)
                {
                    return new ScriptCompilation { Success = true };
                }

                var parseOptions = CSharpParseOptions.Default
                    .WithLanguageVersion(LanguageVersion.CSharp12)
                    .WithKind(SourceCodeKind.Regular);

                var trees = new List<(SyntaxTree Tree, string File)>(sources.Count);
                foreach (var s in sources)
                {
                    var tree = CSharpSyntaxTree.ParseText(s.Text, parseOptions, s.VirtualPath, System.Text.Encoding.UTF8);
                    trees.Add((tree, s.VirtualPath));
                }

                return CompileCore(trees, scope);
            }
            catch (Exception ex)
            {
                return Failed(new ScriptCompileError
                {
                    ErrorCode = "SE9000",
                    Message = $"脚本编译内部错误：{ex.Message}"
                });
            }
        }

        /// <summary>
        /// 编译主流程（两种来源共用）：注入引擎全局 using → Roslyn 编译 → Emit 到内存流（不落盘）。
        /// <para>
        /// ★ 2026-11-30：<b>不扫描、不拦截</b>。编译结果只取决于 C# 语法与引用集是否成立，
        /// 与「代码用了什么命名空间 / 什么成员」无关。
        /// </para>
        /// </summary>
        private ScriptCompilation CompileCore(List<(SyntaxTree Tree, string File)> sources, ScriptReferenceScope? scope)
        {
            try
            {
                var trees = new List<SyntaxTree>(sources.Count + 1);
                var parseOptions = CSharpParseOptions.Default
                    .WithLanguageVersion(LanguageVersion.CSharp12)
                    .WithKind(SourceCodeKind.Regular);

                // 引擎注入的默认全局 using（运行时编译没有 SDK 隐式 using，脚本作者无需重复声明）。
                const string engineGlobalUsings =
                    "global using System;\n" +
                    "global using System.Collections.Generic;\n" +
                    "global using System.Linq;\n" +
                    "global using System.Text;\n";
                trees.Add(CSharpSyntaxTree.ParseText(
                    engineGlobalUsings, parseOptions, "EngineGlobalUsings.cs", System.Text.Encoding.UTF8));
                foreach (var (tree, _) in sources) trees.Add(tree);

                // 引用集 = 当前引用范围（已启用模块的引擎程序集 + 模块额外程序集，见 ScriptReferenceScope）
                // + BCL + MonoGame。这是“脚本能看到哪些类型”的编译期依据，与生成的 .Scripts.csproj 同源；
                // 不是代码内容检查/安全边界（要放开第三方程序集请用 ScriptOptions.AllowedAssemblyNames）。
                var compilation = CSharpCompilation.Create(
                    DefaultAssemblyName,
                    trees,
                    GetReferences(scope),
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary,
                        optimizationLevel: OptimizationLevel.Release,
                        allowUnsafe: true,                  // 完全开放：unsafe / fixed / P-Invoke 均放行
                        nullableContextOptions: NullableContextOptions.Enable,
                        deterministic: true));

                var errors = compilation.GetDiagnostics()
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(ToCompileError)
                    .ToArray();
                if (errors.Length > 0)
                {
                    return Failed(errors);
                }

                // Emit 到内存流（不落盘，脚本程序集不产生磁盘文件）
                using var peStream = new MemoryStream();
                using var pdbStream = new MemoryStream();
                var emitOptions = new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb);
                var emitResult = compilation.Emit(peStream, pdbStream, options: emitOptions);
                if (!emitResult.Success)
                {
                    return Failed(emitResult.Diagnostics
                        .Where(d => d.Severity == DiagnosticSeverity.Error)
                        .Select(ToCompileError)
                        .ToArray());
                }

                return new ScriptCompilation
                {
                    Success = true,
                    PeBytes = peStream.ToArray(),
                    PdbBytes = pdbStream.Length > 0 ? pdbStream.ToArray() : null,
                    SourceFileCount = sources.Count
                };
            }
            catch (Exception ex)
            {
                return Failed(new ScriptCompileError
                {
                    ErrorCode = "SE9000",
                    Message = $"脚本编译内部错误：{ex.Message}"
                });
            }
        }

        // ===== 引用白名单 =====

        /// <summary>
        /// 构建脚本可用的元数据引用集合。<b>已委托 <see cref="ScriptReferencePolicy"/></b>——
        /// 编译期引用集与运行期 ALC 允许集共用同一规则源，避免「编译过但运行挂」的分叉。
        /// <para>★ 修掉的缺陷：旧实现是<b>进程级静态缓存且永不失效</b>，导致
        /// ① 改 ScriptOptions 不生效 ② 引擎新增模块程序集脚本永远引用不到。</para>
        /// </summary>
        private static ImmutableArray<MetadataReference> GetReferences(ScriptReferenceScope? scope)
            => ScriptReferencePolicy.GetReferences(scope);

        // ===== 错误映射 =====

        private static ScriptCompileError ToCompileError(Diagnostic d)
        {
            var loc = d.Location.GetLineSpan();
            return new ScriptCompileError
            {
                File = loc.Path ?? string.Empty,
                Line = loc.StartLinePosition.Line + 1,
                Column = loc.StartLinePosition.Character + 1,
                ErrorCode = d.Id,
                Message = $"编译错误 [{d.Id}]：{d.GetMessage()}",
                IsSandboxViolation = false
            };
        }

        private static ScriptCompilation Failed(params ScriptCompileError[] errors)
        {
            return new ScriptCompilation
            {
                Success = false,
                Errors = errors
            };
        }

        private static ScriptCompilation Failed(IReadOnlyList<ScriptCompileError> errors)
        {
            return new ScriptCompilation
            {
                Success = false,
                Errors = errors
            };
        }
    }
}
