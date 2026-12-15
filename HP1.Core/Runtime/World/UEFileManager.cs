// GFileManager->Copy as HP2's Game.exe does it (the save code's file copies: the thumbnail, the PA cache).

using System;
using System.IO;

namespace HP1.UEScript
{
    public static class UEFileManager
    {
        // Original: not exported: FFileManagerWindows::Copy [HP2 Game.exe 0x10909c90] (vtable slot +0x10 of the
        // FFileManagerWindows vtable at Game.exe 0x1093482c, after Delete 0x10909f00 at +0xc; thunk 0x10901145; Ghidra
        // left the body undecompiled, read from the disassembly):
        //   EvenIfReadOnly (arg4)  -> SetFileAttributes(Dest, 0)                                   (0x10909c99..0x10909d01)
        //   Progress (arg6) null   -> ok = CopyFile(Src, Dest, !ReplaceExisting) != 0              (0x10909d32..0x10909df6)
        //   ok && !Attributes      -> SetFileAttributes(Dest, 0)                                   (0x10909dff..0x10909e70)
        //   returns COPY_OK / COPY_MiscFail; every shipped caller ignores it (SetThumbnailForSaveSlot 0x103abe8e/0x103abf69,
        //   SavePersistentActorCache 0x10157b21, LoadPersistentActorCache 0x10158069 all pass (1, 1, 0, 0)).
        // So a read-only destination is overwritten, and CopyFile's carried-over source attributes (a read-only BMP from a
        // CD) are cleared again: the copy is never read-only. A failed copy is silent. SetFileAttributes(p, 0) is
        // FileAttributes.Normal (on Unix .NET maps it to the write bits); a missing Dest just fails that call.
        public static bool Copy(string dest, string src, bool replaceExisting = true, bool evenIfReadOnly = true, bool attributes = false)
        {
            if (evenIfReadOnly) ClearAttributes(dest);
            bool ok;
            try { File.Copy(src, dest, replaceExisting); ok = true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ok = false; }
            if (ok && !attributes) ClearAttributes(dest);
            return ok;
        }

        static void ClearAttributes(string path)
        {
            try { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
