using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Animation;
using StoneEngine.Core;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Text;
// ★ 编辑器工程开了 UseWindowsForms ⇒ System.Drawing 也在隐式 using 里，Rectangle/Color 会歧义；
//   按仓库既有惯例用别名显式钉到 MonoGame 类型（同 ColliderGenOptions.cs）。
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;
using Text = StoneEngine.Rendering.Text.Text;

namespace StoneEngine.Editor.UI.ColliderShape
{
    /// <summary>
    /// <b>Sprite 的"有效源区域 + 绘制尺寸"</b>（<see cref="ColliderSourceReader.ResolveSpriteSource"/> 的产物）。
    /// </summary>
    /// <param name="Region">生效的源区域（纹理坐标）。</param>
    /// <param name="DrawnSize">实际绘制尺寸（像素）。</param>
    /// <param name="FromAnimationFrame">区域是否来自 Animator 剪辑帧（而非 Sprite 自身设置 / 整张纹理）。</param>
    /// <param name="RegionIsWholeTexture">区域是否退化为"整张纹理"。</param>
    public readonly record struct SpriteSourceShape(
        Rectangle Region, Vector2 DrawnSize, bool FromAnimationFrame, bool RegionIsWholeTexture);

    /// <summary>
    /// <b>形状源快照</b>（碰撞体生成器的输入数据）。
    /// <para>
    /// 一次读取、多帧复用：对话框在参数变化时用同一份数据重算结果，
    /// 避免每帧 <c>Texture2D.GetData</c>（大图上是毫秒级开销）。
    /// </para>
    /// <para>全部字段只读语义——读取器不写文档、不写场景、不碰撤销栈。</para>
    /// </summary>
    public sealed class ColliderSourceData
    {
        /// <summary>是否成功取到可用形状源。</summary>
        public bool Ok;

        /// <summary>失败原因（<see cref="Ok"/> 为 false 时有值）。</summary>
        public string Error = string.Empty;

        /// <summary>降级/近似提示（对话框顶部灰字；空串 = 无）。</summary>
        public string Notice = string.Empty;

        /// <summary>数据源类型名（<c>"Sprite"</c> / <c>"Text"</c>；诊断与提示用）。</summary>
        public string SourceKind = string.Empty;

        /// <summary>像素源纹理（Text / 未绑定纹理时为 null）。</summary>
        public Texture2D? Texture;

        /// <summary>整张纹理的行主序像素（读取失败或未读取时为 null）。</summary>
        public Color[]? Pixels;

        /// <summary>纹理宽度（像素）。</summary>
        public int TexW;

        /// <summary>纹理高度（像素）。</summary>
        public int TexH;

        /// <summary>形状源区域（<b>纹理坐标</b>；无纹理时是"绘制尺寸"构成的虚拟矩形）。</summary>
        public Rectangle Region;

        /// <summary><see cref="Region"/> 的尺寸（纹理像素）。</summary>
        public Vector2 SourceSize = Vector2.Zero;

        /// <summary>
        /// <b>未适配缩放的</b>绘制尺寸（像素）——由 <see cref="ColliderSourceReader.ResolveSpriteSource"/> 得出。
        /// <see cref="DrawnSize"/> 由它 × <see cref="RenderedScale"/>（视选项）派生。
        /// </summary>
        public Vector2 BaseDrawnSize = Vector2.Zero;

        /// <summary>
        /// 生效的"实际尺寸"缩放系数（<b>节点世界缩放 × 精灵 <c>Scale</c></b>）。
        /// 勾选「适配实际尺寸」时用它乘 <see cref="BaseDrawnSize"/>。
        /// </summary>
        public Vector2 RenderedScale = Vector2.One;

        /// <summary>
        /// <b>实际生效的</b>绘制尺寸（像素，几何生成与预览映射的唯一尺寸来源）：
        /// 由 <see cref="ApplyRenderedScale"/> 从 <see cref="BaseDrawnSize"/> 派生。
        /// </summary>
        public Vector2 DrawnSize = Vector2.Zero;

