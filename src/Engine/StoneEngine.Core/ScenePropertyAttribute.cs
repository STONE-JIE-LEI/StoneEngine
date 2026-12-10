using System;

namespace StoneEngine.Core
{
    /// <summary>
    /// 标记组件的 public 属性为「可被场景资产/属性检查器读写」。
    /// 编辑器 Inspector 与 <c>StoneEngine.SceneAssets</c> 仅收录带此标注且类型受支持的可写属性；
    /// 只读属性（如只 getter）不进入序列化（Inspector 只读展示）。
    /// 约定：被标注的属性需 public 且最好可写，类型限定见 <see cref="ScenePropertyReflection.IsSupportedScenePropertyType"/>。
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, Inherited = true, AllowMultiple = false)]
    public sealed class ScenePropertyAttribute : Attribute
    {
        /// <summary>检查器显示名（默认取属性名）。</summary>
        public string? Label { get; set; }

        /// <summary>
        /// 属性名旁 <c>(?)</c> 图标的悬停提示（可选）。
        /// <para>
        /// <c>null</c> / 空字符串 / <see cref="string.Empty"/> ⇒ 不显示图标、不显示 Tooltip；
        /// 非空 ⇒ 属性名后渲染 <c>(?)</c>，鼠标悬停时展示本段文字。
        /// 适用于"属性名本身难以直观推断意图"的字段（如 TileMapCollision2D.FallbackToRenderLayers）。
        /// </para>
        /// </summary>
        public string? HoverTip { get; set; }

        /// <summary>检查器分组（如 "Transform" / "Rendering" / "Physics"）。</summary>
        public string? Category { get; set; }

        /// <summary>
        /// 同组内的显示顺序（升序，默认 0）。
        /// <para>
        /// 排序键 = <c>(Category, Order, 属性名)</c> —— <b>默认 0 时行为与旧版完全一致</b>（按属性名字母序）；
        /// 需要"按语义成组排列"时（如 <c>TextEffects</c> 的描边/阴影/发光/渐变），给相邻成员填 10/11/12… 即可。
        /// </para>
        /// </summary>
        public int Order { get; set; } = 0;

        /// <summary>数值属性下限（仅数值类型生效）。</summary>
        public double Min { get; set; } = double.MinValue;

        /// <summary>数值属性上限（仅数值类型生效）。</summary>
        public double Max { get; set; } = double.MaxValue;

        /// <summary>步进（仅数值类型生效，滑动条/增减按钮用）。</summary>
        public double Step { get; set; } = 1.0;

        /// <summary>
        /// 资源引用类型（默认 None）：string 属性声明后，Inspector 将按此类型
        /// 从工程资产目录过滤对应资源下拉（如 Texture→图片、Audio→音频、TileMap→.setmx），
        /// 免去 UI 按属性名特判，任何资源型组件只需标注即可。
        /// </summary>
        public ScenePropertyAssetType AssetType { get; set; } = ScenePropertyAssetType.None;

        /// <summary>
        /// 属性启用条件（可选，通用「属性联动」元数据）：形如 <c>"PropName == Value"</c> / <c>"PropName != Value"</c>
        /// 的简单表达式，引用同组件的其它属性名。Inspector 绘制时对表达式求值，
        /// 不满足则以只读（BeginDisabled）呈现——属性仍显示、只是不可改。
        /// 枚举可写短名（<c>Union</c>）或带类型名（<c>CollisionBodyMode.Union</c>）；
        /// 也支持 <c>Body != null</c> / <c>Fixture != null</c>。
        /// 例：<c>EnabledWhen = "SizeMode != None"</c>。语法不支持则忽略该条件。
        /// </summary>
        public string? EnabledWhen { get; set; }

        /// <summary>
        /// 本属性变化后需要<b>一并同步</b>的其它属性名（通常在 setter 内部有副作用改写它们）。
        /// <para>
        /// 例：<c>Sprite.Anchor</c> 的 setter 会改写 <c>Pivot</c> —— 标上
        /// <c>SyncProperties = [nameof(Pivot)]</c> 后，编辑器写完 Anchor 会把<b>实况组件</b>里
        /// 新的 Pivot 一并写回文档，检查器（编辑模式优先读文档）立刻能看到联动结果，
        /// 不必等重载场景。
        /// </para>
        /// <para>
        /// 仅对经过编辑器属性写入路径（<c>EditorApp.ApplyPropertySilent</c>）的修改生效；
        /// 同步只有<b>一层</b>（直接写文档、不再触发 setter），不会形成循环。
        /// </para>
        /// </summary>
        public string[]? SyncProperties { get; set; }

        /// <summary>
        /// 自定义 <b>读</b>方法名（须为 public 无参实例方法，返回值可赋给属性类型）。
        /// <para>
        /// 用于属性本身不可读、或需要经过特殊换算才能读取的情形。
        /// 与 <see cref="SetterMethod"/> 一起，让「属性无 setter / 只能通过 SetXxx(...) 修改」
        /// 的引擎类型也能被检查器编辑（如光源 <c>Illumination</c> 只能经 <c>SetIllumination(float lux)</c> 设置）。
        /// </para>
        /// </summary>
        public string? GetterMethod { get; set; }

        /// <summary>
        /// 自定义 <b>写</b>方法名（须为 public 单参实例方法）。
        /// <para>
        /// ★ 这是「属性无 setter」的唯一出路：例如
        /// <c>[SceneProperty(SetterMethod = nameof(SetIllumination))] public float Illumination =&gt; _illumination;</c>。
        /// </para>
        /// </summary>
        public string? SetterMethod { get; set; }
    }
}