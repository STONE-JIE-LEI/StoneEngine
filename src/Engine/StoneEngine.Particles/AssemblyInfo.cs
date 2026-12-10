using System.Runtime.CompilerServices;

// ─────────────────────────────────────────────────────────────────────────────
//  ParticleSystem.Emitters 自 2026-12-02 起为 internal：
//  外部读用 GetEmitters() / EmitterCount / GetEmitterAt(i)，
//  增删走 AddEmitter / AddEmitterData / RemoveEmitter / ClearEmitters。
//
//  ★ 刻意不给：StoneEngineScripts（脚本）、EmptyProject / GameDemo（模板游戏）。
// ─────────────────────────────────────────────────────────────────────────────
[assembly: InternalsVisibleTo("StoneEngine.Editor")]
[assembly: InternalsVisibleTo("StoneEngine.ConsoleVerify")]
[assembly: InternalsVisibleTo("StoneEngine.Scaffold")]
[assembly: InternalsVisibleTo("StoneEngine.SceneAssets")]
