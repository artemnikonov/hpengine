// HP3 (D-93) device gamma ramp: the 256-entry 16-bit ramp HP3's D3DDrv hands the display from the client's Brightness,
// Contrast and Gamma (the Options page's sliders, UClient +0x7c / +0x80 / +0x84). Core computes it (UEHp3Map.PresentedGammaRamp
// says when the display shows it); the frontend applies it to the presented image (hpengine/Hp3/UE2GpuDevice) and never to the
// back buffer: the original's screenshots and ReadPixels read the back buffer, which the device ramp does not touch.
using System;

namespace HP1.UEScript.Render
{
    public static class UE2DeviceGamma
    {
        // Original: D3DDrv.dll ?UpdateGamma@UD3DRenderDevice@@UAEXPAVUViewport@@@Z [HP3 0x100124b0] (thunk 0x10001465)
        // Unless ParseParam(appCmdLine(), "NOGAMMA") (the port has no command line): G = Client->Gamma (+0x84), B = Brightness
        // (+0x7c), C = Contrast (+0x80); per i = 0..255 (x87 at PC53 [0x10012544..0x100125a1]):
        //   p = appPow((double)(i * 0.003921569f [0x10078d7c]), (double)(1.0f [0x10078d80] / G))   (Core appPow -> msvcr70 _CIpow)
        //   v = (float)(((C + 0.5f [0x100784cc]) * p * 65535.0 [0x10078d70] + (B - 0.5f) * 32768.0f [0x10078d6c]) - C * 32768.0f
        //       + 16384.0 [0x10078d60])                                                            (fstp dword)
        //   r = appRound(v) [HP3 Core 0x10118cb0]: _ftol(floor((double)v + 0.5)); r < 0 -> 0, r >= 0xffff -> 0xffff
        // and the same r in the red, green and blue ramps. Then, not GIsEditor, with a device (+0x46cc) whose Caps2 (+0x4170) has
        // D3DCAPS2_FULLSCREENGAMMA (0x20000): IDirect3DDevice8::SetGammaRamp(D3DSGR_CALIBRATE, ramp) (vtable +0x48); else GDI
        // SetDeviceGammaRamp(+0x4704, ramp), whose DC SetRes leaves 0 outside the editor [HP3 D3DDrv 0x10017022..0x1001702e]
        // before its own UpdateGamma call [0x1001703d].
        public static ushort[] Ramp(float brightness, float contrast, float gamma)
        {
            var ramp = new ushort[256];
            double e = 1.0 / (double)gamma;
            for (int i = 0; i < 256; i++)
            {
                double p = HP1.Core.Msvcr70PowSse2.Pow(i * (double)0.003921569f, e);
                double s = ((double)contrast + 0.5) * p * 65535.0 + ((double)brightness - 0.5) * 32768.0;
                s = s - (double)contrast * 32768.0 + 16384.0;
                int r = AppRound((float)s);
                ramp[i] = (ushort)(r < 0 ? 0 : r >= 0xffff ? 0xffff : r);
            }
            return ramp;
        }

        // Original: Core.dll ?appRound@@YAHM@Z [HP3 0x10118cb0]: fld dword; fadd qword 0.5 [0x101675a8]; msvcr70 floor; Core's
        // _ftol [0x10159950] (fistp qword under round-toward-zero: eax is the low dword; NaN and |x| >= 2^63 give the integer
        // indefinite 0x8000000000000000, low dword 0).
        static int AppRound(float v)
        {
            double f = Math.Floor((double)v + 0.5);
            long l = double.IsNaN(f) || f >= 9.2233720368547758e18 || f < -9.2233720368547758e18 ? long.MinValue : (long)f;
            return unchecked((int)l);
        }

        // The ramp the display shows as it is: every entry i * 257.
        public static bool IsIdentity(ushort[] ramp)
        {
            for (int i = 0; i < 256; i++) if (ramp[i] != i * 257) return false;
            return true;
        }
    }
}