        /// <summary>
        /// <b>实际生效的</b>绘制尺寸（像素）：<paramref name="matchRenderedScale"/> 为真时 =
        /// <see cref="BaseDrawnSize"/> × <see cref="RenderedScale"/>，否则 = <see cref="BaseDrawnSize"/>。
        /// <para>可反复调用（幂等，只改这一个字段）；下游（<see cref="TexToDrawnScale"/>、几何生成、
        /// 预览映射）全部由它派生，所以"适配实际尺寸"无需重读像素。</para>
        /// </summary>
        /// <param name="matchRenderedScale">是否适配实际尺寸。</param>
        public void ApplyRenderedScale(bool matchRenderedScale)
        {
            DrawnSize = ColliderSourceReader.ScaleSize(
                BaseDrawnSize, matchRenderedScale ? RenderedScale : Vector2.One);
        }

        /// <summary>锚点（0~1，与 <c>Sprite.Pivot</c> / <c>Text.Pivot</c> 同语义）。</summary>
        public Vector2 Pivot = new Vector2(0.5f, 0.5f);

        /// <summary>是否可产出<b>真实轮廓</b>（需要像素源，且纹理不能过大）。</summary>
        public bool CanUseOutline;

        /// <summary>是否有可显示的贴图（预览画图用）。</summary>
        public bool HasTexture => Texture != null;

        /// <summary>源尺寸 → 绘制尺寸的比例（非等比 <c>SizeMode</c> 时两个分量不同）。</summary>
        public Vector2 TexToDrawnScale
            => SourceSize.X > 0.001f && SourceSize.Y > 0.001f
                ? new Vector2(DrawnSize.X / SourceSize.X, DrawnSize.Y / SourceSize.Y)
                : Vector2.One;
    }

    /// <summary>
    /// <b>形状源读取器</b>：从节点上的 Sprite / Text 读出"生成碰撞体"所需的全部原始数据。
    /// <para>
    /// 薄壳设计——只做读取与降级判定，不做任何几何计算（几何在
    /// <see cref="StoneEngine.Core.ColliderOutline"/>）与任何 UI（在 <c>ColliderGenerateDialog</c>）。
    /// </para>
    /// <para>
    /// 与 <c>SepaAtlasUtils.TrimOpaque</c> 的口径一致：<c>A &gt; alphaThreshold</c> 视为不透明，
    /// 且像素以<b>整张纹理</b>行主序给出（区域裁剪交给下游）。
    /// </para>
    /// </summary>
    public static class ColliderSourceReader
    {
        /// <summary>组件类型全名（与 <c>SceneComponentRegistry.DefaultKey</c> 同源）。</summary>
        public const string SpriteTypeName = "StoneEngine.Rendering.Sprites.Sprite";

        /// <summary>组件类型全名（Text）。</summary>
        public const string TextTypeName = "StoneEngine.Rendering.Text.Text";

        /// <summary>超过该像素数就不再读回像素（<c>Color</c> 4 字节 ⇒ 常量 32MB 上限）。</summary>
        public const long MaxPixelsForRead = 8_000_000L;

        /// <summary>超过该像素数则禁用"真实轮廓"（提示改用紧致矩形）。</summary>
        public const long MaxPixelsForOutline = 4_000_000L;

