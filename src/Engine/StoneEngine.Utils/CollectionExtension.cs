namespace StoneEngine.Utils
{
    /// <summary>
    /// 集合相关的便捷扩展方法集合。
    /// </summary>
    public static class CollectionExtension
    {
        /// <summary>
        /// 判断指定索引是否存在于集合的合法范围内。
        /// </summary>
        /// <typeparam name="T">集合元素类型。</typeparam>
        /// <param name="values">被查询的集合。</param>
        /// <param name="index">待检查的索引。</param>
        /// <returns>索引在 [0, 元素数) 内时返回 true；否则返回 false。</returns>
        public static bool IndexExist<T>(this IEnumerable<T> values, int index)
        {
            return index >= 0 && index < values.Count();
        }
    }
}