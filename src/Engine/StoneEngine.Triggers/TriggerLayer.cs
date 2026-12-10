using System;

namespace StoneEngine.Triggers
{
    /// <summary>
    /// 触发器层（位标志枚举，可组合），用于「触发器只检测特定层目标」的过滤。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 与物理模块的 <c>CollisionCategory</c> 完全独立、互不干扰——触发器系统不依赖物理模块，
    /// 二者可并存而不会产生层语义冲突。
    /// </para>
    /// <para>
    /// 枚举值使用 <see cref="FlagsAttribute"/>，可按位或组合；共 16 个自由位（<c>0x0001</c> ~
    /// <c>0x8000</c>）外加建议语义层与两个特殊值。
    /// </para>
    /// </remarks>
    /// <example>
    /// 传送门触发器只允许检测玩家层：
    /// <code>
    /// var portal = new Trigger(new RectangleTriggerShape(Vector2.Zero, 120, 120))
    /// {
    ///     Layer = TriggerLayer.Zone,
    ///     TargetMask = TriggerLayer.Player
    /// };
    /// </code>
    /// </example>
    [Flags]
    public enum TriggerLayer : ushort
    {
        /// <summary>不匹配任何层（掩码为 0，用于显式禁用匹配）。</summary>
        None = 0x0000,

        /// <summary>层 1（基础层，与 <see cref="Default"/> 等价）。</summary>
        Layer1 = 0x0001,
        /// <summary>层 2。</summary>
        Layer2 = 0x0002,
        /// <summary>层 3。</summary>
        Layer3 = 0x0004,
        /// <summary>层 4。</summary>
        Layer4 = 0x0008,
        /// <summary>层 5。</summary>
        Layer5 = 0x0010,
        /// <summary>层 6。</summary>
        Layer6 = 0x0020,
        /// <summary>层 7。</summary>
        Layer7 = 0x0040,
        /// <summary>层 8。</summary>
        Layer8 = 0x0080,
        /// <summary>层 9。</summary>
        Layer9 = 0x0100,
        /// <summary>层 10。</summary>
        Layer10 = 0x0200,
        /// <summary>层 11。</summary>
        Layer11 = 0x0400,
        /// <summary>层 12。</summary>
        Layer12 = 0x0800,
        /// <summary>层 13。</summary>
        Layer13 = 0x1000,
        /// <summary>层 14。</summary>
        Layer14 = 0x2000,
        /// <summary>层 15。</summary>
        Layer15 = 0x4000,
        /// <summary>层 16（最高位）。</summary>
        Layer16 = 0x8000,

        /// <summary>建议的默认层（与 <see cref="Layer1"/> 等价），未指定层时使用。</summary>
        Default = Layer1,
        /// <summary>建议的玩家层（与 <see cref="Layer2"/> 等价）。</summary>
        Player = Layer2,
        /// <summary>建议的敌人 / NPC 层（与 <see cref="Layer3"/> 等价）。</summary>
        Enemy = Layer3,
        /// <summary>建议的可拾取物品层（与 <see cref="Layer4"/> 等价）。</summary>
        Pickup = Layer4,
        /// <summary>建议的区域 / 传送门层（与 <see cref="Layer5"/> 等价）。</summary>
        Zone = Layer5,

        /// <summary>匹配所有层（掩码为全 1，任一层目标均可通过 <see cref="Trigger.Accepts"/> 校验）。</summary>
        All = 0xFFFF
    }
}
