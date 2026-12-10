using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace StoneEngine.SceneAssets
{
    /// <summary>关卡目录里的一项。</summary>
    public sealed class LevelDefinition
    {
        /// <summary>关卡 Id（脚本/流程按它切换；工程内唯一）。</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>关卡场景文件（相对本 <c>.lvlset</c> 所在目录，<c>/</c> 分隔）。</summary>
        public string ScenePath { get; set; } = string.Empty;

        /// <summary>显示名（空则用文件名）。</summary>
        public string? DisplayName { get; set; }

        /// <summary>是否为默认关卡（缺省取第一项）。</summary>
        public bool Default { get; set; }

        /// <summary>
        /// 是否为<b>叠加关卡</b>：挂载时不卸载已有基础关卡（教程/UI/特效层）。
        /// <para>叠加关卡按挂载先后叠在外壳场景的子场景链上（后挂 = 后绘制/后更新）。</para>
        /// </summary>
        public bool Additive { get; set; }
    }

    /// <summary>
    /// <b>关卡目录</b>（<c>.lvlset</c>）：外壳场景的关卡槽可挂载的关卡清单。
    /// <para>
    /// ★ 为什么不是 <c>SubScenes</c>：子场景是"装配期常驻组合"，写进去 = 全部装配；
    /// 关卡必须按需挂载，所以候选清单放在独立资产里，运行期/编辑器只实例化被选中的一关。
    /// </para>
    /// </summary>
    public sealed class LevelCatalogAsset
    {
        /// <summary>格式版本。</summary>
        public int Version { get; set; } = 1;

        /// <summary>目录名（人类可读；资产名以文件名为准）。</summary>
        public string Name { get; set; } = "Levels";

        /// <summary>关卡清单。</summary>
        public List<LevelDefinition> Levels { get; set; } = new();

        /// <summary>按 Id 找关卡（忽略大小写）。</summary>
        public LevelDefinition? Find(string levelId)
            => Levels.FirstOrDefault(l => string.Equals(l.Id, levelId, StringComparison.OrdinalIgnoreCase));

        /// <summary>默认关卡：显式 Default，否则第一项。</summary>
        public LevelDefinition? DefaultLevel
            => Levels.FirstOrDefault(l => l.Default) ?? Levels.FirstOrDefault();

        /// <summary>关卡 Id → 绝对场景路径（相对目录文件所在目录解析）。</summary>
        public string? ResolveScenePath(string levelId, string catalogDirectory)
        {
            LevelDefinition? level = Find(levelId);
            if (level == null || string.IsNullOrWhiteSpace(level.ScenePath)) return null;
            try
            {
                return Path.GetFullPath(Path.Combine(catalogDirectory,
                    level.ScenePath.Replace('\\', Path.DirectorySeparatorChar)
                                   .Replace('/', Path.DirectorySeparatorChar)));
            }
            catch { return null; }
        }

        /// <summary>从文件读取（失败抛 JSON/IO 异常，调用方决定降级）。</summary>
        public static LevelCatalogAsset LoadFromFile(string path)
        {
            var catalog = JsonSerializer.Deserialize<LevelCatalogAsset>(
                File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException("关卡目录为空：" + path);
            catalog.Levels ??= new List<LevelDefinition>();
            return catalog;
        }

        /// <summary>写盘（缩进 JSON；供编辑器创建/编辑目录）。</summary>
        public void SaveToFile(string path)
        {
            if (!string.IsNullOrEmpty(Path.GetDirectoryName(path)))
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            SceneAssetSerializer.WriteAtomically(path,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
