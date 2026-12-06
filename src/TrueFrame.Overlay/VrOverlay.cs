using Valve.VR;
using Vortice.Direct3D11;

namespace TrueFrame.Overlay;

/// <summary>One SteamVR overlay. Must only be used from the thread that owns the <see cref="VrSession"/>.</summary>
public sealed class VrOverlay
{

    private readonly CVROverlay _api;
    private readonly GpuDevice? _gpu;
    private ID3D11Texture2D? _texture;
    private int _textureWidth;
    private int _textureHeight;
    private int _width = 1;
    private int _height = 1;
    private bool _shown;

    internal VrOverlay(CVROverlay api, GpuDevice? gpu, ulong handle)
    {
        _api = api;
        _gpu = gpu;
        Handle = handle;

        // Both Skia and Avalonia produce premultiplied pixels; SteamVR assumes straight alpha unless told.
        api.SetOverlayFlag(handle, VROverlayFlags.IsPremultiplied, true);
    }

    internal ulong Handle { get; }

    public float WidthMeters { get; private set; } = 1f;

    /// <summary>Width divided by height of the current texture.</summary>
    public float Aspect => _width / (float)_height;

    public float HeightMeters => WidthMeters / Aspect;

    /// <summary>
    /// Give the texture smaller copies of itself (mipmaps). For a picture that can be far larger than
    /// it appears in the headset; set before the first pixels are shown.
    /// </summary>
    public bool Mipmaps { get; set; }

    /// <summary>
    /// Hands SteamVR a copy of the pixels (<c>SetOverlayRaw</c>) instead of a Direct3D texture. For
    /// small content that is set once per connection: a texture that is sent a single time can fail
    /// to arrive, and such content has no later frame to make up for it.
    /// </summary>
    /// <remarks>
    /// Every such call takes a block of shared memory that SteamVR keeps until the connection ends,
    /// and it refuses the call once 200 are held. Content with several looks therefore puts them all
    /// in one texture and picks one with <see cref="ShowTextureCell"/>.
    /// </remarks>
    public bool CopyPixels { get; set; }

    public bool IsVisible => _api.IsOverlayVisible(Handle);

    /// <summary>
    /// Shows top-down RGBA8888 pixels on the overlay. The pixels go into a Direct3D texture that is kept
    /// and rewritten in place: <c>SetOverlayRaw</c> makes SteamVR rebuild its texture on every call,
    /// which shows up as flicker when the content changes often.
    /// </summary>
    public void SetPixels(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (rgba.Length < width * height * 4)
        {
            throw new ArgumentException("The pixel buffer is smaller than width x height x 4.", nameof(rgba));
        }

        if (_gpu is null || CopyPixels)
        {
            SetPixelsRaw(rgba, width, height);
        }
        else
        {
            ID3D11Texture2D? retired = null;
            if (_texture is null || _renew || width != _textureWidth || height != _textureHeight)
            {
                _renew = false;
                retired = _texture;
                _texture = _gpu.CreateTexture(width, height, Mipmaps);
                _textureWidth = width;
                _textureHeight = height;
            }

            _gpu.Write(_texture, rgba, width, Mipmaps);
            var texture = new Texture_t
            {
                handle = _texture.NativePointer,
                eType = ETextureType.DirectX,
                eColorSpace = EColorSpace.Auto,
            };
            var error = _api.SetOverlayTexture(Handle, ref texture);
            retired?.Dispose();
            if (error != EVROverlayError.None && Mipmaps)
            {
                // SteamVR did not take a texture with mipmaps: go on without them.
                Mipmaps = false;
                _texture.Dispose();
                _texture = null;
                SetPixels(rgba, width, height);
                return;
            }

            VrSession.Check(_api, error, "show a texture");
        }

        if (width != _width || height != _height)
        {
            _width = width;
            _height = height;
        }
    }

    /// <summary>
    /// Hands the current texture to SteamVR once more. SteamVR takes its copy when the texture is set,
    /// which can be before the graphics card has finished the write that preceded it; the overlay would
    /// then keep showing the frame before until the next one is sent. Setting it again a moment later
    /// makes sure the last frame of a burst arrives.
    /// </summary>
    public void ResendTexture()
    {
        if (_gpu is not null && _texture is not null)
        {
            var texture = new Texture_t
            {
                handle = _texture.NativePointer,
                eType = ETextureType.DirectX,
                eColorSpace = EColorSpace.Auto,
            };
            VrSession.Check(_api, _api.SetOverlayTexture(Handle, ref texture), "show a texture");
        }
    }

