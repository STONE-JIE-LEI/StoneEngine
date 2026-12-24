using System;

namespace StoneEngine.Script
{
    /// <summary>
    /// 标注 <see cref="API.ScriptBehaviour"/> 的 public 字段为「检查器可编辑 + 随场景序列化」字段。
    /// 检查器按字段类型绘制编辑控件，值经 <see cref="API.ScriptComponent"/> 的 ScriptFields 载体
    /// 存入场景 JSON，Play 场景构建时由 SceneScriptBinder 在脚本实例创建后回填。
    /// 字段类型须为 <see cref="Core.ScenePropertyReflection.IsSupportedScenePropertyType"/> 受支持类型。
    /// <para>在全局脚本（<see cref="API.Script"/> 派生且非 ScriptBehaviour）上标注时，不进场景序列化，
    /// 但同样会被 GUI 数据绑定源（<c>ScriptFieldReflection.GetFields</c>）枚举与读取。</para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class ScriptFieldAttribute : Attribute
    {
    }
}