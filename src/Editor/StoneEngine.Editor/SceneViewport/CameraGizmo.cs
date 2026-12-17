using System;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Editor.Scenes;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using Color = Microsoft.Xna.Framework.Color;
using RectangleF = StoneEngine.Core.RectangleF;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>
    /// Camera2D 的编辑器适配器：选中时在编辑视口叠加绘制该相机的<b>视口范围</b>
    /// （世界空间四边形 + 中心点 + 构图中线）—— 所见即「这台相机在运行时会拍到的世界区域」。
    /// <para>
    /// 视口世界四角用<b>相机自身的 ScreenToWorld</b> 从设计空间（虚拟分辨率）四角逆变换得到：
    /// Rotation / Origin / Zoom 全部自动正确（旋转相机的视口是旋转四边形）。
    /// 相机坐标系恒为虚拟分辨率（<see cref="Camera2D.Bounds"/>，不随窗口变），故该范围即运行时取景框。
    /// </para>
    /// <para>
    /// ★ 只读可视化：<see cref="Pick"/> 恒 false 不拦截鼠标（移动相机 = 拖节点，TransformGizmo 已管）；
    /// 拖拽生命周期为接口占位（空实现）。
    /// </para>
    /// </summary>
    public sealed class CameraGizmo : IComponentGizmo
    {
        private readonly EditorApp _app;

        public CameraGizmo(EditorApp app) { _app = app; }

        public bool CanEdit(IComponent component) => component is Camera2D;

        /// <summary>
        /// 相机视口的世界四角（<b>纯函数</b>，供自检几何断言）。
        /// 把<b>设计空间</b>矩形 <see cref="Camera2D.Bounds"/> 的四角经相机逆视图矩阵转回世界空间，
        /// 顺序：左上 → 右上 → 右下 → 左下（沿视口边界）。
        /// <para>
        /// ★ 必须用 <see cref="Camera2D.DesignToWorld"/>，<b>不能</b>用 <see cref="Camera2D.ScreenToWorld"/>：
        /// 后者收的是<b>窗口像素</b>，会把 Bounds（已是设计空间）再除以一次呈现缩放 ——
        /// 实测编辑器里 1280×720 的取景框被算成 1138×633 且左上角不动、右侧/下侧内缩，
        /// 表现就是「相机取景范围与实际不符」（用户报障）。而且这个错误还随视口大小漂移
        /// （呈现缩放 = 呈现矩形/设计分辨率），所以取景框会"越拖越不对"。
        /// </para>
        /// </summary>
        public static Vector2[] ComputeViewportCorners(Camera2D camera)
        {
            // 运行时设计取景框（设计分辨率尺寸、以当前视口中心居中）：
            // 编辑器自由比例视口下 Camera2D.Bounds 是视口 RT 像素空间，不能再直接当设计取景框用。
            var b = camera.GetDesignFrameBounds();
            return new[]
            {
                camera.DesignToWorld(new Vector2(b.Left,  b.Top)),     // 左上
                camera.DesignToWorld(new Vector2(b.Right, b.Top)),     // 右上
                camera.DesignToWorld(new Vector2(b.Right, b.Bottom)),  // 右下
                camera.DesignToWorld(new Vector2(b.Left,  b.Bottom)),  // 左下
            };
        }

        public bool Pick(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen) => false;

        public void BeginDrag(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen) { }

        public void UpdateDrag(Node node, IComponent component, Camera2D cam, Vector2 mouseScreen) { }

        public void CommitDrag(Node node, IComponent component) { }

        public void Draw(DebugDraw g, EditorScene scene, Node node, IComponent component, bool active)
        {
            if (component is not Camera2D camera) return;
            var editorCam = scene.EditorCamera;
            if (editorCam == null) return;

            Vector2[] corners;
            try { corners = ComputeViewportCorners(camera); }
            catch { return; }   // 未挂载等异常状态：本轮跳过（可视化异常不该打断整帧 overlay）

            float thick = editorCam.ScreenLengthToWorld(active ? 2.5f : 2f);
            float handle = editorCam.ScreenLengthToWorld(9f);
            var box = active ? new Color(90, 210, 255, 235) : new Color(90, 210, 255, 150);
            var soft = new Color(90, 210, 255, 55);

            // 视口边界（沿四角闭合）
            for (int i = 0; i < 4; i++)
                g.DrawLine(corners[i], corners[(i + 1) & 3], box, thick);

            // 四角标记（与 ColliderGizmo 角点句柄同视觉语言的小方块）
            foreach (var c in corners)
                g.DrawRectangle(new RectangleF(c.X - handle * 0.5f, c.Y - handle * 0.5f, handle, handle),
                    Color.White, thick * 0.6f);

            // 相机中心点（Center == Position：视口中心像素对应的世界坐标）
            Vector2 center = camera.Position;
            float dot = editorCam.ScreenLengthToWorld(6f);
            g.DrawRectangle(new RectangleF(center.X - dot * 0.5f, center.Y - dot * 0.5f, dot, dot),
                box, thick * 0.6f);

            // 构图中线（水平/垂直，连四边中点 —— 旋转相机的"中线"随之旋转，仍过中心）
            Vector2 m01 = (corners[0] + corners[1]) * 0.5f, m12 = (corners[1] + corners[2]) * 0.5f;
            Vector2 m23 = (corners[2] + corners[3]) * 0.5f, m30 = (corners[3] + corners[0]) * 0.5f;
            g.DrawLine(m30, m12, soft, thick * 0.5f);
            g.DrawLine(m01, m23, soft, thick * 0.5f);
        }
    }
}
