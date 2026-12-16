// Disc images, read-only, the same code on every system (issue #17): writes the files of the image's ISO 9660 file
// system (the Joliet names when the disc has them, else the primary ones without ";1") under <out>. Image layouts:
// - .iso / .img / .mdf / .bin of plain 2048-byte sectors;
// - raw sectors (.bin / .img / .mdf, recognised by the sync pattern at byte 0): 2352 bytes, or 2448 with subchannel
//   data; the user data is at byte 16 (mode 1) or 24 (mode 2 form 1), by each sector's own mode byte;
// - .cue: the FILE of the first data track (MODE1/2048, MODE1/2352, MODE2/2352, MODE2/2336), from its INDEX 01 (track and
//   index numbers with or without the leading zero: "TRACK 1" / "INDEX 1", as the ZH-CN HP3 disc's .cue writes them);
// - .mds: its .mdf beside it (the .mds itself is not read; the .mdf's layout is recognised as above);
// - .ccd (CloneCD): its .img beside it (the .ccd itself is not read; a CloneCD .img holds raw sectors, recognised as above).
// Not read: UDF-only images, mode 2 form 2 sectors in a file, interleaved and multi-extent files: all fail loudly
// (InvalidDataException), as do truncated images, directory loops and names that are not plain file names. The PC
// discs of the games (CD-ROMs, ISO 9660) need none of them. The image is opened read-only and nothing in it is run.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

static class DiscImage
{
    static readonly byte[] Sync = { 0, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0 };

    sealed class Reader : IDisposable
    {
        readonly FileStream _f;
        readonly long _start;
        readonly int _size, _fixedData;   // _fixedData: user data offset, -1 = by each sector's mode byte
        readonly byte[] _raw;
        public Reader(string file, long start, int size, int fixedData)
        {
            _f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            (_start, _size, _fixedData, _raw) = (start, size, fixedData, new byte[size]);
        }
        public void Dispose() => _f.Dispose();

        public void Read(long lba, byte[] into, int at)
        {
            long pos = _start + lba * _size;
            if (lba < 0 || pos + _size > _f.Length) throw new InvalidDataException($"the image is truncated (sector {lba} is beyond its end)");
            _f.Position = pos;
            if (_size == 2048) { _f.ReadExactly(into, at, 2048); return; }
            _f.ReadExactly(_raw, 0, _size);
            int data = _fixedData;
            if (data < 0)
            {
                if (!_raw.AsSpan(0, 12).SequenceEqual(Sync)) throw new InvalidDataException($"sector {lba} has no sync pattern");
                data = _raw[15] switch
                {
                    1 => 16,
                    2 when (_raw[18] & 0x20) == 0 => 24,
                    2 => throw new InvalidDataException($"sector {lba} is mode 2 form 2 (not file system data)"),
                    _ => throw new InvalidDataException($"sector {lba} has mode {_raw[15]}"),
                };
            }
            Buffer.BlockCopy(_raw, data, into, at, 2048);
        }

        public byte[] Read(long lba, long bytes)
        {
            if (bytes > 64 << 20) throw new InvalidDataException($"a directory of {bytes} bytes");
            var b = new byte[(bytes + 2047) / 2048 * 2048];
            for (int i = 0; i < b.Length / 2048; i++) Read(lba + i, b, i * 2048);
            return b;
        }
    }

    // Returns the number of files written.
    public static int Extract(string image, string outDir)
    {
        using var r = Open(image);
        byte[] root = null;
        bool joliet = false;
        for (long lba = 16; ; lba++)
        {
            byte[] d = r.Read(lba, 2048);
            string id = Encoding.ASCII.GetString(d, 1, 5);
            if (id is "BEA01" or "NSR02" or "NSR03" or "TEA01" && root is null) continue;   // UDF's descriptors before or instead of ISO 9660's
            if (id != "CD001")
            {
                if (root is not null) break;
                throw new InvalidDataException(lba > 16 ? "a UDF-only disc image (no ISO 9660 file system)" : "not a CD/DVD image (no ISO 9660 file system)");
            }
            if (d[0] == 255) break;
            if (d[0] == 1 && root is null)
            {
                if (BitConverter.ToUInt16(d, 128) != 2048) throw new InvalidDataException($"logical block size {BitConverter.ToUInt16(d, 128)}");
                root = d[156..190];
            }
            else if (d[0] == 2 && d[88] == '%' && d[89] == '/' && d[90] is (byte)'@' or (byte)'C' or (byte)'E') { root = d[156..190]; joliet = true; }
            if (lba > 16 + 64) throw new InvalidDataException("no volume descriptor set terminator");
        }
        if (root is null) throw new InvalidDataException("no primary volume descriptor");
        Directory.CreateDirectory(outDir);
        int files = 0;
        Walk(r, root, 0, outDir, joliet, new HashSet<uint>(), 0, ref files);
        return files;
    }

