// HP3 stage 4 (D-93): the camera scene node's matrices, ported from the HP3 Engine.dll disassembly. x87 at PC53 (control
// word 0x027F, see UE2EmitterMath.cs): a register chain rounds to the double grid per operation, fstp dword to float.
// Judge: tools/hp3/bsp_judge.py camera (the real UpdateMatrices under unicorn vs runtime_poc --hp3-camera).
using System;
using HP1.Core;
using Vector3 = HP1.UEScript.UEVector;

namespace HP1.UEScript.Render
{
    public static class UE2SceneMatrices
    {
        static X53 X(float v) => X53.From(v);
        static X53 D(double v) => X53.From(v);
        static X53 R(X53 v) => X53.Round53(v);

        // Core.dll ?NEAR_CLIPPING_PLANE@@3MA [HP3 0x10199928] = 1.0, ?FAR_CLIPPING_PLANE@@3MA [HP3 0x1019992c] = 65536.0
        // (initialized data; D3DDrv's console command NEARCLIP [HP3 D3DDrv UD3DRenderDevice::Exec body 0x10012700] can write
        // NEAR_CLIPPING_PLANE, no shipped trigger; that path is not supported here).
        public const float NearClippingPlane = 1f, FarClippingPlane = 65536f;
        // Engine.dll [HP3 0x10675f78]: the double PI / 360 UpdateMatrices scales the FOV by.
        const double HalfFovScale = 0.008726646259971648;

        // Original: Engine.dll not exported: FUN_10497e50 [HP3 0x10497e50] (UpdateMatrices; the last call of
        // ??0FCameraSceneNode@@QAE@PAVUViewport@@PAVFRenderTarget@@PAVAActor@@VFVector@@VFRotator@@M@Z [HP3 0x1049aa90]):
        // WorldToCamera (+0x14) = Translate(-ViewOrigin) * InverseRotation(ViewRotation) * Swap, Swap's rows (0,0,1,0),
        // (Viewport+0x94,0,0,0), (0,Viewport+0x98,0,0), (0,0,0,1) [0x10498204]; Projection (+0x94) = the perspective
        // matrix [0x10497980] of half FOV fov * PI/360 (stored as float) on both axes, MultFOV 1 and width / height.
        // The orthographic RendMaps (13, 14, 15: the editor's top/front/side views) are not ported: they stop loudly.
        public static (float[] View, float[] Projection) Compute(Vector3 origin, UERotator rot, float fov, int width, int height,
                                                                 float viewportScaleX, float viewportScaleY, int rendMap)
        {
            if (rendMap is 13 or 14 or 15)
                throw new NotSupportedException($"UE2SceneMatrices: orthographic RendMap {rendMap} is not ported (UpdateMatrices 0x10497ff5)");
            // 0x10497e6f: the translation's row 3 holds the negated origin (fchs on the float: exact).
            var view = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -origin.x, -origin.y, -origin.z, 1 };
            // 0x10497f48..0x10497fbf: WorldToCamera = WorldToCamera * InverseRotation (the rotation builder's thunk 0x103081f7).
            view = UEHp3Matrix.Mul(view, UEHp3Matrix.InverseRotation(rot));
            var swap = new float[] { 0, 0, 1, 0, viewportScaleX, 0, 0, 0, 0, viewportScaleY, 0, 0, 0, 0, 0, 1 };
            view = UEHp3Matrix.Mul(view, swap);                                   // 0x104982ab
            // 0x10498438: half FOV = float(fov * PI/360); MultFOVY = float(width) / float(height), each an fild, the
            // quotient stored as float.
            float half = (float)R(X(fov) * D(HalfFovScale)).ToFloat();
            float aspect = R(X53.Div53(X53.From(width), X53.From(height))).ToFloat();
            return (view, Perspective(half, half, 1f, aspect, NearClippingPlane, FarClippingPlane));
        }

        // The scene node's matrices as UpdateMatrices leaves them (offsets in FSceneNode).
        public sealed class View
        {
            public float[] WorldToScreen, ScreenToWorld;     // +0x114 = WorldToCamera * Projection, +0x154 = inv(Projection) * inv(WorldToCamera)
            public float[] WorldToCamera, CameraToWorld;     // +0x14, +0x54
            public float[] Projection, InvProjection;        // +0x94, +0xd4
            public float Determinant;                        // +0x1b8 (of WorldToScreen)
            public float[] ScreenX, ScreenY;                 // +0x1a0, +0x1ac: (2/width, 0, 0, 0) and (0, 2/height, 0, 0) through +0x154, xyz
        }

