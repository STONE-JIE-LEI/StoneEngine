using Microsoft.Xna.Framework;
using System;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Core
{
    /// <summary>
    /// 2D 相机契约。定义相机在 2D 世界中的视点（位置、原点、缩放、旋转）及世界↔屏幕坐标变换，
    /// 并提供视图/投影矩阵供渲染与视锥剔除。多相机可通过 <see cref="Priority"/> 与 <see cref="Enabled"/> 分层控制绘制顺序。
    /// </summary>
    public interface ICamera2D
    {
        /// <summary>相机在世界坐标系中的位置（视点中心对应的世界坐标）。</summary>
        Vector2 Position { get; set; }

        /// <summary>相机视点的锚点（相对视口的比例偏移，0.5,0.5 表示居中）。</summary>
        Vector2 Origin { get; set; }

        /// <summary>缩放系数（&gt;1 放大，&lt;1 缩小）。</summary>
        float Zoom { get; set; }

        /// <summary>旋转角度（弧度）。</summary>
        float Rotation { get; set; }

        /// <summary>相机视口中心对应的世界坐标。</summary>
        Vector2 Center { get; }

        /// <summary>
        /// 获取游戏画面在窗口工作区中的实际边界（present bounds）。
        /// 设计分辨率经信箱/拉伸后映射到窗口的像素范围；
        /// 用此矩形可直接把设计空间的 HUD/调试线绘制到正确的屏幕位置。
        /// </summary>
        /// <returns>窗口像素矩形。</returns>
        Rectangle PresentBounds { get; }

        /// <summary>绘制优先级，数值越小越先绘制（用于多相机分层叠加）。</summary>
        int Priority { get; set; }

        /// <summary>是否启用。禁用相机不参与渲染。</summary>
        bool Enabled { get; set; }

        /// <summary>任意用户标签对象，便于在集合中按引用检索。</summary>
        object Tag { get; set; }

        /// <summary>获取视图矩阵（世界→视图变换）。</summary>
        /// <returns>视图矩阵。</returns>
        Matrix GetViewMatrix();

        /// <summary>
        /// 获取「世界→窗口」组合矩阵：先经相机视图矩阵（世界→设计空间），再经呈现变换（设计空间→窗口，
        /// 即信箱缩放 + 居中偏移）。用于 <see cref="RenderManager"/> 的 <c>Rendered</c> 事件之后、
        /// 批已结束于后备缓冲（窗口像素空间）的调试叠加层：
        /// 直接以<b>世界坐标</b>提交 SpriteBatch，结果会正好落在被 blit 到窗口的场景画面之上——
        /// 即使窗口尺寸 ≠ 虚拟分辨率（信箱/拉伸适配）也保持对齐。
        /// <para>等价数学：<c>window = Transform(world, GetViewMatrix()) * presentScale + presentOffset</c>，
        /// 与 <see cref="WorldToScreen(Vector2)"/> 逐点一致。</para>
        /// </summary>
        /// <returns>世界→窗口组合矩阵；相机为 null 时调用方应回退到 <see cref="Matrix.Identity"/>。</returns>
        Matrix GetViewToScreenMatrix();

        /// <summary>
        /// 获取投影矩阵（通常由"屏幕/RT 尺寸 + 正交"构成）。
        /// 视锥剔除、阴影、后期效果需要 View×Projection 组合来精确得到 clip-space 或屏幕-space 对应关系。
        /// </summary>
        /// <returns>投影矩阵。</returns>
        Matrix GetProjectionMatrix();

        /// <summary>
        /// 便捷：View × Projection 组合矩阵，直接用于构建视锥 6 个裁剪平面。
        /// </summary>
        /// <returns>视图投影组合矩阵。</returns>
        Matrix GetViewProjectionMatrix();

        /// <summary>获取视图矩阵的逆（视图→世界变换）。</summary>
        /// <returns>逆视图矩阵。</returns>
        Matrix GetInverseMatrix();

        /// <summary>
        /// 窗口屏幕坐标（像素）转换为世界坐标。先按呈现变换（虚拟分辨率适配的信箱缩放 + 偏移）
        /// 逆推回设计空间，再经相机逆矩阵转世界。与 <see cref="WorldToScreen(Vector2)"/> 互为逆变换。
        /// <para>直接把 <c>MouseState.X/Y</c> 等窗口像素喂进来即可正确拾取，
        /// 窗口尺寸 ≠ 虚拟分辨率时依然准确。</para>
        /// </summary>
        /// <param name="screen">窗口像素坐标。</param>
        /// <returns>对应世界坐标。</returns>
        Vector2 ScreenToWorld(Vector2 screen);

        /// <summary>窗口屏幕坐标（分量）转换为世界坐标。语义同 <see cref="ScreenToWorld(Vector2)"/>。</summary>
        Vector2 ScreenToWorld(float screenX, float screenY);

        /// <summary>
        /// 世界坐标转换为窗口屏幕坐标（像素）。先经相机矩阵转设计空间，再经呈现变换缩放到窗口。
        /// 与 <see cref="ScreenToWorld(Vector2)"/> 互为逆变换。用于把世界几何画到窗口屏幕
        /// （如调试 HUD、拾取框、中心线）。
        /// </summary>
        /// <param name="world">世界坐标。</param>
        /// <returns>窗口像素坐标。</returns>
        Vector2 WorldToScreen(Vector2 world);

        /// <summary>世界坐标（分量）转换为窗口屏幕坐标。语义同 <see cref="WorldToScreen(Vector2)"/>。</summary>
        Vector2 WorldToScreen(float worldX, float worldY);

        // ============ 阶段 3：相机栈 + 层遮罩 ============

        /// <summary>
        /// 层遮罩：按位与 <c>RenderLayer.MaskBit</c> 决定是否绘制该层。
        /// <para>默认 <c>ulong.MaxValue</c>（绘制全部层）—— 不参与栈的相机这个值无意义。</para>
        /// </summary>
        ulong CullingMask { get; set; }

        /// <summary>
        /// 是否参与相机栈（阶段 3）。仅参与栈的相机才会被 <c>RenderManager</c> 逐台渲染；
        /// <para>默认 false：不声明时不改变现有单相机行为。</para>
        /// </summary>
        bool ParticipatesInStack { get; set; }

        /// <summary>多相机叠加方式（后相机如何叠到已有画面上）。</summary>
        CameraStackBlendMode StackBlend { get; set; }
    }

    /// <summary>
    /// 相机栈叠加方式：决定后一台相机如何叠到前一台的输出上。
    /// <list type="bullet">
    /// <item><see cref="Override"/>：直接覆盖（不透明区域替换）—— 默认、最常用。</item>
    /// <item><see cref="Additive"/>：加法混合（HDR 下用于光效叠加层）。</item>
    /// </list>
    /// </summary>
    public enum CameraStackBlendMode
    {
        /// <summary>覆盖：后相机画面直接替换前相机的对应像素。</summary>
        Override = 0,
        /// <summary>加法：后相机画面加到前相机上（用于光效/HUD 叠加）。</summary>
        Additive = 1,
    }

    /// <summary>
    /// 相机工厂契约。由 <c>StoneEngine.Rendering</c> 的 <c>Camera2DFactory</c> 实现，
    /// 经 <c>Services</c> 注册，供引擎创建具体相机实例，使 Core 层不依赖具体相机类型。
    /// </summary>
    public interface ICameraFactory
    {
        /// <summary>创建一个相机实例。</summary>
        /// <returns>新的相机对象。</returns>
        object CreateCamera();
    }
}
