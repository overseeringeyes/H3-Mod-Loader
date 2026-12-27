#!/bin/sh
# usage: build.sh <folder with the headset's files: core/ interop/ H3VR2Lib.dll, and ref10/ made with ref10.exe> <out.dll>
# afterwards: ref10 -six <out.dll>
# core = BepInEx/core, interop = BepInEx/interop, H3VR2Lib.dll = BepInEx/plugins
L="$1"; R=""; H="$(cd "$(dirname "$0")" && pwd)"
CSC="$(ls -d "/c/Program Files/dotnet/sdk/"*/Roslyn/bincore/csc.dll | tail -1)"
RSP="$(mktemp)"; { echo "-nostdlib -nologo -target:library -optimize -deterministic -langversion:latest -nowarn:1701,1702"
for f in "$L"/ref10/*.dll "$L"/core/BepInEx.Core.dll "$L"/core/BepInEx.Unity.IL2CPP.dll "$L"/core/Il2CppInterop.Runtime.dll "$L"/core/Il2CppInterop.Common.dll "$L"/core/0Harmony.dll "$L"/interop/Il2Cppmscorlib.dll "$L"/interop/UnityEngine.CoreModule.dll "$L"/interop/Footlong.Content.Definitions.dll "$L"/interop/Footlong.Content.System.dll "$L"/Footlong.dll "$L"/H3VR2Lib.dll; do [ -f "$f" ] && echo "-r:\"$(cygpath -m "$f")\""; done; } > "$RSP"
dotnet "$(cygpath -m "$CSC")" -noconfig "@$(cygpath -m "$RSP")" "-out:$(cygpath -m "$2")" "$(cygpath -m "$H/Plugin.cs")" "$(cygpath -m "$H/Balance.cs")" "$(cygpath -m "$H/Extras.cs")" "$(cygpath -m "$H/Attach.cs")"; X=$?; rm -f "$RSP"; exit $X
