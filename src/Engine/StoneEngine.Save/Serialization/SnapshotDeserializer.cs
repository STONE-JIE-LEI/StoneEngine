using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using System;
using System.Collections.Generic;

namespace StoneEngine.Save.Serialization
{
    /// <summary>
    /// 反序列化器：把读出的存档应用到「已由场景代码建好骨架」的场景上。
    /// <para>
    /// <b>两阶段</b>：
    /// <list type="number">
    /// <item><b>Phase A（构建 / 应用）</b>：按 Guid 匹配场景中已有节点并覆盖基础字段（场景中没有的才新建挂树）；
    ///       组件先复用节点上已存在的同类型组件，缺失时尝试按类型反射新建。
    ///       随后按 <see cref="ISaveParticipant.SaveOrder"/> 升序逐个调用
    ///       <see cref="ISaveParticipant.OnLoad"/>，写入<b>自包含</b>字段。</item>
    /// <item><b>Phase B（回填）</b>：全部实体就绪后，执行参与者在 Phase A 通过
    ///       <see cref="SaveContext.DeferBackpatch"/> 登记的跨对象引用解析动作。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 组件负载按需从存档流读取（<see cref="SaveFileReader.OpenPayload"/>）：
    /// 流式模式下不把整档负载拷进内存，Phase A 直接在该组件的有界子流上读取。
    /// </para>
    /// </summary>
    internal sealed class SnapshotDeserializer
    {
        /// <summary>待应用的组件（Phase A 需要按 SaveOrder 排序，故此中间结构带排序键）。</summary>
        private readonly struct PendingComponent
        {
            public readonly ISaveParticipant Participant;
            public readonly object Target;
            public readonly ReadComponent Source;
            public readonly int Order;
            public readonly int Sequence;

            public PendingComponent(ISaveParticipant participant, object target, ReadComponent source, int order, int sequence)
            {
                Participant = participant;
                Target = target;
                Source = source;
                Order = order;
                Sequence = sequence;
            }
        }

        private readonly SaveRegistry _registry;
        private readonly List<PendingComponent> _pending = new();

        /// <summary>按 Guid 索引的已建节点（Phase B 引用解析用）。</summary>
        private readonly Dictionary<Guid, Node> _byGuid = new();

        /// <summary>骨架中未命中、由存档新建的实体数（诊断用：偏大通常意味着骨架 Guid 不稳定）。</summary>
        private int _createdFromSave;

        /// <summary>构造反序列化器。</summary>
        /// <param name="registry">参与者注册表。</param>
        public SnapshotDeserializer(SaveRegistry registry) => _registry = registry;

        /// <summary>把存档应用到场景。</summary>
        /// <param name="scene">目标场景（已由场景代码 Initialize 建好骨架）。</param>
        /// <param name="read">读出的存档。</param>
        /// <returns>加载告警。</returns>
        public IList<string> Apply(Scene scene, SaveFileReader read)
        {
            var warnings = new List<string>();

            // 建立场景现存节点的 Guid 索引
            foreach (Node n in scene.Nodes.GetNodes()) _byGuid[n.Guid] = n;

            foreach (ReadScene rs in read.Scenes)
                ApplyScene(scene, rs, warnings);

            ApplyComponentsPhaseA(read, warnings);
            ApplyBackpatchesPhaseB(scene, warnings);

            if (_createdFromSave > 0)
            {
                warnings.Add($"[Save] 有 {_createdFromSave} 个实体在场景骨架中未找到对应节点（按 Guid 未命中），已由存档新建。"
                             + "若这些本应是场景代码建好的骨架节点（玩家/相机/关键对象），"
                             + "说明骨架使用了随机 Guid → 请用 Scene.SkeletonGuid(...) 分配稳定身份。");
            }

            return warnings;
        }

        // ==================== Phase A：应用自包含字段 ====================

        private void ApplyComponentsPhaseA(SaveFileReader read, List<string> warnings)
        {
            // 全局按 SaveOrder 升序（同序按读入顺序，保证稳定）
            _pending.Sort((a, b) =>
            {
                int cmp = a.Order.CompareTo(b.Order);
                return cmp != 0 ? cmp : a.Sequence.CompareTo(b.Sequence);
            });

            var ctx = new SaveContext(
                SavePhase.Applying,
                resolveNode: ResolveNode,
                resolveComponent: ResolveComponent,
                scene: null);

            foreach (PendingComponent pc in _pending)
            {
                try
                {
                    using System.IO.Stream payload = read.OpenPayload(pc.Source);
                    using var r = new SaveReader(payload, read.ReferenceTable);
                    pc.Participant.OnLoad(pc.Target, r, ctx);
                }
                catch (Exception ex)
                {
                    warnings.Add($"[Save] 组件 '{pc.Participant.SaveTypeKey}' 应用失败：{ex.Message}");
                }
            }

            foreach (string w in ctx.Warnings) warnings.Add(w);

            _applyContext = ctx;
        }

