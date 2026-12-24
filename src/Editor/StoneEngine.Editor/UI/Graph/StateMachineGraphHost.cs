using System;
using System.Collections.Generic;
using System.Numerics;
using StoneEngine.Animation;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>动画状态机图宿主</b>：把 M1 的通用节点图"升级"为状态机编辑器——
    /// 节点 = 状态、连线 = 过渡、参数/条件在侧栏按 schema 编辑。
    /// <para>
    /// 关键设计：<b>图与运行时模型的双向同步是纯函数</b>（<see cref="SyncFromMachine"/> / <see cref="SyncToMachine"/>），
    /// 因此无需打开窗口即可验证（控制台断言）。运行时类型（<see cref="AnimationStateMachine"/>）始终保持干净：
    /// 布局坐标经 <see cref="StateMachineLayout"/> 外挂，编辑器专属标记（如"初始状态"）落在节点载荷里。
    /// </para>
    /// </summary>
    public sealed class StateMachineGraphHost : IGraphHost
    {
        /// <summary>状态节点种类 Id。</summary>
        public const string KindState = "state";

        /// <summary>"任意状态"节点种类 Id（用于 fromAnyState 过渡；全图最多一个）。</summary>
        public const string KindAnyState = "anystate";

        // 节点载荷键
        private const string KeyClip = "clip";
        private const string KeySpeed = "speed";
        private const string KeyRestart = "restartOnEnter";
        private const string KeyIsDefault = "isDefault";

        // 边载荷键
        private const string KeyDuration = "duration";
        private const string KeyHasExitTime = "hasExitTime";
        private const string KeyExitTime = "exitTime";
        private const string KeyCanSelf = "canTransitionToSelf";
        private const string KeyLogic = "logic";
        private const string KeyConditions = "conditions";

        /// <summary>条件「变量类型」候选（取值 = <see cref="AnimationValueType"/> 枚举名）。</summary>
        private static readonly GraphEnumOption[] ConditionValueTypeOptions =
        {
            new GraphEnumOption { Value = "String", Label = "string" },
            new GraphEnumOption { Value = "Int", Label = "int" },
            new GraphEnumOption { Value = "Float", Label = "float" },
            new GraphEnumOption { Value = "Bool", Label = "bool" },
            new GraphEnumOption { Value = "Vector2", Label = "Vector2" },
            new GraphEnumOption { Value = "Vector3", Label = "Vector3" },
            new GraphEnumOption { Value = "Vector4", Label = "Vector4" },
        };

        /// <summary>
        /// 条件「逻辑运算符」候选（<b>取值 = 运算符符号文本</b>，与面板下拉显示一致；
        /// 落盘到 .asm 时才映射为 <see cref="AnimationConditionMode"/> 枚举名）。
        /// </summary>
        private static readonly GraphEnumOption[] ConditionOperatorOptions =
        {
            new GraphEnumOption { Value = ">", Label = ">" },
            new GraphEnumOption { Value = "<", Label = "<" },
            new GraphEnumOption { Value = ">=", Label = ">=" },
            new GraphEnumOption { Value = "<=", Label = "<=" },
            new GraphEnumOption { Value = "==", Label = "==" },
            new GraphEnumOption { Value = "!=", Label = "!=" },
        };

        /// <summary>
        /// 事件条件的「作用对象」候选：<b>前置动画</b> = 过渡源状态的剪辑（本轮正在播的那段）；
        /// <b>当前动画</b> = 实际正在播放的剪辑（<c>Animator.CurrentClipName</c>，脚本改过剪辑/淡入淡出时才会不同）。
        /// </summary>
        private static readonly GraphEnumOption[] ConditionEventScopeOptions =
        {
            new GraphEnumOption { Value = "SourceState", Label = "前置动画" },
            new GraphEnumOption { Value = "Current", Label = "当前动画" },
        };

        /// <summary>事件条件的「事件」候选（前三个是内置剪辑生命周期事件，最后一个是 .anim 里的命名事件）。</summary>
        private static readonly GraphEnumOption[] ConditionBuiltinEventOptions =
        {
            new GraphEnumOption { Value = "ClipStarted", Label = "剪辑开始" },
            new GraphEnumOption { Value = "ClipFinished", Label = "剪辑结束" },
            new GraphEnumOption { Value = "ClipLooped", Label = "循环一轮结束" },
            new GraphEnumOption { Value = "NamedClipEvent", Label = "命名剪辑事件" },
        };

        private static readonly GraphNodeKind[] Kinds =
        {
            new GraphNodeKind
            {
                Id = KindState,
                Label = "状态",
                HeaderColor = 0xFF3E7B3Eu,   // ABGR：偏绿
                HasInput = true,
                HasOutput = true,
            },
            new GraphNodeKind
            {
                Id = KindAnyState,
                Label = "任意状态",
                HeaderColor = 0xFF3E4E8Eu,   // ABGR：偏棕（全局入口）
                HasInput = false,
                HasOutput = true,
            },
        };

        private readonly Func<IReadOnlyList<string>> _animationNames;

        /// <summary>
        /// 状态节点的参数 schema。<b>「动画剪辑」为资产类参数</b>：候选由宿主注入的动画清单提供，
        /// 面板会渲染成与检查器同款的<b>嗅探下拉</b>（而不是手打资产名）。
        /// </summary>
        private IReadOnlyList<GraphParamDef> NodeParams()
        {
            var clipOptions = new List<GraphEnumOption>
            {
                new GraphEnumOption { Value = string.Empty, Label = "（无）" },
            };
            foreach (var name in _animationNames())
            {
                if (string.IsNullOrEmpty(name)) continue;
                clipOptions.Add(new GraphEnumOption { Value = name, Label = name });
            }

            return new[]
            {
                new GraphParamDef
                {
                    Name = KeyClip,
                    Label = "动画剪辑（.anim / 骨骼）",
                    Kind = GraphParamKind.Asset,
                    Default = "",
                    EnumOptions = clipOptions,
                    // ★ 声明资源种类 ⇒ 面板在该下拉右侧显示「编辑」按钮（AssetEditorRegistry 判据）；
                    //   骨骼动画名不是 .anim 资产：GraphEditorPanel 只在目录里确有同名 .anim 时才显示编辑按钮。
                    AssetKind = StoneEngine.Editor.Data.AssetCatalog.AssetKind.Animation,
                    Tooltip = "该状态播放的剪辑名（下拉含工程内全部 .anim 动画 + .skel/.skelb 骨骼动画名；存名字）。.anim 资产可点右侧「编辑」；骨骼动画用于挂 SkeletonRenderer 的节点（由骨骼动画状态机驱动）。",
                },
                new GraphParamDef
                {
                    Name = KeySpeed,
                    Label = "播放速率",
                    Kind = GraphParamKind.Float,
                    Default = "1",
                    Min = 0.01f,
                    Max = 8f,
                    Tooltip = "1 = 原速；状态机每帧写入 Animator 的播放速率",
                },
                new GraphParamDef
                {
                    Name = KeyRestart,
                    Label = "进入时从头播放",
                    Kind = GraphParamKind.Bool,
                    Default = "true",
                    Tooltip = "取消勾选则保留剪辑当前进度（用于“暂停后继续”类状态）",
                },
                new GraphParamDef
                {
                    Name = KeyIsDefault,
                    Label = "初始状态",
                    Kind = GraphParamKind.Bool,
                    Default = "false",
                    Tooltip = "状态机启动时进入的状态；全图应恰好勾选一个（未勾选时取第一个状态）",
                },
            };
        }

        private static GraphParamDef[] EdgeParams()
        {
            return new[]
            {
                new GraphParamDef
                {
                    Name = KeyDuration,
                    Label = "过渡时长(秒)",
                    Kind = GraphParamKind.Float,
                    Default = "0",
                    Min = 0f,
                    Max = 5f,
                    Tooltip = "> 0 时用 CrossFade 做淡入淡出（交叉淡化）；0 = 立即切换",
                },
                new GraphParamDef
                {
                    Name = KeyHasExitTime,
                    Label = "等待退出时间",
                    Kind = GraphParamKind.Bool,
                    Default = "false",
                    Tooltip = "勾选后需当前剪辑播放到「退出时间」比例才允许过渡",
                },
                new GraphParamDef
                {
                    Name = KeyExitTime,
                    Label = "退出时间比例",
                    Kind = GraphParamKind.Float,
                    Default = "1",
                    Min = 0f,
                    Max = 1f,
                    Tooltip = "0~1 的归一化播放进度（仅“等待退出时间”生效时使用）",
                },
                new GraphParamDef
                {
                    Name = KeyCanSelf,
                    Label = "允许过渡到自身",
                    Kind = GraphParamKind.Bool,
                    Default = "false",
                    Tooltip = "勾选后允许「自身过渡」（重播同一状态）",
                },
                new GraphParamDef
                {
                    Name = KeyLogic,
                    Label = "组合逻辑",
                    Kind = GraphParamKind.Enum,
                    Default = "All",
                    EnumOptions = new[]
                    {
                        new GraphEnumOption { Value = "All", Label = "全部满足（AND）" },
                        new GraphEnumOption { Value = "Any", Label = "任一满足（OR）" },
                    },
                    Tooltip = "多条条件之间的关系：AND = 全部成立才过渡；OR = 任一成立即过渡。条件为空时恒成立",
                },
                new GraphParamDef
                {
                    Name = KeyConditions,
                    Label = "过渡条件",
                    Kind = GraphParamKind.ConditionList,
                    Default = "",
                    ValueTypes = ConditionValueTypeOptions,
                    Operators = ConditionOperatorOptions,
                    EventScopes = ConditionEventScopeOptions,
                    BuiltinEvents = ConditionBuiltinEventOptions,
                    Tooltip = "每行 = 条件类型 + 参数（变量/运算符/值）或触发器（变量）或动画事件（作用对象/事件）；" +
                              "空列表 = 无条件。「新建条件」会先让你选类型。" +
                              "变量必须先在侧栏「变量（参数表）」里声明过（触发器类型只能用于触发器条件）。" +
                              "事件由引擎按剪辑生命周期置位（开始 / 结束 / 循环一轮 / 命名事件），" +
                              "锁存到被过渡消费或离开该状态。★ 触发器与其它条件按「组合逻辑」配合：" +
                              "全部满足（AND）即「条件满足 AND 触发器触发」；触发器只在过渡**真正命中**时才被消费" +
                              "（守卫不满足不会白吞输入，与书写顺序无关）",
                },
            };
        }

        /// <param name="animationNames">动画资产名清单（供剪辑候选下拉；可为空）。</param>
        public StateMachineGraphHost(Func<IReadOnlyList<string>>? animationNames = null)
        {
            _animationNames = animationNames ?? (static () => Array.Empty<string>());
        }

        /// <inheritdoc />
        public string Title => "动画状态机";

        /// <inheritdoc />
        public IReadOnlyList<GraphNodeKind> NodeKinds => Kinds;

        /// <inheritdoc />
        public (float Width, float Height) DefaultNodeSize => (208f, 96f);

        /// <inheritdoc />
        public string DefaultNodeTitle => "状态";

        /// <inheritdoc />
        public string SuggestNodeTitle(GraphDocument document, GraphNodeKind kind)
        {
            string prefix = kind.Id == KindAnyState ? "任意状态" : "状态";
            int n = 1;
            while (true)
            {
                string candidate = $"{prefix}{n}";
                bool taken = false;
                foreach (var node in document.Nodes)
                {
                    if (string.Equals(node.Title, candidate, StringComparison.Ordinal)) { taken = true; break; }
                }
                if (!taken) return candidate;
                n++;
            }
        }

        /// <inheritdoc />
        public bool CanConnect(GraphDocument document, GraphPort from, GraphPort to, out string reason)
        {
            // 状态机的域规则很宽松：允许自环（自身过渡）、允许多入多出（一个状态可有多条过渡）。
            // 通用层已保证方向（输出→输入）、端点存在与不重复；这里只挡「流入任意状态节点」这种无意义连线。
            reason = string.Empty;
            var target = document.FindNode(to.NodeId);
            if (target != null && string.Equals(target.Kind, KindAnyState, StringComparison.Ordinal))
            {
                reason = "「任意状态」是全局入口，不能作为过渡目标";
                return false;
            }
            return true;
        }

        /// <inheritdoc />
        public void OnNodeCreated(GraphDocument document, GraphNode node)
        {
            bool isAnyState = string.Equals(node.Kind, KindAnyState, StringComparison.Ordinal);
            string payload = GraphParamStore.SetBool(node.Payload, KeyRestart, true);
            payload = GraphParamStore.SetNumber(payload, KeySpeed, 1f);
            if (!isAnyState)
            {
                // 首个普通状态默认标记为初始状态
                bool hasDefault = false;
                foreach (var n in document.Nodes)
                {
                    if (!ReferenceEquals(n, node) && GraphParamStore.GetBool(n.Payload, KeyIsDefault)) { hasDefault = true; break; }
                }
                payload = GraphParamStore.SetBool(payload, KeyIsDefault, !hasDefault);
            }
            node.Payload = payload;
        }

        /// <inheritdoc />
        public void OnNodeRenamed(GraphDocument document, GraphNode node, string oldTitle)
        {
            // 图内连线用节点 Id 引用，无需维护重命名；.asm 同步时按 Title 生成状态名。
        }

        /// <inheritdoc />
        public void OnNodeDeleted(GraphDocument document, GraphNode node)
        {
        }

        /// <inheritdoc />
        public void OnEdgeCreated(GraphDocument document, GraphEdge edge)
        {
            // 默认过渡：无时长、无退出时间、无条件（可直接编辑）
            edge.Payload = GraphParamStore.SetNumber(edge.Payload, KeyDuration, 0f);
        }

        /// <inheritdoc />
        public void OnEdgeDeleted(GraphDocument document, GraphEdge edge)
        {
        }

        /// <inheritdoc />
        public void OnPayloadChanged(GraphDocument document, GraphNode node)
        {
        }

        /// <inheritdoc />
        public string SerializeDomainPayload(GraphDocument document) => string.Empty;

        /// <inheritdoc />
        public void LoadDomainPayload(GraphDocument document, string payload)
        {
        }

        /// <inheritdoc />
        public IReadOnlyList<GraphParamDef> GetNodeParamSchema(GraphDocument document, GraphNode node)
        {
            if (node != null && string.Equals(node.Kind, KindAnyState, StringComparison.Ordinal))
                return Array.Empty<GraphParamDef>();   // 任意状态节点无可配置项
            return NodeParams();
        }

        /// <inheritdoc />
        public IReadOnlyList<GraphParamDef> GetEdgeParamSchema(GraphDocument document, GraphEdge edge) => EdgeParams();

        /// <inheritdoc />
        public string? GetEdgeSummary(GraphEdge edge)
        {
            if (edge == null) return null;
            var rows = GraphConditionList.Parse(GraphParamStore.Get(edge.Payload, KeyConditions, string.Empty));
            float duration = GraphParamStore.GetFloat(edge.Payload, KeyDuration, 0f);

            string head = string.Empty;
            if (rows.Count > 0)
            {
                int opIndex = GraphConditionList.IndexOf(ConditionOperatorOptions, rows[0].Mode);
                head = GraphConditionList.Summary(rows[0],
                    GraphConditionList.LabelAt(ConditionOperatorOptions, opIndex),
                    ConditionEventScopeOptions, ConditionBuiltinEventOptions);
                if (head.Length > 16) head = head.Substring(0, 16) + "...";
                if (rows.Count > 1)
                {
                    bool any = string.Equals(GraphParamStore.Get(edge.Payload, KeyLogic, "All"),
                        "Any", StringComparison.Ordinal);
                    head += (any ? " 或 " : " 且 ") + (rows.Count - 1).ToString() + " 条";
                }
            }
            if (duration > 0.001f)
                head = head.Length > 0 ? head + "  " + duration.ToString("0.##") + "s" : duration.ToString("0.##") + "s";
            return head.Length > 0 ? head : "（无条件）";
        }

        /// <inheritdoc />
        /// <summary>
        /// 过渡的<b>悬停完整信息</b>：源 → 目标 + 组合逻辑 + 全部条件逐条 + 时长/退出时间。
        /// 与画布短摘要（<see cref="GetEdgeSummary"/>，16 字符截断）分工：完整内容只在悬停时展示。
        /// </summary>
        public string? GetEdgeTooltip(GraphDocument document, GraphEdge edge)
        {
            if (edge == null) return null;

            string from = document?.FindNode(edge.FromNode)?.Title;
            string to = document?.FindNode(edge.ToNode)?.Title;
            if (string.IsNullOrEmpty(from)) from = edge.FromNode;
            if (string.IsNullOrEmpty(to)) to = edge.ToNode;

            var sb = new System.Text.StringBuilder();
            sb.Append("过渡：").Append(from).Append(" -> ").Append(to);

            var rows = GraphConditionList.Parse(GraphParamStore.Get(edge.Payload, KeyConditions, string.Empty));
            if (rows.Count == 0)
            {
                sb.Append('\n').Append("无条件（到达时立即过渡）");
            }
            else
            {
                bool any = string.Equals(GraphParamStore.Get(edge.Payload, KeyLogic, "All"),
                    "Any", StringComparison.Ordinal);
                sb.Append('\n').Append(any ? "任一满足（OR）" : "全部满足（AND）")
                  .Append(" · ").Append(rows.Count).Append(" 条条件：");
                foreach (var row in rows)
                {
                    int opIndex = GraphConditionList.IndexOf(ConditionOperatorOptions, row.Mode);
                    string text = GraphConditionList.Summary(row,
                        GraphConditionList.LabelAt(ConditionOperatorOptions, opIndex),
                        ConditionEventScopeOptions, ConditionBuiltinEventOptions);
                    sb.Append('\n').Append("  · ").Append(text);
                }
            }

            float duration = GraphParamStore.GetFloat(edge.Payload, KeyDuration, 0f);
            if (duration > 0.001f)
                sb.Append('\n').Append("过渡时长：").Append(duration.ToString("0.##")).Append(" 秒");
            if (GraphParamStore.GetBool(edge.Payload, KeyHasExitTime))
            {
                float exitTime = GraphParamStore.GetFloat(edge.Payload, KeyExitTime, 1f);
                sb.Append('\n').Append("等待退出时间：").Append(exitTime.ToString("0.##")).Append("（比例）");
            }
            if (GraphParamStore.GetBool(edge.Payload, KeyCanSelf))
                sb.Append('\n').Append("允许过渡到自身");

            return sb.ToString();
        }

        /// <summary>动画资产名清单（供剪辑候选；面板可用）。</summary>
        public IReadOnlyList<string> AnimationNames => _animationNames();

        // ==================== 变量（参数表）/ 条件类型 的纯函数工具 ====================
        // 面板与 ConsoleVerify 共用；刻意不依赖 ImGui，便于无窗口断言。

        /// <summary>参数声明类型 → 条件的比较值类型。</summary>
        /// <param name="type">参数类型。</param>
        public static AnimationValueType ParameterValueType(AnimationParameterType type) => type switch
        {
            AnimationParameterType.Int => AnimationValueType.Int,
            AnimationParameterType.Bool => AnimationValueType.Bool,
            AnimationParameterType.String => AnimationValueType.String,
            AnimationParameterType.Vector2 => AnimationValueType.Vector2,
            AnimationParameterType.Vector3 => AnimationValueType.Vector3,
            AnimationParameterType.Vector4 => AnimationValueType.Vector4,
            _ => AnimationValueType.Float,          // Float 与 Trigger（触发器不参与比较，兜底用 Float）
        };

        /// <summary>
        /// 该值类型允许的运算符（编辑器下拉的取值域，元素 = 符号文本）。
        /// 只有数值类型允许大小比较；Bool / String / Vector 只允许相等性比较。
        /// </summary>
        /// <param name="valueType">比较值类型。</param>
        public static IReadOnlyList<string> AllowedOperators(AnimationValueType valueType)
        {
            bool numeric = valueType is AnimationValueType.Float or AnimationValueType.Int;
            return numeric
                ? new[] { "==", "!=", ">", "<", ">=", "<=" }
                : new[] { "==", "!=" };
        }

        /// <summary>该参数类型是否可用于「参数比较」条件（触发器只能用于触发器条件）。</summary>
        /// <param name="type">参数类型。</param>
        public static bool CanCompare(AnimationParameterType type) => type != AnimationParameterType.Trigger;

        /// <summary>
        /// 2026-12-22：新建「参数比较」条件行的默认值（FSM 专用路径）。
        /// 选择首个非 Trigger 变量并按它的声明类型设置 ValueType/Mode/Value，避免旧实现固定生成 `(未命名) == 0`（Float）——
        /// 用户随后只能看到数值比较，Bool 条件也无法出现 true/false 下拉。
        /// </summary>
        public static GraphConditionRow CreateDefaultParameterCondition(IReadOnlyList<AnimationParameter> parameters)
        {
            GraphConditionRow row = new GraphConditionRow { Kind = GraphConditionList.KindParameter, Mode = "==", Value = "0" };
            row.ValueType = nameof(AnimationValueType.Float);
            if (parameters != null)
            {
                for (int i = 0; i < parameters.Count; i++)
                {
                    AnimationParameter p = parameters[i];
                    if (p == null || string.IsNullOrWhiteSpace(p.Name) || p.Type == AnimationParameterType.Trigger) continue;
                    row.Param = p.Name;
                    row.ValueType = ParameterValueType(p.Type).ToString();
                    row.Value = row.ValueType switch
                    {
                        nameof(AnimationValueType.Bool) => "true",
                        nameof(AnimationValueType.String) => string.Empty,
                        nameof(AnimationValueType.Vector2) or nameof(AnimationValueType.Vector3) or nameof(AnimationValueType.Vector4) => "0,0",
                        _ => "0",
                    };
                    return row;
                }
            }
            return row;
        }

        /// <summary>
        /// <b>收集条件里引用了但未声明的变量</b>（含建议类型）。
        /// <para>用于：① 面板红字提示；② 「一键补建变量」。建议类型取自条件自己写的值类型
        /// （触发器条件 ⇒ Trigger），因此补建出来的声明与条件意图一致。</para>
        /// </summary>
        /// <param name="document">图文档（参数表在 <see cref="GraphDocument.DomainPayload"/>）。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        /// <returns>未声明变量清单（去重，按首次出现顺序；建议类型）。</returns>
        public static List<(string Name, AnimationParameterType Suggested)> CollectUndeclaredVariables(
            GraphDocument document, List<string>? warnings = null)
        {
            var result = new List<(string, AnimationParameterType)>();
            if (document == null) return result;

            var declared = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in StateMachineAssetIO.ParseParameters(document.DomainPayload, warnings))
                declared.Add(p.Name);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var edge in document.Edges)
            {
                foreach (var row in GraphConditionList.Parse(GraphParamStore.Get(edge.Payload, "conditions", string.Empty), warnings))
                {
                    if (row.IsEvent) continue;                       // 事件条件不引用变量
                    string name = (row.Param ?? string.Empty).Trim();
                    if (name.Length == 0) continue;                  // 空行是"待填写"，不算坏引用
                    if (declared.Contains(name) || !seen.Add(name)) continue;
                    result.Add((name, row.IsTrigger
                        ? AnimationParameterType.Trigger
                        : ParseValueTypeToParameter(row.ValueType)));
                }
            }
            return result;
        }

        /// <summary>
        /// <b>一键补建：</b>把条件里未声明的变量追加到参数表（返回补建数量）。就地改写
        /// <see cref="GraphDocument.DomainPayload"/>，类型取条件的值类型（见
        /// <see cref="CollectUndeclaredVariables"/>）。
        /// </summary>
        /// <param name="document">图文档。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        /// <returns>补建的变量数量。</returns>
        public static int AddUndeclaredVariables(GraphDocument document, List<string>? warnings = null)
        {
            if (document == null) return 0;
            var missing = CollectUndeclaredVariables(document, warnings);
            if (missing.Count == 0) return 0;

            var parameters = StateMachineAssetIO.ParseParameters(document.DomainPayload, warnings);
            foreach (var (name, type) in missing) parameters.Add(new AnimationParameter(name, type));
            document.DomainPayload = StateMachineAssetIO.FormatParameters(parameters);
            return missing.Count;
        }

        /// <summary>条件的比较值类型文本 → 参数声明类型（补建变量时用；无法识别回退 Float）。</summary>
        /// <param name="valueTypeText">值类型文本（编辑器载荷里的 ValueType）。</param>
        public static AnimationParameterType ParseValueTypeToParameter(string? valueTypeText) => valueTypeText switch
        {
            "Int" => AnimationParameterType.Int,
            "Bool" => AnimationParameterType.Bool,
            "String" => AnimationParameterType.String,
            "Vector2" => AnimationParameterType.Vector2,
            "Vector3" => AnimationParameterType.Vector3,
            "Vector4" => AnimationParameterType.Vector4,
            _ => AnimationParameterType.Float,
        };

        /// <summary>参数类型的显示名（编辑器下拉）。</summary>
        /// <param name="type">参数类型。</param>
        public static string ParameterTypeLabel(AnimationParameterType type) => type switch
        {
            AnimationParameterType.Float => "float",
            AnimationParameterType.Int => "int",
            AnimationParameterType.Bool => "bool",
            AnimationParameterType.Trigger => "trigger（一次性事件）",
            AnimationParameterType.String => "string",
            AnimationParameterType.Vector2 => "vector2",
            AnimationParameterType.Vector3 => "vector3",
            AnimationParameterType.Vector4 => "vector4",
            _ => type.ToString(),
        };

        // ==================== 图 ←→ 状态机 同步（纯函数） ====================

        /// <summary>
        /// <b>状态机 → 图</b>：把运行时状态机铺成图文档（节点 = 状态、连线 = 过渡），并按
        /// <paramref name="layout"/> 恢复坐标（缺失时自动网格排布）。会清空 <paramref name="document"/>。
        /// <para>
        /// 同时写入 <see cref="GraphDocument.DomainPayload"/>（<b>参数表文本</b>）——
        /// 参数类型是条件翻译的依据（触发器等），漏写会让"机器 → 图 → 机器"往返丢失触发器语义。
        /// </para>
        /// </summary>
        /// <param name="machine">状态机。</param>
        /// <param name="layout">布局（可为 null）。</param>
        /// <param name="document">目标图文档。</param>
        public static void SyncFromMachine(AnimationStateMachine machine, StateMachineLayout? layout,
            GraphDocument document)
        {
            if (machine == null || document == null) return;
            document.Nodes.Clear();
            document.Edges.Clear();
            document.DomainPayload = StateMachineAssetIO.FormatParameters(machine.Parameters);

            var idByState = new Dictionary<string, string>(StringComparer.Ordinal);
            const float gridW = 300f;
            const float gridH = 150f;
            for (int i = 0; i < machine.States.Count; i++)
            {
                var state = machine.States[i];
                float x, y;
                if (layout == null || !layout.TryGet(state.Name, out x, out y))
                {
                    x = (i % 3) * gridW;
                    y = (i / 3) * gridH;
                }
                string payload = GraphParamStore.Set(string.Empty, KeyClip, state.ClipName ?? string.Empty);
                payload = GraphParamStore.SetNumber(payload, KeySpeed, state.Speed);
                payload = GraphParamStore.SetBool(payload, KeyRestart, state.RestartOnEnter);
                payload = GraphParamStore.SetBool(payload, KeyIsDefault,
                    string.Equals(state.Name, machine.DefaultState, StringComparison.Ordinal));

                var node = new GraphNode
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Kind = KindState,
                    Title = state.Name,
                    X = x,
                    Y = y,
                    Payload = payload,
                };
                document.Nodes.Add(node);
                idByState[state.Name] = node.Id;
            }

            // 任意状态节点：仅当存在 fromAnyState 过渡时创建
            string anyStateId = string.Empty;
            bool hasAnyState = false;
            foreach (var t in machine.Transitions)
            {
                if (t.FromAnyState) { hasAnyState = true; break; }
            }
            if (hasAnyState)
            {
                var anyNode = new GraphNode
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Kind = KindAnyState,
                    Title = "任意状态",
                    X = 0f,
                    Y = -160f,
                };
                document.Nodes.Add(anyNode);
                anyStateId = anyNode.Id;
            }

            // 参数类型表：条件 → 模板的翻译要用它识别"触发器变量"
            // （老档里触发器被写成 Bool == true，加载后应显示为真正的触发器条件，而不是看起来像布尔）
            var parameterTypes = new Dictionary<string, AnimationParameterType>(StringComparer.Ordinal);
            foreach (var p in machine.Parameters) parameterTypes[p.Name] = p.Type;

            foreach (var t in machine.Transitions)
            {
                string fromId = t.FromAnyState ? anyStateId : (idByState.TryGetValue(t.FromState, out var fid) ? fid : null);                string toId = idByState.TryGetValue(t.ToState, out var tid) ? tid : null;
                if (string.IsNullOrEmpty(fromId) || string.IsNullOrEmpty(toId)) continue;   // 引用悬空：跳过（IO 已告警）

                string payload = GraphParamStore.SetNumber(string.Empty, KeyDuration, t.Duration);
                payload = GraphParamStore.SetBool(payload, KeyHasExitTime, t.HasExitTime);
                payload = GraphParamStore.SetNumber(payload, KeyExitTime, t.ExitTime);
                payload = GraphParamStore.SetBool(payload, KeyCanSelf, t.CanTransitionToSelf);
                payload = GraphParamStore.Set(payload, KeyLogic, t.Logic.ToString());
                payload = GraphParamStore.Set(payload, KeyConditions,
                    ConditionsToPayload(t.Conditions, parameterTypes));

                document.Edges.Add(new GraphEdge
                {
                    FromNode = fromId,
                    FromPort = 0,
                    ToNode = toId,
                    ToPort = 0,
                    Payload = payload,
                });
            }
        }

        /// <summary>
        /// <b>图 → 状态机</b>：把图文档写回运行时状态机（含初始状态、参数、过渡与条件）。
        /// 会清空 <paramref name="machine"/> 的集合，并把坐标写入 <paramref name="layoutOut"/>。
        /// "任意状态"节点不产生状态；其出边落为 <c>FromAnyState = true</c> 的过渡。
        /// </summary>
        /// <param name="document">图文档。</param>
        /// <param name="machine">目标状态机（其 Name 保留）。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        /// <param name="layoutOut">非 null 时写入布局坐标。</param>
        public static void SyncToMachine(GraphDocument document, AnimationStateMachine machine,
            List<string>? warnings = null, StateMachineLayout? layoutOut = null)
        {
            if (document == null || machine == null) return;
            machine.Parameters.Clear();
            machine.States.Clear();
            machine.Transitions.Clear();

            var stateByNodeId = new Dictionary<string, string>(StringComparer.Ordinal);
            string anyStateId = string.Empty;
            string defaultState = string.Empty;

            foreach (var node in document.Nodes)
            {
                if (string.Equals(node.Kind, KindAnyState, StringComparison.Ordinal))
                {
                    anyStateId = node.Id;
                    continue;
                }
                string name = string.IsNullOrWhiteSpace(node.Title) ? node.Id : node.Title.Trim();
                if (machine.GetState(name) != null)
                {
                    warnings?.Add($"[StateMachine] 状态名重复「{name}」，后者已跳过");
                    continue;
                }
                machine.AddState(new AnimationState
                {
                    Name = name,
                    ClipName = GraphParamStore.Get(node.Payload, KeyClip, string.Empty),
                    Speed = GraphParamStore.GetFloat(node.Payload, KeySpeed, 1f),
                    RestartOnEnter = GraphParamStore.GetBool(node.Payload, KeyRestart, true),
                });
                stateByNodeId[node.Id] = name;
                if (string.IsNullOrEmpty(defaultState) && GraphParamStore.GetBool(node.Payload, KeyIsDefault))
                    defaultState = name;
                layoutOut?.Set(name, node.X, node.Y);
            }
            machine.DefaultState = string.IsNullOrEmpty(defaultState)
                ? (machine.States.Count > 0 ? machine.States[0].Name : string.Empty)
                : defaultState;

            // ★ 参数表**先**解析：条件里的「触发器」参数要按类型翻译成旧式 If / IfNot（保留"命中即消费"语义），
            //   因此必须先拿到参数类型表（曾把参数放在边循环之后 ⇒ 翻译缺据）。
            var parameters = StateMachineAssetIO.ParseParameters(document.DomainPayload, warnings);
            var parameterTypes = new Dictionary<string, AnimationParameterType>(StringComparer.Ordinal);
            foreach (var p in parameters)
            {
                machine.AddParameter(p);
                if (!string.IsNullOrEmpty(p.Name)) parameterTypes[p.Name] = p.Type;
            }

            foreach (var edge in document.Edges)
            {
                bool fromAny = string.Equals(edge.FromNode, anyStateId, StringComparison.Ordinal)
                            && !string.IsNullOrEmpty(anyStateId);
                if (!fromAny && !stateByNodeId.TryGetValue(edge.FromNode, out _)) continue;
                if (!stateByNodeId.TryGetValue(edge.ToNode, out string toName)) continue;

                string fromName = fromAny ? string.Empty : stateByNodeId[edge.FromNode];
                var transition = new AnimationTransition(fromName, toName)
                {
                    FromAnyState = fromAny,
                    Duration = GraphParamStore.GetFloat(edge.Payload, KeyDuration, 0f),
                    HasExitTime = GraphParamStore.GetBool(edge.Payload, KeyHasExitTime),
                    ExitTime = GraphParamStore.GetFloat(edge.Payload, KeyExitTime, 1f),
                    CanTransitionToSelf = GraphParamStore.GetBool(edge.Payload, KeyCanSelf),
                    Logic = ParseLogic(GraphParamStore.Get(edge.Payload, KeyLogic, "All")),
                };

                var rows = GraphConditionList.Parse(
                    GraphParamStore.Get(edge.Payload, KeyConditions, string.Empty), warnings);
                for (int i = 0; i < rows.Count; i++)
                {
                    var condition = BuildCondition(rows[i], parameterTypes, fromName, toName, warnings);
                    if (condition.HasValue) transition.Conditions.Add(condition.Value);
                }

                // 自身过渡但未勾选"允许过渡到自身"⇒ 运行时会被跳过，这里给出提示（不阻断保存）
                if (!fromAny && string.Equals(fromName, toName, StringComparison.Ordinal) && !transition.CanTransitionToSelf)
                    warnings?.Add($"[StateMachine] 过渡 {fromName} → {toName} 是自身过渡但未勾选「允许过渡到自身」，运行时将被忽略");

                machine.AddTransition(transition);
            }
        }

        /// <summary>组合逻辑文本 → 枚举（未知值回退 AND）。</summary>
        private static AnimationLogicMode ParseLogic(string? text)
            => string.Equals(text, "Any", StringComparison.OrdinalIgnoreCase)
                ? AnimationLogicMode.Any
                : AnimationLogicMode.All;

        /// <summary>
        /// <b>运行时条件 → 模板行载荷</b>（与 <see cref="BuildCondition"/> 互逆）。
        /// <para>
        /// 旧式 <c>If</c> / <c>IfNot</c>（布尔 / 触发器）在模板里统一显示为
        /// <c>Bool == true</c> / <c>Bool != true</c>——保存时若该参数被声明为
        /// <see cref="AnimationParameterType.Trigger"/> 再翻译回 <c>If</c>/<c>IfNot</c>（保留"命中即消费"语义）。
        /// 这样模板编辑器<b>永远只面对 6 种运算符</b>，历史文件也不会出现"运算符显示错位"。
        /// </para>
        /// </summary>
        private static string ConditionsToPayload(IReadOnlyList<AnimationCondition> conditions,
            IReadOnlyDictionary<string, AnimationParameterType>? parameterTypes = null)
        {
            if (conditions == null || conditions.Count == 0) return string.Empty;
            var rows = new List<GraphConditionRow>(conditions.Count);
            foreach (var c in conditions)
            {
                // ★ 动画事件条件：模板里与参数条件并列（kind=Event），不参与运算符/值的翻译
                if (c.IsEvent)
                {
                    rows.Add(new GraphConditionRow
                    {
                        Kind = GraphConditionList.KindEvent,
                        EventScope = c.EventScope.ToString(),
                        Event = c.Event.ToString(),
                        EventName = c.EventName ?? string.Empty,
                    });
                    continue;
                }

                // ★ 触发器条件：独立类型（kind=Trigger），只带变量名
                //   老档里"触发器被写成 Bool == true"的形态（c.Mode == If 且参数声明为 Trigger）也升级成它，
                //   这样加载旧档后编辑器显示的就是真正的"触发器"条件，而不是看起来像布尔的假象。
                bool declaredTrigger = parameterTypes != null
                    && parameterTypes.TryGetValue(c.ParameterName ?? string.Empty, out var dt)
                    && dt == AnimationParameterType.Trigger;
                if (c.IsTrigger || (c.Mode == AnimationConditionMode.If && declaredTrigger))
                {
                    rows.Add(new GraphConditionRow
                    {
                        Kind = GraphConditionList.KindTrigger,
                        Param = c.ParameterName,
                    });
                    continue;
                }

                // ★ 旧式 If / IfNot（布尔）在模板里显示为 Bool == true / Bool != true：
                //   模板编辑器因此**永远只面对 6 种运算符**，历史文件也不会出现"运算符显示错位"。
                AnimationConditionMode rowMode = c.Mode switch
                {
                    AnimationConditionMode.If => AnimationConditionMode.Equals,
                    AnimationConditionMode.IfNot => AnimationConditionMode.NotEquals,
                    _ => c.Mode,
                };
                bool booleanRow = c.Mode is AnimationConditionMode.If or AnimationConditionMode.IfNot;
                rows.Add(new GraphConditionRow
                {
                    Kind = GraphConditionList.KindParameter,
                    Param = c.ParameterName,
                    ValueType = booleanRow ? nameof(AnimationValueType.Bool) : c.ValueType.ToString(),
                    Mode = StateMachineAssetIO.OperatorText(rowMode),
                    Value = booleanRow
                        ? "true"
                        : (c.IsNumeric
                            ? AnimationValueParser.FormatNumber(c.Threshold)
                            : (c.ValueText ?? string.Empty)),
                });
            }
            return GraphConditionList.Serialize(rows);
        }

        /// <summary>
        /// <b>模板行 → 运行时条件</b>（编辑器 transport → 引擎语义）。
        /// <para>
        /// 三处翻译 / 校验：
        /// ① 动画事件行 ⇒ 直接产出 <see cref="AnimationConditionKind.AnimationEvent"/> 条件
        /// （作用对象 + 事件；命名事件要求事件名非空）；
        /// ② 声明为 <see cref="AnimationParameterType.Trigger"/> 的参数 ⇒ 翻译成旧式
        /// <see cref="AnimationConditionMode.If"/><c>/IfNot</c>（模板里仍写 <c>== true</c> / <c>== false</c>）；
        /// ③ 非数值类型不支持大小比较 ⇒ 强制按 <c>==</c> 处理并告警（避免"设了 &gt; 却按 = 生效"的静默陷阱）；
        /// ④ 与参数表声明类型不一致 ⇒ 告警（不阻断）。
        /// </para>
        /// </summary>
        private static AnimationCondition? BuildCondition(GraphConditionRow row,
            IReadOnlyDictionary<string, AnimationParameterType> parameterTypes,
            string fromState, string toState, List<string>? warnings)
        {
            string where = $"[StateMachine] 过渡 {fromState}->{toState}";

            // ① 动画事件条件
            if (row.IsEvent)
            {
                var scope = StateMachineAssetIO.ParseEventScope(row.EventScope);
                var builtin = StateMachineAssetIO.ParseBuiltinEvent(row.Event);
                if (builtin != AnimationBuiltinEvent.NamedClipEvent)
                    return AnimationCondition.ForEvent(scope, builtin);

                string eventName = (row.EventName ?? string.Empty).Trim();
                if (eventName.Length == 0)
                {
                    warnings?.Add($"{where} 有一条「命名剪辑事件」条件没填事件名，已跳过");
                    return null;
                }
                return AnimationCondition.ForNamedEvent(scope, eventName);
            }

            // ② 触发器条件（显式类型）：只带变量名；变量必须声明为 Trigger
            if (row.IsTrigger)
            {
                string triggerName = (row.Param ?? string.Empty).Trim();
                if (triggerName.Length == 0)
                {
                    warnings?.Add($"{where} 有一条触发器条件没选变量，已跳过");
                    return null;
                }
                if (!parameterTypes.TryGetValue(triggerName, out var tType))
                    warnings?.Add($"{where} 触发器条件引用了未声明的变量「{triggerName}」（请在变量面板里新建）");
                else if (tType != AnimationParameterType.Trigger)
                    warnings?.Add($"{where} 触发器条件引用的「{triggerName}」声明为 {tType}（不是 trigger）⇒ 运行期不会命中；" +
                                  "请把变量类型改成 trigger");
                return AnimationCondition.ForTrigger(triggerName);
            }

            string name = (row.Param ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                warnings?.Add($"{where} 有一条条件的变量名为空，已跳过");
                return null;
            }

            if (!StateMachineAssetIO.TryParseOperator(row.Mode, out AnimationConditionMode mode))
            {
                warnings?.Add($"{where} 的条件「{name}」运算符「{row.Mode}」无法识别，已跳过");
                return null;
            }

            var valueType = ParseValueType(row.ValueType);
            bool declared = parameterTypes.TryGetValue(name, out AnimationParameterType declaredType);

            // ① 触发器：== true / != false = If（命中消费）；== false / != true = IfNot
            if (declared && declaredType == AnimationParameterType.Trigger)
            {
                if (!AnimationValueParser.TryParseBool(row.Value, out bool wanted))
                {
                    warnings?.Add($"{where} 的条件「{name}」是触发器，值必须是 true / false，已跳过");
                    return null;
                }
                if (mode is AnimationConditionMode.Equals or AnimationConditionMode.NotEquals)
                {
                    bool positive = (mode == AnimationConditionMode.Equals) == wanted;
                    return new AnimationCondition(name,
                        positive ? AnimationConditionMode.If : AnimationConditionMode.IfNot);
                }
                warnings?.Add($"{where} 的条件「{name}」是触发器，只支持 == / !=，已跳过");
                return null;
            }

            // ② 非数值类型只支持相等性比较
            bool numeric = valueType is AnimationValueType.Float or AnimationValueType.Int;
            if (!numeric && mode is not (AnimationConditionMode.Equals or AnimationConditionMode.NotEquals))
            {
                warnings?.Add($"{where} 的条件「{name}」是 {valueType} 类型，不支持大小比较（已按 == 处理）");
                mode = AnimationConditionMode.Equals;
            }

            // ③ 与参数表声明类型的一致性（仅提示）
            if (declared && !IsTypeConsistent(declaredType, valueType))
                warnings?.Add($"{where} 的条件「{name}」声明为 {valueType}，但参数表里是 {declaredType}（运行时按条件的类型取值）");

            if (numeric)
            {
                if (!AnimationValueParser.TryParseNumber(row.Value, out float number))
                {
                    warnings?.Add($"{where} 的条件「{name}」值「{row.Value}」不是数值（按 0 处理）");
                    number = 0f;
                }
                return new AnimationCondition(name, mode, number);
            }
            return new AnimationCondition(name, mode, valueType, row.Value ?? string.Empty);
        }

        /// <summary>模板里的变量类型文本 → 枚举（未知回退 Float）。</summary>
        private static AnimationValueType ParseValueType(string? text)
            => Enum.TryParse(text, ignoreCase: true, out AnimationValueType type)
                ? type
                : AnimationValueType.Float;

        /// <summary>参数表类型 vs 条件类型是否一致（Trigger 视为 Bool）。</summary>
        private static bool IsTypeConsistent(AnimationParameterType parameterType, AnimationValueType valueType)
            => parameterType switch
            {
                AnimationParameterType.Float => valueType == AnimationValueType.Float,
                AnimationParameterType.Int => valueType == AnimationValueType.Int,
                AnimationParameterType.Bool => valueType == AnimationValueType.Bool,
                AnimationParameterType.Trigger => valueType == AnimationValueType.Bool,
                _ => true,
            };
    }
}
