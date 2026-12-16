// HP3 stage 4 (D-93), track BSP: the distance fog FLevelSceneNode::Render sets before the level is drawn, with the zone
// blend it keeps on the PlayerController (LastDistanceFogColor +0x698 .. LastZone +0x6ac, script-declared variables that
// Core owns). Ported from the HP3 Engine.dll disassembly 0x1049d8cd..0x1049dbf8 (the decompile was read alongside; it
// hides which value is on the x87 stack where). x87 at PC53 (control word 0x027F). Judge: tools/hp3/bsp_judge.py fog
// (the real FLevelSceneNode::Render on fake scene objects, state carried over frames, against runtime_poc --hp3-bsp-fog).
using HP1.Core;

namespace HP1.UEScript.Render
{
    // A fog source: ZoneInfo (bDistanceFog +0x414 bit 4, DistanceFogColor +0x434, Start +0x438, End +0x43c, BlendTime
    // +0x440) or PhysicsVolume (bDistanceFog +0x4d4 bit 1, Color +0x4d8, Start +0x4dc, End +0x4e0; no blend time).
    public sealed class UE2FogSource
    {
        public bool DistanceFog; public uint Color; public float Start, End, BlendTime;
    }

    // PlayerController's fog blend state (the HP3 Engine.u declarations at +0x698..+0x6ac).
    public sealed class UE2FogState
    {
        public uint LastDistanceFogColor;            // +0x698, FColor as a dword (B, G, R, A bytes)
        public float LastDistanceFogStart, LastDistanceFogEnd, CurrentDistanceFogEnd, TimeSinceLastFogChange;   // +0x69c..+0x6a8
        public int LastZone;                         // +0x6ac
    }

    public static class UE2LevelFog
    {
        // Core.dll ?FAR_CLIPPING_PLANE@@3MA (see UE2SceneMatrices.FarClippingPlane); ?GEdShowFogInViewports@@3HA [HP3 Core
        // 0x10197914] = 1 (initialized data; written by the editor only).
        const bool GEdShowFogInViewports = true;
        const float Million = 1000000f;              // 0x49742400

        static X87Ext X(float v) => X87Ext.From(v);
        static X87Ext R(X87Ext v) => X87Ext.Round53(v);

        // Original: Engine.dll not exported: FUN_1049d650 [HP3 0x1049d650] (FLevelSceneNode::Render) at 0x1049d98c: the zone
        // actor of the model's FZoneProperties[ViewZone] (Model +0x120, 0x18 each), LevelInfo (Level Actors[0]) when none.
        public static UE2FogSource ZoneSource(UE2FogSource[] zoneActors, UE2FogSource levelInfo, int viewZone)
            => zoneActors[viewZone] ?? levelInfo;

