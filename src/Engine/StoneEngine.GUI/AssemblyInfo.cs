using System.Runtime.CompilerServices;

// ─────────────────────────────────────────────────────────────────────────────
//  Control.Update / Control.Draw / Desktop.Update / Desktop.Draw 自 2026-12-03 起为 internal：
//  它们是控件的生命周期驱动入口，只能由桌面输入派发与绘制链调用。
//  子类要写逻辑请覆写 protected UpdateCore / DrawCore。
//
//  ★ 刻意不给：StoneEngineScripts（脚本）、EmptyProject / GameDemo（模板游戏）。
// ─────────────────────────────────────────────────────────────────────────────
[assembly: InternalsVisibleTo("StoneEngine.Editor")]
[assembly: InternalsVisibleTo("StoneEngine.ConsoleVerify")]
[assembly: InternalsVisibleTo("StoneEngine.Scaffold")]
