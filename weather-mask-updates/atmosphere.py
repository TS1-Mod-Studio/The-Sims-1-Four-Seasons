"""Prepare cloud and fog masks off the renderer and patch changed pixels."""
from pathlib import Path
import shutil

HERE = Path(__file__).resolve().parent


def apply(app):
    app = Path(app)

    def replace(name, before, after):
        path = app / name
        text = path.read_text(encoding="utf-8-sig")
        if text.count(before) != 1:
            raise ValueError(f"{path}: expected one occurrence of {before!r}")
        path.write_text(text.replace(before, after), encoding="utf-8")

    for name in ("FogMaskCache.cs", "FogMaskTexture.cs"):
        shutil.copyfile(HERE / name, app / name)
    if "bool SameGreenhouseRoof(" in (app / "GameWorldReader.cs").read_text(encoding="utf-8-sig"):
        replace("FogMaskCache.cs",
                "          !current.Walls.AsSpan().SequenceEqual(previous.Walls)));",
                "          !current.SameGreenhouseRoof(previous) ||\n"
                "          !current.Walls.AsSpan().SequenceEqual(previous.Walls)));")

    gpu = app / "WeatherGpuEffects.cs"
    text = gpu.read_text(encoding="utf-8-sig")
    marker = "// Geometry is cached on changes; the density field and screen projection are GPU work."
    gpu.write_text(text[:text.index(marker)].rstrip() + "\n", encoding="utf-8")
    replace("WeatherGpuEffects.cs", "        Upload(0,mask,mask.Version,mask.Pixels,mask.Width,mask.Height);",
            "        if (NeedsTexture(0,mask,mask.Version) && !UploadFogPatch(mask))\n"
            "            Upload(0,mask,mask.Version,mask.Pixels,mask.Width,mask.Height);")

    target = app / "Program.cs"
    text = target.read_text(encoding="utf-8-sig")
    begin = text.index("            if(snapshot!=null && _fog.SetScene(")
    end = text.index("        }\n        _weatherPaused =", begin)
    text = text[:begin] + """            if (snapshot != null && _fog.SetScene($"{_weatherStation.CurrentLot?.Key}|{snapshot.WorldIdentity}", _fogSettings))
                _fogMask.Reset();
            bool atmosphere = FogRequested || _fog.Visible ||
                CloudCoverModel.Alpha(Math.Max(_weatherStation.CloudCover, _clouds.Cover),
                    _worldReader.WeatherSimulationSeconds ?? 0, _weatherStation.Episode, _blizzard.Blend) > 0;
            _fogMask.Update(snapshot, atmosphere, Environment.TickCount64);
""" + text[end:]
    target.write_text(text, encoding="utf-8")
    replace("Program.cs", "    private readonly FogGpuMask _fogGpuMask=new();", "    private readonly FogMaskCache _fogMask = new();")
    replace("Program.cs", "    private Region? _fogRegion;\n", "")
    replace("Program.cs", "    private WorldSnapshot? _fogMaskSnapshot;\n", "")
    replace("Program.cs", "    private long _fogMaskRead;\n", "")
    replace("Program.cs", "        if(gpuWeather && _fogRegion!=null && (_fog.Visible || _clouds.Cover>0))_fogGpuMask.Prepare(_fogRegion);\n", "")
    replace("Program.cs",
            "            if(_clouds.Cover>0 && _fogRegion!=null && _fogMaskSnapshot is{} cloudWorld &&",
            "            if(_clouds.Cover>0 && _fogMask.Region is {} cloudRegion && _fogMask.Anchor is {} cloudWorld &&")
    p = target.read_text(encoding="utf-8-sig")
    anchor = next(line for line in p.splitlines() if "out var cloudShift))" in line)
    replace("Program.cs", anchor, anchor.replace("out var cloudShift))", "out var cloudShift) && FogMaskCache.CoversViewport(cloudShift))"))
    replace("Program.cs",
            "if(gpuWeather){_fogGpuMask.Prepare(_fogRegion);if(_fogGpuMask.Pixels.Length>0){_weatherGpu.LotMask(_fogGpuMask,cloudShift);_weatherGpu.Clouds(alpha);}}",
            "if(gpuWeather){if(_fogMask.Raster.Pixels.Length>0){_weatherGpu.LotMask(_fogMask.Raster,cloudShift);_weatherGpu.Clouds(alpha);}}")
    replace("Program.cs", "_cloudRenderer.Draw(g,width,height,alpha,_fogRegion,cloudShift", "_cloudRenderer.Draw(g,width,height,alpha,cloudRegion,cloudShift")
    replace("Program.cs", "            if(_fog.Visible && _fogRegion!=null && _fogMaskSnapshot is {} fogWorld)",
            "            if(_fog.Visible && _fogMask.Region is {} fogRegion && _fogMask.Anchor is {} fogWorld)")
    p = target.read_text(encoding="utf-8-sig")
    replace("Program.cs", "bool cameraReady=" + (
                "_weatherCamera.TryShiftFrom(fogWorld,out var shift)" if "_weatherCamera.TryShiftFrom(fogWorld,out var shift)" in p
                else "_worldReader.TryCameraShift(fogWorld,out var shift)") + ";",
            "bool cameraReady=" + (
                "_weatherCamera.TryShiftFrom(fogWorld,out var shift)" if "_weatherCamera.TryShiftFrom(fogWorld,out var shift)" in p
                else "_worldReader.TryCameraShift(fogWorld,out var shift)") + " && FogMaskCache.CoversViewport(shift);")
    replace("Program.cs", "if(gpuWeather){_fogGpuMask.Prepare(_fogRegion);_fog.DrawGpu(_weatherGpu,fogWorld,shift,_fogSettings,_fogGpuMask);}",
            "if(gpuWeather)_fog.DrawGpu(_weatherGpu,fogWorld,shift,_fogSettings,_fogMask.Raster);")
    replace("Program.cs", "_fog.Draw(g,fogWorld,shift,_fogRegion);", "_fog.Draw(g,fogWorld,shift,fogRegion,_fogMask.Raster);")
    replace("Program.cs", "mask={_fogRegion!=null}", "mask={_fogMask.Region!=null}")
    replace("Program.cs", "_fogGpuMask.Dispose();", "_fogMask.Dispose();")
    replace("Program.cs", "_fog.Dispose();_fogRegion?.Dispose();", "_fog.Dispose();")

    replace("FogEffects.cs", "PointF cameraShift,Region allowed)", "PointF cameraShift,Region allowed,FogGpuMask? preparedMask=null)")
    replace("FogEffects.cs", "_bounds=FogMaskRaster.PixelBounds(allowed);", "_bounds=preparedMask?.Bounds??FogMaskRaster.PixelBounds(allowed);")
    replace("FogEffects.cs", "_maskAlpha=FogMaskRaster.Coverage(allowed,_bounds,w,h);", "_maskAlpha=preparedMask?.Alpha??FogMaskRaster.Coverage(allowed,_bounds,w,h);")
