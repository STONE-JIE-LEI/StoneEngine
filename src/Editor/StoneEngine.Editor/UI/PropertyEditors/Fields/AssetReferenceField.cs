using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 资产引用字段（builtin.asset）：统一承载脚本类、[EventCallback]、[TimerEventCallback] 方法名
    /// 与普通工程资产引用。只经由 <see cref="IPropertyEditorServices"/> 取候选、动作文案与打开入口，
    /// 不直接访问编辑器宿主或资产目录；写回 <see cref="AssetCandidateItem.StoredValue"/>、显示
    /// <see cref="AssetCandidateItem.DisplayLabel"/>；当前值缺失时只提示，绝不自动改写存储值。
    /// </summary>
    public sealed class AssetReferenceField : IPropertyFieldDrawer
    {
        private const string NoneLabel = "（无）";
        private const string SelectMethodLabel = "（选择方法）";
        private const string NoMethodsLabel = "（无可用方法）";
        private const string MissingSuffix = "  [!] 未找到";
        private const string TimerMissingSuffix = "  [!] 未找到匹配方法";
        private const string FilterSlot = "asset.filter";
        private const string OpenSlot = "asset.wasOpen";
        private static readonly Vector4 MissingTextColor = new(1f, 0.4f, 0.4f, 1f);

        public string Key => "builtin.asset";

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.Kind == PropertyFieldKind.Asset;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            PropertyFieldOptions options = context.Options ?? new PropertyFieldOptions();
            IPropertyEditorServices services = context.Services ?? NullPropertyEditorServices.Instance;
            IFieldTransientState state = context.State ?? new FieldTransientState();
            bool wasOpen = state.TryGet<bool>(OpenSlot, out bool previousOpen) && previousOpen;
            string filter = state.TryGet<string>(FilterSlot, out string? previousFilter) && previousFilter != null
                ? previousFilter
                : string.Empty;

            // 场景绑定把 null 字符串读成空串；这里仍按空值处理，表示「未配置」。
            string current = context.Value as string ?? string.Empty;
            bool currentEmpty = current.Length == 0;

            // 方法候选与普通资产共用一套下拉；区分只影响缺失文案与占位项，不下沉到数据源。
            ScenePropertyAssetType assetType = ResolveAssetType(descriptor);
            bool isScript = assetType == ScenePropertyAssetType.Script;
            bool isEvent = assetType == ScenePropertyAssetType.EventCallback;
            bool isTimer = assetType == ScenePropertyAssetType.TimerCallback;
            bool isCallback = isScript || isEvent || isTimer;

            IReadOnlyList<AssetCandidateItem> candidates =
                services.GetAssetCandidates(descriptor) ?? Array.Empty<AssetCandidateItem>();

            // 服务若已合并 IsCurrentMissing 占位项，同样不当作可选项；真实候选按 StoredValue 精确匹配。
            int selectedCandidate = -1;
            int firstCandidate = -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                AssetCandidateItem? candidate = candidates[i];
                if (candidate == null || candidate.IsCurrentMissing) continue;
                if (firstCandidate < 0) firstCandidate = i;
                if (!currentEmpty
                    && string.Equals(candidate.StoredValue, current, StringComparison.Ordinal))
                {
                    selectedCandidate = i;
                    break;
                }
            }

            bool missing = !currentEmpty && selectedCandidate < 0;
            // 脚本类/回调始终可清空（旧 DrawAssetCombo）；普通资产按调用方选项决定是否提供「（无）」。
            bool hasNoneOption = isCallback || options.AllowEmptyAsset;

            // 预览文本：沿用旧 DrawAssetCombo 的三态；只有 Event/Timer 当前值缺失时标红。
            string preview;
            bool highlightMissing = false;
            if (isCallback)
            {
                if (currentEmpty)
                    preview = isScript ? NoneLabel : SelectMethodLabel;
                else if (selectedCandidate >= 0)
                    preview = CandidateLabel(candidates[selectedCandidate]);
                else if (isScript)
                    preview = NoneLabel; // 旧 Script 分支：当前类不在清单时回落到首项「（无）」，但不写回。
                else if (isTimer)
                {
                    preview = current + TimerMissingSuffix;
                    highlightMissing = true;
                }
                else
                {
                    preview = current + MissingSuffix;
                    highlightMissing = true;
                }
            }
            else if (selectedCandidate >= 0)
            {
                preview = CandidateLabel(candidates[selectedCandidate]);
            }
            else if (currentEmpty)
            {
                // 旧普通 Combo：有「（无）」时预览它；必选资产（AllowEmptyAsset=false）沿用 sel=0 预览首项。
                preview = hasNoneOption || firstCandidate < 0
                    ? NoneLabel
                    : CandidateLabel(candidates[firstCandidate]);
            }
            else
            {
                // 普通资产缺失：正常文字 + 缺失标记；列表尾部追加禁用占位项，且不选中任何真实候选。
                preview = current + MissingSuffix;
            }

            bool noneSelected = currentEmpty || (isScript && missing);

            // 右侧「编辑/预览」按钮：当前值非空且服务给出文案时才显示；先按旧算法给 Combo 让出宽度。
            string? actionLabel = currentEmpty ? null : services.GetAssetActionLabel(descriptor, current);
            bool showAction = !string.IsNullOrEmpty(actionLabel);
            if (showAction)
            {
                float buttonWidth = ImGuiNET.ImGui.CalcTextSize(actionLabel!).X
                                    + ImGuiNET.ImGui.GetStyle().FramePadding.X * 2f;
                float available = ImGuiNET.ImGui.GetContentRegionAvail().X;
                ImGuiNET.ImGui.SetNextItemWidth(MathF.Max(120f,
                    available - buttonWidth - ImGuiNET.ImGui.GetStyle().ItemSpacing.X));
            }

            string? newValue = null;
            bool picked = false;

            if (highlightMissing) ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, MissingTextColor);
            bool comboOpen = false;
            try
            {
                // ★ label 必须是隐藏 ID：BeginCombo 会把 label 的可见部分画在组合框右侧；
                //   用 preview 当 label 会在选择框右边重复显示资产名并把「编辑」按钮挤出面板。
                comboOpen = ImGuiNET.ImGui.BeginCombo("##v", preview,
                    ImGuiNET.ImGuiComboFlags.HeightLarge);
                if (comboOpen)
                {
                    // 共享检索框：按显示名 / 存储名 / 提示过滤候选；首次打开自动聚焦，
                    // 这样资产多时也能直接键入关键字，不必记住完整资产名。
                    if (!wasOpen) ImGuiNET.ImGui.SetKeyboardFocusHere();
                    ImGuiNET.ImGui.SetNextItemWidth(-1f);
                    string editedFilter = filter;
                    if (ImGuiNET.ImGui.InputTextWithHint("##asset_search", "搜索资产…", ref editedFilter, 128))
                        filter = editedFilter;
                    if (!string.IsNullOrEmpty(filter)) ImGuiNET.ImGui.Spacing();

                    // 「（无）」：选择后写回 null（清空引用）；脚本类/回调始终提供，普通资产看 AllowEmptyAsset。
                    if (hasNoneOption && ImGuiNET.ImGui.Selectable($"{NoneLabel}##none", noneSelected))
                    {
                        newValue = null;
                        picked = true;
                    }

                    int shownCandidates = 0;
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        AssetCandidateItem? candidate = candidates[i];
                        if (candidate == null || candidate.IsCurrentMissing) continue;
                        if (!MatchesSearchFilter(candidate, filter)) continue;
                        shownCandidates++;

                        bool selected = i == selectedCandidate
                                        || (i == firstCandidate && currentEmpty && !hasNoneOption && !isCallback);
                        // 候选可能同名/同值：把下标拼进隐藏后缀，保证弹窗内 ID 唯一（Host 已隔离字段）。
                        bool clicked = ImGuiNET.ImGui.Selectable($"{CandidateLabel(candidate)}##cand_{i}", selected);
                        if (ImGuiNET.ImGui.IsItemHovered() && !string.IsNullOrEmpty(candidate.Tooltip))
                            ImGuiNET.ImGui.SetTooltip(candidate.Tooltip);
                        if (clicked)
                        {
                            newValue = candidate.StoredValue;
                            picked = true;
                        }
                    }

                    // 普通资产当前值不在目录：列出禁用占位项，仅展示缺失值，不能点成新值。
                    if (!isCallback && missing)
                    {
                        ImGuiNET.ImGui.BeginDisabled();
                        try
                        {
                            ImGuiNET.ImGui.Selectable($"{preview}##missing", false);
                        }
                        finally
                        {
                            ImGuiNET.ImGui.EndDisabled();
                        }
                    }

                    // 没有任何方法候选：沿用旧 Event/Timer 的提示；Script 同口径，避免空白弹出层。
                    if (shownCandidates == 0 && !string.IsNullOrEmpty(filter)
                        && !(isCallback && firstCandidate < 0))
                        ImGuiNET.ImGui.TextDisabled("无匹配资产");
                    if (isCallback && firstCandidate < 0)
                        ImGuiNET.ImGui.TextDisabled(NoMethodsLabel);
                }
            }
            finally
            {
                if (comboOpen) ImGuiNET.ImGui.EndCombo();
                if (highlightMissing) ImGuiNET.ImGui.PopStyleColor();
                // 关闭时清空检索词；弹窗保持打开期间由 transient state 保存筛选。
                state.Set(OpenSlot, comboOpen);
                state.Set(FilterSlot, comboOpen ? filter : string.Empty);
            }

            if (showAction)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.PushID("asset_action");
                try
                {
                    if (ImGuiNET.ImGui.Button(actionLabel!))
                        services.OpenOrPreviewAsset(descriptor, current);
                }
                finally
                {
                    ImGuiNET.ImGui.PopID();
                }
            }

            // 只有实际选中了不同的存储值才提交；仅打开/关闭下拉或点选当前项不产生写入。
            if (picked && !SameStoredValue(current, newValue))
                return PropertyFieldResult.Commit(newValue);
            return PropertyFieldResult.Unchanged;
        }

        /// <summary>AssetType 优先；兼容仅填 CallbackCandidateKind 的描述符。</summary>
        private static ScenePropertyAssetType ResolveAssetType(PropertyFieldDescriptor descriptor)
        {
            if (descriptor.AssetType != ScenePropertyAssetType.None) return descriptor.AssetType;
            if (!string.IsNullOrWhiteSpace(descriptor.CallbackCandidateKind)
                && Enum.TryParse(descriptor.CallbackCandidateKind, ignoreCase: true,
                    out ScenePropertyAssetType parsed)
                && (parsed == ScenePropertyAssetType.Script
                    || parsed == ScenePropertyAssetType.EventCallback
                    || parsed == ScenePropertyAssetType.TimerCallback))
            {
                return parsed;
            }
            return ScenePropertyAssetType.None;
        }

        private static string CandidateLabel(AssetCandidateItem candidate)
            => candidate.DisplayLabel ?? candidate.StoredValue;

        /// <summary>共享检索过滤：匹配显示名、存储名或提示（大小写不敏感）；空关键字显示全部。</summary>
        public static bool MatchesSearchFilter(AssetCandidateItem candidate, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter)) return true;
            string needle = filter.Trim();
            return Contains(candidate.DisplayLabel) || Contains(candidate.StoredValue) || Contains(candidate.Tooltip);

            bool Contains(string? text)
                => !string.IsNullOrEmpty(text)
                   && text!.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>null 与空串在资产引用里都表示「无」，不因归一化差异产生一次伪修改。</summary>
        private static bool SameStoredValue(string? before, string? after)
            => string.Equals(before ?? string.Empty, after ?? string.Empty, StringComparison.Ordinal);
    }
}
