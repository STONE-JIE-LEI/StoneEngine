using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 引擎底层能力类别（诊断分组用）。
    /// </summary>
    public enum EngineBottomCategory
    {
        /// <summary>渲染循环接管（直接操作 GraphicsDevice / SpriteBatch / Draw 分发）。</summary>
        RenderLoop,

        /// <summary>更新循环驱动（每帧 Update / 固定步长 FixedUpdate 的调用点）。</summary>
        UpdateLoop,

        /// <summary>节点遍历与组件排序内核。</summary>
        Traversal,

        /// <summary>驱动接口本体（引擎内部才可调用的驱动面）。</summary>
        Driver,

        /// <summary>程序集加载 / 上下文管理。</summary>
        Assembly,

        /// <summary>进程 / IO / 反射等宿主级逃逸能力。</summary>
        Host,
    }

    /// <summary>
    /// <b>引擎底层标注</b>：标记「只能由引擎内部驱动链调用」的调用级成员。
    /// <para>
    /// <b>采用「默认开放 + 显式标注底层」的反向策略</b>：未标注的 public 成员
    /// <b>一律对脚本完全开放</b>。这样引擎后续新增功能<b>零成本</b>对脚本可见（无需改任何门禁配置），
    /// 而脚本越界面只需在这一个特性上维护。
    /// </para>
    /// <para>
    /// <b>2026-11-30 起本特性不再产生任何拦截</b>：编译期语义扫描器（<c>DangerousApiScanner</c>）
    /// 已删除，<c>[EngineBottom]</c> 只保留两个作用 —— ① 文档标记（说明"这段是引擎内部驱动用"）；
    /// ② 运行期由 <see cref="ScriptBoundaryGuard"/> 记录"脚本主动回调上来"的诊断事件（不阻断）。
    /// 访问限制改由 <b>C# 语言可见性</b>承担（internal 驱动接口 + 集合属性内部化）。
    /// </para>
    /// <para>
    /// <b>为什么不加 <see cref="AttributeTargets.Assembly"/></b>：程序集级粒度过粗——标注 <c>StoneEngine.Rendering</c>
    /// 会把整个渲染模块封死，与「脚本全量直连」的目标冲突。程序集级管控改由脚本侧的
    /// <c>ScriptReferencePolicy</c> 精确程序集名集合表达。
    /// </para>
    /// <para>
    /// <b>为什么定义在 Core</b>：Core 是最内层程序集——引擎各模块与脚本程序集都引用它，
    /// 与 <see cref="EventCallbackAttribute"/> 同一理由。标注点在引擎侧，被扫描方在脚本侧。
    /// </para>
    /// </summary>
    [AttributeUsage(
        AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface
        | AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Event
        | AttributeTargets.Constructor | AttributeTargets.Field,
        Inherited = true, AllowMultiple = false)]
    public sealed class EngineBottomAttribute : Attribute
    {
        /// <summary>底层类别（诊断分组用）。</summary>
        public EngineBottomCategory Category { get; }

        /// <summary>
        /// 面向脚本作者的原因说明。编译错误 SE1006 的消息<b>直接引用这句</b>，
        /// 因此应写明「为什么不能调 + 改用什么替代」，而不是只说「禁止」。
        /// </summary>
        public string Reason { get; }

        /// <param name="category">底层类别。</param>
        /// <param name="reason">面向脚本作者的原因说明与替代方案。</param>
        public EngineBottomAttribute(EngineBottomCategory category, string reason)
        {
            Category = category;
            Reason = reason ?? string.Empty;
        }

        /// <summary>
        /// 类型级标注的成员名（供编译期索引精确匹配）。
        /// 类型被标注时，其<b>所有</b>成员默认视为底层，无需逐个标注。
        /// </summary>
        public const string TypeLevelMarker = "*";

        /// <inheritdoc />
        public override string ToString() =>
            $"[EngineBottom({Category}{(Reason.Length > 0 ? ": " + Reason : string.Empty)}]";
    }
}