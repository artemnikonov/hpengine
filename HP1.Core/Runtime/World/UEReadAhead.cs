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

        // Once per process. The list is made on the caller's thread (UEInstallPath belongs to it), only the reads run on the new one.
        static void Start(Func<string, List<string>> list, string root)
        {
            if (Interlocked.Exchange(ref _started, 1) != 0) return;
            List<string> files = list(root);
            new Thread(() =>
            {
                var buffer = new byte[1 << 18];
                long bytes = 0, t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                foreach (string file in files)
                    try
                    {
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
