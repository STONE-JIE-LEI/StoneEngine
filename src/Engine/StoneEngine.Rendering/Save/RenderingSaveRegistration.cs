using StoneEngine.Core;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Save
{
    /// <summary>
    /// Rendering 模块的存档参与者清单。
    /// <para>
    /// <b>分层说明</b>：Rendering 属于 L2，不能反向引用 <c>StoneEngine.Save</c>（L3）。
    /// 故此入口只负责<b>产出参与者实例</b>，实际登记由上层（<c>SaveSystemInitializer</c>）完成：
    /// <code>foreach (var p in RenderingSaveRegistration.CreateParticipants())
    ///     registry.Register(p);</code>
    /// </para>
    /// </summary>
    public static class RenderingSaveRegistration
    {
        /// <summary>创建本模块全部参与者实例（每次调用返回新实例；参与者本身无状态，可安全单例化）。</summary>
        /// <returns>参与者序列。</returns>
        public static IEnumerable<ISaveParticipant> CreateParticipants()
        {
            yield return new SpriteSaveParticipant();
            yield return new TextSaveParticipant();
            // 注：画布（Canvas）已从组件改为 CanvasNode 绑定的绘制表面 —— 它不是组件，
            //     不参与运行时二进制快照；其可编辑配置（画布空间 / 烘焙尺寸 / 图层 / 排序 / 可见）
            //     是节点自身的 [SceneProperty]，随 .scene.json 的 node.properties 持久化。
            yield return new PointLightSaveParticipant();
            yield return new SpotLightSaveParticipant();
            yield return new TextureLightSaveParticipant();
            yield return new DirectionalLightSaveParticipant();
            yield return new Camera2DSaveParticipant();
        }
    }
}