    /// <summary>
    /// Makes the next frame go into a new texture instead of the one SteamVR already has. For when a
    /// frame did not arrive although it was sent and sent again: a new texture is taken in afresh.
    /// </summary>
    public void RenewTexture() => _renew = true;

    private bool _renew;

    public void SetPixels(PhotoTexture texture) => SetPixels(texture.Pixels, texture.Width, texture.Height);

    /// <summary>
    /// Uploads pixels with <c>SetOverlayRaw</c>, which makes SteamVR build a texture of its own on every
    /// call. Only meant for content that is set once in a while; see <see cref="CopyPixels"/>.
    /// </summary>
    private unsafe void SetPixelsRaw(ReadOnlySpan<byte> rgba, int width, int height)
    {
        fixed (byte* pixels = rgba)
        {
            VrSession.Check(_api, _api.SetOverlayRaw(Handle, (IntPtr)pixels, (uint)width, (uint)height, 4), "upload a texture");
        }
    }

    internal void ReleaseTexture()
    {
        _texture?.Dispose();
        _texture = null;
    }

    public void SetWidthMeters(float width)
    {
        if (Math.Abs(width - WidthMeters) > 1e-4f)
        {
            WidthMeters = width;
            _api.SetOverlayWidthInMeters(Handle, width);
        }
    }

    /// <summary>Shows only the top left part of the texture, <paramref name="width"/> by <paramref name="height"/> pixels of it.</summary>
    public void ShowTexturePart(int width, int height)
    {
        var bounds = new VRTextureBounds_t { uMin = 0, vMin = 0, uMax = width / (float)_width, vMax = height / (float)_height };
        _api.SetOverlayTextureBounds(Handle, ref bounds);
    }

    /// <summary>
    /// Shows one of <paramref name="count"/> equal pictures that lie side by side in the texture,
    /// counted from the left. Changing the picture this way sends nothing to SteamVR but four numbers.
    /// </summary>
    public void ShowTextureCell(int index, int count)
    {
        var bounds = new VRTextureBounds_t { uMin = index / (float)count, vMin = 0, uMax = (index + 1) / (float)count, vMax = 1 };
        _api.SetOverlayTextureBounds(Handle, ref bounds);
    }

    /// <summary>Opacity of the whole overlay, from 0 (invisible) to 1.</summary>
    public void SetAlpha(float alpha)
    {
        if (Math.Abs(alpha - _alpha) > 1e-3f)
        {
            _alpha = alpha;
            _api.SetOverlayAlpha(Handle, alpha);
        }
    }

    private float _alpha = 1f;

    /// <summary>Overlays with a higher order are drawn on top of overlays with a lower one.</summary>
    public void SetSortOrder(uint order) => _api.SetOverlaySortOrder(Handle, order);

    public void SetVisible(bool visible)
    {
        if (_shown == visible)
        {
            return;
        }

        _shown = visible;
        if (visible)
        {
            _api.ShowOverlay(Handle);
        }
        else
        {
            _api.HideOverlay(Handle);
        }
    }

    /// <summary>Places the overlay in the standing tracking space. <paramref name="matrix"/> is a row-major 3x4 matrix.</summary>
    public void SetTransform(ReadOnlySpan<float> matrix)
    {
        var m = VrSession.ToMatrix(matrix);
        _api.SetOverlayTransformAbsolute(Handle, ETrackingUniverseOrigin.TrackingUniverseStanding, ref m);
    }

    /// <summary>
    /// Fixes the overlay to a tracked device such as a controller, so it moves with it.
    /// <paramref name="matrix"/> is the row-major 3x4 pose of the overlay relative to the device.
    /// </summary>
    public void AttachTo(uint deviceIndex, ReadOnlySpan<float> matrix)
    {
        var m = VrSession.ToMatrix(matrix);
        _api.SetOverlayTransformTrackedDeviceRelative(Handle, deviceIndex, ref m);
    }
}
