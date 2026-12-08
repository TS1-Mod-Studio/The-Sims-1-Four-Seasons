using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TS1RainOverlay;

internal sealed class GpuPrecipitationMask : IDisposable
{
    private const int Padding = 512;
    private WorldSnapshot? _anchor, _observed;
    private Region? _source;
    private Rectangle _bounds;
    private Size _viewport;
    private PointF _captureShift;
    private bool _cropped;
    private int _geometryKey;
    internal Bitmap? Image { get; private set; }

    internal RectangleF Prepare(Region? source, WorldSnapshot? snapshot, WorldSnapshot? live, Size viewport)
    {
        if (source == null || snapshot == null)
        {
            Dispose();
            return RectangleF.Empty;
        }

        PointF origin = (live != null && Compatible(snapshot, live) ? live : snapshot).Project(0, 0);
        PointF shift = PointF.Empty;
        bool newSource = !ReferenceEquals(_observed, snapshot) || !ReferenceEquals(_source, source);
        if (_anchor != null && (!newSource || Compatible(_anchor, snapshot)))
        {
            PointF anchor = _anchor.Project(0, 0);
            shift = new(origin.X - anchor.X, origin.Y - anchor.Y);
            bool insideCache = viewport == _viewport && (!_cropped ||
                (Math.Abs(shift.X - _captureShift.X) < Padding - 64 && Math.Abs(shift.Y - _captureShift.Y) < Padding - 64));
            if (insideCache && (!newSource || SameGeometry(_anchor, snapshot, anchor)))
            {
                _observed = snapshot;
                _source = source;
                return Shifted(shift);
            }
        }

        Dispose();
        _source = source;
        _observed = _anchor = snapshot;
        _viewport = viewport;
        _geometryKey = AutumnIndoorMaskKey.Of(snapshot, includeCamera: false);
        PointF snapshotOrigin = snapshot.Project(0, 0);
        shift = new(origin.X - snapshotOrigin.X, origin.Y - snapshotOrigin.Y);
        _captureShift = shift;
        RectangleF bounds = FogMaskRaster.PixelBounds(source);
        var limit = new RectangleF(-Padding - MathF.Floor(shift.X), -Padding - MathF.Floor(shift.Y),
            viewport.Width + 2 * Padding, viewport.Height + 2 * Padding);
        var clipped = RectangleF.Intersect(bounds, limit);
        _cropped = bounds != clipped;
        if (clipped.Width <= 0 || clipped.Height <= 0)
            return RectangleF.Empty;
        _bounds = Rectangle.Truncate(clipped);
        Image = new Bitmap(_bounds.Width, _bounds.Height, PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(Image);
        graphics.CompositingMode = CompositingMode.SourceCopy;
        graphics.TranslateTransform(-_bounds.X, -_bounds.Y);
        graphics.FillRegion(Brushes.White, source);
        return Shifted(shift);
    }

    private RectangleF Shifted(PointF shift) => Image == null ? RectangleF.Empty :
        new(_bounds.X + shift.X, _bounds.Y + shift.Y, _bounds.Width, _bounds.Height);

    private static bool Compatible(WorldSnapshot a, WorldSnapshot b) =>
        a.WorldIdentity == b.WorldIdentity && a.Level == b.Level && a.SameGroundAxes(b);

    private bool SameGeometry(WorldSnapshot anchor, WorldSnapshot current, PointF anchorOrigin)
    {
        if (_geometryKey != AutumnIndoorMaskKey.Of(current, includeCamera: false)) return false;
        var before = anchor.ObjectSprites ?? [];
        var after = current.ObjectSprites ?? [];
        if (before.Length != after.Length) return false;
        var origin = current.Project(0, 0);
        float dx = origin.X - anchorOrigin.X, dy = origin.Y - anchorOrigin.Y;
        float dz = current.View[14] - anchor.View[14];
        for (int i = 0; i < before.Length; i++)
        {
            var a = before[i];
            var b = after[i];
            if (!Near(a.Left + dx, b.Left) || !Near(a.Top + dy, b.Top) || !Near(a.Depth + dz, b.Depth))
                return false;
            if (a.WindowWall == null || b.WindowWall == null)
            {
                if (a.WindowWall != b.WindowWall) return false;
                continue;
            }
            if (!Near(a.WindowWall.Depth + dz, b.WindowWall.Depth) ||
                a.WindowWall.Polygon.Length != b.WindowWall.Polygon.Length)
                return false;
            for (int j = 0; j < a.WindowWall.Polygon.Length; j++)
            {
                var p = a.WindowWall.Polygon[j];
                var q = b.WindowWall.Polygon[j];
                if (!Near(p.X + dx, q.X) || !Near(p.Y + dy, q.Y)) return false;
            }
        }
        return true;
    }

    private static bool Near(float a, float b) => Math.Abs(a - b) <= .02f;

    public void Dispose()
    {
        Image?.Dispose();
        Image = null;
        _anchor = _observed = null;
        _source = null;
    }
}

internal sealed partial class WeatherGpu
{
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern int WeatherGpuIndoorMask(IntPtr renderer, IntPtr pixels, int width, int height, float x, float y);

    private readonly GpuPrecipitationMask _precipitationMask = new();
    private RectangleF _precipitationBounds;
    private Bitmap? _uploadedPrecipitationMask;
    private bool _separateIndoorMask, _indoorMaskActive;

    internal void PrepareIndoorMask(Region? region, WorldSnapshot? snapshot, WorldSnapshot? live, Size viewport) =>
        _precipitationBounds = _precipitationMask.Prepare(region, snapshot, live, viewport);

    private void SubmitIndoorMask()
    {
        var image = _separateIndoorMask ? _precipitationMask.Image : null;
        if (image == null && !_indoorMaskActive) return;
        BitmapData? bits = null;
        try
        {
            if (image != null && !ReferenceEquals(image, _uploadedPrecipitationMask))
                bits = image.LockBits(new(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            Check(WeatherGpuIndoorMask(_renderer, bits?.Scan0 ?? IntPtr.Zero, image?.Width ?? 0, image?.Height ?? 0,
                _precipitationBounds.X, _precipitationBounds.Y));
            _uploadedPrecipitationMask = image;
            _indoorMaskActive = image != null;
        }
        finally
        {
            if (bits != null) image!.UnlockBits(bits);
        }
    }
}
