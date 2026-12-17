using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace StoneEngine.ImGui
{
    /// <summary>
    /// Dear ImGui 内置 <c>DockBuilder</c> 的 cimgui 原生导出包装。
    /// <para>
    /// ImGui.NET 1.91 没有 DockBuilder 的托管包装（<c>ImGuiNET.ImGui</c> 只暴露了 <c>DockSpace</c>），
    /// 但 <c>cimgui.dll</c> 导出了 <c>igDockBuilderRemoveNode / AddNode / SetNodeSize / SplitNode /
    /// DockWindow / Finish</c>。这里只做薄封装，供编辑器建立默认停靠布局使用——
    /// 必须已在 ImGui 帧内（<c>NewFrame()</c> 之后、<c>Render()</c> 之前）调用。
    /// </para>
    /// <para>
    /// 关键约定（踩过的坑）：
    /// <list type="bullet">
    /// <item><c>AddNode</c> 的 flags 必须带 <see cref="ImGuiDockNodeFlagsDockSpace"/>（0x400），
    /// 否则重建出来的是普通节点而不是 Dockspace 根节点；</item>
    /// <item>中央节点透传由 <c>ImGui.DockSpace(..., ImGuiDockNodeFlags.PassthruCentralNode)</c>（0x8）
    /// 负责，重建后要在同一帧/后续帧继续传；</item>
    /// <item><c>DockWindow</c> 的窗口名是 UTF-8 字节（含中文）；这里显式用
    /// <see cref="UnmanagedType.LPUTF8Str"/>，与 ImGui.NET 的 <c>Begin("视口")</c> 同编码，
    /// 否则中文标题查不到窗口，节点会空、面板全部漂浮；</item>
    /// <item><c>DockBuilderDockWindow</c> 只能按<b>已登记</b>的窗口名排队停靠：首次编辑器
    /// Draw 的 DockSpace 阶段面板窗口还没创建，需等面板至少画过一帧后再重建。</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class ImGuiDockBuilder
    {
        private const string LibraryName = "cimgui";

        /// <summary><c>ImGuiDockNodeFlags_DockSpace</c>（0x400）：DockBuilderAddNode 重建 Dockspace 根节点时必传。</summary>
        public const uint ImGuiDockNodeFlagsDockSpace = 0x400;

        /// <summary><c>ImGuiDockNodeFlags_PassthruCentralNode</c>（0x8）：中央节点透传给场景视口。</summary>
        public const uint ImGuiDockNodeFlagsPassthruCentralNode = 0x8;

        /// <summary>cimgui <c>ImGuiDir</c> 枚举值（与 ImGui 内部一致；<c>None=-1</c> 不用于切分）。</summary>
        public enum DockDir
        {
            Left = 0,
            Right = 1,
            Up = 2,
            Down = 3,
        }

        /// <summary>移除指定 Dockspace 节点及其全部子节点（ImGui 会同步清理相关窗口的停靠状态）。</summary>
        public static void RemoveNode(uint nodeId)
        {
            if (nodeId == 0) return;
            igDockBuilderRemoveNode(nodeId);
        }

        /// <summary>
        /// 创建（或重建）指定 ID 的 Dockspace 根节点。
        /// 调用方通常先 <see cref="RemoveNode"/>，再以 <see cref="ImGuiDockNodeFlagsDockSpace"/> 调用本方法。
        /// </summary>
        /// <returns>节点 ID（一般等于传入的 nodeId）。</returns>
        public static uint AddNode(uint nodeId, uint flags = ImGuiDockNodeFlagsDockSpace)
        {
            return igDockBuilderAddNode(nodeId, flags);
        }

        /// <summary>设置节点尺寸（像素；通常为 DockSpace 工作区大小）。应在切分前调用。</summary>
        public static void SetNodeSize(uint nodeId, Vector2 size)
        {
            if (nodeId == 0) return;
            igDockBuilderSetNodeSize(nodeId, size);
        }

        /// <summary>
        /// 沿 <paramref name="dir"/> 方向从 <paramref name="nodeId"/> 切分出新节点。
        /// <paramref name="sizeRatioForNodeAtDir"/> 是分给 dir 侧节点的比例（0..1，相对被切分的节点）。
        /// </summary>
        /// <param name="nodeId">被切分的节点。</param>
        /// <param name="dir">新节点位于哪一侧。</param>
        /// <param name="sizeRatioForNodeAtDir">dir 侧所占比例（0..1）。</param>
        /// <param name="idAtDir">dir 侧新节点 ID。</param>
        /// <param name="idAtOppositeDir">另一侧（剩余）节点 ID。</param>
        /// <returns>与 cimgui 一致：返回另一侧（remainder）节点 ID；也可用 out 参数取值。</returns>
        public static uint SplitNode(uint nodeId, DockDir dir, float sizeRatioForNodeAtDir,
            out uint idAtDir, out uint idAtOppositeDir)
        {
            return igDockBuilderSplitNode(nodeId, (int)dir, sizeRatioForNodeAtDir,
                out idAtDir, out idAtOppositeDir);
        }

        /// <summary>
        /// 把指定标题的 ImGui 窗口停靠到节点。窗口名按 UTF-8 传递（中文标题必须与 Begin 的标题一致）。
        /// 目标窗口必须已经在 ImGui 中登记（之前或本帧已 Begin 过），否则该调用无效果。
        /// </summary>
        public static void DockWindow(string windowName, uint nodeId)
        {
            if (string.IsNullOrEmpty(windowName) || nodeId == 0) return;
            igDockBuilderDockWindow(windowName, nodeId);
        }

        /// <summary>结束本批 DockBuilder 操作并让重建后的节点树生效。应在所有切分/停靠调用之后执行一次。</summary>
        public static void Finish(uint nodeId)
        {
            if (nodeId == 0) return;
            igDockBuilderFinish(nodeId);
        }

        /// <summary>指定节点当前是否仍存在于 ImGui Dock 树中（用于在用户重排/销毁节点后避免引用失效 ID）。</summary>
        public static bool HasNode(uint nodeId)
        {
            if (nodeId == 0) return false;
            return igDockBuilderGetNode(nodeId) != IntPtr.Zero;
        }

        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "igDockBuilderRemoveNode")]
        private static extern void igDockBuilderRemoveNode(uint nodeId);

        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "igDockBuilderAddNode")]
        private static extern uint igDockBuilderAddNode(uint nodeId, uint flags);

        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "igDockBuilderSetNodeSize")]
        private static extern void igDockBuilderSetNodeSize(uint nodeId, Vector2 size);

        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "igDockBuilderSplitNode")]
        private static extern uint igDockBuilderSplitNode(uint nodeId, int splitDir, float sizeRatioForNodeAtDir,
            out uint outIdAtDir, out uint outIdAtOppositeDir);

        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "igDockBuilderDockWindow")]
        private static extern void igDockBuilderDockWindow(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string windowName, uint nodeId);

        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "igDockBuilderFinish")]
        private static extern void igDockBuilderFinish(uint nodeId);

        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "igDockBuilderGetNode")]
        private static extern IntPtr igDockBuilderGetNode(uint nodeId);
    }
}
