using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace TS1RainOverlay;

internal sealed record FogMaskRasterUpdate(Rectangle Bounds, Rectangle Area, bool Full, byte[] Alpha, int[] Pixels)
{
    internal static FogMaskRasterUpdate Create(Region region, Region? previous, Rectangle previousBounds)
    {
        var bounds = Rectangle.Truncate(FogMaskRaster.PixelBounds(region));
        bool full = previous == null || previousBounds != bounds;
        var area = bounds;
        if (!full)
        {
            using var difference = previous!.Clone();
            difference.Xor(region);
            area = Rectangle.Truncate(FogMaskRaster.PixelBounds(difference));
            if (area.Width > 0 && area.Height > 0)
                area = Rectangle.Intersect(bounds, Rectangle.Inflate(area, 1, 1));
        }
        if (area.Width <= 0 || area.Height <= 0) return new(bounds, Rectangle.Empty, full, [], []);

        using var local = full ? null : region.Clone();
        local?.Intersect(area);
        var alpha = FogMaskRaster.Coverage(local ?? region, area, area.Width, area.Height);
        var pixels = new int[alpha.Length];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (int)(alpha[i] * 0x01010101u);
        return new(bounds, area, full, alpha, pixels);
    }
}

internal sealed class FogGpuMask : IDisposable
{
    private Region? _source;
    internal int[] Pixels { get; private set; } = [];
    internal byte[] Alpha { get; private set; } = [];
    internal int Width => (int)Bounds.Width;
    internal int Height => (int)Bounds.Height;
    internal RectangleF Bounds { get; private set; }
    internal long Version { get; private set; }
    internal FogMaskRasterUpdate? Patch { get; private set; }

    internal void Prepare(Region allowed)
    {
        if (ReferenceEquals(_source, allowed)) return;
        Apply(FogMaskRasterUpdate.Create(allowed, null, Rectangle.Empty));
        _source = allowed;
    }

    internal void Apply(FogMaskRasterUpdate update)
    {
        if (update.Full)
        {
            Bounds = update.Bounds;
            Alpha = update.Alpha;
            Pixels = update.Pixels;
            Patch = null;
        }
        else
        {
            if (update.Area.IsEmpty) return;
            int left = update.Area.Left - update.Bounds.Left;
            int top = update.Area.Top - update.Bounds.Top;
            for (int y = 0; y < update.Area.Height; y++)
            {
                int src = y * update.Area.Width, dst = (top + y) * Width + left;
                update.Alpha.AsSpan(src, update.Area.Width).CopyTo(Alpha.AsSpan(dst));
                update.Pixels.AsSpan(src, update.Area.Width).CopyTo(Pixels.AsSpan(dst));
            }
            Patch = update;
        }
        _source = null;
        Version++;
    }

    internal void Clear()
    {
        _source = null;
        Bounds = RectangleF.Empty;
        Alpha = [];
        Pixels = [];
        Patch = null;
        Version++;
    }

    public void Dispose() => Clear();
}

internal sealed partial class WeatherGpu
{
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int WeatherGpuTextureRegion(IntPtr renderer, int slot, IntPtr pixels, int x, int y, int width, int height);

    private bool _canPatchFogTexture = true;
    internal int FogTexturePatchUploads { get; private set; }

    private unsafe bool UploadFogPatch(FogGpuMask mask)
    {
        if (!Ready || !_canPatchFogTexture || mask.Patch is not {} patch ||
            !_textures.TryGetValue(0, out var previous) || !ReferenceEquals(previous.Identity, mask) ||
            previous.Version != mask.Version - 1)
            return false;
        try
        {
            fixed (int* pixels = patch.Pixels)
                Check(WeatherGpuTextureRegion(_renderer, 0, (IntPtr)pixels, patch.Area.Left - patch.Bounds.Left,
                    patch.Area.Top - patch.Bounds.Top, patch.Area.Width, patch.Area.Height));
            _textures[0] = (mask, mask.Version);
            EffectTextureUploads++;
            FogTexturePatchUploads++;
        }
        catch (EntryPointNotFoundException)
        {
            _canPatchFogTexture = false;
            return false;
        }
        catch (Exception error) when (Expected(error))
        {
            Failed(error);
        }
        return true;
    }
}
