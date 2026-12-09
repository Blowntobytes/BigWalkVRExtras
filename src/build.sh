#!/bin/bash
set -e
cd /home/claude/BigWalkVRExtras
R=/home/claude/ref
REFS=""
for f in $R/net6/*.dll; do REFS="$REFS -r:$f"; done
for f in BepInEx.Core BepInEx.Unity.IL2CPP BepInEx.Unity.Common 0Harmony Il2CppInterop.Runtime Il2CppInterop.Common \
         Assembly-CSharp Il2Cppmscorlib Il2CppSystem UnityEngine UnityEngine.CoreModule UnityEngine.UI UnityEngine.UIModule \
         UnityEngine.PhysicsModule UnityEngine.InputLegacyModule UnityEngine.TextRenderingModule Unity.TextMeshPro \
         Rewired_Core Mirror UniTask AudioSystem Il2CppSystem; do REFS="$REFS -r:$R/$f.dll"; done
REFS="$REFS -r:$R/pub/BigWalkVR.dll"
mkdir -p out
dotnet $(ls -d /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll | head -1) -noconfig -nostdlib+ -nologo -target:library -optimize+ -deterministic \
  -langversion:latest -nullable:disable -unsafe- -out:out/BigWalkVRExtras.dll $REFS Plugin.cs
echo BUILD OK
