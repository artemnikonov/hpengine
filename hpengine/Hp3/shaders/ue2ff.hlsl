// HP3 (UE2): the Direct3D 8 pipeline HP3's D3DDrv drives, for the frame executor's GPU device (hpengine/Hp3/UE2GpuDevice.cs).
// Blobs: sh Hp3/shaders/build.sh (dxc through the D-63 route, spirv-cross for MSL), embedded as HPEngine.shaders.ue2ff.*.
//
// Vertex stage = D3D fixed-function transform: clip = v * World * View * Projection (D3D row vectors); with D3DRS_LIGHTING
// off (the interface state +0x190, cache slot 0x18 -> D3DRS 0x89 in the commit [HP3 D3DDrv 0x1001fe80]) diffuse = the
// vertex colour or opaque white; with it on, the D3D8 fixed-function vertex lighting of the device lights D3DDrv's
// SetLight filled (UE2D3DLight) and the material states SetRes set (Lit* below; specular is off: D3DRS_SPECULARENABLE 0),
// texture coordinates per stage by D3DTSS_TEXCOORDINDEX (low word the set, high word 0 passthru / 1 camera-space normal /
// 2 camera-space position / 3 camera-space reflection vector) and D3DTSS_TEXTURETRANSFORMFLAGS (count, 0x100 projected).
// A cube texture stage (at most one per pass, Tci[k].z = 1, Misc.w = k + 1) samples the cube slot (sampler 8) with the
// stage's 3D coordinate: the generated / passed vector, through the texture matrix when a count is set (its x, y, z).
// D3D expands a coordinate of n < 4 components with 1 after the last and 0 after that: (u, v) -> (u, v, 1, 0), which is
// why UE2's 2D texture matrices translate in row 2; (u, v, q) -> (u, v, q, 1) (the device fills the sets so).
// Fragment stage = the D3D texture-stage cascade (D3DTOP / D3DTA as the pass states set them) or one of D3DDrv's three
// terrain pixel shaders [HP3 D3DDrv 0x1008b568 / 0x1008b868 / 0x1008b9d0, texts in the stage notes,
// terrain_pixel_shaders.txt]: EPixelShader 1 = (t1 * w.r + t2 * w.g + t3 * w.b) * v0 * 2, EPixelShader 2 adds t4 * w.a
// (ps.1.1's dp3 with unit vectors selects the same weights as ps.1.4's swizzles). Then alpha test (D3DCMP_GREATER against
// ALPHAREF) and linear table fog by w (D3DRS_FOGTABLEMODE 3 set by the device's SetRes body FUN_100162b0 [HP3 D3DDrv
// 0x100162b0] when device +0x411c is 0; WFOG capture device). Blending, Z, cull and fill are pipeline state (UE2GpuDevice).

struct VIn
{
    [[vk::location(0)]] float3 pos  : TEXCOORD0;
    [[vk::location(1)]] float3 nrm  : TEXCOORD1;
    [[vk::location(2)]] float4 dif  : TEXCOORD2;
    [[vk::location(3)]] float4 spe  : TEXCOORD3;
    [[vk::location(4)]] float4 tc0  : TEXCOORD4;
    [[vk::location(5)]] float4 tc1  : TEXCOORD5;
    [[vk::location(6)]] float4 tc2  : TEXCOORD6;
    [[vk::location(7)]] float4 tc3  : TEXCOORD7;
    [[vk::location(8)]] float4 tc4  : TEXCOORD8;
    [[vk::location(9)]] float4 tc5  : TEXCOORD9;
    [[vk::location(10)]] float4 tc6 : TEXCOORD10;
    [[vk::location(11)]] float4 tc7 : TEXCOORD11;
};

