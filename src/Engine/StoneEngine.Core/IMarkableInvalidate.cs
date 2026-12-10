namespace StoneEngine.Core
{
    /// <summary>
    /// 标记「需要失效重算」的对象契约。实现该接口的类型通常维护某种缓存，
    /// 当内部状态改变时通过 <see cref="Invalidate"/> 主动使其失效，下次访问前重新计算。
    /// 例如布局/测量缓存、脏矩形等场景。
    /// </summary>
    public interface IMarkableInvalidate
    {
        /// <summary>
        /// 使当前对象的缓存/计算结果失效，强制下次访问时重新计算。
        /// </summary>
        void Invalidate();
    }
}
