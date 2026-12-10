namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 画布视口右键菜单的种类。
    /// <para>
    /// 两种语义完全不同，所以分成两个菜单而不是一个大杂烩：
    /// <b>图元菜单</b>作用在"已有图元"上（复制/删除/编组…）；
    /// <b>新建菜单</b>作用在"空白烘焙区"上（在这里造一个图元）。
    /// </para>
    /// </summary>
    public enum CanvasContextMenuKind
    {
        /// <summary>不弹菜单。</summary>
        None = 0,

        /// <summary>右键点在图元上：图元操作菜单。</summary>
        Shape,

        /// <summary>右键点在空白烘焙区：新建图元菜单（落点 = 鼠标位置）。</summary>
        Create,
    }
}