struct VOut
{
    float4 pos : SV_Position;
    [[vk::location(0)]] float4 dif : TEXCOORD0;
    [[vk::location(1)]] float4 spe : TEXCOORD1;
    [[vk::location(2)]] float4 uv01 : TEXCOORD2;
    [[vk::location(3)]] float4 uv23 : TEXCOORD3;
    [[vk::location(4)]] float4 uv45 : TEXCOORD4;
    [[vk::location(5)]] float4 uv67 : TEXCOORD5;
    [[vk::location(6)]] float  w   : TEXCOORD6;
    [[vk::location(7)]] float3 cub : TEXCOORD7;
    [[vk::location(8)]] float4 q03 : TEXCOORD8;   // per stage the projective divisor (1 when not projected)
    [[vk::location(9)]] float4 q47 : TEXCOORD9;
};

[[vk::binding(0, 1)]] cbuffer VU : register(b0, space1)
{
    row_major float4x4 World;
    row_major float4x4 View;
    row_major float4x4 Proj;
    row_major float4x4 TexM[8];
    uint4 Tci[8];   // x TEXCOORDINDEX, y TEXTURETRANSFORMFLAGS (0 = no transform), z 1 = the cube stage
    row_major float4x4 NrmM;   // the inverse transpose of World * View (D3D transforms normals by it)
    uint4 LitCtl;    // x D3DRS_LIGHTING, y D3DRS_COLORVERTEX, z DIFFUSEMATERIALSOURCE, w AMBIENTMATERIALSOURCE (0 material, 1 COLOR1, 2 COLOR2)
    uint4 LitCtl2;   // x EMISSIVEMATERIALSOURCE, y the vertex has a diffuse colour, z the vertex has a specular colour, w enabled lights (bits)
    float4 LitAmb;   // D3DRS_AMBIENT as RGBA
    uint4 LType[8];  // x D3DLIGHTTYPE (1 point, 2 spot, 3 directional)
    float4 LDif[8];  // Diffuse
    float4 LPos[8];  // camera-space position, w Range
    float4 LDir[8];  // camera-space direction, w Falloff
    float4 LAtt[8];  // Attenuation0..2, w Theta
    float4 LCos[8];  // x Phi (the cone cosines are the device's: computed here)
};

// D3D8 vertex lighting with material diffuse = ambient = (1,1,1,1), emissive 0 (SetRes): a colour source names the vertex's
// diffuse (COLOR1) or specular (COLOR2) colour, else the material value; a missing vertex colour falls back to the material.
float4 MatSrc(uint src, VIn v, float4 mat)
{
    if (LitCtl.y == 0) return mat;
    if (src == 1) return LitCtl2.y != 0 ? v.dif : mat;
    if (src == 2) return LitCtl2.z != 0 ? v.spe : mat;
    return mat;
}

float4 Lit(VIn v, float3 P)
{
    float3 n = mul(float4(v.nrm, 0), NrmM).xyz;
    float nl = dot(n, n);
    n = nl > 0 ? n * rsqrt(nl) : n;   // D3DRS_NORMALIZENORMALS 1 (SetRes)
    float4 cd = MatSrc(LitCtl.z, v, 1), ca = MatSrc(LitCtl.w, v, 1), ce = MatSrc(LitCtl2.x, v, 0);
    float3 c = ce.rgb + LitAmb.rgb * ca.rgb;
    [loop] for (uint i = 0; i < 8; i++)
    {
        if ((LitCtl2.w & (1u << i)) == 0) continue;
        float3 L; float att = 1, spot = 1;
        if (LType[i].x == 3) L = -normalize(LDir[i].xyz);
        else
        {
            float3 d = LPos[i].xyz - P;
            float dist = length(d);
            if (dist > LPos[i].w) continue;
            L = d / max(dist, 1e-20);
            att = 1 / (LAtt[i].x + LAtt[i].y * dist + LAtt[i].z * dist * dist);
            if (LType[i].x == 2)
            {
                float rho = dot(normalize(LDir[i].xyz), -L), ct = cos(LAtt[i].w * 0.5), cp = cos(LCos[i].x * 0.5);
                spot = rho > ct ? 1 : rho <= cp ? 0 : pow(saturate((rho - cp) / (ct - cp)), LDir[i].w);
            }
        }
        c += att * spot * cd.rgb * LDif[i].rgb * max(0, dot(n, L));
    }
    return float4(saturate(c), cd.a);
}

