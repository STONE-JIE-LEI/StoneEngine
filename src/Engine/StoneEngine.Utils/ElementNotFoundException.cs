using System;
using System.Runtime.Serialization;

namespace StoneEngine.Utils
{
    /// <summary>
    /// 表示在集合中查找元素失败的异常。用于需要明确标记"目标元素不存在"的场景，可携带元素键与所属集合名称便于定位。
    /// </summary>
    [Serializable]
    public class ElementNotFoundException : Exception
    {
        /// <summary>使用默认错误消息创建异常。</summary>
        public ElementNotFoundException() : base("The specified element cannot be found in the collection.") { }

        /// <summary>使用自定义错误消息创建异常。</summary>
        /// <param name="message">描述错误的详细信息。</param>
        public ElementNotFoundException(string message) : base(message) { }

        /// <summary>使用自定义错误消息与内部异常创建异常。</summary>
        /// <param name="message">描述错误的详细信息。</param>
        /// <param name="innerException">作为此异常根本原因的异常。</param>
        public ElementNotFoundException(string message, Exception innerException) : base(message, innerException) { }

        /// <summary>
        /// 基于元素键与所属集合名称创建异常，并将两者记录到 <see cref="ElementKey"/> 与 <see cref="CollectionName"/> 属性。
        /// </summary>
        /// <param name="elementKey">未找到的元素键。</param>
        /// <param name="collectionName">所属集合的名称。</param>
        public ElementNotFoundException(string elementKey, string collectionName) : base($"An element with the key '{elementKey}' could not be found in the collection '{collectionName}'.")
        {
            ElementKey = elementKey;
            CollectionName = collectionName;
        }

        /// <summary>未找到的元素键。仅当使用携带元素键的构造函数时非 null。</summary>
        public string ElementKey { get; }

        /// <summary>查找失败时所属集合的名称。仅当使用携带集合名的构造函数时非 null。</summary>
        public string CollectionName { get; }

        /// <summary>反序列化构造函数（用于跨 AppDomain / 进程边界的异常传递）。</summary>
        protected ElementNotFoundException(SerializationInfo info, StreamingContext context) : base(info, context)
        {
            ElementKey = info.GetString(nameof(ElementKey));
            CollectionName = info.GetString(nameof(CollectionName));
        }

        /// <summary>将 <see cref="ElementKey"/> 与 <see cref="CollectionName"/> 写入序列化流，保证跨边界传递时信息不丢失。</summary>
        public override void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            base.GetObjectData(info, context);
            info.AddValue(nameof(ElementKey), ElementKey);
            info.AddValue(nameof(CollectionName), CollectionName);
        }
    }
}