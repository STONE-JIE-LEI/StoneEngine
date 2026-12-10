using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>通用图文档</b>：节点 + 连线 + 宿主域载荷。
    /// <para>
    /// 序列化为<b>手写 JSON</b>（首行 <c>version</c>、camelCase、缺省字段不写）——与 <c>.anim</c> 同一套约定，
    /// 好处是旧档字节稳定、后续版本可宽容读取（缺字段用默认值）。
    /// 通用层只负责<b>图结构 + 布局 + payload 原样存取</b>，不解释 payload 的语义。
    /// </para>
    /// </summary>
    public sealed class GraphDocument
    {
        /// <summary>当前格式版本（加载时高于此值会给出告警）。</summary>
        public const int CurrentVersion = 1;

        /// <summary>节点集合（顺序 = 绘制顺序，后加入者在上层）。</summary>
        public List<GraphNode> Nodes { get; } = new();

        /// <summary>连线集合。</summary>
        public List<GraphEdge> Edges { get; } = new();

        /// <summary>宿主域载荷（JSON 文本；通用层原样存取）。</summary>
        public string DomainPayload { get; set; } = string.Empty;

        /// <summary>按 Id 查找节点；不存在返回 null。</summary>
        public GraphNode? FindNode(string? id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < Nodes.Count; i++)
            {
                if (string.Equals(Nodes[i].Id, id, StringComparison.Ordinal)) return Nodes[i];
            }
            return null;
        }

        /// <summary>按端点查找连线；不存在返回 null。</summary>
        public GraphEdge? FindEdge(string fromNode, int fromPort, string toNode, int toPort)
        {
            for (int i = 0; i < Edges.Count; i++)
            {
                var e = Edges[i];
                if (e.FromNode == fromNode && e.FromPort == fromPort
                    && e.ToNode == toNode && e.ToPort == toPort)
                    return e;
            }
            return null;
        }

        /// <summary>移除节点及其全部相连的连线。</summary>
        public void RemoveNode(string id)
        {
            Nodes.RemoveAll(n => string.Equals(n.Id, id, StringComparison.Ordinal));
            Edges.RemoveAll(e => string.Equals(e.FromNode, id, StringComparison.Ordinal)
                              || string.Equals(e.ToNode, id, StringComparison.Ordinal));
        }

        /// <summary>生成 JSON（缩进 2 空格；字符串经 STJ 转义，保证任何标题/载荷都安全）。</summary>
        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"version\": ").Append(CurrentVersion).Append(',');

            sb.Append("\n  \"nodes\": [");
            for (int i = 0; i < Nodes.Count; i++)
            {
                var n = Nodes[i];
                if (i > 0) sb.Append(',');
                sb.Append("\n    {");
                sb.Append("\"id\": ").Append(JsonString(n.Id));
                sb.Append(", \"kind\": ").Append(JsonString(n.Kind));
                sb.Append(", \"title\": ").Append(JsonString(n.Title));
                sb.Append(", \"x\": ").Append(Num(n.X));
                sb.Append(", \"y\": ").Append(Num(n.Y));
                if (MathF.Abs(n.Width - 168f) > 0.001f) sb.Append(", \"w\": ").Append(Num(n.Width));
                if (MathF.Abs(n.Height - 74f) > 0.001f) sb.Append(", \"h\": ").Append(Num(n.Height));
                if (!string.IsNullOrEmpty(n.Payload)) sb.Append(", \"payload\": ").Append(JsonString(n.Payload));
                sb.Append('}');
            }
            sb.Append(Nodes.Count > 0 ? "\n  ]," : "],");

            sb.Append("\n  \"edges\": [");
            for (int i = 0; i < Edges.Count; i++)
            {
                var e = Edges[i];
                if (i > 0) sb.Append(',');
                sb.Append("\n    {");
                sb.Append("\"from\": ").Append(JsonString(e.FromNode));
                if (e.FromPort != 0) sb.Append(", \"fromPort\": ").Append(e.FromPort);
                sb.Append(", \"to\": ").Append(JsonString(e.ToNode));
                if (e.ToPort != 0) sb.Append(", \"toPort\": ").Append(e.ToPort);
                if (!string.IsNullOrEmpty(e.Payload)) sb.Append(", \"payload\": ").Append(JsonString(e.Payload));
                sb.Append('}');
            }
            sb.Append(Edges.Count > 0 ? "\n  ]" : "]");

            if (!string.IsNullOrEmpty(DomainPayload))
                sb.Append(",\n  \"payload\": ").Append(JsonString(DomainPayload));

            sb.Append("\n}\n");
            return sb.ToString();
        }

        /// <summary>
        /// 从 JSON 加载（<b>宽容</b>：缺字段用默认值、非法项跳过并记入 <paramref name="warnings"/>，不抛异常）。
        /// </summary>
        public static GraphDocument LoadFromJson(string json, List<string>? warnings = null)
        {
            var doc = new GraphDocument();
            if (string.IsNullOrWhiteSpace(json)) return doc;

            JsonDocument parsed;
            try
            {
                parsed = JsonDocument.Parse(json);
            }
            catch (Exception ex)
            {
                warnings?.Add($"[Graph] JSON 解析失败（{ex.GetType().Name}: {ex.Message}）");
                return doc;
            }

            using (parsed)
            {
                var root = parsed.RootElement;

                if (root.TryGetProperty("version", out var ver)
                    && ver.TryGetInt32(out int version) && version > CurrentVersion)
                {
                    warnings?.Add($"[Graph] 文件版本 {version} 高于当前支持的 {CurrentVersion}（按当前规则尽力读取）");
                }

                if (root.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == JsonValueKind.Array)
                {
                    foreach (var n in nodes.EnumerateArray())
                    {
                        string id = GetString(n, "id");
                        if (string.IsNullOrEmpty(id))
                        {
                            warnings?.Add("[Graph] 节点缺少 id，已跳过");
                            continue;
                        }
                        if (doc.FindNode(id) != null)
                        {
                            warnings?.Add($"[Graph] 节点 id 重复（{id}），已跳过后者");
                            continue;
                        }
                        doc.Nodes.Add(new GraphNode
                        {
                            Id = id,
                            Kind = GetString(n, "kind", "node"),
                            Title = GetString(n, "title"),
                            X = GetFloat(n, "x"),
                            Y = GetFloat(n, "y"),
                            Width = GetFloat(n, "w", 168f),
                            Height = GetFloat(n, "h", 74f),
                            Payload = GetString(n, "payload"),
                        });
                    }
                }

                if (root.TryGetProperty("edges", out var edges) && edges.ValueKind == JsonValueKind.Array)
                {
                    foreach (var e in edges.EnumerateArray())
                    {
                        string from = GetString(e, "from");
                        string to = GetString(e, "to");
                        if (doc.FindNode(from) == null || doc.FindNode(to) == null)
                        {
                            warnings?.Add($"[Graph] 连线端点不存在（{from} -> {to}），已跳过");
                            continue;
                        }
                        var edge = new GraphEdge
                        {
                            FromNode = from,
                            FromPort = GetInt(e, "fromPort"),
                            ToNode = to,
                            ToPort = GetInt(e, "toPort"),
                            Payload = GetString(e, "payload"),
                        };
                        if (doc.FindEdge(edge.FromNode, edge.FromPort, edge.ToNode, edge.ToPort) != null)
                        {
                            warnings?.Add($"[Graph] 连线重复（{from} -> {to}），已跳过");
                            continue;
                        }
                        doc.Edges.Add(edge);
                    }
                }

                doc.DomainPayload = GetString(root, "payload");
            }
            return doc;
        }

        // —— 手写 JSON 的小工具（与 .anim 同一套：InvariantCulture + 字符串经 STJ 转义）——

        private static string Num(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private static string JsonString(string? s)
            => JsonSerializer.Serialize(s ?? string.Empty);

        private static string GetString(JsonElement e, string name, string fallback = "")
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? (v.GetString() ?? fallback)
                : fallback;

        private static float GetFloat(JsonElement e, string name, float fallback = 0f)
        {
            if (!e.TryGetProperty(name, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out float f)) return f;
            if (v.ValueKind == JsonValueKind.String
                && float.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                return parsed;
            return fallback;
        }

        private static int GetInt(JsonElement e, string name, int fallback = 0)
        {
            if (!e.TryGetProperty(name, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)) return i;
            return fallback;
        }
    }
}
