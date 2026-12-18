using System;
using StoneEngine.Core;
using StoneEngine.Rendering;

namespace StoneEngine.Editor;

/// <summary>编辑器视口导航操作（右键菜单 / 快捷键共用；与滚轮缩放同一套相机标脏口径）。</summary>
public sealed partial class EditorApp
{
    private const float ViewportZoomMin = 0.05f;
    private const float ViewportZoomMax = 32f;

    /// <summary>当前编辑器视口相机缩放（无相机时返回 1）。</summary>
    public float ViewportZoom => EditScene?.EditorCamera?.Zoom ?? 1f;

    /// <summary>
    /// 按倍率缩放编辑器视口（如 1.1 = 放大 10%，0.9 = 缩小 10%）。
    /// 与滚轮缩放一致：保持相机中心不动、夹到 0.05–32，并标脏相机所属场景。
    /// </summary>
    public void ZoomViewportBy(float factor)
    {
        if (float.IsNaN(factor) || float.IsInfinity(factor) || factor <= 0f) return;
        ZoomViewportTo(ViewportZoom * factor);
    }

    /// <summary>把编辑器视口缩放设为指定值（夹到 0.05–32；无变化时不标脏）。</summary>
    public void ZoomViewportTo(float zoom)
    {
        Camera2D? cam = EditScene?.EditorCamera;
        if (cam == null) return;
        if (float.IsNaN(zoom) || float.IsInfinity(zoom)) return;

        float before = cam.Zoom;
        float next = Math.Clamp(zoom, ViewportZoomMin, ViewportZoomMax);
        if (Math.Abs(next - before) < 0.0001f) return;

        cam.Zoom = next;
        _viewport?.MarkCameraDirty(cam);
        DebugLog.Info($"[视口] 缩放 {before:0.###} → {next:0.###}（{next * 100f:0}%）");
    }

    /// <summary>重置编辑器视口缩放到 100%（不改变相机位置）。</summary>
    public void ResetViewportZoom() => ZoomViewportTo(1f);
}
