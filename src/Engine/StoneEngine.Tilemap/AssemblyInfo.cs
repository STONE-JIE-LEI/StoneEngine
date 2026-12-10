using System.Runtime.CompilerServices;

// ─────────────────────────────────────────────────────────────────────────────
//  TileMap.Tilesets / TileMap.Layers 自 2026-12-01 起为 internal：
//  外部（脚本 / 模板游戏）读用 StoneEngine.API.TilemapAPI，
//  增删图层走 TileMap.AddLayer / RemoveLayer / MoveLayer。
//
//  下列程序集是「引擎仓库内部」—— 引擎各模块 + 官方编辑器/工具，允许直接访问集合。
//  ★ 刻意不给：StoneEngineScripts（脚本）、EmptyProject / GameDemo（模板游戏）。
// ─────────────────────────────────────────────────────────────────────────────

// —— 引擎模块（Tilemap 的上层消费者：渲染、存档、场景装配、物理判定等）——
[assembly: InternalsVisibleTo("StoneEngine")]
[assembly: InternalsVisibleTo("StoneEngine.Rendering")]
[assembly: InternalsVisibleTo("StoneEngine.Save")]
[assembly: InternalsVisibleTo("StoneEngine.SceneAssets")]
[assembly: InternalsVisibleTo("StoneEngine.Physics")]
[assembly: InternalsVisibleTo("StoneEngine.Player")]
[assembly: InternalsVisibleTo("StoneEngine.Script")]
[assembly: InternalsVisibleTo("StoneEngine.Runtime")]

// —— 官方编辑器与工具 ——
[assembly: InternalsVisibleTo("StoneEngine.Editor")]
[assembly: InternalsVisibleTo("StoneEngine.TilemapEditor")]
[assembly: InternalsVisibleTo("StoneEngine.ConsoleVerify")]
[assembly: InternalsVisibleTo("StoneEngine.Scaffold")]
