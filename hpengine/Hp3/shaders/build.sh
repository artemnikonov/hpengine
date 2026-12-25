#!/bin/sh
# Rebuilds shader blobs from Hp3/shaders/ue2ff.hlsl (HP3 frame executor GPU device) and ue2gamma.hlsl (its presentation
# with the device gamma ramp) and ue2gather.hlsl (its vertex cache's gather, a compute shader).
#   sh Hp3/shaders/build.sh            — write blobs next to the source
#   sh Hp3/shaders/build.sh --check    — build into a temp dir and compare with the blobs in the tree
# The cascade permutations (ue2ff.hlsl fs_perm): one blob set per line of ue2ff.perms.txt, in perms/.
# Requires dxc (DirectXShaderCompiler with libdxil — DXIL is signed at build) and spirv-cross.
# Their paths can be set via DXC=... and SPIRV_CROSS=....
set -eu
here=$(cd "$(dirname "$0")" && pwd)
DXC=${DXC:-dxc}
SPIRV_CROSS=${SPIRV_CROSS:-spirv-cross}
out=$here
[ "${1:-}" = "--check" ] && out=$(mktemp -d)

src=$here/ue2ff.hlsl
# vk:: attributes mean nothing for DXIL; their warning is suppressed only in the DXIL build.
"$DXC" -T vs_6_0 -E vs_main -spirv -fspv-target-env=vulkan1.0 -Fo "$out/ue2ff.vert.spv" "$src"
"$DXC" -T ps_6_0 -E fs_main -spirv -fspv-target-env=vulkan1.0 -Fo "$out/ue2ff.frag.spv" "$src"
"$DXC" -T ps_6_0 -E fs_noat -spirv -fspv-target-env=vulkan1.0 -Fo "$out/ue2ff.fragnoat.spv" "$src"
"$DXC" -T ps_6_0 -E fs_two -spirv -fspv-target-env=vulkan1.0 -Fo "$out/ue2ff.fragtwo.spv" "$src"
"$DXC" -T ps_6_0 -E fs_twonoat -spirv -fspv-target-env=vulkan1.0 -Fo "$out/ue2ff.fragtwonoat.spv" "$src"
"$DXC" -T ps_6_0 -E fs_fast -spirv -fspv-target-env=vulkan1.0 -Fo "$out/ue2ff.fragfast.spv" "$src"
"$DXC" -T ps_6_0 -E fs_fastnoat -spirv -fspv-target-env=vulkan1.0 -Fo "$out/ue2ff.fragfastnoat.spv" "$src"
"$DXC" -T vs_6_0 -E vs_main -Wno-ignored-attributes -Fo "$out/ue2ff.vert.dxil" "$src"
"$DXC" -T ps_6_0 -E fs_main -Wno-ignored-attributes -Fo "$out/ue2ff.frag.dxil" "$src"
"$DXC" -T ps_6_0 -E fs_noat -Wno-ignored-attributes -Fo "$out/ue2ff.fragnoat.dxil" "$src"
"$DXC" -T ps_6_0 -E fs_twonoat -Wno-ignored-attributes -Fo "$out/ue2ff.fragtwonoat.dxil" "$src"
"$DXC" -T ps_6_0 -E fs_two -Wno-ignored-attributes -Fo "$out/ue2ff.fragtwo.dxil" "$src"
"$DXC" -T ps_6_0 -E fs_fast -Wno-ignored-attributes -Fo "$out/ue2ff.fragfast.dxil" "$src"
"$DXC" -T ps_6_0 -E fs_fastnoat -Wno-ignored-attributes -Fo "$out/ue2ff.fragfastnoat.dxil" "$src"
"$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$out/ue2ff.vert.spv" --output "$out/ue2ff.vert.msl"
"$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$out/ue2ff.frag.spv" --output "$out/ue2ff.frag.msl"
"$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$out/ue2ff.fragnoat.spv" --output "$out/ue2ff.fragnoat.msl"
"$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$out/ue2ff.fragtwonoat.spv" --output "$out/ue2ff.fragtwonoat.msl"
"$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$out/ue2ff.fragtwo.spv" --output "$out/ue2ff.fragtwo.msl"
"$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$out/ue2ff.fragfast.spv" --output "$out/ue2ff.fragfast.msl"
"$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$out/ue2ff.fragfastnoat.spv" --output "$out/ue2ff.fragfastnoat.msl"
# the cascade permutations: the line's constants in front of the source
pt=$(mktemp -d)
mkdir -p "$out/perms"
perms=""
while read -r name ps cube at stages; do
    case "$name" in ''|'#'*) continue;; esac
    ops=""; n=0
    for st in $stages; do ops="$ops${ops:+,}{$st}"; n=$((n + 1)); done
    { printf '#define PERM_PS %s\n#define PERM_CUBE %s\n#define PERM_AT %s\n#define PERM_STAGES %s\n#define PERM_OPS %s\n' "$ps" "$cube" "$at" "$n" "$ops"; cat "$src"; } > "$pt/$name.hlsl"
    "$DXC" -T ps_6_0 -E fs_perm -spirv -fspv-target-env=vulkan1.0 -Fo "$out/perms/$name.spv" "$pt/$name.hlsl"
    "$DXC" -T ps_6_0 -E fs_perm -Wno-ignored-attributes -Fo "$out/perms/$name.dxil" "$pt/$name.hlsl"
    "$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$out/perms/$name.spv" --output "$out/perms/$name.msl"
    perms="$perms perms/$name.spv perms/$name.dxil perms/$name.msl"