        /// <summary>Phase A 的上下文（持有 Phase B 待执行的延迟回填清单）。</summary>
        private SaveContext? _applyContext;

        // ==================== Phase B：跨对象引用回填 ====================

        private void ApplyBackpatchesPhaseB(Scene scene, List<string> warnings)
        {
            var ctx = new SaveContext(
                SavePhase.Backpatching,
                resolveNode: ResolveNode,
                resolveComponent: ResolveComponent,
                scene: scene);

            if (_applyContext != null)
            {
                // 快照一份：回填动作内不允许再登记（DeferBackpatch 会因阶段不符抛错）
                var list = new List<SaveBackpatch>(_applyContext.PendingBackpatches);
                foreach (SaveBackpatch bp in list)
                {
                    try
                    {
                        bp.Action(ctx);
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"[Save] 延迟回填 '{bp.Owner}' 失败：{ex.Message}");
                    }
                }
            }

            foreach (string w in ctx.Warnings) warnings.Add(w);

            if (ctx.UnresolvedReferenceCount > 0)
            {
                warnings.Add($"[Save] 共 {ctx.UnresolvedReferenceCount} 个跨对象引用未能解析（详见上方），相关字段已置空。");
            }
        }

        /// <summary>应用阶段：按 Guid 解析已重连节点。</summary>
        private object? ResolveNode(Guid guid)
            => _byGuid.TryGetValue(guid, out Node? n) ? n : null;

        /// <summary>应用阶段：按节点 Guid + 参与者类型键解析已重连组件。</summary>
        private object? ResolveComponent(Guid nodeGuid, string saveTypeKey)
        {
            if (!_byGuid.TryGetValue(nodeGuid, out Node? node)) return null;
            foreach (IComponent c in node.Components)
            {
                ISaveParticipant? p = _registry.ResolveFor(c);
                if (p != null && p.SaveTypeKey == saveTypeKey) return c;
            }
            return null;
        }

        // ==================== 实体构建 / 覆盖 ====================

        private void ApplyScene(Scene scene, ReadScene rs, List<string> warnings)
        {
            // 场景级字段回填（骨架已存在，仅覆盖可写状态）
            if (!string.IsNullOrEmpty(rs.Name)) scene.Name = rs.Name;
            if (rs.Id != 0) scene.Id = rs.Id;

            // 按父级分组：先建/覆盖所有节点并索引，再挂树（两遍避免"父未建"）
            var entities = rs.Entities;
            var built = new List<(ReadEntity re, Node node)>(entities.Count);

            // 存档里的「场景根」：父级为空的实体。它的 Guid 由存档时那个进程的场景身份决定，
            // 与本进程当前场景根未必相同；两者必须**视为同一个节点**，否则整棵存档树会被
            // 重建到一棵游离的幽灵根下（表现为：读档后玩家/相机不恢复，且场景里查不到重复节点）。
            Guid savedRootGuid = Guid.Empty;
            foreach (ReadEntity re in entities)
            {
                if (re.ParentGuid == Guid.Empty) { savedRootGuid = re.Guid; break; }
            }
            if (savedRootGuid != Guid.Empty) _byGuid[savedRootGuid] = scene.Nodes.Root;

            foreach (ReadEntity re in entities)
            {
                // 存档根 → 当前场景根（根节点是只读容器，跳过字段覆盖，只做身份映射）
                if (re.Guid == savedRootGuid) continue;

                if (!_byGuid.TryGetValue(re.Guid, out Node? node))
                {
                    node = CreateNode(re.NodeTypeFullName, re.Guid, warnings);
                    if (node == null) continue;
                    _createdFromSave++;
                }

                // 覆盖基础字段
                node.Id = re.Id;
                node.Name = re.Name;
                node.Enabled = re.Enabled;
                node.TimeScale = re.TimeScale;
                node.TimeScaleMode = (TimeScaleMode)re.TimeScaleMode;
                node.UpdateOrder = re.UpdateOrder;

                _byGuid[node.Guid] = node;
                built.Add((re, node));

                ApplyComponents(node, re, warnings);
            }

            // 挂树：存档中带父级的节点，若尚未挂到正确父级则调整
            foreach (var (re, node) in built)
            {
                if (re.ParentGuid == Guid.Empty) continue;
                if (node == scene.Nodes.Root) continue;
                if (node.Parent != null && node.Parent.Guid == re.ParentGuid) continue;
                if (_byGuid.TryGetValue(re.ParentGuid, out Node? parent))
                {
                    try { parent.AddChild(node); }
                    catch (Exception ex) { warnings.Add($"[Save] 节点 '{node.Name}' 挂树失败：{ex.Message}"); }
                }
                else
                {
                    warnings.Add($"[Save] 节点 '{node.Name}' 的父级（Guid={re.ParentGuid}）未在当前场景中，已跳过挂树。");
                }
            }
        }

