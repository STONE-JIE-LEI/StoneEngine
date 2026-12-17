using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 编辑器文件图标的 GPU 纹理缓存：按 <see cref="EditorFileIconKind"/> 懒加载
    /// <c>Resources/*.png</c>，注册到 ImGui 并复用；缺失/加载失败时回退引擎 Logo。
    /// <para>
    /// 所有纹理由本类持有，必须在 GPU 设备释放前调用 <see cref="Dispose"/>（EditorApp.Dispose）。
    /// 资源从 <c>AppContext.BaseDirectory/Resources</c> 读取（Editor/SelfCheck 构建会把
    /// <c>src/Editor/Resources</c> 复制到输出目录）。
    /// </para>
    /// </summary>
    public sealed class EditorIconRegistry : IDisposable
    {
        private readonly EditorApp _app;
        private readonly Dictionary<EditorFileIconKind, Texture2D> _textures = new();
        private readonly Dictionary<EditorFileIconKind, nint> _handles = new();
        private readonly HashSet<EditorFileIconKind> _failed = new();
        private bool _disposed;

        public EditorIconRegistry(EditorApp app)
        {
            _app = app;
        }

        /// <summary>取图标纹理句柄（0 = 无可用纹理）。失败时除 EngineLogo 外自动回退 Logo。</summary>
        public nint Get(EditorFileIconKind kind)
        {
            if (_disposed) return 0;
            if (_handles.TryGetValue(kind, out nint existing)) return existing;
            if (_failed.Contains(kind))
                return kind == EditorFileIconKind.EngineLogo ? 0 : Get(EditorFileIconKind.EngineLogo);

            nint handle = 0;
            try
            {
                string path = EditorFileIconCatalog.ResourcePath(kind);
                if (!File.Exists(path))
                {
                    _failed.Add(kind);
                    if (kind != EditorFileIconKind.EngineLogo)
                    {
                        DebugLog.Warn($"[图标] 缺少编辑器图标资源：{path}（回退引擎 Logo）");
                        return Get(EditorFileIconKind.EngineLogo);
                    }
                    DebugLog.Warn($"[图标] 缺少默认引擎 Logo：{path}");
                    return 0;
                }

                using FileStream stream = File.OpenRead(path);
                Texture2D texture = Texture2D.FromStream(_app.GraphicsDevice, stream);
                handle = _app.ImGui?.RegisterTexture(texture) ?? 0;
                if (handle == 0)
                {
                    texture.Dispose();
                    _failed.Add(kind);
                    DebugLog.Warn($"[图标] ImGui 未就绪，无法注册图标：{path}");
                    return kind == EditorFileIconKind.EngineLogo ? 0 : Get(EditorFileIconKind.EngineLogo);
                }

                _textures[kind] = texture;
                _handles[kind] = handle;
                return handle;
            }
            catch (Exception ex)
            {
                _failed.Add(kind);
                DebugLog.Warn($"[图标] 加载编辑器图标失败（{kind}）：{ex.GetType().Name}: {ex.Message}");
                return kind == EditorFileIconKind.EngineLogo ? 0 : Get(EditorFileIconKind.EngineLogo);
            }
        }

        /// <summary>当前是否已成功加载某类图标（供诊断/自检使用）。</summary>
        public bool HasLoaded(EditorFileIconKind kind) => _handles.ContainsKey(kind);

        /// <summary>注销 ImGui 句柄并释放本类持有的所有纹理。幂等。</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (nint handle in _handles.Values)
            {
                try { _app.ImGui?.UnregisterTexture(handle); } catch { /* 设备可能已释放 */ }
            }
            foreach (Texture2D texture in _textures.Values)
            {
                try { texture.Dispose(); } catch { /* 设备可能已释放 */ }
            }
            _handles.Clear();
            _textures.Clear();
            _failed.Clear();
        }
    }
}
