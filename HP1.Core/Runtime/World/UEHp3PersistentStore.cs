// HP3 KWGame.dll: kwGame.PersistentStore's two natives — the sorted key table behind every Persistence_Save*/Restore*.
// Source: KWGame.dll disassembly + decompile, Core.dll for the FString operators.
// Keys at +0x444, Values at +0x450 (layout_judge). The key is FString::Caps of the argument [Core 0x1010f3c0]: a..z
// minus 0x20, nothing else. Every comparison is FString's operator>, <=, == = appStricmp = msvcr70 _wcsicmp
// [Core 0x10118e50], which in the C locale lowers A..Z and compares code units. (Whether the game ever leaves the C
// locale is not read; shipped keys are ASCII.)
using System;
using System.Collections.Generic;

namespace HP1.UEScript
{
    public static class UEHp3PersistentStore
    {
        public static readonly string[] NativeNames = { "FindSlot", "CreateSlot" };

        static string Caps(string s)
        {
            char[] c = (s ?? "").ToCharArray();
            for (int i = 0; i < c.Length; i++) if (c[i] > 0x60 && c[i] < 0x7b) c[i] = (char)(c[i] - 0x20);
            return new string(c);
        }
        internal static int Wcsicmp(string a, string b)
        {
            static int L(char c) => c >= 'A' && c <= 'Z' ? c + 0x20 : c;
            for (int i = 0; ; i++)
            {
                int x = i < a.Length ? L(a[i]) : 0, y = i < b.Length ? L(b[i]) : 0;
                if (x != y) return x < y ? -1 : 1;
                if (x == 0) return 0;
            }
        }
        static List<object> Arr(UEObject o, string prop)
        {
            if (o.GetProp(prop) is List<object> l) return l;
            o.Props[prop] = l = new List<object>();
            return l;
        }

        // Original: KWGame.dll ?execFindSlot@APersistentStore@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x10001019, body not exported: FUN_1000d9f0]
        public static int FindSlot(UEObject store, string name)
        {
            List<object> keys = Arr(store, "Keys");
            if (keys.Count == 0) return -1;
            string k = Caps(name);
            int lo = 0, hi = keys.Count - 1;
            while (lo < hi)
            {
                int mid = (hi + lo) / 2;
                if (Wcsicmp(k, (string)keys[mid] ?? "") > 0) lo = mid + 1; else hi = mid;
            }
            return Wcsicmp(k, (string)keys[lo] ?? "") == 0 ? lo : -1;
        }

        // Original: KWGame.dll ?execCreateSlot@APersistentStore@@QAEXAAUFFrame@@QAX@Z [HP3 thunk 0x100010f0, body not exported: FUN_1000d730]
        public static int CreateSlot(UEObject store, string name)
        {
            List<object> keys = Arr(store, "Keys");
            string k = Caps(name);
            int n = keys.Count;
            if (n != 0 && Wcsicmp(k, (string)keys[n - 1] ?? "") <= 0)
            {
                for (int i = 0; i < n; i++)
                    if (Wcsicmp(k, (string)keys[i] ?? "") <= 0)
                    {
                        if (Wcsicmp(k, (string)keys[i] ?? "") != 0)
                        {
                            keys.Insert(i, k);
                            Arr(store, "Values").Insert(i, "");
                        }
                        return i;
                    }
                // "CreateSlot ERROR - Insertion sort..." log, result -1: unreachable after the test above, kept as the original's answer
                return -1;
            }
            // appended at the end: Keys grows, Values does NOT (the script's `Values[slot] = Value` extends it)
            keys.Add(k);
            return n;
        }

        public static void Register(Action<int, string, UENativeHandler> pair)
        {
            static string S(object[] a) => a.Length > 0 ? a[0] as string ?? a[0]?.ToString() ?? "" : "";
            pair(0, "FindSlot", (interp, frame, args) => UEInterpreter.Box(FindSlot(frame.Context ?? frame.Object, S(args))));
            pair(0, "CreateSlot", (interp, frame, args) => UEInterpreter.Box(CreateSlot(frame.Context ?? frame.Object, S(args))));
        }
    }
}