        /// <summary>
        /// <b>解析 Sprite 的有效源区域与绘制尺寸（纯函数）</b>。
        /// <para>
        /// 区域优先级：<paramref name="spriteSourceRectangle"/>（手工设置 / 运行时已定）→
        /// <paramref name="animationFrameRectangle"/>（Animator 剪辑帧）→ 整张纹理。
        /// </para>
        /// <para>
        /// ★★ 为什么不能直接用 <c>Sprite.Width</c>/<c>Sprite.Height</c>：那些属性在
        /// <see cref="SpriteSizeMode.None"/> 下返回<b>整张纹理</b>尺寸，而实际绘制（<c>Sprite.GetRenderBounds</c>
        /// 返回 null ⇒ 位置式绘制）用的是<b>源区域</b>尺寸；<see cref="SpriteSizeMode.RelativeToSource"/>
        /// 在源区域为 null 时也回退到整张纹理。⇒ 图集 + Animator 场景会把碰撞体算成"整个图集大小"。
        /// 本函数的口径与 <c>GetRenderBounds</c> <b>逐条一致</b>：
        /// <c>None</c> ⇒ 源区域；<c>Absolute</c> ⇒ 绝对像素；<c>RelativeToOriginal</c> ⇒ <b>整张纹理</b>×倍数
        /// （图集语义，故意不换成帧区域）；<c>RelativeToSource</c> ⇒ 源区域×倍数。
        /// </para>
        /// </summary>
        /// <param name="spriteSourceRectangle">Sprite 自身的源区域（可为 null）。</param>
        /// <param name="sizeMode">尺寸模式。</param>
        /// <param name="sizeAbsolute"><c>Absolute</c> 槽。</param>
        /// <param name="sizeRelativeOriginal"><c>RelativeToOriginal</c> 槽。</param>
        /// <param name="sizeRelativeSource"><c>RelativeToSource</c> 槽。</param>
        /// <param name="animationFrameRectangle">Animator 首帧的源区域（可为 null）。</param>
        /// <param name="textureWidth">生效纹理宽度（0 = 无纹理）。</param>
        /// <param name="textureHeight">生效纹理高度（0 = 无纹理）。</param>
        public static SpriteSourceShape ResolveSpriteSource(
            Rectangle? spriteSourceRectangle,
            SpriteSizeMode sizeMode,
            Size2? sizeAbsolute,
            Size2? sizeRelativeOriginal,
            Size2? sizeRelativeSource,
            Rectangle? animationFrameRectangle,
            int textureWidth,
            int textureHeight)
        {
            bool fromFrame = false;
            bool wholeTexture;
            Rectangle region;

            if (spriteSourceRectangle.HasValue
                && spriteSourceRectangle.Value.Width > 0 && spriteSourceRectangle.Value.Height > 0)
            {
                region = spriteSourceRectangle.Value;
                wholeTexture = false;
            }
            else if (animationFrameRectangle.HasValue
                     && animationFrameRectangle.Value.Width > 0 && animationFrameRectangle.Value.Height > 0)
            {
                region = animationFrameRectangle.Value;
                wholeTexture = false;
                fromFrame = true;
            }
            else if (textureWidth > 0 && textureHeight > 0)
            {
                region = new Rectangle(0, 0, textureWidth, textureHeight);
                wholeTexture = true;
            }
            else
            {
                region = Rectangle.Empty;
                wholeTexture = true;
            }

            float w, h;
            switch (sizeMode)
            {
                case SpriteSizeMode.Absolute:
                    w = sizeAbsolute?.Width ?? region.Width;
                    h = sizeAbsolute?.Height ?? region.Height;
                    break;
                case SpriteSizeMode.RelativeToOriginal:
                {
                    var f = sizeRelativeOriginal ?? new Size2(1, 1);
                    w = textureWidth * f.Width;
                    h = textureHeight * f.Height;
                    break;
                }
                case SpriteSizeMode.RelativeToSource:
                {
                    var f = sizeRelativeSource ?? new Size2(1, 1);
                    w = region.Width * f.Width;
                    h = region.Height * f.Height;
                    break;
                }
                default:   // None：位置式绘制 ⇒ 目标尺寸 = 源区域尺寸（节点缩放由物理侧自然继承）
                    w = region.Width;
                    h = region.Height;
                    break;
            }
            if (w <= 0f) w = region.Width;
            if (h <= 0f) h = region.Height;

            return new SpriteSourceShape(region, new Vector2(w, h), fromFrame, wholeTexture);
        }

        /// <summary>
        /// <b>按缩放系数换算尺寸（纯函数）</b>：任一分量 ≤ 0 或非有限时该分量按 1 处理（防"勾了勾选反而变 0"）。
        /// </summary>
        /// <param name="size">基础尺寸（像素）。</param>
        /// <param name="scale">缩放系数（通常 = 节点世界缩放 × 精灵 Scale）。</param>
        public static Vector2 ScaleSize(Vector2 size, Vector2 scale)
        {
            float sx = float.IsFinite(scale.X) && scale.X > 0f ? scale.X : 1f;
            float sy = float.IsFinite(scale.Y) && scale.Y > 0f ? scale.Y : 1f;
            return new Vector2(size.X * sx, size.Y * sy);
        }

