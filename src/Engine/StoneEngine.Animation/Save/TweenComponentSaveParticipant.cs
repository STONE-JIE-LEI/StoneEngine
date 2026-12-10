using StoneEngine.Core;
using System;

namespace StoneEngine.Animation.Save
{
    /// <summary>
    /// <see cref="TweenComponent"/> 存档参与者（无状态单例）。
    /// <para>
    /// <b>持久化策略</b>：补间（<c>ITween</c>）通常由游戏逻辑在运行期创建（如"受击闪白"、
    /// "飘字上升"），属于<b>瞬态表现</b>而非持久状态。故本参与者只保存补间数量作为
    /// 校验位，<b>不</b>逐个序列化补间对象——读档后补间自然丢失是可接受的语义
    /// （与 Terraria/大多数动作游戏一致：读档不走"受击闪白"）。
    /// </para>
    /// <para>
    /// 若某些游戏需要持久化长期补间（如"持续性的呼吸缩放"），应在场景骨架阶段重建，
    /// 而不是依赖存档还原。
    /// </para>
    /// <para>顺序 163：与其它 Animation 参与者同批。</para>
    /// </summary>
    public sealed class TweenComponentSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Animation.TweenComponent";

        private const byte LocalVersion = 1;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 163;

        /// <inheritdoc />
        public override Type TargetType => typeof(TweenComponent);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var t = (TweenComponent)target;
            writer.Write(LocalVersion);
            writer.Write(t.Count);   // 仅记录数量，供调试/校验
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            reader.ReadByte();   // LocalVersion
            int count = reader.ReadInt32();

            // 补间是瞬态表现，读档不还原；清空当前托管补间以保证"读档即干净状态"
            var t = (TweenComponent)target;
            if (t.Count > 0)
            {
                t.Clear();
                context.Warn($"[Save] TweenComponent 清空了 {count} 个瞬态补间（读档不还原补间）。");
            }
        }
    }
}
