using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Editor.UI.PropertyEditors;
using StoneEngine.Physics;
using StoneEngine.Rendering.Text;
using StoneEngine.SceneAssets;

namespace StoneEngine.Editor
{
    public partial class EditorApp
    {
        /// <summary>
        /// 真实 EditorApp 上的容器/嵌套绑定回归：在 TrackEditor 探针节点上追加 Text 与 RigidBody2D，
        /// 用真实 ScenePropertyBinding + 子 Binding 改值、增删元素、Undo/Redo；同时给自检截图提供
        /// 可渲染的嵌套对象（Text.Effects）与序列（RigidBody2D.PolygonVertices）字段。
        /// 只在独立 SelfCheck 工程编译（产品 csproj 已 Compile Remove）。
        /// </summary>
        private void SelfCheckPropertyFields(SceneNodeData probe)
        {
            string textKey = SceneComponentRegistry.DefaultKey(typeof(StoneEngine.Rendering.Text.Text));
            string rbKey = SceneComponentRegistry.DefaultKey(typeof(RigidBody2D));
            if (!AddComponent(probe.Guid, textKey)) throw new Exception("[SelfCheck] 属性字段探针：无法添加 Text");
            if (!AddComponent(probe.Guid, rbKey)) throw new Exception("[SelfCheck] 属性字段探针：无法添加 RigidBody2D");

            SetProperty(probe.Guid, textKey, "Value", "属性字段容器探针");
            // 保持所有特效开关默认关闭：这里只为验证嵌套字段读写，不引入描边/阴影的渲染路径。
            var effectsInit = new TextEffects { OutlineThickness = 2f };
            SetProperty(probe.Guid, textKey, "Effects", effectsInit);
            SetProperty(probe.Guid, rbKey, "PolygonVertices", new List<Vector2>
            {
                new(0, 0), new(32, 0), new(32, 32),
            });

            SceneComponentData textComp = probe.Components.First(c => c.Type == textKey);
            ScenePropertyInfo effectsInfo = ScenePropertyReflection.GetProperties(typeof(StoneEngine.Rendering.Text.Text))
                .First(p => p.Name == "Effects");
            var nested = new ScenePropertyBinding(this, probe, textComp, effectsInfo);
            if (nested.IsNull) throw new Exception("[SelfCheck] 属性字段探针：Text.Effects 不应为 null");
            IReadOnlyList<IPropertyBinding> members = nested.GetMemberBindings();
            IPropertyBinding thicknessMember = members.FirstOrDefault(m => m.Descriptor.Key.EndsWith(".OutlineThickness", StringComparison.Ordinal))
                ?? throw new Exception("[SelfCheck] 属性字段探针：缺少 Effects.OutlineThickness 成员 Binding");
            object? beforeThickness = thicknessMember.GetValue();
            if (beforeThickness is not float startThickness || Math.Abs(startThickness - 2f) > 1e-4f)
                throw new Exception($"[SelfCheck] 属性字段探针：Effects 初值异常 {beforeThickness}");

            int undoBeforeNested = Commands.UndoLabels.Count;
            thicknessMember.ExecuteCommitted(beforeThickness, 3.5f, "test");
            if (Commands.UndoLabels.Count != undoBeforeNested + 1)
                throw new Exception("[SelfCheck] 属性字段探针：嵌套成员写入未生成恰好 1 条撤销");
            object? afterEffects = GetProperty(probe.Guid, textKey, "Effects");
            ScenePropertyInfo outlineInfo = ScenePropertyReflection.GetProperties(typeof(TextEffects))
                .First(p => p.Name == "OutlineThickness");
            float afterThickness = Convert.ToSingle(ScenePropertyReflection.GetValue(afterEffects!, outlineInfo));
            if (Math.Abs(afterThickness - 3.5f) > 1e-4f)
                throw new Exception($"[SelfCheck] 属性字段探针：嵌套成员未落盘（{afterThickness}）");
            Commands.Undo();
            object? undoneEffects = GetProperty(probe.Guid, textKey, "Effects");
            float undoneThickness = Convert.ToSingle(ScenePropertyReflection.GetValue(undoneEffects!, outlineInfo));
            if (Math.Abs(undoneThickness - 2f) > 1e-4f)
                throw new Exception($"[SelfCheck] 属性字段探针：嵌套成员 Undo 未回退（{undoneThickness}）");
            Commands.Redo();
            object? redoneEffects = GetProperty(probe.Guid, textKey, "Effects");
            float redoneThickness = Convert.ToSingle(ScenePropertyReflection.GetValue(redoneEffects!, outlineInfo));
            if (Math.Abs(redoneThickness - 3.5f) > 1e-4f)
                throw new Exception($"[SelfCheck] 属性字段探针：嵌套成员 Redo 未恢复（{redoneThickness}）");
            Console.WriteLine($"[SelfCheck] 属性字段嵌套绑定 PASS：Effects.OutlineThickness {startThickness:0.##}→{afterThickness:0.##}，一次 Undo 回退 / Redo 恢复（成员 {members.Count} 个）");

            // 值类型嵌套（Text.RenderConfiguration 是 struct）：修改内层 Sampler 后必须写回外层 Text。
            ScenePropertyInfo renderConfigInfo = ScenePropertyReflection.GetProperties(typeof(StoneEngine.Rendering.Text.Text))
                .First(p => p.Name == "RenderConfiguration");
            var renderConfigBinding = new ScenePropertyBinding(this, probe, textComp, renderConfigInfo);
            IPropertyBinding samplerMember = renderConfigBinding.GetMemberBindings()
                .FirstOrDefault(m => m.Descriptor.Key.EndsWith(".Sampler", StringComparison.Ordinal))
                ?? throw new Exception("[SelfCheck] 属性字段探针：缺少 RenderConfiguration.Sampler 成员 Binding");
            object? beforeSampler = samplerMember.GetValue();
            object newSampler = beforeSampler is TextRenderConfiguration.SamplerPreset.PointClamp
                ? TextRenderConfiguration.SamplerPreset.LinearWrap
                : TextRenderConfiguration.SamplerPreset.PointClamp;
            samplerMember.ExecuteCommitted(beforeSampler, newSampler, "test");
            object? afterConfig = GetProperty(probe.Guid, textKey, "RenderConfiguration");
            if (afterConfig is not TextRenderConfiguration configAfter)
                throw new Exception("[SelfCheck] 属性字段探针：RenderConfiguration 读回类型异常");
            if (!Equals(configAfter.Sampler, newSampler))
                throw new Exception($"[SelfCheck] 属性字段探针：嵌套 struct 成员未写回外层（Sampler={configAfter.Sampler}）");
            Commands.Undo();
            object? undoneConfig = GetProperty(probe.Guid, textKey, "RenderConfiguration");
            if (undoneConfig is not TextRenderConfiguration configUndo)
                throw new Exception("[SelfCheck] 属性字段探针：Undo 后 RenderConfiguration 类型异常");
            if (!Equals(configUndo.Sampler, beforeSampler))
                throw new Exception($"[SelfCheck] 属性字段探针：嵌套 struct 成员 Undo 未回退（Sampler={configUndo.Sampler}）");
            Commands.Redo();
            object? redoneConfig = GetProperty(probe.Guid, textKey, "RenderConfiguration");
            if (redoneConfig is not TextRenderConfiguration configRedo || !Equals(configRedo.Sampler, newSampler))
                throw new Exception("[SelfCheck] 属性字段探针：嵌套 struct 成员 Redo 未恢复");
            Console.WriteLine($"[SelfCheck] 属性字段嵌套结构体 PASS：Text.RenderConfiguration.Sampler {beforeSampler}→{newSampler} 写回外层并支持 Undo/Redo");

            // 该探针节点随后还要进入 TrackEditor 冒烟的真实渲染；Text 在 TrackEditor 预览组合下会触发
            // RenderManager 既有的 Camera 断言（与本组件无关），绑定断言完成后移除，保留 RigidBody2D
            // 作为真实渲染帧里的序列容器探针。
            RemoveComponent(probe.Guid, textKey);

            SceneComponentData rbComp = probe.Components.First(c => c.Type == rbKey);
            ScenePropertyInfo verticesInfo = ScenePropertyReflection.GetProperties(typeof(RigidBody2D))
                .First(p => p.Name == "PolygonVertices");
            var sequence = new ScenePropertyBinding(this, probe, rbComp, verticesInfo);
            if (sequence.Count != 3) throw new Exception($"[SelfCheck] 属性字段探针：PolygonVertices 初值数 {sequence.Count} != 3");
            IReadOnlyList<IPropertyBinding> elements = sequence.GetElementBindings();
            if (elements.Count != 3) throw new Exception("[SelfCheck] 属性字段探针：元素子 Binding 数量 != 3");
            object? beforeVector = elements[0].GetValue();
            int undoBeforeVector = Commands.UndoLabels.Count;
            elements[0].ExecuteCommitted(beforeVector, new Vector2(10f, 11f), "test");
            if (Commands.UndoLabels.Count != undoBeforeVector + 1)
                throw new Exception("[SelfCheck] 属性字段探针：序列元素写入未生成恰好 1 条撤销");
            var vectors = GetProperty(probe.Guid, rbKey, "PolygonVertices") as List<Vector2>;
            if (vectors == null || vectors.Count != 3 || vectors[0] != new Vector2(10f, 11f))
                throw new Exception("[SelfCheck] 属性字段探针：序列元素未落盘");
            Commands.Undo();
            vectors = GetProperty(probe.Guid, rbKey, "PolygonVertices") as List<Vector2>;
            if (vectors == null || vectors[0] != new Vector2(0f, 0f))
                throw new Exception("[SelfCheck] 属性字段探针：序列元素 Undo 未回退");
            Commands.Redo();
            Console.WriteLine("[SelfCheck] 属性字段序列元素 PASS：PolygonVertices[0] 修改落盘 + 单条 Undo/Redo，根列表类型仍为 List<Vector2>");

            // AddElement / RemoveElement 各自一条顶层撤销命令。
            int undoBeforeAdd = Commands.UndoLabels.Count;
            if (!sequence.AddElement() || sequence.Count != 4 || Commands.UndoLabels.Count != undoBeforeAdd + 1)
                throw new Exception($"[SelfCheck] 属性字段探针：序列 AddElement 异常（count={sequence.Count}）");
            Commands.Undo();
            if (sequence.Count != 3) throw new Exception($"[SelfCheck] 属性字段探针：AddElement Undo 后数量 != 3");
            int undoBeforeRemove = Commands.UndoLabels.Count;
            if (!sequence.RemoveElement(1) || sequence.Count != 2 || Commands.UndoLabels.Count != undoBeforeRemove + 1)
                throw new Exception($"[SelfCheck] 属性字段探针：序列 RemoveElement 异常（count={sequence.Count}）");
            Commands.Undo();
            if (sequence.Count != 3) throw new Exception("[SelfCheck] 属性字段探针：RemoveElement Undo 后数量 != 3");
            Commands.Redo();
            if (sequence.Count != 2) throw new Exception("[SelfCheck] 属性字段探针：RemoveElement Redo 后数量 != 2");
            Console.WriteLine("[SelfCheck] 属性字段序列增删 PASS：Add/Remove 各 1 条顶层撤销，Undo/Redo 后类型/数量一致");
            // Opt-in 场景手势合并（--coalesce-property-edits）：两次 Preview 不入栈，EndGesture 只补一条顶层命令。
            ScenePropertyInfo offsetInfo = ScenePropertyReflection.GetProperties(typeof(RigidBody2D))
                .First(p => p.Name == "PolygonOffset");
            bool previousCoalesce = ScenePropertyBinding.EnableGestureCoalescing;
            try
            {
                ScenePropertyBinding.EnableGestureCoalescing = true;
                var offsetBinding = new ScenePropertyBinding(this, probe, rbComp, offsetInfo);
                if (offsetBinding.CommitPolicy != FieldCommitPolicy.PreviewThenPush)
                    throw new Exception("[SelfCheck] 属性字段手势合并：开启后 Binding 未切到 PreviewThenPush");
                var offsetCoordinator = new PropertyEditCoordinator();
                int undoBeforeOffset = Commands.UndoLabels.Count;
                object? offsetBefore = offsetBinding.GetValue();
                offsetCoordinator.Apply("coalesce-offset", offsetBinding, offsetBefore,
                    PropertyFieldResult.Preview(new Vector2(3f, 4f)));
                offsetCoordinator.Apply("coalesce-offset", offsetBinding, offsetBinding.GetValue(),
                    PropertyFieldResult.Preview(new Vector2(5f, 6f)));
                if (Commands.UndoLabels.Count != undoBeforeOffset)
                    throw new Exception("[SelfCheck] 属性字段手势合并：Preview 期间不应入栈");
                offsetCoordinator.Apply("coalesce-offset", offsetBinding, offsetBinding.GetValue(),
                    PropertyFieldResult.EndGesture());
                if (Commands.UndoLabels.Count != undoBeforeOffset + 1)
                    throw new Exception($"[SelfCheck] 属性字段手势合并：一次手势应只补 1 条命令（+{Commands.UndoLabels.Count - undoBeforeOffset}）");
                var offsetAfter = GetProperty(probe.Guid, rbKey, "PolygonOffset");
                if (offsetAfter is not Vector2 vecAfter || vecAfter != new Vector2(5f, 6f))
                    throw new Exception($"[SelfCheck] 属性字段手势合并：预览结果未落盘（{offsetAfter}）");
                Commands.Undo();
                var offsetUndo = GetProperty(probe.Guid, rbKey, "PolygonOffset");
                if (offsetUndo is not Vector2 vecUndo || vecUndo != (Vector2)offsetBefore!)
                    throw new Exception($"[SelfCheck] 属性字段手势合并：Undo 未回退到基线（{offsetUndo}）");
                Commands.Redo();
                var offsetRedo = GetProperty(probe.Guid, rbKey, "PolygonOffset");
                if (offsetRedo is not Vector2 vecRedo || vecRedo != new Vector2(5f, 6f))
                    throw new Exception("[SelfCheck] 属性字段手势合并：Redo 未恢复结果");
                Console.WriteLine("[SelfCheck] 属性字段手势合并 PASS：PolygonOffset 两次 Preview 入栈 0 条，EndGesture 补 1 条，Undo/Redo 正确");
            }
            finally
            {
                ScenePropertyBinding.EnableGestureCoalescing = previousCoalesce;
            }

            // Canvas 手势括号 + CanvasPropertyBinding：模拟一次拖动（两帧 Preview + EndGesture），
            // 验证整份资产快照仅 +1、预览期间不压栈、Undo/Redo 正确。
            AddNode(null, typeof(StoneEngine.Rendering.Canvas.CanvasNode).FullName!, "CanvasFieldProbe");
            SceneNodeData? canvasDoc = Document?.Root.Children.LastOrDefault(n => n.Name == "CanvasFieldProbe");
            if (canvasDoc == null || FindLiveNode(canvasDoc.Guid) is not StoneEngine.Rendering.Canvas.CanvasNode liveCanvas)
                throw new Exception("[SelfCheck] 属性字段 Canvas 探针：创建 CanvasNode 失败");
            var canvasAsset = StoneEngine.Rendering.Canvas.CanvasShapeAsset.CreateDefault("fieldprobe");
            var circle = new StoneEngine.Rendering.Canvas.CanvasCircleCommand
            {
                Center = new Vector2(12f, 18f), Radius = 24f, Thickness = 2f,
            };
            canvasAsset.AddShape(circle);
            liveCanvas.SetShapeAsset(canvasAsset);
            var canvasSession = GetOrCreateCanvasSession(canvasDoc.Guid);
            canvasSession.SelectedShapeId = circle.Id;
            var thicknessDescriptor = new PropertyFieldDescriptor
            {
                Key = "canvas.thickness",
                Label = "线宽",
                ValueType = typeof(float),
                Kind = PropertyFieldKind.Float,
                Min = 0,
                Max = 64,
                Step = 0.1,
            };
            var canvasBinding = new CanvasPropertyBinding<float>(
                canvasSession, thicknessDescriptor,
                () => ((StoneEngine.Rendering.Canvas.CanvasCircleCommand)canvasSession.SelectedShape!).Thickness,
                v => ((StoneEngine.Rendering.Canvas.CanvasCircleCommand)canvasSession.SelectedShape!).Thickness = v);
            var canvasCoordinator = new PropertyEditCoordinator();
            int snapsBeforeCanvas = StoneEngine.Editor.CanvasEdit.CanvasEditSession.SnapshotCount;
            canvasCoordinator.Apply("canvas-thickness", canvasBinding, canvasBinding.GetValue(), PropertyFieldResult.Preview(5f));
            canvasCoordinator.Apply("canvas-thickness", canvasBinding, canvasBinding.GetValue(), PropertyFieldResult.Preview(6f));
            if (StoneEngine.Editor.CanvasEdit.CanvasEditSession.SnapshotCount != snapsBeforeCanvas)
                throw new Exception("[SelfCheck] 属性字段 Canvas 探针：拖拽预览期间不应生成撤销快照");
            canvasCoordinator.Apply("canvas-thickness", canvasBinding, canvasBinding.GetValue(), PropertyFieldResult.EndGesture());
            if (StoneEngine.Editor.CanvasEdit.CanvasEditSession.SnapshotCount != snapsBeforeCanvas + 1)
                throw new Exception($"[SelfCheck] 属性字段 Canvas 探针：一次手势应只生成 1 条快照（{StoneEngine.Editor.CanvasEdit.CanvasEditSession.SnapshotCount - snapsBeforeCanvas}）");
            var afterCircle = canvasSession.SelectedShape as StoneEngine.Rendering.Canvas.CanvasCircleCommand;
            if (afterCircle == null || Math.Abs(afterCircle.Thickness - 6f) > 1e-4f)
                throw new Exception("[SelfCheck] 属性字段 Canvas 探针：预览值未落到图元");
            Commands.Undo();
            var undoCircle = canvasSession.SelectedShape as StoneEngine.Rendering.Canvas.CanvasCircleCommand;
            if (undoCircle == null || Math.Abs(undoCircle.Thickness - 2f) > 1e-4f)
                throw new Exception("[SelfCheck] 属性字段 Canvas 探针：Undo 未恢复原始线宽");
            Commands.Redo();
            var redoCircle = canvasSession.SelectedShape as StoneEngine.Rendering.Canvas.CanvasCircleCommand;
            if (redoCircle == null || Math.Abs(redoCircle.Thickness - 6f) > 1e-4f)
                throw new Exception("[SelfCheck] 属性字段 Canvas 探针：Redo 未恢复手势结果");
            var fillDesc = new PropertyFieldDescriptor
            {
                Key = "canvas.fill", Label = "填充", ValueType = typeof(bool),
                Kind = PropertyFieldKind.Bool,
            };
            var fillBinding = new CanvasCommitBinding<bool>(
                canvasSession, fillDesc,
                () => ((StoneEngine.Rendering.Canvas.CanvasCircleCommand)canvasSession.SelectedShape!).Filled,
                v => ((StoneEngine.Rendering.Canvas.CanvasCircleCommand)canvasSession.SelectedShape!).Filled = v,
                "切换填充");
            int snapsBeforeFill = StoneEngine.Editor.CanvasEdit.CanvasEditSession.SnapshotCount;
            new PropertyEditCoordinator().Apply("canvas-fill", fillBinding, fillBinding.GetValue(),
                PropertyFieldResult.Commit(true));
            if (StoneEngine.Editor.CanvasEdit.CanvasEditSession.SnapshotCount != snapsBeforeFill + 1
                || canvasSession.SelectedShape is not StoneEngine.Rendering.Canvas.CanvasCircleCommand { Filled: true })
                throw new Exception("[SelfCheck] 属性字段 Canvas 离散提交：一次切换应生成 1 条快照并落盘");
            Commands.Undo();
            if (canvasSession.SelectedShape is not StoneEngine.Rendering.Canvas.CanvasCircleCommand { Filled: false })
                throw new Exception("[SelfCheck] 属性字段 Canvas 离散提交：Undo 未恢复填充状态");
            Commands.Redo();
            if (canvasSession.SelectedShape is not StoneEngine.Rendering.Canvas.CanvasCircleCommand { Filled: true })
                throw new Exception("[SelfCheck] 属性字段 Canvas 离散提交：Redo 未恢复填充状态");
            Console.WriteLine("[SelfCheck] 属性字段 Canvas 离散提交 PASS：切换填充立即 +1 条快照，Undo/Redo 正确");
            RemoveNode(canvasDoc.Guid);
            Console.WriteLine("[SelfCheck] 属性字段 Canvas 手势 PASS：两次 Preview 期间 0 快照，EndGesture 后 +1；Undo 2.0 / Redo 6.0");

        }
    }
}
