using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Nodes;


namespace StoneEngine.Rendering.Lighting
{
    /// <summary>
    /// 平行光：无位置概念的全局方向光（如太阳光）。光强不随距离衰减（<see cref="AttenuationType"/> 恒为 None），
    /// 只沿 <see cref="Direction"/> 方向照亮场景。支持颜色、照度（lux）、色温与归一化强度，
    /// 通过 <see cref="WriteToEffect"/> 把方向写入 shader 数组参数。
    /// </summary>
    public class DirectionalLight : RenderableComponent<Light2DRenderer>, ILight2D
    {
        private float _illumination = 1.0f;
        private float _intensity = 1.0f;
        private float _referenceLux = 1000f;
        private float _maximumReferenceLux = 2000f;
        private float _minimumReferenceLux = 100f;
        private float _colorTemperature = 6500f;
        private float _shadowStrength = 1.0f;
        private float _shadowSoftness = 0.15f;
        private float _shadowDensity = 1.0f;

        private Vector2 _direction = Vector2.UnitY;

        /// <summary>构造平行光：Lighting 图层、白色、照度 1000 lux、色温 6500K、默认朝下（UnitY）。</summary>
        public DirectionalLight()
        {
            // 与 Light2DComponent 保持一致：必须设置 Layer 和 Visible，否则 RenderManager 不会收集它
            Layer = RenderLayer.Lighting;
            Color = Color.White;
            SetIllumination(1000f);
            SetColorTemperature(6500f);
            Visible = true;
        }

        // LightRegistry 生命周期（与 Light2DComponent 完全对等）：
        // Mount 注册 / Disposing 注销；Enabled 过滤交给 BatchRender。
        public override void Mount(Node node)
        {
            base.Mount(node);
            if (node != null)
                LightRegistry.Register(this);
        }

        protected override void Disposing(bool isDisposing)
        {
            LightRegistry.Unregister(this);
            base.Disposing(isDisposing);
        }

        /// <summary>光照方向（单位向量；赋值时自动归一化）。</summary>
        [SceneProperty(Category = "光照方向", Label = "方向", Order = 5,
            HoverTip = "光的<b>传播方向</b>（例如 (0,1) = 从上往下照）。影子沿该方向投出；零向量回退为朝下。")]
        public Vector2 Direction
        {
            get { return _direction; }
            set
            {
                // ★ 零向量归一化会得到 NaN，进而污染整条光照矩阵（画面全黑且无报错）。
                _direction = value.LengthSquared() < 1e-8f ? Vector2.UnitY : Vector2.Normalize(value);
            }
        }

        /// <summary>灯色（与色温合成最终颜色）。</summary>
        [SceneProperty]
        public Color Color { get; set; }

        /// <summary>最终颜色（色温 × 手动颜色）。</summary>
        public Color FinalColor { get { return CalculateFinalColor(); } }

        /// <summary>照度（lux）。</summary>
        [SceneProperty(SetterMethod = nameof(SetIllumination))]
        public float Illumination { get { return _illumination; } }

        /// <summary>归一化强度（lux / 参考照度）。</summary>
        public float Intensity { get { return _intensity; } }

        /// <summary>色温（开尔文）。</summary>
        [SceneProperty(SetterMethod = nameof(SetColorTemperature))]
        public float ColorTemperature { get { return _colorTemperature; } }

        /// <summary>参考照度（强度换算基准）。</summary>
        public float ReferenceLux
        {
            get { return _referenceLux; }
            set
            {
                if (value < MinimumReferenceLux || value > MaximumReferenceLux)
                {
                    throw new ArgumentException($"Invalid argument value '{value}': The reference brightness value must be within the set range of [{_minimumReferenceLux}, {+MaximumReferenceLux}].");
                }
                _referenceLux = value;
            }
        }

        /// <summary>参考照度上限。</summary>
        public float MaximumReferenceLux
        {
            get { return _maximumReferenceLux; }
            set
            {
                _maximumReferenceLux = value;
            }
        }

        /// <summary>参考照度下限（必须 &gt; 0）。</summary>
        public float MinimumReferenceLux
        {
            get { return _minimumReferenceLux; }
            set
            {
                if (value <= 0)
                {
                    throw new ArgumentException($"Invalid argument value '{value}': The minimum reference light intensity value must be greater than 0.");
                }
                _minimumReferenceLux = value;
            }
        }

        /// <summary>平行光不衰减（恒为 <see cref="LightAttenuationType.None"/>，赋值被忽略）。</summary>
        public LightAttenuationType AttenuationType 
        { 
            get { return LightAttenuationType.None; }
            set { }
        }

