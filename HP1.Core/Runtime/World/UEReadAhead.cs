// Background read of the install's files a level reads while it is played into the OS file cache.
//
// A sound is read from its package when it is first asked for (UESoundCatalog.FindLocked), a song when it starts
// (UEMusicCatalog), a localization file at its first lookup, a menu texture when it is first drawn: all inside the Core
// tick, as in the original. When the bytes are not in the OS cache the tick waits
// for the disk: on the author's Steam Deck 40-65 ms for nearly every first dialogue line and song, with little CPU work
// (DECISIONS 2026-12-22). This thread reads the same files once from start to end and keeps nothing: it changes only how
// long the later read takes. It touches no catalog, no Core state and no package object.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace HP1.UEScript
{
    public static class UEReadAhead
    {
        static int _started;

        // Dialogue and effects first, then System (packages, .int), the music and the textures; not the maps (a level load).
        static List<string> Files(string root)
        {
            var files = UEInstallPath.PackageFiles(root, "Sounds");
            foreach (string sub in new[] { "System", "Music" })
                if (UEInstallPath.Dir(Path.Combine(root, sub)) is string dir) files.AddRange(Directory.GetFiles(dir, "*", Under(sub)));
            files.AddRange(UEInstallPath.PackageFiles(root, "Textures"));
            return files;
        }

        // HP3's package folders (Maps too: 114 MB, its levels are read again at every door between the hubs), sounds first.
        static List<string> FilesHp3(string root)
        {
            var files = new List<string>();
            foreach (string sub in new[] { "Sounds", "Textures", "StaticMeshes", "Animations", "System", "Music", "Maps" })
                if (UEInstallPath.Dir(Path.Combine(root, sub)) is string dir) files.AddRange(Directory.GetFiles(dir, "*", Under(sub)));
            return files;
        }
        // System with its folders: a cutscene's script is System\Cutscenes\<name>.int (HP2 214 files, HP3 398), read at the
        // cutscene's start (UELocalization.LoadFile). Left out, each first cutscene start waited for the disk: 35 ms on the
        // Deck, its SSD's wake-up from idle (author's run 2026-12-22, HP3_Adv1Express ticks 7469, 7633, 12880).
        static SearchOption Under(string sub) => sub == "System" ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        public static void StartHp3(string root) => Start(FilesHp3, root);
        public static void Start(string root) => Start(Files, root);

        // THE PROGRAM'S OWN FILES. Its code is mapped from the .dll files and paged in at the first call of each function: a
        // first cutscene shot, spell or menu ran code never run before, and with the files not in the OS cache (a first start
        // after the machine's, or after another game took the memory) the Core or window thread waited for the disk inside a
        // tick or a frame: 60-188 kB per place on the Steam Deck (hidden runs 2026-12-22, /proc/thread-self/io of the two
        // threads: HP3_Adv1Express ticks 10, 30, 1182, 1911, 1990 with every game file already cached). Read first: 126 MB.
        static List<string> Program()
        {
            var files = new List<string>();
            try { files.AddRange(Directory.GetFiles(AppContext.BaseDirectory, "*", SearchOption.TopDirectoryOnly)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return files;
        }
        // Once per process. The list is made on the caller's thread (UEInstallPath belongs to it), only the reads run on the new one.
        static void Start(Func<string, List<string>> list, string root)
        {
            if (Interlocked.Exchange(ref _started, 1) != 0) return;
            List<string> files = Program();
            var hold = new List<string>();
            // A folder that cannot be listed (no rights, a broken link) loses only its own read-ahead, never the game's start.
            var songs = new List<string>();
            try
            {
                files.AddRange(list(root));
                if (UEHeldFiles.Enabled)
                {
                    hold = UEInstallPath.PackageFiles(root, "Sounds");
                    // ... and the songs that are files of their own (HP2 / HP3: Music\*.ogg, opened whole when a song starts)
                    if (UEInstallPath.Dir(Path.Combine(root, "Music")) is string music) songs.AddRange(Directory.GetFiles(music, "*.ogg", SearchOption.TopDirectoryOnly));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"[ReadAhead] game folder not listed: {e.GetType().Name}: {e.Message}"); }
            new Thread(() =>
            {
                var buffer = new byte[1 << 18];
                long bytes = 0, t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                // The sound packages first, and kept (UEHeldFiles: the OS drops what is read once; a line loaded by name
                // in play is then copied from memory, not read from a sleeping disk).
                var (heldFiles, heldBytes) = UEHeldFiles.Hold(hold);
                if (hold.Count > 0)
                    Console.WriteLine(FormattableString.Invariant($"[ReadAhead] sound packages held in memory: {heldFiles} of {hold.Count} files, {heldBytes >> 20} MB in {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms"));
                bytes += heldBytes;
                // The songs after them, kept the same way (the OS drops them too: 31 of 94 MB of HP3's Music were resident 13
                // minutes into a run, DECISIONS 2026-12-24), and each song's stream numbers made here (UEMusicCatalog.OggInfo):
                // a song's first start read and set up its file inside the Core tick (35 ms of a sleeping disk and more).
                if (songs.Count > 0)
                {
                    long s0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    var (songFiles, songBytes) = UEHeldFiles.Hold(songs);
                    int infos = 0;
                    foreach (string song in songs)
                        try { UEMusicCatalog.Shared.OggInfoAhead(song); infos++; }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException) { }   // the song's own start reports it
                    Console.WriteLine(FormattableString.Invariant($"[ReadAhead] songs held in memory: {songFiles} of {songs.Count} files, {songBytes >> 20} MB, stream numbers of {infos} made, in {System.Diagnostics.Stopwatch.GetElapsedTime(s0).TotalMilliseconds:F0} ms"));
                    bytes += songBytes;
                }
                foreach (string file in files)
                    try
                    {
                        if (UEHeldFiles.Get(file) is not null) continue;
                        using var h = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        long pos = 0;
                        for (int n; (n = RandomAccess.Read(h, buffer, pos)) > 0; pos += n) { }
                        bytes += pos;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // the reader that needs the file reports it
                Console.WriteLine(FormattableString.Invariant($"[ReadAhead] the install's files: {bytes >> 20} MB in {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:F0} ms"));
            })
            { IsBackground = true, Name = "read-ahead", Priority = ThreadPriority.BelowNormal }.Start();
        }
    }
}
