using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using System;
using System.Collections.Generic;
using System.IO;

namespace StoneEngine.Save.Snapshot
{
    /// <summary>
    /// 主线程采集器：把一棵场景节点树转成纯托管的 <see cref="SaveSnapshot"/>。
    /// <para>
    /// <b>分帧</b>：<see cref="Begin"/> 做一次性准备（场景段头、派生节点过滤、Guid 引用登记），
    /// 之后由 <see cref="Step"/> 每帧采集至多 N 个实体，直到 <see cref="IsComplete"/>。
    /// 这样超大场景也不会在单帧里卡住主线程。
    /// </para>
    /// <para>
    /// 规则：
    /// <list type="bullet">
    /// <item>跳过"派生节点"（由 Tilemap 功能组件运行时生成的碰撞体/触发器/生成物）；</item>
    /// <item>跳过无对应参与者的组件；</item>
    /// <item>组件按 <see cref="ISaveParticipant.SaveOrder"/> 升序序列化；</item>
    /// <item>跨对象引用一律写成 Guid 引用表索引，<b>引用表由本次采集统一持有</b>，
    ///       保证所有组件负载共用同一张表、索引一致；</item>
    /// <item>组件 TypeId 在采集时即解析并冻结 —— 写出阶段在后台线程执行，不得访问注册表。</item>
    /// </list>
    /// </para>
    /// </summary>
    internal sealed class SceneCapture
    {
        private readonly SaveRegistry _registry;
        private readonly Func<Node, bool>? _isDerivedNode;

        // 本次采集的共享引用表 / 索引
        private readonly List<Guid> _refTable = new();
        private readonly Dictionary<Guid, ushort> _refIndex = new();

        private SaveSnapshot? _snapshot;
        private SnapshotScene? _sceneSnap;
        private SaveContext? _ctx;
        private List<Node> _nodes = new();
        private int _cursor;
        private bool _finished;

        /// <summary>构造采集器。</summary>
        /// <param name="registry">参与者注册表。</param>
        /// <param name="isDerivedNode">派生节点判定（true = 不入档）。</param>
        public SceneCapture(SaveRegistry registry, Func<Node, bool>? isDerivedNode = null)
        {
            _registry = registry;
            _isDerivedNode = isDerivedNode;
        }

        /// <summary>是否已采集完毕（含尚未开始的情况）。</summary>
        public bool IsComplete => _finished || _snapshot == null || _cursor >= _nodes.Count;

        /// <summary>采集进度 0..1。</summary>
        public float Progress => _nodes.Count == 0 ? 1f : Math.Min(1f, (float)_cursor / _nodes.Count);

        /// <summary>
        /// 开始采集（一次性准备，主线程）：写元数据/游玩时长，建场景段头，过滤派生节点，
        /// 并登记全部节点的 Guid 引用。
        /// </summary>
        /// <param name="scene">目标场景（可为 null，表示空场景）。</param>
        /// <param name="snapshot">目标快照。</param>
        /// <param name="playTime">累计游玩时长。</param>
        /// <param name="gameVersion">游戏版本。</param>
        /// <param name="metadataJson">元数据 JSON。</param>
        public void Begin(Scene? scene, SaveSnapshot snapshot,
            TimeSpan playTime, string? gameVersion, string metadataJson)
        {
            _snapshot = snapshot;
            _finished = false;
            _cursor = 0;

            snapshot.PlayTime = playTime;
            snapshot.GameVersion = gameVersion;
            snapshot.MetadataJson = metadataJson;

            if (scene == null)
            {
                _nodes = new List<Node>();
                _finished = true;
                return;
            }

            _sceneSnap = new SnapshotScene
            {
                SceneTypeFullName = scene.GetType().FullName ?? scene.GetType().Name,
                Name = scene.Name ?? string.Empty,
                Id = scene.Id,
                TimeScale = scene.TimeScale
            };
            snapshot.Scenes.Add(_sceneSnap);

            _ctx = new SaveContext(SavePhase.Capturing, internGuid: InternGuid, scene: scene);

            // 1) 过滤派生产物并登记全部 Guid
            var nodes = new List<Node>();
            foreach (Node n in scene.Nodes.GetNodes())
            {
                if (_isDerivedNode != null && _isDerivedNode(n)) continue;
                nodes.Add(n);
            }
            foreach (Node n in nodes) InternGuid(n.Guid);
            _nodes = nodes;

            if (_nodes.Count == 0) _finished = true;
        }

