using System;

namespace StoneEngine.Save
{
    /// <summary>
    /// 声明一个类型的存档类型键与序列化顺序。供游戏自定义参与者使用；
    /// 引擎内建参与者偏好直接在类型上实现接口并显式注册（避免各模块反向依赖 Save）。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    public sealed class SaveParticipantAttribute : Attribute
    {
        /// <summary>稳定类型键（全局唯一，发布后不得改名）。</summary>
        public string TypeKey { get; }

        /// <summary>序列化顺序（值小者先写）。</summary>
        public int Order { get; }

        /// <summary>构造特性。</summary>
        /// <param name="typeKey">稳定类型键。</param>
        /// <param name="order">序列化顺序。</param>
        public SaveParticipantAttribute(string typeKey, int order = 100)
        {
            TypeKey = typeKey;
            Order = order;
        }
    }
}
