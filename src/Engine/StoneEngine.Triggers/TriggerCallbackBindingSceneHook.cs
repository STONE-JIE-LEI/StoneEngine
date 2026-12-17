using System.Runtime.CompilerServices;
using StoneEngine.Nodes;
using StoneEngine.SceneAssets;
using StoneEngine.Triggers;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// Triggers 模块的装配期自注册（task-7 解耦）：
    /// 旧实现由 <see cref="SceneBuilder.BuildNode"/> 直接调用 <see cref="TriggerCallbackBinding.Attach"/>；
    /// SceneAssets 不再引用 Triggers 后，改由本模块在程序集加载时订阅
    /// <see cref="SceneBuilder.NodeBuilt"/>，对每个构建出的节点挂接 Trigger 回调桥。
    /// <para>
    /// 这样既保住了「直接调用 SceneBuilder.BuildNode 的宿主/自检（如 ConsoleVerify）」的旧行为，
    /// 也覆盖编辑态 EditorScene；运行期 Player/Editor Play 另有 Triggers 模块的
    /// <c>IEngineModule.OnSceneInitialized → TriggerCallbackBinding.Bind</c> 兜底（Attach 幂等）。
    /// </para>
    /// </summary>
    internal static class TriggerCallbackBindingSceneHook
    {
        [ModuleInitializer]
        internal static void Install()
        {
            SceneBuilder.NodeBuilt -= OnNodeBuilt;
            SceneBuilder.NodeBuilt += OnNodeBuilt;
        }

        private static void OnNodeBuilt(Node node)
        {
            if (node == null) return;
            Trigger? trigger = node.GetComponent<Trigger>();
            if (trigger != null) TriggerCallbackBinding.Attach(trigger);
        }
    }
}
