// HP3 frame executor GPU device (UE2GpuDevice), the vertex cache's gather (render scheduling only, DECISIONS 2026-12-21
// "HP3 executor GPU vertex cache"): for a cached draw, list vertex i of the draw = the stream set's cached vertex I[IOff + i],
// its VFloats (46) 32-bit words copied as they are (raw loads and stores, no arithmetic) into the frame's gather buffer at
// word Out + 46 * i - the bytes UE2GpuDevice.Vertices would have written there.
// One dispatch copies the runs of up to seven entries (a run: consecutive draws of one entry, their index lists and gather
// ranges following each other): the entries in V0-V6, the run table in I from word Table, 4 words a run in output order:
// Start (the run's first word among the dispatch's Words), IOff, Out (the word of its first vertex in O), the entry's slot.
// One thread per output word (a grid-stride loop of Stride threads), so neighbouring threads store neighbouring words; a
// dispatch per draw, one thread per vertex, cost ~10 us a draw on Metal (serial dispatches, 46 dependent loads a thread).
// Bindings as SDL_GPU wants them for a compute shader: read-only storage buffers I (the frame's index lists and run tables)
// and V0-V6 in set 0 / t0-t7 space0, the read-write storage buffer O (one of the frame's gather buffers) in set 1 / u0
// space1, the uniform buffer in set 2 / b0 space2. The MSL build (MSL_BINDINGS) numbers them as SDL's Metal backend binds
// them: [[buffer]] uniform 0, read-only 1-8, read-write 9.
#ifdef MSL_BINDINGS
#define B_R 1
#define B_O 9
#else
#define B_R 0
#define B_O 0
#endif
[[vk::binding(B_R + 0, 0)]] ByteAddressBuffer I : register(t0, space0);
[[vk::binding(B_R + 1, 0)]] ByteAddressBuffer V0 : register(t1, space0);
[[vk::binding(B_R + 2, 0)]] ByteAddressBuffer V1 : register(t2, space0);
[[vk::binding(B_R + 3, 0)]] ByteAddressBuffer V2 : register(t3, space0);
[[vk::binding(B_R + 4, 0)]] ByteAddressBuffer V3 : register(t4, space0);
[[vk::binding(B_R + 5, 0)]] ByteAddressBuffer V4 : register(t5, space0);
[[vk::binding(B_R + 6, 0)]] ByteAddressBuffer V5 : register(t6, space0);
[[vk::binding(B_R + 7, 0)]] ByteAddressBuffer V6 : register(t7, space0);
[[vk::binding(B_O, 1)]] RWByteAddressBuffer O : register(u0, space1);
[[vk::binding(0, 2)]] cbuffer G : register(b0, space2)
{
    uint Table;   // the run table's first word in I
    uint Runs;    // its runs
    uint Words;   // the dispatch's output words
    uint Stride;  // the dispatch's threads
};

uint Vert(uint slot, uint a)
{
    switch (slot)
    {
        case 0: return V0.Load(a);
        case 1: return V1.Load(a);
        case 2: return V2.Load(a);
        case 3: return V3.Load(a);
        case 4: return V4.Load(a);
        case 5: return V5.Load(a);
        default: return V6.Load(a);
    }
}

[numthreads(64, 1, 1)]
void cs_main(uint3 id : SV_DispatchThreadID)
{
    for (uint w = id.x; w < Words; w += Stride)
    {
        // the last run starting at or before w
        uint lo = 0, hi = Runs - 1;
        while (lo < hi)
        {
            uint mid = (lo + hi + 1) / 2;
            if (I.Load((Table + 4 * mid) * 4) <= w) lo = mid; else hi = mid - 1;
        }
        uint4 r = I.Load4((Table + 4 * lo) * 4);
        uint x = w - r.x, v = x / 46, k = x - v * 46;
        O.Store((r.z + x) * 4, Vert(r.w, (I.Load((r.y + v) * 4) * 46 + k) * 4));
    }
}
