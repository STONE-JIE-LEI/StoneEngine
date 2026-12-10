using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Rendering.Sprites;
using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 文本渲染组件：在场景中以世界坐标绘制一段文字。
    /// </summary>
    /// <remarks>
    /// 设计要点（与 <see cref="Sprites.Sprite"/> 平行）：
    /// <list type="bullet">
    /// <item>渲染逻辑提取到 <see cref="TextRenderable"/>（纯渲染对象，非 Component），
    ///       本类通过组合模式委托全部文本属性和渲染方法。</item>
    /// <item>位置/旋转/缩放采用与 Sprite 一致的"Node.Transform + 组件本地偏移"组合：
    ///       <c>WorldX = MountNode.Transform.GetWorldXxx2D() + 本地 X</c>。
    ///       BeforeSubmitRenderCall 中将世界变换同步到 <see cref="_core"/>。</item>
    /// <item>对齐通过 <see cref="Pivot"/> (0~1) 与 <see cref="HorizontalAlignment"/> /
    ///       <see cref="VerticalAlignment"/> 枚举双向联动。</item>
    /// <item>多行：Value 中的 '\n' 会被分行渲染，整块文本按刚体变换。</item>
    /// <item>基础特效（描边/阴影/发光）通过 <see cref="Effects"/> 配置，
    ///       由引擎内置文本基础着色器实现。</item>
    /// </list>
    /// </remarks>
    public class Text : RenderableComponent<TextRenderer>, ITextRenderable
    {
        // ==================== 组合核心 ====================
        private readonly TextRenderable _core = new TextRenderable();

        // ==================== 属性：内容（委托 _core） ====================

        /// <summary>
        /// 字体资源名（编辑器场景资产序列化用；空时编辑器/预览场景注入内置默认字体以便显示）。
        /// 运行时游戏代码可直接置 <see cref="Font"/>。
        /// </summary>
        [SceneProperty(Category = "Text", Label = "字体", Order = 10, AssetType = ScenePropertyAssetType.Font)]
        public string? FontName { get; set; }

        /// <summary>
        /// 字体字号（像素，默认 16）。改字号会按新尺寸<b>重新加载字体</b> ——
        /// 位图字体按字号重栅格化，比拉伸 <see cref="Scale"/> 清晰得多。
        /// <para>由 <c>SceneFontBinder</c> 在装载时据此加载；编辑器里改完会立即重载。</para>
        /// </summary>
        [SceneProperty(Category = "Text", Label = "字号", Order = 12, Min = 4, Max = 256, Step = 1)]
        public float FontSize { get; set; } = 16f;

        /// <summary>
        /// 当前使用的字体。可为 null。接受 <see cref="MonoGameSpriteFont"/> 或
        /// <see cref="FontStashSharpFont"/>。
        /// </summary>
        public IFont Font
        {
            get => _core.Font;
            set => _core.Font = value;
        }

        /// <summary>要渲染的文本内容。'\n' 触发分行渲染。</summary>
        [SceneProperty(Category = "Text", Label = "内容", Order = 11)]
        public string Value
        {
            get => _core.Value;
            set => _core.Value = value;
        }

        /// <summary>文字颜色 tint。最终输出颜色 = Color * Opacity。</summary>
        [SceneProperty(Category = "Text", Label = "颜色", Order = 20)]
        public Color Color
        {
            get => _core.Color;
            set => _core.Color = value;
        }

        /// <summary>不透明度 [0,1]。</summary>
        [SceneProperty(Category = "Text", Label = "不透明度", Order = 21, Min = 0, Max = 1, Step = 0.05)]
        public float Opacity
        {
            get => _core.Opacity;
            set => _core.Opacity = value;
        }

        // ==================== 属性：本地变换（委托 _core） ====================

        [SceneProperty(Category = "Text", Label = "偏移", Order = 50)]
        public Vector2 Position
        {
            get => _core.Position;
            set => _core.Position = value;
        }

        public Vector2 WorldPosition
            => MountNode.Transform.GetWorldPosition2D() + _core.Position;

        [SceneProperty(Category = "Text", Label = "旋转", Order = 51)]
        public float Rotation
        {
            get => _core.Rotation;
            set => _core.Rotation = value;
        }

        public float WorldRotation
            => MountNode.Transform.GetWorldRotation2D() + _core.Rotation;

        [SceneProperty(Category = "Text", Label = "缩放", Order = 52)]
        public Vector2 Scale
        {
            get => _core.Scale;
            set => _core.Scale = value;
        }

        public Vector2 WorldScale
            => MountNode.Transform.GetWorldScale2D() * _core.Scale;

        // ==================== 属性：对齐 / 锚点（委托 _core） ====================

        /// <summary>
        /// 锚点（0~1，相对于 MeasureString 的尺寸）。
        /// <para>
        /// ★ 与 <see cref="HorizontalAlignment"/> / <see cref="VerticalAlignment"/> <b>双向联动</b>：
        /// <c>Pivot</c> 的 setter 会反推两个对齐枚举；反过来设置对齐枚举也会改写 <c>Pivot.X/Y</c>。
        /// 故两边都声明了 <see cref="ScenePropertyAttribute.SyncProperties"/> —— 编辑器写完实况组件后
        /// 会把派生属性的新值补写回文档，检查器（编辑模式优先读文档）立刻能看到联动结果。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Text", Label = "轴心", Order = 30, Min = 0, Max = 1, Step = 0.01,
            SyncProperties = new[] { nameof(HorizontalAlignment), nameof(VerticalAlignment) })]
        public Vector2 Pivot
        {
            get => _core.Pivot;
            set => _core.Pivot = value;
        }

        /// <summary>水平对齐：Left/Center/Right 对应 Pivot.X = 0/0.5/1。</summary>
        [SceneProperty(Category = "Text", Label = "水平对齐", Order = 31,
            SyncProperties = new[] { nameof(Pivot) })]
        public TextHorizontalAlignment HorizontalAlignment
        {
            get => _core.HorizontalAlignment;
            set => _core.HorizontalAlignment = value;
        }

        /// <summary>垂直对齐：Top/Center/Bottom 对应 Pivot.Y = 0/0.5/1。</summary>
        [SceneProperty(Category = "Text", Label = "垂直对齐", Order = 32,
            SyncProperties = new[] { nameof(Pivot) })]
        public TextVerticalAlignment VerticalAlignment
        {
            get => _core.VerticalAlignment;
            set => _core.VerticalAlignment = value;
        }

        /// <summary>水平/垂直翻转（与 <see cref="Sprites.Sprite.SpriteEffects"/> 同一套语义）。</summary>
        [SceneProperty(Category = "Text", Label = "翻转", Order = 40)]
        public SpriteEffects SpriteEffects
        {
            get => _core.SpriteEffects;
            set => _core.SpriteEffects = value;
        }

        // ==================== 属性：渲染配置（委托 _core） ====================

        /// <summary>
        /// 文本渲染配置（排序模式 / 采样预设）。检查器里作为<b>嵌套「渲染配置」组</b>展开，随场景落盘。
        /// <para>其余状态（混合/深度/光栅/变换矩阵）沿用引擎默认，不适合逐字段编辑，故不暴露。</para>
        /// </summary>
        [SceneProperty(Category = "Text", Label = "渲染配置", Order = 95)]
        public TextRenderConfiguration RenderConfiguration
        {
            get => _core.RenderConfiguration;
            set => _core.RenderConfiguration = value;
        }

        public Tex2DMaterial Material
        {
            get => _core.Material;
            set => _core.Material = value;
        }

        // ==================== 材质纹理槽（内联在 Text 上，按资源名引用）====================
        //
        // 设计与 Sprite.MaterialXXX 完全同构：Tex2DMaterial 的槽是 GPU 资源进不了检查器，
        // 内联一组「资源名」属性走同一条通道（编辑器下拉 + 场景构建后按名绑定）。
        // ★ 与 Sprite 的差异：Text 不参与法线/自发光烘焙管线（无 INormalBakeable/IEmissiveBakeable），
        //   故不暴露 Normal/Emissive 槽 —— 没有消费方的属性就是静默失效属性，不给。
        //   主贴图槽语义同 Sprite：设置后经回退链（MainTex→Texture→SpriteTexture）绑进自定义 shader，
        //   覆盖字体图集采样（高级用法）；不设时字形采样交给 SpriteBatch/字体图集自动机制。

        /// <summary>
        /// 「是否已添加材质」：检查器据此决定是否显示可展开的「材质」子面板（未添加时只给一个「＋ 添加材质」）。
        /// <para>与 <see cref="HasMaterial"/> 的区别：本字段是<b>显式意图</b>，可在什么都没设时先打开面板。</para>
        /// </summary>
        [SceneProperty(Category = "Text", Label = "材质", Order = 96)]
        public bool MaterialEnabled { get; set; }

        /// <summary>
        /// 该 Text 当前是否"有材质"：显式打开过（<see cref="MaterialEnabled"/>），
        /// 或任一材质引用非空 —— 后者兼容<b>没有该字段的旧场景</b>（旧档里材质字段有值、开关缺省为 false）。
        /// </summary>
        public bool HasMaterial => MaterialEnabled
            || !string.IsNullOrEmpty(MaterialMainTextureName)
            || !string.IsNullOrEmpty(MaterialShaderName)
            || (_materialParams != null && _materialParams.Count > 0);

        /// <summary>材质主贴图资源名（可选）。设置后作为自定义 shader 的主纹理（回退链 MainTex→Texture→SpriteTexture）；空 = 字形采样走字体图集。</summary>
        [SceneProperty(Category = "Text", Label = "主贴图", Order = 96, AssetType = ScenePropertyAssetType.Texture)]
        public string? MaterialMainTextureName { get; set; }

        /// <summary>
        /// 材质着色器资源名（工程 <c>Content/Shaders/**/*.fx</c> 的相对路径；空 = 不用自定义着色器）。
        /// <para>设置后 TextRenderer 走「内置 + 自定义」1+1 叠加渲染：自定义着色器决定文本基础外观，
        /// 内置基础着色器（描边/阴影/发光）始终在第二遍合成、无法被移除。</para>
        /// </summary>
        [SceneProperty(Category = "Text", Label = "着色器", Order = 96, AssetType = ScenePropertyAssetType.Shader)]
        public string? MaterialShaderName { get; set; }

        /// <summary>材质纹理槽的寻址（供绑定器用；字符串槽位易写错，收敛成枚举）。</summary>
        public enum MaterialTextureSlot
        {
            /// <summary>主贴图（不设时字形采样走字体图集）。</summary>
            Main,
        }

        /// <summary>
        /// 按槽位绑定材质纹理（由 <c>SceneTextureBinder</c> 在场景构建后按资源名解析调用）。
        /// <para>传 null 表示该槽置空。首次写入时惰性创建材质实例。</para>
        /// </summary>
        public void SetMaterialTexture(MaterialTextureSlot slot, Texture2D? texture)
        {
            var material = _core.Material ??= new Tex2DMaterial();
            switch (slot)
            {
                case MaterialTextureSlot.Main: material.MainTexture = texture; break;
            }
        }

        /// <summary>
        /// 绑定材质着色器（由 binder 在场景构建后按 <see cref="MaterialShaderName"/> 解析调用）。
        /// 传 null 表示<b>清空</b>（与 Sprite 同款：否则检查器改回「（无）」后画面仍被旧 shader 接管）。
        /// </summary>
        public void SetMaterialShader(Shader.Shader? shader)
        {
            if (_core.Material == null)
            {
                if (shader == null) return;   // 没有材质、也没有要设的 → 无事可做
                _core.Material = new Tex2DMaterial();
            }
            _core.Material.Shader = shader;   // 传 null 会同时清掉 Material.Effect
            if (shader == null) _appliedMaterialParams.Clear();
            ApplyMaterialParams();            // shader 就位后立刻按它的参数表解析参数
        }

        /// <summary>本 Text 经 <see cref="MaterialParams"/> 写入过 Effect 的参数名（用于"清除即还原默认"）。</summary>
        private readonly HashSet<string> _appliedMaterialParams = new(StringComparer.Ordinal);

        /// <summary>
        /// 材质着色器参数（<c>name=value</c> 文本，一行一个；类型由 shader 参数表决定，与 Sprite 同一约定）。
        /// </summary>
        [SceneProperty(Category = "Text", Label = "参数", Order = 96)]
        public List<string> MaterialParams
        {
            get => _materialParams;
            set
            {
                _materialParams = value ?? new List<string>();
                // 编辑期改参数也立即生效（若 shader 已绑定）；装载期由 SetMaterialShader 后再调一次
                ApplyMaterialParams();
            }
        }
        private List<string> _materialParams = new();

        /// <summary>
        /// 按 shader 的<b>实际参数表</b>解析并写入材质参数字典
        /// （由 <see cref="MaterialParams"/> 的 setter 与 <see cref="SetMaterialShader"/> 调用）。
        /// 条目解析/值类型推断/清除还原全部复用 <see cref="Sprites.Sprite"/> 的纯函数实现。
        /// </summary>
        public void ApplyMaterialParams()
        {
            var material = _core.Material;
            if (material?.Shader == null) return;
            var shader = material.Shader;
            string effectName = shader.DisplayName;

            var provided = new List<string>();
            foreach (string e in _materialParams)
                if (Sprites.Sprite.TryParseParamEntry(e, out string pn, out _, out _)) provided.Add(pn);

            // ① 被清除的参数必须"还原默认值"（只删字典的话 cbuffer 仍保留旧值——Sprite 踩过的坑）
            int reverted = 0;
            foreach (string gone in Sprites.Sprite.ClearedParamNames(_appliedMaterialParams, provided))
            {
                if (shader.TryGetParameterDefault(gone, out object? def) && def != null)
                    material.Parameters[gone] = def;
                else
                    material.Parameters.Remove(gone);
                _appliedMaterialParams.Remove(gone);
                reverted++;
            }

            // ② 写入 / 更新当前项
            int applied = 0;
            foreach (string entry in _materialParams)
            {
                if (!Sprites.Sprite.TryParseParamEntry(entry, out string name, out _, out string text))
                {
                    DebugLog.Warn($"[Text] 材质参数项「{entry}」格式非法（应为 name=value），已跳过");
                    continue;
                }
                var param = shader.Effect.Parameters[name];
                if (param == null)
                {
                    DebugLog.Warn($"[Text] 材质参数「{name}」不存在于着色器 {effectName}（检查 HLSL 参数名，已跳过）");
                    continue;
                }
                // 分量数 = RowCount × ColumnCount（非 Elements.Count，见 Sprite 同款注释）
                int components = param.RowCount * param.ColumnCount;
                object? value = Sprites.Sprite.ParseParamValue(text, param.ParameterType, components);
                if (value == null)
                {
                    DebugLog.Warn($"[Text] 材质参数「{name}」解析失败（类型 {param.ParameterType}，{components} 分量，值「{text}」，已跳过）");
                    continue;
                }
                material.Parameters[name] = value;
                _appliedMaterialParams.Add(name);
                applied++;
            }

            if (applied > 0 || reverted > 0)
                DebugLog.Info($"[Text] 材质参数：应用 {applied} 项" +
                              (reverted > 0 ? $"，还原默认 {reverted} 项" : "") +
                              $" → 着色器「{effectName}」");
        }

        /// <summary>
        /// 文本基础特效配置（描边/阴影/发光/渐变），由引擎内置文本基础着色器消费。
        /// <para>
        /// ★ 标了 <see cref="ScenePropertyAttribute"/> ⇒ 检查器里作为<b>嵌套对象</b>展开，
        /// 逐项编辑（复选框 / 取色器 / 拖拽）并随场景落盘；各字段本身也各自标注了
        /// <see cref="ScenePropertyAttribute"/>（嵌套编辑器只收录带标注的成员）。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Text", Label = "特效", Order = 90)]
        public TextEffects Effects
        {
            get => _core.Effects;
            set => _core.Effects = value;
        }

        // ==================== 事件（委托 _core） ====================

        public event TextRenderableEventHandler BeforeSubmitRenderCalled
        {
            add => _core.BeforeSubmitRenderCalled += value;
            remove => _core.BeforeSubmitRenderCalled -= value;
        }

        public event EventHandler<EventArgs> Initialized;

        // ==================== 生命周期 ====================

        public Text()
        {
            Layer = RenderLayer.Default;
            Order = 0;
            Depth = 0f;
            Visible = true;
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            _core.OnInitialized(this, EventArgs.Empty);
            OnInitialized(this, EventArgs.Empty);
        }

        // ==================== 文本测量（委托 _core） ====================

        /// <summary>
        /// 获取当前 Font+Value 的测量尺寸（像素）。
        /// </summary>
        public virtual Vector2 GetMeasuredSize()
        {
            return _core.GetMeasuredSize();
        }

        /// <summary>根据 Pivot 与测量尺寸计算 DrawString 的 origin 参数。</summary>
        public virtual Vector2 GetOrigin()
        {
            return _core.GetOrigin();
        }

        // ==================== 渲染回调 ====================

        /// <summary>
        /// 把 <c>Node.Transform</c> 的世界变换同步进渲染核心（世界位置 / 缩放 / 旋转 + Depth）。
        /// <para>
        /// ★ 渲染前（<see cref="BeforeSubmitRenderCall"/>）与<b>提交时</b>（<see cref="SubmitRenderCall"/>）
        /// <b>各调一次</b>。以前只在前者里同步 —— 那是"拷贝到 <c>_core.WorldPosition</c>"的做法，
        /// 绘制时读的是这份副本；只要渲染器没走那个钩子（被剔除 / 换渲染路径 / 钩子顺序变化），
        /// 提交时用的就是<b>上一帧甚至 (0,0)</b> 的世界坐标，表现为"文本位置不跟随节点 Transform"。
        /// 对照：<see cref="Sprites.Sprite.WorldPosition"/> 是<b>即时计算</b>的属性，所以 Sprite 从不脱节。
        /// </para>
        /// </summary>
        public virtual void SyncWorldTransform()
        {
            var node = MountNode;
            if (node == null) return;   // 未挂载：保持现值（不再 NRE）
            _core.WorldPosition = node.Transform.GetWorldPosition2D() + _core.Position;
            _core.WorldScale = node.Transform.GetWorldScale2D() * _core.Scale;
            _core.WorldRotation = node.Transform.GetWorldRotation2D() + _core.Rotation;
            _core.Depth = Depth;
        }

        /// <summary>
        /// 渲染器在 Begin 之后、SubmitRenderCall 之前调用。
        /// 此处同步世界变换（Node.Transform + 本地偏移）和 Depth 到 _core。
        /// </summary>
        public virtual void BeforeSubmitRenderCall(TextRenderConfiguration configuration)
        {
            SyncWorldTransform();
            // 委托给 _core（触发 BeforeSubmitRenderCalled 事件）
            _core.BeforeSubmitRenderCall(configuration);
        }

        /// <summary>
        /// 提交实际绘制调用。渲染器已 Begin 完 SpriteBatch，委托给 _core 执行 DrawString。
        /// <para>★ 提交前<b>再同步一次</b>世界变换：不依赖渲染器是否调过 <see cref="BeforeSubmitRenderCall"/>。</para>
        /// </summary>
        public virtual void SubmitRenderCall(TextRenderContext context, GameTime gameTime)
        {
            SyncWorldTransform();
            _core.SubmitRenderCall(context, gameTime);
        }

        protected internal virtual void OnInitialized(object sender, EventArgs e)
        {
            Initialized?.Invoke(sender, e);
        }
    }
}
