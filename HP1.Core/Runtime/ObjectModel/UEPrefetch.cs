// CACHE HINTS FOR THE WALKS OVER ULevel::Actors (x86 only; no effect on any value).
//
// Every tick walks the ~3000 actors several times. An actor's reads are a chain of dependent loads (the object, its property
// bag, the slot array), the actors together are far larger than the cache (4 MB on the Steam Deck), so each walk waited for
// memory at every link of every actor. Called at index i, these ask for a link of an actor a few steps ahead, when the link
// before it has had time to arrive. A prefetch never faults, so an object the GC moves meanwhile is only a wasted hint.
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace HP1.UEScript
{
    static unsafe class UEPrefetch
    {
        const int Object = 12, Bag = 8, Values = 4;   // steps ahead

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Lines(object o, int lines)
        {
            byte* p = *(byte**)Unsafe.AsPointer(ref o);
            for (int i = 0; i < lines; i++) Sse.Prefetch0(p + i * 64);
        }

        // For a walk that reads the actors' properties.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Actors(List<UEObject> list, int i)
        {
            if (Sse.IsSupported) Ahead(list, i);
        }

        static void Ahead(List<UEObject> list, int i)
        {
            var s = CollectionsMarshal.AsSpan(list);
            if ((uint)(i + Object) < (uint)s.Length && s[i + Object] is { } far) Lines(far, 4);
            if ((uint)(i + Bag) < (uint)s.Length && s[i + Bag] is { } mid) Lines(mid.Props, 1);
            if ((uint)(i + Values) < (uint)s.Length && s[i + Values] is { } near) Lines(near.Props.SlotArray, 5);   // the hot keys (UEPropKeys.HotKeys)
        }

        // For a walk that reads only fields of the objects.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Objects(List<UEObject> list, int i)
        {
            if (Sse.IsSupported && i + Object < list.Count && list[i + Object] is { } far) Lines(far, 4);
        }
    }
}
