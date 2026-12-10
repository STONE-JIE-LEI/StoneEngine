using System;
using System.Runtime.InteropServices;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Rectangle = Microsoft.Xna.Framework.Rectangle;
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.ImGui
{
    /// <summary>
    /// ImGui.NET 渲染后端（MonoGame WindowsDX）。
    /// 把 ImGui 的 <c>ImDrawData</c> 命令直接提交给 GPU 绘制三角形列表，
    /// 正确处理四边形（6 索引）与三角形（3 索引）混合的情况（如 CollapsingHeader 的箭头）。
    /// 剪裁经 <see cref="RasterizerState.ScissorTestEnable"/> + 每命令 <see cref="GraphicsDevice.ScissorRectangle"/>。
    /// </summary>
    internal sealed class ImGuiRenderer : IDisposable
    {
        /// <summary>ImDrawVert 内存布局（Pos=8B + Uv=8B + Col=4B = 20B，与 ImGui 一致）。</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct ImDrawVertex
        {
            public Vector2 Pos;
            public Vector2 Uv;
            public uint Col;
        }

        private const int VertexSize = 20;

        private readonly GraphicsDevice _gd;
        private readonly Func<nint, Texture2D> _resolveTexture;

        private VertexDeclaration? _vertexDeclaration;
        private DynamicVertexBuffer? _vertexBuffer;
        private DynamicIndexBuffer? _indexBuffer;
        private BasicEffect? _effect;

        private static readonly RasterizerState ScissorRasterizer = new()
        {
            CullMode = CullMode.None,
            ScissorTestEnable = true
        };

        /// <summary>ImGui 图像纹理采样状态（渲染批次单采样，对当帧全部图像生效）。默认 LinearClamp；像素风查看器可切 PointClamp。</summary>
        public SamplerState ImageSampler { get; set; } = SamplerState.LinearClamp;

        public ImGuiRenderer(GraphicsDevice graphicsDevice, Func<nint, Texture2D> resolveTexture)
        {
            _gd = graphicsDevice;
            _resolveTexture = resolveTexture;
            EnsureResources();
        }

        private void EnsureResources()
        {
            if (_vertexDeclaration != null) return;

            _vertexDeclaration = new VertexDeclaration(
                VertexSize,
                new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0),
                new VertexElement(8, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
                new VertexElement(16, VertexElementFormat.Color, VertexElementUsage.Color, 0));

            _effect = new BasicEffect(_gd)
            {
                VertexColorEnabled = true,
                TextureEnabled = true,
                LightingEnabled = false
            };
        }

        /// <summary>渲染当前 ImGui 帧（在 <see cref="ImGui.Render"/> 之后调用）。</summary>
        public void RenderDrawData()
        {
            var drawData = ImGuiNET.ImGui.GetDrawData();
            var io = ImGuiNET.ImGui.GetIO();
            if (drawData.CmdListsCount == 0) return;
            if (drawData.DisplaySize.X <= 0f || drawData.DisplaySize.Y <= 0f) return;

            float fbWidth = drawData.DisplaySize.X * io.DisplayFramebufferScale.X;
            float fbHeight = drawData.DisplaySize.Y * io.DisplayFramebufferScale.Y;
            if (fbWidth <= 0f || fbHeight <= 0f) return;

            EnsureResources();

            _gd.SetRenderTarget(null);
            var pp = _gd.PresentationParameters;
            _gd.Viewport = new Viewport(0, 0, pp.BackBufferWidth, pp.BackBufferHeight);

            // 正交投影：左上原点，Y 向下，与 ImGui 坐标一致
            _effect!.Projection = Matrix.CreateOrthographicOffCenter(0, fbWidth, fbHeight, 0, 0, 1);
            _effect.View = Matrix.Identity;
            _effect.World = Matrix.Identity;

            // 保存原有状态
            var oldRasterizer = _gd.RasterizerState;
            var oldBlend = _gd.BlendState;
            var oldSampler = _gd.SamplerStates[0];
            var oldDepthStencil = _gd.DepthStencilState;

            _gd.RasterizerState = ScissorRasterizer;
            _gd.BlendState = BlendState.NonPremultiplied;
            _gd.SamplerStates[0] = ImageSampler;
            _gd.DepthStencilState = DepthStencilState.None;

            for (int i = 0; i < drawData.CmdListsCount; i++)
            {
                var list = drawData.CmdLists[i];
                int vtxCount = list.VtxBuffer.Size;
                int idxCount = list.IdxBuffer.Size;
                if (vtxCount <= 0 || idxCount <= 0) continue;

                // 确保缓冲足够大
                if (_vertexBuffer == null || _vertexBuffer.VertexCount < vtxCount)
                {
                    _vertexBuffer?.Dispose();
                    _vertexBuffer = new DynamicVertexBuffer(_gd, _vertexDeclaration, vtxCount, BufferUsage.WriteOnly);
                }
                if (_indexBuffer == null || _indexBuffer.IndexCount < idxCount)
                {
                    _indexBuffer?.Dispose();
                    _indexBuffer = new DynamicIndexBuffer(_gd, IndexElementSize.SixteenBits, idxCount, BufferUsage.WriteOnly);
                }

                // 上传顶点和索引
                var vertices = ReadVertices(list, vtxCount);
                var indices = ReadIndices(list, idxCount);
                _vertexBuffer.SetData(vertices, 0, vtxCount, SetDataOptions.Discard);
                _indexBuffer.SetData(indices, 0, idxCount, SetDataOptions.Discard);

                _gd.Indices = _indexBuffer;
                _gd.SetVertexBuffer(_vertexBuffer);

                int cmdCount = list.CmdBuffer.Size;
                for (int j = 0; j < cmdCount; j++)
                {
                    var cmd = list.CmdBuffer[j];
                    if (cmd.UserCallback != IntPtr.Zero) continue;

                    var texture = _resolveTexture(cmd.TextureId);
                    if (texture == null) continue;

                    // 剪裁矩形
                    float scaleX = io.DisplayFramebufferScale.X;
                    float scaleY = io.DisplayFramebufferScale.Y;
                    int clipX = (int)(cmd.ClipRect.X * scaleX);
                    int clipY = (int)(cmd.ClipRect.Y * scaleY);
                    int clipW = (int)((cmd.ClipRect.Z - cmd.ClipRect.X) * scaleX);
                    int clipH = (int)((cmd.ClipRect.W - cmd.ClipRect.Y) * scaleY);
                    int vpW = (int)fbWidth;
                    int vpH = (int)fbHeight;
                    if (clipX < 0) { clipW += clipX; clipX = 0; }
                    if (clipY < 0) { clipH += clipY; clipY = 0; }
                    if (clipX + clipW > vpW) clipW = vpW - clipX;
                    if (clipY + clipH > vpH) clipH = vpH - clipY;
                    if (clipW <= 0 || clipH <= 0) continue;

                    _gd.ScissorRectangle = new Rectangle(clipX, clipY, clipW, clipH);

                    _effect.Texture = texture;
                    foreach (var pass in _effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        int triangleCount = (int)cmd.ElemCount / 3;
                        _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, vtxCount,
                            (int)cmd.IdxOffset, triangleCount);
                    }
                }
            }

            // 恢复状态
            _gd.RasterizerState = oldRasterizer;
            _gd.BlendState = oldBlend;
            _gd.SamplerStates[0] = oldSampler;
            _gd.DepthStencilState = oldDepthStencil;
            _gd.SetVertexBuffer(null);
            _gd.Indices = null;
        }

        /// <summary>ImGui 顶点色（R|G&lt;&lt;8|B&lt;&lt;16|A&lt;&lt;24）→ XNA <see cref="Color"/>。</summary>
        private static Color ToXnaColor(uint c) => new(
            (byte)(c & 0xFF), (byte)((c >> 8) & 0xFF),
            (byte)((c >> 16) & 0xFF), (byte)((c >> 24) & 0xFF));

        /// <summary>把 ImDrawList 顶点缓冲原始字节读到宿主数组。</summary>
        private static unsafe ImDrawVertex[] ReadVertices(ImDrawListPtr list, int count)
        {
            var arr = new ImDrawVertex[count];
            if (count == 0) return arr;
            byte* src = (byte*)list.VtxBuffer.Data;
            fixed (void* dst = arr)
            {
                Buffer.MemoryCopy(src, dst, count * (long)VertexSize, count * (long)VertexSize);
            }
            return arr;
        }

        /// <summary>把 ImDrawList 索引缓冲原始字节读到宿主数组（ImDrawIdx = ushort）。</summary>
        private static unsafe ushort[] ReadIndices(ImDrawListPtr list, int count)
        {
            var arr = new ushort[count];
            if (count == 0) return arr;
            byte* src = (byte*)list.IdxBuffer.Data;
            fixed (void* dst = arr)
            {
                Buffer.MemoryCopy(src, dst, count * 2L, count * 2L);
            }
            return arr;
        }

        public void Dispose()
        {
            _vertexBuffer?.Dispose();
            _indexBuffer?.Dispose();
            _effect?.Dispose();
            _vertexDeclaration?.Dispose();
            _vertexBuffer = null;
            _indexBuffer = null;
            _effect = null;
            _vertexDeclaration = null;
        }
    }
}
