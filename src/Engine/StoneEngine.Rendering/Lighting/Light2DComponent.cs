using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.Rendering.Lighting
{
    /// <summary>
    /// 2D 光源组件抽象基类：把 <see cref="ILight2D"/> 光照数据与 <see cref="RenderableComponent{T}"/>
    /// 渲染能力结合。提供颜色、照度（lux）、强度、色温、衰减类型与位置/缩放/旋转（世界合成），
    /// 并由 <see cref="Light2DRenderer"/> 负责绘制。子类（<see cref="PointLight"/> / <see cref="SpotLight"/> /
    /// <see cref="DirectionalLight"/> / <see cref="TextureLight"/>）实现 <see cref="WriteToEffect"/> 补充各自参数。
    /// </summary>
    /// <typeparam name="T">匹配渲染器类型。</typeparam>
    public abstract class Light2DComponent<T> : RenderableComponent<T>, ITransform2DRenderable, ILight2D, IPositionalLight2D where T : IRenderer
    {
        float _illumination = 1.0f;
        float _intensity = 1.0f;
        float _referenceLux = 1000f;
        float _maximumReferenceLux = 2000f;
        float _minimumReferenceLux = 100f;
        float _colorTemperature = 6500f;
        bool _castsShadow = true;
        float _shadowStrength = 1.0f;
        float _shadowDensity = 1.0f;
        float _shadowSoftness = 0.15f;

        /// <summary>灯色（与色温合成最终颜色）。</summary>
        [SceneProperty]
        public Color Color { get; set; }

        /// <summary>最终颜色（色温 × 手动颜色）。</summary>
        public Color FinalColor { get { return CalculateFinalColor(); } }

        /// <summary>色温（开尔文）。</summary>
        [SceneProperty(SetterMethod = nameof(SetColorTemperature))]
        public float ColorTemperature { get { return _colorTemperature; } }

        /// <summary>照度（lux）。</summary>
        [SceneProperty(SetterMethod = nameof(SetIllumination))]
        public float Illumination { get { return _illumination; } }

        /// <summary>归一化强度（lux / 参考照度）。</summary>
        public float Intensity { get { return _intensity; } }

        /// <summary>参考照度（lux，强度换算基准；必须在 [<see cref="MinimumReferenceLux"/>, <see cref="MaximumReferenceLux"/>] 内）。</summary>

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

        /// <summary>参考照度上限（默认 2000 lux）。</summary>
        public float MaximumReferenceLux
        {
            get { return _maximumReferenceLux; }
            set
            {
                _maximumReferenceLux = value;
            }
        }

        /// <summary>参考照度下限（默认 100 lux，必须 &gt; 0）。</summary>
        public float MinimumReferenceLux
        {
            get { return _minimumReferenceLux; }
            set
            {
                if(value <= 0)
                {
                    throw new ArgumentException($"Invalid argument value '{value}': The minimum reference light intensity value must be greater than 0.");
                }
                _minimumReferenceLux = value;
            }
        }

        /// <summary>本地位置。</summary>
        [SceneProperty]
        public Vector2 Position { get; set; }
        
        /// <summary>世界位置（经节点 Transform 合成）。</summary>
        public virtual Vector2 WorldPosition 
        {
            get 
            {
                return Vector2.Transform(Position, MountNode.Transform.GetWorldMatrix());
            } 
        }

        /// <summary>本地缩放（对点光即光半径）。</summary>
        [SceneProperty]
        public Vector2 Scale { get; set; }
        
        /// <summary>世界缩放（节点世界缩放 × 本地缩放）。</summary>
        public virtual Vector2 WorldScale { get { return MountNode.Transform.GetWorldScale2D() * Scale; } }

        /// <summary>本地旋转（弧度）。</summary>
        [SceneProperty]
        public float Rotation { get; set; }
        
        /// <summary>世界旋转（弧度，含节点旋转）。</summary>
        public virtual float WorldRotation { get { return MountNode.Transform.GetWorldRotation2D() + Rotation; } }

        /// <summary>朝向向量（由世界旋转角导出，用于聚光方向等）。</summary>
        public virtual Vector2 Direction
        {
            get
            {
                return new Vector2(MathF.Cos(WorldRotation), MathF.Sin(WorldRotation));
            }
        }

        /// <summary>衰减类型（默认平方衰减）。</summary>
        public virtual LightAttenuationType AttenuationType { get; set; } = LightAttenuationType.Quadratic;

        /// <summary>
        /// 是否投射动态阴影（默认开启；被 ShadowCasterRegistry 中的遮挡体遮挡）。
        /// 实际生效还取决于 <see cref="Light2DRenderer.ShadowQuality"/> 与阴影灯数量上限。
        /// </summary>
        [SceneProperty(Category = "阴影", Label = "投射阴影", Order = 9)]
        public bool CastsShadow { get { return _castsShadow; } set { _castsShadow = value; } }

        /// <summary>阴影不透明度（0~1，赋值时钳位。0 = 阴影不衰减该光源贡献，1 = 阴影区域内完全消失）。</summary>
        [SceneProperty(Category = "阴影", Label = "不透明度", Min = 0f, Max = 1f, Step = 0.05f, Order = 10,
            HoverTip = "0 = 阴影区域完全不受影响；1 = 阴影内该光源贡献完全消失。")]
        public float ShadowStrength
        {
            get { return _shadowStrength; }
            set { _shadowStrength = Math.Clamp(value, 0f, 1f); }
        }

        /// <summary>
        /// 阴影密度/吸收率（0~1，赋值时钳位。
        /// 0 = 遮挡体完全不吸光；1 = 每个采样点若完全遮挡则完全吸光；
        /// 中间值 = Beer-Lambert 透光率累积，薄墙/前排墙只部分挡光，越深越暗）。
        /// </summary>
        [SceneProperty(Category = "阴影", Label = "密度", Min = 0f, Max = 1f, Step = 0.05f, Order = 11,
            HoverTip = "Beer-Lambert 吸收率：越低越像半透明遮挡物，多层叠加逐渐变暗。")]
        public float ShadowDensity
        {
            get { return _shadowDensity; }
            set { _shadowDensity = Math.Clamp(value, 0f, 1f); }
        }

        /// <summary>半影柔度（0~1，赋值时钳位。0 = 硬阴影；相对光源屏幕半径的比例）。</summary>
        [SceneProperty(Category = "阴影", Label = "半影柔度", Min = 0f, Max = 1f, Step = 0.05f, Order = 12,
            HoverTip = "0 = 硬边；越大阴影边缘越柔（按光源半径展开）。")]
        public float ShadowSoftness
        {
            get { return _shadowSoftness; }
            set { _shadowSoftness = Math.Clamp(value, 0f, 1f); }
        }

        /// <summary>构造光源：置于 Lighting 图层，白色、照度 350 lux、色温 6500K。</summary>
        public Light2DComponent()
        {
            Layer = RenderLayer.Lighting;
            Color = Color.White;
            Scale = Vector2.One;
            SetIllumination(350);
            SetColorTemperature(6500);
            Visible = true;
        }

        // ==================== LightRegistry 生命周期 ====================
        // 注册：Mount（挂到场景节点 → "场景声明过这盏灯"）
        // 注销：Disposing（组件被销毁 → 从全局表摘掉）
        // 注意：OnEnable/Disable 不做！LightRegistry 只关心"有没有声明过这盏灯组件"
        //       （Category A vs B/C 的区分点），不关心它当前开没开（Category B/C 内部由 BatchRender 数 effectiveCount）。

        public override void Mount(Node node)
        {
            base.Mount(node);
            // Mount 成功 = 这盏灯组件被正式挂到某个 Scene 的节点上
            //  → 进入"Category B/C"候选（场景里声明过灯）。
            // 传 node==null 属于 Unmount 语义（基类 Component.Mount 允许 null 卸载）→ 不注册。
            if (node != null)
                LightRegistry.Register(this);
        }

        protected override void Disposing(bool isDisposing)
        {
            LightRegistry.Unregister(this);
            base.Disposing(isDisposing);
        }

        /// <summary>设置照度（lux），并同步归一化强度。</summary>
        /// <param name="lux">照度值。</param>
        public void SetIllumination(float lux)
        {
            _illumination = lux;
            _intensity = lux / ReferenceLux;
        }

        /// <summary>设置色温（开尔文）。</summary>
        /// <param name="kelvin">色温值。</param>
        public void SetColorTemperature(float kelvin)
        {
            _colorTemperature = kelvin;
        }

        /// <summary>把本光源特有参数写入 shader 数组参数（子类实现）。</summary>
        /// <param name="parameters">数组参数集合。</param>
        /// <param name="index">写入下标。</param>
        public abstract void WriteToEffect(EffectArrayParameterCollection parameters, int index);

        private Color CalculateFinalColor()
        {
            // 1. 色温转 RGB
            Color tempColor = ColorFromTemperature(_colorTemperature);

            // 2. 与手动颜色混合（例如相乘或叠加）
            Color mixed = MultiplyColors(tempColor, Color);

            // 3. 乘以强度（注意：强度也可能在 shader 中乘，这里二选一。建议只在 CPU 端乘一次）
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
