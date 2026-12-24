using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework.Input;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Script;
using StoneEngine.Script.API;
using StoneEngine.Skeletal;

namespace SpineSombreroDemo.Scripts;

/// <summary>
/// SpineSombreroDemo 展示脚本：3 个完整 Sombrero 角色循环 idle，并以 0 / 0.6 / 1.2 秒错峰。
/// 按键：P 暂停/继续；R 重播并恢复错峰；1/2/3 切换 0.5×/1×/2× 速度。
/// </summary>
public sealed class SombreroShowcase : ScriptBehaviour
{
    private const float StaggerSeconds = 0.6f;
    private readonly List<SkeletonRenderer> _renderers = new();
    private GamePlayerInputLayer? _input;
    private bool _ready;
    private bool _paused;
    private float _speed = 1f;

    protected override void OnCreate()
    {
        _input = GameHost.InputPipeline.GetLayer<GamePlayerInputLayer>();
        Log("就绪：P 暂停/继续，R 重播，1/2/3 = 0.5×/1×/2× 速度（3 个 Sombrero 错峰 0/0.6/1.2s）");
    }

    protected override void OnUpdate(float deltaTime)
    {
        if (!_ready) Scan();
        if (_input == null || _renderers.Count == 0) return;

        if (_input.GetKeyDown(Keys.P))
        {
            _paused = !_paused;
            ApplySpeed();
            Log("P → " + (_paused ? "暂停" : "继续") + "（速度 " + _speed + "×）");
        }
        if (_input.GetKeyDown(Keys.R))
        {
            _paused = false;
            ResetStagger();
            Log("R → 重播并恢复错峰");
        }
        if (_input.GetKeyDown(Keys.D1)) { _speed = 0.5f; ApplySpeed(); Log("1 → 速度 0.5×"); }
        if (_input.GetKeyDown(Keys.D2)) { _speed = 1f; ApplySpeed(); Log("2 → 速度 1×"); }
        if (_input.GetKeyDown(Keys.D3)) { _speed = 2f; ApplySpeed(); Log("3 → 速度 2×"); }
    }

    private void Scan()
    {
        Scene? scene = CurrentScene ?? BoundNode?.OwnerScene;
        if (scene == null) return;
        _renderers.Clear();
        foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
        {
            SkeletonRenderer? r = node.GetComponent<SkeletonRenderer>();
            if (r != null) _renderers.Add(r);
        }
        _ready = _renderers.Count > 0;
        if (_ready)
        {
            ResetStagger();
            Log("发现 SkeletonRenderer 实例：" + _renderers.Count + "（共享同一 SkeletonData；idle 错峰）");
            var first = _renderers[0];
            Log($"锚点：Anchor={first.Anchor}, Pivot=({first.Pivot.X:F2},{first.Pivot.Y:F2}), AnchorPoint=({first.AnchorPoint.X:F1},{first.AnchorPoint.Y:F1})");
            if (first.TryGetWorldPickBounds(out var bmin, out var bmax))
                Log($"世界包围盒：min=({bmin.X:F1},{bmin.Y:F1}) max=({bmax.X:F1},{bmax.Y:F1}) → 可按包围盒拾取");
        }
    }

    private void ResetStagger()
    {
        for (int i = 0; i < _renderers.Count; i++)
        {
            _renderers[i].Seek(i * StaggerSeconds);
            _renderers[i].TimeScale = _speed;
        }
    }

    private void ApplySpeed()
    {
        foreach (SkeletonRenderer r in _renderers) r.TimeScale = _paused ? 0f : _speed;
    }

    private static void Log(string message)
    {
        try { ScriptEnvironment.Log.Info("[SpineSombreroDemo] " + message); } catch { }
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "SpineSombreroDemo-showcase.log"), message + Environment.NewLine); } catch { }
    }
}
