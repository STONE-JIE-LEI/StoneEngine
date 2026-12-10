using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;

namespace StoneEngine.Rendering.Shader
{
    /// <summary>
    /// shader 参数的可编辑形态 —— 检查器据此决定用哪种控件。
    /// </summary>
    public enum ShaderParameterKind
    {
        /// <summary>单个 float。</summary>
        Scalar,
        /// <summary>int。</summary>
        Int,
        /// <summary>bool。</summary>
        Bool,
        /// <summary>string。</summary>
        String,
        /// <summary>float2。</summary>
        Vector2,
        /// <summary>float3。</summary>
        Vector3,
        /// <summary>float4。</summary>
        Vector4,
        /// <summary>
        /// float4，但<b>被声明为颜色</b>（检查器改用取色器）。
        /// <para>
        /// ★ 只在<b>编辑侧</b>改变控件与 Xna 原生类型（<c>Color</c>）；写进 <c>Effect</c> 时仍然是
        /// float4（<c>Color.ToVector4()</c>），所以落盘文本格式与既有存档完全兼容。
        /// </para>
        /// </summary>
        Color,
        /// <summary>矩阵（float4x4 等）—— 暂不在检查器内编辑。</summary>
        Matrix,
        /// <summary>纹理（走 Sprite 的材质纹理槽，不在参数字典里编辑）。</summary>
        Texture,
        /// <summary>其它 / 数组 / 不支持的形态。</summary>
        Unsupported,
    }

    /// <summary>
    /// 一个 shader 参数的<b>运行时元数据快照</b>（来自 <see cref="EffectParameter"/>）。
    /// <para>
    /// ★ 唯一真相源是编译产物：<see cref="Type"/> + <see cref="Rows"/>/<see cref="Columns"/>。
    /// <b>实测（2026-09，MonoGame WindowsDX）：</b>
    /// <c>float Brightness</c> → Single/1×1；<c>float4 Tint</c> → Single/1×4；
    /// <c>Texture2D SpriteTexture</c> → Texture2D/0×0。
    /// </para>
    /// <para>
    /// ★★ <b><see cref="Elements"/> 对非数组参数是 0，不是 1</b> ——
    /// <c>EffectParameter.Elements.Count</c> 是「数组元素个数」，普通参数恒为 <b>0</b>。
    /// 早先把它当"分量数"用，会让所有参数算出 0 分量、全部解析失败。
    /// 分量数一律用 <see cref="Components"/>（= Rows × Columns）。
    /// </para>
    /// </summary>
    public sealed record ShaderParameterInfo(
        string Name,
        EffectParameterType Type,
        int Rows,
        int Columns,
        int Elements,
        string? Semantic)
    {
        /// <summary>分量数 = Rows × Columns（<c>float4</c> → 1×4 = 4）。</summary>
        public int Components => Rows * Columns;

        /// <summary>是否为数组参数（如 <c>float4 Tint[4]</c>）。</summary>
        public bool IsArray => Elements > 0;

        /// <summary>可编辑形态。</summary>
        public ShaderParameterKind Kind => Classify(Type, Components, IsArray);

        /// <summary>是否可在检查器里用控件编辑（纹理走材质纹理槽；矩阵/数组暂不支持）。</summary>
        public bool IsEditable => Kind is ShaderParameterKind.Scalar or ShaderParameterKind.Int
            or ShaderParameterKind.Bool or ShaderParameterKind.String
            or ShaderParameterKind.Vector2 or ShaderParameterKind.Vector3
            or ShaderParameterKind.Vector4 or ShaderParameterKind.Color;

        /// <summary>按类型 + 分量数判定形态（纯函数，可自检）。</summary>
        public static ShaderParameterKind Classify(EffectParameterType type, int components, bool isArray)
        {
            if (isArray) return ShaderParameterKind.Unsupported;
            switch (type)
            {
                case EffectParameterType.Single:
                    return components switch
                    {
                        1 => ShaderParameterKind.Scalar,
                        2 => ShaderParameterKind.Vector2,
                        3 => ShaderParameterKind.Vector3,
                        4 => ShaderParameterKind.Vector4,
                        _ => ShaderParameterKind.Unsupported,
                    };
                case EffectParameterType.Int32: return ShaderParameterKind.Int;
                case EffectParameterType.Bool: return ShaderParameterKind.Bool;
                case EffectParameterType.String: return ShaderParameterKind.String;
                case EffectParameterType.Texture:
                case EffectParameterType.Texture1D:
                case EffectParameterType.Texture2D:
                case EffectParameterType.Texture3D:
                case EffectParameterType.TextureCube:
                    return ShaderParameterKind.Texture;
                default:
                    return ShaderParameterKind.Unsupported;   // Void / 其它
            }
        }
    }

    /// <summary>
    /// 从 <see cref="Effect"/> / <see cref="Shader"/> 反射参数表（检查器「材质·参数」的真相源）。
    /// </summary>
    public static class ShaderParameterReflection
    {
        /// <summary>列出 shader 的全部参数（含纹理与不可编辑项；调用方按 <see cref="ShaderParameterInfo.IsEditable"/> 过滤）。</summary>
        public static IReadOnlyList<ShaderParameterInfo> Describe(Shader? shader) => Describe(shader?.Effect);

