using System;
using System.Runtime.InteropServices;

namespace StoneEngine.Editor.Scenes
{
    /// <summary>
    /// 「内容面板资产 → 视口/层级」拖拽的共享通道。
    /// <para>与 <see cref="NodeTemplateDragDrop"/> 同款：payload 只负责拖拽会话，
    /// 真实资产名走静态字段（零拷贝）。目前用于纹理拖入视口创建 Sprite 节点。</para>
    /// </summary>
    public static class AssetDragDrop
    {
        /// <summary>拖拽负载标识。</summary>
        public const string PayloadId = "STONE_ASSET";

        /// <summary>正在拖拽的资产名（资源管理器键名，如 <c>Sprites/hero</c>）。</summary>
        public static string? PendingAssetName;

        /// <summary>payload 用的 4 字节缓冲（同 <see cref="NodeTemplateDragDrop"/>）。</summary>
        public static readonly nint PayloadBuffer = Marshal.AllocHGlobal(sizeof(int));

        /// <summary>设置拖拽源并绘制拖拽提示。</summary>
        public static void SetSource(string assetName)
        {
            PendingAssetName = assetName;
            ImGuiNET.ImGui.SetDragDropPayload(PayloadId, PayloadBuffer, sizeof(int));
            ImGuiNET.ImGui.TextUnformatted("创建节点：" + assetName);
        }

        /// <summary>清空拖拽源。</summary>
        public static void Clear() => PendingAssetName = null;
    }
}
