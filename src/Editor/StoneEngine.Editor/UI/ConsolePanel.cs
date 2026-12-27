using System;
using System.Linq;
using ImGuiNET;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 控制台面板：渲染 <see cref="DebugLog"/> 环形缓冲中的引擎/游戏日志。
    /// 工具行：清除、自动滚动、级别过滤（调试/信息/警告/错误各自开关）；条目按级别着色，
    /// 只读遍历快照（绘制中新日志下帧才可见），自动滚底仅在新条目到达时触发。
    /// </summary>
    public sealed class ConsolePanel
    {
        private readonly EditorApp _app;

        private bool _autoScroll = true;
        private bool _showDebug;
        private bool _showInfo = true;
        private bool _showWarning = true;
        private bool _showError = true;
        private string _filter = string.Empty;
        private int _prevCount;
        /// <summary>当前选中日志条目的序号（0=无选中；选中后可「复制选中」）。</summary>
        private int _selectedSeq;
        /// <summary>选中条目的完整消息（复制用）。</summary>
        private string _selectedCopy = "";

        public ConsolePanel(EditorApp app)
        {
            _app = app;
        }

        public void Draw()
        {
            // 默认布局：接近底部状态栏上方的全宽条（200px），仅首次生效；用户停靠/拖动后由 imgui.ini 记忆
            var vp = ImGuiNET.ImGui.GetMainViewport();
            const float panelH = 200f;
            const float statusH = 24f;

            bool open = _app.Flags.ShowConsole;
            if (!ImGuiNET.ImGui.Begin("控制台", ref open))
            {
                if (!open) _app.Flags.ShowConsole = false;
                ImGuiNET.ImGui.End();
                return;
            }

            try
            {
            // —— 工具行 ——
            if (ImGuiNET.ImGui.Button("清除")) { DebugLog.Clear(); _selectedSeq = 0; _selectedCopy = ""; }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("复制全部"))
            {
                var snap = DebugLog.GetAll();
                ImGuiNET.ImGui.SetClipboardText(string.Join("\n",
                    snap.Where(e => Matches(e.Level)).Select(e => $"[{e.NowTime:HH:mm:ss.f}] {e.Message}")));
            }
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.Button("复制选中") && _selectedSeq != 0)
                ImGuiNET.ImGui.SetClipboardText(_selectedCopy);
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("右键单击日志条目可快速复制该条；或先单击选中再点此按钮");
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.Checkbox("自动滚动", ref _autoScroll);
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.Checkbox("调试", ref _showDebug);
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.Checkbox("信息", ref _showInfo);
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.Checkbox("警告", ref _showWarning);
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.Checkbox("错误", ref _showError);
            ImGuiNET.ImGui.SameLine(0f, 14f);
            EditorUiKit.SearchBox("##console_search", ref _filter, "搜索日志", 180f);
            ImGuiNET.ImGui.Separator();

            // —— 日志区（子窗口异常安全：BeginChild 必定配对 EndChild）——
            ImGuiNET.ImGui.BeginChild("##log_scroll", new System.Numerics.Vector2(-1f, -1f), ImGuiChildFlags.None, ImGuiWindowFlags.HorizontalScrollbar);
            try
            {
                var snapshot = DebugLog.GetAll(); // 锁内拷贝快照：绘制期间写入不打断遍历
                foreach (var entry in snapshot)
                {
                    if (!Matches(entry.Level)) continue;
                    if (!string.IsNullOrWhiteSpace(_filter)
                        && (entry.Message == null
                            || entry.Message.IndexOf(_filter.Trim(), StringComparison.OrdinalIgnoreCase) < 0))
                        continue;
                    var col = ColorOf(entry.Level);
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, col);
                    // 复杂日志（长行/多行/堆栈）自动折行显示
                    ImGuiNET.ImGui.PushTextWrapPos(0f);
                    bool selected = entry.Sequence == _selectedSeq;
                    // 选中/悬停/按下都用浅色半透明底（避免默认强高亮阻碍阅读）
                    if (selected)
                        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Header, new System.Numerics.Vector4(0.85f, 0.9f, 1f, 0.16f));
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new System.Numerics.Vector4(0.85f, 0.9f, 1f, 0.16f));
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.HeaderActive, new System.Numerics.Vector4(0.85f, 0.9f, 1f, 0.16f));
                    bool clicked = ImGuiNET.ImGui.Selectable($"[{entry.NowTime:HH:mm:ss.f}] {entry.Message}",
                        selected, ImGuiSelectableFlags.SpanAllColumns);
                    ImGuiNET.ImGui.PopStyleColor();
                    ImGuiNET.ImGui.PopStyleColor();
                    if (selected) ImGuiNET.ImGui.PopStyleColor();
                    ImGuiNET.ImGui.PopTextWrapPos();
                    ImGuiNET.ImGui.PopStyleColor();
                    if (clicked)
                    {
                        _selectedSeq = entry.Sequence;
                        _selectedCopy = entry.Message;
                    }
                    if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    {
                        // 右键：快速复制该条
                        _selectedSeq = entry.Sequence;
                        _selectedCopy = entry.Message;
                        ImGuiNET.ImGui.SetClipboardText($"[{entry.NowTime:HH:mm:ss.f}] {entry.Message}");
                    }
                }

                // 自动滚底：条目数变化才滚（保留用户向上翻阅），SetScrollY 必须在 BeginChild 作用域内取
                if (_autoScroll && snapshot.Length != _prevCount)
                {
                    ImGuiNET.ImGui.SetScrollY(MathF.Max(0f, ImGuiNET.ImGui.GetScrollMaxY()));
                    _prevCount = snapshot.Length;
                }
            }
            finally
            {
                ImGuiNET.ImGui.EndChild(); // 异常安全：防止 Missing EndChild 断言
            }
            }
            finally
            {
                // 异常安全：无论正文是否抛异常都配对 End（防止 cimgui "Missing End()" 断言崩溃）
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowConsole = false;
            }
        }

        private bool Matches(LogLevel level) => level switch
        {
            LogLevel.Debug => _showDebug,
            LogLevel.Info => _showInfo,
            LogLevel.Warning => _showWarning,
            _ => _showError,
        };

        private static System.Numerics.Vector4 ColorOf(LogLevel level) => level switch
        {
            LogLevel.Debug => new(0.5f, 0.5f, 0.5f, 1f),
            LogLevel.Warning => new(1f, 0.85f, 0.35f, 1f),
            LogLevel.Error => new(1f, 0.4f, 0.4f, 1f),
            _ => new(0.85f, 0.85f, 0.85f, 1f),
        };
    }
}
