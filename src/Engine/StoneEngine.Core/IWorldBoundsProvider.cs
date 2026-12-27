namespace StoneEngine.Core
{
    /// <summary>
    /// <b>本地空间拾取包围盒提供者</b>：让"没有 Sprite 的节点"（最典型的是 <c>TileMap</c>）也能被编辑器视口
    /// 正确拾取与框选。
    /// <para>
    /// 背景：编辑器的视口拾取（<c>ScenePicker</c>）原本只有两条判据 —— ① 有 <c>Sprite</c> 就用 Sprite 的世界矩形；
    /// ② 否则用"到 Transform 世界坐标的距离 ≤ 10 屏幕像素"。于是 TileMap 这类<b>没有 Sprite、但视觉上占一大片</b>
    /// 的节点，必须精确点中节点原点附近才能选中（实测用户直接反馈"选中困难"）。
    /// </para>
    /// <para>
    /// ⚠ <b>返回的是"节点本地空间"包围盒</b>（<b>不含</b>节点自身的世界位置/旋转/缩放/父级变换；但<b>含</b>组件自身的
    /// 局部偏移，例如 <c>TileMapRenderer.Position</c>、图层偏移、居中参考）—— 调用方负责按节点的完整世界变换
    /// （位置 + 旋转 + 缩放 + 父级；即 <c>Transform.GetWorldMatrix()</c>）变换四角后取世界 AABB，拾取逆变换回本地点做精筛。
    /// 这样定义才能与 <c>Sprite</c> 的既有判据（本地尺寸 × 世界缩放 → 旋转后 AABB）保持同一套语义。
    /// </para>
    /// <para>无有效范围时返回 <see cref="RectangleF.Empty"/>，调用方据此回退到原点距离判据。</para>
    /// </summary>
    public interface IWorldBoundsProvider
    {
        /// <summary>节点本地空间的包围盒（左上角 + 尺寸，单位：像素）。</summary>
        RectangleF GetLocalPickBounds();

        /// <summary>
        /// <b>本地点是否真的可拾取</b>（默认 = 落在包围盒内）。
        /// <para>
        /// 为什么需要它：<c>TileMap</c> 的包围盒是"整张网格"，而地图里常有成片<b>置空</b>区域 ——
        /// 点空白却选中了瓦片地图节点，不符合常理。TileMap 覆写本方法，按"该格是否真有瓦片"判定，
        /// 于是工作区域 = 实际摆了瓦片的区域（空心处也不吃点击）。
        /// </para>
        /// </summary>
        /// <param name="localPoint">节点本地空间坐标（调用方已按节点世界矩阵的逆变换换算，含旋转/缩放）。</param>
        /// <summary>
        /// <b>节点"内容"的本地空间轮廓</b>（默认 = <see cref="GetLocalPickBounds"/>）。
        /// <para>
        /// 用途：选中框/Gizmo 要贴合节点<b>实际内容</b>而不是名义网格 —— <c>TileMap</c> 是功能性特殊节点，
        /// 整张网格里常有成片空白，框住整格会让人以为"它有那么大"。TileMap 覆写为"非空瓦片的并集矩形"。
        /// </para>
        /// </summary>
        RectangleF GetLocalContentBounds() => GetLocalPickBounds();
        bool ContainsLocalPoint(Microsoft.Xna.Framework.Vector2 localPoint)
        {
            var bounds = GetLocalPickBounds();
            return !bounds.IsEmpty && bounds.Contains(localPoint.X, localPoint.Y);
        }
    }
}
