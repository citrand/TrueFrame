using Valve.VR;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace TrueFrame.Overlay;

/// <summary>
/// Direct3D 11 device for overlay textures. It has to live on the adapter SteamVR's compositor uses;
/// SteamVR cannot read textures that were created on another GPU.
/// </summary>
internal sealed class GpuDevice : IDisposable
{
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;

    private GpuDevice(ID3D11Device device, ID3D11DeviceContext context)
    {
        _device = device;
        _context = context;
    }

    public static GpuDevice? TryCreate(CVRSystem system)
    {
        try
        {
            var adapterIndex = 0;
            system.GetDXGIOutputInfo(ref adapterIndex);

            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            if (factory.EnumAdapters1((uint)Math.Max(adapterIndex, 0), out var adapter).Failure || adapter is null)
            {
                return null;
            }

            using (adapter)
            {
                var result = D3D11.D3D11CreateDevice(
                    adapter,
                    DriverType.Unknown,
                    DeviceCreationFlags.BgraSupport,
                    [FeatureLevel.Level_11_0],
                    out ID3D11Device? device,
                    out ID3D11DeviceContext? context);

                if (result.Failure || device is null || context is null)
                {
                    device?.Dispose();
                    context?.Dispose();
                    return null;
                }

                return new GpuDevice(device, context);
            }
        }
        catch (Exception)
        {
            // No usable Direct3D 11: the caller falls back to SetOverlayRaw.
            return null;
        }
    }

    /// <summary>
    /// With <paramref name="mipmaps"/> the texture gets a full chain of smaller copies, which keeps a
    /// large picture from shimmering when it is shown much smaller than it is.
    /// </summary>
    public ID3D11Texture2D CreateTexture(int width, int height, bool mipmaps = false) =>
        _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = mipmaps ? 0u : 1u,
            ArraySize = 1,
            Format = Format.R8G8B8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = mipmaps ? BindFlags.ShaderResource | BindFlags.RenderTarget : BindFlags.ShaderResource,
            MiscFlags = mipmaps ? ResourceOptionFlags.GenerateMips : ResourceOptionFlags.None,
        });

    /// <summary>Replaces the whole texture with top-down RGBA8888 pixels.</summary>
    public void Write(ID3D11Texture2D texture, ReadOnlySpan<byte> rgba, int width, bool mipmaps = false)
    {
        _context.UpdateSubresource(rgba, texture, 0, (uint)(width * 4), 0);
        if (mipmaps)
        {
            using var view = _device.CreateShaderResourceView(texture);
            _context.GenerateMips(view);
        }

        _context.Flush();
    }

    public void Dispose()
    {
        _context.Dispose();
        _device.Dispose();
    }
}