        /// <summary>
        /// 分帧推进：采集至多 <paramref name="maxEntities"/> 个实体。
        /// </summary>
        /// <param name="maxEntities">本帧实体预算（≤0 视为 1）。</param>
        /// <returns>是否已全部采集完成。</returns>
        public bool Step(int maxEntities)
        {
            if (IsComplete) return true;
            if (_snapshot == null || _sceneSnap == null || _ctx == null) return true;

            int budget = maxEntities <= 0 ? 1 : maxEntities;
            var scene = _ctx.Scene as Scene;

            while (_cursor < _nodes.Count && budget-- > 0)
            {
                CaptureEntity(_nodes[_cursor], scene, _sceneSnap, _ctx);
                _cursor++;
            }

            if (_cursor >= _nodes.Count)
            {
                Finish();
                return true;
            }
            return false;
        }

        /// <summary>采集收尾：把共享引用表写回快照（此后快照即冻结为只读）。</summary>
        private void Finish()
        {
            if (_finished || _snapshot == null) return;
            _snapshot.ReferenceTable.Clear();
            _snapshot.ReferenceTable.AddRange(_refTable);
            _finished = true;
        }

        private ushort InternGuid(Guid g)
        {
            if (g == Guid.Empty) return SaveFormat.EmptyRefIndex;
            if (_refIndex.TryGetValue(g, out ushort existing)) return existing;
            if (_refTable.Count >= SaveFormat.EmptyRefIndex)
                throw new InvalidOperationException("[Save] 引用表条目超过上限（65535）。");
            ushort idx = (ushort)_refTable.Count;
            _refTable.Add(g);
            _refIndex[g] = idx;
            return idx;
        }

        private void CaptureEntity(Node node, Scene? scene, SnapshotScene sceneSnap, SaveContext ctx)
        {
            var snap = new SnapshotEntity
            {
                Guid = node.Guid,
                Id = node.Id,
                Name = node.Name ?? string.Empty,
                Enabled = node.Enabled,
                TimeScale = node.TimeScale,
                TimeScaleMode = (byte)node.TimeScaleMode,
                UpdateOrder = node.UpdateOrder,
                ParentGuid = (scene == null || node == scene.Nodes.Root || node.Parent == null)
                    ? Guid.Empty : node.Parent.Guid,
                NodeTypeFullName = node.GetType().FullName ?? node.GetType().Name,
                SiblingIndex = node.Parent != null ? node.Parent.Children.IndexOf(node) : 0
            };

            // 收集可存档组件并按 SaveOrder 排序
            var comps = new List<(int order, string typeName, IComponent comp)>();
            foreach (IComponent c in node.Components)
            {
                var p = _registry.ResolveFor(c);
                if (p == null) continue;
                comps.Add((p.SaveOrder, c.GetType().Name, c));
            }
            comps.Sort((a, b) =>
            {
                int cmp = a.order.CompareTo(b.order);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.typeName, b.typeName);
            });

            foreach (var (_, _, comp) in comps)
            {
                var participant = _registry.ResolveFor(comp)!;
                snap.Components.Add(new SnapshotComponent
                {
                    TypeKey = participant.SaveTypeKey,
                    TypeId = _registry.TryGetId(participant.SaveTypeKey, out ushort id) ? id : (ushort)0,
                    Payload = SerializePayload(participant, comp, ctx)
                });
            }

            sceneSnap.Entities.Add(snap);
        }

        /// <summary>用参与者把单个组件序列化为字节负载（共享引用索引）。</summary>
        private byte[] SerializePayload(ISaveParticipant participant, object target, SaveContext ctx)
        {
            using var ms = new MemoryStream(256);
            using (var writer = new SaveWriter(ms, ownsStream: false, _refTable, _refIndex))
            {
                participant.OnSave(target, writer, ctx);
            }
            return ms.ToArray();
        }
    }
}