done < "$here/ue2ff.perms.txt"
rm -rf "$pt"
g=$here/ue2gamma.hlsl
"$DXC" -T vs_6_0 -E vs_main -spirv -fspv-target-env=vulkan1.0 -Fo "$out/ue2gamma.vert.spv" "$g"
"$DXC" -T ps_6_0 -E fs_main -spirv -fspv-target-env=vulkan1.0 -Fo "$out/ue2gamma.frag.spv" "$g"
"$DXC" -T vs_6_0 -E vs_main -Wno-ignored-attributes -Fo "$out/ue2gamma.vert.dxil" "$g"
"$DXC" -T ps_6_0 -E fs_main -Wno-ignored-attributes -Fo "$out/ue2gamma.frag.dxil" "$g"
"$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$out/ue2gamma.vert.spv" --output "$out/ue2gamma.vert.msl"
"$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$out/ue2gamma.frag.spv" --output "$out/ue2gamma.frag.msl"
k=$here/ue2gather.hlsl
"$DXC" -T cs_6_0 -E cs_main -spirv -fspv-target-env=vulkan1.0 -Fo "$out/ue2gather.comp.spv" "$k"
"$DXC" -T cs_6_0 -E cs_main -Wno-ignored-attributes -Fo "$out/ue2gather.comp.dxil" "$k"
# the MSL source from a SPIR-V build with Metal's buffer indices (not shipped: a temp file)
mt=$(mktemp -d)
"$DXC" -T cs_6_0 -E cs_main -spirv -fspv-target-env=vulkan1.0 -D MSL_BINDINGS -Fo "$mt/ue2gather.comp.spv" "$k"
"$SPIRV_CROSS" --msl --msl-version 20100 --msl-decoration-binding "$mt/ue2gather.comp.spv" --output "$out/ue2gather.comp.msl"
rm -rf "$mt"

if [ "$out" != "$here" ]; then
    rc=0
    for f in ue2ff.vert.spv ue2ff.frag.spv ue2ff.fragnoat.spv ue2ff.vert.dxil ue2ff.frag.dxil ue2ff.fragnoat.dxil ue2ff.vert.msl ue2ff.frag.msl ue2ff.fragnoat.msl ue2ff.fragtwo.spv ue2ff.fragtwo.dxil ue2ff.fragtwo.msl ue2ff.fragtwonoat.spv ue2ff.fragtwonoat.dxil ue2ff.fragtwonoat.msl ue2ff.fragfast.spv ue2ff.fragfast.dxil ue2ff.fragfast.msl ue2ff.fragfastnoat.spv ue2ff.fragfastnoat.dxil ue2ff.fragfastnoat.msl ue2gamma.vert.spv ue2gamma.frag.spv ue2gamma.vert.dxil ue2gamma.frag.dxil ue2gamma.vert.msl ue2gamma.frag.msl ue2gather.comp.spv ue2gather.comp.dxil ue2gather.comp.msl $perms; do
        if ! cmp -s "$out/$f" "$here/$f"; then echo "STALE $f"; rc=1; fi
    done
    # a blob in perms/ without a line in the table
    for f in "$here"/perms/*; do
        case " $perms " in *" perms/$(basename "$f") "*) ;; *) echo "STALE perms/$(basename "$f") (no line in ue2ff.perms.txt)"; rc=1;; esac
    done
    rm -rf "$out"
    [ $rc = 0 ] && echo "ue2ff shaders: blobs match ue2ff.hlsl, ue2gamma.hlsl and ue2gather.hlsl"
    exit $rc
fi
echo "ue2ff shaders: blobs written to $out"
