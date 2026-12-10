using System.Collections.Generic;
using ImGuiNET;
using Microsoft.Xna.Framework.Input;
using Keys = Microsoft.Xna.Framework.Input.Keys;

namespace StoneEngine.ImGui
{
    /// <summary>
    /// MonoGame <see cref="Keys"/> → <see cref="ImGuiKey"/> 映射。
    /// 字母/数字使用 ImGui 的命名成员（<c>A…Z</c> / <c>_0…_9</c>）——它们的值不是
    /// <c>NamedKey_BEGIN + ASCII</c>；功能键/修饰键/导航键同样用命名成员。
    /// </summary>
    internal static class ImGuiKeyMapper
    {
        /// <summary>构建完整映射表（启动期一次）。</summary>
        public static Dictionary<Keys, ImGuiKey> Build()
        {
            var map = new Dictionary<Keys, ImGuiKey>
            {
                // 字母 A-Z：必须用 ImGuiKey.A…Z 的真实枚举值（546…571）。
                // ★ 旧实现用 NamedKey_BEGIN + ASCII（'A'=65 → 577），577 恰好是 ImGuiKey.F6
                //   ⇒ 按 A 会被编辑器当成 F6，触发视口预览开关（本次用户报障的根因之一）。
                [Keys.A] = ImGuiKey.A,
                [Keys.B] = ImGuiKey.B,
                [Keys.C] = ImGuiKey.C,
                [Keys.D] = ImGuiKey.D,
                [Keys.E] = ImGuiKey.E,
                [Keys.F] = ImGuiKey.F,
                [Keys.G] = ImGuiKey.G,
                [Keys.H] = ImGuiKey.H,
                [Keys.I] = ImGuiKey.I,
                [Keys.J] = ImGuiKey.J,
                [Keys.K] = ImGuiKey.K,
                [Keys.L] = ImGuiKey.L,
                [Keys.M] = ImGuiKey.M,
                [Keys.N] = ImGuiKey.N,
                [Keys.O] = ImGuiKey.O,
                [Keys.P] = ImGuiKey.P,
                [Keys.Q] = ImGuiKey.Q,
                [Keys.R] = ImGuiKey.R,
                [Keys.S] = ImGuiKey.S,
                [Keys.T] = ImGuiKey.T,
                [Keys.U] = ImGuiKey.U,
                [Keys.V] = ImGuiKey.V,
                [Keys.W] = ImGuiKey.W,
                [Keys.X] = ImGuiKey.X,
                [Keys.Y] = ImGuiKey.Y,
                [Keys.Z] = ImGuiKey.Z,

                // 数字 0-9：ImGuiKey._0…_9（536…545；C# 枚举成员不能以数字开头，故带下划线）
                [Keys.D0] = ImGuiKey._0,
                [Keys.D1] = ImGuiKey._1,
                [Keys.D2] = ImGuiKey._2,
                [Keys.D3] = ImGuiKey._3,
                [Keys.D4] = ImGuiKey._4,
                [Keys.D5] = ImGuiKey._5,
                [Keys.D6] = ImGuiKey._6,
                [Keys.D7] = ImGuiKey._7,
                [Keys.D8] = ImGuiKey._8,
                [Keys.D9] = ImGuiKey._9,

                // 导航/编辑键
                [Keys.Left] = ImGuiKey.LeftArrow,
                [Keys.Right] = ImGuiKey.RightArrow,
                [Keys.Up] = ImGuiKey.UpArrow,
                [Keys.Down] = ImGuiKey.DownArrow,
                [Keys.Enter] = ImGuiKey.Enter,
                [Keys.Escape] = ImGuiKey.Escape,
                [Keys.Tab] = ImGuiKey.Tab,
                [Keys.Back] = ImGuiKey.Backspace,
                [Keys.Space] = ImGuiKey.Space,
                [Keys.Delete] = ImGuiKey.Delete,
                [Keys.Insert] = ImGuiKey.Insert,
                [Keys.Home] = ImGuiKey.Home,
                [Keys.End] = ImGuiKey.End,
                [Keys.PageUp] = ImGuiKey.PageUp,
                [Keys.PageDown] = ImGuiKey.PageDown,
                [Keys.CapsLock] = ImGuiKey.CapsLock,

                // 修饰键
                [Keys.LeftControl] = ImGuiKey.LeftCtrl,
                [Keys.RightControl] = ImGuiKey.RightCtrl,
                [Keys.LeftShift] = ImGuiKey.LeftShift,
                [Keys.RightShift] = ImGuiKey.RightShift,
                [Keys.LeftAlt] = ImGuiKey.LeftAlt,
                [Keys.RightAlt] = ImGuiKey.RightAlt,
                [Keys.LeftWindows] = ImGuiKey.LeftSuper,
                [Keys.RightWindows] = ImGuiKey.RightSuper,

                // 功能键 F1-F12
                [Keys.F1] = ImGuiKey.F1,
                [Keys.F2] = ImGuiKey.F2,
                [Keys.F3] = ImGuiKey.F3,
                [Keys.F4] = ImGuiKey.F4,
                [Keys.F5] = ImGuiKey.F5,
                [Keys.F6] = ImGuiKey.F6,
                [Keys.F7] = ImGuiKey.F7,
                [Keys.F8] = ImGuiKey.F8,
                [Keys.F9] = ImGuiKey.F9,
                [Keys.F10] = ImGuiKey.F10,
                [Keys.F11] = ImGuiKey.F11,
                [Keys.F12] = ImGuiKey.F12,
            };
            return map;
        }
    }
}