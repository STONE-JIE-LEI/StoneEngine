using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using StoneEngine.Skeletal;
using XColor = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor.UI;

/// <summary>只读贴图预览用的一条绘制项（skeleton 空间顶点 + 页归一化 UV + 颜色）。</summary>
public sealed class SkeletonViewerDrawItem
{
    public bool IsMesh { get; init; }
    public int PageIndex { get; init; }
    public Vector2[] Vertices { get; init; } = Array.Empty<Vector2>();
    public Vector2[] Uvs { get; init; } = Array.Empty<Vector2>();
    public int[] Triangles { get; init; } = Array.Empty<int>();
    /// <summary>槽色 × 附件色（用于预览着色；不乘面板透明度）。</summary>
    public XColor Tint { get; init; } = XColor.White;
}

/// <summary>
/// 只读骨骼预览的<b>贴图几何</b>：从当前 <see cref="Skeleton"/> 姿态与 <see cref="SkeletonAtlas"/> 生成 region 四边形 / mesh 三角形
/// （skeleton 空间；由面板投影到 ImGui 画布并用 AddImageQuad 画贴图）。纯 CPU，不依赖 GPU。
/// </summary>
public static class SkeletonViewerGeometry
{
    /// <summary>构建当前姿态可绘制的贴图项（按 DrawOrder；跳过无图集区域/无效页）。</summary>
    public static IReadOnlyList<SkeletonViewerDrawItem> Build(Skeleton? skeleton, SkeletonAtlas? atlas)
    {
        var list = new List<SkeletonViewerDrawItem>();
        if (skeleton == null || atlas == null || atlas.Pages.Count == 0) return list;
        IReadOnlyList<Slot> order = skeleton.DrawOrder;
        for (int s = 0; s < order.Count; s++)
        {
            Slot slot = order[s];
            Attachment? att = slot.CurrentAttachment;
            if (att is RegionAttachment regionAtt)
            {
                if (!atlas.TryGetRegion(regionAtt.Path, out AtlasRegion? region) || region == null) continue;
                AtlasPage? page = region.Page ?? (region.PageIndex >= 0 && region.PageIndex < atlas.Pages.Count ? atlas.Pages[region.PageIndex] : null);
                if (page == null || page.Width <= 0 || page.Height <= 0) continue;
                var verts = new Vector2[4];
                regionAtt.ComputeWorldVertices(slot.Bone, verts);
                // 2026-12-21：rotate 90 页 UV（与 RegionAttachment 的 TL,TR,BR,BL 顺序一致；构造时无 atlas 也能用）。
                float u0 = region.X / (float)page.Width, v0 = region.Y / (float)page.Height;
                float u1 = (region.X + (region.Rotate ? region.Height : region.Width)) / (float)page.Width;
                float v1 = (region.Y + (region.Rotate ? region.Width : region.Height)) / (float)page.Height;
                var uvs = region.Rotate
                    ? new[] { new Vector2(u0, v1), new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1) }
                    : new[] { new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1) };
                list.Add(new SkeletonViewerDrawItem
                {
                    IsMesh = false,
                    PageIndex = region.PageIndex,
                    Vertices = verts,
                    Uvs = uvs,
                    Tint = Multiply(slot.Color, regionAtt.Color),
                });
            }
            else if (att is MeshAttachment mesh)
            {
                int vc = mesh.VertexCount;
                if (vc <= 0) continue;
                if (!atlas.TryGetRegion(mesh.Path, out AtlasRegion? region) || region == null) continue;
                var verts = new Vector2[vc];
                mesh.ComputeWorldVertices(slot, verts);
                var uvs = new Vector2[vc];
                for (int i = 0; i < vc; i++)
                    uvs[i] = new Vector2(mesh.Uvs[i * 2], mesh.Uvs[i * 2 + 1]);
                var tris = new int[mesh.Triangles.Count];
                for (int i = 0; i < tris.Length; i++) tris[i] = mesh.Triangles[i];
                list.Add(new SkeletonViewerDrawItem
                {
                    IsMesh = true,
                    PageIndex = region.PageIndex,
                    Vertices = verts,
                    Uvs = uvs,
                    Triangles = tris,
                    Tint = Multiply(slot.Color, mesh.Color),
                });
            }
        }
        return list;
    }

    private static XColor Multiply(XColor a, XColor b) =>
        new((byte)(a.R * b.R / 255), (byte)(a.G * b.G / 255), (byte)(a.B * b.B / 255), (byte)(a.A * b.A / 255));

    // ==================== 图集/页纹理定位（优先走 Editor Catalog；这里提供文件系统回退） ====================

    /// <summary>按 SkeletonData.AtlasName 找 .skatlas：同目录 → Content 根（资源名路径）→ 同名短文件。找不到返回 null。</summary>
    public static string? FindAtlasPath(string? skeletonPath, string? atlasName)
    {
        if (string.IsNullOrWhiteSpace(skeletonPath) || string.IsNullOrWhiteSpace(atlasName)) return null;
        string clean = atlasName!.Trim().Replace('\\', '/');
        if (clean.EndsWith(".skatlas", StringComparison.OrdinalIgnoreCase)) clean = clean[..^8];
        else if (clean.EndsWith(".atlas", StringComparison.OrdinalIgnoreCase)) clean = clean[..^6];
        string? dir = Path.GetDirectoryName(Path.GetFullPath(skeletonPath));
        if (string.IsNullOrEmpty(dir)) return null;
        var roots = new List<string> { dir };
        for (DirectoryInfo? d = new DirectoryInfo(dir); d != null; d = d.Parent)
            if (string.Equals(d.Name, "Content", StringComparison.OrdinalIgnoreCase)) roots.Add(d.FullName);
        foreach (string root in roots)
        {
            string full = Path.Combine(root, clean.Replace('/', Path.DirectorySeparatorChar) + ".skatlas");
            if (File.Exists(full)) return full;
            string shortFile = Path.Combine(root, Path.GetFileName(clean) + ".skatlas");
            if (File.Exists(shortFile)) return shortFile;
        }
        return null;
    }

    /// <summary>按图集页名（纹理资源名）找 PNG：图集目录/Content 根下的资源名路径 → 同名短文件。找不到返回 null。</summary>
    public static string? FindPageTexturePath(string? atlasPath, string? pageName)
    {
        if (string.IsNullOrWhiteSpace(atlasPath) || string.IsNullOrWhiteSpace(pageName)) return null;
        string clean = pageName!.Trim().Replace('\\', '/');
        if (clean.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) clean = clean[..^4];
        string? dir = Path.GetDirectoryName(Path.GetFullPath(atlasPath));
        if (string.IsNullOrEmpty(dir)) return null;
        var roots = new List<string> { dir };
        for (DirectoryInfo? d = new DirectoryInfo(dir); d != null; d = d.Parent)
            if (string.Equals(d.Name, "Content", StringComparison.OrdinalIgnoreCase)) roots.Add(d.FullName);
        foreach (string root in roots)
        {
            string full = Path.Combine(root, clean.Replace('/', Path.DirectorySeparatorChar) + ".png");
            if (File.Exists(full)) return full;
            string shortFile = Path.Combine(root, Path.GetFileName(clean) + ".png");
            if (File.Exists(shortFile)) return shortFile;
        }
        return null;
    }
}