float4 StageInput(uint k, VIn v, float3 eyePos, float3 eyeNrm)
{
    uint tci = Tci[k].x, set = tci & 0xffff, gen = tci >> 16;
    float4 tcs[8] = { v.tc0, v.tc1, v.tc2, v.tc3, v.tc4, v.tc5, v.tc6, v.tc7 };
    if (gen == 1) return float4(eyeNrm, 1);
    if (gen == 2) return float4(eyePos, 1);
    if (gen == 3) { float3 e = normalize(eyePos); return float4(e - 2 * dot(eyeNrm, e) * eyeNrm, 1); }
    return tcs[set];   // the vertex's set as D3D expanded it (UE2GpuDevice.Vertices)
}

float3 CubeCoord(uint k, VIn v, float3 eyePos, float3 eyeNrm)
{
    float4 i = StageInput(k, v, eyePos, eyeNrm);
    return (Tci[k].y & 0xff) == 0 ? i.xyz : mul(i, TexM[k]).xyz;
}

// D3DTTFF_PROJECTED: the rasterizer divides by the last counted element per pixel (the homogeneous coordinate is
// interpolated, then divided), so the divisor goes to the fragment stage as .z
float3 StageCoord(uint k, VIn v, float3 eyePos, float3 eyeNrm)
{
    uint ttff = Tci[k].y;
    float4 i = StageInput(k, v, eyePos, eyeNrm);
    uint count = ttff & 0xff;
    if (count == 0) return float3(i.xy, 1);
    float4 t = mul(i, TexM[k]);
    if ((ttff & 0x100) != 0) return float3(t.xy, count == 2 ? t.y : count == 3 ? t.z : t.w);
    return float3(t.xy, 1);
}

VOut vs_main(VIn v)
{
    VOut o;
    float4 wp = mul(float4(v.pos, 1), World);
    float4 ep = mul(wp, View);
    o.pos = mul(ep, Proj);
    float3 en = normalize(mul(mul(float4(v.nrm, 0), World), View).xyz + 1e-20);
    o.dif = LitCtl.x != 0 ? Lit(v, ep.xyz) : v.dif;
    o.spe = v.spe;
    float3 c0 = StageCoord(0, v, ep.xyz, en), c1 = StageCoord(1, v, ep.xyz, en), c2 = StageCoord(2, v, ep.xyz, en), c3 = StageCoord(3, v, ep.xyz, en);
    float3 c4 = StageCoord(4, v, ep.xyz, en), c5 = StageCoord(5, v, ep.xyz, en), c6 = StageCoord(6, v, ep.xyz, en), c7 = StageCoord(7, v, ep.xyz, en);
    o.uv01 = float4(c0.xy, c1.xy); o.uv23 = float4(c2.xy, c3.xy); o.uv45 = float4(c4.xy, c5.xy); o.uv67 = float4(c6.xy, c7.xy);
    o.q03 = float4(c0.z, c1.z, c2.z, c3.z); o.q47 = float4(c4.z, c5.z, c6.z, c7.z);
    o.w = o.pos.w;
    o.cub = 0;
    [loop] for (uint k = 0; k < 8; k++) if (Tci[k].z != 0) o.cub = CubeCoord(k, v, ep.xyz, en);
    return o;
}

[[vk::binding(0, 3)]] cbuffer FU : register(b0, space3)
{
    uint4 Op[8];     // x COLOROP, y ALPHAOP, z RESULTARG
    uint4 CArg[8];   // x COLORARG0, y COLORARG1, z COLORARG2, w the fixed cascade's colour word (ShadeFast)
    uint4 AArg[8];   // x ALPHAARG0, y ALPHAARG1, z ALPHAARG2, w the fixed cascade's alpha word
    float4 TFactor;  // D3DRS_TEXTUREFACTOR as RGBA
    float4 FogColor; // D3DRS_FOGCOLOR as RGBA
    float4 Fog;      // x start, y end, z 1 = fog on
    uint4 Misc;      // x EPixelShader, y alpha test on, z ALPHAREF
};

