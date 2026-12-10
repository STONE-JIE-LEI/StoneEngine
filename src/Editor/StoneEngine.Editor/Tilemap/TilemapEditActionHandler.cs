using System;
using StoneEngine.Editor.UI;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>「瓦片编辑模式」的编辑功能处理器</b>：把 <c>TileMap.EnterTileEditMode</c>
    /// （<c>[SceneAction(Kind = OpenDialog)]</c>）接到编辑器的瓦片编辑会话上。
    /// <para>
    /// 节点级动作的类型键 = <b>节点类型全名</b>（<see cref="TilemapAssetWriter.TileMapNodeTypeKey"/>）——
    /// 与节点属性键同源，且 <c>TileMap</c> 不是 <c>IComponent</c> ⇒ 与组件键天然不冲突。
    /// </para>
    /// <para>注册点见 <c>EditorUi</c> 构造：漏注册 ⇒ 检查器点按钮只会得到"没有已注册的处理器"。</para>
    /// </summary>
    public sealed class TilemapEditActionHandler : ISceneActionHandler
    {
        /// <summary>动作方法名（须与 <c>TileMap.EnterTileEditMode</c> 一致）。</summary>
        public const string ActionName = nameof(StoneEngine.Tilemap.TileMap.EnterTileEditMode);

        /// <inheritdoc/>
        public bool CanHandle(SceneActionContext ctx)
            => string.Equals(ctx.Info?.Name, ActionName, StringComparison.Ordinal);

        /// <inheritdoc/>
        public bool Invoke(SceneActionContext ctx, out string? error)
        {
            error = null;
            if (ctx.App == null) { error = "编辑器上下文为空（无头环境？）"; return false; }

            // 已在同一节点上编辑 ⇒ 再点一次即退出（一个入口承担进出，避免依赖动态标签）
            if (ctx.App.TileEditNodeGuid == ctx.NodeGuid)
            {
                ctx.App.ExitTileEditMode();
                return true;
            }
            if (!ctx.App.EnterTileEditMode(ctx.NodeGuid, out string why))
            {
                error = why;
                return false;
            }
            return true;
        }
    }
}
