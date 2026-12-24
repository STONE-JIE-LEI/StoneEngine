using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 附件运行时基类（P2-A：region / mesh 联合）。世界顶点由各子类按当前骨骼世界矩阵计算（skeleton 空间）。
    /// </summary>
    public abstract class Attachment
    {
        /// <summary>附件 key（skin 中该 slot 下的名字）。</summary>
        public abstract string Name { get; }
        /// <summary>图集区域名（用于定位页/UV）。</summary>
        public abstract string Path { get; }
        public abstract Color Color { get; }
        /// <summary>名义宽度（region=未缩放尺寸；mesh=可选 width，缺省 0）。</summary>
        public virtual float Width => 0f;
        /// <summary>名义高度（region=未缩放尺寸；mesh=可选 height，缺省 0）。</summary>
        public virtual float Height => 0f;
    }
}
