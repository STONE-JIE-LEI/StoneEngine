using StoneEngine.Core;

namespace StoneEngine.Components
{
    /// <summary>
    /// <see cref="Transform"/> 的存档参与者（无状态单例）：序列化本地位置 / 旋转 / 缩放。
    /// <para>
    /// 顺序 0，确保在所有依赖空间变换的组件之前写/读。
    /// Transform 是 <c>[UniqueComponent, RequiredComponent]</c>，节点构造时已自动挂载，
    /// 故加载阶段只需回填字段，不新建实例。
    /// </para>
    /// <para>
    /// <b>公开</b>：由 <c>StoneEngine.Save.SaveSystemInitializer</c> 在初始化时注册。
    /// </para>
    /// </summary>
    public sealed class TransformSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Core.Transform";

        private const byte LocalVersion = 1;

        public override string SaveTypeKey => Key;

        public override int SaveOrder => 0;

        public override System.Type TargetType => typeof(Transform);

        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var t = (Transform)target;
            writer.Write(LocalVersion);
            writer.WriteVector3(t.Position);
            writer.WriteQuaternion(t.Rotation);
            writer.WriteVector3(t.Scale);
        }

        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var t = (Transform)target;
            reader.ReadByte();   // LocalVersion（预留：未来按版本分支）
            t.Position = reader.ReadVector3();
            t.Rotation = reader.ReadQuaternion();
            t.Scale = reader.ReadVector3();
        }
    }
}
