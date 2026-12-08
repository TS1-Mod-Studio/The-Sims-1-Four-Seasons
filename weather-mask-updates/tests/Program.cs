using System.Drawing.Drawing2D;
using TS1RainOverlay;

internal static class Program
{
    private static int checks;
    private static void Check(bool success, string description)
    {
        checks++;
        if (!success) throw new Exception(description);
    }

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        FogMaskUpdate();
        IndoorMaskPan();
        Console.WriteLine($"PASS {checks} GPU mask checks");
    }

    static WorldSnapshot World(int w=800,int h=500)=>new(new byte[8192],new byte[4096],new byte[57344],new byte[16384],
        [1,0,0,0,0,0,1,0,0,1,0,0,-96,-96,0,1],[.009f,0,0,0,0,.009f,0,0,0,0,1,0,0,0,0,1],w,h,1,false,false,false,NativeZoom:3);
    static void FogMaskUpdate()
    {
        const int width = 400, height = 300;
        using var oldRegion = new Region(new Rectangle(0, 0, width, height));
        using var window = new GraphicsPath();
        window.AddPolygon([new PointF(80.25f, 90.75f), new(114.5f, 103.25f), new(94.75f, 134.5f)]);
        oldRegion.Exclude(window);
        using var newRegion = oldRegion.Clone();
        newRegion.Union(window);
        using var nextWindow = new GraphicsPath();
        nextWindow.AddPolygon([new PointF(87.5f, 87.5f), new(119.25f, 107.75f), new(96, 139.25f)]);
        newRegion.Exclude(nextWindow);
        using var mask = new FogGpuMask();
        mask.Prepare(oldRegion);
        var oldBounds = Rectangle.Truncate(mask.Bounds);
        var patch = FogMaskRasterUpdate.Create(newRegion, oldRegion, oldBounds);
        Check(!patch.Full && !patch.Area.IsEmpty && patch.Pixels.Length < (width * height) / 10,
            "a changed silhouette rasterizes only its local extent");

        using var front = new AutumnLayeredSurface();
        front.GetBitmap(width, height);
        using var gpu = new WeatherGpu();
        int[] Draw(FogGpuMask source, PointF shift)
        {
            Check(gpu.Begin(width, height, height, 1), gpu.Failure);
            gpu.LotMask(source, shift);
            gpu.Clouds(40);
            Check(gpu.Present(front.Pixels, null, 0, false, IntPtr.Zero, 0, 0, false), gpu.Failure);
            gpu.WaitForTest();
            return gpu.ReadbackForTest();
        }

        Draw(mask, PointF.Empty);
        mask.Apply(patch);
        using var reference = new FogGpuMask();
        reference.Prepare(newRegion);
        Check(mask.Alpha.AsSpan().SequenceEqual(reference.Alpha), "partial mask alpha matches a full subpixel raster");
        var shifted = new PointF(20, -8);
        var updated = Draw(mask, shifted);
        Check(gpu.FogTexturePatchUploads == 1, "the native renderer received one rectangular subresource update");
        Check(updated.AsSpan().SequenceEqual(Draw(reference, shifted)), "partial GPU update matches a full texture after panning");
        var unchanged = FogMaskRasterUpdate.Create(newRegion, newRegion, oldBounds);
        Check(!unchanged.Full && unchanged.Area.IsEmpty, "identical geometry does not touch the texture");

        using var larger = newRegion.Clone();
        larger.Union(new Rectangle(width, 0, 10, height));
        Check(FogMaskRasterUpdate.Create(larger, newRegion, oldBounds).Full,
            "the mask can grow when the covered extent changes");

        using var cache = new FogMaskCache();
        var fixture = new NativeObjectSprite(129, new(40, 40, [new(0, 0, 40, 40)]),
            90, 90, 1, false, 0, FogFurniture: true);
        var world = World(width, height) with { WorldIdentity = 1, FogFurnitureSprites = [fixture] };
        cache.Update(world, true, 0);
        Check(cache.Region == null, "initial rasterization is queued, with no synchronous build");

        void WaitFor(WorldSnapshot sample, long time, Func<bool> done)
        {
            long start = Environment.TickCount64;
            while (!done() && Environment.TickCount64 - start < 3000)
            {
                cache.Update(sample, true, time);
                Thread.Sleep(1);
            }
            Check(done(), "the background mask result becomes available");
        }

        WaitFor(world, 0, () => cache.Region != null);
        long version = cache.Raster.Version;
        var animated = world with { FogFurnitureSprites = [fixture with { Top = 97 }] };
        using var expected = GameWorldReader.CreateFogAtmosphereRegion(animated with { ObjectSprites = animated.FogFurnitureSprites });
        Check(!cache.Region!.IsVisible(100, 92) && expected.IsVisible(100, 92), "the fixture changes a visible mask pixel");
        Check(FogFurnitureRefresh.Changed(animated, world), "the fixture invalidates the sampled furniture");
        var local = FogMaskRasterUpdate.Create(expected, cache.Region, Rectangle.Truncate(cache.Raster.Bounds));
        Check(!local.Area.IsEmpty, "the animated furniture has a nonempty raster patch");
        cache.Update(animated, true, 100);
        Check(cache.Raster.Version == version && cache.Region != null, "the current texture stays visible while the patch is prepared");
        WaitFor(animated, 100, () => cache.Raster.Version > version);
        Check(ReferenceEquals(cache.Anchor, world) && cache.Raster.Patch is { } applied && applied.Area.Height <= 50,
            "a furniture update preserves the projection and updates only the changed area");
        var another = world with { WorldIdentity = 2, FogFurnitureSprites = [] };
        cache.Update(world, true, 200);
        cache.Update(another, true, 200);
        WaitFor(another, 200, () => cache.Anchor?.WorldIdentity == 2);
        Check(cache.Raster.Patch == null, "a pending patch from the old lot cannot replace the new lot mask");
    }

    static void IndoorMaskPan()
    {
        const int width = 400, height = 300;
        var viewport = new Size(width, height);
        var first = World(width, height);
        var view = (float[])first.View.Clone();
        view[12] += 80 / (.009f * width * .5f);
        var second = first with { View = view };
        using var house = new Region(new Rectangle(100, 100, 40, 40));
        using var movedHouse = new Region(new Rectangle(180, 100, 40, 40));
        using var outdoors = new Region(new Rectangle(0, 0, width, height));
        using var lot = new FogGpuMask();
        lot.Prepare(outdoors);
        using var front = new AutumnLayeredSurface();
        front.GetBitmap(width, height);
        using var gpu = new WeatherGpu(paintUiMask: (g, _, _) =>
            UiExclusionMask.Paint(g, [new Rectangle(260, 100, 40, 40)]));

        int[] Draw(Region region, WorldSnapshot snapshot, WorldSnapshot live)
        {
            Check(gpu.Begin(width, height, height, 1, 1, separateIndoorMask: true), gpu.Failure);
            gpu.PrepareIndoorMask(region, snapshot, live, viewport);
            gpu.LotMask(lot, PointF.Empty);
            gpu.Clouds(40);
            gpu.EffectGradient(new RectangleF(0, 130, width, 15), Color.White, Color.White);
            Check(gpu.Present(front.Pixels, null, 0, false, IntPtr.Zero, 0, 0, false), gpu.Failure);
            gpu.WaitForTest();
            return gpu.ReadbackForTest();
        }

        var pixels = Draw(house, first, first);
        ulong uploads = gpu.Stats.MaskUploads;
        Check(pixels[120 * width + 120] == 0 && pixels[120 * width + 200] != 0, "cloud tint respects the original indoor mask");
        pixels = Draw(house, first, second);
        Check(pixels[120 * width + 120] != 0 && pixels[120 * width + 200] == 0, "the live camera translates the indoor texture");
        Check(pixels[135 * width + 120] != 0 && pixels[135 * width + 200] == 0, "GPU precipitation effects use the same shifted texture");
        Check(pixels[120 * width + 280] == 0 && pixels[135 * width + 280] == 0, "HUD cutout stays at the same screen coordinates");
        Check(gpu.Stats.MaskUploads == uploads, "pure camera translation does not upload either mask");
        Draw(movedHouse, second, second);
        Check(gpu.Stats.MaskUploads == uploads, "a fresh world sample of the same geometry keeps the texture");

        var rooms = (byte[])second.Rooms.Clone();
        rooms[30] = 9;
        var revised = second with { Rooms = rooms };
        pixels = Draw(house, revised, revised);
        Check(gpu.Stats.MaskUploads == uploads + 1, "changed room geometry uploads a new mask");
        Check(pixels[120 * width + 120] == 0 && pixels[120 * width + 200] != 0, "changed geometry replaces the old indoor cutout");
    }

}
