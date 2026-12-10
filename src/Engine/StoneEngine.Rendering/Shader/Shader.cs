using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Shader
{
    /// <summary>
    /// 自定义 HLSL Shader 的统一封装。
    /// 目标：解决自定义 shader 使用过程中"参数约定混乱、MainTex 绑定零散、
    /// cbuffer 刷新遗漏（忘记 Pass.Apply）、字符串参数名到处写错"等问题。
    ///
    /// <list type="bullet">
    /// <item>统一负责把 CPU 端的参数（float / int / bool / Vector2..4 / Matrix / Color / Texture2D）
    ///       写入到 <see cref="Microsoft.Xna.Framework.Graphics.Effect.Parameters"/>。</item>
    /// <item>在每次 Draw 前：调用 <see cref="ApplyAllParameters"/> → <see cref="BindTexture"/>
    ///       → <see cref="ApplyPass"/>，保证常量 / 纹理 / 采样器状态刷到 GPU。</item>
    /// <item>对外暴露 <see cref="Effect"/> / <see cref="TechniqueName"/> /
    ///       <see cref="CurrentTechnique"/> 等基础属性，兼容未重构的老代码。</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// 注意：为了兼容性，这里**不替换**原有光照模块 / 其他老渲染器的
    /// <see cref="Microsoft.Xna.Framework.Graphics.Effect"/> 用法；
    /// 仅作为 Sprite / 其他自定义可渲染对象在使用"用户自己写的 HLSL"时的
    /// 统一封装。光照模块等代码不会引用到本类。
    /// </remarks>
    public class Shader : IDisposable
    {
        // ========================= 字段 =========================
        private readonly GraphicsDevice _graphicsDevice;
        private readonly Effect _effect;
        private readonly Dictionary<string, object> _parameters = new Dictionary<string, object>(StringComparer.Ordinal);
        private readonly Dictionary<string, Texture2D> _slotTextures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);

        // 日志去重（避免每帧刷屏）
        private readonly HashSet<string> _warnedParams = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _warnedTypes = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _warnedApplyErrors = new HashSet<string>(StringComparer.Ordinal);

        private string _techniqueName;
        private EffectTechnique _currentTechnique;
        private bool _disposed;

        // ========================= 构造与加载 =========================

        /// <summary>从一个已构造好的 Effect 构造 Shader。</summary>
        public Shader(GraphicsDevice graphicsDevice, Effect effect)
        {
            _graphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
            _effect = effect ?? throw new ArgumentNullException(nameof(effect));
            // 初始化 Technique：如果存在默认名字优先用它
            UseTechnique(ShaderParameterDefaults.DefaultTechniqueName);
            if (_currentTechnique == null && _effect.Techniques.Count > 0)
                _currentTechnique = _effect.Techniques[0];
            _techniqueName = _currentTechnique?.Name ?? string.Empty;
            CaptureParameterDefaults();
        }

        // ========================= 参数默认值快照 =========================

        /// <summary>
        /// 加载那一刻的参数值快照 = <b>shader 里声明的初值</b>（没写初值就是 cbuffer 零值）。
        /// <para>
        /// ★ 用途：材质参数被「清除」时要把它<b>写回 Effect</b> 才能真正还原 ——
        /// 直接删掉自定义值，Effect 的 cbuffer 仍保留上一次写入的值，
        /// 表现为"点了清除但画面没变"（用户实测）。
        /// </para>
        /// </summary>
        private readonly Dictionary<string, object?> _defaults = new(StringComparer.Ordinal);

        /// <summary>参数默认值快照（只读，供诊断/自检）。</summary>
        public IReadOnlyDictionary<string, object?> Defaults => _defaults;

        /// <summary>取参数加载时的默认值；无该参数或读不出返回 false。</summary>
        public bool TryGetParameterDefault(string name, out object? value)
        {
            if (!string.IsNullOrEmpty(name) && _defaults.TryGetValue(name!, out value)) return true;
            value = null;
            return false;
        }

        /// <summary>把 Effect 里每个非纹理参数的当前值读进 <see cref="_defaults"/>。</summary>
        private void CaptureParameterDefaults()
        {
            foreach (var p in _effect.Parameters)
            {
                if (p?.Name is null || p.Name.Length == 0) continue;
                try
                {
                    object? v = p.ParameterType switch
                    {
                        EffectParameterType.Single => (p.RowCount * p.ColumnCount) switch
                        {
                            1 => p.GetValueSingle(),
                            2 => p.GetValueVector2(),
                            3 => p.GetValueVector3(),
                            4 => p.GetValueVector4(),
                            _ => null,
                        },
                        EffectParameterType.Int32 => p.GetValueInt32(),
                        EffectParameterType.Bool => p.GetValueBoolean(),
                        EffectParameterType.String => p.GetValueString(),
                        _ => null,   // 纹理 / 矩阵：不参与"材质参数"的清除还原
                    };
                    if (v != null) _defaults[p.Name] = v;
                }
                catch { /* 个别类型读不出：跳过（清除时退化为"从字典移除"） */ }
            }
        }

        /// <summary>
        /// 从 .mgfxo 文件加载 Shader。
        /// </summary>
        /// <param name="graphicsDevice">当前 GraphicsDevice。</param>
        /// <param name="mgfxoFullPath">已编译的 .mgfxo 文件绝对路径。</param>
        /// <returns>加载后的 Shader。</returns>
        public static Shader FromMGFXOFile(GraphicsDevice graphicsDevice, string mgfxoFullPath)
        {
            if (graphicsDevice == null) throw new ArgumentNullException(nameof(graphicsDevice));
            if (string.IsNullOrWhiteSpace(mgfxoFullPath)) throw new ArgumentException("mgfxo path is empty.", nameof(mgfxoFullPath));
            if (!File.Exists(mgfxoFullPath)) throw new FileNotFoundException("mgfxo file not found: " + mgfxoFullPath);

            byte[] bytes = File.ReadAllBytes(mgfxoFullPath);
            var effect = new Effect(graphicsDevice, bytes);
            return new Shader(graphicsDevice, effect);
        }

        /// <summary>从编译后的字节数组加载 Shader。</summary>
        public static Shader FromBytes(GraphicsDevice graphicsDevice, byte[] mgfxoBytes)
        {
            if (graphicsDevice == null) throw new ArgumentNullException(nameof(graphicsDevice));
            if (mgfxoBytes == null) throw new ArgumentNullException(nameof(mgfxoBytes));
            if (mgfxoBytes.Length == 0) throw new ArgumentException("mgfxo bytes is empty.", nameof(mgfxoBytes));

            var effect = new Effect(graphicsDevice, mgfxoBytes);
            return new Shader(graphicsDevice, effect);
        }

        // ========================= 属性 =========================

        /// <summary>原始 Effect。SpriteBatch.Begin 仍然使用它。</summary>
        public Effect Effect => _effect;

        /// <summary>
        /// 加载时使用的<b>资源名</b>（如 <c>Shaders/sprite_tint</c>），由 <see cref="ShaderLibrary"/> 回填。
        /// <para>
        /// ★ .mgfxo 里没有 Effect 名（<c>Effect.Name</c> 为 null）—— 日志/检查器直接读它只会得到
        /// 「（未命名）」。资源名才是人认得的那个名字，故用 <see cref="DisplayName"/> 统一取名。
        /// </para>
        /// </summary>
        public string? SourceName { get; set; }

        /// <summary>展示用名称：资源名 → Effect 名 → 「（未命名）」。</summary>
        public string DisplayName =>
            !string.IsNullOrEmpty(SourceName) ? SourceName!
            : !string.IsNullOrEmpty(_effect?.Name) ? _effect!.Name!
            : "（未命名）";

        /// <summary>当前选择的 Technique 名称。</summary>
        public string TechniqueName => _techniqueName;

        /// <summary>当前选择的 Technique。</summary>
        public EffectTechnique CurrentTechnique => _currentTechnique;

        /// <summary>当前已知参数快照（不会自动包含未被 SetParam 的 Effect 内建参数）。</summary>
        public IReadOnlyDictionary<string, object> Parameters => _parameters;

        /// <summary>当前绑定的纹理槽快照。</summary>
        public IReadOnlyDictionary<string, Texture2D> SlotTextures => _slotTextures;

        /// <summary>是否已经被 Dispose。</summary>
        public bool IsDisposed => _disposed;

        // ========================= 切换 Technique =========================

        /// <summary>
        /// 切换当前 Technique。name 不存在时回退为 Techniques[0]。
        /// </summary>
        public bool UseTechnique(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            EffectTechnique t = null;
            foreach (var tech in _effect.Techniques)
            {
                if (tech != null && tech.Name == name) { t = tech; break; }
            }
            if (t == null) return false;
            _currentTechnique = t;
            _techniqueName = name;
            _effect.CurrentTechnique = t;
            return true;
        }

        // ========================= 参数设置（CPU 端字典，Apply 时写入 Effect）=========================

        /// <summary>
        /// 设置一个 Shader 参数（保存到 CPU 端字典，<see cref="ApplyAllParameters"/>
        /// 会统一写入 Effect）。覆盖同名。设置 null 等价于 <see cref="RemoveParam"/>。
        /// </summary>
        public Shader SetParam<T>(string name, T value)
        {
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (ReferenceEquals(value, null))
            {
                _parameters.Remove(name);
                return this;
            }
            _parameters[name] = value;
            return this;
        }

        /// <summary>移除一个参数。</summary>
        public bool RemoveParam(string name) => _parameters.Remove(name);

        /// <summary>查询是否设置了某参数（只返回 CPU 端字典是否存在）。</summary>
        public bool HasParam(string name) => name != null && _parameters.ContainsKey(name);

        /// <summary>
        /// 安全获取参数值。不存在 / 类型不匹配 → 返回 default。
        /// </summary>
        public T GetParamOrDefault<T>(string name, T @default = default)
        {
            if (name == null || !_parameters.TryGetValue(name, out var v)) return @default;
            if (v is T cast) return cast;
            try { return (T)Convert.ChangeType(v, typeof(T)); }
            catch { return @default; }
        }

        // ========================= 纹理绑定 =========================

        /// <summary>
        /// 将一个纹理绑定到指定的 HLSL 纹理参数名（通常是 <see cref="ShaderTextureSlot.MainTex"/>）。
        /// 绑定后，在 ApplyAllParameters 中会被 SetValue(Texture2D) 写入 Effect。
        /// </summary>
        public Shader BindTexture2D(string slotName, Texture2D tex)
        {
            if (slotName == null) throw new ArgumentNullException(nameof(slotName));
            if (tex == null) { _slotTextures.Remove(slotName); return this; }
            _slotTextures[slotName] = tex;
            return this;
        }

        /// <summary>查询某个纹理槽当前绑定的纹理。</summary>
        public Texture2D GetTextureBound(string slotName)
            => slotName != null && _slotTextures.TryGetValue(slotName, out var t) ? t : null;

        // ========================= 核心：把 CPU 端参数 / 纹理刷到 GPU =========================

        /// <summary>
        /// 将 <see cref="Parameters"/> + <see cref="SlotTextures"/> 全部写入 Effect。
        /// 参数缺失 / 类型不匹配 会打印一次警告（去重）。
        /// </summary>
        public void ApplyAllParameters()
        {
            if (_disposed) return;

            // —— 1) 写普通参数 ——
            foreach (var kv in _parameters)
                ApplySingleParameter(kv.Key, kv.Value);

            // —— 2) 写纹理绑定 ——
            foreach (var kv in _slotTextures)
                ApplySingleParameter(kv.Key, kv.Value);
        }

        /// <summary>
        /// 把当前 Technique 的第 <paramref name="passIndex"/> 个 Pass 显式 Apply。
        /// MonoGame 自定义 Effect + SpriteBatch 必须每帧 Draw 前手动调用此函数。
        /// </summary>
        public void ApplyPass(int passIndex = ShaderParameterDefaults.DefaultPassIndex)
        {
            if (_disposed) return;
            var tech = _currentTechnique;
            if (tech == null) return;
            if (passIndex < 0 || passIndex >= tech.Passes.Count) return;
            try { tech.Passes[passIndex].Apply(); }
            catch (Exception ex)
            {
                string key = ShaderParameterDefaults._applyErrPrefix + passIndex;
                if (_warnedApplyErrors.Add(key))
                    Console.WriteLine($"[Shader] ApplyPass({passIndex}) 失败 -> {ex.GetType().Name}: {ex.Message}");
            }
        }

        // ========================= 内部：单参数写入 =========================

        private void ApplySingleParameter(string name, object value)
        {
            EffectParameter param = _effect.Parameters[name];
            if (param == null)
            {
                string key = ShaderParameterDefaults._missingPrefix + name;
                if (_warnedParams.Add(key))
                    Console.WriteLine($"[Shader] WARNING: Effect.Parameters['{name}'] 不存在（检查 HLSL cbuffer / 纹理寄存器命名是否匹配）");
                return;
            }

            try
            {
                switch (value)
                {
                    case float f:  param.SetValue(f);  break;
                    case int i:    param.SetValue(i);  break;
                    case bool b:   param.SetValue(b);  break;
                    case Vector2 v2: param.SetValue(v2); break;
                    case Vector3 v3: param.SetValue(v3); break;
                    case Vector4 v4: param.SetValue(v4); break;
                    case Color c:  param.SetValue(c.ToVector4()); break;
                    case Matrix m: param.SetValue(m); break;
                    case Texture2D tex: param.SetValue(tex); break;
                    default:
                        string typeKey = value?.GetType().FullName ?? "<null>";
                        if (_warnedTypes.Add(ShaderParameterDefaults._typeMismatchPrefix + typeKey))
                            Console.WriteLine($"[Shader] WARNING: 参数 '{name}' 的 .NET 类型 {typeKey} 暂未在 Shader.Apply 中提供直接 SetValue 支持（已跳过）。如需支持请补充 switch 分支。");
                        break;
                }
            }
            catch (Exception ex)
            {
                string key = $"{ShaderParameterDefaults._applyErrPrefix}|{name}|{value?.GetType()}|{ex.GetType().Name}";
                if (_warnedApplyErrors.Add(key))
                    Console.WriteLine(
                        $"[Shader] ERROR: 写入参数 '{name}'(Effect.ParameterType={param.ParameterType},Elements={param.Elements.Count}) 失败。" +
                        $" 值类型={value?.GetType()} 值={value}\n  -> {ex.GetType().Name}: {ex.Message}");
            }
        }

        // ========================= IDisposable =========================

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _effect?.Dispose(); } catch { /* 忽略释放异常 */ }
            _parameters.Clear();
            _slotTextures.Clear();
            _warnedParams.Clear();
            _warnedTypes.Clear();
            _warnedApplyErrors.Clear();
        }
    }
}
