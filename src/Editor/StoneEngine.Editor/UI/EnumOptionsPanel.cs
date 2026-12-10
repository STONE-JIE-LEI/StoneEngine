using System;
using System.Collections.Generic;
using System.Linq;
using ImGuiNET;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 自定义枚举面板（项目菜单 → 自定义枚举）。
    /// <para>
    /// 为 <c>[Flags]</c> 枚举类型定义<b>命名位组合预设</b>（如 <c>Grassland = Category1 | Ground</c>）。
    /// 预设会出现在检查器里该类型属性的多选编辑器中，点击即把属性值<b>设成</b>该组合。
    /// </para>
    /// <para>
    /// 数据流与「图层管理」一致：面板直写 <see cref="ScenePropertyFlags"/> 全局注册表
    /// → 检查器即时可见；同时同步回工程文件（.smgproj）→ 换工程/重启后由
    /// <see cref="EditorApp.ApplyProjectCustomEnumOptions"/> 重放还原。
    /// </para>
    /// <para>
    /// 只列出<b>编辑得到的</b>枚举类型（注册表里组件属性实际用到的 <c>[Flags]</c> 枚举
    /// + 已有预设提到的类型），而不是遍历全程序集 —— 后者会有几百个无关枚举。
    /// </para>
    /// </summary>
    public sealed class EnumOptionsPanel
    {
        private readonly EditorApp _app;

        // —— 表单状态（跨帧保留）——
        private Type? _selectedType;
        private string _nameBuffer = string.Empty;
        private ulong _bitsBuffer;

        /// <summary>正在编辑的预设名（null = 新建）。改名时用它删掉旧名那条。</summary>
        private string? _editingOriginal;

        public EnumOptionsPanel(EditorApp app)
        {
            _app = app;
        }

        public void Draw()
        {
            bool open = _app.Flags.ShowEnumOptions;

            // 宽度固定便于阅读；高度自适应内容。
            // ★ 自检时强制浮动 + 固定位置：否则它可能被停靠成「视口」的标签页，
            //   而视口在自检里<b>每帧</b>抢焦点（见 ViewportPanel.Draw），面板抢不回来
            //   ⇒ 第 30 帧截到的是视口那一页，看不到面板内容。同一个 dock 节点只能选一个标签，两者不可兼得。
            //   正常运行不做任何干预：交给 ImGui 自由停靠，位置由用户拖动并写进工程 imgui.ini。
            var size = new System.Numerics.Vector2(440f, 0f);
            if (_app.IsSelfCheck)
            {
                // 自检没有真实鼠标：把指针挪出屏幕，否则它可能"停"在某一行上触发 hover/active
                // 的渲染分支，截帧里就会看到莫名其妙的高亮块（实测踩过）。
                ImGuiNET.ImGui.GetIO().MousePos = new System.Numerics.Vector2(-1f, -1f);
                ImGuiNET.ImGui.SetNextWindowDockID(0, ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowPos(new System.Numerics.Vector2(12f, 40f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowSize(size, ImGuiCond.Always);
            }
            else
            {
                ImGuiNET.ImGui.SetNextWindowSize(size, ImGuiCond.FirstUseEver);
            }

            if (!ImGuiNET.ImGui.Begin("自定义枚举", ref open))
            {
                if (!open) _app.Flags.ShowEnumOptions = false;
                ImGuiNET.ImGui.End();
                return;
            }

            try
            {
                var types = CollectFlagEnumTypes();
                if (types.Count == 0)
                {
                    ImGuiNET.ImGui.TextDisabled("（当前工程没有可编辑的 [Flags] 枚举）");
                    ImGuiNET.ImGui.Spacing();
                    ImGuiNET.ImGui.TextDisabled("枚举类型来自「组件上标注 [SceneProperty] 的属性」；");
                    ImGuiNET.ImGui.TextDisabled("先给场景节点添加带位掩码枚举属性的组件，这里就会出现对应类型。");
                    return;
                }

                // 选中类型失效（换工程/枚举类型消失）时重挑：优先落到<b>已有预设</b>的类型，
                // 这样打开面板立刻能看到自己定义过的东西，而不是字典序第一个无关枚举。
                if (_selectedType == null || !types.Contains(_selectedType))
                {
                    _selectedType = types.FirstOrDefault(t => ScenePropertyFlags.GetCustomOptions(t).Count > 0)
                                    ?? types[0];
                    ResetForm();
                }

                DrawTypeSelector(types);
                ImGuiNET.ImGui.Spacing();

                var options = ScenePropertyFlags.GetCustomOptions(_selectedType);
                DrawExistingList(options);

                ImGuiNET.ImGui.Spacing();
                ImGuiNET.ImGui.Separator();
                DrawForm(options);
            }
            finally
            {
                // 异常安全：无论正文是否抛异常都配对 End（防止 cimgui "Missing End()" 断言崩溃）
                ImGuiNET.ImGui.End();
                if (!open) _app.Flags.ShowEnumOptions = false;
            }
        }

        /// <summary>可编辑的 [Flags] 枚举类型：注册表组件属性用到的 + 已有预设提到的。</summary>
        private List<Type> CollectFlagEnumTypes()
        {
            var seen = new HashSet<Type>();
            var list = new List<Type>();

            void TryAdd(Type? type)
            {
                if (type == null || !ScenePropertyFlags.IsFlagsEnum(type)) return;
                if (seen.Add(type)) list.Add(type);
            }

            foreach (var (_, componentType) in _app.Registry.Enumerate())
            {
                foreach (var info in ScenePropertyReflection.GetProperties(componentType))
                    TryAdd(Nullable.GetUnderlyingType(info.PropertyType) ?? info.PropertyType);
            }

            // 已有预设的类型即使暂时没被组件引用，也要留在下拉里（否则预设会从面板上"消失"）
            foreach (var type in ScenePropertyFlags.AllCustomOptions.Keys) TryAdd(type);

            return list.OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        }

        private void DrawTypeSelector(List<Type> types)
        {
            var names = types.Select(t => t.FullName ?? t.Name).ToArray();
            int selected = types.IndexOf(_selectedType!);
            if (selected < 0) selected = 0;

            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo("枚举类型", ref selected, names, names.Length))
            {
                _selectedType = types[selected];
                ResetForm();   // 换类型 → 表单里的位掩码不再适用
            }
        }

        private void DrawExistingList(IReadOnlyList<ScenePropertyFlags.CustomOption> options)
        {
            ImGuiNET.ImGui.TextDisabled($"已有预设（{options.Count}） — 点击一行即可载入到下方表单");
            ImGuiNET.ImGui.Separator();
            if (options.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("（暂无 — 在下方新建）");
                return;
            }

            // 「删除」按钮的宽度，用来把整行 Selectable 的右侧让出来
            float deleteWidth = ImGuiNET.ImGui.CalcTextSize("删除").X +
                                ImGuiNET.ImGui.GetStyle().FramePadding.X * 2f;

            foreach (var option in options)
            {
                ImGuiNET.ImGui.PushID(option.Name);

                // ★ 整行可点 = 一键载入到表单；正在编辑的那条高亮，明确"表单里现在是哪一条"
                bool editing = string.Equals(_editingOriginal, option.Name, StringComparison.Ordinal);
                string rowLabel = $"{option.Name}  ·  {DescribeBits(option.Bits)}";
                // 用<b>显式正宽度</b>而非负数（负数语义依赖 ImGui 的边界处理，实测在自检环境里
                // 会算出异常宽度而把整行画废）；下限 80px 保证极端窄面板下仍可见。
                float rowWidth = MathF.Max(80f,
                    ImGuiNET.ImGui.GetContentRegionAvail().X - deleteWidth - 8f);
                if (ImGuiNET.ImGui.Selectable(rowLabel, editing, ImGuiSelectableFlags.None,
                        new System.Numerics.Vector2(rowWidth, 0f)))
                    LoadIntoForm(option);

                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("删除"))
                {
                    ScenePropertyFlags.UnregisterCustomOption(_selectedType!, option.Name);
                    DebugLog.Info($"[自定义枚举] 已删除预设「{option.Name}」");
                    if (editing) ResetForm();   // 正在编辑的那条被删了 → 退回"新建"态
                    SyncToProject();
                }

                ImGuiNET.ImGui.PopID();
            }
        }

        /// <summary>
        /// 把预设载入表单进入编辑态：名称回填 + 位勾选回填。
        /// 保存时若改了名，会先移除旧名那条（见 <see cref="DrawForm"/>），所以「载入 → 改名 → 保存」等价于重命名。
        /// </summary>
        private void LoadIntoForm(ScenePropertyFlags.CustomOption option)
        {
            _editingOriginal = option.Name;
            _nameBuffer = option.Name;
            _bitsBuffer = option.Bits;
        }

        private void DrawForm(IReadOnlyList<ScenePropertyFlags.CustomOption> options)
        {
            ImGuiNET.ImGui.TextDisabled(_editingOriginal == null ? "新建预设" : $"编辑预设「{_editingOriginal}」");
            ImGuiNET.ImGui.Spacing();

            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            ImGuiNET.ImGui.InputText("预设名称", ref _nameBuffer, 64);

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.TextDisabled("组合成员（勾选要包含的位）");

            var flagOptions = ScenePropertyFlags.EnumerateFlags(_selectedType!);
            if (flagOptions.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("（该枚举没有可勾选的位）");
            }
            else
            {
                // 限高滚动：16 层这类长列表会把面板撑到满屏，把「当前组合」「添加预设」挤出视野。
                float listHeight = MathF.Min(
                    flagOptions.Count * ImGuiNET.ImGui.GetFrameHeightWithSpacing() + 6f, 200f);
                ImGuiNET.ImGui.BeginChild("##enum_flag_members",
                    new System.Numerics.Vector2(0f, listHeight));
                foreach (var flag in flagOptions)
                {
                    bool on = (_bitsBuffer & flag.Bits) == flag.Bits;
                    // 位掩码一并显示：定义组合时能看清具体是哪一位
                    // （名字会因「同值别名」而变，位不会 —— CollisionCategory 的值 2 显示成 Ground 而非 Category2）。
                    if (ImGuiNET.ImGui.Checkbox($"{flag.Name}  0x{flag.Bits:X4}##{flag.Bits:X}", ref on))
                        _bitsBuffer = on ? (_bitsBuffer | flag.Bits) : (_bitsBuffer & ~flag.Bits);
                }
                ImGuiNET.ImGui.EndChild();
            }

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.TextDisabled($"当前组合：{DescribeBits(_bitsBuffer)}");

            string name = _nameBuffer.Trim();
            bool nameEmpty = name.Length == 0;
            // 新建时撞上已有名字 = 重写（用户可从列表的「编辑」进入同一语义，这里给出显式提示）
            bool overwriting = _editingOriginal == null && !nameEmpty &&
                options.Any(o => string.Equals(o.Name, name, StringComparison.Ordinal));
            if (overwriting)
            {
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.7f, 0.3f, 1f),
                    "同名预设已存在 — 保存将重写它");
            }

            ImGuiNET.ImGui.Spacing();
            if (nameEmpty) ImGuiNET.ImGui.BeginDisabled();
            if (ImGuiNET.ImGui.Button(_editingOriginal == null ? "添加预设" : "保存修改"))
            {
                // 改名：先移除旧名那条，再以新名注册（否则会留下两条）
                if (_editingOriginal != null && !string.Equals(_editingOriginal, name, StringComparison.Ordinal))
                    ScenePropertyFlags.UnregisterCustomOption(_selectedType!, _editingOriginal);

                ScenePropertyFlags.RegisterCustomOption(_selectedType!, name, _bitsBuffer);
                DebugLog.Info($"[自定义枚举] 已保存预设「{name}」= {DescribeBits(_bitsBuffer)}");
                SyncToProject();
                ResetForm();
            }
            if (nameEmpty) ImGuiNET.ImGui.EndDisabled();

            ImGuiNET.ImGui.SameLine();
            // 总是可用：载入某条预设后想回到「新建」态就靠它
            if (ImGuiNET.ImGui.Button(_editingOriginal == null ? "清空表单" : "取消编辑"))
                ResetForm();

            ImGuiNET.ImGui.Spacing();
            ImGuiNET.ImGui.TextDisabled("点击上方任一行可把该预设载入表单（改名后保存 = 重命名）。");
            ImGuiNET.ImGui.TextDisabled("预设会出现在检查器该类型属性的多选列表里，点击即设为该组合。");
            ImGuiNET.ImGui.TextDisabled("定义随工程保存（.smgproj），换工程/重启后自动还原。");
        }

        /// <summary>位掩码 → 显示文本（与检查器预览同源，走 <see cref="ScenePropertyFlags.DescribeFlags"/>）。</summary>
        private string DescribeBits(ulong bits)
            => ScenePropertyFlags.DescribeFlags(ScenePropertyFlags.FromBits(bits, _selectedType!), _selectedType!);

        private void ResetForm()
        {
            _nameBuffer = string.Empty;
            _bitsBuffer = 0UL;
            _editingOriginal = null;
        }

        private void SyncToProject() => _app.SyncCustomEnumOptionsToProject(save: true);
    }
}