        /// <summary>列出 Effect 的全部参数。shader/effect 为 null 时返回空表。</summary>
        public static IReadOnlyList<ShaderParameterInfo> Describe(Effect? effect)
        {
            var list = new List<ShaderParameterInfo>();
            if (effect == null) return list;
            foreach (var p in effect.Parameters)
            {
                if (p == null) continue;
                list.Add(new ShaderParameterInfo(
                    p.Name ?? string.Empty,
                    p.ParameterType,
                    p.RowCount,
                    p.ColumnCount,
                    p.Elements.Count,
                    p.Semantic));
            }
            return list;
        }
    }

    /// <summary>
    /// 材质参数条目里的<b>可选类型声明</b>（<c>name(Type)=value</c> 的括号部分）。
    /// <para>
    /// 用途：把 shader 侧的标量类型「声明」成更合手的 <b>Xna 原生类型</b>，让检查器换控件：
    /// <c>float→float</c>、<c>float2→Vector2</c>、<c>float3→Vector3</c>、
    /// <c>float4→Vector4 或 Color</c>（Color ⇒ 取色器）。
    /// <b>不声明</b>就用按 shader 参数表自动推断的编辑格式（向后兼容）。
    /// </para>
    /// <para>
    /// ★ 声明只<b>细化</b>、不改变底层：分量数必须和 shader 实际类型相容，否则整条声明被忽略并告警
    /// （例如把 <c>float</c> 声成 <c>Vector3</c> 是无意义的）。写进 Effect 的值仍然是 float/floatN
    /// （Color 也经 <c>ToVector4()</c>），所以落盘文本格式不变。
    /// </para>
    /// </summary>
    public static class ShaderParamTypeDecl
    {
        /// <summary>可用的声明名（按此顺序出现在检查器下拉里；不含"自动"）。</summary>
        public static readonly IReadOnlyList<string> Names = new[]
        {
            "float", "Vector2", "Vector3", "Vector4", "Color", "int", "bool", "string",
        };

        /// <summary>声明名 → 形态。无法识别返回 false。</summary>
        public static bool TryParse(string? decl, out ShaderParameterKind kind)
        {
            kind = ShaderParameterKind.Unsupported;
            if (string.IsNullOrWhiteSpace(decl)) return false;
            switch (decl!.Trim())
            {
                case "float": case "Float": kind = ShaderParameterKind.Scalar; return true;
                case "Vector2": kind = ShaderParameterKind.Vector2; return true;
                case "Vector3": kind = ShaderParameterKind.Vector3; return true;
                case "Vector4": kind = ShaderParameterKind.Vector4; return true;
                case "Color": kind = ShaderParameterKind.Color; return true;
                case "int": case "Int": kind = ShaderParameterKind.Int; return true;
                case "bool": case "Bool": kind = ShaderParameterKind.Bool; return true;
                case "string": case "String": kind = ShaderParameterKind.String; return true;
                default: return false;
            }
        }

        /// <summary>形态 → 声明名（不可声明的形态返回 null）。</summary>
        public static string? NameOf(ShaderParameterKind kind) => kind switch
        {
            ShaderParameterKind.Scalar => "float",
            ShaderParameterKind.Vector2 => "Vector2",
            ShaderParameterKind.Vector3 => "Vector3",
            ShaderParameterKind.Vector4 => "Vector4",
            ShaderParameterKind.Color => "Color",
            ShaderParameterKind.Int => "int",
            ShaderParameterKind.Bool => "bool",
            ShaderParameterKind.String => "string",
            _ => null,
        };

        /// <summary>
        /// 声明是否可以用于该参数（<b>只允许同族细化，不允许跨族/改分量数</b>）。
        /// <list type="bullet">
        /// <item>自动为 <c>Scalar</c> ⇒ 只能声明 <c>float</c>；</item>
        /// <item><c>Vector2/3</c> ⇒ 只能声明同分量数的 <c>Vector2/3</c>；</item>
        /// <item><c>Vector4</c> ⇒ 可声明 <c>Vector4</c> 或 <c>Color</c>（都是 4 分量）；</item>
        /// <item><c>Int/Bool/String</c> ⇒ 只能声明自身。</item>
        /// </list>
        /// </summary>
        public static bool IsCompatible(ShaderParameterKind auto, ShaderParameterKind declared)
            => declared switch
            {
                ShaderParameterKind.Scalar => auto == ShaderParameterKind.Scalar,
                ShaderParameterKind.Vector2 => auto == ShaderParameterKind.Vector2,
                ShaderParameterKind.Vector3 => auto == ShaderParameterKind.Vector3,
                ShaderParameterKind.Vector4 => auto == ShaderParameterKind.Vector4,
                ShaderParameterKind.Color => auto == ShaderParameterKind.Vector4,
                ShaderParameterKind.Int => auto == ShaderParameterKind.Int,
                ShaderParameterKind.Bool => auto == ShaderParameterKind.Bool,
                ShaderParameterKind.String => auto == ShaderParameterKind.String,
                _ => false,
            };

        /// <summary>解析声明并校验相容性；不可用返回 null（调用方按"未声明"处理，可选告警）。</summary>
        public static ShaderParameterKind? Resolve(string? decl, ShaderParameterKind auto)
        {
            if (!TryParse(decl, out var declared)) return null;
            return IsCompatible(auto, declared) ? declared : null;
        }
    }
}
