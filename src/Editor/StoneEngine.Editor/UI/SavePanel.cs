using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ImGuiNET;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 存档测试面板：把 <see cref="ISaveSystem"/> 的能力摆到界面上，供做游戏时直接验证存档链路。
    /// <list type="bullet">
    /// <item><b>槽位浏览</b>：枚举槽位 + 元数据 + 体积 + 已存实体数 / 块清单（只读盘，无副作用）；</item>
    /// <item><b>存档 / 读档</b>：对当前场景存档、从槽位覆盖式读档；</item>
    /// <item><b>删除槽位</b>；</item>
    /// <item><b>状态与错误</b>：作业状态、<see cref="ISaveSystem.LastError"/>、读档告警。</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// ★ 存档/读档<b>只在 Play 模式</b>可用：编辑场景含 <c>EditorCamera</c> 这类随机 Guid 的非游戏节点，
    /// 读档会不断新建相机节点。详见 <see cref="EditorApp.CanWriteSaves"/>。
    /// </remarks>
    public sealed class SavePanel
    {
        private readonly EditorApp _app;

        /// <summary>当前选中（查看详情）的槽位号。</summary>
        private int _selectedSlot;

        /// <summary>存档目标槽位号（可填 -1 快速存档）。</summary>
        private int _targetSlot;

        public SavePanel(EditorApp app)
        {
            _app = app;
        }

        public void Draw()
        {
            // 默认位置：视口中部偏右（仅首次生效，用户拖动后写入 imgui.ini 不再覆盖）
            var vp = ImGuiNET.ImGui.GetMainViewport();

            bool open = _app.Flags.ShowSavePanel;
            if (!ImGuiNET.ImGui.Begin("存档测试", ref open))
            {
                if (!open) _app.Flags.ShowSavePanel = false;
                ImGuiNET.ImGui.End();
                return;
            }

            try
            {
                DrawContent();
            }
            finally
            {
                // 异常安全：无论正文是否抛异常都配对 End（防止 cimgui "Missing End()" 断言崩溃）
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowSavePanel = false;
            }
        }

        private void DrawContent()
        {
            var system = _app.SaveSystem;
            if (system == null)
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.90f, 0.55f, 0.35f, 1f),
                    "未安装存档系统");
                ImGuiNET.ImGui.TextWrapped(
                    "缺少 ISaveSystemInitializer 接线。编辑器构造函数已注册该初始化器，" +
                    "若仍看不到说明 EngineGame.InitializeComponents 没有消费它（这是运行期静默禁用的典型症状）。");
                return;
            }

            DrawHeader(system);
            ImGuiNET.ImGui.Separator();
            DrawOperationBar(system);
            ImGuiNET.ImGui.Separator();
            DrawSlotTable(system);
            ImGuiNET.ImGui.Separator();
            DrawSelectedDetail(system);
            DrawStatus(system);
        }

        // ==================== 头部 ====================

        private void DrawHeader(ISaveSystem system)
        {
            ImGuiNET.ImGui.TextDisabled("存档根目录");
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextWrapped(system.SaveRoot);

            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("打开目录"))
                _app.OpenSaveRootInExplorer();
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("在资源管理器中打开存档根目录（默认落在工程目录/Saves）");

            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("刷新"))
                _app.SyncSaveRootToProject();
        }

        // ==================== 操作区 ====================

        private void DrawOperationBar(ISaveSystem system)
        {
            bool canWrite = _app.CanWriteSaves;
            bool busy = system.IsBusy;

            if (!canWrite)
            {
                // 明确写出原因，别让用户以为是按钮坏了
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.95f, 0.75f, 0.30f, 1f),
                    "存档 / 读档需在视口预览模式下进行（F6）");
                ImGuiNET.ImGui.TextWrapped(
                    "原因：编辑场景含 EditorCamera 等随机 Guid 的非游戏节点，读档时匹配不上会不断新建它们。" +
                    "存档是运行期玩法状态，引擎也按预览场景（骨架 Guid 稳定）设计。");
            }

            // ★ 忙时（异步保存进行中）锁定写操作：三阶段流水线期间再次保存/加载是未定义行为
            bool locked = !canWrite || busy;
            if (locked) ImGuiNET.ImGui.BeginDisabled();

            ImGuiNET.ImGui.SetNextItemWidth(90f);
            ImGuiNET.ImGui.InputInt("槽位(-1=快速存档)", ref _targetSlot);

            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("保存"))
                _app.StartSaveToSlot(_targetSlot);
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(
                    $"发起异步保存到 {EditorApp.SlotLabel(_targetSlot)}（立即返回，不阻塞界面）\n" +
                    "进度见下方状态条；完成/失败会写入控制台面板");

            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("读取"))
                _app.LoadFromSlot(_targetSlot);
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip($"从 {EditorApp.SlotLabel(_targetSlot)} 覆盖式读档（加载是覆盖语义：存档里没有的节点不删除）");

            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("删除槽位"))
                _app.DeleteSaveSlot(_targetSlot);

            if (locked) ImGuiNET.ImGui.EndDisabled();

            // 异步保存进行中 → 实时进度（状态机：Snapshotting → Writing → Finalizing）
            if (busy)
            {
                var job = system.QueryStatus();
                ImGuiNET.ImGui.ProgressBar(System.Math.Clamp(job.Progress, 0f, 1f),
                    new System.Numerics.Vector2(-1f, 0f),
                    $"{job.State} {job.Progress:P0} · {EditorApp.SlotLabel(job.SlotIndex)}");
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("异步保存进行中：快照(主线程分帧) -> 写出(后台) -> 收尾(原子替换)");
            }
        }

        // ==================== 槽位表 ====================

        private void DrawSlotTable(ISaveSystem system)
        {
            var slots = system.EnumerateSlots();
            ImGuiNET.ImGui.TextDisabled($"已存在 {slots.Count} 个槽位（点行查看详情）");

            const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders |
                                          ImGuiTableFlags.SizingStretchProp;
            if (!ImGuiNET.ImGui.BeginTable("##slots", 6, flags)) return;
            try
            {
                ImGuiNET.ImGui.TableSetupColumn("槽位", ImGuiTableColumnFlags.WidthFixed, 78f);
                ImGuiNET.ImGui.TableSetupColumn("场景", ImGuiTableColumnFlags.WidthStretch, 1.2f);
                ImGuiNET.ImGui.TableSetupColumn("保存时间", ImGuiTableColumnFlags.WidthFixed, 130f);
                ImGuiNET.ImGui.TableSetupColumn("存档版本", ImGuiTableColumnFlags.WidthFixed, 70f);
                ImGuiNET.ImGui.TableSetupColumn("体积", ImGuiTableColumnFlags.WidthFixed, 74f);
                ImGuiNET.ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, 96f);
                ImGuiNET.ImGui.TableHeadersRow();

                foreach (var slot in slots)
                    DrawSlotRow(slot);
            }
            finally
            {
                ImGuiNET.ImGui.EndTable();
            }
        }

        private void DrawSlotRow(SaveSlotInfo slot)
        {
            ImGuiNET.ImGui.TableNextRow(ImGuiTableRowFlags.None, RowHeight);
            ImGuiNET.ImGui.PushID("slot_" + slot.SlotIndex);
            try
            {
                bool selected = _selectedSlot == slot.SlotIndex;

                ImGuiNET.ImGui.TableSetColumnIndex(0);
                if (ImGuiNET.ImGui.Selectable(EditorApp.SlotLabel(slot.SlotIndex), selected))
                    _selectedSlot = slot.SlotIndex;

                ImGuiNET.ImGui.TableSetColumnIndex(1);
                ImGuiNET.ImGui.TextDisabled(slot.Metadata?.SceneName ?? "—");

                ImGuiNET.ImGui.TableSetColumnIndex(2);
                ImGuiNET.ImGui.TextDisabled(FormatTime(slot.Metadata?.CreatedUtc ?? slot.LastWriteUtc));

                ImGuiNET.ImGui.TableSetColumnIndex(3);
                int version = slot.Metadata?.SaveVersion ?? 0;
                bool outdated = version != StoneEngine.Save.SaveFormat.Version;
                if (outdated)
                {
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.95f, 0.75f, 0.30f, 1f), $"v{version}");
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip($"与当前格式 v{StoneEngine.Save.SaveFormat.Version} 不一致，加载时走迁移管线");
                }
                else
                {
                    ImGuiNET.ImGui.TextDisabled($"v{version}");
                }

                ImGuiNET.ImGui.TableSetColumnIndex(4);
                ImGuiNET.ImGui.TextDisabled(SizeLabel(slot.SaveFilePath));

                ImGuiNET.ImGui.TableSetColumnIndex(5);
                // ★ 谓词先落局部：按钮可能改状态，前后各读一次会「没 Begin 却 End」⇒ ImGui 断言。
                bool canWrite = _app.CanWriteSaves;
                ImGuiNET.ImGui.BeginDisabled(!canWrite);
                if (ImGuiNET.ImGui.SmallButton("读取"))
                {
                    _selectedSlot = slot.SlotIndex;
                    _app.LoadFromSlot(slot.SlotIndex);
                }
                ImGuiNET.ImGui.EndDisabled();

                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("删除"))
                    _app.DeleteSaveSlot(slot.SlotIndex);
            }
            finally
            {
                ImGuiNET.ImGui.PopID();
            }
        }

        /// <summary>统一行高（与场景面板同理由：斑马纹下行高不齐很明显）。</summary>
        private const float RowHeight = 28f;

        // ==================== 选中槽位详情 ====================

        private void DrawSelectedDetail(ISaveSystem system)
        {
            var slot = system.GetSlot(_selectedSlot);
            if (slot == null)
            {
                ImGuiNET.ImGui.TextDisabled($"详情：（{EditorApp.SlotLabel(_selectedSlot)} 尚无存档）");
                return;
            }

            var meta = slot.Metadata;
            ImGuiNET.ImGui.TextDisabled(
                $"详情 · {EditorApp.SlotLabel(slot.SlotIndex)} · {Path.GetFileName(slot.SaveFilePath)}");

            ImGuiNET.ImGui.TextDisabled(
                $"    场景 {meta?.SceneName ?? "—"} · 玩家 {meta?.PlayerName ?? "—"} · " +
                $"游戏版本 {meta?.GameVersion ?? "—"} · 世界种子 {meta?.WorldSeed.ToString(CultureInfo.InvariantCulture) ?? "—"}");

            if (meta != null)
            {
                if (meta.Custom.Count > 0)
                {
                    ImGuiNET.ImGui.TextDisabled("    自定义 " +
                        string.Join(" · ", meta.Custom.Select(kv => $"{kv.Key}={kv.Value}")));
                }
            }

            // 下面两项要打开存档文件，只在详情区按需读取，并容错
            var concrete = _app.ConcreteSaveSystem;
            if (concrete != null)
            {
                try
                {
                    int entities = concrete.ReadSavedEntityGuids(slot.SlotIndex).Count;
                    int chunks = concrete.ReadSavedChunkManifest(slot.SlotIndex).Count;
                    ImGuiNET.ImGui.TextDisabled($"    已存实体 {entities} 个 · Tilemap 覆盖块 {chunks} 个");
                }
                catch (Exception ex)
                {
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.90f, 0.55f, 0.35f, 1f),
                        "    读取存档内容失败：" + ex.Message);
                }
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled("    存档内容统计不可用（ISaveSystem 未暴露该接口）");
            }

            string thumb = slot.ThumbnailPath ?? meta?.ThumbnailFile ?? string.Empty;
            if (!string.IsNullOrEmpty(thumb))
                ImGuiNET.ImGui.TextDisabled($"    缩略图 {thumb}（预览需将 PNG 载入 GPU，暂未实现）");
        }

        // ==================== 状态 ====================

        private void DrawStatus(ISaveSystem system)
        {
            var status = system.QueryStatus();
            bool failed = string.Equals(status.State, nameof(StoneEngine.Save.Async.SaveJobState.Faulted),
                StringComparison.Ordinal);

            if (failed || !string.IsNullOrEmpty(status.ErrorMessage))
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.90f, 0.55f, 0.35f, 1f),
                    $"状态 {status.State} · {status.ErrorMessage}");
            }
            else
            {
                ImGuiNET.ImGui.TextDisabled(
                    $"状态 {status.State}" + (status.SlotIndex >= 0 ? $" · {EditorApp.SlotLabel(status.SlotIndex)}" : "") +
                    $" · 进度 {status.Progress:P0}" +
                    (system.IsBusy ? "（进行中，禁止再次保存/加载）" : "（空闲）"));
            }
        }

        // ==================== 小工具 ====================

        private static string FormatTime(DateTime utc)
            => utc == default ? "—" : utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        private static string SizeLabel(string? path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "—";
                long bytes = new FileInfo(path).Length;
                if (bytes < 1024) return bytes + " B";
                if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
                return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            }
            catch
            {
                return "—";
            }
        }
    }
}
