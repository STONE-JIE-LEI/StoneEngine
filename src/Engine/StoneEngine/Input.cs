using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine
{
    /// <summary>
    /// 全局静态输入门面。提供对当前 <see cref="IInputSystem"/> 的快捷访问：
    /// 设备集合、活动上下文、键盘/鼠标状态查询（<see cref="GetKeyDown"/> 等边沿查询）、
    /// 动作轴/按钮查询（<see cref="GetAxis"/> / <see cref="GetButton"/>）以及上下文压栈/弹栈。
    /// <para>注意：静态查询不过滤输入层（<see cref="IInputLayer"/>）的消费情况；
    /// 需要按层过滤请通过 <see cref="Scene"/> / <c>InputPipeline.GetLayer&lt;T&gt;()</c> 查询。</para>
    /// </summary>
    public static class Input
    {
        static IInputSystem _inputSystem;

        /// <summary>当前输入系统的设备集合。</summary>
        public static InputDeviceContainer Devices { get { return _inputSystem?.Devices; } }

        /// <summary>当前活动输入上下文。</summary>
        public static IInputContext Context { get { return _inputSystem?.ActiveContext; } }

        /// <summary>当前鼠标位置（设计空间像素）。
        /// <para>窗口鼠标坐标先经活动相机的 <c>ScreenToWorld</c>（含呈现变换逆推）转到世界坐标，
        /// 保证虚拟分辨率适配窗口缩放后鼠标拾取仍准确。</para>
        /// </summary>
        public static Point MousePosition
        {
            get
            {
                var mouse = _inputSystem?.GetDevice<MouseDevice>();
                var p = mouse?.Position ?? Point.Zero;
                var cam = EngineGame.Instance?.Scenes?.ActiveCamera;
                if (cam != null)
                {
                    var w = cam.ScreenToWorld(new Vector2(p.X, p.Y));
                    return new Point((int)Math.Round(w.X), (int)Math.Round(w.Y));
                }
                return p;
            }
        }

        /// <summary>当前鼠标位移增量（本帧 - 上一帧）。</summary>
        public static Point MouseDelta
        {
            get
            {
                var mouse = _inputSystem?.GetDevice<MouseDevice>();
                return mouse?.Delta ?? Point.Zero;
            }
        }

        /// <summary>注入输入系统实现（引擎启动期由 <see cref="EngineGame"/> 调用）。</summary>
        /// <typeparam name="T">输入系统类型。</typeparam>
        /// <param name="input">输入系统实例。</param>
        public static void SetInput<T>(T input) where T : class, IInputSystem, new()
        {
            _inputSystem = input;
        }

        /// <summary>取回输入系统实现（无则返回 null）。</summary>
        /// <typeparam name="T">输入系统类型。</typeparam>
        /// <returns>输入系统实例。</returns>
        public static T GetInput<T>() where T : class, IInputSystem, new()
        {
            return _inputSystem as T;
        }

        /// <summary>按动作名获取标量轴值（未注册返回 0）。</summary>
        /// <param name="actionName">动作名称（如 "Horizontal"）。</param>
        /// <returns>轴值。</returns>
        public static float GetAxis(string actionName)
        {
            return _inputSystem?[actionName]?.GetValue() ?? 0f;
        }

        /// <summary>按动作名获取二维向量值（如摇杆方向；未注册返回 <see cref="Vector2.Zero"/>）。</summary>
        /// <param name="actionName">动作名称。</param>
        /// <returns>方向向量。</returns>
        public static Vector2 GetVector(string actionName)
        {
            return _inputSystem?[actionName]?.GetVector() ?? Vector2.Zero;
        }    

        /// <summary>指定键是否刚按下（边沿）。</summary>
        /// <param name="code">键码（<see cref="KeyCode"/>）。</param>
        /// <returns>刚按下返回 true。</returns>
        public static bool GetKeyDown(KeyCode code)
        {
            KeyboardDevice keyDevice = null;
            foreach (var device in _inputSystem?.Devices ?? System.Linq.Enumerable.Empty<StoneEngine.Core.IInputDevice>())
            {
                if (device is KeyboardDevice)
                {
                    keyDevice = (KeyboardDevice)device;
                    break;
                }
            }
            if (keyDevice != null)
            {
                return keyDevice.IsPressed((InputCode)code);
            }
            return false;
        }

        /// <summary>指定键当前是否按住（电平）。</summary>
        /// <param name="code">键码（<see cref="KeyCode"/>）。</param>
        /// <returns>按住返回 true。</returns>
        public static bool GetKey(KeyCode code)
        {
            KeyboardDevice keyDevice = null;
            foreach (var device in _inputSystem?.Devices ?? System.Linq.Enumerable.Empty<StoneEngine.Core.IInputDevice>())
            {
                if (device is KeyboardDevice)
                {
                    keyDevice = (KeyboardDevice)device;
                    break;
                }
            }
            if (keyDevice != null)
            {
                return keyDevice.IsHeld((InputCode)code);
            }
            return false;
        }

        /// <summary>指定键是否刚释放（边沿）。</summary>
        /// <param name="code">键码（<see cref="KeyCode"/>）。</param>
        /// <returns>刚释放返回 true。</returns>
        public static bool GetKeyUp(KeyCode code)
        {
            KeyboardDevice keyDevice = null;
            foreach (var device in _inputSystem?.Devices ?? System.Linq.Enumerable.Empty<StoneEngine.Core.IInputDevice>())
            {
                if (device is KeyboardDevice)
                {
                    keyDevice = (KeyboardDevice)device;
                    break;
                }
            }
            if (keyDevice != null)
            {
                return keyDevice.IsReleased((InputCode)code);
            }
            return false;
        }

        /// <summary>按动作名查询「刚按下」（边沿）。</summary>
        /// <param name="actionName">动作名称。</param>
        /// <returns>刚按下返回 true。</returns>
        public static bool GetButtonDown(string actionName)
        {
            return _inputSystem?[actionName]?.IsPressed ?? false;
        }

        /// <summary>按动作名查询「按住」（电平）。</summary>
        /// <param name="actionName">动作名称。</param>
        /// <returns>按住返回 true。</returns>
        public static bool GetButton(string actionName)
        {
            return _inputSystem?[actionName]?.IsHeld ?? false;
        }

        /// <summary>按动作名查询「刚释放」（边沿）。</summary>
        /// <param name="actionName">动作名称。</param>
        /// <returns>刚释放返回 true。</returns>
        public static bool GetButtonUp(string actionName)
        {
            return _inputSystem?[actionName]?.IsReleased ?? false;
        }

        /// <summary>指定鼠标键是否刚按下（边沿）。</summary>
        /// <param name="code">鼠标键码（<see cref="MouseCode"/>）。</param>
        /// <returns>刚按下返回 true。</returns>
        public static bool GetMouseButtonDown(MouseCode code)
        {
            MouseDevice mouseDevice = null;
            bool pressed = false;
            foreach (var device in _inputSystem?.Devices ?? System.Linq.Enumerable.Empty<StoneEngine.Core.IInputDevice>())
            {
                if (device is MouseDevice)
                {
                    mouseDevice = (MouseDevice)device;
                    break;
                }
            }
            if (mouseDevice != null)
            {
                return mouseDevice.IsPressed((InputCode)code);
            }
            return false;
        }

        /// <summary>指定鼠标键当前是否按住（电平）。</summary>
        /// <param name="code">鼠标键码（<see cref="MouseCode"/>）。</param>
        /// <returns>按住返回 true。</returns>
        public static bool GetMouseButton(MouseCode code) 
        {
            MouseDevice mouseDevice = null;
            foreach (var device in _inputSystem?.Devices ?? System.Linq.Enumerable.Empty<StoneEngine.Core.IInputDevice>())
            {
                if (device is MouseDevice)
                {
                    mouseDevice = (MouseDevice)device;
                    break;
                }
            }
            if(mouseDevice != null)
            {
                return mouseDevice.IsHeld((InputCode)code);
            }
            return false;
        }

        /// <summary>指定鼠标键是否刚释放（边沿）。</summary>
        /// <param name="code">鼠标键码（<see cref="MouseCode"/>）。</param>
        /// <returns>刚释放返回 true。</returns>
        public static bool GetMouseButtonUp(MouseCode code)
        {
            MouseDevice mouseDevice = null;
            foreach (var device in _inputSystem?.Devices ?? System.Linq.Enumerable.Empty<StoneEngine.Core.IInputDevice>())
            {
                if (device is MouseDevice)
                {
                    mouseDevice = (MouseDevice)device;
                    break;
                }
            }
            if (mouseDevice != null)
            {
                return mouseDevice.IsReleased((InputCode)code);
            }
            return false;
        }

        /// <summary>把上下文压入活动栈（成为新的活动上下文）。</summary>
        /// <param name="context">要激活的上下文。</param>
        public static void PushContext(IInputContext context)
        {
            _inputSystem?.PushContext(context);
        }

        /// <summary>弹出当前活动上下文。</summary>
        public static void PopContext()
        {
            _inputSystem?.PopContext();
        }
    }
}
