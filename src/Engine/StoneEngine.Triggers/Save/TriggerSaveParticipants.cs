using StoneEngine.Core;
using StoneEngine.Nodes;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;

namespace StoneEngine.Triggers.Save
{
    /// <summary>
    /// <see cref="Trigger"/> 存档参与者（无状态单例）。
    /// <para>
    /// <b>持久化策略</b>：形状按<b>具体类型 + 参数</b>序列化（3 种：矩形/圆/多边形），
    /// 加载时按类型标签重建 —— 因为 <see cref="ITriggerShape"/> 是可替换的抽象，
    /// 无法直接反序列化为实例。其余保存层掩码、OneShot 与"是否已消费"。
    /// </para>
    /// <para>
    /// <b>跨对象引用</b>：<see cref="Trigger.ExplicitTargets"/> 以节点 <c>Guid</c> 写入引用表
    /// （<see cref="ISaveWriter.WriteGuidRef"/>），加载时在 <b>Phase B</b> 统一解析回节点
    /// （<see cref="SaveContext.DeferBackpatch"/>）—— 此时全部实体已建好，无需关心建实体顺序。
    /// 解析不到的 Guid 计入 <see cref="SaveContext.WarnUnresolvedRef"/> 并丢弃，不抛异常。
    /// </para>
    /// <para>
    /// <b>不</b>持久化：<see cref="Trigger.TargetFilter"/>（<c>Predicate&lt;Node&gt;</c> 委托，属代码资产）、
    /// 事件订阅（<c>OnEnter</c>/<c>OnStay</c>/<c>OnExit</c>，由骨架或逻辑层重新挂接）、
    /// 当前区域内目标集合（瞬态，读档后由 TriggerSystem 重新判定）。
    /// </para>
    /// <para>顺序 170：在 Transform(0)/渲染(100)/物理(150)/动画(16x) 之后，
    /// 保证读档时节点变换已就位（形状的世界变换依赖 Transform）。</para>
    /// </summary>
    public sealed class TriggerSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Triggers.Trigger";

        /// <summary>v1 = 基础字段 + 形状；v2 = 追加显式目标 Guid 引用列表。</summary>
        private const byte LocalVersion = 2;

        /// <summary>形状标签：矩形。</summary>
        private const byte ShapeRectangle = 1;
        /// <summary>形状标签：圆。</summary>
        private const byte ShapeCircle = 2;
        /// <summary>形状标签：多边形。</summary>
        private const byte ShapePolygon = 3;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 170;

        /// <inheritdoc />
        public override Type TargetType => typeof(Trigger);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var t = (Trigger)target;
            writer.Write(LocalVersion);

            writer.Write((int)t.Layer);
            writer.Write((int)t.TargetMask);
            writer.Write(t.OneShot);
            writer.Write(t.Consumed);

            // 形状：类型标签 + 类型参数
            WriteShape(t.Shape, writer);

            // 显式目标绑定：写节点 Guid 的引用表索引（紧凑且跨对象）
            IReadOnlyList<Node> targets = t.ExplicitTargets;
            writer.Write(targets.Count);
            foreach (Node n in targets) writer.WriteGuidRef(n.Guid);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var t = (Trigger)target;
            byte localVersion = reader.ReadByte();

            t.Layer = (TriggerLayer)reader.ReadInt32();
            t.TargetMask = (TriggerLayer)reader.ReadInt32();
            t.OneShot = reader.ReadBool();
            bool consumed = reader.ReadBool();

            ITriggerShape? shape = ReadShape(reader, context, t);
            if (shape != null) t.Shape = shape;

            // 显式目标绑定（v2+）：Phase A 只读 Guid，Phase B 统一解析为节点
            List<Guid>? targetGuids = null;
            if (localVersion >= 2)
            {
                int count = reader.ReadInt32();
                if (count < 0)
                {
                    context.Warn($"[Save] Trigger 显式目标数量非法（{count}），已忽略。");
                }
                else if (count > 0)
                {
                    targetGuids = new List<Guid>(count);
                    for (int i = 0; i < count; i++) targetGuids.Add(reader.ReadGuidRef());
                }
            }

