#!/usr/bin/env bash
# Regenerate the reference renders and saves with the mono fork's probes.
#   oracle/regen.sh [tf|official]   default: both. tf takes about 7 minutes, official about 50.
# tf needs oracle/inputs/tf-pack (oracle/refill-tf-pack.sh fills it). Only its ra-theatres/ maps go
# through Mono: the fork has no mod theatres, so it loads a TD-theatre map as Temperate and clears its terrain.
# official needs the tests' extract of this machine's game (any MobiusCore.Tests run creates it).
# Mono: sudo apt install mono-devel. Every output is gitignored.
set -e
WHAT=${1:-all}
FORK=${FORK:-$HOME/Documents/development/cnc-remastered-mods/mobius-editor}
REL=$FORK/CnCTDRAMapEditor/bin/Release
OUT=$(cd "$(dirname "$0")" && pwd)
OFFICIAL=$OUT/../artifacts/test-output/official-maps
TF=${CNC_TF_PACK_DIR:-$OUT/inputs/tf-pack}/ra-theatres
PROBES=$OUT/../artifacts/probes
export CNC_GAME_DIR=${CNC_GAME_DIR:-$(python3 $HOME/Documents/development/cnc-remastered-mods/cnc-ra-tiberian-factions/scripts/steam_library.py path common/CnCRemastered)}
mkdir -p "$PROBES"
PROBES=$(cd "$PROBES" && pwd)
mono-csc -nologo -r:$REL/MobiusMapEditor.exe -r:System.Drawing.dll -out:$PROBES/renderprobe.exe $FORK/tools/probes/RenderProbe.cs
mono-csc -nologo -r:$REL/MobiusMapEditor.exe -r:System.Drawing.dll -out:$PROBES/rtprobe.exe $FORK/tools/probes/RoundTripProbe.cs
cd $REL
render() { env -u DISPLAY MONO_PATH=$REL:$REL/bin mono $PROBES/renderprobe.exe "$1" "$OUT/$2" 1.0 | tail -1; }
# save_all <folder of maps> <output folder>: each map loaded and saved by the mono editor.
save_all() {
  mkdir -p "$2"
  for map in "$1"/scm*.ini; do
    env -u DISPLAY MONO_PATH=$REL:$REL/bin timeout 300 mono $PROBES/rtprobe.exe "$map" "$2/$(basename "$map")" > /dev/null 2>&1 || echo "mono save failed: $map"
  done
  echo "$(ls "$2"/*.ini | wc -l) saves in $2"
}
if [ "$WHAT" != official ]; then
  render "$TF/scmk2ea.ini" tf-scmk2ea-maplayers-1.0.png
  mkdir -p "$OUT/saves" && find "$OUT/saves" -type f -delete
  save_all "$TF" "$OUT/saves"
fi
if [ "$WHAT" != tf ]; then
  render "$OFFICIAL/scm05ea.ini" scm05ea-maplayers-1.0.png
  save_all "$OFFICIAL" "$OUT/saves-official"
fi
