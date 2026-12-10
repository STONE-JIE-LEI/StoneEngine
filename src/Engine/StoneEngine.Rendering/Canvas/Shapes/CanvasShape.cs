using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>
    /// 可编辑画布图元的抽象基类：<b>既是绘制命令，也是可序列化的资产元素</b>。
    /// <para>
    /// 继承 <see cref="CanvasCommand"/> 的原因：图元与代码命令共用同一条 <see cref="CanvasCommand.Submit"/>
    /// 通路 —— 几何与绘制只写一遍，资产图元与运行时命令不会出现"两套椭圆"。
    /// </para>
    /// <para>
    /// <b>坐标语义</b>：一律为<b>画布局部空间的绝对坐标</b>，不引入每图元变换矩阵。
    /// 移动 = 平移控制点；缩放 = 改 Rect / 半径；命中测试直接算。这让"整份快照"式撤销天然正确。
    /// </para>
    /// </summary>
    public abstract class CanvasShape : CanvasCommand
    {
        /// <summary>图元唯一标识（编辑器选中/引用用；重排或快照替换后仍稳定）。</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>显示名（编辑器清单用，可空）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>是否可见（不可见图元不参与绘制与拾取）。</summary>
        public bool Visible { get; set; } = true;

        /// <summary>
        /// 锁定：<b>只影响写入</b>（删除/重排/跨层移动被拒），不影响绘制与拾取。
        /// <para>
        /// 为什么拾取仍可取到：否则用户永远解不了锁。锁定的语义是"别动它"，不是"别碰它"。
        /// </para>
        /// </summary>
        public bool Locked { get; set; }

        /// <summary>编组 id（null = 未编组；同 id 的图元在编辑器里整体选中/拖动）。</summary>
        public string? GroupId { get; set; }

        /// <summary>画布局部空间的包围盒（含线宽外扩）。</summary>
        public abstract RectangleF GetLocalBounds();

        /// <summary>命中测试（画布局部坐标；<paramref name="tolerance"/> 为额外容差，已换算到局部空间）。</summary>
        public abstract bool HitTest(Vector2 local, float tolerance);

        /// <summary>
        /// 绕<b>自身包围盒中心</b>的旋转角（度，屏幕坐标顺时针为正）。
        /// <para>
        /// 只影响绘制与命中；<see cref="Translate"/> 仍按未旋转的局部坐标平移 ——
        /// 所以"拖拽"永远直观（拖多远走多远），不会因旋转变成斜向。
        /// 跟随资产写盘（<c>rot</c> 键，缺省 0 = 旧资产行为不变）。
        /// </para>
        /// </summary>
        public float Rotation { get; set; }

        /// <summary>旋转中心 = 未旋转包围盒的中心（每个图元各转各的）。</summary>
        public Vector2 RotationCenter
        {
            get
            {
                RectangleF b = GetLocalBounds();
                return new Vector2(b.X + b.Width * 0.5f, b.Y + b.Height * 0.5f);
            }
        }

        /// <summary>是否带旋转（极小角度视为 0，避免无意义的批次切换）。</summary>
        public bool HasRotation => MathF.Abs(Rotation) > 0.001f;

        /// <summary>旋转后的轴对齐包围盒（未旋转时等价于 <see cref="GetLocalBounds"/>）。</summary>
        public RectangleF GetBounds()
            => HasRotation ? CanvasShapeGeometry.RotateBounds(GetLocalBounds(), RotationCenter, Rotation) : GetLocalBounds();

        /// <summary>
        /// 命中测试（考虑旋转）：把点逆旋转回图元本地空间再交给 <see cref="HitTest"/>。
        /// <b>拾取统一走这个方法</b>，不要直接调 HitTest（否则旋转后点不中）。
        /// </summary>
        public bool HitTestWorld(Vector2 local, float tolerance)
        {
            if (!HasRotation) return HitTest(local, tolerance);
            Vector2 p = CanvasShapeGeometry.RotatePoint(local, RotationCenter, -Rotation);
            return HitTest(p, tolerance);
        }

        /// <summary>绕中心的本地旋转矩阵（绘制时注入批次）。</summary>
        public Matrix GetRotationMatrix()
        {
            if (!HasRotation) return Matrix.Identity;
            Vector2 c = RotationCenter;
            float rad = Rotation * MathF.PI / 180f;
            return Matrix.CreateTranslation(-c.X, -c.Y, 0f)
                 * Matrix.CreateRotationZ(rad)
                 * Matrix.CreateTranslation(c.X, c.Y, 0f);
        }

        /// <summary>整体平移（局部空间增量）。</summary>
        public abstract void Translate(Vector2 delta);

        /// <summary>
        /// 深拷贝（撤销快照用）。<b>不含 <see cref="Rotation"/></b> ——
        /// 需要完整副本请用 <see cref="CloneWithBase"/>（资产的 Clone 已走这条路径）。
        /// </summary>
        public abstract CanvasShape Clone();

        /// <summary>完整深拷贝：在 <see cref="Clone"/> 基础上补齐基类新字段（Rotation）。</summary>
        public CanvasShape CloneWithBase()
        {
            CanvasShape copy = Clone();
            copy.Rotation = Rotation;
            return copy;
        }
    }

    /// <summary>线段图元。</summary>
    public sealed class CanvasLineCommand : CanvasShape
    {
        /// <summary>起点（画布局部坐标）。</summary>
        public Vector2 Start;
        /// <summary>终点（画布局部坐标）。</summary>
        public Vector2 End;
        /// <summary>线宽。</summary>
        public float Thickness = 1f;

        /// <summary>构造线段图元。</summary>
        public CanvasLineCommand() { }

        /// <summary>构造线段图元（坐标 + 颜色）。</summary>
        public CanvasLineCommand(Vector2 start, Vector2 end, Color color, float thickness = 1f)
        {
            Start = start; End = end; Color = color; Thickness = thickness;
        }

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx) => ctx.DrawLine(Start, End, Color, Thickness, LayerDepth);

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds() => CanvasShapeGeometry.FromPoints(new[] { Start, End }, Thickness);

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.DistancePointToSegment(local, Start, End) <= tolerance + Thickness * 0.5f;

        /// <inheritdoc/>
        public override void Translate(Vector2 delta) { Start += delta; End += delta; }

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasLineCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Start = Start, End = End, Thickness = Thickness,
        };
    }

    /// <summary>矩形图元（描边或填充）。</summary>
    public sealed class CanvasRectangleCommand : CanvasShape
    {
        /// <summary>矩形（画布局部坐标，左上角 + 尺寸）。</summary>
        public RectangleF Rect;
        /// <summary>是否填充。</summary>
        public bool Filled;
        /// <summary>线宽（仅描边模式生效）。</summary>
        public float Thickness = 1f;

        /// <summary>构造矩形图元。</summary>
        public CanvasRectangleCommand() { }

        /// <summary>构造矩形图元（矩形 + 颜色 + 是否填充）。</summary>
        public CanvasRectangleCommand(RectangleF rect, Color color, bool filled = false, float thickness = 1f)
        {
            Rect = rect; Color = color; Filled = filled; Thickness = thickness;
        }

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            if (Filled) ctx.FillRectangle(Rect, Color, LayerDepth);
            else ctx.DrawRectangle(Rect, Color, Thickness, LayerDepth);
        }

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds()
            => Filled ? Rect : CanvasShapeGeometry.Inflate(Rect, Thickness * 0.5f);

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitRectangle(local, Rect, Filled, Thickness, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta)
        {
            Rect = new RectangleF(Rect.X + delta.X, Rect.Y + delta.Y, Rect.Width, Rect.Height);
        }

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasRectangleCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Rect = Rect, Filled = Filled, Thickness = Thickness,
        };
    }

    /// <summary>圆形图元（描边或填充）。</summary>
    public sealed class CanvasCircleCommand : CanvasShape
    {
        /// <summary>圆心（画布局部坐标）。</summary>
        public Vector2 Center;
        /// <summary>半径。</summary>
        public float Radius = 16f;
        /// <summary>是否填充。</summary>
        public bool Filled;
        /// <summary>线宽（仅描边模式生效）。</summary>
        public float Thickness = 1f;
        /// <summary>分段数（越高越圆滑）。</summary>
        /// <summary>描边分段数（0 = 按半径与画质档位自动；&gt; 0 为显式指定）。</summary>
        public int Segments;

        /// <summary>构造圆形图元。</summary>
        public CanvasCircleCommand() { }

        /// <summary>构造圆形图元（圆心 + 半径 + 颜色 + 是否填充）。</summary>
        public CanvasCircleCommand(Vector2 center, float radius, Color color, bool filled = false, float thickness = 1f)
        {
            Center = center; Radius = radius; Color = color; Filled = filled; Thickness = thickness;
        }

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            if (Filled)
            {
                ctx.FillCircle(Center, Radius, Color, LayerDepth);
                return;
            }

            // 描边：生成闭合轮廓 + 顶点补圆（否则每段独立 quad 在接头处露缺口）
            int seg = ctx.EffectiveSegments(Segments, Radius);
            var outline = new System.Collections.Generic.List<Vector2>(seg);
            CanvasShapeGeometry.AppendArc(outline, Center, Radius, Radius, 0f, 360f, seg, true);
            if (outline.Count > 1) outline.RemoveAt(outline.Count - 1);   // 去掉与起点重合的终点
            ctx.DrawPolyline(outline, Color, Thickness, closed: true, LayerDepth);
        }

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds()
        {
            float r = Radius + (Filled ? 0f : Thickness * 0.5f);
            return new RectangleF(Center.X - r, Center.Y - r, r * 2f, r * 2f);
        }

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
        {
            float d = Vector2.Distance(local, Center);
            if (Filled) return d <= Radius + tolerance;
            return Math.Abs(d - Radius) <= tolerance + Thickness * 0.5f;
        }

        /// <inheritdoc/>
        public override void Translate(Vector2 delta) => Center += delta;

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasCircleCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Center = Center, Radius = Radius, Filled = Filled, Thickness = Thickness, Segments = Segments,
        };
    }

    /// <summary>曲线图元（Catmull-Rom 途经点）。</summary>
    public sealed class CanvasCurveCommand : CanvasShape
    {
        /// <summary>途经点（画布局部坐标）。</summary>
        public Vector2[] Points = Array.Empty<Vector2>();
        /// <summary>张力（0..1）。</summary>
        public float Tension = 0.5f;
        /// <summary>线宽。</summary>
        public float Thickness = 1f;

        /// <summary>构造曲线图元。</summary>
        public CanvasCurveCommand() { }

        /// <summary>构造曲线图元（途经点 + 颜色）。</summary>
        public CanvasCurveCommand(Vector2[] points, Color color, float tension = 0.5f, float thickness = 1f)
        {
            Points = points ?? Array.Empty<Vector2>(); Color = color; Tension = tension; Thickness = thickness;
        }

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            if (Points.Length >= 2) ctx.DrawCurve(Points, Color, Tension, Thickness, LayerDepth);
        }

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds() => CanvasShapeGeometry.FromPoints(Points, Thickness);

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitPolyline(local, Points, Thickness, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta)
        {
            var pts = new Vector2[Points.Length];
            for (int i = 0; i < pts.Length; i++) pts[i] = Points[i] + delta;
            Points = pts;
        }

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasCurveCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Points = (Vector2[])Points.Clone(), Tension = Tension, Thickness = Thickness,
        };
    }

    /// <summary>折线图元（不闭合）。</summary>
    public sealed class CanvasPolylineCommand : CanvasShape
    {
        /// <summary>顶点（画布局部坐标，按顺序连线）。</summary>
        public Vector2[] Points = Array.Empty<Vector2>();
        /// <summary>线宽。</summary>
        public float Thickness = 1f;

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            if (Points.Length >= 2) ctx.DrawPolyline(Points, Color, Thickness, closed: false, LayerDepth);
        }

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds() => CanvasShapeGeometry.FromPoints(Points, Thickness);

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitPolyline(local, Points, Thickness, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta)
        {
            var pts = new Vector2[Points.Length];
            for (int i = 0; i < pts.Length; i++) pts[i] = Points[i] + delta;
            Points = pts;
        }

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasPolylineCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Points = (Vector2[])Points.Clone(), Thickness = Thickness,
        };
    }

    /// <summary>椭圆图元（描边或填充；圆心 + 半轴）。</summary>
    public sealed class CanvasEllipseCommand : CanvasShape
    {
        /// <summary>圆心（画布局部坐标）。</summary>
        public Vector2 Center;
        /// <summary>X 方向半轴。</summary>
        public float RadiusX = 24f;
        /// <summary>Y 方向半轴。</summary>
        public float RadiusY = 16f;
        /// <summary>是否填充。</summary>
        public bool Filled;
        /// <summary>线宽（仅描边模式生效）。</summary>
        public float Thickness = 1f;

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            // 填充走三角扇（GPU 光栅化，MSAA 生效）；软件逐行填充会留下阶梯边缘
            if (Filled)
            {
                ctx.FillEllipseFan(Center, RadiusX, RadiusY, Color, 0, LayerDepth);
                return;
            }

            int seg = ctx.EffectiveSegments(0, MathF.Max(RadiusX, RadiusY));
            var outline = new System.Collections.Generic.List<Vector2>(seg);
            CanvasShapeGeometry.AppendArc(outline, Center, RadiusX, RadiusY, 0f, 360f, seg, true);
            if (outline.Count > 1) outline.RemoveAt(outline.Count - 1);
            ctx.DrawPolyline(outline, Color, Thickness, closed: true, LayerDepth);
        }

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds()
        {
            float pad = Filled ? 0f : Thickness * 0.5f;
            return new RectangleF(Center.X - RadiusX - pad, Center.Y - RadiusY - pad,
                (RadiusX + pad) * 2f, (RadiusY + pad) * 2f);
        }

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitEllipse(local, Center, RadiusX, RadiusY, Filled, Thickness, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta) => Center += delta;

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasEllipseCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Center = Center, RadiusX = RadiusX, RadiusY = RadiusY, Filled = Filled, Thickness = Thickness,
        };
    }

    /// <summary>多边形图元（描边或填充）。</summary>
    public sealed class CanvasPolygonCommand : CanvasShape
    {
        /// <summary>顶点（画布局部坐标，自动闭合）。</summary>
        public Vector2[] Points = Array.Empty<Vector2>();
        /// <summary>是否填充。</summary>
        public bool Filled;
        /// <summary>线宽（仅描边模式生效）。</summary>
        public float Thickness = 1f;

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            if (Points.Length < 3) return;
            if (Filled) ctx.FillPolygon(Points, Color, LayerDepth);
            else ctx.DrawPolyline(Points, Color, Thickness, closed: true, LayerDepth);
        }

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds()
            => CanvasShapeGeometry.FromPoints(Points, Filled ? 0f : Thickness);

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitPolygon(local, Points, Filled, Thickness, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta)
        {
            var pts = new Vector2[Points.Length];
            for (int i = 0; i < pts.Length; i++) pts[i] = Points[i] + delta;
            Points = pts;
        }

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasPolygonCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Points = (Vector2[])Points.Clone(), Filled = Filled, Thickness = Thickness,
        };
    }

    /// <summary>
    /// 文本图元。资产只存字体<b>名字</b>与字号；<see cref="Font"/> 由绑定器注入
    /// （未注入时 <see cref="Submit"/> 惰性回退内置字体，保证"资产能画出来"）。
    /// </summary>
    public sealed class CanvasTextCommand : CanvasShape
    {
        /// <summary>文本内容。</summary>
        public string Text = string.Empty;
        /// <summary>左上角位置（画布局部坐标）。</summary>
        public Vector2 Position;
        /// <summary>字体资产名（Content 相对路径去扩展名；空 = 内置字体）。</summary>
        public string? FontAssetName;
        /// <summary>字号（像素）。</summary>
        public float FontSize = 16f;

        /// <summary>运行时字体实例（由 <c>SceneCanvasBinder</c> 注入；不参与序列化）。</summary>
        public IFont? Font;

        // 实测缓存（不参与序列化/克隆）：GetLocalBounds 优先用真实度量
        private Vector2 _measuredSize;
        private string? _measuredText;
        private float _measuredSizePx;
        private IFont? _measuredFont;

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            if (string.IsNullOrEmpty(Text)) return;

            float effectiveSize = FontSize > 0f ? FontSize : 16f;
            IFont? font = Font;

            if (font == null)
            {
                // 未注入字体：用进程级共享实例（同字号一份，避免每图元一套 FontSystem + GPU 图集）
                font = FontLoader.GetSharedBuiltinFont(effectiveSize);
            }
            else if (MathF.Abs(font.FontSize - effectiveSize) > 0.01f)
            {
                // 已注入字体：把当前字号写回实例 —— 否则运行时改 FontSize 不会生效
                // （旧实现只在 Font == null 时读 FontSize，注入后改字号完全无反应）
                font.FontSize = effectiveSize;
            }

            ctx.DrawString(font, Text, Position, Color, LayerDepth);

            // 记下真实度量，供 GetLocalBounds / 拾取使用（估算值只是兜底）
            _measuredText = Text;
            _measuredSizePx = effectiveSize;
            _measuredFont = font;
            _measuredSize = font.MeasureString(Text);
        }

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds()
        {
            // 有实测值且文本/字号/字体都没变 → 用真实度量；否则回退到估算（headless/首次提交前）
            bool measuredValid = _measuredFont != null
                && string.Equals(_measuredText, Text, StringComparison.Ordinal)
                && MathF.Abs(_measuredSizePx - (FontSize > 0f ? FontSize : 16f)) < 0.01f;

            Vector2 size = measuredValid
                ? _measuredSize
                : CanvasShapeGeometry.EstimateTextSize(Text, FontSize);

            return new RectangleF(Position.X, Position.Y, size.X, size.Y);
        }

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitRectangle(local, GetLocalBounds(), filled: true, thickness: 0f, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta) => Position += delta;

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasTextCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Text = Text, Position = Position, FontAssetName = FontAssetName, FontSize = FontSize,
            Font = Font,
        };
    }

    /// <summary>圆角矩形图元（描边或填充）。</summary>
    public sealed class CanvasRoundedRectangleCommand : CanvasShape
    {
        /// <summary>外接矩形（画布局部坐标）。</summary>
        public RectangleF Rect;
        /// <summary>圆角半径（自动收敛到短边一半）。</summary>
        public float CornerRadius = 8f;
        /// <summary>是否填充。</summary>
        public bool Filled;
        /// <summary>线宽（仅描边模式生效）。</summary>
        public float Thickness = 1f;

        /// <summary>构造圆角矩形图元。</summary>
        public CanvasRoundedRectangleCommand() { }

        /// <summary>构造圆角矩形图元。</summary>
        public CanvasRoundedRectangleCommand(RectangleF rect, float cornerRadius, Color color,
            bool filled = false, float thickness = 1f)
        {
            Rect = rect; CornerRadius = cornerRadius; Color = color; Filled = filled; Thickness = thickness;
        }

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            if (Filled)
            {
                ctx.FillRoundedRectangle(Rect, CornerRadius, Color, LayerDepth);
                return;
            }

            // 圆角矩形 = 4 段四分之一圆弧 + 4 条直边（直线由折线自动连接）
            var outline = CanvasShapeGeometry.BuildRoundedRectOutline(Rect, CornerRadius,
                ctx.Quality == CanvasQualityPreset.Low ? 4 : 8);
            ctx.DrawPolyline(outline, Color, Thickness, closed: true, LayerDepth);
        }

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds()
            => Filled ? Rect : CanvasShapeGeometry.Inflate(Rect, Thickness * 0.5f);

        /// <inheritdoc/>
        /// <remarks>圆角区域按矩形判定（比真实形状略宽），拖拽拾取更宽容、实现更简单。</remarks>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitRectangle(local, Rect, Filled, Thickness, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta)
            => Rect = new RectangleF(Rect.X + delta.X, Rect.Y + delta.Y, Rect.Width, Rect.Height);

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasRoundedRectangleCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Rect = Rect, CornerRadius = CornerRadius, Filled = Filled, Thickness = Thickness,
        };
    }

    /// <summary>圆弧图元（椭圆弧；角度制）。</summary>
    public sealed class CanvasArcCommand : CanvasShape
    {
        /// <summary>弧心（画布局部坐标）。</summary>
        public Vector2 Center;
        /// <summary>X/Y 半轴（分别控制椭圆度）。</summary>
        public Vector2 Radius = new(48f, 48f);
        /// <summary>起始角（度）。</summary>
        public float StartAngle;
        /// <summary>扫掠角（度，&gt;0 逆时针）。</summary>
        public float SweepAngle = 90f;
        /// <summary>线宽。</summary>
        public float Thickness = 2f;

        /// <summary>构造圆弧图元。</summary>
        public CanvasArcCommand() { }

        /// <summary>构造圆弧图元。</summary>
        public CanvasArcCommand(Vector2 center, Vector2 radius, float startAngle, float sweepAngle,
            Color color, float thickness = 2f)
        {
            Center = center; Radius = radius; StartAngle = startAngle; SweepAngle = sweepAngle;
            Color = color; Thickness = thickness;
        }

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            int seg = ctx.EffectiveSegments(0, MathF.Max(MathF.Abs(Radius.X), MathF.Abs(Radius.Y)));
            var outline = new System.Collections.Generic.List<Vector2>(seg + 1);
            CanvasShapeGeometry.AppendArc(outline, Center, Radius.X, Radius.Y, StartAngle, SweepAngle, seg, true);
            ctx.DrawPolyline(outline, Color, Thickness, closed: false, LayerDepth);
        }

        /// <inheritdoc/>
        /// <remarks>包围盒用"半轴外接矩形"近似（弧可能只占其中一段，取大不取小，保证不裁）。</remarks>
        public override RectangleF GetLocalBounds()
        {
            float rx = MathF.Abs(Radius.X) + Thickness * 0.5f;
            float ry = MathF.Abs(Radius.Y) + Thickness * 0.5f;
            return new RectangleF(Center.X - rx, Center.Y - ry, rx * 2f, ry * 2f);
        }

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitArc(local, Center, Radius.X, Radius.Y, StartAngle, SweepAngle, Thickness, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta) => Center += delta;

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasArcCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Center = Center, Radius = Radius, StartAngle = StartAngle, SweepAngle = SweepAngle, Thickness = Thickness,
        };
    }

    /// <summary>
    /// 扇形 / 环形切片图元（血条、技能冷却环、视野扇区）。
    /// <code>
    /// 填充：InnerRadius = 0 → 实心扇形（圆心到弧）；&gt; 0 → 环形切片（"甜甜圈的一角"）
    /// 描边：外弧 + 内弧 + 两条径向边
    /// </code>
    /// <para>
    /// <b>成本</b>：填充是<b>单次 draw call</b>（顶点一次提交 + 共享 BasicEffect）。
    /// 用多边形拼同样形状会是"每三角形一次 draw + 一次 new BasicEffect"，
    /// 64 边扇形 ≈ 62 次 —— 冷却环这种每帧都在变的图形直接吃掉帧预算。
    /// </para>
    /// </summary>
    public sealed class CanvasSectorCommand : CanvasShape
    {
        /// <summary>圆心（画布局部坐标）。</summary>
        public Vector2 Center;

        /// <summary>外半径。</summary>
        public float Radius = 48f;

        /// <summary>内半径（0 = 实心扇形；&gt; 0 = 环形切片）。</summary>
        public float InnerRadius;

        /// <summary>起始角（度，&gt;0 逆时针）。</summary>
        public float StartAngle;

        /// <summary>扫掠角（度，可负）。</summary>
        public float SweepAngle = 90f;

        /// <summary>是否填充（false = 只描边）。</summary>
        public bool Filled = true;

        /// <summary>线宽（仅描边模式生效）。</summary>
        public float Thickness = 2f;

        /// <summary>分段数（0 = 按弧长自动，钳 8..256）。</summary>
        public int Segments;

        /// <summary>构造扇形图元。</summary>
        public CanvasSectorCommand() { }

        /// <summary>构造扇形图元。</summary>
        public CanvasSectorCommand(Vector2 center, float radius, float startAngle, float sweepAngle,
            Color color, bool filled = true, float thickness = 2f, float innerRadius = 0f)
        {
            Center = center; Radius = radius; StartAngle = startAngle; SweepAngle = sweepAngle;
            Color = color; Filled = filled; Thickness = thickness; InnerRadius = innerRadius;
        }

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            if (Filled)
            {
                ctx.FillSector(Center, Radius, InnerRadius, StartAngle, SweepAngle, Color, Segments, LayerDepth);
                return;
            }

            // 外弧 → 径向 → 内弧（反向）→ 径向，闭合轮廓 + 接头补齐
            int seg = ctx.EffectiveSegments(Segments, Radius);
            var outline = CanvasShapeGeometry.BuildSectorOutline(
                Center, Radius, InnerRadius, StartAngle, SweepAngle, seg);
            ctx.DrawPolyline(outline, Color, Thickness, closed: true, LayerDepth);
        }

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds()
            => CanvasShapeGeometry.SectorBounds(Center, Radius, InnerRadius, StartAngle, SweepAngle, Thickness, Filled);

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitSector(local, Center, Radius, InnerRadius,
                StartAngle, SweepAngle, Thickness, Filled, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta) => Center += delta;

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasSectorCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            Center = Center, Radius = Radius, InnerRadius = InnerRadius,
            StartAngle = StartAngle, SweepAngle = SweepAngle,
            Filled = Filled, Thickness = Thickness, Segments = Segments,
        };
    }

    /// <summary>三次贝塞尔曲线图元（4 个控制点）。</summary>
    public sealed class CanvasBezierCommand : CanvasShape
    {
        /// <summary>控制点：起点 / 控制点1 / 控制点2 / 终点（画布局部坐标）。</summary>
        public Vector2[] ControlPoints = new Vector2[4];
        /// <summary>线宽。</summary>
        public float Thickness = 2f;

        /// <summary>构造贝塞尔图元。</summary>
        public CanvasBezierCommand() { }

        /// <summary>构造贝塞尔图元。</summary>
        public CanvasBezierCommand(Vector2[] controlPoints, Color color, float thickness = 2f)
        {
            ControlPoints = controlPoints ?? new Vector2[4];
            Color = color; Thickness = thickness;
        }

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            if (ControlPoints == null || ControlPoints.Length < 4) return;
            ctx.DrawBezier(ControlPoints[0], ControlPoints[1], ControlPoints[2], ControlPoints[3],
                Color, Thickness, LayerDepth);
        }

        /// <inheritdoc/>
        public override RectangleF GetLocalBounds() => CanvasShapeGeometry.FromPoints(ControlPoints, Thickness);

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitBezier(local, ControlPoints, Thickness, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta)
        {
            if (ControlPoints == null) return;
            var pts = new Vector2[ControlPoints.Length];
            for (int i = 0; i < pts.Length; i++) pts[i] = ControlPoints[i] + delta;
            ControlPoints = pts;
        }

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasBezierCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            ControlPoints = (Vector2[])(ControlPoints ?? new Vector2[4]).Clone(), Thickness = Thickness,
        };
    }

    /// <summary>
    /// 纹理图元：把一张 <c>.png</c> 画到目标矩形（可源矩形裁剪 / 旋转 / 翻转 / 染色）。
    /// <para>
    /// 持久化只存 <see cref="TextureName"/>（资产名）；<see cref="Texture"/> 由 <c>SceneCanvasBinder</c> 注入。
    /// 纹理缺失时画洋红占位框 + 对角线（"看得见位置与大小"比"什么都不显示"有用得多）。
    /// </para>
    /// </summary>
    public sealed class CanvasImageCommand : CanvasShape
    {
        /// <summary>纹理资产名（Content 相对路径去扩展名）。</summary>
        public string? TextureName;
        /// <summary>目标矩形（画布局部坐标）。</summary>
        public RectangleF Destination;
        /// <summary>源矩形（null = 整张）。</summary>
        public Rectangle? SourceRect;
        /// <summary>
        /// <b>旧</b>纹理自身旋转（弧度，绕 <see cref="Origin"/>）。
        /// <para>
        /// 已被基类 <see cref="CanvasShape.Rotation"/>（度，绕包围盒中心）取代：读盘时自动迁移、
        /// 迁移后归零。保留字段只是为了读旧资产时能拿到原值 —— 新代码不要写它。
        /// </para>
        /// </summary>
        public float TextureRotation;
        /// <summary>旋转原点（相对目标矩形左上角）。</summary>
        public Vector2 Origin;
        /// <summary>水平/垂直翻转。</summary>
        public SpriteEffects Effects = SpriteEffects.None;

        /// <summary>
        /// 九宫格四边宽度（<b>源纹理像素</b>；全 0 = 普通整图绘制）。
        /// <para>
        /// 九宫格是**纹理对象的绘制规则**，不是独立图元：一张图切成 3×3，四角保持原像素、
        /// 四边单轴拉伸、中央按 <see cref="NineSliceCenter"/> 处理。Sprite / GUI / 画布共用同一套规则。
        /// </para>
        /// </summary>
        public NineSliceBorder NineSlice = NineSliceBorder.Zero;

        /// <summary>九宫格中央填充方式（<see cref="NineSlice"/> 全 0 时无意义）。</summary>
        public NineSliceCenterMode NineSliceCenter = NineSliceCenterMode.Stretch;

        /// <summary>运行时纹理实例（由绑定器注入；不参与序列化）。</summary>
        public Texture2D? Texture;

        /// <summary>构造纹理图元。</summary>
        public CanvasImageCommand() { }

        /// <summary>构造纹理图元。</summary>
        public CanvasImageCommand(string? textureName, RectangleF destination, Color color)
        {
            TextureName = textureName; Destination = destination; Color = color;
        }

        /// <inheritdoc/>
        public override void Submit(CanvasDrawContext ctx)
        {
            if (Destination.Width <= 0f || Destination.Height <= 0f) return;

            if (Texture == null)
            {
                // 洋红占位：矩形 + 两条对角线，大小与位置一目了然
                var magenta = new Color(255, 0, 255, 220);
                ctx.DrawRectangle(Destination, magenta, 1f, LayerDepth);
                ctx.DrawLine(new Vector2(Destination.Left, Destination.Top),
                    new Vector2(Destination.Right, Destination.Bottom), magenta, 1f, LayerDepth);
                ctx.DrawLine(new Vector2(Destination.Right, Destination.Top),
                    new Vector2(Destination.Left, Destination.Bottom), magenta, 1f, LayerDepth);
                return;
            }

            // 九宫格：纹理的绘制规则（四边非 0 才启用），与 GUI/Sprite 共用 NineSliceDrawer
            if (!NineSlice.IsZero)
            {
                ctx.DrawNineSlice(Texture, Destination, NineSlice, Color, NineSliceCenter, SourceRect, LayerDepth);
                return;
            }

            ctx.DrawTexture(Texture, Destination, SourceRect, Color, TextureRotation, Origin, Effects, LayerDepth);
        }

        /// <inheritdoc/>
        /// <remarks>旋转时用对角线外接方框近似（取大不取小）。</remarks>
        public override RectangleF GetLocalBounds()
        {
            if (MathF.Abs(Rotation) < 1e-4f) return Destination;
            float diag = MathF.Sqrt(Destination.Width * Destination.Width + Destination.Height * Destination.Height);
            float cx = Destination.X + Destination.Width * 0.5f;
            float cy = Destination.Y + Destination.Height * 0.5f;
            return new RectangleF(cx - diag * 0.5f, cy - diag * 0.5f, diag, diag);
        }

        /// <inheritdoc/>
        public override bool HitTest(Vector2 local, float tolerance)
            => CanvasShapeGeometry.HitRectangle(local, Destination, filled: true, thickness: 0f, tolerance);

        /// <inheritdoc/>
        public override void Translate(Vector2 delta)
            => Destination = new RectangleF(Destination.X + delta.X, Destination.Y + delta.Y,
                Destination.Width, Destination.Height);

        /// <inheritdoc/>
        public override CanvasShape Clone() => new CanvasImageCommand
        {
            Id = Id, Name = Name, Visible = Visible, Color = Color, LayerDepth = LayerDepth,
            Locked = Locked, GroupId = GroupId,
            TextureName = TextureName, Destination = Destination, SourceRect = SourceRect,
            TextureRotation = TextureRotation, Origin = Origin, Effects = Effects, Texture = Texture,
            NineSlice = NineSlice, NineSliceCenter = NineSliceCenter,
        };
    }

}
