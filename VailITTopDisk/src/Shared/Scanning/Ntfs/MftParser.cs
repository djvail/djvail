using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VailITTopDisk.Scanning.Ntfs
{
    /// <summary>What the fast scanner needs from one MFT file record.</summary>
    public struct MftEntry
    {
        public int Record;
        /// <summary>For an extension record: the base record it belongs to; otherwise -1.</summary>
        public int BaseRecord;
        public bool IsDirectory;
        public int Parent;
        public string Name;
        public bool HasName;
        public long Size;
        public bool HasData;
        public long LastWriteUtc;
        public uint Attributes;
        public bool HasStandardInfo;
    }

    /// <summary>
    /// Reads the NTFS Master File Table (MFT) straight from the volume - the same technique WizTree
    /// and Everything use. Every file and folder has a 1 KB (sometimes 4 KB) record in the MFT holding
    /// its name, parent folder, size, dates and attributes, so reading the MFT in big sequential chunks
    /// finds all of them without opening a single folder.
    ///
    /// Only read access is ever requested. Layout references: the NTFS documentation of the Linux-NTFS
    /// project (ntfs-3g) and Microsoft's "Master File Table" docs.
    /// </summary>
    public sealed class MftParser
    {
        private const uint AttrStandardInformation = 0x10;
        private const uint AttrFileName = 0x30;
        private const uint AttrData = 0x80;
        private const uint AttrEnd = 0xFFFFFFFF;

        private struct Run { public long Vcn; public long Lcn; public long Length; } // Lcn -1 = sparse

        private readonly IVolumeReader _r;
        private readonly List<Run> _runs = new List<Run>();

        public int BytesPerSector { get; private set; }
        public int BytesPerCluster { get; private set; }
        public int RecordSize { get; private set; }
        public long RecordCount { get; private set; }
        public long MftBytes { get; private set; }

        public MftParser(IVolumeReader reader)
        {
            _r = reader;
            var boot = new byte[4096];   // 4 KB covers both 512-byte and 4 KB-sector drives
            _r.Read(0, boot, boot.Length);
            if (Encoding.ASCII.GetString(boot, 3, 8) != "NTFS    ") throw new InvalidDataException("Not an NTFS volume.");

            BytesPerSector = U16(boot, 0x0B);
            int spc = boot[0x0D];
            if (spc > 0x80) spc = 1 << (256 - spc);   // very large clusters are stored as a negative power of two
            BytesPerCluster = BytesPerSector * spc;
            long mftLcn = I64(boot, 0x30);
            sbyte cpr = unchecked((sbyte)boot[0x40]);
            RecordSize = cpr < 0 ? 1 << -cpr : cpr * BytesPerCluster;
            if (BytesPerSector < 512 || BytesPerCluster <= 0 || RecordSize < 512 || RecordSize > 65536)
                throw new InvalidDataException("Unexpected NTFS geometry.");

            // Record 0 is the MFT's own record; its $DATA attribute says where the rest of the MFT lives.
            int readSize = Math.Max(RecordSize, BytesPerSector);
            var rec0 = new byte[readSize];
            _r.Read(mftLcn * BytesPerCluster, rec0, readSize);
            if (!ApplyFixup(rec0, 0, RecordSize)) throw new InvalidDataException("MFT record 0 is damaged.");
            ReadMftRuns(rec0);
            RecordCount = MftBytes / RecordSize;
            if (RecordCount <= 0) throw new InvalidDataException("Empty MFT.");
        }

        private void ReadMftRuns(byte[] rec)
        {
            int a = U16(rec, 0x14);
            int end = Math.Min(RecordSize, (int)U32(rec, 0x18));
            while (a + 16 <= end)
            {
                uint type = U32(rec, a);
                if (type == AttrEnd) break;
                int len = (int)U32(rec, a + 4);
                if (len <= 0 || a + len > end) break;
                if (type == AttrData && rec[a + 9] == 0 && rec[a + 8] != 0)
                {
                    MftBytes = I64(rec, a + 0x30);
                    long vcn = I64(rec, a + 0x10);
                    ParseRuns(rec, a + U16(rec, a + 0x20), a + len, vcn, _runs);
                    return;
                }
                a += len;
            }
            throw new InvalidDataException("MFT $DATA attribute not found.");
        }

        private static void ParseRuns(byte[] b, int p, int end, long vcn, List<Run> into)
        {
            long lcn = 0;
            while (p < end && b[p] != 0)
            {
                int h = b[p++];
                int lenBytes = h & 0x0F, offBytes = h >> 4;
                if (lenBytes == 0 || p + lenBytes + offBytes > end) break;
                long length = 0;
                for (int i = 0; i < lenBytes; i++) length |= (long)b[p + i] << (8 * i);
                p += lenBytes;
                if (offBytes == 0)
                {
                    into.Add(new Run { Vcn = vcn, Lcn = -1, Length = length });
                }
                else
                {
                    long off = 0;
                    for (int i = 0; i < offBytes; i++) off |= (long)b[p + i] << (8 * i);
                    if ((b[p + offBytes - 1] & 0x80) != 0) off |= -1L << (8 * offBytes); // sign-extend
                    p += offBytes;
                    lcn += off;
                    into.Add(new Run { Vcn = vcn, Lcn = lcn, Length = length });
                }
                vcn += length;
            }
        }

        /// <summary>Reads <paramref name="count"/> bytes of the MFT starting at byte <paramref name="mftOffset"/>, following its runs.</summary>
        private void ReadMft(long mftOffset, byte[] buf, int count)
        {
            int done = 0;
            long cluster = BytesPerCluster;
            foreach (var run in _runs)
            {
                long runStart = run.Vcn * cluster, runEnd = (run.Vcn + run.Length) * cluster;
                long pos = mftOffset + done;
                if (pos >= runEnd) continue;
                if (pos < runStart) break;
                int n = (int)Math.Min(count - done, runEnd - pos);
                if (run.Lcn < 0) Array.Clear(buf, done, n);
                else if (done == 0) _r.Read(run.Lcn * cluster + (pos - runStart), buf, n);
                else
                {
                    var tmp = new byte[n];
                    _r.Read(run.Lcn * cluster + (pos - runStart), tmp, n);
                    Buffer.BlockCopy(tmp, 0, buf, done, n);
                }
                done += n;
                if (done >= count) return;
            }
            if (done < count) Array.Clear(buf, done, count - done);
        }

        /// <summary>
        /// Reads every record in big chunks and calls <paramref name="visit"/> for each one in use.
        /// <paramref name="progress"/> gets 0..1.
        /// </summary>
        public void ReadAll(Action<MftEntry> visit, Action<double> progress, Func<bool> cancelled)
        {
            int perChunk = Math.Max(1, (4 << 20) / RecordSize);   // 4 MB at a time
            var buf = new byte[perChunk * RecordSize];
            long total = RecordCount;
            for (long first = 0; first < total; first += perChunk)
            {
                if (cancelled()) return;
                int n = (int)Math.Min(perChunk, total - first);
                ReadMft(first * RecordSize, buf, n * RecordSize);
                for (int i = 0; i < n; i++)
                {
                    MftEntry e;
                    if (Parse(buf, i * RecordSize, (int)(first + i), out e)) visit(e);
                }
                progress((double)(first + n) / total);
            }
        }

        /// <summary>Reads and parses one record (used to fetch the names of the top files).</summary>
        public bool ReadRecord(int record, byte[] scratch, out MftEntry e)
        {
            ReadMft((long)record * RecordSize, scratch, RecordSize);
            return Parse(scratch, 0, record, out e);
        }

        private bool Parse(byte[] b, int off, int record, out MftEntry e)
        {
            e = new MftEntry { Record = record, BaseRecord = -1, Parent = -1 };
            if (b[off] != (byte)'F' || b[off + 1] != (byte)'I' || b[off + 2] != (byte)'L' || b[off + 3] != (byte)'E') return false;
            int flags = U16(b, off + 0x16);
            if ((flags & 1) == 0) return false;   // not in use (deleted)
            if (!ApplyFixup(b, off, RecordSize)) return false;
            e.IsDirectory = (flags & 2) != 0;
            long baseRef = I64(b, off + 0x20) & 0xFFFFFFFFFFFFL;
            if (baseRef != 0) e.BaseRecord = (int)baseRef;

            int a = off + U16(b, off + 0x14);
            int end = off + Math.Min(RecordSize, (int)U32(b, off + 0x18));
            int bestNs = -1;
            while (a + 16 <= end)
            {
                uint type = U32(b, a);
                if (type == AttrEnd) break;
                int len = (int)U32(b, a + 4);
                if (len < 16 || a + len > end) break;
                bool nonResident = b[a + 8] != 0;
                int nameLen = b[a + 9];

                if (type == AttrStandardInformation && !nonResident)
                {
                    int v = a + U16(b, a + 0x14);
                    if (v + 0x24 <= a + len)
                    {
                        e.LastWriteUtc = I64(b, v + 0x08);
                        e.Attributes = U32(b, v + 0x20);
                        e.HasStandardInfo = true;
                    }
                }
                else if (type == AttrFileName && !nonResident)
                {
                    int v = a + U16(b, a + 0x14);
                    if (v + 0x42 <= a + len)
                    {
                        int ns = b[v + 0x41];
                        int chars = b[v + 0x40];
                        // Namespaces: 0 POSIX, 1 Win32, 2 DOS 8.3 short name, 3 Win32+DOS. Never prefer the short name.
                        int rank = ns == 2 ? 0 : 1;
                        if (rank > bestNs && v + 0x42 + chars * 2 <= a + len)
                        {
                            bestNs = rank;
                            e.Parent = (int)(I64(b, v) & 0xFFFFFFFFFFFFL);
                            e.Name = Encoding.Unicode.GetString(b, v + 0x42, chars * 2);
                            e.HasName = true;
                        }
                    }
                }
                else if (type == AttrData && nameLen == 0)   // the unnamed stream; named (alternate) streams are ignored
                {
                    if (nonResident)
                    {
                        if (I64(b, a + 0x10) == 0) { e.Size = I64(b, a + 0x30); e.HasData = true; }  // first piece holds the size
                    }
                    else
                    {
                        e.Size = U32(b, a + 0x10);
                        e.HasData = true;
                    }
                }
                a += len;
            }
            return true;
        }

        /// <summary>
        /// NTFS protects each 512-byte stride of a record with an "update sequence": the last two bytes of
        /// every stride are swapped for a check value on disk. This puts the real bytes back.
        /// </summary>
        private static bool ApplyFixup(byte[] b, int off, int recordSize)
        {
            int usaOff = U16(b, off + 4), usaCount = U16(b, off + 6);
            if (usaCount < 2 || usaOff + usaCount * 2 > recordSize) return false;
            int stride = recordSize / (usaCount - 1);
            if (stride < 256) return false;
            int usn = U16(b, off + usaOff);
            for (int i = 1; i < usaCount; i++)
            {
                int pos = off + i * stride - 2;
                if (U16(b, pos) != usn) return false;   // torn write: skip the record
                b[pos] = b[off + usaOff + 2 * i];
                b[pos + 1] = b[off + usaOff + 2 * i + 1];
            }
            return true;
        }

        private static int U16(byte[] b, int p) { return b[p] | (b[p + 1] << 8); }
        private static uint U32(byte[] b, int p) { return (uint)(b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24)); }
        private static long I64(byte[] b, int p) { return (long)U32(b, p) | ((long)U32(b, p + 4) << 32); }
    }
}
