using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Rendering;
using StoneEngine.Utils;

namespace GameDemo
{
    /// <summary>
    /// 玩家跟随鼠标点击位置移动，并绘制"角色→目标"连线（调试用）。
    /// 演示两种等价的输入取法：
    /// <list type="bullet">
    /// <item><b>轮询风格</b>：在 Update 里每帧 <c>inputLayer.GetMouseButtonDown(MouseButton.Left)</c>；</item>
    /// <item><b>事件风格（推荐）</b>：订阅 <c>inputLayer.MouseDown += ...</c>，仅在真正按下时触发一次，
    ///       且自动遵循输入消费模型（UI hover 在控件上时不会穿透到游戏）。</item>
    /// </list>
    /// 本实现采用事件风格 + <see cref="Camera2DExtensions.GetMouseWorldPosition"/> 一行完成屏幕→世界转换；
    /// 调试连线绘制走 <see cref="DebugDraw.World"/>，省去手动 <c>Begin(transformMatrix: camera.GetViewMatrix())</c> 样板。
    /// </summary>
    public class MouseMovementControl : UpdateableComponent
    {
        private Vector2? _target;
        private Vector2 _nodePos;
        private const int ArriveDist = 2;
        private Scene? _scene;
        private Camera2D? _camera;
        private RenderManager? _renderManager;
        private GamePlayerInputLayer? _inputLayer;

        public float MoveSpeed { get; set; } = 300f;

        protected override void UpdateCore(GameTime gameTime)
        {
            if (_target == null) return;

            _nodePos = MountNode.Transform.GetWorldPosition2D();
            float dX = _target.Value.X - _nodePos.X;
            float dY = _target.Value.Y - _nodePos.Y;
            float dist = MathFEx.Hypot(dX, dY);

            // 到达目标：吸附 + 清空目标，避免来回抖动
            if (dist <= ArriveDist)
            {
                MountNode.Transform.SetPosition2D(_target.Value.X, _target.Value.Y);
                _target = null;
                return;
            }
            // 单位方向向量 * 速度 * 时间 = 本帧位移
            float step = Math.Min(MoveSpeed * gameTime.GetDeltaTime(), dist);
            MountNode.Transform.AddPosition2D(dX / dist * step, dY / dist * step);
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();
            _scene = MountNode?.OwnerScene;
            _camera = _scene?.GetMainCamera() as Camera2D;

            // 拿到渲染管理器并订阅渲染事件，绘制运动路径
            _renderManager = _scene?.Game.GetRenderManager<RenderManager>();
            if (_renderManager != null)
            {
                _renderManager.Rendered += MouseMovementControl_Rendered;
            }
            // —— 事件风格：订阅 GamePlayer 层的 MouseDown（仅左键、且未被 UI 消费时触发）——
            _inputLayer = _scene?.InputPipelineImpl.GetLayer<GamePlayerInputLayer>();
            if (_inputLayer != null)
            {
                _inputLayer.MouseDown += OnMouseDown;
            }
        }

        // 事件回调：鼠标在 GamePlayer 层刚按下（UI 未消费）时触发
        private void OnMouseDown(object? sender, InputLayerMouseButtonEventArgs e)
        {
            if (e.Button != MouseButton.Left || _camera == null || _inputLayer == null) return;
            // 屏幕坐标 → 世界坐标，一行搞定（替代手写 ScreenToWorld + ToVector2）
            _target = _camera.GetMouseWorldPosition(_inputLayer);
        }

        /// <summary>
        /// 组件释放时退订所有引擎事件，避免销毁后渲染/输入回调仍持有引用（内存泄漏 + 对空节点绘制）。
        /// 这是订阅引擎事件（RenderManager.Rendered / InputLayer.MouseDown 等）的必备生命周期钩子。
        /// </summary>
        protected override void Disposing(bool isDisposing)
        {
            if (_renderManager != null)
            {
                _renderManager.Rendered -= MouseMovementControl_Rendered;
            }
            if (_inputLayer != null)
            {
                _inputLayer.MouseDown -= OnMouseDown;
            }
            base.Disposing(isDisposing);
        }

        private void MouseMovementControl_Rendered(object? sender, RenderManagerEventArgs e)
        {
            if (_target == null) return;
            // DebugDraw.World 自动 Begin(相机视图矩阵)+End；坐标直接写世界空间，无需手动屏幕↔世界换算
            using var g = DebugDraw.World(e.SpriteBatch, _camera);
            g.DrawLine(_nodePos, _target.Value, Color.Yellow, thickness: 1.5f);
            g.DrawCircle(_target.Value, 5, Color.Red);
        }
    }
}