        // Original: Engine.dll not exported: FUN_10497e50 [HP3 0x10497e50] (UpdateMatrices), the whole body: Compute's two
        // matrices, then +0x54 = Inverse(+0x14) [0x104982eb], +0xd4 = Inverse(+0x94) [0x104984c9], +0x114 = +0x14 * +0x94
        // [0x1049850d], +0x154 = +0xd4 * +0x54 [0x10498551], +0x1b8 = Determinant(+0x114) stored as float, +0x1a0 / +0x1ac
        // the screen axes [0x10498595..0x10498777].
        public static View ComputeAll(Vector3 origin, UERotator rot, float fov, int width, int height,
                                      float viewportScaleX, float viewportScaleY, int rendMap)
        {
            var (w2c, proj) = Compute(origin, rot, fov, width, height, viewportScaleX, viewportScaleY, rendMap);
            var v = new View { WorldToCamera = w2c, Projection = proj, CameraToWorld = Inverse(w2c), InvProjection = Inverse(proj) };
            v.WorldToScreen = UEHp3Matrix.Mul(w2c, proj);
            v.ScreenToWorld = UEHp3Matrix.Mul(v.InvProjection, v.CameraToWorld);
            v.Determinant = UEHp3CoreMath.Determinant(v.WorldToScreen);
            v.ScreenX = Axis(R(X53.Div53(X(2f), X53.From(width))).ToFloat(), 0f, v.ScreenToWorld);
            v.ScreenY = Axis(0f, R(X53.Div53(X(2f), X53.From(height))).ToFloat(), v.ScreenToWorld);
            return v;
        }

        // The screen axis (2 / size, 0, 0, 0) (x) or (0, 2 / size, 0, 0) through ScreenToWorld; 2 / size: fdivr of fild(size),
        // stored as float (UpdateMatrices 0x10498595.., the child FLevelSceneNode constructor 0x104973a5..).
        public static float[] ScreenAxis(bool x, int size, float[] screenToWorld)
        {
            float s = R(X53.Div53(X(2f), X53.From(size))).ToFloat();
            return x ? Axis(s, 0f, screenToWorld) : Axis(0f, s, screenToWorld);
        }

        // (a, b, 0, 0) * M, xyz: per column ((v0 M0j + v1 M1j) + v2 M2j) + v3 M3j, each product and sum at PC53 [0x104985da..].
        static float[] Axis(float a, float b, float[] m)
        {
            var o = new float[3];
            for (int j = 0; j < 3; j++)
                o[j] = R(R(R(R(X(a) * X(m[j])) + R(X(b) * X(m[4 + j]))) + R(X(0f) * X(m[8 + j]))) + R(X(0f) * X(m[12 + j]))).ToFloat();
            return o;
        }

        // The far plane's distance [0x1049a3c0..0x1049a438]: the zone actor's flag 4 (+0x414) and ShowFlags 0x80000 ->
        // the zone's DistanceFogEnd (+0x43c) unless it compares below (or unordered with) the player's
        // CurrentDistanceFogEnd (+0x6a4), which is taken then; otherwise FAR_CLIPPING_PLANE.
        public static float FarDistance(int zoneFlags414, float zoneFogEnd, uint showFlags, float currentFogEnd)
        {
            if ((zoneFlags414 & 4) == 0 || (showFlags & 0x80000) == 0) return FarClippingPlane;
            return (X53.Fcom(X(zoneFogEnd), X(currentFogEnd)) & 1) != 0 ? currentFogEnd : zoneFogEnd;
        }

