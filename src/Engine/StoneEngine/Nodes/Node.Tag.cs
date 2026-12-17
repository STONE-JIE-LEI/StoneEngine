using System;

namespace StoneEngine.Nodes
{
    public partial class Node
    {
        /// <summary>
        /// 运行时任意用户标签（对象级语义标记；不参与场景文档序列化）。
        /// <para>与 <see cref="StoneEngine.Components.Component.Tag"/>、<see cref="StoneEngine.Scene.Tag"/> 同款约定：
        /// 供玩法/AI 逻辑按标签检索与匹配（例如 AI 目标选择 <c>TargetTag</c>）。需要随场景持久化的语义标签请用节点的
        /// <c>Name</c> 或组件上的 <c>UserTag</c>。</para>
        /// </summary>
        public object? Tag { get; set; }
    }
}
