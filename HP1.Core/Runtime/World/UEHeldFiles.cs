// THE SOUND PACKAGES HELD IN MEMORY (NOT ORIGINAL, DECISIONS 2026-12-24 "A dialogue line loaded by name waits for the disk").
//
// A sound a script loads by a name built in play (a dialogue line, an emote) is on no level's list, so its export is
// read from the package at its first play, inside the Core tick, as in the original. UEReadAhead reads the install once
// into the OS file cache, but the OS does not keep what was read once: on the author's Steam Deck (Linux, multi-gen LRU,
// memory full of file cache) the pages of alldialog.uax were gone again within the session (59 of 103 MB left), the read
// went to the device (the tick's `disk=` counter: 12-52 kB, the line's own pages) and the device, asleep after 2 s
// without requests, took 35 ms to answer: 45-48 ms ticks at the first play of a line (author's run 2026-12-24, HP3
// Adv1Express ticks 595, 20507, 21485, 27932). A process cannot pin file cache pages (RLIMIT_MEMLOCK is 8 MB there).
// So the bytes of the sound packages are kept by the process: the read-ahead thread reads them into memory here (outside
// the collector's heap: it neither scans nor sizes itself by them) and the sound readers copy an export from that memory
// instead of the file. The same bytes either way; nothing of Core's
// state is involved; a file not held (the pass not there yet, over the cap, unreadable) is read from the disk as before.
// Cost: the size of Sounds' packages the game can open (HP1 ~75 MB, HP2 ~150 MB, HP3 ~155 MB), up to Cap, for the process.
// The songs that are files of their own (HP2 / HP3 Music\*.ogg, 64 / 94 MB) are held the same way since 2026-12-25
// (DECISIONS "A logic tick fits its step": a song's first start read its file inside the Core tick, 47-80 ms ticks).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace HP1.UEScript
{
    public static class UEHeldFiles
    {
        public const long Cap = 320L << 20;   // HP3 RU: 192 MB of sound packages + 94 MB of songs

        // One file's bytes, kept until the process ends.
        public sealed class Held
        {
            readonly IntPtr _at;
            public readonly int Length;
            internal Held(IntPtr at, int length) { _at = at; Length = length; }
            public bool Has(long offset, long count) => offset >= 0 && count >= 0 && offset + count <= Length;
            public void CopyTo(long offset, byte[] dst, int dstOffset, int count)
            {
                if (!Has(offset, count)) throw new ArgumentOutOfRangeException(nameof(offset), $"{count} bytes at {offset} of a held file of {Length}");
                Marshal.Copy(_at + (nint)offset, dst, dstOffset, count);
            }
            public byte[] Slice(long offset, int count) { byte[] b = new byte[count]; CopyTo(offset, b, 0, count); return b; }
        }

        static readonly ConcurrentDictionary<string, Held> s_held = new(StringComparer.Ordinal);
        static volatile bool s_any;

        // HPENGINE_TEST_NO_HELD_FILES=1: a check's switch, the readers go to the file as before this change. Not on iOS (memory).
        public static bool Enabled => !OperatingSystem.IsIOS() && Environment.GetEnvironmentVariable("HPENGINE_TEST_NO_HELD_FILES") != "1";

        // The file when it is held and `length` (the reader's own knowledge of the file's size) agrees, else null.
        public static Held Get(string path, long length = -1)
            => s_any && s_held.TryGetValue(HP1.Core.UEClassRegistry.PhysicalPath(path), out Held h) && (length < 0 || length == h.Length) ? h : null;

        // Reads `files` whole, in order, while their sum stays within Cap (a file that does not fit or does not read is
        // left to the disk). Any thread; a file already held is kept.
        public static (int Files, long Bytes) Hold(IEnumerable<string> files)
        {
            int n = 0; long sum = 0;
            foreach (Held h in s_held.Values) sum += h.Length;
            long before = sum;
            byte[] chunk = new byte[1 << 18];
            foreach (string file in files)
            {
                IntPtr at = IntPtr.Zero;
                try
                {
                    string key = HP1.Core.UEClassRegistry.PhysicalPath(file);
                    if (s_held.ContainsKey(key)) continue;
                    using var f = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    long length = RandomAccess.GetLength(f);
                    if (length <= 0 || length > Cap - sum) continue;
                    at = Marshal.AllocHGlobal((nint)length);
                    long pos = 0;
                    for (int r; pos < length && (r = RandomAccess.Read(f, chunk.AsSpan(0, (int)Math.Min(chunk.Length, length - pos)), pos)) > 0; pos += r)
                        Marshal.Copy(chunk, 0, at + (nint)pos, r);
                    if (pos != length) continue;
                    if (s_held.TryAdd(key, new Held(at, (int)length))) { at = IntPtr.Zero; sum += length; n++; s_any = true; }
                }
                // the reader that needs the file reports it; no memory for it: it stays on the disk
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or OutOfMemoryException) { }
                finally { if (at != IntPtr.Zero) Marshal.FreeHGlobal(at); }
            }
            return (n, sum - before);
        }
    }
}