[[vk::combinedImageSampler]] [[vk::binding(0, 2)]] Texture2D<float4> T0 : register(t0, space2);
[[vk::combinedImageSampler]] [[vk::binding(0, 2)]] SamplerState S0 : register(s0, space2);
[[vk::combinedImageSampler]] [[vk::binding(1, 2)]] Texture2D<float4> T1 : register(t1, space2);
[[vk::combinedImageSampler]] [[vk::binding(1, 2)]] SamplerState S1 : register(s1, space2);
[[vk::combinedImageSampler]] [[vk::binding(2, 2)]] Texture2D<float4> T2 : register(t2, space2);
[[vk::combinedImageSampler]] [[vk::binding(2, 2)]] SamplerState S2 : register(s2, space2);
[[vk::combinedImageSampler]] [[vk::binding(3, 2)]] Texture2D<float4> T3 : register(t3, space2);
[[vk::combinedImageSampler]] [[vk::binding(3, 2)]] SamplerState S3 : register(s3, space2);
[[vk::combinedImageSampler]] [[vk::binding(4, 2)]] Texture2D<float4> T4 : register(t4, space2);
[[vk::combinedImageSampler]] [[vk::binding(4, 2)]] SamplerState S4 : register(s4, space2);
[[vk::combinedImageSampler]] [[vk::binding(5, 2)]] Texture2D<float4> T5 : register(t5, space2);
[[vk::combinedImageSampler]] [[vk::binding(5, 2)]] SamplerState S5 : register(s5, space2);
[[vk::combinedImageSampler]] [[vk::binding(6, 2)]] Texture2D<float4> T6 : register(t6, space2);
[[vk::combinedImageSampler]] [[vk::binding(6, 2)]] SamplerState S6 : register(s6, space2);
[[vk::combinedImageSampler]] [[vk::binding(7, 2)]] Texture2D<float4> T7 : register(t7, space2);
[[vk::combinedImageSampler]] [[vk::binding(7, 2)]] SamplerState S7 : register(s7, space2);
[[vk::combinedImageSampler]] [[vk::binding(8, 2)]] TextureCube<float4> T8 : register(t8, space2);
[[vk::combinedImageSampler]] [[vk::binding(8, 2)]] SamplerState S8 : register(s8, space2);

float4 Sample(uint k, VOut i)
{
    if (Misc.w == k + 1) return T8.Sample(S8, i.cub);
    switch (k)
    {
        case 0: return T0.Sample(S0, i.uv01.xy / i.q03.x);
        case 1: return T1.Sample(S1, i.uv01.zw / i.q03.y);
        case 2: return T2.Sample(S2, i.uv23.xy / i.q03.z);
        case 3: return T3.Sample(S3, i.uv23.zw / i.q03.w);
        case 4: return T4.Sample(S4, i.uv45.xy / i.q47.x);
        case 5: return T5.Sample(S5, i.uv45.zw / i.q47.y);
        case 6: return T6.Sample(S6, i.uv67.xy / i.q47.z);
        default: return T7.Sample(S7, i.uv67.zw / i.q47.w);
    }
}

// D3DTA_*: 0 DIFFUSE, 1 CURRENT, 2 TEXTURE, 3 TFACTOR, 4 SPECULAR, 5 TEMP; 0x10 COMPLEMENT, 0x20 ALPHAREPLICATE.
float4 Arg(uint a, float4 dif, float4 cur, float4 tex, float4 spe, float4 temp)
{
    uint s = a & 0xf;
    float4 r = s == 0 ? dif : s == 1 ? cur : s == 2 ? tex : s == 3 ? TFactor : s == 4 ? spe : temp;
    if ((a & 0x10) != 0) r = 1 - r;
    if ((a & 0x20) != 0) r = r.aaaa;
    return r;
}

