using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Security;

namespace StoneEngine.Script
{
    /// <summary>
    /// 脚本程序集加载上下文（可回收）。每个脚本周期（含热重载后的新周期）新建一个实例：
    /// 旧上下文 <see cref="AssemblyLoadContext.Unload"/> 后，旧脚本程序集可被 GC 完整回收。
    /// <para>
    /// 职责边界（2026-12-15 澄清）：只做<b>程序集解析白名单</b>与<b>原生库加载拦截</b>；
    /// <b>不构成</b>对脚本代码能力的沙箱——脚本是受信 C# 代码，BCL 已整体放行，
    /// IO / 进程 / 网络 / 反射 / 线程 / unsafe 均可用（见 <see cref="ScriptCompiler"/>）。
    /// </para>
    /// </summary>
    public sealed class ScriptAssemblyLoadContext : AssemblyLoadContext
    {
        /// <summary>当前脚本上下文名称（含周期序号，便于诊断）。</summary>
        public string ContextName { get; }

        /// <summary>
        /// 构造可回收脚本上下文。
        /// </summary>
        /// <param name="contextName">上下文名（建议带周期序号）。</param>
        public ScriptAssemblyLoadContext(string contextName)
            : base(contextName, isCollectible: true)
        {
            ContextName = contextName;
            // 挂载解析拦截（Assembly.Load(简单名) 走这里）
            Resolving += (_, name) => OnResolveBlocked(name);
        }

        /// <summary>
        /// 加载脚本程序集：内存流加载（不落盘）。
        /// </summary>
        /// <param name="peBytes">程序集字节。</param>
        /// <param name="pdbBytes">便携 PDB 字节（可为 null）。</param>
        /// <returns>加载好的程序集。</returns>
        public Assembly LoadScriptAssembly(byte[] peBytes, byte[]? pdbBytes)
        {
            if (pdbBytes != null && pdbBytes.Length > 0)
            {
                using var pe = new MemoryStream(peBytes, writable: false);
                using var pdb = new MemoryStream(pdbBytes, writable: false);
                return LoadFromStream(pe, pdb);
            }
            using var peOnly = new MemoryStream(peBytes, writable: false);
            return LoadFromStream(peOnly);
        }

        /// <summary>
    /// 程序集解析（编译期引用白名单的第二道防线）：允许的程序集返回 null 交给默认上下文
    /// （BCL / MonoGame / 引擎程序集均已在默认上下文加载），非白名单直接抛 <see cref="SecurityException"/>。
    /// <para>★ 判定与编译期<b>同源</b>（<see cref="Sandbox.ScriptReferencePolicy"/>）——
    /// 两者若各持一份规则，会出现「编译通过但运行期抛异常」且错误完全指不到根因。</para>
    /// </summary>
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (ScriptSandbox.IsWhitelisted(assemblyName))
            {
                // 交给默认 AssemblyLoadContext 解析（BCL / MonoGame / 引擎程序集已加载）
                return null;
            }
            throw new SecurityException(
                $"沙箱拦截：脚本运行时无法加载程序集 '{assemblyName.Name}'。"
                + "引擎程序集、MonoGame.Framework 与 BCL 均应已自动放行——"
                + "若看到本条，多半是**引擎侧配置问题**（如新增了程序集却未列入 "
                + "ScriptReferencePolicy.AllowedBaseAssemblyNames / AllowedAssemblyNames），"
                + "而非脚本写了危险代码。");
        }

        /// <summary>Resolving 事件兜底（第三道防线），规则与 <see cref="Load"/> 完全一致。</summary>
        private Assembly? OnResolveBlocked(AssemblyName assemblyName)
        {
            if (ScriptSandbox.IsWhitelisted(assemblyName))
            {
                return null;
            }
            throw new SecurityException(
                $"沙箱拦截：脚本运行时无法解析程序集 '{assemblyName.Name}'。"
                + "（引擎程序集 / MonoGame.Framework / BCL 应已自动放行）");
        }

        /// <summary>原生库解析：一律拦截（脚本禁用任何原生互操作）。</summary>
        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            throw new SecurityException(
                $"沙箱拦截：脚本尝试加载原生库 '{unmanagedDllName}'（禁止 P/Invoke 原生互操作）。");
        }
    }
}
