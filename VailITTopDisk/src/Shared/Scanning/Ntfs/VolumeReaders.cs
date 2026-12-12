using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace VailITTopDisk.Scanning.Ntfs
{
    /// <summary>Raw, read-only access to the bytes of a volume. Offsets and counts are sector-aligned by the caller.</summary>
    public interface IVolumeReader : IDisposable
    {
        void Read(long offset, byte[] buffer, int count);
    }

    /// <summary>
    /// Opens a drive such as \\.\C: for reading. Windows only allows this to administrators.
    /// The handle is opened read-only and shares read/write, so other programs carry on normally.
    /// </summary>
    public sealed class Win32VolumeReader : IVolumeReader
    {
        private readonly SafeFileHandle _h;

        /// <param name="driveLetter">e.g. 'C'</param>
        public Win32VolumeReader(char driveLetter)
        {
            _h = NativeMethods.CreateFileW(@"\\.\" + driveLetter + ":", NativeMethods.GENERIC_READ,
                NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE | NativeMethods.FILE_SHARE_DELETE,
                IntPtr.Zero, NativeMethods.OPEN_EXISTING, 0, IntPtr.Zero);
            if (_h.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                throw new IOException("Cannot open drive " + driveLetter + ": for fast scan (" + NativeMethods.ErrorText(err) + ").");
            }
        }

        public void Read(long offset, byte[] buffer, int count)
        {
            long newPos;
            if (!NativeMethods.SetFilePointerEx(_h, offset, out newPos, 0))
                throw new IOException("Seek failed: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
            int done = 0;
            while (done < count)
            {
                int read;
                byte[] target = buffer;
                if (done > 0)
                {
                    // ReadFile writes from the start of the array; read the remainder into a temp array.
                    target = new byte[count - done];
                }
                if (!NativeMethods.ReadFile(_h, target, count - done, out read, IntPtr.Zero))
                    throw new IOException("Read failed: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
                if (read == 0) throw new EndOfStreamException("Unexpected end of volume.");
                if (done > 0) Buffer.BlockCopy(target, 0, buffer, done, read);
                done += read;
            }
        }

        public void Dispose() { _h.Dispose(); }
    }

    /// <summary>Reads an NTFS image file (used by the sample builder to test the parser on Linux/macOS).</summary>
    public sealed class StreamVolumeReader : IVolumeReader
    {
        private readonly Stream _s;
        public StreamVolumeReader(Stream s) { _s = s; }

        public void Read(long offset, byte[] buffer, int count)
        {
            _s.Position = offset;
            int done = 0;
            while (done < count)
            {
                int n = _s.Read(buffer, done, count - done);
                if (n <= 0) throw new EndOfStreamException("Unexpected end of image.");
                done += n;
            }
        }

        public void Dispose() { _s.Dispose(); }
    }
}
