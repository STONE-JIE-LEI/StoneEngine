using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Tilemap;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;
// ★ 编辑器工程开了 UseWindowsForms ⇒ System.Windows.Forms 也在隐式 using 里，
//   Keys 会与 System.Windows.Forms.Keys 歧义（同 ButtonState 的处理）。
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>瓦片绘制的输入控制器</b>：把鼠标/键盘翻译成 <see cref="TilemapEditSession"/> 的笔画操作。
    /// <para>
    /// 输入优先级：本控制器在 <c>EditorApp.Ticking</c> 里<b>最后</b>执行 —— 视口漫游（中键平移 / 滚轮缩放）
    /// 与 Gizmo 先跑，剩下的左/右键归画笔。进入瓦片模式后：
    /// <b>左键 = 当前工具</b>、<b>右键 = 快速擦除</b>、<b>Alt+左键 = 吸管</b>、
    /// <b>Esc = 退出模式</b>、<b>1..6 = 切工具</b>、<b>[ / ] 或 Alt+滚轮 = 笔刷尺寸</b>。
    /// </para>
    /// <para>
    /// 读原生 <see cref="Mouse"/>/<see cref="Keyboard"/>（与 <c>GizmoController</c> 同款）⇒ 必须显式门控：
    /// 窗口失焦 ⇒ 结束当前笔画；鼠标不在视口上 ⇒ 不高亮、不起笔；ImGui 占用键盘（文本框）⇒ 不抢快捷键。
    /// </para>
    /// </summary>
    public sealed class TilemapPaintController
    {
        private readonly EditorApp _app;
        private bool _wasLeftDown;
        private bool _wasRightDown;
        private int _lastWheel;
        private bool _keyTool1, _keyTool2, _keyTool3, _keyTool4, _keyTool5, _keyTool6;
        private bool _keyBrushDown, _keyBrushUp, _keyEscape;

        /// <summary>构造。</summary>
        /// <param name="app">编辑器应用。</param>
        public TilemapPaintController(EditorApp app) => _app = app;

        /// <summary>退出模式/失焦时复位内部状态（避免恢复后第一帧"凭空连线"/误判按键边沿）。</summary>
        public void Reset()
        {
            _wasLeftDown = false;
            _wasRightDown = false;
            _keyTool1 = _keyTool2 = _keyTool3 = _keyTool4 = _keyTool5 = _keyTool6 = false;
            _keyBrushDown = _keyBrushUp = _keyEscape = false;
            var session = _app.TileEdit;
            if (session != null) session.HoverCell = null;
        }

        /// <summary>每帧更新（瓦片模式且非 Play 时才调用）。</summary>
        public void Update()
        {
            var session = _app.TileEdit;
            var scene = _app.EditScene;
            if (session == null || scene?.EditorCamera == null) return;

            var cam = scene.EditorCamera;
            var map = session.ResolveMap();
            if (map?.Data == null) return;

            var mouse = Mouse.GetState();
            var keys = Keyboard.GetState();

            // —— 失焦：结束当前笔画（已画的格保留，不丢用户操作），并复位状态 ——
            if (!_app.IsInputFocused)
            {
                session.EndStroke();
                Reset();
                return;
            }

            bool overViewport = _app.IsMouseOverViewport;
            var (_, rendererPos) = _app.ResolveEditableMap(session.NodeGuid);

            // —— 悬停格（只在真正位于视口上时拾取）——
            (int X, int Y)? cell = null;
            if (overViewport)
            {
                var local = _app.ScreenToViewportLocal(new Vector2(mouse.X, mouse.Y));
                if (local != null)
                {
                    var world = cam.ScreenToWorld(local.Value);
                    if (TilemapPaintMath.WorldToCell(map, rendererPos, world, session.ActiveLayer,
                            out int cx, out int cy))
                        cell = (cx, cy);
                }
            }
            session.HoverCell = cell;

            // —— 快捷键（ImGui 占用键盘时不抢）——
            HandleShortcuts(session, keys);

            // —— Alt+滚轮：笔刷尺寸（普通滚轮留给视口缩放）——
            int wheel = mouse.ScrollWheelValue;
            if (overViewport && (keys.IsKeyDown(Keys.LeftAlt) || keys.IsKeyDown(Keys.RightAlt)))
            {
                int delta = (wheel - _lastWheel) / 120;
                if (delta != 0)
                    session.BrushRadius = Math.Clamp(session.BrushRadius + delta, 0, TilemapPaintMath.MaxBrushRadius);
            }
            _lastWheel = wheel;

            // —— 笔画时序 ——
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !_wasLeftDown;
            bool rightPressed = rightDown && !_wasRightDown;
            bool leftReleased = !leftDown && _wasLeftDown;
            bool alt = keys.IsKeyDown(Keys.LeftAlt) || keys.IsKeyDown(Keys.RightAlt);

            if (session.InStroke)
            {
                if (leftReleased) session.EndStroke();
                else if (cell.HasValue) session.DragTo(cell.Value.X, cell.Value.Y);
            }
            else if (leftPressed && overViewport && cell.HasValue)
            {
                if (alt)
                {
                    // 临时吸管：取色后继续用原工具（与 WinForms 版一致的手感）
                    int gid = session.PickAt(cell.Value.X, cell.Value.Y);
                    if (gid >= 0) session.BrushGid = gid;
                }
                else
                {
                    session.BeginStroke(cell.Value.X, cell.Value.Y);
                }
            }
            else if ((rightPressed || (rightDown && session.HoverCell.HasValue)) && overViewport && cell.HasValue)
            {
                // 右键拖拽 = 连续擦除（每格一条独立命令 ⇒ 可逐格撤销）
                session.EraseOnce(cell.Value.X, cell.Value.Y);
            }

            _wasLeftDown = leftDown;
            _wasRightDown = rightDown;
        }

        private void HandleShortcuts(TilemapEditSession session, KeyboardState keys)
        {
            // ImGui 正在输入文本 / 占用键盘 ⇒ 不抢快捷键（与 EditorUi.HandleShortcuts 同一判据）
            bool typing = _app.ImGui?.WantCaptureKeyboard ?? false;

            Edge(keys.IsKeyDown(Keys.Escape), ref _keyEscape, () =>
            {
                if (typing) return;
                session.CancelStroke();
                _app.ExitTileEditMode();
            });

            if (typing) return;
            var tools = new[]
            {
                (Keys.D1, TilePaintTool.Brush, _keyTool1),
                (Keys.D2, TilePaintTool.Eraser, _keyTool2),
                (Keys.D3, TilePaintTool.Rectangle, _keyTool3),
                (Keys.D4, TilePaintTool.Line, _keyTool4),
                (Keys.D5, TilePaintTool.Fill, _keyTool5),
                (Keys.D6, TilePaintTool.Eyedropper, _keyTool6),
            };
            for (int i = 0; i < tools.Length; i++)
            {
                bool down = keys.IsKeyDown(tools[i].Item1);
                if (down && !tools[i].Item3) session.Tool = tools[i].Item2;
            }
            _keyTool1 = keys.IsKeyDown(Keys.D1);
            _keyTool2 = keys.IsKeyDown(Keys.D2);
            _keyTool3 = keys.IsKeyDown(Keys.D3);
            _keyTool4 = keys.IsKeyDown(Keys.D4);
            _keyTool5 = keys.IsKeyDown(Keys.D5);
            _keyTool6 = keys.IsKeyDown(Keys.D6);

            bool brushDown = keys.IsKeyDown(Keys.OemOpenBrackets);
            bool brushUp = keys.IsKeyDown(Keys.OemCloseBrackets);
            if (brushDown && !_keyBrushDown)
                session.BrushRadius = Math.Clamp(session.BrushRadius - 1, 0, TilemapPaintMath.MaxBrushRadius);
            if (brushUp && !_keyBrushUp)
                session.BrushRadius = Math.Clamp(session.BrushRadius + 1, 0, TilemapPaintMath.MaxBrushRadius);
            _keyBrushDown = brushDown;
            _keyBrushUp = brushUp;
        }

        private static void Edge(bool down, ref bool prev, Action action)
        {
            if (down && !prev) action();
            prev = down;
        }
    }
}
