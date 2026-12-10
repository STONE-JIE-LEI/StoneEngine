using StoneEngine.Core;
using StoneEngine.Save.Serialization;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace StoneEngine.Save
{
    /// <summary>
    /// 版本迁移管道：把旧版本存档按注册的 <see cref="ISaveMigration"/> 链逐级（每次 +1）
    /// 迁移到当前引擎版本（<see cref="SaveFormat.Version"/>）。
    /// <para>
    /// 迁移作用于「读出的托管模型」（<see cref="SaveFileReader"/>）而非原始文件字节：
    /// 组件负载改写会自动把读取器从流式晋升为缓冲（仅旧档发生，一次性成本）；
    /// 磁盘上的存档文件不受影响，加载成功后再次存档即自然升级。
    /// </para>
    /// <para>失败策略：缺少某一级的迁移 → 抛 <see cref="InvalidDataException"/>（加载优雅失败，旧档原样保留）；
    /// 迁移实现内部抛异常 → 包装版本信息后原样上抛，同样由 <c>SaveSystem.Load</c> 捕获为加载失败。</para>
    /// </summary>
    internal sealed class SaveMigrationPipeline
    {
        private readonly byte _currentVersion;

        /// <summary>按源版本索引的迁移步骤（每级最多一个；后注册覆盖先注册）。</summary>
        private readonly Dictionary<int, ISaveMigration> _migrations = new();

        /// <summary>构造管道。</summary>
        /// <param name="currentVersion">当前引擎存档版本（<see cref="SaveFormat.Version"/>）。</param>
        public SaveMigrationPipeline(byte currentVersion) => _currentVersion = currentVersion;

        /// <summary>注册一个迁移步骤（FromVersion → ToVersion 必须逐级 +1）。</summary>
        public void Register(ISaveMigration migration)
        {
            if (migration == null) throw new ArgumentNullException(nameof(migration));
            if (migration.ToVersion != migration.FromVersion + 1)
                throw new InvalidOperationException(
                    $"[Save] 迁移必须逐级（{migration.GetType().Name}: {migration.FromVersion}→{migration.ToVersion} 非法）。");
            if (migration.FromVersion < 0 || migration.ToVersion > _currentVersion)
                throw new InvalidOperationException(
                    $"[Save] 迁移 {migration.GetType().Name} 的版本范围（{migration.FromVersion}→{migration.ToVersion}）超出当前格式版本 {_currentVersion}。");
            _migrations[migration.FromVersion] = migration;
        }

        /// <summary>
        /// 把读出的存档逐级迁移到当前版本。版本已是最新则空操作（当前档零开销）。
        /// </summary>
        /// <param name="read">读出的存档模型（其 <see cref="SaveFileReader.Version"/> 会被逐步推进）。</param>
        /// <returns>实际应用的迁移级数（0 = 无需迁移）。</returns>
        public int Apply(SaveFileReader read)
        {
            int steps = 0;
            while (read.Version < _currentVersion)
            {
                int from = read.Version;
                if (!_migrations.TryGetValue(from, out ISaveMigration? migration))
                {
                    throw new InvalidDataException(
                        $"[Save] 存档版本 v{from} 过旧：未注册从该版本出发的迁移，无法升级" +
                        $"（已注册迁移起点：[{string.Join(", ", _migrations.Keys)}]，当前格式 v{_currentVersion}）。");
                }

                try
                {
                    migration.Migrate(new MigrationContext(from, read));
                }
                catch (Exception ex) when (ex is not InvalidDataException)
                {
                    throw new InvalidDataException($"[Save] 迁移 v{from}→v{from + 1}（{migration.GetType().Name}）执行失败：{ex.Message}", ex);
                }

                read.Version = (byte)(from + 1);
                steps++;
                Debug.WriteLine($"[Save] 存档已迁移 v{from} → v{from + 1}（{migration.GetType().Name}）。");
            }
            return steps;
        }

        /// <summary>迁移上下文：把内部读取模型适配为 Core 的 <see cref="ISaveMigrationContext"/>。</summary>
        private sealed class MigrationContext : ISaveMigrationContext
        {
            private readonly SaveFileReader _read;

            public MigrationContext(int fromVersion, SaveFileReader read)
            {
                FromVersion = fromVersion;
                _read = read;
            }

            public int FromVersion { get; }

            public int RewriteComponentPayloads(string typeKey, Func<byte[], byte[]> rewriter)
                => _read.RewriteComponentPayloads(typeKey, rewriter);

            public int RenameTypeKey(string oldKey, string newKey)
                => _read.RenameTypeKey(oldKey, newKey);

            public string MetadataJson
            {
                get => _read.MetadataJson;
                set => _read.SetMetadataJson(value);
            }
        }
    }
}
