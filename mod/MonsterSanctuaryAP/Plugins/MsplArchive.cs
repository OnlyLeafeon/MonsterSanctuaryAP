using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace MonsterSanctuaryAP.Plugins
{
    /// <summary>
    /// Read-only view of a .mspl plugin: a zip archive, or a folder whose name
    /// ends in .mspl (handy while writing a plugin). The game's runtime has no
    /// System.IO.Compression.ZipArchive, so this reads the zip's central
    /// directory itself; entries are stored or deflated.
    /// </summary>
    public sealed class MsplArchive
    {
        private readonly string _folder;
        private readonly byte[] _zip;
        private readonly Dictionary<string, ZipEntry> _entries = new Dictionary<string, ZipEntry>(StringComparer.Ordinal);

        private struct ZipEntry
        {
            public int Method;
            public int CompressedSize;
            public int Size;
            public int LocalHeaderOffset;
        }

        public string Path { get; }

        public MsplArchive(string path)
        {
            Path = path;
            if (Directory.Exists(path))
            {
                _folder = path;
                foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                {
                    string name = file.Substring(path.Length).TrimStart('\\', '/').Replace('\\', '/');
                    _entries[name] = default;
                }
                return;
            }
            _zip = File.ReadAllBytes(path);
            ReadCentralDirectory();
        }

        public IEnumerable<string> Names => _entries.Keys.OrderBy(n => n, StringComparer.Ordinal);

        public bool Has(string name) => _entries.ContainsKey(name);

        public IEnumerable<string> InFolder(string folder)
        {
            string prefix = folder.TrimEnd('/') + "/";
            return Names.Where(n => n.StartsWith(prefix, StringComparison.Ordinal));
        }

        public byte[] Read(string name)
        {
            if (!_entries.TryGetValue(name, out var entry)) throw new FileNotFoundException(name + " is not in " + Path);
            if (_folder != null) return File.ReadAllBytes(System.IO.Path.Combine(_folder, name.Replace('/', System.IO.Path.DirectorySeparatorChar)));

            int header = entry.LocalHeaderOffset;
            if (ReadUInt32(header) != 0x04034b50) throw new InvalidDataException("bad zip entry header for " + name);
            int nameLength = ReadUInt16(header + 26);
            int extraLength = ReadUInt16(header + 28);
            int start = header + 30 + nameLength + extraLength;

            if (entry.Method == 0)
            {
                var stored = new byte[entry.Size];
                Buffer.BlockCopy(_zip, start, stored, 0, entry.Size);
                return stored;
            }
            if (entry.Method != 8) throw new InvalidDataException(name + ": unsupported zip compression method " + entry.Method);

            var result = new byte[entry.Size];
            using (var input = new MemoryStream(_zip, start, entry.CompressedSize, false))
            using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
            {
                int read = 0;
                while (read < result.Length)
                {
                    int n = deflate.Read(result, read, result.Length - read);
                    if (n <= 0) throw new InvalidDataException(name + ": zip entry is shorter than its size");
                    read += n;
                }
            }
            return result;
        }

        public string ReadText(string name)
        {
            string text = Encoding.UTF8.GetString(Read(name));
            return text.Length > 0 && text[0] == '﻿' ? text.Substring(1) : text;
        }

        private void ReadCentralDirectory()
        {
            // End of central directory: the last 0x06054b50 in the final 64 KiB + 22 bytes.
            int end = -1;
            for (int i = _zip.Length - 22; i >= Math.Max(0, _zip.Length - 22 - 65535); i--)
                if (ReadUInt32(i) == 0x06054b50) { end = i; break; }
            if (end < 0) throw new InvalidDataException("not a zip file");

            int count = ReadUInt16(end + 10);
            int offset = (int)ReadUInt32(end + 16);
            for (int n = 0; n < count; n++)
            {
                if (ReadUInt32(offset) != 0x02014b50) throw new InvalidDataException("bad zip central directory");
                int method = ReadUInt16(offset + 10);
                int compressed = (int)ReadUInt32(offset + 20);
                int size = (int)ReadUInt32(offset + 24);
                int nameLength = ReadUInt16(offset + 28);
                int extraLength = ReadUInt16(offset + 30);
                int commentLength = ReadUInt16(offset + 32);
                int local = (int)ReadUInt32(offset + 42);
                string name = Encoding.UTF8.GetString(_zip, offset + 46, nameLength).Replace('\\', '/');
                if (!name.EndsWith("/"))
                    _entries[name] = new ZipEntry { Method = method, CompressedSize = compressed, Size = size, LocalHeaderOffset = local };
                offset += 46 + nameLength + extraLength + commentLength;
            }
        }

        private int ReadUInt16(int at) => _zip[at] | (_zip[at + 1] << 8);

        private uint ReadUInt32(int at) => (uint)(_zip[at] | (_zip[at + 1] << 8) | (_zip[at + 2] << 16) | (_zip[at + 3] << 24));
    }
}
