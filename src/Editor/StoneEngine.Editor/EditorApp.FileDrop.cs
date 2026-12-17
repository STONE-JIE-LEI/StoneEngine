using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor;

/// <summary>
/// 外部文件拖放：从 Windows 资源管理器把纹理拖进编辑器视口 → 导入 Content 并在落点创建 Sprite 节点。
/// 窗口消息由 <see cref="IMEWindowHook"/> 统一截获（与 IME 共用同一个窗口子类），这里只做编辑器语义。
/// </summary>
public sealed partial class EditorApp
{
    private string[]? _pendingWindowDroppedFiles;
    private System.Drawing.Point _pendingWindowDropPoint;

    /// <summary>订阅窗口文件拖放事件（OnInitialize 时调用一次）。</summary>
    internal void InitializeWindowFileDrop()
    {
        IMEWindowHook.Shared.FilesDropped += OnWindowFilesDropped;
    }

    private void OnWindowFilesDropped(string[] files, System.Drawing.Point clientPoint)
    {
        // WndProc 回调期间不直接改场景/弹提示；下一帧在主循环里处理。
        _pendingWindowDroppedFiles = files;
        _pendingWindowDropPoint = clientPoint;
    }

    /// <summary>在主循环里消费外部拖放（每帧调用，无待处理项时直接返回）。</summary>
    private void ProcessWindowFileDrop()
    {
        string[]? files = _pendingWindowDroppedFiles;
        if (files == null) return;
        _pendingWindowDroppedFiles = null;
        if (files.Length == 0) return;
        if (Project == null)
        {
            ShowToast("请先打开工程", 3f);
            return;
        }
        if (IsPlaying)
        {
            ShowToast("播放中不能导入资源", 3f);
            return;
        }

        var textures = new List<string>();
        foreach (string file in files)
        {
            if (!File.Exists(file)) continue;
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg") textures.Add(file);
        }
        if (textures.Count == 0)
        {
            ShowToast("请拖入纹理文件（.png / .jpg / .jpeg）", 4f);
            return;
        }

        Vector2? localNullable = ScreenToViewportLocal(
            new Vector2(_pendingWindowDropPoint.X, _pendingWindowDropPoint.Y));
        if (!localNullable.HasValue)
        {
            ShowToast("请把纹理拖到视口内", 3f);
            return;
        }
        Vector2 local = localNullable.Value;

        var importedNames = new List<string>();
        bool catalogChanged = false;
        string contentDir = Path.GetFullPath(Project.ContentDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (string file in textures)
        {
            string full = Path.GetFullPath(file);
            // 已在 Content 内：直接按现有资产使用，避免 File.Copy 自己拷自己。
            if (full.StartsWith(contentDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                string existingRel = Path.GetRelativePath(contentDir, full).Replace('\\', '/');
                string existingExt = Path.GetExtension(existingRel).ToLowerInvariant();
                if (!string.IsNullOrEmpty(existingExt))
                {
                    importedNames.Add(existingRel[..^existingExt.Length]);
                    continue;
                }
            }
            try
            {
                string? relative = AssetImporter.Import(Project, file);
                if (relative == null) continue;
                string ext = Path.GetExtension(relative).ToLowerInvariant();
                if (string.IsNullOrEmpty(ext)) continue;
                importedNames.Add(relative[..^ext.Length].Replace('\\', '/'));
                catalogChanged = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[拖放] 导入纹理失败：" + file + " — " + ex.Message);
            }
        }
        if (importedNames.Count == 0)
        {
            ShowToast("纹理导入失败", 4f);
            return;
        }
        if (catalogChanged) RefreshCatalog();

        Microsoft.Xna.Framework.Vector2 world = EditScene?.EditorCamera is { } cam
            ? cam.ScreenToWorld(local)
            : local;
        for (int i = 0; i < importedNames.Count; i++)
        {
            CreateSpriteFromTexture(importedNames[i],
                new Microsoft.Xna.Framework.Vector3(world.X + i * 24f, world.Y, 0f));
        }
    }
}
