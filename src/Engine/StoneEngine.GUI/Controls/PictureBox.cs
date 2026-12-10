using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using System;
using System.IO;

namespace StoneEngine.GUI.Controls
{
    /// <summary>
    /// 图片显示控件（类似 WinForms PictureBox）。
    /// 支持 Texture2D 显示、5 种布局模式、着色、翻转、源矩形（精灵图）、AutoSize。
    /// </summary>
    /// <remarks>
    /// 纹理所有权：
    /// <list type="bullet">
    /// <item>通过 <see cref="ImagePath"/> 加载的纹理由控件自行 Dispose（_ownsTexture=true）。</item>
    /// <item>通过 <see cref="Image"/> 属性外部传入的纹理不被控件 Dispose（调用方负责）。</item>
    /// </list>
    /// </remarks>
    public partial class PictureBox : Control
    {
        private Texture2D _image;
        private bool _ownsTexture;
        private string _imagePath;

        /// <summary>图片显示模式。</summary>
        public PictureBoxSizeMode SizeMode { get; set; } = PictureBoxSizeMode.Normal;

        /// <summary>着色 tint（White=原色，其他值与像素相乘实现着色/半透明）。</summary>
        public Color TintColor { get; set; } = Color.White;

        /// <summary>精灵翻转效果（水平/垂直/无）。</summary>
        public SpriteEffects Flip { get; set; } = SpriteEffects.None;

        /// <summary>
        /// 源矩形：从精灵图集中截取的子区域。null=整张图片。
        /// 设置后只绘制该区域，配合 SizeMode 使用。
        /// </summary>
        public Rectangle? SourceRectangle { get; set; }

        private int? _borderThickness;

        /// <summary>边框粗细（null = 跟随主题 BorderThickness）。</summary>
        public int BorderThickness { get => _borderThickness ?? Theme.BorderThickness; set => _borderThickness = value; }

        /// <summary>背景色主题回退：默认表面色。</summary>
        protected override Color DefaultBackgroundColor => Theme.Surface;

        /// <summary>图片与边框的内边距（像素）。</summary>
        public int Padding { get; set; } = 0;

        /// <summary>
        /// 纹理路径。设置后从文件加载（PNG/JPEG），加载的纹理由控件自行管理。
        /// 需要 Desktop 已挂载（用于获取 GraphicsDevice）。
        /// </summary>
        public string ImagePath
        {
            get => _imagePath;
            set
            {
                if (_ownsTexture && _image != null)
                {
                    _image.Dispose();
                    _image = null;
                    _ownsTexture = false;
                }
                _imagePath = value;
                _image = LoadTexture(value);
                _ownsTexture = _image != null;
            }
        }

        /// <summary>
        /// 外部传入的纹理。设置后控件不管理其生命周期（调用方负责 Dispose）。
        /// 设置此属性会将之前通过 ImagePath 加载的纹理 Dispose。
        /// </summary>
        public Texture2D Image
        {
            get => _image;
            set
            {
                if (_ownsTexture && _image != null)
                {
                    _image.Dispose();
                }
                _image = value;
                _ownsTexture = false;  // 外部传入的纹理不归控件管
                _imagePath = null;
            }
        }

        /// <summary>图片原始宽高（无 SourceRectangle 时为整图，否则为源区域）。</summary>
        public int ImageWidth => _image == null ? 0 : (SourceRectangle?.Width ?? _image.Width);

        /// <summary>图片原始高度。</summary>
        public int ImageHeight => _image == null ? 0 : (SourceRectangle?.Height ?? _image.Height);

        /// <summary>
        /// 自渲染控件：管理自己的 SpriteBatch Begin/End（裁剪批次 + 边框批次）。
        /// 必须声明为 SelfRenderControl，否则父容器（Panel/GameForm/TabPage）会把它
        /// 绘制在容器自己的活动批次内部 → 嵌套 Begin 异常。
        /// </summary>
        public override ControlType ControlType => ControlType.SelfRenderControl;

        /// <summary>创建图片显示控件（默认 100×100，主题配色）。</summary>
        public PictureBox()
        {
            BorderStyle = BorderStyle.Normal;
            Size = new Point(100, 100);
        }

        /// <summary>AutoSize 模式下控件尺寸跟随图片，其他模式下使用手动设置的 Size。</summary>
        public override Point Size
        {
            get
            {
                if (SizeMode == PictureBoxSizeMode.AutoSize && _image != null)
                {
                    return new Point(ImageWidth + Padding * 2, ImageHeight + Padding * 2);
                }
                return base.Size;
            }
            set => base.Size = value;
        }

