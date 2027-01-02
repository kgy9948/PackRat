// gzip 풀기: .NET 의 GZipStream 은 조각마다 확인 값(CRC)은 보지만, 끝이 잘린 파일은 말없이 끝냄 → 다 읽은 뒤 파일 끝에 적힌 확인 값 · 크기와 견줌
using System;
using System.IO;
using System.IO.Compression;

namespace ZipNow
{
    /// <summary>끝까지 읽으면 온전한지 확인하고, 잘렸으면 예외. 여러 조각을 이어 붙인 것(pigz · bgzip · cat a.gz b.gz)과 끝에 0 이 붙은 것도 됨</summary>
    sealed class GzIn : Stream
    {
        readonly string _path; public long At => _f.Position; readonly Stream _f; readonly GZipStream _z; uint _crc; long _n; bool _done;
        public GzIn(string path) { _path = path; _f = Parts.Open(path, FileOptions.SequentialScan); _z = new GZipStream(_f, CompressionMode.Decompress); }
        public override int Read(byte[] b, int o, int c)
        {
            if (c == 0) return 0; int n = _z.Read(b, o, c); if (n > 0) { _crc = Crc32.Update(_crc, b, o, n); _n += n; return n; }
            if (!_done) { _done = true; if (!Whole()) throw new EndOfStreamException(); } return 0;
        }
        bool Whole()
        {
            using var f = Parts.Open(_path); long len = f.Length; int k = (int)Math.Min(len, 1 << 16); if (len < 18) return false; f.Position = len - k; var t = new byte[k]; f.ReadExactly(t); int z = k; while (z > 0 && t[z - 1] == 0) z--; if (z == 0) return true;   // 0 이 64 KB 넘게 붙어 있으면 더 보지 않음
            for (int e = Math.Max(8, z); e <= Math.Min(k, z + 8); e++) if (BitConverter.ToUInt32(t, e - 8) == _crc && BitConverter.ToUInt32(t, e - 4) == (uint)_n) return true;
            // 여러 조각: 마지막 조각의 크기만큼 끝부분만 다시 세어 견줌
            for (int e = Math.Max(8, z); e <= Math.Min(k, z + 8); e++) { long last = BitConverter.ToUInt32(t, e - 4); while (last <= _n) { if (last < _n && Tail(_n - last) == BitConverter.ToUInt32(t, e - 8)) return true; last += 1L << 32; } } return false;
        }
        uint Tail(long from)
        {
            using var f = Parts.Open(_path); using var z = new GZipStream(f, CompressionMode.Decompress); var b = new byte[1 << 18]; long at = 0; uint c = 0; int n; while ((n = z.Read(b, 0, b.Length)) > 0) { int skip = (int)Math.Clamp(from - at, 0, n); if (skip < n) c = Crc32.Update(c, b, skip, n - skip); at += n; } return c;
        }
        public override int Read(Span<byte> s) { var b = System.Buffers.ArrayPool<byte>.Shared.Rent(s.Length); try { int n = Read(b, 0, s.Length); b.AsSpan(0, n).CopyTo(s); return n; } finally { System.Buffers.ArrayPool<byte>.Shared.Return(b); } }
        protected override void Dispose(bool d) { if (d) { _z.Dispose(); _f.Dispose(); } }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { } public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }
}