        private void ApplyComponents(Node node, ReadEntity re, List<string> warnings)
        {
            foreach (ReadComponent rc in re.Components)
            {
                var participant = _registry.GetById(rc.TypeId) ?? _registry.GetByKey(rc.TypeKey);
                if (participant == null)
                {
                    warnings.Add($"[Save] 未知组件类型（Id={rc.TypeId}, Key='{rc.TypeKey}'），已跳过。");
                    continue;
                }

                object? target = FindExistingComponent(node, participant)
                                 ?? TryCreateComponent(node, participant, warnings);
                if (target == null) continue;

                _pending.Add(new PendingComponent(participant, target, rc, participant.SaveOrder, _pending.Count));
            }
        }

        /// <summary>在节点上寻找参与者对应的已存在组件（骨架），未找到返回 null。</summary>
        private static object? FindExistingComponent(Node node, ISaveParticipant participant)
        {
            if (participant is not ISaveTargetProvider tp || tp.TargetType == null) return null;
            foreach (IComponent c in node.Components)
            {
                if (tp.TargetType.IsInstanceOfType(c)) return c;
            }
            return null;
        }

        /// <summary>
        /// 骨架未提供该组件时按类型反射新建并挂到节点上。
        /// <para>
        /// 覆盖"存档中的节点/组件在骨架里不存在"的场景（计划 Phase A 步骤 4）。
        /// 无公共无参构造的组件（如 <c>Trigger</c> 需要形状）无法这样重建，只记录告警。
        /// </para>
        /// </summary>
        private static object? TryCreateComponent(Node node, ISaveParticipant participant, List<string> warnings)
        {
            if (participant is not ISaveTargetProvider tp || tp.TargetType == null)
            {
                warnings.Add($"[Save] 参与者 '{participant.SaveTypeKey}' 未声明目标类型，无法重建组件（节点 '{node.Name}'）。");
                return null;
            }
            if (!typeof(IComponent).IsAssignableFrom(tp.TargetType))
            {
                warnings.Add($"[Save] 目标类型 '{tp.TargetType.Name}' 不是 IComponent，无法挂载（节点 '{node.Name}'）。");
                return null;
            }

            try
            {
                if (Activator.CreateInstance(tp.TargetType) is not IComponent created)
                {
                    warnings.Add($"[Save] 无法实例化组件 '{tp.TargetType.Name}'（节点 '{node.Name}'）。");
                    return null;
                }
                node.Components.Add(created);
                return created;
            }
            catch (Exception ex)
            {
                warnings.Add($"[Save] 骨架缺少组件 '{participant.SaveTypeKey}' 且无法重建（节点 '{node.Name}'，"
                             + $"需提供公共无参构造或由场景代码建好）：{ex.GetType().Name}");
                return null;
            }
        }

        /// <summary>按类型全名创建节点（带存档 Guid）。找不到类型返回 null。</summary>
        private static Node? CreateNode(string typeFullName, Guid guid, List<string> warnings)
        {
            try
            {
                Type? t = Type.GetType(typeFullName);
                if (t == null)
                {
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        t = asm.GetType(typeFullName);
                        if (t != null) break;
                    }
                }
                if (t == null || !typeof(Node).IsAssignableFrom(t))
                {
                    warnings.Add($"[Save] 未知节点类型 '{typeFullName}'，已跳过。");
                    return null;
                }
                return Activator.CreateInstance(t, guid) as Node
                    ?? Activator.CreateInstance(t) as Node;
            }
            catch (Exception ex)
            {
                warnings.Add($"[Save] 创建节点 '{typeFullName}' 失败：{ex.Message}");
                return null;
            }
        }
    }
}