        /// <summary>
        /// <b>解析 Animator 的"首帧"</b>（纯函数；取首帧是刻意的：确定性，不随播放时间变化）。
        /// <para>
        /// 剪辑来源依次：正在播放 / 已装载的 <c>CurrentClip</c> → <c>ClipName</c> 指定的剪辑
        /// （该字段存 .anim 资产名，与装载时 <c>LoadClip(clip, name)</c> 的注册键同源）→ 唯一已注册的剪辑。
        /// 都取不到 ⇒ 返回空（调用方退回整张纹理并给提示）。
        /// </para>
        /// </summary>
        /// <param name="animator">同节点 Animator（null ⇒ 返回空）。</param>
        public static (Rectangle? Region, Texture2D? Texture, string ClipName, int FrameIndex)
            ResolveAnimationFrame(Animator? animator)
        {
            if (animator == null) return (null, null, string.Empty, -1);

            var clip = animator.CurrentClip;
            if (clip == null || clip.IsEmpty)
            {
                string? name = animator.ClipName;
                if (!string.IsNullOrEmpty(name)) clip = animator.GetClip(name!);
            }
            if ((clip == null || clip.IsEmpty) && animator.Clips.Count == 1)
                clip = animator.Clips.Values.First();
            if (clip == null || clip.IsEmpty) return (null, null, string.Empty, -1);

            var frame = clip.GetFrame(0);
            return (frame.SourceRectangle, frame.Texture ?? clip.Texture, clip.Name, 0);
        }

        /// <summary>
        /// 读取形状源（<b>只读</b>；失败时返回 <see cref="ColliderSourceData.Ok"/> = false 的载体，不抛异常）。
        /// </summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="nodeGuid">目标节点 Guid。</param>
        /// <param name="typeKey">目标组件类型键（保留参数：形状源始终取自同节点的 Sprite/Text）。</param>
        /// <param name="matchRenderedScale">
        /// 是否按"实际尺寸"（节点世界缩放 × 精灵 <c>Scale</c>）算 <see cref="ColliderSourceData.DrawnSize"/>。
        /// </param>
        public static ColliderSourceData Read(EditorApp app, Guid nodeGuid, string typeKey,
            bool matchRenderedScale = false)
        {
            var data = new ColliderSourceData();
            if (app == null) { data.Error = "编辑器未初始化"; return data; }

            var node = app.FindLiveNode(nodeGuid);
            if (node == null)
            {
                data.Error = "节点不在已装载的场景里（等待场景重建，或先进入 F6 视口预览）";
                return data;
            }

            var sprite = node.Components.OfType<Sprite>().FirstOrDefault();
            if (sprite != null)
            {
                ReadSprite(node, sprite, data, matchRenderedScale);
                return data;
            }

            var text = node.Components.OfType<Text>().FirstOrDefault();
            if (text != null)
            {
                ReadText(node, text, data, matchRenderedScale);
                return data;
            }

            data.Error = "节点上没有 Sprite 或 Text，无法获取形状源";
            return data;
        }

