using System;
using System.Collections.Generic;
using StoneEngine.Rendering;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 渲染图层字段（custom.renderlayer）：复刻 Inspector 旧 RenderLayer 分支。
    /// 只列出「能接受宿主类型」的图层（当前层保底保留，用于展示错配成因）；
    /// 当前层会过滤本对象时给出橙色警告，并提供一键「修复」到首个可接受图层。
    /// 纯控件：宿主类型与当前值都来自 Context/Descriptor，不反查 EditorApp。
    /// </summary>
    public sealed class RenderLayerField : IPropertyFieldDrawer
    {
        private const string DrawerKey = "custom.renderlayer";
        private const string RenderLayerTypeName = "StoneEngine.Rendering.RenderLayer";

        public RenderLayerField()
        {
            Key = DrawerKey;
        }

        public string Key { get; }

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null
               && descriptor.Kind == PropertyFieldKind.Custom
               && (descriptor.CustomDrawerKey == DrawerKey
                   || descriptor.ValueType?.FullName == RenderLayerTypeName);

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;

            // 只读由 Host/RowChrome 按文本呈现；直接调用本 Drawer 时防御性返回，不改只读值。
            if (descriptor.IsReadOnly) return PropertyFieldResult.Unchanged;

            RenderLayer? current = context.Value as RenderLayer;
            Type? hostType = descriptor.HostComponentType;

            // 旧 Inspector：componentType 为 null 时不过滤；当前层即便会被过滤也保底显示。
            IReadOnlyList<RenderLayer> layers = RenderLayer.SelectableLayersFor(hostType, current);
            if (layers.Count == 0) return PropertyFieldResult.Unchanged;

            string[] labels = new string[layers.Count];
            for (int i = 0; i < layers.Count; i++)
            {
                RenderLayer layer = layers[i];
                labels[i] = hostType != null && !layer.CanAcceptType(hostType)
                    ? $"{layer.Name} ({layer.Order})  [会过滤本对象]"
                    : $"{layer.Name} ({layer.Order})";
            }

            int sel = 0;
            if (current != null)
            {
                for (int i = 0; i < layers.Count; i++)
                {
                    if (layers[i].Name == current.Name) { sel = i; break; }
                }
            }

            RenderLayer? committed = null;
            if (ImGuiNET.ImGui.Combo("##v", ref sel, labels, labels.Length) && sel >= 0 && sel < layers.Count)
                committed = layers[sel];

            // 已错配：当前层会过滤本对象 ⇒ 醒目警告 + 一键修复（没有任何可接受图层时禁用按钮）。
            if (current != null && hostType != null && !current.CanAcceptType(hostType))
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(1f, 0.55f, 0.2f, 1f),
                    "！当前图层会过滤本对象（不会被渲染）");
                ImGuiNET.ImGui.SameLine();

                RenderLayer? fixTarget = null;
                for (int i = 0; i < layers.Count; i++)
                {
                    RenderLayer candidate = layers[i];
                    if (candidate.Name != current.Name && candidate.CanAcceptType(hostType))
                    {
                        fixTarget = candidate;
                        break;
                    }
                }

                if (fixTarget != null)
                {
                    if (ImGuiNET.ImGui.SmallButton("修复"))
                        committed = fixTarget;
                }
                else
                {
                    ImGuiNET.ImGui.BeginDisabled();
                    try
                    {
                        ImGuiNET.ImGui.SmallButton("修复");
                    }
                    finally
                    {
                        ImGuiNET.ImGui.EndDisabled();
                    }
                }
            }

            return committed != null ? PropertyFieldResult.Commit(committed) : PropertyFieldResult.Unchanged;
        }
    }
}
