// HP3 presentation with the device gamma ramp (UE2GpuDevice.Present): one triangle over the target samples the finished
// frame (linear: the canvas stretched over the window as the plain blit does) and maps each channel through the 256-entry
// 16-bit ramp Core computed (HP1.Core UE2DeviceGamma.Ramp, UD3DRenderDevice::UpdateGamma [HP3 D3DDrv 0x100124b0]): the
// channel's 8-bit value picks the entry, as the display's ramp does at scan-out. Fragment uniforms: the ramp / 65535,
// four entries per float4.

struct VOut
{
    float4 pos : SV_Position;
    [[vk::location(0)]] float2 uv : TEXCOORD0;
};

VOut vs_main(uint id : SV_VertexID)
{
    VOut o;
    float2 p = float2((id << 1) & 2, id & 2);   // (0,0) (2,0) (0,2): the triangle covering the target
    o.uv = p;
    o.pos = float4(p.x * 2 - 1, 1 - p.y * 2, 0, 1);
    return o;
}

[[vk::binding(0, 3)]] cbuffer FU : register(b0, space3)
{
    float4 Ramp[64];
};

[[vk::combinedImageSampler]] [[vk::binding(0, 2)]] Texture2D<float4> Frame : register(t0, space2);
[[vk::combinedImageSampler]] [[vk::binding(0, 2)]] SamplerState FrameS : register(s0, space2);

float Entry(float c)
{
    uint i = (uint)round(saturate(c) * 255.0);
    return Ramp[i >> 2][i & 3];
}

float4 fs_main(VOut v) : SV_Target0
{
    float4 c = Frame.Sample(FrameS, v.uv);
    return float4(Entry(c.r), Entry(c.g), Entry(c.b), 1);
}
