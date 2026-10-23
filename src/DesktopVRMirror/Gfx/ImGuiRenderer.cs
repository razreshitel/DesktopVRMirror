using System.Numerics;
using System.Runtime.CompilerServices;
using Hexa.NET.ImGui;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace DesktopVRMirror.Gfx;

// Dear ImGui 1.92 D3D11 renderer
sealed unsafe class ImGuiRenderer : IDisposable
{
    const string Shader = @"
cbuffer cb : register(b0) { float4x4 proj; };
struct VSI { float2 pos : POSITION; float2 uv : TEXCOORD0; float4 col : COLOR0; };
struct PSI { float4 pos : SV_POSITION; float4 col : COLOR0; float2 uv : TEXCOORD0; };
PSI vs(VSI i) { PSI o; o.pos = mul(proj, float4(i.pos, 0, 1)); o.col = i.col; o.uv = i.uv; return o; }
sampler s0; Texture2D t0;
float4 ps(PSI i) : SV_Target { return i.col * t0.Sample(s0, i.uv); }";

    readonly ID3D11Device _dev;
    readonly ID3D11DeviceContext _ctx;
    readonly ID3D11VertexShader _vs;
    readonly ID3D11PixelShader _ps;
    readonly ID3D11InputLayout _layout;
    readonly ID3D11Buffer _cb;
    readonly ID3D11SamplerState _sampler;
    readonly ID3D11BlendState _blend;
    readonly ID3D11RasterizerState _raster;
    readonly ID3D11DepthStencilState _depth;
    ID3D11Buffer? _vb, _ib;
    int _vbSize, _ibSize;
    readonly Dictionary<ulong, (ID3D11Texture2D tex, ID3D11ShaderResourceView srv)> _textures = new();
    ulong _nextTexId = 1;
    readonly Dictionary<long, (ulong id, long frame)> _images = new();
    long _frame;

    // renderer of the surface being drawn
    [ThreadStatic] internal static ImGuiRenderer? Current;

    public ImGuiRenderer(ID3D11Device dev, ID3D11DeviceContext ctx)
    {
        _dev = dev;
        _ctx = ctx;

        var vsb = Compiler.Compile(Shader, "vs", "imgui", "vs_4_0");
        var psb = Compiler.Compile(Shader, "ps", "imgui", "ps_4_0");
        _vs = dev.CreateVertexShader(vsb.Span);
        _ps = dev.CreatePixelShader(psb.Span);
        _layout = dev.CreateInputLayout(new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32_Float, 0, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 8, 0),
            new InputElementDescription("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0),
        }, vsb.Span);

        _cb = dev.CreateBuffer(new BufferDescription(64, BindFlags.ConstantBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        _sampler = dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp));