        private static void ReadSprite(StoneEngine.Nodes.Node node, Sprite sprite, ColliderSourceData data,
            bool matchRenderedScale)
        {
            data.SourceKind = "Sprite";
            data.Pivot = sprite.Pivot;

            var animator = node.Components.OfType<Animator>().FirstOrDefault();
            var animFrame = ResolveAnimationFrame(animator);

            // 纹理：帧级 / 剪辑纹理优先（Animator 可整帧换图），否则 Sprite 自己的纹理
            var tex = animFrame.Texture ?? sprite.Texture;
            data.Texture = tex;
            if (tex != null) { data.TexW = tex.Width; data.TexH = tex.Height; }

            // ★ 源区域与绘制尺寸都走纯函数（口径 = Sprite.GetRenderBounds），绝不直接用 Sprite.Width/Height
            var shape = ResolveSpriteSource(
                sprite.SourceRectangle, sprite.SizeMode,
                sprite.SizeAbsolute, sprite.SizeRelativeOriginal, sprite.SizeRelativeSource,
                animFrame.Region, tex?.Width ?? 0, tex?.Height ?? 0);

            if (shape.Region.Width <= 0 || shape.Region.Height <= 0)
            {
                data.Error = "Sprite 既没有纹理也没有可用的源区域（检查纹理资源名 / 尺寸模式）";
                return;
            }

            var region = tex != null ? Clamp(shape.Region, tex.Width, tex.Height) : shape.Region;
            if (region.Width <= 0 || region.Height <= 0)
            {
                data.Error = "源区域为空（SourceRectangle / 帧区域越界或宽高为 0）";
                return;
            }
            data.Region = region;
            data.SourceSize = new Vector2(region.Width, region.Height);
            data.BaseDrawnSize = shape.DrawnSize.X > 0f && shape.DrawnSize.Y > 0f
                ? shape.DrawnSize
                : new Vector2(region.Width, region.Height);
            // 实际尺寸系数 = 节点世界缩放 × 精灵自身 Scale（与位置式绘制的 WorldScale 同源）
            data.RenderedScale = node.Transform.GetWorldScale2D() * sprite.Scale;
            data.ApplyRenderedScale(matchRenderedScale);

            // Animator 提示（优先级高于"像素不可用"类提示）
            if (animator != null)
            {
                if (shape.FromAnimationFrame)
                    AppendNotice(data, $"Animator 驱动：按剪辑「{animFrame.ClipName}」第 {animFrame.FrameIndex + 1} 帧区域生成"
                                       + "（各帧尺寸不一致时，运行时切帧后不再贴合）");
                else if (shape.RegionIsWholeTexture)
                    AppendNotice(data, "Animator 驱动但取不到已装载的剪辑：退回整张纹理近似"
                                       + "（请先在「剪辑」里绑定 .anim 资产）");
            }

            if (tex == null)
            {
                // 无纹理但区域（来自 Animator 帧或 Absolute 尺寸）已知 ⇒ 仍可产出矩形/圆
                data.CanUseOutline = false;
                AppendNotice(data, "贴图未加载（资源名缺失或未绑定）：只能按源区域尺寸近似");
                data.Ok = true;
                return;
            }

            // 像素读取（TightBounds 与 Outline 都要；大图直接放弃读回并降级）
            long pixels = (long)tex.Width * tex.Height;
            if (pixels <= MaxPixelsForRead)
            {
                try
                {
                    var buffer = new Color[tex.Width * tex.Height];
                    tex.GetData(buffer);
                    data.Pixels = buffer;
                }
                catch (Exception ex)
                {
                    AppendNotice(data, $"读取像素失败（{ex.GetType().Name}）：已禁用紧致/轮廓来源");
                }
            }
            else
            {
                AppendNotice(data, $"贴图过大（{tex.Width}×{tex.Height}）：已禁用像素类来源");
            }

            data.CanUseOutline = data.Pixels != null && pixels <= MaxPixelsForOutline;
            if (data.Pixels != null && pixels > MaxPixelsForOutline)
                AppendNotice(data, $"贴图较大（{tex.Width}×{tex.Height}）：已禁用真实轮廓，请改用紧致矩形");

            data.Ok = true;
        }

        private static void ReadText(StoneEngine.Nodes.Node node, Text text, ColliderSourceData data,
            bool matchRenderedScale)
        {
            data.SourceKind = "Text";

            Vector2 size;
            Vector2 origin;
            try
            {
                size = text.GetMeasuredSize();
                origin = text.GetOrigin();
            }
            catch (Exception ex)
            {
                data.Error = $"读取文本排版盒失败（{ex.GetType().Name}：{ex.Message}）";
                return;
            }

            if (size.X <= 0f || size.Y <= 0f)
            {
                data.Error = "文本排版盒为空（字体未加载或内容为空）";
                return;
            }

            data.DrawnSize = size;
            data.SourceSize = size;
            data.BaseDrawnSize = size;
            data.RenderedScale = node.Transform.GetWorldScale2D() * text.Scale;
            data.ApplyRenderedScale(matchRenderedScale);
            data.Region = new Rectangle(0, 0,
                Math.Max(1, (int)MathF.Round(size.X)), Math.Max(1, (int)MathF.Round(size.Y)));
            // 文本没有纹理，"纹理坐标"即排版盒坐标：origin/尺寸 就是等价的 pivot
            data.Pivot = new Vector2(origin.X / size.X, origin.Y / size.Y);
            data.CanUseOutline = false;
            data.Notice = "文本没有像素源：只能按排版盒近似（IFont 未提供字形度量）";
            data.Ok = true;
        }

        private static void AppendNotice(ColliderSourceData data, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            data.Notice = string.IsNullOrEmpty(data.Notice) ? text : data.Notice + "；" + text;
        }

        private static Rectangle Clamp(Rectangle r, int texW, int texH)
        {
            int x0 = Math.Max(0, r.X);
            int y0 = Math.Max(0, r.Y);
            int x1 = Math.Min(texW, r.X + r.Width);
            int y1 = Math.Min(texH, r.Y + r.Height);
            if (x1 <= x0 || y1 <= y0) return Rectangle.Empty;
            return new Rectangle(x0, y0, x1 - x0, y1 - y0);
        }
    }
}
