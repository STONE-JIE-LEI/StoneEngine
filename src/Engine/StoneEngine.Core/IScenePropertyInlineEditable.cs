namespace StoneEngine.Core
{
    /// <summary>
    /// 标记接口：当该类型作为 <see cref="ScenePropertyAttribute"/> 序列（<c>List&lt;T&gt;</c>/<c>T[]</c>）的元素时，
    /// 允许检查器<b>内联展开</b>编辑其成员（每个元素一棵可折叠子树）。
    /// <para>
    /// 默认<b>不展开</b>：序列元素若是复杂对象，检查器只显示类型名（避免既有专用面板
    /// ——如粒子发射器的「编辑」入口——被通用内联 UI 取代）。需要通用内联编辑的数据类型
    /// 显式实现本接口即可，无需改检查器分支。
    /// </para>
    /// </summary>
    public interface IScenePropertyInlineEditable
    {
    }
}