    static void Walk(Reader r, byte[] rec, int at, string dir, bool joliet, HashSet<uint> seen, int depth, ref int files)
    {
        uint extent = BitConverter.ToUInt32(rec, at + 2);
        if (depth > 32 || !seen.Add(extent)) throw new InvalidDataException("a directory loop in the image");
        byte[] d = r.Read(extent, BitConverter.ToUInt32(rec, at + 10));
        for (int p = 0; p < d.Length;)
        {
            int len = d[p];
            if (len == 0) { p = (p / 2048 + 1) * 2048; continue; }   // records never cross a sector: the rest is padding
            if (len < 34 || p + len > d.Length || 33 + d[p + 32] > len) throw new InvalidDataException("a damaged directory record");
            int nameLen = d[p + 32];
            byte flags = d[p + 25];
            if (!(nameLen == 1 && d[p + 33] <= 1))   // "." and ".."
            {
                string name = Name(d.AsSpan(p + 33, nameLen), joliet, (flags & 2) != 0);
                string path = Path.Combine(dir, name);
                if ((flags & 2) != 0)
                {
                    Directory.CreateDirectory(path);
                    Walk(r, d, p, path, joliet, seen, depth + 1, ref files);
                }
                else
                {
                    if ((flags & 0x80) != 0 || d[p + 26] != 0 || d[p + 1] != 0)
                        throw new InvalidDataException($"{name}: a multi-extent, interleaved or extended-attribute file");
                    Copy(r, BitConverter.ToUInt32(d, p + 2), BitConverter.ToUInt32(d, p + 10), path);
                    files++;
                }
            }
            p += len;
        }
    }

    static string Name(ReadOnlySpan<byte> b, bool joliet, bool isDir)
    {
        string n = joliet ? Encoding.BigEndianUnicode.GetString(b) : Encoding.Latin1.GetString(b);
        if (!isDir && n.LastIndexOf(';') is int v and > 0 && n[(v + 1)..].All(char.IsAsciiDigit)) n = n[..v];
        if (!isDir && !joliet && n.EndsWith('.')) n = n[..^1];   // "README." -> "README" (no extension)
        if (n.Length == 0 || n is "." or ".." || n.Any(c => c < ' ' || c is '/' or '\\' or ':'))
            throw new InvalidDataException($"a file name that is not a plain name: \"{n}\"");
        return n;
    }

    static void Copy(Reader r, uint lba, uint size, string path)
    {
        using var o = new FileStream(path, FileMode.CreateNew, FileAccess.Write);   // a second entry of one name: refused
        var buf = new byte[2048];
        for (long left = size, s = lba; left > 0; left -= 2048, s++)
        {
            r.Read(s, buf, 0);
            o.Write(buf, 0, (int)Math.Min(left, 2048));
        }
    }

    static Reader Open(string image)
    {
        string ext = Path.GetExtension(image).ToLowerInvariant();
        if (ext == ".cue") return Cue(image);
        if (ext is ".mds" or ".ccd")
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(image))!, data = Path.GetFileNameWithoutExtension(image) + (ext == ".mds" ? ".mdf" : ".img");
            image = Directory.EnumerateFiles(dir).FirstOrDefault(f => Path.GetFileName(f).Equals(data, StringComparison.OrdinalIgnoreCase))
                ?? throw new FileNotFoundException($"{data} (the data of {Path.GetFileName(image)}) is missing");
        }
        var head = new byte[2448 + 12];
        using (var f = File.OpenRead(image)) f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        if (!head.AsSpan(0, 12).SequenceEqual(Sync)) return new Reader(image, 0, 2048, 0);
        int size = head.AsSpan(2352, 12).SequenceEqual(Sync) ? 2352 : head.AsSpan(2448, 12).SequenceEqual(Sync) ? 2448
            : throw new InvalidDataException("raw sectors of an unknown size");
        return new Reader(image, 0, size, -1);
    }

    // The first data track: its FILE (relative to the .cue, any case) and INDEX 01 (mm:ss:ff, 75 frames a second).
    static Reader Cue(string cue)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(cue))!, file = null, mode = null;
        foreach (string raw in File.ReadLines(cue))
        {
            string l = raw.Trim();
            string[] w = l.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0) continue;
            switch (w[0].ToUpperInvariant())
            {
                case "FILE":
                    if (mode is not null) break;
                    file = l.Contains('"') ? l.Split('"')[1] : string.Join(' ', w[1..^1]);
                    break;
                case "TRACK" when mode is null && w.Length >= 3 && !w[2].Equals("AUDIO", StringComparison.OrdinalIgnoreCase):
                    mode = w[2].ToUpperInvariant();
                    break;
                case "INDEX" when mode is not null && w.Length >= 3 && int.TryParse(w[1], out int index) && index == 1:
                    if (file is null) throw new InvalidDataException("the .cue names no FILE");
                    string path = Path.Combine(dir, file);
                    if (!File.Exists(path))
                        path = Directory.EnumerateFiles(dir).FirstOrDefault(f => Path.GetFileName(f).Equals(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase))
                            ?? throw new FileNotFoundException($"{file} (named by {Path.GetFileName(cue)}) is missing");
                    string[] t = w[2].Split(':');
                    if (t.Length != 3 || !t.All(x => int.TryParse(x, out _))) throw new InvalidDataException($"INDEX 01 {w[2]}");
                    long frames = (int.Parse(t[0]) * 60 + int.Parse(t[1])) * 75L + int.Parse(t[2]);
                    var (size, data) = mode switch
                    {
                        "MODE1/2048" => (2048, 0),
                        "MODE1/2352" or "MODE2/2352" => (2352, -1),
                        "MODE2/2336" => (2336, 8),
                        _ => throw new InvalidDataException($"track mode {mode}"),
                    };
                    return new Reader(path, frames * size, size, data);
            }
        }
        throw new InvalidDataException(mode is null ? "the .cue has no data track" : "the data track has no INDEX 01");
    }
}
