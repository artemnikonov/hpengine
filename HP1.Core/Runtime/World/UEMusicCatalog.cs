// MUSIC CATALOG FROM THE USER'S INSTALL.
//
// The rule runs over the install's Music/*.umx packages: exact object path (Package.Name,
// case-insensitive like FName), no leaf search; PCM comes from the ported Engine.dll mp2 decoder
// (UEMpegAudio).
//
// Lookup rule — StaticLoadObject (Core 0x1015ec70: ResolveName -> GetPackageLinker -> StaticFindObject),
// no fallback paths. The literal Music'Engine.JS_HP_Title_Screen_v2' (FEBook.uc:159) is a top-level
// export of System/Engine.u itself, so the index also includes Engine.u Music exports. A rule like
// "not found in the named package — load a package named after the object" is absent from shipped.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UELib;
using UELib.Core;

namespace HP1.UEScript
{
    public sealed class UEMusicCatalog
    {
        public static readonly UEMusicCatalog Shared = new UEMusicCatalog();

        readonly object _lock = new object();
        string _root;
        Dictionary<string, (UnrealPackage Package, UExportTableItem Export)> _byPath;

        public string Root => _root;

        public void SetSource(string installRoot)
        {
            if (installRoot is null) throw new ArgumentNullException(nameof(installRoot));
            string full = Path.GetFullPath(installRoot);
            lock (_lock)
            {
                // The same install through a symlinked directory is the same root (no re-index).
                if (_root is not null && string.Equals(HP1.Core.UEClassRegistry.PhysicalPath(full),
                        HP1.Core.UEClassRegistry.PhysicalPath(_root), StringComparison.OrdinalIgnoreCase)) return;
                _root = full;
                _byPath = null;
            }
        }

        void EnsureIndexLocked()
        {
            if (_byPath is not null) return;
            if (_root is null)
                throw new InvalidOperationException("music catalog without an install root — the frontend did not set the source");
            if (UEInstallPath.Dir(Path.Combine(_root, "Music")) is null)
                throw new DirectoryNotFoundException($"the install has no Music directory under {_root}");
            var index = new Dictionary<string, (UnrealPackage, UExportTableItem)>(StringComparer.OrdinalIgnoreCase);
            string engine = UEInstallPath.ScriptPackageFile(_root, "Engine")
                ?? throw new FileNotFoundException($"the install has no System/Engine.u under {_root}");
            foreach (string file in UEInstallPath.PackageFiles(_root, "Music").Append(engine))
            {
                // Tables only (LoadPackage reads names/imports/exports): the index needs each Music export's path.
                // Its object is constructed with its package on the first Payload of that package (perf/spikes:
                // constructing every .umx and all of Engine.u here cost 30-100 ms on the first song).
                UnrealPackage package = HP1.UEScript.UEPackageOpen.Load(file, FileAccess.Read);
                foreach (var export in package.Exports)
                {
                    if (!string.Equals(export.Class?.ObjectName?.ToString(), "Music", StringComparison.OrdinalIgnoreCase)) continue;
                    string path = $"{package.PackageName}.{export.GetPath()}";
                    if (!index.TryAdd(path, (package, export)))
                        throw new InvalidDataException($"duplicate exact music path {path}");
                }
            }
            _byPath = index;
        }

        // Builds the export index now (UELevelRuntime.WarmFirstUseCaches: at level load, not on the first song).
        public void WarmIndex() { lock (_lock) EnsureIndexLocked(); }

        public IReadOnlyList<string> Paths
        {
            get { lock (_lock) { EnsureIndexLocked(); return _byPath.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(); } }
        }

        // Exact catalog path for a script request (or a refusal).
        public string Canonical(string objectPath)
        {
            if (string.IsNullOrEmpty(objectPath)) throw new ArgumentException("empty music path");
            lock (_lock)
            {
                EnsureIndexLocked();
                if (_byPath.ContainsKey(objectPath)) return objectPath;
                throw new InvalidOperationException($"Music '{objectPath}' — not a shipped export");
            }
        }

