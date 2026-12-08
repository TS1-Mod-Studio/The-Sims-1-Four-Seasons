"""Use a translated indoor texture in the main GPU weather compositor."""
from pathlib import Path
import shutil

HERE = Path(__file__).resolve().parent


def apply(app):
    app = Path(app)

    def edit(name, before, after):
        path = app / name
        source = path.read_text(encoding="utf-8-sig")
        if source.count(before) != 1:
            raise ValueError(f"{path}: expected one occurrence of {before!r}")
        path.write_text(source.replace(before, after), encoding="utf-8")

    shutil.copyfile(HERE / "GpuPrecipitationMask.cs", app / "GpuPrecipitationMask.cs")
    if "bool SameGreenhouseRoof(" in (app / "GameWorldReader.cs").read_text(encoding="utf-8-sig"):
        edit("GpuPrecipitationMask.cs",
             "        if (_geometryKey != AutumnIndoorMaskKey.Of(current, includeCamera: false)) return false;",
             "        if (!anchor.SameGreenhouseRoof(current) ||\n"
             "            _geometryKey != AutumnIndoorMaskKey.Of(current, includeCamera: false)) return false;")
    key = "AutumnIndoorMaskKey.cs"
    edit(key, "internal static int Of(WorldSnapshot w)", "internal static int Of(WorldSnapshot w, bool includeCamera = true)")
    edit(key, "        foreach(float f in w.View)h.Add(f);foreach(float f in w.Projection)h.Add(f);",
         "        for(int i=0;i<w.View.Length;i++)if(includeCamera||i<12||i>14)h.Add(w.View[i]);\n"
         "        foreach(float f in w.Projection)h.Add(f);")
    edit(key, "            h.Add(sprite.Left);h.Add(sprite.Top);h.Add(sprite.Scale);h.Add(sprite.Flip);h.Add(sprite.Depth);h.Add(sprite.OpenToFloor);",
         "            if(includeCamera){h.Add(sprite.Left);h.Add(sprite.Top);}\n"
         "            h.Add(sprite.Scale);h.Add(sprite.Flip);if(includeCamera)h.Add(sprite.Depth);h.Add(sprite.OpenToFloor);")
    edit(key, "                foreach(var point in wall.Polygon)h.Add(point);",
         "                if(includeCamera)foreach(var point in wall.Polygon)h.Add(point);")
    edit(key, "h.Add(wall.Interior);h.Add(wall.Depth);",
         "h.Add(wall.Interior);if(includeCamera)h.Add(wall.Depth);")

    gpu = "WeatherGpu.cs"
    edit(gpu, "long maskVersion,long? uiMaskVersion=null)",
         "long maskVersion,long? uiMaskVersion=null,bool separateIndoorMask=false)")
    edit(gpu, "            _dirty=_maskVersion!=maskVersion;",
         "            _dirty=_maskVersion!=maskVersion||_separateIndoorMask!=separateIndoorMask;\n"
         "            _separateIndoorMask=separateIndoorMask;")
    edit(gpu, "using var g=Graphics.FromImage(_mask!);g.Clear(Color.White);paintMask?.Invoke(g,width,height);",
         "using var g=Graphics.FromImage(_mask!);g.Clear(Color.White);\n"
         "                (separateIndoorMask ? paintUiMask : paintMask)?.Invoke(g,width,height);")
    edit(gpu, "            SubmitEffects();", "            SubmitIndoorMask();\n            SubmitEffects();")
    edit(gpu, "HasForeground=false;ReleaseEffects();",
         "HasForeground=false;_uploadedPrecipitationMask=null;_indoorMaskActive=false;ReleaseEffects();")
    edit(gpu, "Release();_mask?.Dispose();_empty?.Dispose();",
         "Release();_mask?.Dispose();_empty?.Dispose();_precipitationMask.Dispose();")
    edit("Program.cs",
         "        bool gpuWeather=_weatherGpu.Begin(width,height,rainHeight,BlizzardGpuMaskVersion(width,height,rainHeight),WeatherUiMaskVersion());",
         "        long uiVersion = WeatherUiMaskVersion();\n"
         "        long maskVersion = _nativeIndoorMode ? uiVersion : BlizzardGpuMaskVersion(width,height,rainHeight);\n"
         "        bool gpuWeather = _weatherGpu.Begin(width,height,rainHeight,maskVersion,uiVersion,separateIndoorMask:_nativeIndoorMode);\n"
         "        if (gpuWeather && _nativeIndoorMode)\n"
         "            _weatherGpu.PrepareIndoorMask(_nativeIndoorEnabled ? _floorRegion : null, _floorSnapshot,\n"
         "                _weatherCamera.Live, new Size(width,height));")
