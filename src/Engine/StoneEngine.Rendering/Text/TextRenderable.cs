using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Sprites;
using System;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 文本渲染逻辑核心：包含全部文本渲染属性、测量缓存、对齐转换和绘制提交逻辑。
    /// 不继承 Component，不实现 IRenderable——纯粹的可复用渲染逻辑载体。
    /// </summary>
    /// <remarks>
    /// 设计动机：Text 组件（<see cref="RenderableComponent{T}"/>）和 UI 文本控件
    /// 需要共享同一套文本渲染逻辑，但 C# 单继承约束使它们无法共同继承一个基类。
    /// 本类提取全部渲染逻辑为独立对象：
    /// <list type="bullet">
    /// <item><b>Text 组件</b>：内部组合 <see cref="TextRenderable"/>（组合模式），
    ///   委托所有文本属性/方法，SubmitRenderCall 前同步 Node.Transform 世界变换。</item>
    /// <item><b>UITextRenderable</b>：直接继承 <see cref="TextRenderable"/>，
    ///   额外实现 <see cref="ITextRenderable"/> 接口成员（IRenderable 占位 + ITransform2D 简化）。</item>
    /// </list>
    /// 世界变换策略：<see cref="WorldPosition"/>/<see cref="WorldScale"/>/<see cref="WorldRotation"/>
    /// 为可读写属性，由所有者在渲染前设置。<see cref="SyncWorldTransform"/> 提供默认同步
    /// （World = Local），UITextRenderable 直接使用；Text 组件手动设置世界值。
    /// </remarks>
    public class TextRenderable
    {
        // ==================== 字段 ====================
        private IFont _font;
        private string _value = string.Empty;
        private float _opacity = 1f;
        private Vector2 _pivot = new Vector2(0.5f, 0.5f);
        private TextHorizontalAlignment _hAlign = TextHorizontalAlignment.Center;
        private TextVerticalAlignment _vAlign = TextVerticalAlignment.Center;

        // 缓存：避免每帧重复 MeasureString（Value/Font 变化或字体度量版本变化时才重算）
        private string _measuredTextKey;
        private int _measuredFontVersion = -1;
        private Vector2 _measuredSize;
        private Tex2DMaterial _material;
        private TextEffects _effects = new TextEffects();

        // 多行缓存：按 _value 分行结果与每行宽度（与测量缓存同生命周期）
        private string _linesKey;
        private int _linesFontVersion = -1;
        private string[] _lines = Array.Empty<string>();
        private float[] _lineWidths = Array.Empty<float>();
        private float _lastLineHeight;

        // ==================== 属性：内容 ====================

        /// <summary>
        /// 当前使用的字体。可为 null（卸载或尚未注入时），渲染时自动跳过。
        /// 接受 <see cref="MonoGameSpriteFont"/>（Content Pipeline）或
        /// <see cref="FontStashSharpFont"/>（运行时 TTF）。
        /// </summary>
        public IFont Font
        {
            get => _font;
            set
            {
                if (ReferenceEquals(_font, value)) return;
                _font = value;
                InvalidateMeasureCache();
            }
        }

        /// <summary>
        /// 要渲染的文本内容。null 视为空字符串。'\n'（含 "\r\n"）触发分行渲染。
        /// </summary>
        public string Value
        {
            get => _value;
            set
            {
                var v = value ?? string.Empty;
                if (string.Equals(_value, v, StringComparison.Ordinal)) return;
                _value = v;
                InvalidateMeasureCache();
            }
        }

        /// <summary>文字颜色 tint。最终输出颜色 = Color * Opacity。</summary>
        public Color Color { get; set; } = Color.White;

        /// <summary>不透明度 [0,1]。负数抛异常。</summary>
        public float Opacity
        {
            get => _opacity;
            set
            {
                if (value < 0f)
                    throw new ArgumentException(
                        $"Invalid argument value '{value}': The opacity value must be within the range of [0, 1].");
                _opacity = value;
            }
        }

        // ==================== 属性：本地变换 ====================

        /// <summary>本地位置偏移（相对于父节点变换）。</summary>
        public Vector2 Position { get; set; }

        /// <summary>本地缩放。</summary>
        public Vector2 Scale { get; set; } = Vector2.One;

        /// <summary>本地旋转（弧度）。</summary>
        public float Rotation { get; set; }

        // ==================== 属性：世界变换（渲染前由所有者设置） ====================

        /// <summary>
        /// 世界空间位置。SubmitRenderCall 使用此值定位文本。
        /// 默认等于 <see cref="Position"/>（由 <see cref="SyncWorldTransform"/> 同步）；
        /// Text 组件在 SubmitRenderCall 前设置为 Node.Transform 世界变换 + 本地偏移。
        /// </summary>
        public Vector2 WorldPosition { get; set; }

        /// <summary>世界空间缩放。SubmitRenderCall 使用此值缩放文本。</summary>
        public Vector2 WorldScale { get; set; } = Vector2.One;

        /// <summary>世界空间旋转（弧度）。SubmitRenderCall 使用此值旋转文本。</summary>
        public float WorldRotation { get; set; }

        // ==================== 属性：对齐 / 锚点 ====================

        /// <summary>
        /// 锚点（0~1，相对于 MeasureString 的尺寸）。设置时会自动同步
        /// <see cref="HorizontalAlignment"/> / <see cref="VerticalAlignment"/> 枚举。
        /// </summary>
        public Vector2 Pivot
        {
            get => _pivot;
            set
            {
                _pivot = value;
                _hAlign = PivotToHAlign(value.X);
                _vAlign = PivotToVAlign(value.Y);
            }
        }

        /// <summary>水平对齐：Left/Center/Right 对应 Pivot.X = 0/0.5/1。</summary>
        public TextHorizontalAlignment HorizontalAlignment
        {
            get => _hAlign;
            set
            {
                _hAlign = value;
                _pivot.X = AlignToPivot(value);
            }
        }

        /// <summary>垂直对齐：Top/Center/Bottom 对应 Pivot.Y = 0/0.5/1。</summary>
        public TextVerticalAlignment VerticalAlignment
        {
            get => _vAlign;
            set
            {
                _vAlign = value;
                _pivot.Y = AlignToPivot(value);
            }
        }

        public SpriteEffects SpriteEffects { get; set; } = SpriteEffects.None;

        // ==================== 属性：渲染配置 ====================

        public TextRenderConfiguration RenderConfiguration { get; set; } = new TextRenderConfiguration
        {
            SortMode = SpriteSortMode.Deferred,
            BlendState = BlendState.AlphaBlend
        };

        public Tex2DMaterial Material
        {
            get => _material;
            set => _material = value;
        }

        /// <summary>
        /// 文本基础特效配置（描边/阴影/发光），由引擎内置文本基础着色器消费。
        /// </summary>
        public TextEffects Effects
        {
            get => _effects;
            set => _effects = value ?? new TextEffects();
        }

        /// <summary>渲染深度（SpriteBatch DrawString 的 layerDepth 参数）。</summary>
        public float Depth { get; set; }

        // ==================== 事件 ====================

        public event TextRenderableEventHandler BeforeSubmitRenderCalled;
        public event EventHandler<EventArgs> Initialized;

        // ==================== 世界变换同步 ====================

        /// <summary>
        /// 将世界变换属性同步为本地变换值（World = Local）。
        /// 无父节点变换的场景（如 UI 文本控件）直接调用即可；
        /// Text 组件不调用此方法，而是手动设置世界值（Node.Transform + 本地偏移）。
        /// </summary>
        public virtual void SyncWorldTransform()
        {
            WorldPosition = Position;
            WorldScale = Scale;
            WorldRotation = Rotation;
        }

        // ==================== 文本测量 ====================

        /// <summary>
        /// 获取当前 Font+Value 的测量尺寸（像素）。无字体或空文本返回 Zero。
        /// </summary>
        public virtual Vector2 GetMeasuredSize()
        {
            if (_font == null) return Vector2.Zero;
            if (_measuredTextKey == _value && _measuredFontVersion == _font.FontMetricsVersion) return _measuredSize;

            if (string.IsNullOrEmpty(_value))
            {
                _measuredSize = Vector2.Zero;
            }
            else
            {
                var lines = GetLines();
                float width = 0f;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (_lineWidths[i] > width) width = _lineWidths[i];
                }
                float height = lines.Length == 1
                    ? _lastLineHeight
                    : (lines.Length - 1) * _font.LineSpacing + _lastLineHeight;
                _measuredSize = new Vector2(width, height);
            }
            _measuredTextKey = _value;
            _measuredFontVersion = _font.FontMetricsVersion;
            return _measuredSize;
        }

        /// <summary>根据 Pivot 与测量尺寸计算 DrawString 的 origin 参数。</summary>
        public virtual Vector2 GetOrigin()
        {
            Vector2 measured = GetMeasuredSize();
            return new Vector2(_pivot.X * measured.X, _pivot.Y * measured.Y);
        }

        /// <summary>
        /// 获取按 '\n' 分行后的行数组（带缓存）。同时刷新每行宽度与末行高度缓存。
        /// </summary>
        protected internal string[] GetLines()
        {
            if (_font == null) return Array.Empty<string>();
            if (_linesKey == _value && _linesFontVersion == _font.FontMetricsVersion) return _lines;

            string[] raw = _value.Split('\n');
            _lines = new string[raw.Length];
            _lineWidths = new float[raw.Length];
            for (int i = 0; i < raw.Length; i++)
            {
                string line = raw[i];
                if (line.EndsWith("\r", StringComparison.Ordinal))
                {
                    line = line.Substring(0, line.Length - 1);
                }
                _lines[i] = line;
                _lineWidths[i] = line.Length == 0 ? 0f : _font.MeasureString(line).X;
            }
            string last = _lines[raw.Length - 1];
            _lastLineHeight = last.Length == 0 ? _font.LineSpacing : _font.MeasureString(last).Y;
            _linesKey = _value;
            _linesFontVersion = _font.FontMetricsVersion;
            return _lines;
        }

        /// <summary>获取指定文本的测量尺寸（使用当前字体的度量），供外部测量使用。</summary>
        public Vector2 MeasureString(string text)
        {
            return _font != null ? _font.MeasureString(text) : Vector2.Zero;
        }

        /// <summary>当前字体的标准行高（像素）。无字体时返回 0。</summary>
        public float LineSpacing => _font?.LineSpacing ?? 0f;

        private void InvalidateMeasureCache()
        {
            _measuredTextKey = null;
            _measuredFontVersion = -1;
            _measuredSize = Vector2.Zero;
            _linesKey = null;
            _linesFontVersion = -1;
        }

        // ==================== 渲染回调 ====================

        public virtual void BeforeSubmitRenderCall(TextRenderConfiguration configuration)
        {
            OnBeforeSubmitRenderCalled(this, new TextRenderableEventArgs(configuration));
        }

        public virtual void SubmitRenderCall(TextRenderContext context, GameTime gameTime)
        {
            if (_font == null || string.IsNullOrEmpty(_value)) return;

            // ── 材质主贴图绑定（与 Sprite.SubmitRenderCall 同款）──
            // 自定义 Effect 模式下 MonoGame SpriteBatch 不会自动把纹理绑到自定义命名的
            // Effect Texture 参数，须显式 SetValue + 补 ApplyPass（Pass.Apply 在本方法之前，
            // 不补的话刚设的纹理不进 GPU —— Sprite 踩过的"无论模板怎么写都黑"同源坑）。
            // 未设主贴图时不绑：字形采样交给 SpriteBatch/字体图集自动机制（官方 SpriteTexture 模板名）。
            var material = _material;
            if (material?.MainTexture != null && material.HasCustomEffect)
            {
                EffectParameter mp = material.Effect.Parameters["MainTex"];
                if (mp == null) mp = material.Effect.Parameters["Texture"];       // 兼容 BasicEffect 风格
                if (mp == null) mp = material.Effect.Parameters["SpriteTexture"]; // MonoGame 官方模板用的名字
                mp?.SetValue(material.MainTexture);
                material.Shader?.ApplyPass(Shader.ShaderParameterDefaults.DefaultPassIndex);
            }

            var lines = GetLines();
            Vector2 size = GetMeasuredSize();
            Vector2 origin = GetOrigin();
            Color tint = Color * _opacity;

            // —— 单行：一次性 DrawString ——
            if (lines.Length == 1)
            {
                context.DrawString(
                    _font,
                    lines[0],
                    WorldPosition,
                    tint,
                    WorldRotation,
                    origin,
                    WorldScale,
                    SpriteEffects,
                    Depth);
                return;
            }

            // —— 多行：整块刚体变换逐行绘制 ——
            float rotation = WorldRotation;
            Vector2 scale = WorldScale;
            float cos = MathF.Cos(rotation), sin = MathF.Sin(rotation);
            float lineSpacing = _font.LineSpacing;

            for (int i = 0; i < lines.Length; i++)
            {
                float x = _pivot.X * (size.X - _lineWidths[i]);
                Vector2 local = new Vector2(x - origin.X, i * lineSpacing - origin.Y);
                Vector2 offset = new Vector2(
                    local.X * cos * scale.X - local.Y * sin * scale.Y,
                    local.X * sin * scale.X + local.Y * cos * scale.Y);

                context.DrawString(
                    _font,
                    lines[i],
                    WorldPosition + offset,
                    tint,
                    rotation,
                    Vector2.Zero,
                    scale,
                    SpriteEffects,
                    Depth);
            }
        }

        protected internal virtual void OnBeforeSubmitRenderCalled(object sender, TextRenderableEventArgs e)
        {
            BeforeSubmitRenderCalled?.Invoke(sender, e);
        }

        protected internal virtual void OnInitialized(object sender, EventArgs e)
        {
            Initialized?.Invoke(sender, e);
        }

        // ==================== 对齐 ↔ Pivot 转换 ====================

        private static float AlignToPivot(TextHorizontalAlignment align)
            => align switch
            {
                TextHorizontalAlignment.Left => 0f,
                TextHorizontalAlignment.Center => 0.5f,
                TextHorizontalAlignment.Right => 1f,
                _ => 0.5f
            };

        private static float AlignToPivot(TextVerticalAlignment align)
            => align switch
            {
                // 引擎世界/屏幕 Y 向下：让「Top」= 文本块整体位于锚点上方（屏幕上方），
                // 「Bottom」= 整体位于锚点下方（屏幕下方）。故 Top 贴底边（pivot.Y=1）、Bottom 贴顶边（pivot.Y=0）。
                TextVerticalAlignment.Top => 1f,
                TextVerticalAlignment.Center => 0.5f,
                TextVerticalAlignment.Bottom => 0f,
                _ => 0.5f
            };

        private static TextHorizontalAlignment PivotToHAlign(float x)
        {
            if (Math.Abs(x - 0f) < 0.001f) return TextHorizontalAlignment.Left;
            if (Math.Abs(x - 0.5f) < 0.001f) return TextHorizontalAlignment.Center;
            if (Math.Abs(x - 1f) < 0.001f) return TextHorizontalAlignment.Right;
            return x < 0.5f ? TextHorizontalAlignment.Left : (x < 1f ? TextHorizontalAlignment.Center : TextHorizontalAlignment.Right);
        }

        private static TextVerticalAlignment PivotToVAlign(float y)
        {
            if (Math.Abs(y - 0f) < 0.001f) return TextVerticalAlignment.Bottom;
            if (Math.Abs(y - 0.5f) < 0.001f) return TextVerticalAlignment.Center;
            if (Math.Abs(y - 1f) < 0.001f) return TextVerticalAlignment.Top;
            return y < 0.5f ? TextVerticalAlignment.Bottom : (y < 1f ? TextVerticalAlignment.Center : TextVerticalAlignment.Top);
        }
    }
}
