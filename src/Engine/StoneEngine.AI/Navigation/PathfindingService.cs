using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StoneEngine.AI.Navigation
{
    /// <summary>
    /// 寻路请求服务接口：按帧预算排队处理寻路请求（单线程同步执行，不是后台线程；由 <c>AISystem.Update</c> 每帧调用 <see cref="Update"/>）。
    /// </summary>
    public interface IPathfindingService
    {
        /// <summary>请求未显式提供选项时使用的默认选项（非 null）。</summary>
        PathfindingOptions DefaultOptions { get; set; }

        /// <summary>每帧最多处理的请求数（默认 4；≤0 表示本帧不处理）。</summary>
        int MaxRequestsPerFrame { get; set; }

        /// <summary>每帧累计展开节点预算（默认 12000）；本帧已处理 ≥1 个请求且累计展开数 ≥ 此值时停止本帧。</summary>
        int MaxExpandedNodesPerFrame { get; set; }

        /// <summary>当前排队中（未完成且未取消）的请求数。</summary>
        int PendingCount { get; }

        /// <summary>提交一个寻路请求（入队，稍后在 <see cref="Update"/> 中执行）。</summary>
        /// <param name="grid">导航网格。</param>
        /// <param name="start">起点世界坐标。</param>
        /// <param name="goal">终点世界坐标。</param>
        /// <param name="options">寻路选项；null 时使用 <see cref="DefaultOptions"/>。</param>
        /// <param name="onCompleted">完成回调（在 <see cref="Update"/> 中同步触发；取消的请求不触发）。</param>
        /// <returns>请求句柄，用于轮询结果/取消。</returns>
        PathRequestHandle Request(NavGrid grid, Vector2 start, Vector2 goal, PathfindingOptions? options = null, Action<NavPath>? onCompleted = null);

        /// <summary>同步寻路（不入队、不触发回调）。</summary>
        /// <param name="grid">导航网格。</param>
        /// <param name="start">起点世界坐标。</param>
        /// <param name="goal">终点世界坐标。</param>
        /// <param name="options">寻路选项；null 时使用 <see cref="DefaultOptions"/>。</param>
        /// <returns>寻路结果。</returns>
        NavPath FindPath(NavGrid grid, Vector2 start, Vector2 goal, PathfindingOptions? options = null);

        /// <summary>取消一个尚未完成的请求：不再执行、不触发回调、Result 为 null；已完成/已取消/非本服务句柄忽略。</summary>
        /// <param name="handle">请求句柄。</param>
        void Cancel(PathRequestHandle handle);

        /// <summary>处理队列（每帧调用一次）。返回本次完成的请求数。</summary>
        /// <returns>本次完成的请求数。</returns>
        int Update();

        /// <summary>清空队列：所有待处理请求标记为已取消（不触发回调）。</summary>
        void Clear();
    }

    /// <summary>
    /// 寻路请求服务实现。
    /// <para><see cref="Update"/> 每帧按 FIFO 处理队列：先受 <see cref="MaxRequestsPerFrame"/> 限制；
    /// 若本帧已处理 ≥1 个请求且累计展开节点数 ≥ <see cref="MaxExpandedNodesPerFrame"/> 则停止本帧；
    /// 每个请求的 <see cref="PathfindingOptions.MaxExpandedNodes"/> 完全尊重调用方（或 <see cref="DefaultOptions"/>）的值，
    /// 不会被帧预算覆盖。回调在 <see cref="Update"/> 中同步触发；取消的请求不执行、不触发回调。</para>
    /// </summary>
    public sealed class PathfindingService : IPathfindingService
    {
        private readonly Queue<PathRequestHandle> _queue = new();
        private PathfindingOptions _defaultOptions = new();
        private int _nextId = 1;
        private int _pendingCount;

        /// <inheritdoc />
        public PathfindingOptions DefaultOptions
        {
            get => _defaultOptions;
            set => _defaultOptions = value ?? new PathfindingOptions();
        }

        /// <inheritdoc />
        public int MaxRequestsPerFrame { get; set; } = 4;

        /// <inheritdoc />
        public int MaxExpandedNodesPerFrame { get; set; } = 12000;

        /// <inheritdoc />
        public int PendingCount => _pendingCount;

        /// <inheritdoc />
        public PathRequestHandle Request(NavGrid grid, Vector2 start, Vector2 goal, PathfindingOptions? options = null, Action<NavPath>? onCompleted = null)
        {
            var handle = new PathRequestHandle(_nextId++, this, grid, start, goal, options, onCompleted);
            _queue.Enqueue(handle);
            _pendingCount++;
            return handle;
        }

        /// <inheritdoc />
        public NavPath FindPath(NavGrid grid, Vector2 start, Vector2 goal, PathfindingOptions? options = null)
            => AStarPathfinder.FindPath(grid, start, goal, options ?? _defaultOptions);

        /// <inheritdoc />
        public void Cancel(PathRequestHandle handle)
        {
            if (handle == null) return;
            if (!ReferenceEquals(handle.Owner, this)) return;
            if (!handle.IsPending) return;
            handle.MarkCancelled();
            _pendingCount--;
        }

        /// <inheritdoc />
        public int Update()
        {
            int completed = 0;
            long expandedThisFrame = 0;
            int maxRequests = MaxRequestsPerFrame;
            long maxExpanded = MaxExpandedNodesPerFrame;
            while (_queue.Count > 0)
            {
                if (maxRequests <= 0 || completed >= maxRequests) break;
                if (completed >= 1 && expandedThisFrame >= maxExpanded) break;
                PathRequestHandle handle = _queue.Dequeue();
                if (!handle.IsPending) continue; // 已取消：不执行、不回调、不占预算
                PathfindingOptions options = handle.Options ?? _defaultOptions;
                NavPath result = AStarPathfinder.FindPath(handle.Grid!, handle.Start, handle.Goal, options);
                _pendingCount--;
                handle.Complete(result);
                completed++;
                expandedThisFrame += result.ExpandedNodes;
                handle.OnCompleted?.Invoke(result);
            }
            return completed;
        }

        /// <inheritdoc />
        public void Clear()
        {
            while (_queue.Count > 0)
            {
                PathRequestHandle handle = _queue.Dequeue();
                if (handle.IsPending) handle.MarkCancelled();
            }
            _pendingCount = 0;
        }
    }

    /// <summary>
    /// 寻路请求句柄。
    /// <para>状态机：Pending（<see cref="IsPending"/>）→ Completed（<see cref="IsCompleted"/>，<see cref="Result"/> 非空）
    /// 或 Cancelled（<see cref="IsCancelled"/>，<see cref="Result"/> 为 null）。取消后不会触发回调。</para>
    /// </summary>
    public sealed class PathRequestHandle
    {
        internal PathRequestHandle(int id, PathfindingService owner, NavGrid grid, Vector2 start, Vector2 goal,
            PathfindingOptions? options, Action<NavPath>? onCompleted)
        {
            Id = id;
            Owner = owner;
            Grid = grid;
            Start = start;
            Goal = goal;
            Options = options;
            OnCompleted = onCompleted;
        }

        /// <summary>请求唯一编号（从 1 递增，同一服务内不重复）。</summary>
        public int Id { get; }

        /// <summary>是否已完成（执行过寻路并得到 <see cref="Result"/>；取消不算完成）。</summary>
        public bool IsCompleted { get; private set; }

        /// <summary>是否已取消（<see cref="Result"/> 为 null，不触发回调）。</summary>
        public bool IsCancelled { get; private set; }

        /// <summary>是否仍在排队等待执行（= 未完成且未取消）。</summary>
        public bool IsPending => !IsCompleted && !IsCancelled;

        /// <summary>寻路结果；仅 <see cref="IsCompleted"/> 为 true 时非空。</summary>
        public NavPath? Result { get; private set; }

        /// <summary>所属服务（用于防止跨服务取消）。</summary>
        internal PathfindingService Owner { get; }

        internal NavGrid Grid { get; }

        internal Vector2 Start { get; }

        internal Vector2 Goal { get; }

        internal PathfindingOptions? Options { get; }

        internal Action<NavPath>? OnCompleted { get; }

        /// <summary>标记完成并写入结果（仅服务内部调用）。</summary>
        internal void Complete(NavPath result)
        {
            Result = result;
            IsCompleted = true;
        }

        /// <summary>标记取消（仅服务内部调用）：Result 保持 null。</summary>
        internal void MarkCancelled()
        {
            Result = null;
            IsCancelled = true;
        }
    }
}