using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering.Shader;

namespace StoneEngine.Rendering.Sprites
{
    /// <summary>
    /// 2D 纹理材质，封装一组纹理槽、自定义着色器以及任意参数。
    /// 作为 ISpriteRenderable 渲染对象的可复用属性，后续 Sprite / Text / UI 控件
    /// 都可以通过挂载同一份 Material 共享材质配置。
    /// </summary>
    public class Tex2DMaterial
    {
        /// <summary>主帖图（可选）。不设置时回退到 ISpriteRenderable.Texture。</summary>
        public Texture2D MainTexture { get; set; }

        /// <summary>法线贴图（切线空间）。像素 RGB = (Normal + 1) * 0.5。</summary>
        public Texture2D NormalMap { get; set; }

        /// <summary>自发光贴图。</summary>
        public Texture2D EmissiveMap { get; set; }

        /// <summary>自定义着色器（老路径：直接用 MonoGame Effect）。</summary>
        public Effect Effect { get; set; }

        /// <summary>
        /// 自定义着色器（新路径：用 StoneEngine.Rendering.Shader.Shader 封装）。
        /// 设置后会自动同步 <see cref="Effect"/> = Shader.Effect（两者只设一个即可）。
        /// </summary>
        public Shader.Shader Shader
        {
            get => _shader;
            set
            {
                _shader = value;
                // ★ 清空时必须一并清 Effect —— 原实现是 `if (_shader != null) Effect = ...`，
                //   设 null 时 Effect 仍指着旧 shader，表现为「选了 shader 后再也回不到（无）状态」：
                //   画面继续被旧 effect 接管，而检查器里已经显示（无）。
                Effect = _shader?.Effect;
            }
        }
        private Shader.Shader _shader;

        /// <summary>着色器参数集合：Key = HLSL 参数名，Value = 参数值。
        /// 支持类型：float/int/bool/Vector2/Vector3/Vector4/Color/Matrix/Texture2D</summary>
        public Dictionary<string, object> Parameters { get; } = new Dictionary<string, object>();

        /// <summary>法线贴图是否存在。</summary>
        public bool HasNormalMap => NormalMap != null;

        /// <summary>自发光贴图是否存在。</summary>
        public bool HasEmissiveMap => EmissiveMap != null;

        /// <summary>
        /// 是否指定了自定义着色器：
        /// 老路径（Effect != null）或新路径（Shader != null）都算。
        /// </summary>
        public bool HasCustomEffect => Effect != null || Shader != null;

        /// <summary>获取指定类型的参数，不存在或类型不匹配时返回 defaultValue。</summary>
        public T GetParam<T>(string name, T defaultValue = default)
        {
            if (name == null) return defaultValue;
            if (Parameters.TryGetValue(name, out var obj) && obj is T val)
            {
                return val;
            }
            return defaultValue;
        }

        /// <summary>写入参数。</summary>
        public void SetParam<T>(string name, T value)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            Parameters[name] = value;
        }

        /// <summary>
        /// 将 Parameters 中支持的参数应用到 Effect 上。
        /// 若 Effect 为 null 则不做任何事。
        /// 参数写入失败（类型不匹配 / Parameter 缺失）会输出一条控制台警告，
        /// 帮助用户快速定位"为什么 shader 中某个 uniform 值没生效"。
        /// </summary>
        public void ApplyParameters()
        {
            if (Effect == null || Parameters.Count == 0) return;

            foreach (var kv in Parameters)
            {
                string name = kv.Key;
                object value = kv.Value;
                if (value == null) continue;

                var param = Effect.Parameters[name];
                if (param == null)
                {
                    // 参数不存在：警告但不抛（其他参数仍需写入）。高频调用避免刷屏——仅在第一次发现时打印
                    if (!_missingParamsWarned.Contains(name))
                    {
                        _missingParamsWarned.Add(name);
                        Console.WriteLine($"[Tex2DMaterial] WARNING: Effect 参数 '{name}' 不存在于当前 shader，已跳过。请核对 HLSL 参数名。");
                    }
                    continue;
                }

                try
                {
                    switch (value)
                    {
                        case float f: param.SetValue(f); break;
                        case int i: param.SetValue(i); break;
                        case bool b: param.SetValue(b); break;
                        case Vector2 v2: param.SetValue(v2); break;
                        case Vector3 v3: param.SetValue(v3); break;
                        case Vector4 v4: param.SetValue(v4); break;
                        case Color c: param.SetValue(c.ToVector4()); break;
                        case Matrix m: param.SetValue(m); break;
                        case Texture2D t: param.SetValue(t); break;
                        default:
                            if (!_typeWarned.Contains(value.GetType().FullName ?? nameof(Object)))
                            {
                                _typeWarned.Add(value.GetType().FullName ?? nameof(Object));
                                Console.WriteLine($"[Tex2DMaterial] WARNING: 不支持的参数类型 '{value.GetType()}'，参数 '{name}' 未写入 Effect。");
                            }
                            break;
                    }
                }
                catch (Exception ex)
                {
                    // 典型错误：HLSL 参数类型与传入类型不匹配（例如 cbuffer 中声明 float，CPU 传 Vector4 →
                    // SetValue(Vector4) 对 Single Parameter 抛出 ArgumentException）。这里打印一次以便诊断。
                    string key = $"{name}|{value?.GetType()}|{ex.GetType().Name}";
                    if (!_writeErrorWarned.Contains(key))
                    {
                        _writeErrorWarned.Add(key);
                        Console.WriteLine(
                            $"[Tex2DMaterial] ERROR: 写入 Effect 参数 '{name}'(Type={param.ParameterType}, Elements={param.Elements.Count}) " +
                            $"失败（值类型 {value?.GetType()}，值={value}）。\n  -> {ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
        }

        // 去重日志记录（避免每帧刷屏）
        private readonly HashSet<string> _missingParamsWarned = new HashSet<string>();
        private readonly HashSet<string> _typeWarned        = new HashSet<string>();
        private readonly HashSet<string> _writeErrorWarned  = new HashSet<string>();

        /// <summary>便捷方法：设置法线贴图。</summary>
        public Tex2DMaterial WithNormalMap(Texture2D normalMap)
        {
            NormalMap = normalMap;
            return this;
        }

        /// <summary>便捷方法：设置自定义着色器。</summary>
        public Tex2DMaterial WithEffect(Effect effect)
        {
            Effect = effect;
            return this;
        }
    }
}
