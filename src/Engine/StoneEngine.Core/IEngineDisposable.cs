namespace StoneEngine.Core
{
    /// <summary>
    /// <b>引擎内部释放面</b>：组件/节点/场景/节点树的销毁只能由引擎的移除链触发。
    /// <para>
    /// 可见性即约束：internal ⇒ 脚本与模板游戏编译期看不到（CS0246/CS0122），
    /// 也就无法 <c>using</c> 或直接 <c>Dispose()</c> 一个仍挂在场景里的节点
    /// —— 那会跳过从父节点摘除、内容卸载、事件退订等收尾步骤，留下悬空引用。
    /// </para>
    /// <para>
    /// <b>用户侧正确做法</b>：用引擎 API 控制生命周期 ——
    /// <c>SceneManager.AddScene/RemoveScene</c>、<c>Scene.Nodes.Remove(node)</c>、
    /// <c>Node.RemoveComponent(comp)</c>、<c>component.Enabled = false</c>。
    /// </para>
    /// </summary>
    internal interface IEngineDisposable
    {
        /// <summary>释放（引擎内部专用，须由移除链调用）。</summary>
        void Dispose();
    }
}
