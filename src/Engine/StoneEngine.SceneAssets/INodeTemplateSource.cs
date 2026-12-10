using System;
using System.Collections.Generic;
using System.IO;
using StoneEngine.Core;

namespace StoneEngine.SceneAssets
{
    /// <summary>
    /// 模板装载源：把"模板资产名"解析为 JSON 文本。
    /// <para>
    /// ★ 编辑器用文件实现（能吃到未保存的磁盘最新内容、带 mtime 戳）；
    /// Player 用资源管理器实现（走 Content/assets.json 注册的 <c>string</c> 资产）。
    /// 两者都<b>只依赖资产名</b>，因此场景文件里的 <see cref="SceneNodeData.TemplateAsset"/>
    /// 在两个环境里是同一个值。
    /// </para>
    /// </summary>
    public interface INodeTemplateSource
    {
        /// <summary>按资产名读取模板 JSON；失败返回 false 并给出原因（不抛异常）。</summary>
        bool TryLoad(string assetName, out string json, out string? error);

        /// <summary>
        /// 资产"戳"（文件实现用 mtime+size；资源实现返回 0 = 不可用）。
        /// 编辑器靠它检测<b>外部修改</b>（非本编辑器保存）并失效缓存。
        /// </summary>
        long GetStamp(string assetName);

        /// <summary>累计装载次数（自检用：验证"深克隆不读模板"）。</summary>
        int LoadCount { get; }
    }

    /// <summary>文件系统模板源（编辑器）。资产名相对于 Content 根，<c>/</c> 分隔，可含子目录。</summary>
    public sealed class FileNodeTemplateSource : INodeTemplateSource
    {
        private readonly string _contentRoot;

        /// <summary>构造。</summary>
        /// <param name="contentRoot">工程 Content 目录绝对路径。</param>
        public FileNodeTemplateSource(string contentRoot)
        {
            _contentRoot = string.IsNullOrWhiteSpace(contentRoot) ? "" : Path.GetFullPath(contentRoot);
        }

        /// <inheritdoc/>
        public int LoadCount { get; private set; }

        /// <inheritdoc/>
        public bool TryLoad(string assetName, out string json, out string? error)
        {
            json = string.Empty;
            error = null;
            string? path = Resolve(assetName);
            if (path == null)
            {
                error = "资产名非法：" + assetName;
                return false;
            }
            if (!File.Exists(path))
            {
                error = "模板文件不存在：" + path;
                return false;
            }
            try
            {
                json = File.ReadAllText(path);
                LoadCount++;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <inheritdoc/>
        public long GetStamp(string assetName)
        {
            string? path = Resolve(assetName);
            if (path == null || !File.Exists(path)) return 0;
            try
            {
                var info = new FileInfo(path);
                return info.LastWriteTimeUtc.Ticks ^ info.Length;
            }
            catch { return 0; }
        }

        /// <summary>资产名 → 绝对路径（自动补 <c>.sntpl</c>；拒绝越出 Content 根的路径）。</summary>
        private string? Resolve(string assetName)
        {
            if (string.IsNullOrWhiteSpace(assetName) || _contentRoot.Length == 0) return null;
            string rel = assetName.Replace('\\', '/').Trim();
            if (!rel.EndsWith(NodeTemplateAsset.Extension, StringComparison.OrdinalIgnoreCase))
                rel += NodeTemplateAsset.Extension;
            string full = Path.GetFullPath(Path.Combine(_contentRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
            string rootWithSep = _contentRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)) return null;
            return full;
        }
    }

    /// <summary>
    /// 资源管理器模板源（Player / 打包后运行）：模板在 <c>assets.json</c> 里以 <c>string</c> 类型注册
    /// （见 <c>AssetCatalog.RegisterAll</c>）。未注册 ⇒ 加载失败 ⇒ 实例退化为占位（有明确告警）。
    /// </summary>
    public sealed class ResourceNodeTemplateSource : INodeTemplateSource
    {
        private readonly IResourceManager _resources;

        /// <summary>构造。</summary>
        public ResourceNodeTemplateSource(IResourceManager resources)
        {
            _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        }

        /// <inheritdoc/>
        public int LoadCount { get; private set; }

        /// <inheritdoc/>
        public bool TryLoad(string assetName, out string json, out string? error)
        {
            json = string.Empty;
            error = null;
            if (string.IsNullOrWhiteSpace(assetName))
            {
                error = "资产名为空";
                return false;
            }
            try
            {
                json = _resources.Load<string>(assetName) ?? string.Empty;
                if (json.Length == 0)
                {
                    error = "资源管理器返回空内容（未注册或类型不是 string）：" + assetName;
                    return false;
                }
                LoadCount++;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <inheritdoc/>
        public long GetStamp(string assetName) => 0;
    }

    /// <summary>模板源缓存/默认源持有者（装载期全局服务；编辑器与 Player 启动时各设一次）。</summary>
    public static class NodeTemplateSources
    {
        /// <summary>
        /// 当前默认模板源。未设置时，含模板实例的场景仍可装载，但实例会变成
        /// <c>[模板缺失]</c> 占位并产生明确告警 —— 不静默消失，也不炸整场景。
        /// </summary>
        public static INodeTemplateSource? Default { get; set; }
    }
}
