using StoneEngine.Core;
using System;

namespace StoneEngine
{
    /// <summary>
    /// <see cref="EngineGame"/> 的存档外观扩展：把 <see cref="ISaveSystem"/> 的取用与常用调用
    /// 收敛到宿主上，避免游戏代码到处写 <c>GetService&lt;ISaveSystem&gt;()</c>。
    /// <para>
    /// 前提：游戏构造函数已注册 <c>ISaveSystemInitializer</c>（见 <c>StoneEngine.Save.SaveSystemInitializer</c>）。
    /// 未注册时所有成员返回 null / 空操作，便于可选装配。
    /// </para>
    /// </summary>
    public static class EngineGameSaveExtensions
    {
        /// <summary>获取存档系统；未安装返回 null。</summary>
        public static ISaveSystem? GetSaveSystem(this EngineGame game)
        {
            if (game == null) throw new ArgumentNullException(nameof(game));
            return game.GetService<ISaveSystem>();
        }

        /// <summary>存档系统是否已安装。</summary>
        public static bool HasSaveSystem(this EngineGame game) => game.GetSaveSystem() != null;

        /// <summary>
        /// 保存到指定槽位。存档系统未安装时返回 false 并写入调试输出。
        /// </summary>
        /// <param name="game">宿主游戏。</param>
        /// <param name="slotIndex">槽位号（-1 为快速存档槽）。</param>
        /// <param name="metadata">随档元数据（可为 null）。</param>
        /// <returns>是否已受理。</returns>
        public static bool Save(this EngineGame game, int slotIndex, SaveMetadata? metadata = null)
        {
            var sys = game.GetSaveSystem();
            if (sys == null)
            {
                System.Diagnostics.Debug.WriteLine("[Save] 未安装存档系统（请在构造函数注册 ISaveSystemInitializer）。");
                return false;
            }
            if (sys.IsBusy)
            {
                System.Diagnostics.Debug.WriteLine("[Save] 存档系统忙，忽略本次保存。");
                return false;
            }
            sys.Save(slotIndex, metadata);
            return true;
        }

        /// <summary>
        /// 加载指定槽位。存档系统未安装时返回 false。
        /// </summary>
        /// <param name="game">宿主游戏。</param>
        /// <param name="slotIndex">槽位号（-1 为快速存档槽）。</param>
        /// <returns>是否已受理。</returns>
        public static bool Load(this EngineGame game, int slotIndex)
        {
            var sys = game.GetSaveSystem();
            if (sys == null)
            {
                System.Diagnostics.Debug.WriteLine("[Save] 未安装存档系统（请在构造函数注册 ISaveSystemInitializer）。");
                return false;
            }
            if (sys.IsBusy)
            {
                System.Diagnostics.Debug.WriteLine("[Save] 存档系统忙，忽略本次加载。");
                return false;
            }
            sys.Load(slotIndex);
            return true;
        }

        /// <summary>删除槽位。</summary>
        public static bool DeleteSaveSlot(this EngineGame game, int slotIndex)
        {
            var sys = game.GetSaveSystem();
            if (sys == null) return false;
            sys.DeleteSlot(slotIndex);
            return true;
        }

        /// <summary>枚举全部槽位（未安装返回空列表）。</summary>
        public static System.Collections.Generic.IReadOnlyList<SaveSlotInfo> EnumerateSaveSlots(this EngineGame game)
            => game.GetSaveSystem()?.EnumerateSlots()
               ?? (System.Collections.Generic.IReadOnlyList<SaveSlotInfo>)Array.Empty<SaveSlotInfo>();

        /// <summary>当前保存作业状态（未安装返回 Idle）。</summary>
        public static SaveJobStatus QuerySaveStatus(this EngineGame game)
            => game.GetSaveSystem()?.QueryStatus() ?? new SaveJobStatus();
    }
}