        // Original: Engine.dll not exported: FUN_1049d650 [HP3 0x1049d650] (FLevelSceneNode::Render, unwind text
        // "FLevelSceneNode::Render"), its fog part 0x1049d8cd..0x1049dbf8, between the opening PushState and RenderLevel:
        // 1. a top-level view (+0xc == 0) whose fog volume - the view actor's (vtable +0x1a0) PhysicsVolume (+0x14c), or the
        //    ViewTarget's (+0x5d8) HeadVolume (+0x4e4) when the ViewTarget is a Pawn (vtable +0x190 and Cast<APawn>
        //    0x103e9bb0) - has bDistanceFog: SetDistanceFog(GEdShowFogInViewports && !IsWire && ShowFlags & 0x80000, the
        //    volume's start, end, colour); no blend state touched.
        // 2. else the zone actor of ViewZone (+0x1c8; LevelInfo when the zone has none). A top-level view with ShowFlags &
        //    0x4800 blends: on a zone change the start colour may jump to the zone's (when the last start is the far plane)
        //    and the timer restarts (0, or 1e6 from zone 0); alpha = timer / BlendTime (1 when BlendTime is 0); alpha > 1 or
        //    ViewZone 0 settles on the target; start, end and R, G, B (truncated, alpha byte 0) are lerped from the last
        //    values; a zone without fog targets the far plane and stays enabled only while alpha < 1. Otherwise the zone's
        //    fog is set directly.
        // `volume`: the fog volume of step 1 (null: none). `state`: the view actor's blend state.
        public static void Apply(UE2RenderList ri, bool childView, UE2FogSource volume, UE2FogSource zone, int viewZone,
                                 uint showFlags, bool isWire, UE2FogState state)
        {
            bool showFog = (showFlags & 0x80000) != 0;
            if (!childView && volume != null && volume.DistanceFog)
            {
                ri.SetDistanceFog(GEdShowFogInViewports && !isWire && showFog, volume.Start, volume.End, volume.Color);
                return;
            }
            if (childView || (showFlags & 0x4800) == 0)
            {
                ri.SetDistanceFog(zone.DistanceFog && showFog, zone.Start, zone.End, zone.Color);
                return;
            }
            var s = state;
            if (s.LastZone != viewZone)                                         // 0x1049d9d8
            {
                if (zone.DistanceFog && (X87Ext.Fcom(X(s.LastDistanceFogStart), X(UE2SceneMatrices.FarClippingPlane)) & 0x44) == 0x40)
                    s.LastDistanceFogColor = zone.Color;
                s.TimeSinceLastFogChange = s.LastZone == 0 ? Million : 0f;
                s.LastZone = viewZone;
            }
            // 0x1049da32: fcomp BlendTime, 0.0; jnp = not equal (and not unordered).
            X87Ext alpha = (X87Ext.Fcom(X(zone.BlendTime), X(0f)) & 0x44) != 0x40
                ? X87Ext.Div53(X(s.TimeSinceLastFogChange), X(zone.BlendTime)) : X(1f);
            float start, end; uint color;
            if (zone.DistanceFog) { start = zone.Start; end = zone.End; color = zone.Color; }
            else { start = end = UE2SceneMatrices.FarClippingPlane; color = s.LastDistanceFogColor; }
            if ((X87Ext.Fcom(alpha, X(1f)) & 0x41) == 0 || viewZone == 0)       // 0x1049da91: alpha > 1.0
            {
                alpha = X(1f);
                s.LastDistanceFogStart = start; s.LastDistanceFogEnd = end; s.LastDistanceFogColor = color;
                s.TimeSinceLastFogChange = Million;
            }
            float outStart = R(R(R(X(start) - X(s.LastDistanceFogStart)) * alpha) + X(s.LastDistanceFogStart)).ToFloat();
            X87Ext outEnd = R(R(R(X(end) - X(s.LastDistanceFogEnd)) * alpha) + X(s.LastDistanceFogEnd));
            uint Lerp(int shift)
            {
                int old = (int)((s.LastDistanceFogColor >> shift) & 0xff), target = (int)((color >> shift) & 0xff);
                // fild (target - old); fmul alpha; fiadd old; _ftol2 [0x105f8858] (toward zero); the low byte kept
                return (uint)((int)R(R(X87Ext.From(target - old) * alpha) + X87Ext.From(old)).TruncateToInteger() & 0xff) << shift;
            }
            uint outColor = Lerp(16) | Lerp(8) | Lerp(0);                       // R, G, B in that order; alpha byte 0
            s.CurrentDistanceFogEnd = outEnd.ToFloat();                         // 0x1049db64
            // 0x1049db6d: a zone without fog keeps the fog on only while alpha < 1 (fcomp; test ah, 5; jnp)
            bool enable = (zone.DistanceFog || (X87Ext.Fcom(alpha, X(1f)) & 0x05) == 0x01) && showFog;
            ri.SetDistanceFog(enable, outStart, outEnd.ToFloat(), outColor);
        }
    }
}
