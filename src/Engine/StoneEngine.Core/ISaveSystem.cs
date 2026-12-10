namespace StoneEngine.Core
{
    /// <summary>
    /// 存档系统契约。负责多槽位存档的编排：采集运行时状态、后台写出、原子替换、读取回填，
    /// 以及槽位枚举/删除与版本迁移注册。
    /// <para>
    /// 实现位于 <c>StoneEngine.Save</c>，由游戏在构造阶段通过
    /// <see cref="ISaveSystemInitializer"/> 注册到 <c>Services</c>。
    /// </para>
    /// </summary>
    public interface ISaveSystem
    {
        /// <summary>是否正在执行保存（快照/写出/收尾任一阶段）。此期间禁止再次保存或加载。</summary>
        bool IsBusy { get; }

        /// <summary>存档根目录（所有槽位目录的父目录）。默认 <c>&lt;运行目录&gt;/Saves</c>。</summary>
        string SaveRoot { get; set; }

        /// <summary>枚举全部已存在槽位（含元数据与缩略图路径），按槽位号升序。</summary>
        System.Collections.Generic.IReadOnlyList<SaveSlotInfo> EnumerateSlots();

        /// <summary>获取单个槽位信息；不存在返回 null。<paramref name="slotIndex"/> 为 -1 表示快速存档槽。</summary>
        SaveSlotInfo? GetSlot(int slotIndex);

        /// <summary>
        /// 获取指定槽位下 Tilemap 覆盖块（<c>.chunk</c>）的存放目录，并确保目录已创建。
        /// <para>
        /// <b>集成时序要点</b>：Tilemap 必须在<b>进入场景时</b>（而非保存时）就把存档目录指向这里，
        /// 否则游玩期间的脏块卸载不会落盘 —— 玩家在存档前走过、改过又离开的区域会丢改动。
        /// </para>
        /// </summary>
        /// <param name="slotIndex">槽位号；-1 为快速存档槽。</param>
        /// <returns>槽位 chunks 目录绝对路径。</returns>
        string GetSlotChunksDirectory(int slotIndex);

        /// <summary>发起一次异步保存到指定槽位。<paramref name="slotIndex"/> 为 -1 表示快速存档槽。</summary>
        /// <param name="slotIndex">槽位号。</param>
        /// <param name="metadata">随存档写入的游戏元数据（可为 null，由系统填默认值）。</param>
        void Save(int slotIndex, SaveMetadata? metadata);

        /// <summary>加载指定槽位存档。</summary>
        void Load(int slotIndex);

        /// <summary>
        /// 最近一次加载/保存失败的错误信息（成功后清空，无失败为 null）。
        /// <para>加载是同步且内部吞异常的：调用方（如读档校验 UI）必须检查本属性，
        /// 否则加载失败会被误判为成功。典型失败：存档损坏、版本过旧且缺迁移。</para>
        /// </summary>
        string? LastError { get; }

        /// <summary>删除指定槽位（含目录与文件）。</summary>
        void DeleteSlot(int slotIndex);

        /// <summary>查询当前保存作业状态（供 UI 显示进度/错误）。</summary>
        SaveJobStatus QueryStatus();

        /// <summary>注册一个自定义版本迁移。</summary>
        void RegisterMigration(ISaveMigration migration);

        /// <summary>保存成功事件。</summary>
        event System.EventHandler<SaveCompletedEventArgs>? SaveCompleted;

        /// <summary>保存失败事件。</summary>
        event System.EventHandler<SaveFailedEventArgs>? SaveFailed;
    }
}