// D3DTEXTUREOP over one channel group; the device refuses ops not listed here before drawing (UE2GpuDevice.Ops).
float4 Combine(uint op, float4 a0, float4 a1, float4 a2, float4 dif, float4 cur, float4 tex)
{
    switch (op)
    {
        case 2: return a1;
        case 3: return a2;
        case 4: return a1 * a2;
        case 5: return a1 * a2 * 2;
        case 6: return a1 * a2 * 4;
        case 7: return a1 + a2;
        case 8: return a1 + a2 - 0.5;
        case 9: return (a1 + a2 - 0.5) * 2;
        case 10: return a1 - a2;
        case 11: return a1 + a2 - a1 * a2;
        case 12: return a1 * dif.a + a2 * (1 - dif.a);
        case 13: return a1 * tex.a + a2 * (1 - tex.a);
        case 14: return a1 * TFactor.a + a2 * (1 - TFactor.a);
        case 15: return a1 + a2 * (1 - tex.a);
        case 16: return a1 * cur.a + a2 * (1 - cur.a);
        case 18: return float4(a1.rgb + a1.a * a2.rgb, a1.a);
        case 19: return float4(a1.rgb * a2.rgb + a1.a, a1.a);
        case 20: return float4(a1.rgb + (1 - a1.a) * a2.rgb, a1.a);
        case 21: return float4((1 - a1.rgb) * a2.rgb + a1.a, a1.a);
        case 24: return saturate(dot((a1.rgb - 0.5) * 2, (a2.rgb - 0.5) * 2)).xxxx;
        case 25: return a0 + a1 * a2;
        case 26: return a0 * a1 + (1 - a0) * a2;
        default: return cur;
    }
}

// One texture stage of the cascade (D3D's stage k): false when COLOROP is DISABLE (the cascade ends there).
bool Stage(uint k, VOut i, float4 dif, float4 spe, inout float4 cur, inout float4 temp)
{
    uint cop = Op[k].x, aop = Op[k].y;
    if (cop == 1) return false;
    float4 tex = Sample(k, i);
    float3 c = saturate(Combine(cop, Arg(CArg[k].x, dif, cur, tex, spe, temp), Arg(CArg[k].y, dif, cur, tex, spe, temp),
                                Arg(CArg[k].z, dif, cur, tex, spe, temp), dif, cur, tex).rgb);
    float a = aop == 1 ? cur.a : saturate(Combine(aop, Arg(AArg[k].x, dif, cur, tex, spe, temp), Arg(AArg[k].y, dif, cur, tex, spe, temp),
                                                  Arg(AArg[k].z, dif, cur, tex, spe, temp), dif, cur, tex).a);
    if (Op[k].z == 5) temp = float4(c, a); else cur = float4(c, a);
    return true;
}

// Entry points (UE2GpuDevice picks one per pipeline; the same cascade, render scheduling only, not what is drawn):
// alphaTest false (passes with ALPHATESTENABLE 0) leaves out the discard, which on tile-based GPUs keeps hidden-surface
// removal for the draw; two (passes with at most two stages before DISABLE, or a terrain pixel shader) unrolls the cascade
// to two stages: far fewer registers than the general loop, so the GPU keeps more pixels in flight.
float4 Shade(VOut i, bool alphaTest, bool two)
{
    float4 dif = i.dif, spe = i.spe, cur = dif, temp = 0;
    if (Misc.x == 1 || Misc.x == 2)
    {
        float4 w = Sample(0, i);
        float4 r = Sample(1, i) * w.r + Sample(2, i) * w.g + Sample(3, i) * w.b;
        if (Misc.x == 2) r += Sample(4, i) * w.a;
        cur = saturate(r * dif * 2);
    }
    else if (two)
    {
        if (Stage(0, i, dif, spe, cur, temp)) Stage(1, i, dif, spe, cur, temp);
    }
    else
    {
        [loop] for (uint k = 0; k < 8; k++)
            if (!Stage(k, i, dif, spe, cur, temp)) break;
    }
    if (alphaTest && Misc.y != 0 && !(round(cur.a * 255) > (float)Misc.z)) discard;
    if (Fog.z != 0)
    {
        float f = saturate((Fog.y - i.w) / (Fog.y - Fog.x));
        cur.rgb = lerp(FogColor.rgb, cur.rgb, f);
    }
    return cur;
}

