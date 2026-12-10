using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Editor.Data;

namespace StoneEngine.Editor.UI
{
    // ★ 别名必须放 namespace 声明内（外层 StoneEngine.ImGui 命名空间会遮蔽 ImGuiNET.ImGui 类型）
    using ImGui = ImGuiNET.ImGui;

    /// <summary>
    /// <b>资产选择对话框</b>（「名义 modal」：独立窗口 + 固定尺寸居中显示）。
    /// <para>
    /// 项目铁律：<b>禁止 <c>BeginPopupModal</c></b>（会锁住整个 ImGui 输入）——
    /// 本对话框用普通窗口实现模态观感（居中 / 固定尺寸 / 不折叠），但<b>不阻塞其它输入</b>。
    /// </para>
    /// <para>用途：菜单「创建图集 / 创建动画」的源资产选择（纹理 / .sepa）。</para>
    /// </summary>
    public sealed class AssetPickerDialog
    {
        private bool _open;
        private string _title = string.Empty;
        private string _search = string.Empty;
        private string _confirmLabel = "创建并打开";
        private string _emptyHint = string.Empty;
        private List<AssetCatalog.AssetEntry> _candidates = new();
        private AssetCatalog.AssetEntry? _selected;
        private Action<AssetCatalog.AssetEntry>? _onPick;

        public bool IsOpen => _open;

        /// <summary>打开选择对话框（候选列表 + 选中回调）。</summary>
        public void Open(string title, IEnumerable<AssetCatalog.AssetEntry> candidates,
            Action<AssetCatalog.AssetEntry> onPick, string confirmLabel = "创建并打开", string emptyHint = "")
        {
            _title = title;
            _candidates = candidates.ToList();
            _onPick = onPick;
            _confirmLabel = confirmLabel;
            _emptyHint = emptyHint;
            _selected = _candidates.FirstOrDefault();
            _search = string.Empty;
            _open = true;
        }

        public void Draw()
        {
            if (!_open) return;

            var vp = ImGui.GetMainViewport();
            ImGui.SetNextWindowSize(new Vector2(460, 420), ImGuiCond.Always);
            ImGui.SetNextWindowPos(vp.WorkPos + vp.WorkSize * 0.5f, ImGuiCond.Always, new Vector2(0.5f, 0.5f));

            bool open = true;
            if (!ImGui.Begin($"{_title}###asset_picker", ref open,
                    ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoDocking))
            {
                ImGui.End();
                if (!open) _open = false;
                return;
            }

            try
            {
                bool confirmNow = false;

                if (_candidates.Count == 0)
                {
                    ImGui.TextColored(new Vector4(1f, 0.6f, 0.2f, 1f),
                        _emptyHint.Length > 0 ? _emptyHint : "（工程内没有可用资产）");
                    ImGui.Spacing();
                }
                else
                {
                    ImGui.SetNextItemWidth(-1f);
                    ImGui.InputTextWithHint("##picker_search", "搜索…", ref _search, 64);

                    ImGui.BeginChild("##picker_list", new Vector2(0f, -34f), ImGuiChildFlags.Borders);
                    foreach (var asset in _candidates)
                    {
                        if (!string.IsNullOrEmpty(_search)
                            && asset.RelativePath.IndexOf(_search, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }
                        bool selected = _selected?.RelativePath == asset.RelativePath;
                        if (ImGui.Selectable(asset.RelativePath, selected))
                            _selected = asset;
                        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                        {
                            _selected = asset;
                            confirmNow = true;      // 双击 = 选中并确认（标记后统一收尾，避免中途 return 漏 End）
                        }
                    }
                    ImGui.EndChild();
                }

                bool canConfirm = _selected != null;
                if (!canConfirm) ImGui.BeginDisabled();
                if (ImGui.Button(_confirmLabel, new Vector2(120f, 0f)))
                    confirmNow = true;
                if (!canConfirm) ImGui.EndDisabled();
                ImGui.SameLine();
                if (ImGui.Button("取消", new Vector2(80f, 0f)))
                    _open = false;

                if (confirmNow && _selected != null)
                {
                    var pick = _selected;
                    _open = false;
                    _onPick?.Invoke(pick);
                }
            }
            finally
            {
                ImGui.End();
                if (!open) _open = false;
            }
        }
    }
}
