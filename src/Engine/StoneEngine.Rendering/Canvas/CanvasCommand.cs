using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>
    /// 保留式绘制命令抽象基类：一条命令描述一次绘制调用，坐标一律存画布局部空间
    /// （批级变换矩阵由 <see cref="CanvasRenderer"/> 统一注入，命令无需感知坐标模式）。
    /// 首批提供 Line/Rectangle/Circle/Curve 四个范式实现；其余图元（椭圆/圆弧/贝塞尔/文本等）
    /// 可按同范式扩展 <see cref="Submit"/> 即可。
    /// </summary>
    public abstract class CanvasCommand
    {
        /// <summary>绘制颜色。</summary>
        public Color Color = Color.White;

        /// <summary>图层深度。</summary>
        public float LayerDepth;

        /// <summary>把本命令提交到画布上下文（由 <see cref="Canvas.SubmitDraw(CanvasDrawContext, GameTime)"/> 逐条调用）。</summary>
        /// <param name="ctx">画布绘制上下文。</param>
        public abstract void Submit(CanvasDrawContext ctx);
    }


    /// <summary>
    /// 保留式绘制命令集合：维护 <see cref="CanvasCommand"/> 列表，提供增删改查与清空。
    /// 渲染帧提交时通过 <see cref="Snapshot"/> 取只读快照遍历，避免遍历期间被修改。
    /// </summary>
    public class CanvasCommandCollection : IEnumerable<CanvasCommand>
    {
        private readonly List<CanvasCommand> _items = new List<CanvasCommand>();

        /// <summary>快照缓存（仅在集合变更后重建；渲染帧每帧取用不再分配）。</summary>
        private CanvasCommand[]? _snapshot;
        private bool _snapshotDirty = true;

        /// <summary>命令数量。</summary>
        public int Count { get { return _items.Count; } }

        /// <summary>添加命令。</summary>
        /// <param name="command">绘制命令。</param>
        /// <returns>本集合（支持链式调用）。</returns>
        public CanvasCommandCollection Add(CanvasCommand command)
        {
            _items.Add(command);
            _snapshotDirty = true;
            return this;
        }

        /// <summary>移除命令。</summary>
        /// <param name="command">绘制命令。</param>
        /// <returns>是否移除成功。</returns>
        public bool Remove(CanvasCommand command)
        {
            bool removed = _items.Remove(command);
            if (removed) _snapshotDirty = true;
            return removed;
        }

        /// <summary>移除指定索引处的命令。</summary>
        /// <param name="index">索引。</param>
        public void RemoveAt(int index)
        {
            _items.RemoveAt(index);
            _snapshotDirty = true;
        }

        /// <summary>清空全部命令。</summary>
        public void Clear()
        {
            _items.Clear();
            _snapshotDirty = true;
        }

        /// <summary>
        /// 取只读快照（供渲染帧遍历）。<b>只在集合变更后重建</b>，未变更时返回同一实例。
        /// <para>
        /// 语义：渲染帧内新增的命令<b>下一帧</b>才出现在快照里（帧内拿到的是开始提交时的视图）——
        /// 与旧实现"每帧开头取一次 ToArray"的可见性一致，只是省掉了每帧一次数组分配。
        /// 调用方不得缓存返回的数组跨集合变更使用。
        /// </para>
        /// </summary>
        /// <returns>命令快照（只读）。</returns>
        public IReadOnlyList<CanvasCommand> Snapshot()
        {
            if (!_snapshotDirty && _snapshot != null) return _snapshot;
            _snapshot = _items.ToArray();
            _snapshotDirty = false;
            return _snapshot;
        }

        /// <inheritdoc/>
        public IEnumerator<CanvasCommand> GetEnumerator()
        {
            return _items.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return _items.GetEnumerator();
        }
    }
}
