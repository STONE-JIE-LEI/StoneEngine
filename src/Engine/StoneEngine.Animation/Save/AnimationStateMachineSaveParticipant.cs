using StoneEngine.Core;
using System;

namespace StoneEngine.Animation.Save
{
    /// <summary>
    /// <see cref="AnimationStateMachineComponent"/> 存档参与者（无状态单例）。
    /// <para>
    /// <b>持久化策略</b>：状态机资产（<c>Machine</c>）与状态/过渡定义由场景代码在骨架阶段提供；
    /// 存档承载<b>运行时实例状态</b>：当前状态名、是否在驱动、以及参数黑板中
    /// 类型为 Float/Int/Bool 的当前值。触发器（Trigger）是"一次性边沿信号"，
    /// 不入档（读档后重放触发器会引发非预期的状态跳转）。
    /// </para>
    /// <para>
    /// 参数按<b>资产声明顺序</b>遍历并写入名称+类型+值；读取时同样按序匹配，
    /// 资产新增/删除参数时会经名称比对跳过不匹配项（前向兼容）。
    /// </para>
    /// <para>顺序 162：在 <see cref="AnimatorSaveParticipant"/>(160) 之后，
    /// 因为状态机在还原时可能经 <c>SetState</c> 驱动 Animator 切换到对应剪辑。</para>
    /// </summary>
    public sealed class AnimationStateMachineSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Animation.StateMachine";

        private const byte LocalVersion = 1;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 162;

        /// <inheritdoc />
        public override Type TargetType => typeof(AnimationStateMachineComponent);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var sm = (AnimationStateMachineComponent)target;
            writer.Write(LocalVersion);

            writer.Write(sm.IsPlaying);
            writer.Write(sm.CurrentStateName != null);
            if (sm.CurrentStateName != null) writer.Write(sm.CurrentStateName);

            var bb = sm.Blackboard;
            var machine = sm.Machine;

            // 仅持久化 Float/Int/Bool 当前值；Trigger 为一次性信号，不入档
            int count = 0;
            var entries = new System.Collections.Generic.List<(string Name, byte Kind, float F, int I, bool B)>();
            if (bb != null && machine != null)
            {
                foreach (AnimationParameter p in machine.Parameters)
                {
                    switch (p.Type)
                    {
                        case AnimationParameterType.Float:
                            entries.Add((p.Name, 0, bb.GetFloat(p.Name), 0, false));
                            break;
                        case AnimationParameterType.Int:
                            entries.Add((p.Name, 1, 0f, bb.GetInt(p.Name), false));
                            break;
                        case AnimationParameterType.Bool:
                            entries.Add((p.Name, 2, 0f, 0, bb.GetBool(p.Name)));
                            break;
                        default:
                            continue;   // Trigger 跳过，不计入
                    }
                    count++;
                }
            }

            writer.Write(count);
            foreach (var e in entries)
            {
                writer.Write(e.Name);
                writer.Write(e.Kind);
                switch (e.Kind)
                {
                    case 0: writer.Write(e.F); break;
                    case 1: writer.Write(e.I); break;
                    case 2: writer.Write(e.B); break;
                }
            }
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var sm = (AnimationStateMachineComponent)target;
            reader.ReadByte();   // LocalVersion

            bool isPlaying = reader.ReadBool();
            string? stateName = reader.ReadBool() ? reader.ReadString() : null;

            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string name = reader.ReadString();
                byte kind = reader.ReadByte();
                switch (kind)
                {
                    case 0: sm.SetFloat(name, reader.ReadFloat()); break;
                    case 1: sm.SetInt(name, reader.ReadInt32()); break;
                    case 2: sm.SetBool(name, reader.ReadBool()); break;
                    default:
                        context.Warn($"[Save] 状态机参数 '{name}' 类型未知（kind={kind}），已跳过。");
                        break;
                }
            }

            // 先恢复参数黑板，再把状态机切到存档状态（顺序很重要：
            // SetState 会触发状态的 ApplyState → Animator 切剪辑，需参数已就位）
            if (!string.IsNullOrEmpty(stateName))
                sm.SetState(stateName);

            if (isPlaying) sm.Play();
            else sm.Stop();
        }
    }
}