            if (targetGuids == null)
            {
                // 无绑定（或 v1 存档）：清掉骨架里可能存在的旧绑定，保持与存档一致
                t.ClearTargets();
            }
            else
            {
                context.DeferBackpatch(Key, ctx =>
                {
                    t.ClearTargets();
                    foreach (Guid g in targetGuids)
                    {
                        if (ctx.TryResolveNode(g, out object? node) && node is Node n)
                            t.AddTarget(n);
                        else
                            ctx.WarnUnresolvedRef("Trigger 显式目标", g);
                    }
                });
            }

            // Consumed 为只读（仅 RaiseEnter 在 OneShot 下置位）。存档中为 true 表示
            // "该一次性触发器已耗尽"——为语义正确，将其 OneShot 一并保持，
            // 由 TriggerSystem 在首次判定时重新走到耗尽态（等价语义）。
            // 若需要严格还原，可在此处保留字段并在后续版本引入 RestoreConsumed。
            if (consumed && !t.OneShot)
            {
                context.Warn("[Save] Trigger 存档标记为已消费但 OneShot=false，忽略该标记。");
            }
        }

        private static void WriteShape(ITriggerShape shape, ISaveWriter writer)
        {
            switch (shape)
            {
                case RectangleTriggerShape r:
                    writer.Write(ShapeRectangle);
                    writer.WriteVector2(r.LocalOffset);
                    writer.Write(r.HalfWidth);
                    writer.Write(r.HalfHeight);
                    break;
                case CircleTriggerShape c:
                    writer.Write(ShapeCircle);
                    writer.WriteVector2(c.LocalOffset);
                    writer.Write(c.Radius);
                    writer.Write(c.Segments);
                    break;
                case PolygonTriggerShape p:
                    writer.Write(ShapePolygon);
                    writer.WriteVector2(p.LocalOffset);
                    Vector2[] verts = p.LocalVertices ?? Array.Empty<Vector2>();
                    writer.Write(verts.Length);
                    foreach (Vector2 v in verts) writer.WriteVector2(v);
                    break;
                default:
                    // 未知形状（用户自定义 ITriggerShape）：写 0，加载端跳过
                    writer.Write((byte)0);
                    break;
            }
        }

        private static ITriggerShape? ReadShape(ISaveReader reader, SaveContext context, Trigger t)
        {
            byte tag = reader.ReadByte();
            switch (tag)
            {
                case ShapeRectangle:
                    {
                        Vector2 offset = reader.ReadVector2();
                        float halfW = reader.ReadFloat();
                        float halfH = reader.ReadFloat();
                        return new RectangleTriggerShape(offset, halfW, halfH, half: true);
                    }
                case ShapeCircle:
                    {
                        Vector2 offset = reader.ReadVector2();
                        float radius = reader.ReadFloat();
                        int segments = reader.ReadInt32();
                        return new CircleTriggerShape(offset, radius) { Segments = segments };
                    }
                case ShapePolygon:
                    {
                        Vector2 offset = reader.ReadVector2();
                        int n = reader.ReadInt32();
                        var verts = new Vector2[n];
                        for (int i = 0; i < n; i++) verts[i] = reader.ReadVector2();
                        return new PolygonTriggerShape(verts, offset);
                    }
                default:
                    context.Warn($"[Save] Trigger 形状类型标签 {tag} 未知，沿用骨架形状（节点 '{t.MountNode?.Name}'）。");
                    return null;
            }
        }
    }

    /// <summary>
    /// <see cref="TriggerTarget"/> 存档参与者（无状态单例）。
    /// <para>轻量标记组件：只持久化层与业务标签。</para>
    /// <para>顺序 171。</para>
    /// </summary>
    public sealed class TriggerTargetSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Triggers.TriggerTarget";

        private const byte LocalVersion = 1;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 171;

        /// <inheritdoc />
        public override Type TargetType => typeof(TriggerTarget);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var tt = (TriggerTarget)target;
            writer.Write(LocalVersion);
            writer.Write((int)tt.Layer);
            writer.Write(tt.Tag ?? string.Empty);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var tt = (TriggerTarget)target;
            reader.ReadByte();   // LocalVersion
            tt.Layer = (TriggerLayer)reader.ReadInt32();
            string tag = reader.ReadString();
            tt.Tag = string.IsNullOrEmpty(tag) ? null : tag;
        }
    }
}