        var blend = new BlendDescription();
        blend.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = true,
            SourceBlend = Blend.SourceAlpha,
            DestinationBlend = Blend.InverseSourceAlpha,
            BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = Blend.One,
            DestinationBlendAlpha = Blend.InverseSourceAlpha,
            BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All,
        };
        _blend = dev.CreateBlendState(blend);
        _raster = dev.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { ScissorEnable = true, DepthClipEnable = true });
        _depth = dev.CreateDepthStencilState(new DepthStencilDescription(false, DepthWriteMask.Zero, ComparisonFunction.Always));
    }

    public static void ConfigureIo(ImGuiIOPtr io)
    {
        io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures | ImGuiBackendFlags.RendererHasVtxOffset;
    }

    internal ImTextureRef ImageRef(Contracts.ImageData img)
    {
        if (!_images.TryGetValue(img.Key, out var e))
        {
            ID3D11Texture2D t;
            fixed (byte* px = img.Rgba)
                t = _dev.CreateTexture2D(new Texture2DDescription
                {
                    Width = (uint)img.Width,
                    Height = (uint)img.Height,
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = Format.R8G8B8A8_UNorm,
                    SampleDescription = new SampleDescription(1, 0),
                    Usage = ResourceUsage.Immutable,
                    BindFlags = BindFlags.ShaderResource,
                }, new SubresourceData((IntPtr)px, (uint)img.Width * 4));
            var id = _nextTexId++;
            _textures[id] = (t, _dev.CreateShaderResourceView(t));
            e = (id, 0);
        }
        _images[img.Key] = (e.id, _frame);
        return new ImTextureRef(null, new ImTextureID(e.id));
    }

    // unused for 600 frames
    void EvictImages()
    {
        foreach (var (key, e) in _images.ToList())
        {
            if (_frame - e.frame < 600) continue;
            _images.Remove(key);
            if (_textures.Remove(e.id, out var t))
            {
                t.srv.Dispose();
                t.tex.Dispose();
            }
        }
    }

    public void Render(ImDrawDataPtr data, ID3D11RenderTargetView rtv, int width, int height, Color4 clear)
    {
        if (++_frame % 120 == 0) EvictImages();
        UpdateTextures(data);
        _ctx.OMSetRenderTargets(rtv);
        _ctx.ClearRenderTargetView(rtv, clear);
        if (data.TotalVtxCount == 0) return;

        EnsureBuffers(data.TotalVtxCount, data.TotalIdxCount);
        var vmap = _ctx.Map(_vb!, MapMode.WriteDiscard);
        var imap = _ctx.Map(_ib!, MapMode.WriteDiscard);
        var vdst = (ImDrawVert*)vmap.DataPointer;
        var idst = (ushort*)imap.DataPointer;
        for (int n = 0; n < data.CmdListsCount; n++)
        {
            var list = data.CmdLists[n];
            Unsafe.CopyBlock(vdst, list.VtxBuffer.Data, (uint)(list.VtxBuffer.Size * sizeof(ImDrawVert)));
            Unsafe.CopyBlock(idst, list.IdxBuffer.Data, (uint)(list.IdxBuffer.Size * sizeof(ushort)));
            vdst += list.VtxBuffer.Size;
            idst += list.IdxBuffer.Size;
        }
        _ctx.Unmap(_vb!);
        _ctx.Unmap(_ib!);

        var pos = data.DisplayPos;
        var size = data.DisplaySize;
        var proj = Matrix4x4.CreateOrthographicOffCenter(pos.X, pos.X + size.X, pos.Y + size.Y, pos.Y, -1, 1);
        var cmap = _ctx.Map(_cb, MapMode.WriteDiscard);
        *(Matrix4x4*)cmap.DataPointer = proj;
        _ctx.Unmap(_cb);

        _ctx.RSSetViewport(0, 0, width, height);
        _ctx.IASetInputLayout(_layout);
        _ctx.IASetVertexBuffer(0, _vb!, (uint)sizeof(ImDrawVert));
        _ctx.IASetIndexBuffer(_ib!, Format.R16_UInt, 0);
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _ctx.VSSetShader(_vs);
        _ctx.VSSetConstantBuffer(0, _cb);
        _ctx.PSSetShader(_ps);
        _ctx.PSSetSampler(0, _sampler);
        _ctx.GSSetShader(null);
        _ctx.OMSetBlendState(_blend);
        _ctx.OMSetDepthStencilState(_depth);
        _ctx.RSSetState(_raster);

        int vtxOff = 0, idxOff = 0;
        for (int n = 0; n < data.CmdListsCount; n++)
        {
            var list = data.CmdLists[n];
            for (int c = 0; c < list.CmdBuffer.Size; c++)
            {
                var cmd = list.CmdBuffer[c];
                if (cmd.UserCallback != null) continue;
                var clip = cmd.ClipRect;
                int l = (int)(clip.X - pos.X), t = (int)(clip.Y - pos.Y), r = (int)(clip.Z - pos.X), b = (int)(clip.W - pos.Y);
                if (r <= l || b <= t) continue;
                _ctx.RSSetScissorRect(l, t, r - l, b - t);
                var texId = (ulong)cmd.GetTexID().Handle;
                if (_textures.TryGetValue(texId, out var tx)) _ctx.PSSetShaderResource(0, tx.srv);
                _ctx.DrawIndexed(cmd.ElemCount, (uint)(cmd.IdxOffset + idxOff), (int)(cmd.VtxOffset + vtxOff));
            }
            vtxOff += list.VtxBuffer.Size;
            idxOff += list.IdxBuffer.Size;
        }
    }

    void EnsureBuffers(int vtx, int idx)
    {
        if (_vb == null || _vbSize < vtx)
        {
            _vb?.Dispose();
            _vbSize = vtx + 5000;
            _vb = _dev.CreateBuffer(new BufferDescription((uint)(_vbSize * sizeof(ImDrawVert)), BindFlags.VertexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        }
        if (_ib == null || _ibSize < idx)
        {
            _ib?.Dispose();
            _ibSize = idx + 10000;
            _ib = _dev.CreateBuffer(new BufferDescription((uint)(_ibSize * sizeof(ushort)), BindFlags.IndexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        }
    }

    void UpdateTextures(ImDrawDataPtr data)
    {
        var list = data.Handle->Textures;
        if (list == null) return;
        for (int i = 0; i < list->Size; i++)
        {
            var tex = list->Data[i];
            switch (tex.Status)
            {
                case ImTextureStatus.WantCreate:
                case ImTextureStatus.WantUpdates:
                    Upload(tex);
                    break;
                case ImTextureStatus.WantDestroy when tex.UnusedFrames > 0:
                    var id = (ulong)tex.GetTexID().Handle;
                    if (_textures.Remove(id, out var t))
                    {
                        t.srv.Dispose();
                        t.tex.Dispose();
                    }
                    tex.SetTexID(new ImTextureID(0));
                    tex.SetStatus(ImTextureStatus.Destroyed);
                    break;
            }
        }
    }

    void Upload(ImTextureDataPtr tex)
    {
        var id = (ulong)tex.GetTexID().Handle;
        if (tex.Status == ImTextureStatus.WantCreate || !_textures.ContainsKey(id))
        {
            var t = _dev.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)tex.Width,
                Height = (uint)tex.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.R8G8B8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Default,
                BindFlags = BindFlags.ShaderResource,
            });
            var srv = _dev.CreateShaderResourceView(t);
            id = _nextTexId++;
            _textures[id] = (t, srv);
            tex.SetTexID(new ImTextureID(id));
            Write(t, tex, 0, 0, tex.Width, tex.Height);
        }
        else
        {
            var r = tex.UpdateRect;
            Write(_textures[id].tex, tex, r.X, r.Y, r.W, r.H);
        }
        tex.SetStatus(ImTextureStatus.Ok);
    }

    void Write(ID3D11Texture2D t, ImTextureDataPtr tex, int x, int y, int w, int h)
    {
        if (w <= 0 || h <= 0) return;
        var box = new Box(x, y, 0, x + w, y + h, 1);
        _ctx.UpdateSubresource(t, 0, box, (IntPtr)tex.GetPixelsAt(x, y), (uint)tex.GetPitch(), 0);
    }

    public void Dispose()
    {
        foreach (var t in _textures.Values)
        {
            t.srv.Dispose();
            t.tex.Dispose();
        }
        _textures.Clear();
        _vb?.Dispose();
        _ib?.Dispose();
        _vs.Dispose();
        _ps.Dispose();
        _layout.Dispose();
        _cb.Dispose();
        _sampler.Dispose();
        _blend.Dispose();
        _raster.Dispose();
        _depth.Dispose();
    }
}
