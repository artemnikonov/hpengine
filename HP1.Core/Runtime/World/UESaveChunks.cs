// The passes of a save over the object table, shared with the pool (UEParallel; port scheduling, CPU only): a save runs
// inside one tick with nothing else writing Core state, and both passes only read it. The file is byte for byte the one a
// single pass writes: chunks are contiguous runs of the table, joined in table order.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UELib.Core;

namespace HP1.UEScript
{
    static class UESaveChunks
    {
        const int MaxChunks = 48, MinObjects = 16;

        static void Split(int count, Action<int, int, int> chunk, out int chunks)
        {
            int n = chunks = Math.Clamp(count / MinObjects, 1, MaxChunks);
            UEParallel.Run(n, c => chunk(c, (int)((long)count * c / n), (int)((long)count * (c + 1) / n)));
        }

        // A value the walk of the references looks into: a property of Owner, or a local of its state frame.
        internal readonly record struct Ref(UEObject Owner, string Key, bool Local, object Value);

        static bool Holds(object v) => v is UEObject or UEObject[] || v is System.Collections.IList && v is not string;

        // Walks the table as it grows: for each object in table order, visit gets each value that can hold an object: the
        // properties that are not transient, then the locals of the state frame. visit runs on the caller and appends new
        // objects to the table. skip: an object whose properties are not walked; transient: its class's transient names (null:
        // none), asked on the caller.
        internal static void WalkReferences(List<UEObject> table, Func<UEObject, bool> skip, Func<UClass, HashSet<string>> transient, Action<Ref> visit)
        {
            for (int from = 0, to; from < table.Count; from = to)
            {
                to = table.Count;
                int first = from;
                var names = new HashSet<string>[to - from];
                var skipped = new bool[to - from];
                for (int i = from; i < to; i++)
                {
                    UEObject o = table[i];
                    if (skipped[i - from] = skip is not null && skip(o)) continue;
                    names[i - from] = transient(o.Class);
                    _ = o.StateFrame?.Variables;   // made on first access: here, not on a pool thread
                }
                var found = new List<Ref>[MaxChunks];
                Split(to - from, (c, a, b) =>
                {
                    var refs = new List<Ref>();
                    for (int i = a; i < b; i++)
                    {
                        if (skipped[i]) continue;
                        UEObject o = table[first + i];
                        HashSet<string> not = names[i];
                        foreach (var kv in o.Props) if (Holds(kv.Value) && !(not is not null && not.Contains(kv.Key))) refs.Add(new Ref(o, kv.Key, false, kv.Value));
                        if (o.StateFrame?.Variables is { } vars) foreach (var kv in vars) if (Holds(kv.Value)) refs.Add(new Ref(o, kv.Key, true, kv.Value));
                    }
                    found[c] = refs;
                }, out int chunks);
                for (int c = 0; c < chunks; c++) foreach (Ref r in found[c]) visit(r);
            }
        }

        // write(writer, i, chunk) for every i of 0..count-1, the bytes appended to w in the order of i. The transient names
        // and the state locals of every object exist by now (WalkReferences).
        internal static void Write(BinaryWriter w, int count, Action<BinaryWriter, int, int> write)
        {
            var parts = new MemoryStream[MaxChunks];
            Split(count, (c, a, b) =>
            {
                var ms = parts[c] = new MemoryStream(1 << 16);
                using var part = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
                for (int i = a; i < b; i++) write(part, i, c);
            }, out int chunks);
            if (w.BaseStream is MemoryStream whole)   // one growth, not one per doubling
            {
                w.Flush();
                long total = whole.Position + (1 << 16);
                for (int c = 0; c < chunks; c++) total += parts[c].Length;
                if (total > whole.Capacity) whole.Capacity = (int)total;
            }
            for (int c = 0; c < chunks; c++) w.Write(parts[c].GetBuffer(), 0, (int)parts[c].Length);
        }

        internal const int Chunks = MaxChunks;
    }
}
