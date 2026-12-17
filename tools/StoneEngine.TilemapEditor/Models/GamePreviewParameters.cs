using System.Drawing;

namespace StoneEngine.TilemapEditor.Models;

/// <summary>
/// 游戏预览参数（可变 class，支持预览模式下键盘实时修改相机坐标）。
/// <para>居中模式/偏移参数不在此模型中——复用 EditorTileMap.CenterReference/CenterScope 和 EditorLayer.ResolvedOffsetX/Y。</para>
/// </summary>
public sealed class GamePreviewParameters
{
    /// <summary>窗口工作区宽度（像素）。对应游戏运行时的实际视口（PreferredBackBufferWidth / Window.ClientBounds 宽），非 VirtualResolution 设计分辨率。</summary>
    public int ViewportW { get; set; } = 800;

    /// <summary>窗口工作区高度（像素）。对应游戏运行时的实际视口（PreferredBackBufferHeight / Window.ClientBounds 高），非 VirtualResolution 设计分辨率。</summary>
    public int ViewportH { get; set; } = 600;

    /// <summary>相机世界坐标 X。</summary>
    public float CameraX { get; set; } = 0f;

    /// <summary>相机世界坐标 Y。</summary>
    public float CameraY { get; set; } = 0f;

    /// <summary>相机原点 X（0~1，相对视口宽；0.5 = 居中）。</summary>
    public float OriginX { get; set; } = 0.5f;

    /// <summary>相机原点 Y（0~1，相对视口高；0.5 = 居中）。</summary>
    public float OriginY { get; set; } = 0.5f;

    /// <summary>相机缩放（1.0 = 1:1）。</summary>
    public float CameraZoom { get; set; } = 1.0f;

    /// <summary>是否显示视口范围框。</summary>
    public bool ShowViewportFrame { get; set; } = true;

    /// <summary>是否显示屏幕中心十字线。</summary>
    public bool ShowCenterCross { get; set; } = true;

    /// <summary>是否显示游戏屏幕网格。</summary>
    public bool ShowGameGrid { get; set; } = false;

    /// <summary>是否允许观察视口之外的部分（显示全貌）。开启时取消视口裁剪、按画布范围显示所有可见瓦片；关闭时严格裁剪到视口矩形，与引擎输出 1:1。</summary>
    public bool ShowOverflow { get; set; } = true;

    /// <summary>默认参数实例。</summary>
    public static GamePreviewParameters Default => new();

    /// <summary>浅拷贝。</summary>
    public GamePreviewParameters Clone()
    {
        return new GamePreviewParameters
        {
            ViewportW = ViewportW,
            ViewportH = ViewportH,
            CameraX = CameraX,
            CameraY = CameraY,
            OriginX = OriginX,
            OriginY = OriginY,
            CameraZoom = CameraZoom,
            ShowViewportFrame = ShowViewportFrame,
            ShowCenterCross = ShowCenterCross,
            ShowGameGrid = ShowGameGrid,
            ShowOverflow = ShowOverflow,
        };
    }

    /// <summary>相机原点像素坐标（= Origin × 视口尺寸）。</summary>
    public PointF OriginInPixels => new(OriginX * ViewportW, OriginY * ViewportH);
}