        /// <summary>
        /// 是否投射动态阴影（默认开启；所有像素沿光照反方向平行步进，影子彼此平行）。
        /// 实际生效还取决于 <see cref="Light2DRenderer.ShadowQuality"/> 与阴影灯数量上限。
        /// </summary>
        [SceneProperty(Category = "阴影", Label = "投射阴影", Order = 9)]
        public bool CastsShadow { get; set; } = true;

        /// <summary>阴影不透明度（0~1，赋值时钳位。0 = 阴影不衰减该光源贡献，1 = 阴影区域内完全消失）。</summary>
        [SceneProperty(Category = "阴影", Label = "不透明度", Min = 0f, Max = 1f, Step = 0.05f, Order = 10,
            HoverTip = "0 = 阴影区域完全不受影响；1 = 阴影内该光源贡献完全消失。")]
        public float ShadowStrength
        {
            get { return _shadowStrength; }
            set { _shadowStrength = Math.Clamp(value, 0f, 1f); }
        }

        /// <summary>半影柔度（0~1，赋值时钳位。0 = 硬阴影；相对平行光步进距离的比例）。</summary>
        [SceneProperty(Category = "阴影", Label = "半影柔度", Min = 0f, Max = 1f, Step = 0.05f, Order = 12,
            HoverTip = "0 = 硬边；越大阴影边缘越柔（按步进距离展开）。")]
        public float ShadowSoftness
        {
            get { return _shadowSoftness; }
            set { _shadowSoftness = Math.Clamp(value, 0f, 1f); }
        }

        /// <summary>阴影密度/吸收率（0~1，赋值时钳位。0 = 完全不吸光；1 = 每层遮挡体完全吸收；中间值 = Beer-Lambert 透光率累积，越深的遮挡体越暗）。</summary>
        [SceneProperty(Category = "阴影", Label = "密度", Min = 0f, Max = 1f, Step = 0.05f, Order = 11,
            HoverTip = "Beer-Lambert 吸收率：越低越像半透明遮挡物，多层叠加逐渐变暗。")]
        public float ShadowDensity
        {
            get { return _shadowDensity; }
            set { _shadowDensity = Math.Clamp(value, 0f, 1f); }
        }

        /// <summary>设置色温（开尔文）。</summary>
        /// <param name="kelvin">色温值。</param>
        public void SetColorTemperature(float kelvin)
        {
            _colorTemperature = kelvin;
        }

        /// <summary>设置照度（lux）并同步归一化强度。</summary>
        /// <param name="lux">照度值。</param>
        public void SetIllumination(float lux)
        {
            _illumination = lux;
            _intensity = lux / ReferenceLux;
        }

        /// <summary>把光照方向写入 shader 数组参数（"Directions"）。</summary>
        /// <param name="parameters">数组参数集合。</param>
        /// <param name="index">写入下标。</param>
        public void WriteToEffect(EffectArrayParameterCollection parameters, int index)
        {
            parameters.Get<EffectArrayParameter<Vector4>>("Directions")[index] = new Vector4(Direction.X, Direction.Y, 0, 0);
        }

        private Color CalculateFinalColor()
        {
            // 1. 色温转 RGB
            Color tempColor = ColorFromTemperature(_colorTemperature);

            // 2. 与手动颜色混合
            Color mixed = MultiplyColors(tempColor, Color);

            // 3. 乘以强度
            float r = mixed.R;
            float g = mixed.G;
            float b = mixed.B;

            // 4. 钳位并返回
            return new Color(r, g, b, mixed.A);
        }

        private static Color ColorFromTemperature(float kelvin)
        {
            float temp = kelvin / 100f;
            float r, g, b;

            // 红色分量
            if (temp <= 66)
            {
                r = 255;
            }
            else
            {
                r = 329.698727446f * MathF.Pow(temp - 60, -0.1332047592f);
            }

            // 绿色分量
            if (temp <= 66)
            {
                g = 99.4708025861f * MathF.Log(temp) - 161.1195681661f;
            }
            else
            {
                g = 288.1221695283f * MathF.Pow(temp - 60, -0.0755148492f);
            }

            // 蓝色分量
            if (temp >= 66)
            {
                b = 255;
            }
            else if (temp <= 19)
            {
                b = 0;
            }
            else
            {
                b = 138.5177312231f * MathF.Log(temp - 10) - 305.0447927307f;
            }
            return new Color(Math.Clamp(r / 255f, 0f, 1f), Math.Clamp(g / 255f, 0f, 1f), Math.Clamp(b / 255f, 0f, 1f), 1f);
        }

        private static Color MultiplyColors(Color a, Color b)
        {
            return new Color(a.R * b.R, a.G * b.G, a.B * b.B, a.A * b.A);
        }
    }
}
