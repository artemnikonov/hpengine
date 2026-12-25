// HP3 (D-93, stage 5 audio): the USound a script sees through AActor::execGetSoundDuration — USound::GetDuration and
// FSoundData::GetPeriod of the HP3 Engine.dll. The HP3 USound is not HP1's or HP2's: FileType "BIK" (Bink audio), "WAV",
// "PS2"; the duration cache +0x5c is -1.0 from the constructor (USound::USound [HP3 0x103eb6xx], 0xbf800000) and never
// serialized (USound::Serialize [HP3 0x103eb9b0]: tags, FileType FName +0x48, the lazy data array +0x2c, int +0x68
// (2 or 1: an object that serializes itself next), int +0x70 when Ver > 0x80). x87 at 53 bits (FPCW 0x027F).
// Judge: tools/hp3/sound_period_judge.py (BinkGetSummary / BinkOpenTrack of the real binkw32.dll under unicorn, the
// GetPeriod arithmetic recomputed from the disassembly).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HP1.UEScript
{
    public static class UEHp3Sound
    {
        // USound+0x5c per sound object (the port's one object per export path).
        static readonly Dictionary<string, float> _duration = new(StringComparer.OrdinalIgnoreCase);

        // Original: Engine.dll ?execGetSoundDuration@AActor@@QAEXAAUFFrame@@QAX@Z [HP3 0x104d5d80]
        // None -> 0.0; else the virtual USound::GetDuration (+0x6c), stored as float.
        public static float GetSoundDuration(object sound) => sound switch
        {
            null => 0f,
            UEResourceRef r when string.Equals(r.Class, "Sound", StringComparison.OrdinalIgnoreCase) => GetDuration(r.ObjectPath),
            _ => throw new NotSupportedException($"HP3 GetSoundDuration: {sound} is not a package Sound (no other USound reaches script)"),
        };

        // Original: Engine.dll ?GetDuration@USound@@UAEMXZ [HP3 0x1033bb80] (thunk 0x10304fe8)
        // +0x5c below 0.0: +0x5c = FSoundData::GetPeriod(+0x2c); return +0x5c.
        public static float GetDuration(string objectPath, string package = null, int export = 0)
        {
            lock (_duration)
            {
                if (_duration.TryGetValue(objectPath, out float d) && !(d < 0f)) return d;
                var (fileType, data, size, _) = ReadAll(objectPath, package, export);
                return _duration[objectPath] = GetPeriod(fileType, data, size, objectPath);
            }
        }

        // Original: Engine.dll ?GetPeriod@FSoundData@@QAEMXZ [HP3 0x103e9bf0] (thunk 0x103097f5)
        // FileType (FName, case-insensitive) "BIK": UEBinkAudio.Period; "WAV": ReadWaveInfo, then (fild qword DataSize;
        // fmul 8.0f; fidiv dword (BitsPerSample * Channels * SamplesPerSec, imul: 32-bit wrap); fstp dword) when the read
        // succeeds and the product is not 0, else 0.0; "PS2": the float at data+4; any other type 0.0.
        public static float GetPeriod(string fileType, byte[] data, int size, string what)
        {
            if (string.Equals(fileType, "BIK", StringComparison.OrdinalIgnoreCase)) return UEBinkAudio.Period(data, size, what);
            if (string.Equals(fileType, "WAV", StringComparison.OrdinalIgnoreCase))
            {
                if (!ReadWaveInfo(data, what, out uint rate, out ushort bits, out ushort channels, out uint dataSize)) return 0f;
                int product = unchecked(bits * channels * (int)rate);
                return product == 0 ? 0f : (float)(dataSize * 8.0 / product);
            }
            if (string.Equals(fileType, "PS2", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"{what}: a PS2 sound (GetPeriod reads the float at data+4; no shipped PC sound has this type)");
            return 0f;
        }

        // Original: Engine.dll ?ReadWaveInfo@FWaveModInfo@@QAEHAAV?$TArray@E@@@Z [HP3 0x103e93d0] (thunk 0x1030b762)
        // The fields GetPeriod reads. "WAVE" at +8, else 0. Then "fmt " and "data" each searched from +12 on its own, chunk by
        // chunk while chunk + 8 < end (unsigned pointer compare), step 8 + Pad16Bit(size); the chunk the loop stops at must
        // carry the id, else 0. fmt: SamplesPerSec at body+4, Channels body+2, BitsPerSample body+14; data: its size dword.
        // The smpl walk after them sets loop fields only (GetPeriod reads none); the answer is 1.
        static bool ReadWaveInfo(byte[] d, string what, out uint rate, out ushort bits, out ushort channels, out uint dataSize)
        {
            rate = 0; bits = channels = 0; dataSize = 0;
            uint U(int at) => at >= 0 && at + 4 <= d.Length ? BitConverter.ToUInt32(d, at)
                : throw new InvalidDataException($"{what}: the WAV walk reads past the data at {at} (the original reads heap bytes: STOP)");
            if (U(8) != 0x45564157) return false;
            int Find(uint id)
            {
                long p = 12;
                while (p + 8 < d.Length && U((int)p) != id) p += 8 + ((U((int)p + 4) + 1L) & ~1L);   // Pad16Bit
                return U(checked((int)p)) == id ? (int)p : -1;
            }
            int fmt = Find(0x20746d66);
            if (fmt < 0) return false;
            int data = Find(0x61746164);
            if (data < 0) return false;
            rate = U(fmt + 12);
            channels = (ushort)(U(fmt + 8) >> 16);
            bits = (ushort)(U(fmt + 20) >> 16);
            dataSize = U(data + 4);
            return true;
        }

        // What ALAudio's RegisterSound reads of a package USound (UEHp3Audio.SoundOf): FileType (upper case), whether a WAV has
        // sample loops (the buffer's handle flags 2: FWaveModInfo's smpl loop count, the RIFF smpl chunk's cSampleLoops at
        // body +28, chunk walk as ReadWaveInfo's — owed: a judge of ReadWaveInfo's smpl walk), and Serialize's +0x68 (a
        // lip-sync object follows: USound +0x6c; 2: FLipGenLipSync, read here; 1: FAmplitudeLipSync, refused).
        public static (string FileType, bool Loops, (int F1c, int Fps, int First, int Last, float[] Weights)? LipGen) RegisterInfo(string objectPath, string package = null, int export = 0)
        {
            var (fileType, data, size, lip) = ReadAll(objectPath, package, export);
            // GetDuration's value from the same read (the port's one object per path; +0x5c is computed once either way): the
            // caller (UEHp3Audio.SoundOf) asks for it right after a BIK / WAV registers, so the export is not read twice.
            if (fileType is "BIK" or "WAV")   // UEHp3Audio.SoundOf's test: only these register, and only those it asks the duration of
                lock (_duration) if (!_duration.TryGetValue(objectPath, out float d0) || d0 < 0f) _duration[objectPath] = GetPeriod(fileType, data, size, objectPath);
            bool loops = false;
            if (string.Equals(fileType, "WAV", StringComparison.OrdinalIgnoreCase) && data.Length >= 12)
            {
                long q = 12;
                while (q + 8 <= data.Length && BitConverter.ToUInt32(data, (int)q) != 0x6c706d73) q += 8 + ((BitConverter.ToUInt32(data, (int)q + 4) + 1L) & ~1L);
                loops = q + 8 + 32 <= data.Length && BitConverter.ToUInt32(data, (int)q + 8 + 28) != 0;
            }
            return (fileType.ToUpperInvariant(), loops, lip);
        }

        // The PCM the frontend mixes (the OpenAL buffer's data): a WAV sound's data chunk; a BIK sound's USound::Decompress
        // (UEBinkAudio.Decompress, with the size field +0x70), which RegisterSound [HP3 ALAudio 0x100077e0] hands to
        // alBufferData as 16-bit mono (0x1101) / stereo (0x1103) at the track's rate. Judge: tools/hp3/bink_audio_judge.py
        // (its port side, HeadlessHp3Bink, reads every shipped BIK sound through this method).
        public static UEPcm LoadPcm(string objectPath, string package = null, int export = 0) => PcmDecoder(objectPath, package, export).Whole();

        // LoadPcm in two parts: the export's data is read now (the package file, the class registry), the decode is returned; it
        // reads nothing shared, so a host may run several at once on other threads (the frontend's batch of a tick's new sounds).
        public sealed class PcmDecode
        {
            public string FileType;
            public Func<UEPcm> Whole;   // the PCM in one call
            public BinkFill Bink;       // a BIK sound (size field >= -1): the same PCM filled a frame at a time; null otherwise
        }
        public static PcmDecode PcmDecoder(string objectPath, string package = null, int export = 0)
        {
            var (fileType, data, size, _) = ReadAll(objectPath, package, export);
            var bink = string.Equals(fileType, "BIK", StringComparison.OrdinalIgnoreCase) && size >= -1 ? new BinkFill(objectPath, data, size) : null;
            return new PcmDecode { FileType = fileType, Bink = bink, Whole = () => DecodePcm(objectPath, fileType, data, size, bink) };
        }

        // A BIK sound's PCM (DecodePcm's: Decompress cut or zero-padded to the size field, -1 the decoded length, as int16 samples) written into a
        // host's array a frame at a time, `decoded(n)` after each frame with the samples [0, n) final: the frontend plays the
        // sound while a pool thread decodes it (NOT ORIGINAL scheduling: RegisterSound decodes the whole sound before
        // alBufferData; the samples are the same, DecodePcm's own path for these sounds is this one). The header is read and
        // checked at construction (BinkOpen, BinkOpenTrack(0), RegisterSound's buffer formats): a refusal comes from here.
        public sealed class BinkFill
        {
            readonly byte[] _data;
            readonly string _what;
            readonly bool _keepLength;   // size field -1: Decompress keeps the decoded length
            public readonly int SampleRate, Channels, Samples;
            public BinkFill(string objectPath, byte[] data, int size)
            {
                _data = data; _what = "HP3 USound " + objectPath;
                var f = new UEBinkAudio.Frames(data, _what);
                if (f.Bits != 16 || f.Channels is not (1 or 2))
                    throw new NotSupportedException($"HP3 USound {objectPath}: a {f.Bits}-bit {f.Channels}-channel Bink track (RegisterSound's other buffer formats are not ported; no shipped sound has one)");
                _keepLength = size == -1;
                SampleRate = f.Rate; Channels = f.Channels; Samples = (int)((size == -1 ? f.Bytes16() : size) / 2);
            }
            // dst: Samples long, zeroed (the padding past the decoded bytes). Every frame is decoded, as Decompress does.
            public void Run(short[] dst, Action<int> decoded)
            {
                if (dst.Length != Samples) throw new ArgumentException($"{_what}: {dst.Length} samples for {Samples}");
                var f = new UEBinkAudio.Frames(_data, _what);
                byte[] frame = new byte[f.MaxBytes];
                int bytes = 0, cap = Samples * 2;
                for (int i = 0; i < f.Count; i++)
                {
                    int n = Math.Min(f.Next(frame), cap - bytes);
                    if (n <= 0) continue;
                    Buffer.BlockCopy(frame, 0, dst, bytes, n);
                    bytes += n;
                    decoded?.Invoke(bytes / 2);
                }
                if (_keepLength && bytes != cap) throw new InvalidDataException($"{_what}: decoded {bytes} bytes, the packet headers said {cap}");
                decoded?.Invoke(Samples);
            }
        }

        static UEPcm DecodePcm(string objectPath, string fileType, byte[] data, int size, BinkFill bink)
        {
            if (bink is not null)
            {
                var s = new short[bink.Samples];
                bink.Run(s, null);
                return new UEPcm { SampleRate = bink.SampleRate, Channels = bink.Channels, Samples = s };
            }
            if (string.Equals(fileType, "BIK", StringComparison.OrdinalIgnoreCase))
            {
                var pcm = UEBinkAudio.Decompress(data, size, "HP3 USound " + objectPath);
                if (pcm.Bits != 16 || pcm.Channels is not (1 or 2))
                    throw new NotSupportedException($"HP3 USound {objectPath}: a {pcm.Bits}-bit {pcm.Channels}-channel Bink track (RegisterSound's other buffer formats are not ported; no shipped sound has one)");
                var s = new short[pcm.Data.Length / 2];
                Buffer.BlockCopy(pcm.Data, 0, s, 0, s.Length * 2);
                return new UEPcm { SampleRate = pcm.Rate, Channels = pcm.Channels, Samples = s };
            }
            if (!string.Equals(fileType, "WAV", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"HP3 USound {objectPath}: {fileType} audio data is not ported");
            return UESoundPcm.Decode(data, fileType, "HP3 USound " + objectPath);
        }

        // The USound export as Serialize reads it: no tagged property (a lone None), FileType, the lazy array (int SeekPos,
        // compact count, bytes), the size field +0x70 = the export's last int.
        static (string FileType, byte[] Data, int Size) Read(string objectPath)
        {
            var (t, d, size, _) = ReadAll(objectPath);
            return (t, d, size);
        }

        // ... and Serialize's int +0x68 right after the lazy array: 2 -> FLipGenLipSync::Serialize [HP3 0x103eb750] (four ints
        // +0x1c..+0x28, then TArray<float> +0x2c: compact count, floats [HP3 0x103eac40]); 1 -> FAmplitudeLipSync (TArray<BYTE>
        // [HP3 0x103ea550]): not ported, no shipped carrier, refused; another value makes no object (+0x6c stays NULL).
        // `package` / `export`: a sound of the map package (a UEMapRef), read from that file; else by its path.
        static (string FileType, byte[] Data, int Size, (int F1c, int Fps, int First, int Last, float[] Weights)? LipGen) ReadAll(string objectPath, string package = null, int export = 0)
        {
            if (package is null)
            {
                if (HP1.Core.UEClassRegistry.Shared.ResolveResourceExport(objectPath, "Sound") is not { } at || at.PackagePath is null)
                    throw new InvalidDataException($"HP3 USound {objectPath}: no single Sound export at this path");
                (package, export) = (at.PackagePath, at.ExportIndex);
            }
            if (s_ready.TryGetValue(objectPath, out var ready) && ready.Export == export && string.Equals(Path.GetFileName(ready.File), Path.GetFileName(package), StringComparison.OrdinalIgnoreCase))
                return ready.Data;
            // a sound outside the list (a line script loads by its name in play): read once, not once per asker (RegisterInfo,
            // GetDuration, the frontend's decode); counted and named for the log
            string missKey = objectPath + "|" + package + "|" + export.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!s_preloading && s_missed.TryGetValue(missKey, out var again)) return again;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var read = ReadExport(objectPath, package, export);
            if (!s_preloading) { s_missed[missKey] = read; UESlow.Note("sound reads", objectPath, t0); }
            return read;
        }
        static readonly ConcurrentDictionary<string, (string FileType, byte[] Data, int Size, (int F1c, int Fps, int First, int Last, float[] Weights)? LipGen)> s_missed = new(StringComparer.OrdinalIgnoreCase);
        [ThreadStatic] static bool s_preloading;
        internal static (string FileType, byte[] Data, int Size, (int F1c, int Fps, int First, int Last, float[] Weights)? LipGen) ReadExportForTest(string objectPath, string package, int export) => ReadExport(objectPath, package, export);
        static (string FileType, byte[] Data, int Size, (int F1c, int Fps, int First, int Last, float[] Weights)? LipGen) ReadExport(string objectPath, string package, int export)
        {
            var pkg = Header(package, out long length);
            var e = pkg.Exports[export - 1];
            byte[] b = new byte[e.SerialSize];
            // from the package held in memory (UEHeldFiles: no disk in the tick of a line loaded by name), else the file
            if (UEHeldFiles.Get(package, length) is { } held && held.Has(e.SerialOffset, b.Length)) held.CopyTo(e.SerialOffset, b, 0, b.Length);
            else using (var f = File.OpenRead(package)) { f.Position = e.SerialOffset; f.ReadExactly(b); }
            int p = 0;
            if (pkg.Names[Compact(b, ref p)].Name != "None") throw new InvalidDataException($"HP3 USound {objectPath}: tagged properties (not ported)");
            string fileType = pkg.Names[Compact(b, ref p)].Name;
            p += 4;
            int count = Compact(b, ref p);
            byte[] data = b.AsSpan(p, count).ToArray();
            // the tail by the package's version [HP3 0x103eba75..0x103ebc1f]: 0x7f an unused int; from 0x80 the +0x68 int (and its
            // lip sync); from 0x81 +0x70. An older package (ExecDemo.uax, version 126) ends at the lazy array, +0x68 and +0x70 stay 0.
            int q = p + count, ver = (int)pkg.Version, kind = 0;
            if (ver < 0x7f)
            {
                if (q != b.Length) throw new InvalidDataException($"HP3 USound {objectPath}: version {ver} Serialize ends at {q} of {b.Length} bytes");
                return (fileType, data, 0, null);
            }
            if (ver >= 0x80) kind = BitConverter.ToInt32(b, q);
            q += 4;
            (int, int, int, int, float[])? lip = null;
            if (kind == 1) throw new NotSupportedException($"HP3 USound {objectPath}: an FAmplitudeLipSync (+0x68 = 1) is not ported (no shipped sound carries one)");
            if (kind == 2)
            {
                int I() { int v = BitConverter.ToInt32(b, q); q += 4; return v; }
                int f1c = I(), fps = I(), first = I(), last = I(), n = Compact(b, ref q);
                var w = new float[n];
                for (int i = 0; i < n; i++) w[i] = BitConverter.ToSingle(b, q + 4 * i);
                q += 4 * n;
                lip = (f1c, fps, first, last, w);
            }
            if (ver < 0x81)
            {
                if (q != b.Length) throw new InvalidDataException($"HP3 USound {objectPath}: version {ver} Serialize ends at {q} of {b.Length} bytes");
                return (fileType, data, 0, lip);
            }
            if (q + 4 != b.Length) throw new InvalidDataException($"HP3 USound {objectPath}: Serialize ends at {q + 4} of {b.Length} bytes");
            return (fileType, data, BitConverter.ToInt32(b, b.Length - 4), lip);
        }

        // THE LEVEL'S SOUNDS READ WITH THE LEVEL (rule 3, DECISIONS 2026-12-24). The original reads every loaded USound's data
        // while the level loads: the game exe clears GLazyLoad on a client [HP3 hppoa.exe 0x109137de] and USound::Serialize
        // does not set it back, so the lazy array is read in Serialize; RegisterSound at the first PlaySound then only
        // converts. The port read the export at the first play (three reads, on the Core thread and the window thread). The
        // list is the Sound objects the loads reference (UELinkerSim.ReachExports); ReadAll answers for them from memory.
        // The same bytes either way; a sound outside the list is read at its first play as before. The set of one level
        // replaces the previous one (entries of both are kept, not read again).
        static volatile Dictionary<string, (string File, int Export, (string FileType, byte[] Data, int Size, (int F1c, int Fps, int First, int Last, float[] Weights)? LipGen) Data)> s_ready = new(StringComparer.OrdinalIgnoreCase);
        public static (int Read, long Bytes, int Failed) Preload(IEnumerable<(string Path, string File, int Export)> sounds)
        {
            var old = s_ready;
            var next = new Dictionary<string, (string, int, (string, byte[], int, (int, int, int, int, float[])?))>(StringComparer.OrdinalIgnoreCase);
            var twice = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int read = 0, failed = 0; long bytes = 0;
            s_preloading = true;
            try
            {
                foreach (var (path, file, export) in sounds)
                {
                    // two exports under one path: neither is kept (a load by that path stops as before)
                    if (twice.Contains(path)) continue;
                    if (next.ContainsKey(path)) { next.Remove(path); twice.Add(path); continue; }
                    if (old.TryGetValue(path, out var have) && have.Export == export && have.File == file) { next[path] = have; continue; }
                    // a sound that does not read is left to the play that asks for it (it stops there as before)
                    try { var r = ReadExport(path, file, export); next[path] = (file, export, r); read++; bytes += r.Data.Length; }
                    catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException or ArgumentException or IndexOutOfRangeException) { failed++; }
                }
            }
            finally { s_preloading = false; }
            s_ready = next;
            s_missed.Clear();
            return (read, bytes, failed);
        }

        // NOT ORIGINAL (port-internal cache, perf 2026-12-21): the package's header tables (names, imports, exports) parsed once
        // per file and kept for the process. Every first play of a sound read its package three times (RegisterInfo,
        // GetDuration, the frontend's PcmDecoder), each a full UELib LoadPackage of a sound package: ~38 ms and ~1.2 MB on the
        // Steam Deck per new sound, inside the tick (Deck log 2026-12-21, HarryController.ClientHearSound). ReadAll reads only
        // Names, Exports and Version of the header and the export's bytes through its own stream, so threads share it. The
        // key carries the file's size and write time (a rewritten file is parsed again). A failed open is not kept.
        static readonly ConcurrentDictionary<string, Lazy<UELib.UnrealPackage>> _headers = new(StringComparer.Ordinal);
        static UELib.UnrealPackage Header(string package, out long length)
        {
            var info = new FileInfo(HP1.Core.UEClassRegistry.PhysicalPath(package));
            length = info.Length;
            string key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            var lazy = _headers.GetOrAdd(key, _ => new Lazy<UELib.UnrealPackage>(() => UEPackageOpen.Load(package, FileAccess.Read)));
            try { return lazy.Value; }
            catch { _headers.TryRemove(new KeyValuePair<string, Lazy<UELib.UnrealPackage>>(key, lazy)); throw; }
        }

        // The install's Sounds/*.uax headers parsed on a pool thread at the audio's start (UEHp3Audio.Init), so the first sound
        // of a package does not parse it inside a tick. Nothing reads the result but Header; a file that fails is left for the
        // reader that needs it (its own, loud failure).
        public static void WarmHeaders(string root)
        {
            // every sound package the game can open: also a language's own (alldialog.rus_uax), which a ".uax" test left out
            var files = UEInstallPath.PackageFiles(root, "Sounds");
            System.Threading.Tasks.Task.Run(() => { foreach (string f in files) try { Header(f, out _); } catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException) { } });
        }

        static int Compact(byte[] b, ref int p)
        {
            int b0 = b[p++], v = b0 & 0x3F;
            if ((b0 & 0x40) != 0)
                for (int sh = 6; ; sh += 7) { int x = b[p++]; v |= (x & 0x7F) << sh; if ((x & 0x80) == 0 || sh >= 27) break; }
            return (b0 & 0x80) != 0 ? -v : v;
        }
    }
}
