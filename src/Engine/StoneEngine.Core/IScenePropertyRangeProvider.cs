namespace StoneEngine.Core
{
    /// <summary>
    /// 节点/组件可以为自己的数值属性提供<b>动态取值范围</b>（覆盖 <c>[SceneProperty(Min/Max)]</c> 的静态值）。
    /// <para>
    /// 典型用途：画布的"默认烘焙尺寸"下界必须跟着内容包围盒走 —— 内容 400px 宽时，
    /// 宽度属性不能允许被调到 100（否则内容被裁）。静态特性表达不了"每个实例不同"的下界。
    /// </para>
    /// <para>返回 false 表示"用特性上的静态范围"，检查器据此回退（既有类型零改动）。</para>
    /// </summary>
    public interface IScenePropertyRangeProvider
    {
        /// <summary>取指定属性的数值范围。</summary>
        /// <param name="propertyName">属性名（与 <c>[SceneProperty]</c> 的名字一致）。</param>
        /// <param name="min">下界。</param>
        /// <param name="max">上界。</param>
        /// <returns>是否提供了动态范围。</returns>
        bool TryGetNumericRange(string propertyName, out double min, out double max);
    }
}
