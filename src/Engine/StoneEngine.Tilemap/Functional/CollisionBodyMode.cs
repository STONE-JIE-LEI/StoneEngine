namespace StoneEngine.Tilemap.Functional;

/// <summary>瓦片碰撞体生成模式。</summary>
public enum CollisionBodyMode
{
    /// <summary>每个非空瓦片生成一个独立静态刚体。简单但大地图刚体数多。</summary>
    Simple,

    /// <summary>按行扫描合并连续非空瓦片为长条刚体。大幅减少刚体数（推荐默认）。</summary>
    Merged,

    /// <summary>
    /// <b>按连通区域合并成大多边形</b>（默认）：把参与碰撞的实心瓦片按"隔空不相邻"切成若干区域，
    /// 每个区域生成<b>一个</b>闭环链刚体（凹形精确表达）。
    /// <para>
    /// 与 <see cref="Merged"/> 的差异：Merged 只能<b>单行</b>内合并（长条），Union <b>跨行</b>合并到
    /// "整片区域一个多边形" ⇒ 刚体数更少，且轮廓是连续折线（不会被长条之间的缝切成锯齿）。
    /// 实测：随机 16×12 图案下 Merged 约 90+ 个长条，Union 仅 18 个环。
    /// </para>
    /// <para>
    /// 顶点数随区域周长增长（实测 78 顶点的区域链一切正常；Aether 链形状无顶点数上限）。
    /// 剖面瓦片（斜坡/半砖/平台/自定义）不参与合并，仍逐格独立。
    /// </para>
    /// </summary>
    Union,
}
