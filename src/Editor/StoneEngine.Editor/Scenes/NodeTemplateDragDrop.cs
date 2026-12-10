using System;
using System.Runtime.InteropServices;

namespace StoneEngine.Editor.Scenes
{
    /// <summary>
    /// 「模板资产 → 层级/视口」拖拽的共享通道。
    /// <para>与 <see cref="SceneTabDragDrop"/> 同款：payload 只负责拖拽会话，真实资产名走静态字段（零拷贝）。</para>
    /// </summary>
    public static class NodeTemplateDragDrop
    {
        /// <summary>拖拽负载标识。</summary>
        public const string PayloadId = "DSH_NODE_TEMPLATE";

        /// <summary>拖拽中的模板资产名（如 <c>Templates/Player</c>）。</summary>
        public static string? PendingAssetName;

        /// <summary>payload 用的 4 字节缓冲。</summary>
        public static readonly nint PayloadBuffer = Marshal.AllocHGlobal(sizeof(int));

        /// <summary>设置拖拽源。</summary>
        public static void SetSource(string assetName)
        {
            PendingAssetName = assetName;
            ImGuiNET.ImGui.SetDragDropPayload(PayloadId, PayloadBuffer, sizeof(int));
            ImGuiNET.ImGui.TextUnformatted("实例化模板：" + assetName);
        }

        /// <summary>清空拖拽源。</summary>
        public static void Clear() => PendingAssetName = null;
    }
}