        // Original: Engine.dll not exported: FUN_10499a20 [HP3 0x10499a20] (FCameraSceneNode vtable +0x24, the view's
        // frustum), the perspective branch [0x10499f70..0x1049a519] (RendMap 0xd/0xe/0xf, the orthographic one, is not
        // supported: no shipped trigger in play). Corners Deproject(x, y, 0, NEAR) for x outer, y inner in {-1, 1};
        // four side planes through the view origin (+0x194), wound by the sign of Determinant(+0x114) stored as a float
        // (>= 0 or unordered: (O,c0,c1) (O,c2,c0) (O,c3,c2) (O,c1,c3), else reversed); a viewport that is not wire adds the
        // far plane: N = SafeNormal(Deproject(0,0,0,NEAR) - O), W = (N far + O) . N as the disassembly orders it.
        public static UEHp3ConvexVolume Frustum(View v, Vector3 o, int rendMap, bool isWire, float far)
        {
            if (rendMap == 0xd || rendMap == 0xe || rendMap == 0xf)
                throw new NotSupportedException("HP3 FCameraSceneNode frustum: the orthographic branch [0x10499a72] is not ported");
            var c = new Vector3[4];
            float[] xy = { -1f, 1f };
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    c[i * 2 + j] = UE2SpriteRender.Deproject(v.ScreenToWorld, xy[i], xy[j], 0f, NearClippingPlane);
            var cv = new UEHp3ConvexVolume();
            void Set(int k, (Vector3 n, float w) p) { cv.Planes[k * 4] = p.n.x; cv.Planes[k * 4 + 1] = p.n.y; cv.Planes[k * 4 + 2] = p.n.z; cv.Planes[k * 4 + 3] = p.w; }
            float det = UEHp3CoreMath.Determinant(v.WorldToScreen);
            if ((X53.Fcom(X(det), X(0f)) & 5) == 1)
            {
                Set(0, UEHp3CoreMath.Plane(o, c[1], c[0])); Set(1, UEHp3CoreMath.Plane(o, c[0], c[2]));
                Set(2, UEHp3CoreMath.Plane(o, c[2], c[3])); Set(3, UEHp3CoreMath.Plane(o, c[3], c[1]));
            }
            else
            {
                Set(0, UEHp3CoreMath.Plane(o, c[0], c[1])); Set(1, UEHp3CoreMath.Plane(o, c[2], c[0]));
                Set(2, UEHp3CoreMath.Plane(o, c[3], c[2])); Set(3, UEHp3CoreMath.Plane(o, c[1], c[3]));
            }
            cv.NumPlanes = 4;
            if (isWire) return cv;
            var (n, w) = FarPlane(v.ScreenToWorld, o, far);
            cv.Planes[16] = n.x; cv.Planes[17] = n.y; cv.Planes[18] = n.z; cv.Planes[19] = w;
            cv.NumPlanes = 5;
            return cv;
        }

        // The far plane at a distance [0x1049a45b..0x1049a50a; the same sequence in FUN_104bcae0 0x104bcca0..]:
        // N = SafeNormal(Deproject(0,0,0,NEAR) - O), W = ((N.y far + O.y) N.y + (float(N.z far) + O.z) N.z)
        // + float(N.x far + O.x) N.x.
        public static (Vector3 n, float w) FarPlane(float[] screenToWorld, Vector3 o, float far)
        {
            Vector3 d = UE2SpriteRender.Deproject(screenToWorld, 0f, 0f, 0f, NearClippingPlane);
            Vector3 n = UE2Math.SafeNormal(new Vector3(R(X(d.x) - X(o.x)).ToFloat(), R(X(d.y) - X(o.y)).ToFloat(), R(X(d.z) - X(o.z)).ToFloat()));
            float px = R(R(X(n.x) * X(far)) + X(o.x)).ToFloat();
            float pz = R(X(n.z) * X(far)).ToFloat();
            X53 w = R(R(R(R(R(X(n.y) * X(far)) + X(o.y)) * X(n.y)) + R(R(X(pz) + X(o.z)) * X(n.z))) + R(X(px) * X(n.x)));
            return (n, w.ToFloat());
        }

