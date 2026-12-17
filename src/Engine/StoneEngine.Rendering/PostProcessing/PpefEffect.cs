using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using ShaderAsset = StoneEngine.Rendering.Shader.Shader;
using StoneEngine.Rendering.Shader;
using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 由 .ppef 驱动的自定义后处理效果。它和内置 Bloom / Color Grading 一样实现
    /// <see cref="IPostProcessingEffect"/>，注册进 <see cref="PostProcessingEffectCollection"/> 后
    /// 走同一条 Order → Source/Destination 链路；区别只在于参数、Technique 与着色器来自数据文件。
    /// </summary>
    public sealed class PpefEffect : PostProcessingEffect
    {
        private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Texture2D> _textureCache = new(StringComparer.Ordinal);
        private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
        private IResourceManager? _resources;
        private ShaderAsset? _shader;
        private EffectTechnique? _technique;
        private Effect? _effect;

        /// <summary>解析后的 .ppef 定义。</summary>
        public PpefAsset Definition { get; }

        /// <summary>资产名（相对 Content、去扩展名；编辑器设置用它引用效果）。</summary>
        public string AssetName { get; }

        /// <summary>加载/绑定诊断（空 = 正常）。</summary>
        public string? LoadError { get; private set; }

        /// <summary>参数声明（编辑器按类型生成控件）。</summary>
        public IReadOnlyList<PpefParameter> Parameters => Definition.Parameters;

        /// <summary>当前参数值（只读快照，供编辑器回读）。</summary>
        public IReadOnlyDictionary<string, object?> Values => _values;

        /// <summary>构造自定义效果（不立即加载 shader；OnLoad 时加载）。</summary>
        public PpefEffect(PpefAsset definition, string assetName)
            : base(definition?.Name ?? "PPEF", definition?.Order ?? 150)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            AssetName = assetName ?? string.Empty;
            Enabled = definition.Enabled;
            foreach (var p in definition.Parameters)
                _values[p.Name] = p.DefaultValue;
        }

        /// <summary>设置参数（类型按 .ppef 声明解释；不存在/类型不符会被忽略）。</summary>
        public bool SetParameter(string name, object? value)
        {
            var p = FindParameter(name);
            if (p == null) return false;
            if (!Coerce(p.Type, value, out object? coerced)) return false;
            _values[p.Name] = coerced;
            return true;
        }

        /// <summary>用 JSON 覆盖参数（工程设置/game.json 使用）。</summary>
        public bool SetParameterJson(string name, System.Text.Json.JsonElement? json)
        {
            var p = FindParameter(name);
            if (p == null || json == null) return false;
            if (!PpefValueCodec.TryRead(p.Type, json.Value, out object? value, out _)) return false;
            _values[p.Name] = value;
            return true;
        }

        /// <summary>恢复 .ppef 声明的默认参数。</summary>
        public void ResetParameters()
        {
            foreach (var p in Definition.Parameters)
                _values[p.Name] = p.DefaultValue;
        }

        /// <summary>导出当前参数（保存工程/game.json）。</summary>
        public Dictionary<string, System.Text.Json.JsonElement?> CaptureParameters()
        {
            var result = new Dictionary<string, System.Text.Json.JsonElement?>(StringComparer.Ordinal);
            foreach (var p in Definition.Parameters)
            {
                if (_values.TryGetValue(p.Name, out object? value))
                    result[p.Name] = PpefValueCodec.ToJson(p.Type, value);
            }
            return result;
        }

        /// <summary>首次渲染前加载 shader / 解析 technique / 写入默认参数。</summary>
        protected override void OnLoadCore(PostProcessingContext context)
        {
            _resources = context.Game.GetService<IResourceManager>();
            _shader = ShaderLibrary.Get(context.GraphicsDevice, Definition.Shader);
            if (_shader == null)
            {
                LoadError = $"找不到着色器《{Definition.Shader}》的 .mgfxo";
                return;
            }

            _effect = _shader.Effect;
            string techniqueName = Definition.Technique;
            if (!string.IsNullOrWhiteSpace(techniqueName))
                _technique = _effect.Techniques[techniqueName];
            if (_technique == null && _effect.Techniques.Count > 0)
                _technique = _effect.Techniques[0];
            if (_technique == null)
            {
                LoadError = "着色器没有可用 Technique";
                return;
            }

            _effect.CurrentTechnique = _technique;
            foreach (var p in Definition.Parameters)
                ApplyParameter(p);
        }

        /// <summary>执行一次全屏 Pass。</summary>
        public override void Render(PostProcessingContext context)
        {
            if (_effect == null || _technique == null) return;

            _effect.CurrentTechnique = _technique;
            var input = _effect.Parameters[Definition.InputTexture];
            if (input == null)
            {
                WarnOnce($"[PPEF] 着色器缺少输入纹理参数「{Definition.InputTexture}」");
                return;
            }
            input.SetValue(context.Source);

            foreach (var p in Definition.Parameters)
                ApplyParameter(p);

            context.GraphicsDevice.SetRenderTarget(context.Destination);
            context.SpriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, _effect);
            context.SpriteBatch.Draw(context.Source, context.Bounds, Color.White);
            context.SpriteBatch.End();
        }

        private PpefParameter? FindParameter(string name)
        {
            foreach (var p in Definition.Parameters)
                if (string.Equals(p.Name, name, StringComparison.Ordinal)) return p;
            return null;
        }

        private void ApplyParameter(PpefParameter parameter)
        {
            if (_effect == null) return;
            var target = _effect.Parameters[parameter.Name];
            if (target == null)
            {
                WarnOnce($"[PPEF] 着色器缺少参数「{parameter.Name}」");
                return;
            }

            _values.TryGetValue(parameter.Name, out object? value);
            value ??= parameter.DefaultValue;
            try
            {
                switch (parameter.Type)
                {
                    case PpefParameterType.Float:
                        target.SetValue(value is float f ? f : 0f);
                        break;
                    case PpefParameterType.Int:
                        target.SetValue(value is int i ? i : 0);
                        break;
                    case PpefParameterType.Bool:
                        target.SetValue(value is bool b && b);
                        break;
                    case PpefParameterType.Vector2:
                        target.SetValue(value is Vector2 v2 ? v2 : Vector2.Zero);
                        break;
                    case PpefParameterType.Vector3:
                        target.SetValue(value is Vector3 v3 ? v3 : Vector3.Zero);
                        break;
                    case PpefParameterType.Vector4:
                        target.SetValue(value is Vector4 v4 ? v4 : Vector4.Zero);
                        break;
                    case PpefParameterType.Color:
                        target.SetValue((value is Color c ? c : Color.White).ToVector4());
                        break;
                    case PpefParameterType.Texture:
                    {
                        string asset = value as string ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(asset)) break;
                        if (!_textureCache.TryGetValue(asset, out var texture))
                        {
                            try
                            {
                                texture = _resources?.Load<Texture2D>(asset);
                            }
                            catch { texture = null; }
                            if (texture != null) _textureCache[asset] = texture;
                        }
                        if (texture != null) target.SetValue(texture);
                        else WarnOnce($"[PPEF] 纹理「{asset}」未注册/未找到");
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                WarnOnce($"[PPEF] 参数「{parameter.Name}」写入失败：{ex.GetType().Name}");
            }
        }

        private void WarnOnce(string message)
        {
            if (_warned.Add(message)) StoneEngine.Core.DebugLog.Warn(message);
        }

        private static bool Coerce(PpefParameterType type, object? value, out object? coerced)
        {
            coerced = value;
            switch (type)
            {
                case PpefParameterType.Float:
                    if (value is float) return true;
                    if (value is int i) { coerced = (float)i; return true; }
                    if (value is double d) { coerced = (float)d; return true; }
                    return false;
                case PpefParameterType.Int:
                    if (value is int) return true;
                    if (value is float f) { coerced = (int)f; return true; }
                    return false;
                case PpefParameterType.Bool:
                    return value is bool;
                case PpefParameterType.Vector2:
                    return value is Vector2;
                case PpefParameterType.Vector3:
                    return value is Vector3;
                case PpefParameterType.Vector4:
                    return value is Vector4;
                case PpefParameterType.Color:
                    return value is Color;
                case PpefParameterType.Texture:
                    return value is string;
                default:
                    return false;
            }
        }
    }
}
