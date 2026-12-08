using System.Drawing.Drawing2D;

namespace TS1RainOverlay;

// The worker owns all GDI regions it operates on. The renderer keeps the last
// accepted region and texture while a new sample is being prepared.
internal sealed class FogMaskCache : IDisposable
{
    private readonly AutumnBackgroundWork<Build> _work = new();
    private WorldSnapshot? _sample;
    private Region? _comparison;
    private long _generation, _sampleTime;
    internal WorldSnapshot? Anchor { get; private set; }
    internal Region? Region { get; private set; }
    internal FogGpuMask Raster { get; } = new();

    internal void Update(WorldSnapshot? sample, bool requested, long now)
    {
        if (sample == null || (Anchor != null && !SameView(sample, Anchor))) Reset();
        if (_work.TryTake(out var result) && result != null)
        {
            using (result)
            {
                if (sample != null && result.Generation == _generation && SameView(sample, result.Anchor))
                {
                    if (result.Update.Full || !result.Update.Area.IsEmpty)
                    {
                        Raster.Apply(result.Update);
                        Region?.Dispose();
                        Region = result.TakeRegion();
                    }
                    Anchor = result.Anchor;
                    _sample = result.Sample;
                    _sampleTime = result.SampleTime;
                    _comparison = result.TakeComparison();
                }
            }
        }

        if (!requested || sample?.FogFurnitureSprites == null || _work.Busy) return;
        bool reanchor = Anchor == null || FogMaskRaster.NeedsRefresh(sample, Anchor);
        if (!reanchor && _comparison != null && !NeedsUpdate(sample, now)) return;
        var anchor = reanchor ? sample : Anchor!;
        var previous = _comparison;
        _comparison = null;
        var bounds = reanchor ? Rectangle.Empty : Rectangle.Truncate(Raster.Bounds);
        long generation = _generation;
        if (!_work.Start(() => Build.Create(generation, now, sample, anchor, previous, bounds))) previous?.Dispose();
    }

    private bool NeedsUpdate(WorldSnapshot current, long now) =>
        _sample is not {} previous || now - _sampleTime >= 3000 ||
        (!ReferenceEquals(current, previous) &&
         (FogFurnitureRefresh.Changed(current, previous) ||
          !current.Rooms.AsSpan().SequenceEqual(previous.Rooms) ||
          !(current.LowerFlags ?? current.Flags).AsSpan().SequenceEqual(previous.LowerFlags ?? previous.Flags) ||
          !current.Walls.AsSpan().SequenceEqual(previous.Walls)));

    private static bool SameView(WorldSnapshot current, WorldSnapshot previous) =>
        current.WorldIdentity == previous.WorldIdentity && current.Level == previous.Level &&
        current.WallsDown == previous.WallsDown && current.Cutaway == previous.Cutaway &&
        current.RoofVisible == previous.RoofVisible && current.SameGroundAxes(previous);

    internal static bool CoversViewport(PointF displacement) =>
        Math.Abs(displacement.X) <= FogMaskRaster.Overscan - 1 &&
        Math.Abs(displacement.Y) <= FogMaskRaster.Overscan - 1;

    internal void Reset()
    {
        _generation++;
        _sample = Anchor = null;
        _comparison?.Dispose();
        _comparison = null;
        Region?.Dispose();
        Region = null;
        Raster.Clear();
    }

    public void Dispose()
    {
        _work.Dispose();
        Reset();
    }

    private sealed class Build(long generation, long sampleTime, WorldSnapshot sample,
        WorldSnapshot anchor, Region region, Region comparison, FogMaskRasterUpdate update) : IDisposable
    {
        internal long Generation => generation;
        internal long SampleTime => sampleTime;
        internal WorldSnapshot Sample => sample;
        internal WorldSnapshot Anchor => anchor;
        internal FogMaskRasterUpdate Update => update;
        private Region? _region = region;
        private Region? _comparison = comparison;

        internal Region TakeRegion()
        {
            var value = _region!;
            _region = null;
            return value;
        }

        internal Region TakeComparison()
        {
            var value = _comparison!;
            _comparison = null;
            return value;
        }

        internal static Build Create(long generation, long time, WorldSnapshot sample, WorldSnapshot anchor,
            Region? previous, Rectangle bounds)
        {
            using var prior = previous;
            var projected = ProjectAtAnchor(sample, anchor);
            var region = GameWorldReader.CreateFogAtmosphereRegion(projected);
            try
            {
                region.Intersect(FogFieldDomain.ScreenBounds(anchor));
                var update = FogMaskRasterUpdate.Create(region, previous, bounds);
                return new(generation, time, sample, anchor, region, region.Clone(), update);
            }
            catch
            {
                region.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            _region?.Dispose();
            _comparison?.Dispose();
        }
    }

    private static WorldSnapshot ProjectAtAnchor(WorldSnapshot sample, WorldSnapshot anchor)
    {
        var portals = (sample.ObjectSprites ?? []).Where(sprite => sprite.WindowWall != null);
        var sprites = portals.Concat(sample.FogFurnitureSprites ?? []);
        if (ReferenceEquals(sample, anchor)) return sample with { ObjectSprites = sprites.ToArray() };

        var from = sample.Project(0, 0);
        var to = anchor.Project(0, 0);
        float dx = to.X - from.X, dy = to.Y - from.Y, dz = anchor.View[14] - sample.View[14];
        NativeObjectSprite Translate(NativeObjectSprite sprite) => sprite with
        {
            Left = sprite.Left + dx, Top = sprite.Top + dy, Depth = sprite.Depth + dz,
            WindowWall = sprite.WindowWall is not {} wall ? null : wall with
            {
                Polygon = wall.Polygon.Select(point => new PointF(point.X + dx, point.Y + dy)).ToArray(),
                Depth = wall.Depth + dz
            }
        };
        return sample with { View = anchor.View, Projection = anchor.Projection, ObjectSprites = sprites.Select(Translate).ToArray() };
    }
}
