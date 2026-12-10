using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// <see cref="ISaveParticipant"/> 的便捷基类：无状态单例参与者只需覆写
    /// <see cref="SaveTypeKey"/> / <see cref="SaveOrder"/> / <see cref="TargetType"/>
    /// 与 <see cref="OnSave"/> / <see cref="OnLoad"/>。
    /// </summary>
    public abstract class SaveParticipantBase : ISaveParticipant, ISaveTargetProvider
    {
        /// <inheritdoc />
        public abstract string SaveTypeKey { get; }

        /// <inheritdoc />
        public abstract int SaveOrder { get; }

        /// <summary>本参与者负责序列化的目标对象类型。</summary>
        public abstract Type TargetType { get; }

        /// <inheritdoc />
        public abstract void OnSave(object target, ISaveWriter writer, SaveContext context);

        /// <inheritdoc />
        public abstract void OnLoad(object target, ISaveReader reader, SaveContext context);
    }
}
