#!/usr/bin/env bash
# Refill oracle/inputs/tf-pack, the Tiberian Factions maps the save and render tests read, from a TF build.
#   1. Build TF (its mapeditor.json must have a "theaters" list), or point at a build folder.
#   2. oracle/refill-tf-pack.sh [<TF build>/Vanilla_RA]   default: $CNC_TF_MOD_DIR, then the TF checkout's build
#   3. oracle/regen.sh tf                                 the Mono editor's saves and render of ra-theatres/
#   4. Run MobiusCore.Tests (SaveRoundTripTests, TfMapRoundTripTests, MapRenderOracleTests) and MobiusCli.Tests.
# The pack is a small mod folder of its own:
#   ccmod.json, mapeditor.json, Data/XML/GameConstants_Mod.xml, CCDATA/{rules,aftrmath,mplayer}.ini
#   CCDATA/TFTD*.INI      the TD-theatre maps, checked against themselves (Mono has no mod theatres)
#   ra-theatres/scm*.ini  TF's versions of official maps that hold ten or more TF buildings, checked against Mono
# Everything here derives from EA's maps and is gitignored: never commit it.
set -euo pipefail
OUT=$(cd "$(dirname "$0")" && pwd)
MOD=${1:-${CNC_TF_MOD_DIR:-$HOME/Documents/development/cnc-remastered-mods/cnc-ra-tiberian-factions/build/remaster/Vanilla_RA}}
PACK=${CNC_TF_PACK_DIR:-$OUT/inputs/tf-pack}
[ -f "$MOD/ccmod.json" ] || { echo "not a TF build: $MOD" >&2; exit 1; }
python3 -I -c 'import json, sys; sys.exit(not json.load(open(sys.argv[1])).get("theaters"))' "$MOD/mapeditor.json" ||
  { echo "$MOD/mapeditor.json lists no theaters: the TD maps cannot load with this build" >&2; exit 1; }
mkdir -p "$PACK/CCDATA" "$PACK/Data/XML" "$PACK/ra-theatres"
find "$PACK/CCDATA" "$PACK/ra-theatres" -type f -delete
cp "$MOD/ccmod.json" "$MOD/mapeditor.json" "$PACK/"
cp "$MOD/Data/XML/GameConstants_Mod.xml" "$PACK/Data/XML/"
cp "$MOD"/CCDATA/{rules,aftrmath,mplayer}.ini "$MOD"/CCDATA/TFTD*.INI "$PACK/CCDATA/"
for map in "$MOD"/CCDATA/scm*.ini; do
  if [ "$(grep -c '=Neutral,TD' "$map")" -ge 10 ]; then cp "$map" "$PACK/ra-theatres/"; fi
done
echo "$(ls "$PACK"/CCDATA/TFTD*.INI | wc -l) TD-theatre maps, $(ls "$PACK"/ra-theatres | wc -l) RA-theatre maps in $PACK"
