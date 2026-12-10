using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 场景文档导出器：把一棵已构建的场景节点树（Scene）反向写出为 <see cref="SceneDocument"/>。
    /// 供编辑器「保存场景」把内存编辑数据落盘为 .scene.json（与 SceneBuilder 互为逆操作）。
    /// </summary>
    public sealed class SceneDocumentExporter
    {
        private readonly SceneComponentRegistry _registry;

        public SceneDocumentExporter(SceneComponentRegistry registry)
        {
            _registry = registry ?? throw new System.ArgumentNullException(nameof(registry));
        }

        /// <summary>导出场景 → 文档；节点采用 <paramref name="nodePredicate"/> 过滤（默认全部）。</summary>
        public SceneDocument Export(Scene scene, System.Func<Node, bool>? nodePredicate = null)
        {
            nodePredicate ??= _ => true;
            var doc = new SceneDocument { Name = scene.Name ?? "Scene" };
            if (scene.ScreenClearColor is Color clear)
                doc.ClearColor = SceneAssetSerializer.ColorToHex(clear);
            foreach (var child in scene.Nodes.Root.Children)
            {
                if (nodePredicate(child)) doc.Root.Children.Add(ExportNode(child, nodePredicate));
            }
            return doc;
        }

        private SceneNodeData ExportNode(Node node, System.Func<Node, bool> predicate)
        {
            var data = new SceneNodeData
            {
                Name = node.Name ?? "Node",
                Guid = node.Guid,
                Enabled = node.Enabled,
                // ★ 节点类型必须导出：功能节点（CanvasNode / TileMap / GUIDesktop 等）靠 NodeType 重建，
                //   丢了就退化成普通 Node —— 其节点属性与专属行为一起消失。
                //   普通 Node 仍写 null（与文档约定"空 = 普通 Node"一致，避免噪声）。
                NodeType = node.GetType() == typeof(Node) ? null : node.GetType().FullName,
            };

            // ★ 节点自身的 [SceneProperty]（如 CanvasNode 的画布配置、TileMap.MapAssetName）：
            //   与组件属性同一套反射；不导出会让"画布空间 / 烘焙尺寸"这类作者期数据在导出后丢失。
            foreach (var info in ScenePropertyReflection.GetProperties(node.GetType())
                         .Where(p => p.CanReadEffective && p.CanWriteEffective))
            {
                var value = ScenePropertyReflection.GetValue(node, info);
                var json = SceneAssetSerializer.ValueToJson(value, info.PropertyType);
                if (json != null) data.Properties[info.Name] = json;
            }

            foreach (var component in node.Components)
            {
                var data2 = ExportComponent(component);
                if (data2 != null) data.Components.Add(data2);
            }

            foreach (var child in node.Children)
            {
                if (predicate(child)) data.Children.Add(ExportNode(child, predicate));
            }
            return data;
        }

        private SceneComponentData? ExportComponent(IComponent component)
        {
            string? typeKey = _registry.ResolveKey(component.GetType());
            if (typeKey == null) return null; // 未注册组件不导出（如派生/瞬态组件）
            var infos = ScenePropertyReflection.GetProperties(component.GetType());
            var data = new SceneComponentData { Type = typeKey };
            // ★ 用 CanReadEffective/CanWriteEffective：属性本身只读但带自定义 SetterMethod 的
//   （如光源 Illumination → SetIllumination）同样要导出，否则改了不落盘。
            foreach (var info in infos.Where(p => p.CanReadEffective && p.CanWriteEffective))
            {
                var value = ScenePropertyReflection.GetValue(component, info);
                var json = SceneAssetSerializer.ValueToJson(value, info.PropertyType);
                if (json != null) data.Properties[info.Name] = json;
            }
            return data;
        }
    }
}