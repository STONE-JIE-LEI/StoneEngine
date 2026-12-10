using System;
using System.Collections.Generic;
using StoneEngine.Editor.Commands;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary><b>新增节点</b>（Undo = 移除；域回调同步）。</summary>
    public sealed class AddGraphNodeCommand : IEditorCommand
    {
        private readonly GraphDocument _document;
        private readonly IGraphHost _host;
        private readonly GraphNode _node;

        public string Name => "新增节点";

        public AddGraphNodeCommand(GraphDocument document, IGraphHost host, GraphNode node)
        {
            _document = document;
            _host = host;
            _node = node;
        }

        public void Do()
        {
            if (_document.FindNode(_node.Id) != null) return;
            _document.Nodes.Add(_node);
            _host.OnNodeCreated(_document, _node);
        }

        public void Undo() => _document.RemoveNode(_node.Id);
    }

    /// <summary>
    /// <b>删除节点</b>（连同其相连的连线一并移除；Undo 时按快照恢复）。
    /// 快照式实现：无需域侧逐项重放，简单可靠。
    /// </summary>
    public sealed class RemoveGraphNodeCommand : IEditorCommand
    {
        private readonly GraphDocument _document;
        private readonly IGraphHost _host;
        private readonly GraphNode _node;
        private readonly List<GraphEdge> _detachedEdges = new();

        public string Name => "删除节点";

        public RemoveGraphNodeCommand(GraphDocument document, IGraphHost host, GraphNode node)
        {
            _document = document;
            _host = host;
            _node = node;
        }

        public void Do()
        {
            _detachedEdges.Clear();
            foreach (var e in _document.Edges)
            {
                if (ReferenceEquals(e, null)) continue;
                if (string.Equals(e.FromNode, _node.Id, StringComparison.Ordinal)
                    || string.Equals(e.ToNode, _node.Id, StringComparison.Ordinal))
                    _detachedEdges.Add(e);
            }
            _host.OnNodeDeleted(_document, _node);
            _document.RemoveNode(_node.Id);
        }

        public void Undo()
        {
            if (_document.FindNode(_node.Id) == null) _document.Nodes.Add(_node);
            foreach (var e in _detachedEdges)
            {
                if (_document.FindEdge(e.FromNode, e.FromPort, e.ToNode, e.ToPort) == null)
                    _document.Edges.Add(e);
            }
            _detachedEdges.Clear();
        }
    }

    /// <summary><b>新增连线</b>（Undo = 移除）。</summary>
    public sealed class AddGraphEdgeCommand : IEditorCommand
    {
        private readonly GraphDocument _document;
        private readonly IGraphHost _host;
        private readonly GraphEdge _edge;

        public string Name => "新增连线";

        public AddGraphEdgeCommand(GraphDocument document, IGraphHost host, GraphEdge edge)
        {
            _document = document;
            _host = host;
            _edge = edge;
        }

        public void Do()
        {
            if (_document.FindEdge(_edge.FromNode, _edge.FromPort, _edge.ToNode, _edge.ToPort) != null) return;
            _document.Edges.Add(_edge);
            _host.OnEdgeCreated(_document, _edge);
        }

        public void Undo()
        {
            _host.OnEdgeDeleted(_document, _edge);
            var existing = _document.FindEdge(_edge.FromNode, _edge.FromPort, _edge.ToNode, _edge.ToPort);
            if (existing != null) _document.Edges.Remove(existing);
        }
    }

    /// <summary><b>删除连线</b>（Undo = 重新加入）。</summary>
    public sealed class RemoveGraphEdgeCommand : IEditorCommand
    {
        private readonly GraphDocument _document;
        private readonly IGraphHost _host;
        private readonly GraphEdge _edge;

        public string Name => "删除连线";

        public RemoveGraphEdgeCommand(GraphDocument document, IGraphHost host, GraphEdge edge)
        {
            _document = document;
            _host = host;
            _edge = edge;
        }

        public void Do()
        {
            _host.OnEdgeDeleted(_document, _edge);
            var existing = _document.FindEdge(_edge.FromNode, _edge.FromPort, _edge.ToNode, _edge.ToPort);
            if (existing != null) _document.Edges.Remove(existing);
        }

        public void Undo()
        {
            if (_document.FindEdge(_edge.FromNode, _edge.FromPort, _edge.ToNode, _edge.ToPort) == null)
                _document.Edges.Add(_edge);
            _host.OnEdgeCreated(_document, _edge);
        }
    }

    /// <summary><b>移动节点</b>（批量：一次拖拽 = 一条命令）。</summary>
    public sealed class MoveGraphNodesCommand : IEditorCommand
    {
        private readonly List<(GraphNode Node, float FromX, float FromY, float ToX, float ToY)> _moves;

        public string Name => "移动节点";

        public MoveGraphNodesCommand(List<(GraphNode Node, float FromX, float FromY, float ToX, float ToY)> moves)
        {
            _moves = moves;
        }

        public void Do()
        {
            foreach (var (node, _, _, toX, toY) in _moves)
            {
                node.X = toX;
                node.Y = toY;
            }
        }

        public void Undo()
        {
            foreach (var (node, fromX, fromY, _, _) in _moves)
            {
                node.X = fromX;
                node.Y = fromY;
            }
        }
    }

    /// <summary><b>重命名节点</b>（域回调可同步引用，如过渡的 from/to）。</summary>
    public sealed class RenameGraphNodeCommand : IEditorCommand
    {
        private readonly GraphDocument _document;
        private readonly IGraphHost _host;
        private readonly GraphNode _node;
        private readonly string _oldTitle;
        private readonly string _newTitle;

        public string Name => "重命名节点";

        public RenameGraphNodeCommand(GraphDocument document, IGraphHost host, GraphNode node, string newTitle)
        {
            _document = document;
            _host = host;
            _node = node;
            _oldTitle = node.Title;
            _newTitle = newTitle;
        }

        public void Do()
        {
            _node.Title = _newTitle;
            _host.OnNodeRenamed(_document, _node, _oldTitle);
        }

        public void Undo()
        {
            _node.Title = _oldTitle;
            _host.OnNodeRenamed(_document, _node, _newTitle);
        }
    }
}
