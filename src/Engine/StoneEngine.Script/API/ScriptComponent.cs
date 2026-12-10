using System.Collections.Generic;
using System.Text.Json;
using StoneEngine.Components;
using StoneEngine.Core;

namespace StoneEngine.Script.API
{
    /// <summary>
    /// 脚本挂载配置组件（编辑器可序列化、可添加到任意节点）：
    /// 保存所要绑定脚本的类全名（<see cref="ScriptTypeFullName"/>）与 [ScriptField] 字段值
    /// （<see cref="ScriptFieldValues"/>，场景 JSON 里落在 Properties["ScriptFields"]），自身不执行脚本逻辑。
    /// 运行时/Play 场景由 <see cref="SceneAssets.SceneScriptBinder"/> 在场景构建后统一调用
    /// <c>Scripts.AttachBehaviour</c> 创建行为桥并把字段值回填到脚本实例（编辑视口不绑定 → 编辑模式只存配置不运行）。
    /// </summary>
    public sealed class ScriptComponent : Component, IUniversalComponent
    {
        /// <summary>要绑定的 <see cref="ScriptBehaviour"/> 派生类全名（如 "GameScripts.PlayerBehaviour"）；空表示未选择。</summary>
        [SceneProperty(Category = "Script", Label = "脚本", AssetType = ScenePropertyAssetType.Script)]
        public string ScriptTypeFullName { get; set; } = "";

        /// <summary>
        /// 场景构建期回填的 [ScriptField] 字段值（字段名 → 已序列化的 JSON 值）；
        /// 由 SceneBuilder 从 Properties["ScriptFields"] 写入，Play 场景绑定脚本后由 SceneScriptBinder 应用到实例。
        /// </summary>
        public IDictionary<string, JsonElement?>? ScriptFieldValues { get; set; }
    }
}