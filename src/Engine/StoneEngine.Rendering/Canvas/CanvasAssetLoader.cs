using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Rendering.Text;

namespace StoneEngine.Rendering.Canvas;

/// <summary>
/// 画布资产的<b>运行时装载</b>入口：读 <c>.cvsh</c> → 解析 → 注入纹理/字体。
/// <para>
/// 为什么放在 <c>Rendering</c> 而不是 <c>SceneAssets</c>：整条链只依赖
/// <see cref="IResourceManager"/>（Core）+ <see cref="CanvasShapeAssetJson"/>（本程序集）+ <see cref="IFont"/>，
/// 不需要节点/场景知识。放在这里，运行时脚本也能直接 <c>ReloadShapeAsset()</c> 而不必引用编辑器侧的绑定器。
/// </para>
/// <para>
/// <c>SceneCanvasBinder</c> 的 <c>BindOne</c> 现在委托到本类，装载逻辑因此只有一份。
/// </para>
/// </summary>
public static class CanvasAssetLoader
{
    /// <summary>从原始字节解析画布资产（不注入纹理/字体；纯函数，便于无人值守测试）。</summary>
    /// <param name="bytes">文件字节（UTF-8 JSON）。</param>
    /// <param name="name">资产名（会写入 <see cref="CanvasShapeAsset.Name"/>）。</param>
    /// <param name="warnings">告警收集（可选）。</param>
    /// <returns>解析成功返回资产；空/坏数据返回 null。</returns>
    public static CanvasShapeAsset? LoadFromBytes(byte[]? bytes, string name, List<string>? warnings = null)
    {
        if (bytes == null || bytes.Length == 0)
        {
            warnings?.Add($"[Canvas] 画布资产《{name}》为空或未注册");
            return null;
        }

        try
        {
            string json = Encoding.UTF8.GetString(bytes);
            var asset = CanvasShapeAssetJson.Load(json, name, out List<string> assetWarnings);
            if (assetWarnings != null && assetWarnings.Count > 0) warnings?.AddRange(assetWarnings);
            if (asset == null)
            {
                warnings?.Add($"[Canvas] 画布资产《{name}》解析失败");
                return null;
            }

            asset.Name = name;
            return asset;
        }
        catch (Exception ex)
        {
            warnings?.Add($"[Canvas] 画布资产《{name}》读取异常（{ex.GetType().Name}: {ex.Message}）");
            return null;
        }
    }

    /// <summary>从资源管理器装载并注入运行时依赖（纹理 / 字体）。</summary>
    /// <param name="rm">资源管理器。</param>
    /// <param name="name">资产名（Content 相对路径去扩展名）。</param>
    /// <param name="warnings">告警收集（可选）。</param>
    public static CanvasShapeAsset? Load(IResourceManager? rm, string? name, List<string>? warnings = null)
    {
        if (rm == null || string.IsNullOrWhiteSpace(name)) return null;

        byte[]? bytes;
        try
        {
            bytes = rm.Load<byte[]>(name);
        }
        catch (Exception ex)
        {
            warnings?.Add($"[Canvas] 画布资产《{name}》装载失败（{ex.GetType().Name}: {ex.Message}）");
            return null;
        }

        var asset = LoadFromBytes(bytes, name!, warnings);
        if (asset == null) return null;

        BindRuntimeAssets(rm, asset, warnings);
        return asset;
    }

    /// <summary>为资产内所有图元注入运行时依赖（纹理图元 → 纹理，文本图元 → 字体）。</summary>
    public static void BindRuntimeAssets(IResourceManager? rm, CanvasShapeAsset? asset, List<string>? warnings = null)
    {
        if (rm == null || asset == null) return;
        BindTextures(rm, asset, warnings);
        BindTextFonts(rm, asset, warnings);
    }

    /// <summary>为图片图元注入纹理（失败保留 null，绘制时走洋红占位框）。</summary>
    public static void BindTextures(IResourceManager? rm, CanvasShapeAsset? asset, List<string>? warnings = null)
    {
        if (rm == null || asset == null) return;

        foreach (var shape in asset.EnumerateAll())
        {
            switch (shape)
            {
                case CanvasImageCommand image:
                    BindOne(image.TextureName, tex => image.Texture = tex, "图片图元", warnings);
                    break;
            }
        }

        // 局部函数：两类纹理图元的装载逻辑完全一致，只差"写到哪个字段"
        void BindOne(string? name, Action<Texture2D?> assign, string label, List<string>? warn)
        {
            if (string.IsNullOrEmpty(name))
            {
                assign(null);
                return;
            }
            try
            {
                var texture = rm.Load<Texture2D>(name!);
                assign(texture);
                if (texture == null)
                    warn?.Add($"[Canvas] {label}纹理《{name}》为空，已用占位框代替");
            }
            catch (Exception ex)
            {
                assign(null);
                warn?.Add($"[Canvas] {label}纹理《{name}》装载失败（{ex.GetType().Name}: {ex.Message}），已用占位框代替");
            }
        }
    }

    /// <summary>
    /// 为文本图元注入字体（失败回退内置字体，保证能画出来）。
    /// <para>
    /// 未指定字体资产时用 <see cref="FontLoader.GetSharedBuiltinFont"/>（<b>进程级共享</b>），
    /// 而不是每个图元各建一份 <c>FontSystem</c> + GPU 图集。
    /// </para>
    /// </summary>
    public static void BindTextFonts(IResourceManager? rm, CanvasShapeAsset? asset, List<string>? warnings = null)
    {
        if (asset == null) return;

        foreach (var shape in asset.EnumerateAll())
        {
            if (shape is not CanvasTextCommand text) continue;
            float size = text.FontSize > 0f ? text.FontSize : 16f;

            if (string.IsNullOrEmpty(text.FontAssetName) || rm == null)
            {
                text.Font ??= FontLoader.GetSharedBuiltinFont(size);
                continue;
            }

            try
            {
                var bytes = rm.Load<byte[]>(text.FontAssetName!);
                if (bytes != null && bytes.Length > 0)
                {
                    text.Font = FontLoader.LoadTtfBytes(bytes, size);
                    continue;
                }
                warnings?.Add($"[Canvas] 画布文本字体《{text.FontAssetName}》为空，已回退内置字体");
            }
            catch (Exception ex)
            {
                warnings?.Add($"[Canvas] 画布文本字体《{text.FontAssetName}》解析失败" +
                              $"（{ex.GetType().Name}: {ex.Message}），已回退内置字体");
            }

            text.Font = FontLoader.GetSharedBuiltinFont(size);
        }
    }
}
