using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 九宫格中央区域的填充方式（四角与四边永远按原始像素绘制，只有中央随尺寸变化）。
    /// </summary>
    public enum NineSliceCenterMode
    {
        /// <summary>拉伸填满中央（最省 draw call，适合纯色/渐变中央）。默认。</summary>
        Stretch,

        /// <summary>按 1:1 像素平铺（适合斜纹/网点/砖块），超出 <see cref="NineSliceDrawer.MaxTileRepetitions"/> 时降级为拉伸。</summary>
        Tile,

        /// <summary>不画中央（中空边框：只有四角+四边，适合窗框/对话框描边）。</summary>
        None,
    }

    /// <summary>
    /// 九宫格四边宽度（<b>源纹理像素</b>，不是目标像素）：四角按原尺寸绘制，四边单轴拉伸，中央按 <see cref="NineSliceCenterMode"/> 填充。
    /// <para>
    /// 构造时把负数钳到 0（<b>不抛</b>）：这些值可由资产/脚本给出，脏数据不该炸渲染线程。
    /// </para>
    /// </summary>
    public readonly struct NineSliceBorder : IEquatable<NineSliceBorder>
    {
        /// <summary>四边都为 0（= 不启用九宫格）。</summary>
        public static readonly NineSliceBorder Zero = new(0, 0, 0, 0);

        public NineSliceBorder(int left, int top, int right, int bottom)
        {
            Left = Math.Max(0, left);
            Top = Math.Max(0, top);
            Right = Math.Max(0, right);
            Bottom = Math.Max(0, bottom);
        }

        /// <summary>四边相同宽度（做圆角边框最常用）。</summary>
        public static NineSliceBorder Uniform(int all) => new(all, all, all, all);

        public int Left { get; }
        public int Top { get; }
        public int Right { get; }
        public int Bottom { get; }

        /// <summary>四边是否全为 0。</summary>
        public bool IsZero => Left == 0 && Top == 0 && Right == 0 && Bottom == 0;

        /// <summary>水平边合计（左+右）。</summary>
        public int Horizontal => Left + Right;

        /// <summary>垂直边合计（上+下）。</summary>
        public int Vertical => Top + Bottom;

        /// <summary>解析 <c>"l,t,r,b"</c>（GUI 属性表/配置用）；空串 = <see cref="Zero"/>。</summary>
        public static bool TryParse(string? text, out NineSliceBorder border)
        {
            border = Zero;
            if (string.IsNullOrWhiteSpace(text)) return true;
            string[] parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4) return false;
            if (!int.TryParse(parts[0], out int l) || !int.TryParse(parts[1], out int t)
                || !int.TryParse(parts[2], out int r) || !int.TryParse(parts[3], out int b)) return false;
            border = new NineSliceBorder(l, t, r, b);
            return true;
        }

        /// <summary>格式化成 <c>"l,t,r,b"</c>（与 <see cref="TryParse"/> 互逆）。</summary>
        public override string ToString() => $"{Left},{Top},{Right},{Bottom}";

        public bool Equals(NineSliceBorder other)
            => Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;

        public override bool Equals(object? obj) => obj is NineSliceBorder other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Left, Top, Right, Bottom);

        public static bool operator ==(NineSliceBorder a, NineSliceBorder b) => a.Equals(b);
        public static bool operator !=(NineSliceBorder a, NineSliceBorder b) => !a.Equals(b);
    }

    /// <summary>
    /// <b>通用九宫格绘制器</b>（Sliced / 9-patch）：把一张图按四边切分，四角保持原像素、四边单轴拉伸、中央按模式填充。
    /// <para>
    /// <b>为什么是独立静态类</b>：Sprite、GUI 控件背景、（后续）画布图元都需要同一条几何规则。
    /// 这里只依赖 <see cref="SpriteBatch"/> 与 <see cref="Texture2D"/>，不引用任何 GUI / 场景类型 ——
    /// 于是三个消费方共享同一套"切片计算 + 降级判定"，不会各自实现一遍后画出不同结果。
    /// </para>
    /// <para>
    /// <b>坐标系</b>：<paramref name="source"/> 是纹理上的源矩形（可来自图集子区域），
    /// <see cref="NineSliceBorder"/> 用<b>源像素</b>度量，映射到目标时四角按 1:1 像素、四边只在一个轴上拉伸。
    /// </para>
    /// <para>
    /// <b>降级规则（永不抛、永不画破）</b>：目标比边框和还小 / 边框吃掉整个源区域 / Tile 分块超过上限
    /// ⇒ 整图拉伸到目标矩形。降级不是异常路径，是"图再小也要有像素"的兜底。
    /// </para>
    /// </summary>
    public static class NineSliceDrawer
    {
        /// <summary>Tile 模式单次绘制的分块上限（超过即降级为拉伸，防"一小块图铺满全屏"打出上千 draw call）。</summary>
        public const int MaxTileRepetitions = 64;

        /// <summary>九宫格切片的序号（行优先，与 <see cref="ComputeSlices"/> 写入顺序一致）。</summary>
        /// <summary>
        /// 目标小到"连压缩边框都放不下"的阈值（像素）：低于它直接降级整图拉伸（画出来也没意义）。
        /// </summary>
        private const int MinShrinkDest = 8;

        public static class Slice
        {
            public const int TopLeft = 0;
            public const int Top = 1;
            public const int TopRight = 2;
            public const int Left = 3;
            public const int Center = 4;
            public const int Right = 5;
            public const int BottomLeft = 6;
            public const int Bottom = 7;
            public const int BottomRight = 8;
        }

        /// <summary>
        /// 计算 9 个<b>目标</b>矩形（行优先）：左上/上/右上/左/中/右/左下/下/右下。
        /// <para>
        /// <b>纯函数</b>：不碰 GPU、不抛异常，9 块<b>恰好铺满</b> <paramref name="dest"/>（无重叠、无缝隙）。
        /// 目标比边框和小时按剩余空间裁剪（先保左/上，再保右/下），中央宽高可能为 0。
        /// </para>
        /// </summary>
        /// <param name="dest">目标矩形。</param>
        /// <param name="border">四边宽度（源像素）。</param>
        /// <param name="nine">接收 9 个矩形的缓冲（长度须 ≥ 9）。</param>
        public static void ComputeSlices(Rectangle dest, NineSliceBorder border, Span<Rectangle> nine)
        {
            if (nine.Length < 9)
                throw new ArgumentException("九宫格需要至少 9 个矩形槽位", nameof(nine));

            int w = Math.Max(0, dest.Width);
            int h = Math.Max(0, dest.Height);
            int l = Math.Min(border.Left, w);
            int r = Math.Min(border.Right, w - l);
            int t = Math.Min(border.Top, h);
            int b = Math.Min(border.Bottom, h - t);
            int cw = w - l - r;   // 中央宽（可能为 0）
            int ch = h - t - b;

            int x0 = dest.X, y0 = dest.Y;
            int x1 = x0 + l, y1 = y0 + t;
            int x2 = x1 + cw, y2 = y1 + ch;
            int x3 = x2 + r, y3 = y2 + b;

            nine[Slice.TopLeft] = new Rectangle(x0, y0, l, t);
            nine[Slice.Top] = new Rectangle(x1, y0, cw, t);
            nine[Slice.TopRight] = new Rectangle(x2, y0, r, t);
            nine[Slice.Left] = new Rectangle(x0, y1, l, ch);
            nine[Slice.Center] = new Rectangle(x1, y1, cw, ch);
            nine[Slice.Right] = new Rectangle(x2, y1, r, ch);
            nine[Slice.BottomLeft] = new Rectangle(x0, y2, l, b);
            nine[Slice.Bottom] = new Rectangle(x1, y2, cw, b);
            nine[Slice.BottomRight] = new Rectangle(x2, y2, r, b);
            _ = x3; _ = y3;   // 右/下边恰好落在 dest 边界上（推导用，不单独使用）
        }

        /// <summary>
        /// 计算 9 个<b>源</b>矩形（与 <see cref="ComputeSlices"/> 一一对应），用于从图集子区域取图。
        /// </summary>
        /// <param name="source">纹理上的源矩形。</param>
        /// <param name="border">四边宽度（源像素）。</param>
        /// <param name="nine">接收 9 个矩形的缓冲（长度须 ≥ 9）。</param>
        public static void ComputeSourceSlices(Rectangle source, NineSliceBorder border, Span<Rectangle> nine)
        {
            if (nine.Length < 9)
                throw new ArgumentException("九宫格需要至少 9 个矩形槽位", nameof(nine));

            int w = Math.Max(0, source.Width);
            int h = Math.Max(0, source.Height);
            int l = Math.Min(border.Left, w);
            int r = Math.Min(border.Right, w - l);
            int t = Math.Min(border.Top, h);
            int b = Math.Min(border.Bottom, h - t);
            int cw = w - l - r;
            int ch = h - t - b;

            int x0 = source.X, y0 = source.Y;
            int x1 = x0 + l, y1 = y0 + t;
            int x2 = x1 + cw, y2 = y1 + ch;

            nine[Slice.TopLeft] = new Rectangle(x0, y0, l, t);
            nine[Slice.Top] = new Rectangle(x1, y0, cw, t);
            nine[Slice.TopRight] = new Rectangle(x2, y0, r, t);
            nine[Slice.Left] = new Rectangle(x0, y1, l, ch);
            nine[Slice.Center] = new Rectangle(x1, y1, cw, ch);
            nine[Slice.Right] = new Rectangle(x2, y1, r, ch);
            nine[Slice.BottomLeft] = new Rectangle(x0, y2, l, b);
            nine[Slice.Bottom] = new Rectangle(x1, y2, cw, b);
            nine[Slice.BottomRight] = new Rectangle(x2, y2, r, b);
        }

        /// <summary>
        /// 计算 Tile 模式中央的分块数（列/行）；中央或源中央为空、或分块数超过上限时返回 false。
        /// </summary>
        /// <param name="dest">目标矩形。</param>
        /// <param name="source">源矩形。</param>
        /// <param name="border">四边宽度（源像素）。</param>
        /// <param name="columns">中央横向分块数。</param>
        /// <param name="rows">中央纵向分块数。</param>
        /// <returns>是否可用 Tile 模式（未超上限）。</returns>
        public static bool TryComputeTileRepetitions(Rectangle dest, Rectangle source, NineSliceBorder border,
            out int columns, out int rows)
        {
            columns = 0;
            rows = 0;
            int cw = dest.Width - border.Horizontal;
            int ch = dest.Height - border.Vertical;
            int tw = source.Width - border.Horizontal;
            int th = source.Height - border.Vertical;
            if (cw <= 0 || ch <= 0 || tw <= 0 || th <= 0) return false;

            columns = (cw + tw - 1) / tw;
            rows = (ch + th - 1) / th;
            return (long)columns * rows <= MaxTileRepetitions;
        }

        /// <summary>
        /// 判定这套参数能否走九宫格；false 时调用方应整图拉伸（<b>不抛异常</b>）。
        /// </summary>
        /// <param name="dest">目标矩形。</param>
        /// <param name="source">源矩形。</param>
        /// <param name="border">四边宽度。</param>
        /// <param name="mode">中央模式。</param>
        /// <param name="reason">不能走九宫格的原因（可诊断/可断言；成功时为空串）。</param>
        /// <returns>是否可以按九宫格绘制。</returns>
        public static bool Validate(Rectangle dest, Rectangle source, NineSliceBorder border,
            NineSliceCenterMode mode, out string reason)
        {
            reason = string.Empty;
            if (dest.Width <= 0 || dest.Height <= 0) { reason = "目标区域为空"; return false; }
            if (source.Width <= 0 || source.Height <= 0) { reason = "源区域为空"; return false; }
            if (border.IsZero) { reason = "边框全为 0（应整图拉伸）"; return false; }
            if (border.Horizontal >= source.Width || border.Vertical >= source.Height)
            {
                reason = $"边框吃掉整个源区域（源 {source.Width}×{source.Height}，边 {border.Horizontal}×{border.Vertical}）";
                return false;
            }
            if (dest.Width < border.Horizontal || dest.Height < border.Vertical)
            {
                reason = $"目标小于边框和（目标 {dest.Width}×{dest.Height}，边 {border.Horizontal}×{border.Vertical}）";
                return false;
            }
            if (mode == NineSliceCenterMode.Tile
                && !TryComputeTileRepetitions(dest, source, border, out _, out _))
            {
                reason = $"Tile 分块超过上限 {MaxTileRepetitions} 或中央为空";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 绘制九宫格。<b>必须在已 Begin 的 SpriteBatch 内调用</b>（本方法不 Begin/End）。
        /// <para>参数非法时降级为整图拉伸并返回 false（永不抛）。</para>
        /// </summary>
        /// <param name="batch">已开启的批次。</param>
        /// <param name="texture">纹理。</param>
        /// <param name="dest">目标矩形（屏幕/世界坐标，取决于批次的变换矩阵）。</param>
        /// <param name="border">四边宽度（源像素）。</param>
        /// <param name="color">着色（会与纹理相乘）。</param>
        /// <param name="center">中央填充方式。</param>
        /// <param name="source">源矩形（null = 整张纹理；图集子区域请显式给）。</param>
        /// <param name="depth">层深（SpriteSortMode 需要时生效）。</param>
        /// <returns>true = 按九宫格绘制；false = 已降级为整图拉伸。</returns>
        public static bool Draw(SpriteBatch batch, Texture2D texture, Rectangle dest, NineSliceBorder border,
            Color color, NineSliceCenterMode center = NineSliceCenterMode.Stretch,
            Rectangle? source = null, float depth = 0f)
        {
            if (batch == null || texture == null) return false;
            Rectangle src = source ?? new Rectangle(0, 0, texture.Width, texture.Height);

            // ★ 目标比边框和还小时，**按比例压缩"目标侧"边框**（CSS border-image 的做法），
            //   而不是整图拉伸 —— 否则按钮高 40px、边框 131/114 时会被拉成一整张糊掉
            //   （实测：九宫格"边框被拉得很长"就是这个降级干的）。
            //   源切片仍按原始边框切（不偷换采样区域），只有目标侧的边框宽度被压缩。
            NineSliceBorder dstBorder = border;
            if (dest.Width < border.Horizontal || dest.Height < border.Vertical)
            {
                if (dest.Width >= MinShrinkDest && dest.Height >= MinShrinkDest)
                {
                    float sx = (dest.Width - 1f) / MathF.Max(1f, border.Horizontal);
                    float sy = (dest.Height - 1f) / MathF.Max(1f, border.Vertical);
                    float scale = Math.Clamp(MathF.Min(sx, sy), 0.05f, 1f);
                    dstBorder = new NineSliceBorder(
                        (int)MathF.Floor(border.Left * scale), (int)MathF.Floor(border.Top * scale),
                        (int)MathF.Floor(border.Right * scale), (int)MathF.Floor(border.Bottom * scale));
                }
            }

            if (!Validate(dest, src, dstBorder, center, out _))
            {
                if (dest.Width > 0 && dest.Height > 0)
                    batch.Draw(texture, dest, src, color, 0f, Vector2.Zero, SpriteEffects.None, depth);
                return false;
            }

            Span<Rectangle> dst = stackalloc Rectangle[9];
            Span<Rectangle> srcRects = stackalloc Rectangle[9];
            ComputeSlices(dest, dstBorder, dst);
            ComputeSourceSlices(src, border, srcRects);

            // 四角 + 四边（中央单独处理）
            for (int i = 0; i < 9; i++)
            {
                if (i == Slice.Center) continue;
                if (dst[i].Width <= 0 || dst[i].Height <= 0) continue;
                batch.Draw(texture, dst[i], srcRects[i], color, 0f, Vector2.Zero, SpriteEffects.None, depth);
            }

            switch (center)
            {
                case NineSliceCenterMode.None:
                    break;

                case NineSliceCenterMode.Stretch:
                    if (dst[Slice.Center].Width > 0 && dst[Slice.Center].Height > 0)
                        batch.Draw(texture, dst[Slice.Center], srcRects[Slice.Center], color,
                            0f, Vector2.Zero, SpriteEffects.None, depth);
                    break;

                case NineSliceCenterMode.Tile:
                    DrawTiledCenter(batch, texture, dst[Slice.Center], srcRects[Slice.Center], color, depth);
                    break;
            }

            return true;
        }

        /// <summary>
        /// 中央平铺：按源中央 1:1 铺满目标中央，<b>最后一行/列裁源矩形</b>（不会溢到目标区域外）。
        /// </summary>
        private static void DrawTiledCenter(SpriteBatch batch, Texture2D texture, Rectangle centerDest,
            Rectangle centerSrc, Color color, float depth)
        {
            if (centerDest.Width <= 0 || centerDest.Height <= 0) return;
            if (centerSrc.Width <= 0 || centerSrc.Height <= 0) return;

            int cols = (centerDest.Width + centerSrc.Width - 1) / centerSrc.Width;
            int rows = (centerDest.Height + centerSrc.Height - 1) / centerSrc.Height;
            if ((long)cols * rows > MaxTileRepetitions) return;   // 理论不可达（Validate 已挡），防御

            for (int row = 0; row < rows; row++)
            {
                int y = centerDest.Y + row * centerSrc.Height;
                int h = Math.Min(centerSrc.Height, centerDest.Bottom - y);
                if (h <= 0) break;
                for (int col = 0; col < cols; col++)
                {
                    int x = centerDest.X + col * centerSrc.Width;
                    int w = Math.Min(centerSrc.Width, centerDest.Right - x);
                    if (w <= 0) break;
                    batch.Draw(texture,
                        new Rectangle(x, y, w, h),
                        new Rectangle(centerSrc.X, centerSrc.Y, w, h),
                        color, 0f, Vector2.Zero, SpriteEffects.None, depth);
                }
            }
        }
    }
}
