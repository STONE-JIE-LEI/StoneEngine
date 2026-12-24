namespace StoneEngine.Skeletal
{
    /// <summary>骨骼图集纹理采样过滤方式（P0 仅声明字段值，渲染接入在 P1 落地）。</summary>
    public enum SkeletalFilter
    {
        /// <summary>继承图集 / 资产设置（默认）。</summary>
        Inherit = 0,
        /// <summary>强制点采样（PointClamp）。</summary>
        Point = 1,
        /// <summary>强制线性采样（LinearClamp）。</summary>
        Linear = 2,
    }
}