        // Galaxy plays music as a temporary USound(UMusic*, loop) through the same MP2SoundStream as
        // sounds (Galaxy.dll.c:7407, Engine.dll.c:146468): skip 0x3c2 bytes, loop = iEndPosn.
        // LoadPcm — one loop (check --mp2check), OpenStream — the stream for MusicVoice (loop = Restart).
        public UEPcm LoadPcm(string objectPath)
        {
            byte[] payload = Payload(objectPath, out string path, out int endBytes);
            return UEMp2SoundStream.ShippedPcm(payload, endBytes, looping: false, path);
        }

        public UEMp2SoundStream OpenStream(string objectPath)
        {
            var s = new UEMp2SoundStream(Payload(objectPath, out string path, out int endBytes), endBytes, path);
            // An odd stereo loop shifts the channel parity on every loop — MusicVoice (Restart at the
            // seam) cannot reproduce that per frame. Shipped data has no such music (all stereo loops are multiples of 4 bytes).
            if (s.Channels == 2 && (s.LoopSamples & 1) != 0)
                throw new NotSupportedException($"{path}: stereo music loop — odd number of samples (STOP)");
            return s;
        }

        // HP2 music (UALAudioSubsystem::PlayMusic [HP2 ALAudio 0x10004c70]) is no Music export: a transient USound whose
        // file "..\music\<name>.ogg" FFileStream::CreateStream opens with fopen relative to the game's working
        // directory, System. The stream is the shipped vorbisfile's (UEOggVorbis); a looping music lap restarts as
        // ov_time_seek(0.0) does (FFileStream::Read type 2).
        // Whether that fopen finds the file: FFileStream::CreateStream answers < 0 for a missing one, and RegisterSound's
        // OGG branch then frees its buffers and answers 0 [HP2 ALAudio 0x10003400 body; Failed-to-register path] — a
        // shipped NewMusicTrigger names a song the install lacks (Ch1Rictusempra NewMusicTrigger19,
        // sm_cda_dadaBallSmashEdit_01V2).
        public bool OggFileExists(string file)
        {
            string root = _root ?? throw new InvalidOperationException("music catalog without an install root — the frontend did not set the source");
            return !string.IsNullOrEmpty(file) && UEInstallPath.File(Path.GetFullPath(Path.Combine(root, "System", file.Replace('\\', '/')))) is not null;
        }

        public UEOggVorbis OpenOggStream(string file)
        {
            if (string.IsNullOrEmpty(file)) throw new ArgumentException("empty music file");
            string root = _root ?? throw new InvalidOperationException("music catalog without an install root — the frontend did not set the source");
            string path = UEInstallPath.File(Path.GetFullPath(Path.Combine(root, "System", file.Replace('\\', '/'))))
                ?? throw new FileNotFoundException($"HP2 music file {file} is not in the install (fopen fails: no stream)");
            return new UEOggVorbis(OggBytes(path), file);
        }
        // The file's bytes: from the copy held in memory (UEHeldFiles, NOT ORIGINAL scheduling: the same bytes, no disk in
        // the tick or frame a song starts in), else the file.
        static byte[] OggBytes(string path) => UEHeldFiles.Get(path) is { } held ? held.Slice(0, held.Length) : File.ReadAllBytes(path);

        // OggInfo's numbers of a file made ahead (UEReadAhead's thread, after it holds the music files): the same function
        // of the file's bytes, so that a song's first PlayMusic sets up no stream in the Core tick. `path`: the file itself.
        public void OggInfoAhead(string path)
        {
            var fi = new FileInfo(path);
            var key = (HP1.Core.UEClassRegistry.PhysicalPath(path), fi.Length, fi.LastWriteTimeUtc);
            lock (_lock) if (_oggInfo.ContainsKey(key)) return;
            var ogg = new UEOggVorbis(OggBytes(path), Path.GetFileName(path));
            lock (_lock) _oggInfo[key] = (ogg.Channels, ogg.SampleRate, ogg.PcmTotal);
        }