// The fixed cascade (UE2GpuDevice.FastWords picks it): at most four stages, each colour / alpha op SELECTARG1 / SELECTARG2 /
// MODULATE / MODULATE2X / MODULATE4X / BLENDTEXTUREALPHA of DIFFUSE / CURRENT / TEXTURE / TFACTOR without modifiers into
// CURRENT, no terrain pixel shader. The device packs per stage and channel group a word: bits 0-2 and 3-5 the two arguments
// (0..3 the D3DTA source, 4 one), bits 6-7 log2 of the scale, bit 8 BLENDTEXTUREALPHA; alpha op DISABLE (Op[k].y 1) keeps
// CURRENT's alpha as Stage does. Each op's value is the expression Combine forms (a1 * a2 * scale, a SELECT being its argument
// times one times one, exact; a1 * tex.a + a2 * (1 - tex.a)), so the cascade is Stage's with the argument and op switches
// decided by the device: render scheduling, not what is drawn.
float4 FastArg(uint s, float4 dif, float4 cur, float4 tex)
{
    return s == 0 ? dif : s == 1 ? cur : s == 2 ? tex : s == 3 ? TFactor : float4(1, 1, 1, 1);
}
float4 FastOp(uint w, float4 dif, float4 cur, float4 tex)
{
    float4 a1 = FastArg(w & 7, dif, cur, tex), a2 = FastArg((w >> 3) & 7, dif, cur, tex);
    if ((w & 0x100) != 0) return a1 * tex.a + a2 * (1 - tex.a);
    return a1 * a2 * (float)(1u << ((w >> 6) & 3));
}
void FastStage(uint k, VOut i, float4 dif, inout float4 cur)
{
    float4 tex = Sample(k, i);
    float3 c = saturate(FastOp(CArg[k].w, dif, cur, tex).rgb);
    float a = Op[k].y == 1 ? cur.a : saturate(FastOp(AArg[k].w, dif, cur, tex).a);
    cur = float4(c, a);
}
float4 ShadeFast(VOut i, bool alphaTest)
{
    float4 dif = i.dif, cur = dif;
    FastStage(0, i, dif, cur);
    if (Op[1].x != 1)
    {
        FastStage(1, i, dif, cur);
        if (Op[2].x != 1)
        {
            FastStage(2, i, dif, cur);
            if (Op[3].x != 1) FastStage(3, i, dif, cur);
        }
    }
    if (alphaTest && Misc.y != 0 && !(round(cur.a * 255) > (float)Misc.z)) discard;
    if (Fog.z != 0)
    {
        float f = saturate((Fog.y - i.w) / (Fog.y - Fog.x));
        cur.rgb = lerp(FogColor.rgb, cur.rgb, f);
    }
    return cur;
}

float4 fs_main(VOut i) : SV_Target { return Shade(i, true, false); }
float4 fs_noat(VOut i) : SV_Target { return Shade(i, false, false); }
float4 fs_two(VOut i) : SV_Target { return Shade(i, true, true); }
float4 fs_twonoat(VOut i) : SV_Target { return Shade(i, false, true); }
float4 fs_fast(VOut i) : SV_Target { return ShadeFast(i, true); }
float4 fs_fastnoat(VOut i) : SV_Target { return ShadeFast(i, false); }

