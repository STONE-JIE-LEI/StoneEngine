using System;
using System.Linq;
using ImGuiNET;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 「添加节点」对话框 —— ImGui 模态，<b>不阻塞主循环</b>
    /// （ImGui 的 modal 只锁 ImGui 内部输入，引擎的 Update/Draw 照常跑）。
    /// <para>
    /// 询问两件事：<b>节点类型</b>（引擎当前提供的可创建 <c>Node</c> 派生类，如
    /// <c>Node</c>（普通节点）/ <c>TileMap</c>）与<b>节点名</b>，
    /// 再经 <see cref="EditorApp.AddNode(Guid?, string?, string?)"/> 落到文档。
    /// </para>
    /// <para>
    /// 候选列表与装载器<b>同源</b>（<c>SceneBuilder.EnumerateNodeTypes</c> / <c>ResolveNodeType</c>）——
    /// 不会出现"对话框里能选、装载时却回退成普通 Node"。
    /// </para>
    /// </summary>
    internal static class NodeCreateDialog
    {
        private const string WindowTitle = "添加节点";
        private static System.Numerics.Vector2? s_selfCheckNameInputCenter;
        private static bool s_selfCheckNameInputActive;

        /// <summary>[自检/取证] 最近一帧名称输入框中心与激活状态；用于验证聚焦后不会立刻失焦。</summary>
        internal static bool TryGetSelfCheckNameInputState(out System.Numerics.Vector2 center, out bool active)
        {
            center = s_selfCheckNameInputCenter ?? default;
            active = s_selfCheckNameInputActive;
            return s_selfCheckNameInputCenter.HasValue;
        }

        /// <summary>请求打开对话框（由层级面板的「添加子节点」入口调用；行内只置请求，见尾部注释）。</summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="parentGuid">父节点 Guid（null = 根节点）。</param>
        /// <param name="parentLabel">父节点显示名（对话框里告知"加到哪"）。</param>
        public static void Request(EditorApp app, Guid? parentGuid, string? parentLabel)
        {
            app.PendingAddNodeParent = parentGuid;
            app.PendingAddNodeParentLabel = string.IsNullOrEmpty(parentLabel) ? "Root" : parentLabel;
            app.AddNodeNameBuffer = string.Empty;
            app.AddNodeTypeIndex = IndexOfPlainNode(app);
            app.ShowAddNodeDialog = true;
        }

        /// <summary>对话框绘制。由 <c>EditorUi</c> 在 Draw 末尾调用一次（普通窗口，非模态）。</summary>
        public static void Draw(EditorApp app)
        {
            s_selfCheckNameInputCenter = null;
            s_selfCheckNameInputActive = false;
            if (!app.ShowAddNodeDialog) return;

            // 普通窗口：不锁 ImGui 输入 —— 开着它照样能操作层级面板/检查器/视口。
            // ★ AlwaysAutoResize 在自检期要去掉：它的**首帧宽度是退化值（~16px）**，
            //   该帧窗口只有 16×40（截图会拍到"空窗"）；而这里换行文本还会把它算成一根竖条。
            //   自检期改成固定尺寸（与「生成碰撞体」对话框同一处理），便于截帧核对排版。
            var flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse;
            if (app.IsSelfCheck)
            {
                // 固定位置 + 固定尺寸 + 置顶：否则位置取自 imgui.ini 的历史值（可能落在屏幕外），
                // 且会被同区域的停靠面板盖住。摆在层级面板右侧、避开"视口中心区非黑"的采样矩形。
                ImGuiNET.ImGui.SetNextWindowDockID(0, ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowPos(new System.Numerics.Vector2(336f, 108f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(400f, 250f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowFocus();
            }
            else
            {
                flags |= ImGuiWindowFlags.AlwaysAutoResize;
            }

            bool open = true;
            if (!ImGuiNET.ImGui.Begin(WindowTitle, ref open, flags))
            {
                ImGuiNET.ImGui.End();          // 折叠时 Begin 返回 false，仍需配对 End
                if (!open) app.ShowAddNodeDialog = false;
                return;
            }

            try
            {
                var types = app.NodeTypes;
                ImGuiNET.ImGui.TextDisabled($"添加到：{app.PendingAddNodeParentLabel}");
                ImGuiNET.ImGui.Separator();

                if (types.Count == 0)
                {
                    ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.9f, 0.55f, 0.35f, 1f),
                        "（引擎未提供可创建的节点类型 —— 程序集尚未加载？）");
                    return;
                }

                int sel = Math.Clamp(app.AddNodeTypeIndex, 0, types.Count - 1);

                // —— 节点类型（引擎当前提供的 Node 派生类）——
                ImGuiNET.ImGui.TextUnformatted("节点类型");
                var labels = types.Select(NodeTypeLabel).ToArray();
                ImGuiNET.ImGui.SetNextItemWidth(340f);
                if (ImGuiNET.ImGui.Combo("##add_node_type", ref sel, labels, labels.Length))
                    app.AddNodeTypeIndex = sel;
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip(types[sel].FullName ?? types[sel].Name);

                // —— 该类型会自动携带的必备组件（判据 = [RequiredComponent(TargetNodeType=…)]，不硬编码）——
                var requiredKeys = app.RequiredComponentKeysForNodeType(types[sel]);
                if (requiredKeys.Count > 0)
                {
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.62f, 0.80f, 0.62f, 1f));
                    // ★ 这里**不能**用 TextWrapped：本窗口是 AlwaysAutoResize，首帧宽度是退化值（~16px），
                    //   换行会把这行中文折成几十行 ⇒ 自动尺寸算出 800+ 高度，窗口变成一根竖条（实测）。
                    //   单行文本（TextUnformatted）则让窗口按最宽项自动定宽。
                    ImGuiNET.ImGui.TextUnformatted("自动附带：" + string.Join("、", requiredKeys.Select(ShortName))
                                                   + "（必备组件，不可删除）");
                    ImGuiNET.ImGui.PopStyleColor();
                }

                // —— 名称（留空 → 用类型短名）——
                ImGuiNET.ImGui.TextUnformatted("名称");
                ImGuiNET.ImGui.SetNextItemWidth(340f);
                bool submit = ImGuiNET.ImGui.InputTextWithHint("##add_node_name", types[sel].Name,
                    ref app.AddNodeNameBuffer, 128, ImGuiInputTextFlags.EnterReturnsTrue);
                {
                    System.Numerics.Vector2 mn = ImGuiNET.ImGui.GetItemRectMin();
                    System.Numerics.Vector2 mx = ImGuiNET.ImGui.GetItemRectMax();
                    s_selfCheckNameInputCenter = (mn + mx) * 0.5f;
                    s_selfCheckNameInputActive = ImGuiNET.ImGui.IsItemActive();
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip("留空则用节点类型名（普通节点为 Node）");

                ImGuiNET.ImGui.Spacing();
                if (ImGuiNET.ImGui.Button("创建") || submit)
                {
                    app.AddNode(app.PendingAddNodeParent, types[sel].FullName, app.AddNodeNameBuffer);
                    app.ShowAddNodeDialog = false;
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("取消")) app.ShowAddNodeDialog = false;
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) app.ShowAddNodeDialog = false;   // × 关闭 → 同步开关
            }
        }

        /// <summary>默认选中普通节点（列表里第一个 Node 类型）——用户最常加的。</summary>
        private static int IndexOfPlainNode(EditorApp app)
        {
            var types = app.NodeTypes;
            for (int i = 0; i < types.Count; i++)
                if (types[i] == typeof(StoneEngine.Nodes.Node)) return i;
            return 0;
        }

        /// <summary>类型显示名：普通节点/瓦片地图节点特意标注，其余用短名（全名在 tooltip 里）。</summary>
        private static string NodeTypeLabel(Type t)
        {
            if (t == typeof(StoneEngine.Nodes.Node)) return "Node（普通节点）";
            if (t.FullName == TileMapTypeKey) return "TileMap（瓦片地图节点）";
            if (t.FullName == GuiDesktopTypeKey) return "GUIDesktop（GUI 功能节点）";
            return t.Name;
        }

        /// <summary>瓦片地图节点类型全名（与 <c>SceneBuilder.ResolveNodeType</c> 的键同源）。</summary>
        private const string TileMapTypeKey = "StoneEngine.Tilemap.TileMap";
        private const string GuiDesktopTypeKey = "StoneEngine.GUI.GUIDesktop";

        /// <summary>类型键 → 短名（"必备组件"提示行用）。</summary>
        private static string ShortName(string typeKey)
        {
            int dot = typeKey.LastIndexOf('.');
            return dot >= 0 && dot < typeKey.Length - 1 ? typeKey[(dot + 1)..] : typeKey;
        }
    }
}
