# GPU weather masks

The weather compositor translates the cached precipitation texture with the
camera. HUD exclusions stay in screen coordinates. Geometry changes prepare
a new precipitation texture when needed.

Cloud cover and fog share a separate atmosphere mask. Geometry and raster
preparation run on a worker while the renderer keeps the last accepted
mask. A changed silhouette rasterizes and uploads only the affected
rectangle. An empty difference requires no upload. A new lot or projection
gets a new mask.

## Apply and verify

This source bundle targets the existing Four Seasons development workspace.
Generate `research/HailWeather/current-app` in that workspace before applying
the bundle. Apply it again after regenerating the overlay from older sources.

```powershell
python weather-mask-updates/apply.py <development-workspace>
pwsh -File <development-workspace>/research/FullscreenPerformance/native/Build.ps1
dotnet build <development-workspace>/research/HailWeather/current-app/TS1RainOverlay.csproj -c Release
dotnet run --project weather-mask-updates/tests/Tests.csproj -c Release -p:OverlayProject=<absolute-overlay-project>
```

For the sprinkler worktree, apply `sprinkler-integration.patch` at its
repository root before building the greenhouse overlay. It keeps both mask
caches aware of changes to greenhouse roofs.

## Verification

- Hardware GPU tests compare the changed rectangle against a full subpixel
  raster and verify texture updates after moving the camera. They also
  cover fixed HUD clipping and stale results from a previous lot.
- The greenhouse build completed, and the sprinkler resource checker
  verified all 17 languages.
- The Legacy 1.10.0 test session confirmed a rectangular atmosphere-mask
  upload with cloud cover active. The session ended without saving.