// Cascade permutations (render scheduling only, not what is drawn): fs_perm is Shade with what the FU words tell it per
// pixel fixed at compile time instead - the terrain pixel shader, the stage count, each stage's ops, the arguments those ops
// read and its result register, the cube stage, the alpha test - so the compiler folds Stage's switches away and a pixel
// costs its texture reads and a few multiplies. Each value is formed by the same Arg / Combine expression as in Stage.
// One blob per line of ue2ff.perms.txt (build.sh puts the line's PERM_* defines in front of this file); UE2GpuDevice
// gives a pass the permutation of its cascade when the table has it, else the entries above.
//   PERM_PS      EPixelShader (0 the cascade)
//   PERM_STAGES  stages before DISABLE (PERM_PS 0)
//   PERM_OPS     per stage { COLOROP, COLORARG0, COLORARG1, COLORARG2, ALPHAOP, ALPHAARG0, ALPHAARG1, ALPHAARG2, RESULTARG }
//   PERM_CUBE    the cube stage + 1 (Misc.w), 0 none
//   PERM_AT      1: a pass with ALPHATESTENABLE
#ifdef PERM_PS
float4 PermSample(uint k, VOut i)
{
    if (PERM_CUBE == k + 1) return T8.Sample(S8, i.cub);
    switch (k)
    {
        case 0: return T0.Sample(S0, i.uv01.xy / i.q03.x);
        case 1: return T1.Sample(S1, i.uv01.zw / i.q03.y);
        case 2: return T2.Sample(S2, i.uv23.xy / i.q03.z);
        case 3: return T3.Sample(S3, i.uv23.zw / i.q03.w);
        case 4: return T4.Sample(S4, i.uv45.xy / i.q47.x);
        case 5: return T5.Sample(S5, i.uv45.zw / i.q47.y);
        case 6: return T6.Sample(S6, i.uv67.xy / i.q47.z);
        default: return T7.Sample(S7, i.uv67.zw / i.q47.w);
    }
}

#if PERM_PS == 0
static const uint PermOps[PERM_STAGES][9] = { PERM_OPS };
void PermStage(uint k, VOut i, float4 dif, float4 spe, inout float4 cur, inout float4 temp)
{
    uint cop = PermOps[k][0], aop = PermOps[k][4];
    float4 tex = PermSample(k, i);
    float3 c = saturate(Combine(cop, Arg(PermOps[k][1], dif, cur, tex, spe, temp), Arg(PermOps[k][2], dif, cur, tex, spe, temp),
                                Arg(PermOps[k][3], dif, cur, tex, spe, temp), dif, cur, tex).rgb);
    float a = aop == 1 ? cur.a : saturate(Combine(aop, Arg(PermOps[k][5], dif, cur, tex, spe, temp), Arg(PermOps[k][6], dif, cur, tex, spe, temp),
                                                  Arg(PermOps[k][7], dif, cur, tex, spe, temp), dif, cur, tex).a);
    if (PermOps[k][8] == 5) temp = float4(c, a); else cur = float4(c, a);
}
#endif

float4 fs_perm(VOut i) : SV_Target
{
    float4 dif = i.dif, spe = i.spe, cur = dif, temp = 0;
#if PERM_PS != 0
    float4 w = PermSample(0, i);
    float4 r = PermSample(1, i) * w.r + PermSample(2, i) * w.g + PermSample(3, i) * w.b;
#if PERM_PS == 2
    r += PermSample(4, i) * w.a;
#endif
    cur = saturate(r * dif * 2);
#else
    [unroll] for (uint k = 0; k < PERM_STAGES; k++) PermStage(k, i, dif, spe, cur, temp);
#endif
#if PERM_AT
    if (!(round(cur.a * 255) > (float)Misc.z)) discard;
#endif
    if (Fog.z != 0)
    {
        float f = saturate((Fog.y - i.w) / (Fog.y - Fog.x));
        cur.rgb = lerp(FogColor.rgb, cur.rgb, f);
    }
    return cur;
}
#endif