        // What HP3's RegisterSound OGG branch reads of a music file (ov_info's channels and rate, ov_pcm_total), kept per file:
        // the same numbers as a new stream gives (a function of the file's bytes; keyed by the resolved path, its size and write
        // time), without reading and setting up the whole stream again at every PlayMusic of that song (the menu's music: up
        // to 74 ms of a Steam Deck tick each time the menu opens). Load scheduling only.
        readonly Dictionary<(string, long, DateTime), (int, int, long)> _oggInfo = new();
        public (int Channels, int SampleRate, long PcmTotal) OggInfo(string file)
        {
            if (string.IsNullOrEmpty(file)) throw new ArgumentException("empty music file");
            string root = _root ?? throw new InvalidOperationException("music catalog without an install root — the frontend did not set the source");
            string path = UEInstallPath.File(Path.GetFullPath(Path.Combine(root, "System", file.Replace('\\', '/'))))
                ?? throw new FileNotFoundException($"HP2 music file {file} is not in the install (fopen fails: no stream)");
            var fi = new FileInfo(path);
            var key = (HP1.Core.UEClassRegistry.PhysicalPath(path), fi.Length, fi.LastWriteTimeUtc);
            lock (_lock) if (_oggInfo.TryGetValue(key, out var hit)) return hit;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            UEOggVorbis ogg = OpenOggStream(file);
            UESlow.Note("music files", file, t0);   // rule 3's counter: a song's stream set up in play
            var info = (ogg.Channels, ogg.SampleRate, ogg.PcmTotal);
            lock (_lock) _oggInfo[key] = info;
            return info;
        }

        // The music's FileType name (UMusic +0x58, the FName Galaxy compares with 'MP2'); the export is loaded as Payload does.
        public string FileType(string objectPath)
        {
            string path = Canonical(objectPath);
            lock (_lock) return LoadLocked(path, out _).FileType?.ToString() ?? "None";
        }

        // The UMusic's Data bytes whatever its format (Update's module block hands them to glxLoadMusic, 0x10609331-0x10609374).
        public byte[] Data(string objectPath)
        {
            string path = Canonical(objectPath);
            lock (_lock)
            {
                UMusic music = LoadLocked(path, out UnrealPackage package);
                music.RawData.LoadData(package.Stream);
                return music.RawData.ElementData ?? throw new InvalidDataException($"{path}: the music has no data");
            }
        }

        UMusic LoadLocked(string path, out UnrealPackage package)
        {
            var (pkg, export) = _byPath[path];
            package = pkg;
            if (export.Object is null) pkg.InitializePackage(UnrealPackage.InitFlags.RegisterClasses | UnrealPackage.InitFlags.Construct);
            UMusic music = export.Object as UMusic
                ?? throw new InvalidDataException($"{pkg.FullPackageName}: Music export {export.ObjectName} parsed as {export.Object?.GetType().Name}");
            if (!string.Equals(music.GetPath(), path, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"music index path {path} is not the object path {music.GetPath()}");
            music.Load<UObjectRecordStream>();
            return music;
        }

        // UMusic::Serialize (Engine.dll.c:80249-80312): after the data — +0x48 (version > 0x46), +0x44 (> 0x47),
        // +0x50 (> 0x49), +0x4c (> 0x4a, Data.mUncompressedLength; 0 at that version — assert 0x80f).
        byte[] Payload(string objectPath, out string path, out int endBytes)
        {
            path = Canonical(objectPath);
            byte[] payload; string format;
            lock (_lock)
            {
                UMusic music = LoadLocked(path, out UnrealPackage package);
                music.RawData.LoadData(package.Stream);
                payload = music.RawData.ElementData
                    ?? throw new InvalidDataException($"{path}: the music has no data");
                format = music.FileType?.ToString() ?? "None";
                if (package.Version <= 0x4a)
                    throw new NotSupportedException($"{path}: package version {package.Version} without mUncompressedLength — STOP");
                byte[] tail = new byte[16];
                long saved = package.Stream.AbsolutePosition;
                try
                {
                    package.Stream.AbsolutePosition = checked(music.RawData.StorageOffset + music.RawData.StorageSize);
                    if (package.Stream.EndianAgnosticRead(tail, 0, 16) != 16) throw new EndOfStreamException($"{path}: UMusic tail");
                }
                finally { package.Stream.AbsolutePosition = saved; }
                endBytes = BitConverter.ToInt32(tail, 12);
                if (endBytes == 0) throw new InvalidDataException($"{path}: Data.mUncompressedLength == 0 (shipped assert UnAudio.cpp:0x80f)");
            }
            if (!format.Equals("mp2", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"{path}: music format {format}");
            return payload;
        }
    }
}
