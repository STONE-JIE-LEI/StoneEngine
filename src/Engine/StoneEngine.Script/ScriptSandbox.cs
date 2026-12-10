using System;

namespace StoneEngine.Script
{
    /// <summary>
    /// 沙箱判定入口（<b>薄壳</b>）：程序集白名单判定已全部委托
    /// <see cref="Sandbox.ScriptReferencePolicy"/>。
    /// <para>
    /// 保留本类是为了<b>不改调用方签名</b>（<c>ScriptCompiler</c> 与
    /// <c>ScriptAssemblyLoadContext</c> 都调它），而规则本身只有一处 ——
    /// 这正是方案要求的「编译期与运行期共用同一规则源」。
    /// </para>
    /// </summary>
    public static class ScriptSandbox
    {
        /// <summary>
        /// 判定程序集名是否处于脚本白名单内。
        /// <para>
        /// ★ 旧实现是 <c>StartsWith</c> <b>前缀匹配</b> —— 会把 <c>StoneEngineXxx</c>
        /// 之类第三方程序集一并放行，且 <b>把整个 <c>StoneEngine</c> 本体排除在白名单外</b>
        /// （脚本因此无法引用任何引擎类型）。现改为三档：
        /// <b>引擎程序集精确集合 + 允许名精确集合 + 仅 BCL 用前缀</b>。
        /// </para>
        /// </summary>
        /// <param name="assemblyName">程序集简单名（不带 .dll 后缀）。</param>
        /// <returns>在白名单内返回 true。</returns>
        public static bool IsWhitelisted(string assemblyName)
            => Sandbox.ScriptReferencePolicy.IsAllowed(assemblyName);

        /// <summary>判定完整程序集显示名是否处于白名单内。</summary>
        public static bool IsWhitelisted(global::System.Reflection.AssemblyName assemblyName)
            => assemblyName != null && Sandbox.ScriptReferencePolicy.IsAllowed(assemblyName.Name);
    }
}