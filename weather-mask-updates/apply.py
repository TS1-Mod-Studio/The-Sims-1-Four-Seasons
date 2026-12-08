"""Apply the mask changes to a generated Four Seasons overlay checkout."""
import argparse
from pathlib import Path
import shutil

import atmosphere
import precipitation

HERE = Path(__file__).resolve().parent


def apply(workspace):
    research = workspace.resolve(strict=True) / "research"
    app = research / "HailWeather/current-app"
    (app / "TS1RainOverlay.csproj").resolve(strict=True)
    native = [(source, (research / source.relative_to(HERE / "native")).resolve(strict=True))
              for source in (HERE / "native").rglob("*") if source.is_file()]
    if not (app / "GpuPrecipitationMask.cs").exists():
        precipitation.apply(app)
    if not (app / "FogMaskCache.cs").exists():
        atmosphere.apply(app)
    for source, target in native:
        shutil.copyfile(source, target)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("workspace", type=Path)
    apply(parser.parse_args().workspace)
