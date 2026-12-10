using System;
using System.Collections.Generic;
using System.Text.Json;

namespace StoneEngine.Runtime
{
    /// <summary>
    /// 工程级引擎运行配置。
    /// <para>
    /// 按 EngineGame 组件类型保存 <c>[SceneProperty]</c> 属性快照；编辑器“引擎设置”面板读写它，
    /// F5 构建写入 <c>game.json</c>，独立 Player 在场景构建前应用。
    /// 配置是“运行配置”，不会在编辑器编辑态直接修改 EngineGame 组件。
    /// </para>
    /// </summary>
    public sealed class EngineSettings
    {
        /// <summary>配置格式版本；未知字段由读取方忽略。</summary>
        public int Version { get; set; } = 1;

        /// <summary>
        /// 组件稳定键 → 属性名 → JSON 值。
        /// 组件键通常是类型全名；同类型多实例时追加 <c>#1</c>、<c>#2</c>。
        /// </summary>
        public Dictionary<string, Dictionary<string, JsonElement?>> Components { get; set; }
            = new(StringComparer.Ordinal);

        /// <summary>深拷贝（字典与 JsonElement 都复制，工程切换时不共享引用）。</summary>
        public EngineSettings Clone()
        {
            var clone = new EngineSettings { Version = Version };
            foreach (var (key, properties) in Components)
            {
                var copy = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
                foreach (var (name, value) in properties)
                    copy[name] = value;
                clone.Components[key] = copy;
            }
            return clone;
        }
    }
}