        protected override void DrawCore(GameTime gameTime, UIDrawContext ctx)
        {
            if (!Visible) return;

            // 背景与图片：裁剪到自身范围（PushClip 自动与祖先裁剪取交集）
            using (ctx.PushClip(Bounds))
            {
                ctx.BeginBatch();
                {
                    // 背景
                    ctx.FillRectangle(Bounds, BackgroundColor);
                    DrawBackgroundImageLayer(ctx.SpriteBatch, Bounds);

                    // 图片
                    if (_image != null)
                    {
                        DrawImage(ctx);
                    }
                }
                ctx.EndBatch();
            }

            // 边框（不受裁剪影响）
            if (BorderStyle == BorderStyle.Normal)
            {
                ctx.BeginBatch();
                ctx.DrawRectangle(Bounds, BorderColor, BorderThickness);
                ctx.EndBatch();
            }
        }

        /// <summary>
        /// 根据当前 SizeMode 计算绘制参数并调用纹理绘制。
        /// </summary>
        private void DrawImage(UIDrawContext ctx)
        {
            var srcRect = SourceRectangle ?? new Rectangle(0, 0, _image.Width, _image.Height);
            var contentArea = new Rectangle(
                Bounds.X + Padding + BorderThickness,
                Bounds.Y + Padding + BorderThickness,
                Bounds.Width - (Padding + BorderThickness) * 2,
                Bounds.Height - (Padding + BorderThickness) * 2
            );

            switch (SizeMode)
            {
                case PictureBoxSizeMode.Normal:
                    // 原始尺寸，左上角对齐
                    ctx.Draw(_image,
                        new Vector2(contentArea.X, contentArea.Y),
                        srcRect, TintColor, 0f, Vector2.Zero,
                        1f, Flip, 0f);
                    break;

                case PictureBoxSizeMode.StretchImage:
                    // 拉伸填满（不保持比例）
                    ctx.Draw(_image,
                        contentArea, srcRect, TintColor,
                        0f, Vector2.Zero, Flip, 0f);
                    break;

                case PictureBoxSizeMode.CenterImage:
                    // 居中，原始尺寸
                    float cx = contentArea.X + (contentArea.Width - srcRect.Width) / 2f;
                    float cy = contentArea.Y + (contentArea.Height - srcRect.Height) / 2f;
                    ctx.Draw(_image,
                        new Vector2(cx, cy),
                        srcRect, TintColor, 0f, Vector2.Zero,
                        1f, Flip, 0f);
                    break;

                case PictureBoxSizeMode.Zoom:
                    // 保持比例缩放至完全包含（contain）
                    float scaleX = (float)contentArea.Width / srcRect.Width;
                    float scaleY = (float)contentArea.Height / srcRect.Height;
                    float scale = Math.Min(scaleX, scaleY);
                    int dw = (int)(srcRect.Width * scale);
                    int dh = (int)(srcRect.Height * scale);
                    float zx = contentArea.X + (contentArea.Width - dw) / 2f;
                    float zy = contentArea.Y + (contentArea.Height - dh) / 2f;
                    ctx.Draw(_image,
                        new Vector2(zx, zy),
                        srcRect, TintColor, 0f, Vector2.Zero,
                        scale, Flip, 0f);
                    break;

                case PictureBoxSizeMode.AutoSize:
                    // AutoSize 下 Size 已跟随图片，直接左上角绘制
                    ctx.Draw(_image,
                        new Vector2(Bounds.X + Padding, Bounds.Y + Padding),
                        srcRect, TintColor, 0f, Vector2.Zero,
                        1f, Flip, 0f);
                    break;
            }
        }

        /// <summary>从文件路径加载 Texture2D（PNG/JPEG）。需要 Desktop 已挂载。</summary>
        private Texture2D LoadTexture(string path)
        {
            if (string.IsNullOrEmpty(path) || Desktop == null) return null;

            try
            {
                var gd = Desktop.Core.GraphicsDevice;
                using (var stream = File.OpenRead(path))
                {
                    return Texture2D.FromStream(gd, stream);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        protected internal override void OnGotDesktop(object sender, EventArgs e)
        {
            // 控件挂载到 Desktop 后才能获取 GraphicsDevice，
            // 如果 ImagePath 在挂载前就设置了（此时 LoadTexture 返回 null），此处重试加载。
            if (_image == null && !string.IsNullOrEmpty(_imagePath))
            {
                _image = LoadTexture(_imagePath);
                _ownsTexture = _image != null;
            }
            base.OnGotDesktop(sender, e);
        }
    }
}
