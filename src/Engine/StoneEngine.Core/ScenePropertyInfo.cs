using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Core
{
    /// <summary>
    /// 场景属性引用的资源类型（约定）：string 属性标注后，检查器按此分类
    /// 从工程资产目录过滤可选资源（纹理/音频/TileMap/Json/Font）。
    /// </summary>
    public enum ScenePropertyAssetType
    {
        /// <summary>非资源引用（普通 string 输入）。</summary>
        None,
        /// <summary>纹理类（.png/.jpg/.jpeg）。</summary>
        Texture,
        /// <summary>音频剪辑（.wav/.ogg/.mp3）。</summary>
        Audio,
        /// <summary>视频剪辑（.mp4/.mov/.webm/.mkv/.avi 等 FFmpeg 可解码容器；资源类型为 VideoClip）。</summary>
        Video,
        /// <summary>瓦片地图（.setmx）。</summary>
        TileMap,
        /// <summary>JSON 数据（.json）。</summary>
        Json,
        /// <summary>GUI 控件树（.gui；内容为 JSON，但独立扩展名，便于编辑器识别与打开）。</summary>
        Gui,
        /// <summary>字体（.ttf/.otf）。</summary>
        Font,
        /// <summary>动画剪辑（.anim，JSON：图集/序列帧 + 播放参数 + 事件）。</summary>
        Animation,

        /// <summary>图集分割数据（.sepa，JSON：纹理资产名 + 区域表；粒子随机纹理、瓦片集等使用）。</summary>
        Sepa,

        /// <summary>动画状态机资产（.asm）。</summary>
        StateMachine,
        /// <summary>脚本类（运行时编译的 ScriptBehaviour 派生类，按全名引用；检查器从脚本程序集枚举）。</summary>
        Script,
        /// <summary>
        /// 着色器（工程 <c>Content/Shaders/**/*.fx</c>；检查器列出相对路径，
        /// 运行时按名读同目录编译产物 <c>bin/Content/Shaders/*.mgfxo</c>）。
        /// </summary>
        Shader,
        /// <summary>
        /// 计时器回调方法名（<b>非资产</b>）：存储带 <c>[TimerEventCallback]</c> 的方法名，
        /// 检查器从「脚本类 + 组件类型」的反射清单枚举（与 <see cref="Script"/> 同款下拉通路，
        /// 但数据源是方法而非类型；值 = 方法名，空 = 不派发）。
        /// </summary>
        TimerCallback,

        /// <summary>
        /// 通用脚本事件回调方法名（<c>[EventCallback]</c> 通道）：Inspector 从脚本类 + 组件类型
        /// 的反射清单枚举方法名；场景只存字符串，不序列化任何 C# delegate。
        /// </summary>
        EventCallback,

        /// <summary>
        /// 画布矢量内容（<c>.cvsh</c>，JSON：图层 + 图元列表；由 CanvasNode 绑定）。
        /// <para>与 <c>TileMap</c> 同构：节点只存资产名，内容与 IO 在资产/绑定器侧。</para>
        /// </summary>
        CanvasShape,

        /// <summary>AI 导航网格资产（<c>.ainav</c>，JSON；由 ChaseAgentComponent / AIPerceptionComponent 绑定）。</summary>
        NavGrid,

        /// <summary>AI 状态机资产（<c>.aifsm</c>，JSON；由 AIStateMachineComponent 绑定；与动画状态机 .asm 独立）。</summary>
        AIStateMachine,

        /// <summary>骨骼动画资产（<c>.skel</c>，由 SkeletonRenderer 绑定；纯自研 StoneEngine.Skeletal）。</summary>
        Skeleton,
    }

    /// <summary>
    /// 单个 <see cref="ScenePropertyAttribute"/> 标注属性的元数据快照（Inspector / 场景序列化共用）。
    /// </summary>
    public sealed record ScenePropertyInfo(
        string Name,
        string Label,
        string? Category,
        PropertyInfo Property,
        Type PropertyType,
        bool CanRead,
        bool CanWrite,
        double Min,
        double Max,
        double Step,
        ScenePropertyAssetType AssetType,
        string? EnabledWhen,
        System.Reflection.MethodInfo? GetterMethod = null,
        System.Reflection.MethodInfo? SetterMethod = null)
    {
        /// <summary>编辑提示位于构造中的字符串（供后续扩展：如分辨率/单位等）。</summary>
        public string Hint { get; init; } = string.Empty;

        /// <summary>
        /// 属性名旁 <c>(?)</c> 图标的悬停提示（见 <see cref="ScenePropertyAttribute.HoverTip"/>）。
        /// null/空字符串 ⇒ Inspector 不渲染图标。
        /// </summary>
        public string? HoverTip { get; init; }

        /// <summary>
        /// 同组内显示顺序（见 <see cref="ScenePropertyAttribute.Order"/>）。
        /// 排序键 = (Category, Order, Name)；默认 0 时退化为旧的"按属性名排序"。
        /// </summary>
        public int Order { get; init; } = 0;

        /// <summary>
        /// 本属性变化后需一并同步的属性名（见 <see cref="ScenePropertyAttribute.SyncProperties"/>）。
        /// 由编辑器的属性写入路径消费 —— 把实况组件里这些属性的新值写回文档。
        /// </summary>
        public string[] SyncProperties { get; init; } = System.Array.Empty<string>();

        /// <summary>自定义读方法（非空时优先于属性 getter；见 <see cref="ScenePropertyAttribute.GetterMethod"/>）。</summary>
        public System.Reflection.MethodInfo? CustomGetter => GetterMethod;

        /// <summary>自定义写方法（非空时优先于属性 setter；使"无 setter 的属性"可编辑）。</summary>
        public System.Reflection.MethodInfo? CustomSetter => SetterMethod;

        /// <summary>实际是否可读（属性可读 或 有自定义读方法）。</summary>
        public bool CanReadEffective => CanRead || CustomGetter != null;

        /// <summary>实际是否可写（属性可写 或 有自定义写方法）。</summary>
        public bool CanWriteEffective => CanWrite || CustomSetter != null;
    }

    /// <summary>
    /// <see cref="ScenePropertyAttribute.EnabledWhen"/> 的值比较器（Inspector 与测试共用）。
    /// 支持 <c>Prop == Value</c> / <c>Prop != Value</c> 已解析出的操作数；
    /// 枚举支持短名（Union）与带类型名（CollisionBodyMode.Union），bool/数值按强类型比较，其余回退文本比较。
    /// </summary>
    public static class ScenePropertyEnabledWhen
    {
        /// <summary>比较当前值与字面量；<paramref name="negate"/> = true 表示 !=。</summary>
        public static bool Compare(object? current, Type? declaredType, bool negate, string valueStr)
        {
            if (string.IsNullOrWhiteSpace(valueStr)) return true;

            // null / 非 null：不能按字符串 "null" 比较（Body != null / Fixture != null）。
            if (string.Equals(valueStr, "null", StringComparison.OrdinalIgnoreCase))
            {
                bool isNull = current == null;
                return negate ? !isNull : isNull;
            }

            if (declaredType != null)
            {
                Type probeType = Nullable.GetUnderlyingType(declaredType) ?? declaredType;

                if (probeType.IsEnum)
                {
                    // 支持 "CollisionBodyMode.Union" 与 "Union"
                    string enumText = valueStr;
                    int dot = enumText.LastIndexOf('.');
                    if (dot >= 0 && dot + 1 < enumText.Length)
                        enumText = enumText[(dot + 1)..];
                    if (Enum.TryParse(probeType, enumText, ignoreCase: true, out object? parsedEnum))
                    {
                        bool equal = current is Enum currentEnum && currentEnum.Equals(parsedEnum);
                        return negate ? !equal : equal;
                    }
                }

                if (probeType == typeof(bool) && bool.TryParse(valueStr, out bool parsedBool))
                {
                    bool equal = current is bool currentBool && currentBool == parsedBool;
                    return negate ? !equal : equal;
                }

                if (probeType == typeof(float) || probeType == typeof(double)
                    || probeType == typeof(int) || probeType == typeof(long))
                {
                    if (double.TryParse(valueStr, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out double expected)
                        && double.TryParse(Convert.ToString(current, System.Globalization.CultureInfo.InvariantCulture),
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out double actual))
                    {
                        bool equal = Math.Abs(actual - expected) < 1e-6;
                        return negate ? !equal : equal;
                    }
                }
            }

            // 字符串/其它类型：忽略大小写文本比较（保持旧口径）
            string currentText = current switch
            {
                null => string.Empty,
                Enum e => e.ToString(),
                IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                _ => current.ToString() ?? string.Empty,
            };
            bool textEqual = string.Equals(currentText, valueStr, StringComparison.OrdinalIgnoreCase);
            return negate ? !textEqual : textEqual;
        }
    }

    /// <summary>
    /// 组件可编辑属性反射助手：枚举 <see cref="ScenePropertyAttribute"/> 标注的 public 属性。
    /// 供 StoneEngine.SceneAssets（场景 JSON 序列化）与 StoneEngine.Editor（属性检查器）复用。
    /// </summary>
    public static class ScenePropertyReflection
    {
        /// <summary>属性值的形态（检查器据此决定编辑控件）。</summary>
        public enum ScenePropertyKind
        {
            /// <summary>标量 / 值类型 / 枚举 / 字符串 —— 单个控件即可编辑。</summary>
            Scalar,

            /// <summary>序列容器（<see cref="System.Collections.Generic.List{T}"/> 或数组）—— 可增删元素。</summary>
            Sequence,

            /// <summary>嵌套对象（class / struct，含公共无参构造）—— 可展开逐成员编辑。</summary>
            Nested,
        }

        /// <summary>
        /// 当前场景资产支持序列化的属性类型（可空值类型自动解包）。
        /// 标量之外，还接受「受支持形态」的容器与嵌套对象 —— 详见 <see cref="ClassifyPropertyType"/>。
        /// </summary>
        public static bool IsSupportedScenePropertyType(Type type) => ClassifyPropertyType(type, out _, out _);

        /// <summary>
        /// 判定属性类型属于哪种形态；<paramref name="elementType"/> 对序列给出元素类型。
        /// <para>
        /// ★ 容器与嵌套必须满足<b>往返契约</b>才能放行 ——
        /// 「能编辑但不能落盘」比完全不显示更糟（用户改完保存，重开就没了，且没有任何提示）。
        /// 契约：
        /// <list type="bullet">
        /// <item>序列：<c>List&lt;T&gt;</c> 或 <c>T[]</c>，且 <c>T</c> 本身可序列化；</item>
        /// <item>嵌套：class/struct，非抽象，有 public 无参构造（否则反序列化造不出来）；</item>
        /// <item>递归深度不超过 <see cref="MaxContainerDepth"/>（防无限展开）。</item>
        /// </list>
        /// 明确排除：多态接口（无法静态判定具体类型）、GPU 资源类型（<c>RenderTarget2D</c>/<c>Texture2D</c>，
        /// 序列化毫无意义且容易写出巨型二进制）、编译器生成类型。
        /// </para>
        /// </summary>
        /// <param name="type">属性类型。</param>
        /// <param name="elementType">序列的元素类型；非序列为 null。</param>
        /// <param name="reason">不支持时的原因（便于告警/提示文案）。</param>
        /// <returns>是否受支持。</returns>
        public static bool ClassifyPropertyType(Type type, out Type? elementType, out string? reason)
        {
            elementType = null;
            reason = null;
            if (type == null) { reason = "类型为空"; return false; }

            Type core = Nullable.GetUnderlyingType(type) ?? type;

            // —— 标量 / 结构体 / 枚举 / 字符串 ——
            if (core == typeof(int) || core == typeof(float) || core == typeof(double) ||
                core == typeof(bool) || core == typeof(string) || core.IsEnum)
                return true;
            // RenderLayer 位于 Rendering 程序集，Core 不能反向引用，故按全名字符串白名单放行
            if (core.FullName == "StoneEngine.Rendering.RenderLayer")
                return true;
            if (core == typeof(Vector2) || core == typeof(Vector3) ||
                core == typeof(Color) || core == typeof(Rectangle) ||
                core == typeof(Quaternion) ||
                core == typeof(Size2) || core == typeof(Size2F))
                return true;

            // —— 明确排除：GPU 资源与接口（多态） ——
            if (core.IsInterface) { reason = "接口类型无法静态判定具体类型（多态需另行设计可序列化投影）"; return false; }
            if (IsGpuResourceType(core)) { reason = "GPU 资源类型不可参与场景序列化"; return false; }
            if (core.IsGenericType && !core.IsGenericTypeDefinition && core.ContainsGenericParameters)
            { reason = "含开放泛型参数"; return false; }
            if (core.GetCustomAttributes().Any(a => a.GetType().Name == "CompilerGeneratedAttribute"))
            { reason = "编译器生成类型"; return false; }

            // —— 序列容器 ——
            if (core.IsArray)
            {
                elementType = core.GetElementType();
                if (elementType == null) { reason = "数组元素类型未知"; return false; }
                if (core.GetArrayRank() != 1) { reason = "仅支持一维数组"; return false; }
                return ElementSupported(elementType, out reason);
            }
            if (core.IsGenericType)
            {
                var def = core.GetGenericTypeDefinition();
                if (def == typeof(List<>) || def == typeof(IList<>) || def == typeof(IReadOnlyList<>) ||
                    def == typeof(IEnumerable<>) || def == typeof(ICollection<>))
                {
                    elementType = core.GetGenericArguments()[0];
                    return ElementSupported(elementType, out reason);
                }
            }

            // —— 嵌套对象 ——
            if (core.IsClass || (core.IsValueType && !core.IsPrimitive && !core.IsEnum))
            {
                if (core.IsAbstract) { reason = "抽象类型无法实例化"; return false; }
                if (!core.IsValueType && core.GetConstructor(Type.EmptyTypes) == null)
                { reason = "缺少 public 无参构造，反序列化后无法回填"; return false; }
                // ★ 结构体若只靠「公共字段」承载数据，会静默序列化成 {} ——
                //   SceneAssetSerializer 的 JsonOptions 未启用 IncludeFields（System.Text.Json 默认忽略字段），
                //   且这类类型通常也没有自定义转换器。宁可拒绝，也不能让用户改完保存再打开就没了。
                //   （Vector2/Vector3/Rectangle 等有专用转换器，不在此列。）
                if (core.IsValueType && !HasSerializableProperty(core))
                { reason = "结构体仅用公共字段承载数据，当前 JSON 选项未启用 IncludeFields（会静默序列化为空）"; return false; }
                return true;
            }

            reason = "不支持的属性类型";
            return false;
        }

        /// <summary>是否存在可被 System.Text.Json 序列化的公共<b>属性</b>（字段不算）。</summary>
        private static bool HasSerializableProperty(Type type)
            => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                   .Any(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0);

        /// <summary>序列元素是否可序列化（嵌套对象/结构体可，接口与 GPU 资源不可）。</summary>
        private static bool ElementSupported(Type elementType, out string? reason)
            => ClassifyPropertyType(elementType, out _, out reason);

        /// <summary>是否为 GPU 资源类型（RenderTarget2D / Texture2D 及其派生）。</summary>
        private static bool IsGpuResourceType(Type type)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                string? name = t.FullName;
                if (name == "Microsoft.Xna.Framework.Graphics.RenderTarget2D" ||
                    name == "Microsoft.Xna.Framework.Graphics.Texture2D" ||
                    name == "Microsoft.Xna.Framework.Graphics.Texture" ||
                    name == "Microsoft.Xna.Framework.Graphics.GraphicsResource")
                    return true;
            }
            return false;
        }

        /// <summary>容器/嵌套允许展开的最大深度（防无限递归与 UI 失控）。</summary>
        public const int MaxContainerDepth = 3;

        /// <summary>取属性的形态（不关心不支持原因时用）。</summary>
        public static ScenePropertyKind KindOf(Type type, out Type? elementType)
        {
            if (ClassifyPropertyType(type, out elementType, out _))
            {
                if (elementType != null) return ScenePropertyKind.Sequence;
                if (type.IsArray || (type.IsGenericType &&
                    type.GetGenericTypeDefinition() == typeof(List<>))) return ScenePropertyKind.Sequence;
                return IsScalarLike(type) ? ScenePropertyKind.Scalar : ScenePropertyKind.Nested;
            }
            return ScenePropertyKind.Scalar;
        }

        /// <summary>是否为标量类形态（检查器用它决定是否需要递归展开）。</summary>
        public static bool IsScalarLike(Type type)
        {
            Type core = Nullable.GetUnderlyingType(type) ?? type;
            return core.IsPrimitive || core == typeof(string) || core.IsEnum ||
                   core == typeof(Vector2) || core == typeof(Vector3) || core == typeof(Color) ||
                   core == typeof(Rectangle) || core == typeof(Quaternion) ||
                   core == typeof(Size2) || core == typeof(Size2F) ||
                   core.FullName == "StoneEngine.Rendering.RenderLayer";
        }

        /// <summary>
        /// 枚举类型上全部「受支持的 [SceneProperty] 标注」属性，按 (Category, Name) 排序稳定。
        /// 继承链（FlattenHierarchy）也会带上基类标注属性。
        /// </summary>
        public static IReadOnlyList<ScenePropertyInfo> GetProperties(Type type)
        {
            var list = new List<ScenePropertyInfo>();
            if (type == null) return list;
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy))
            {
                var attr = prop.GetCustomAttribute<ScenePropertyAttribute>();
                if (attr == null) continue;
                if (prop.GetIndexParameters().Length != 0) continue;
                if (!IsSupportedScenePropertyType(prop.PropertyType)) continue;

                // 自定义 Get/Set 方法解析（按名查找 public 实例方法）
                var getter = ResolveAccessor(type, attr.GetterMethod, expectParam: false);
                var setter = ResolveAccessor(type, attr.SetterMethod, expectParam: true);

                list.Add(new ScenePropertyInfo(
                    prop.Name,
                    attr.Label ?? prop.Name,
                    attr.Category,
                    prop,
                    prop.PropertyType,
                    prop.CanRead,
                    prop.CanWrite,
                    attr.Min,
                    attr.Max,
                    attr.Step,
                    attr.AssetType,
                    attr.EnabledWhen,
                    getter,
                    setter)
                {
                    // 属性联动元数据（可选）：改本属性后要同步哪些属性
                    SyncProperties = attr.SyncProperties ?? System.Array.Empty<string>(),
                    Order = attr.Order,
                    HoverTip = attr.HoverTip,
                });
            }
            // ★ 排序键 = (Category, Order, Name)：Order 默认 0 ⇒ 与旧版"按 (Category, Name)"完全一致。
            //   需要语义成组时（描边/阴影/发光…）给成员填 10/11/12…，同 Order 才回退到按名比。
            return list
                .OrderBy(p => p.Category, StringComparer.Ordinal)
                .ThenBy(p => p.Order)
                .ThenBy(p => p.Name, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>按名解析自定义访问器：无参（读）或单参（写）的 public 实例方法。</summary>
        private static MethodInfo? ResolveAccessor(Type type, string? methodName, bool expectParam)
        {
            if (string.IsNullOrWhiteSpace(methodName)) return null;
            return type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                       .FirstOrDefault(m => m.Name == methodName && m.GetParameters().Length == (expectParam ? 1 : 0));
        }

        /// <summary>从实例读属性值（优先自定义读方法）；不可读/异常返回 null。</summary>
        public static object? GetValue(object instance, ScenePropertyInfo info)
        {
            try
            {
                if (info.CustomGetter != null) return info.CustomGetter.Invoke(instance, null);
                return info.CanRead ? info.Property.GetValue(instance) : null;
            }
            catch { return null; }
        }

        /// <summary>向实例写属性值；返回是否成功（只读/类型不匹配/异常为 false）。</summary>
        public static bool SetValue(object instance, ScenePropertyInfo info, object? value)
        {
            // ★ 自定义写方法优先：使"属性无 setter、只能 SetXxx(...)"的类型可被编辑器修改
            //   （如 Light2DComponent.Illumination → SetIllumination(float lux)）。
            if (info.CustomSetter != null)
            {
                try
                {
                    var p = info.CustomSetter.GetParameters()[0];
                    object? arg = value;
                    if (value != null && !p.ParameterType.IsInstanceOfType(value))
                        arg = Convert.ChangeType(value, p.ParameterType);
                    info.CustomSetter.Invoke(instance, new[] { arg });
                    return true;
                }
                catch { return false; }
            }
            if (!info.CanWrite) return false;
            try
            {
                info.Property.SetValue(instance, value);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
