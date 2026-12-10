using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Nodes;
using StoneEngine.Script;
using StoneEngine.Script.API;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 按 <c>ScriptComponent.ScriptTypeFullName</c> 做脚本绑定：遍历场景节点，为每个带
    /// <see cref="ScriptComponent"/> 的节点调用 <see cref="Scripts.AttachBehaviour"/> 创建行为桥，
    /// 并把组件缓存的 [ScriptField] 字段值（<see cref="ScriptComponent.ScriptFieldValues"/>）回填到脚本实例。
    /// 仅由运行/Play 场景（<see cref="SceneAssetScene"/>）构建后调用 —— 编辑视口（EditorScene）
    /// 不调用，从而结构性保证「脚本只在运行模式激活，编辑模式仅保留配置」。脚本系统未就绪 /
    /// 类型不存在时只记告警，不抛异常。
    /// </summary>
    public static class SceneScriptBinder
    {
        /// <summary>绑定场景内全部 ScriptComponent 到对应脚本类并回填字段值（调用方保证每节点只绑定一次）。</summary>
        public static void Bind(EngineGame game, Scene scene, List<string>? warnings = null)
        {
            if (game == null || scene == null || !Scripts.IsInitialized) return;

            // 先快照节点列表：AttachBehaviour 会向节点 AddComponent（挂行为桥），
            // 期间若保持惰性枚举，场景节点集合被修改 → "Collection was modified" 异常（播放失败根因）
            foreach (var node in Scene.EnumerateAllNodesRecursive(scene).ToList())
            {
                // 组件同样先快照：AttachBehaviour 会向 node.Components.Add(桥)，惰性 GetAll 枚举会被打断
                foreach (var sc in node.Components.GetAll<ScriptComponent>().ToList())
                {
                    string? typeName = sc.ScriptTypeFullName;
                    if (string.IsNullOrEmpty(typeName)) continue;
                    try
                    {
                        if (!Scripts.AttachBehaviour(typeName, node))
                        {
                            warnings?.Add($"[SceneAssets] 节点「{node.Name}」脚本《{typeName}》绑定失败（类型不存在或未派生 ScriptBehaviour）");
                            continue;
                        }
                        ApplyFieldValues(sc, typeName, node, warnings);
                    }
                    catch (Exception ex)
                    {
                        warnings?.Add($"[SceneAssets] 节点「{node.Name}」脚本《{typeName}》绑定异常：{ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
        }

        /// <summary>把 ScriptComponent 缓存的 [ScriptField] 值回填到刚创建的脚本实例（按字段名+类型，缺字段/类型不匹配只跳过）。</summary>
        private static void ApplyFieldValues(ScriptComponent sc, string typeName, Node node, List<string>? warnings)
        {
            if (sc.ScriptFieldValues == null || sc.ScriptFieldValues.Count == 0) return;
            if (!Scripts.TryGetBehaviour(typeName, node, out var instance) || instance == null) return;

            var fields = ScriptFieldReflection.GetFields(instance.GetType())
                .ToDictionary(f => f.Name, StringComparer.Ordinal);
            foreach (var (name, element) in sc.ScriptFieldValues)
            {
                if (!fields.TryGetValue(name, out var field) || element == null) continue;
                try
                {
                    field.SetValue(instance, SceneAssetSerializer.ValueToClr(element, field.FieldType));
                }
                catch (Exception ex)
                {
                    warnings?.Add($"[SceneAssets] 脚本《{typeName}》字段《{name}》回填失败：{ex.GetType().Name}: {ex.Message}");
                }
            }
        }
    }
}