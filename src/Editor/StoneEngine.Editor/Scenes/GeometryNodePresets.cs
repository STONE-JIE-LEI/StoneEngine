using System;
using System.Collections.Generic;

namespace StoneEngine.Editor.Scenes
{
    /// <summary>2D 几何节点预设的种类（仅决定自动生成哪种白色形状素材）。</summary>
    public enum GeometryNodePresetKind
    {
        Circle,
        Ellipse,
        Triangle,
        Rectangle,
        Square,
        RoundedRectangle,
        Diamond,
        Line
    }

    /// <summary>
    /// 一种「2D 几何节点」预设：节点名、程序化纹理尺寸与在工程 Content 下的稳定资源名。
    /// <para>
    /// 预设不引入新节点/组件类型：最终仍是普通 Node + 现有 Sprite（纹理为编辑器生成的白色透明 PNG）。
    /// 因此保存/重开/构建都走现有 Sprite 资产管线，颜色/缩放/旋转也沿用 Sprite 的全部能力。
    /// </para>
    /// </summary>
    public sealed record GeometryNodePreset(
        GeometryNodePresetKind Kind,
        string Key,
        string Label,
        int Width,
        int Height)
    {
        /// <summary>相对于工程 Content 的纹理路径（落盘用正斜杠）。</summary>
        public string RelativePath => "EngineContent/Shapes/" + Key + ".png";

        /// <summary>资源管理器键名（相对 Content 去扩展名，正斜杠）。</summary>
        public string AssetName => "EngineContent/Shapes/" + Key;
    }

    /// <summary>2D 几何预设清单（菜单顺序）。</summary>
    public static class GeometryNodePresets
    {
        public static readonly GeometryNodePreset Circle =
            new(GeometryNodePresetKind.Circle, "circle", "圆形", 128, 128);

        public static readonly GeometryNodePreset Ellipse =
            new(GeometryNodePresetKind.Ellipse, "ellipse", "椭圆", 160, 96);

        public static readonly GeometryNodePreset Triangle =
            new(GeometryNodePresetKind.Triangle, "triangle", "三角形", 144, 128);

        public static readonly GeometryNodePreset Rectangle =
            new(GeometryNodePresetKind.Rectangle, "rectangle", "矩形", 160, 96);

        public static readonly GeometryNodePreset Square =
            new(GeometryNodePresetKind.Square, "square", "正方形", 112, 112);

        public static readonly GeometryNodePreset RoundedRectangle =
            new(GeometryNodePresetKind.RoundedRectangle, "rounded_rectangle", "圆角矩形", 160, 96);

        public static readonly GeometryNodePreset Diamond =
            new(GeometryNodePresetKind.Diamond, "diamond", "菱形", 120, 120);

        public static readonly GeometryNodePreset Line =
            new(GeometryNodePresetKind.Line, "line", "线段", 192, 16);

        public static readonly IReadOnlyList<GeometryNodePreset> All = new[]
        {
            Circle, Ellipse, Triangle, Rectangle, Square, RoundedRectangle, Diamond, Line
        };

        public static GeometryNodePreset Get(GeometryNodePresetKind kind)
        {
            foreach (GeometryNodePreset preset in All)
                if (preset.Kind == kind) return preset;
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知的 2D 几何节点预设");
        }
    }
}