        // Original: Core.dll ?Inverse@FMatrix@@QAE?AV1@XZ [HP3 0x10108850]: Identity when the determinant (register) is 0;
        // else inv = 1 / det and the cofactors per the disassembly: in each block of four outputs three 2x2 minors stay
        // in registers and three are stored as floats (marked f), the outputs are ((a m - b m) + f m) * inv.
        // into (allocation only, NOT ORIGINAL): the array the result is written to, every element (not m); null: a new one.
        public static float[] Inverse(float[] m, float[] into = null)
        {
            X53 det = UEHp3CoreMath.DeterminantX(m);
            if ((X53.Fcom(det, X(0f)) & 0x44) == 0x40) return UEHp3Matrix.Set(into, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
            X53 inv = X53.Div53(X(1f), det);
            X53 M(int i) => X(m[i]);
            X53 Mn(int a, int b, int c, int d) => R(R(M(a) * M(b)) - R(M(c) * M(d)));
            X53 Fl(X53 v) => X(v.ToFloat());
            float O(X53 a, int ma, X53 b, int mb, X53 f, int mf, bool neg)
            {
                X53 v = R(R(R(R(a * M(ma)) - R(b * M(mb))) + R(f * M(mf))) * inv);
                return (neg ? -v : v).ToFloat();
            }
            var o = into ?? new float[16];
            // block 1 [0x10108879..0x101089b8]
            X53 A = Mn(15, 10, 11, 14), B = Mn(15, 6, 7, 14), C = Fl(Mn(11, 6, 7, 10));
            o[0] = O(A, 5, B, 9, C, 13, false);
            X53 D = Mn(15, 2, 14, 3), E = Fl(Mn(11, 2, 3, 10));
            o[1] = O(A, 1, D, 9, E, 13, true);
            X53 F = Fl(Mn(7, 2, 6, 3));
            o[2] = O(B, 1, D, 5, F, 13, false);
            o[3] = O(C, 1, E, 5, F, 9, true);
            o[4] = O(A, 4, B, 8, C, 12, true);
            o[5] = O(A, 0, D, 8, E, 12, false);
            o[6] = O(B, 0, D, 4, F, 12, true);
            o[7] = O(C, 0, E, 4, F, 8, false);
            // block 2 [0x101089bc..]
            X53 G = Mn(15, 9, 11, 13), H = Mn(15, 5, 7, 13), I = Fl(Mn(11, 5, 7, 9));
            o[8] = O(G, 4, H, 8, I, 12, false);
            X53 J = Mn(15, 1, 13, 3), K = Fl(Mn(11, 1, 9, 3));
            o[9] = O(G, 0, J, 8, K, 12, true);
            X53 L = Fl(Mn(7, 1, 5, 3));
            o[10] = O(H, 0, J, 4, L, 12, false);
            o[11] = O(I, 0, K, 4, L, 8, true);
            // block 3 [..0x10108b50]
            X53 P = Mn(14, 9, 13, 10), Q = Mn(5, 14, 6, 13), S = Fl(Mn(5, 10, 6, 9));
            o[12] = O(P, 4, Q, 8, S, 12, true);
            X53 T = Mn(14, 1, 13, 2), U = Fl(Mn(1, 10, 9, 2));
            o[13] = O(P, 0, T, 8, U, 12, false);
            X53 V = Fl(Mn(6, 1, 5, 2));
            o[14] = O(Q, 0, T, 4, V, 12, true);
            o[15] = O(S, 0, U, 4, V, 8, false);
            return o;
        }

        // Original: Engine.dll not exported: FUN_10497980 [HP3 0x10497980] (FPerspectiveMatrix(HalfFOVX, HalfFOVY, MultFOVX,
        // MultFOVY, MinZ, MaxZ), thunk 0x10308b7f, called by UpdateMatrices 0x10498498): M00 = MultFOVX / appTan(HalfFOVX),
        // M11 = MultFOVY / appTan(HalfFOVY) (appTan: Core ?appTan@@YANN@Z, fptan, UEX87Transcendental.AppTan; the quotient
        // at PC53 against the qword operand), M22 = MaxZ / (MaxZ - MinZ), M23 = 1, M32 = -(MinZ * M22) from the register.
        static float[] Perspective(float halfX, float halfY, float multX, float multY, float minZ, float maxZ)
        {
            X53 q = X53.Div53(X(maxZ), R(X(maxZ) - X(minZ)));                          // 0x10497983..0x10497991
            float m32 = (-R(X(minZ) * q)).ToFloat(), m22 = q.ToFloat();                      // fchs; fstp; fstp
            float m11 = X87Ext.Div53(X87Ext.From(multY), UEX87Transcendental.AppTan(X87Ext.From(halfY))).ToFloat();
            float m00 = X87Ext.Div53(X87Ext.From(multX), UEX87Transcendental.AppTan(X87Ext.From(halfX))).ToFloat();
            return new float[] { m00, 0, 0, 0, 0, m11, 0, 0, 0, 0, m22, 1, 0, 0, m32, 0 };
        }
    }
}
