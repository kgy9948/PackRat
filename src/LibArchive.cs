// Windows 에 들어 있는 libarchive(System32\archiveint.dll, tar.exe 가 쓰는 그것)를 직접 부름: 7z · rar · iso · cab · lzh · tar.* 읽기, 7z · tar.* 만들기.
// tar.exe 를 거치지 않으므로 이름이 깨지지 않고, 어느 파일이 틀렸는지 알 수 있고, 링크를 따라가지 않음. 부를 수 없는 PC 에서만 Tar.cs 가 tar.exe 로
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ZipNow
{
    sealed class LaException : Exception { public LaException(string m) : base(m) { } }

    static unsafe class La
    {
        const string L = "archiveint.dll"; const CallingConvention C = CallingConvention.Cdecl; const DllImportSearchPath S = DllImportSearchPath.System32; const int Eof = 1, Retry = -10, Warn = -20, Failed = -25;
        [DllImport(L, CallingConvention = C), DefaultDllImportSearchPaths(S)] static extern int archive_version_number(); [DllImport(L, CallingConvention = C), DefaultDllImportSearchPaths(S)] static extern IntPtr archive_version_details();
        [DllImport(L, CallingConvention = C)] static extern IntPtr archive_read_new(); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_filter_all(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_raw(IntPtr a);
        [DllImport(L, CallingConvention = C)] static extern int archive_read_add_passphrase(IntPtr a, byte[] p); [DllImport(L, CallingConvention = C, CharSet = CharSet.Unicode)] static extern int archive_read_open_filename_w(IntPtr a, string f, IntPtr block); [DllImport(L, CallingConvention = C)] static extern int archive_read_next_header(IntPtr a, out IntPtr e);
        [DllImport(L, CallingConvention = C)] static extern IntPtr archive_read_data(IntPtr a, byte* b, IntPtr n); [DllImport(L, CallingConvention = C)] static extern int archive_read_free(IntPtr a); [DllImport(L, CallingConvention = C)] static extern IntPtr archive_error_string(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_format(IntPtr a);
        [DllImport(L, CallingConvention = C)] static extern IntPtr archive_entry_pathname(IntPtr e); [DllImport(L, CallingConvention = C)] static extern IntPtr archive_entry_pathname_w(IntPtr e); [DllImport(L, CallingConvention = C)] static extern long archive_entry_size(IntPtr e); [DllImport(L, CallingConvention = C)] static extern int archive_entry_size_is_set(IntPtr e);
        [DllImport(L, CallingConvention = C)] static extern long archive_entry_mtime(IntPtr e); [DllImport(L, CallingConvention = C)] static extern int archive_entry_mtime_is_set(IntPtr e); [DllImport(L, CallingConvention = C)] static extern int archive_entry_mtime_nsec(IntPtr e); [DllImport(L, CallingConvention = C)] static extern uint archive_entry_mode(IntPtr e); [DllImport(L, CallingConvention = C)] static extern int archive_entry_is_encrypted(IntPtr e); [DllImport(L, CallingConvention = C)] static extern IntPtr archive_entry_fflags_text(IntPtr e);
        [DllImport(L, CallingConvention = C)] static extern IntPtr archive_entry_symlink(IntPtr e); [DllImport(L, CallingConvention = C)] static extern IntPtr archive_entry_symlink_w(IntPtr e); [DllImport(L, CallingConvention = C)] static extern IntPtr archive_entry_hardlink(IntPtr e); [DllImport(L, CallingConvention = C)] static extern IntPtr archive_entry_hardlink_w(IntPtr e);
        [DllImport(L, CallingConvention = C)] static extern IntPtr archive_write_new(); [DllImport(L, CallingConvention = C)] static extern int archive_write_set_format_pax_restricted(IntPtr a); [DllImport(L, CallingConvention = C, CharSet = CharSet.Ansi)] static extern int archive_write_add_filter_by_name(IntPtr a, string n);
        [DllImport(L, CallingConvention = C, CharSet = CharSet.Ansi)] static extern int archive_write_set_options(IntPtr a, string o); [DllImport(L, CallingConvention = C)] static extern int archive_write_header(IntPtr a, IntPtr e); [DllImport(L, CallingConvention = C)] static extern IntPtr archive_write_data(IntPtr a, byte* b, IntPtr n);
        [DllImport(L, CallingConvention = C)] static extern int archive_write_close(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_write_fail(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_write_free(IntPtr a); [DllImport(L, CallingConvention = C)] static extern IntPtr archive_entry_new(); [DllImport(L, CallingConvention = C)] static extern void archive_entry_free(IntPtr e);
        [DllImport(L, CallingConvention = C, CharSet = CharSet.Unicode)] static extern void archive_entry_copy_pathname_w(IntPtr e, string n); [DllImport(L, CallingConvention = C)] static extern void archive_entry_set_size(IntPtr e, long n); [DllImport(L, CallingConvention = C)] static extern void archive_entry_set_mode(IntPtr e, ushort m); [DllImport(L, CallingConvention = C)] static extern void archive_entry_set_mtime(IntPtr e, long s, int ns); [DllImport(L, CallingConvention = C, CharSet = CharSet.Ansi)] static extern IntPtr archive_entry_copy_fflags_text(IntPtr e, string t);

        static string _ver;
        /// <summary>"libarchive 3.8.9 zlib/… liblzma/… bz2lib/… libzstd/…" (부를 수 없으면 "")</summary>
        public static string Version { get { if (_ver == null) try { _ver = Environment.Is64BitProcess && archive_version_number() >= 3003000 ? Marshal.PtrToStringAnsi(archive_version_details()) ?? "libarchive" : ""; } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is BadImageFormatException) { _ver = ""; } return _ver; } }
        public static bool Ok => Version.Length > 0;

        [ThreadStatic] static bool _zip;
        static string Err(IntPtr a) { var p = archive_error_string(a); string m = Tar.Friendly(p == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(p)); return m == Zip.Wrong && !_zip ? Tar.NoCrypt : m; }
        static void Check(IntPtr a, int r) { if (r < Warn) throw new LaException(Err(a)); }
        static void CheckW(IntPtr a, int r) { if (r >= Warn) return; string m = Err(a); throw new IOException(m); }

        static readonly Encoding Strict = new UTF8Encoding(false, true), Kr = Encoding.GetEncoding(949);
        /// <summary>이름: 유니코드로 적힌 형식은 그대로, 바이트로만 적힌 옛 tar · cpio 는 UTF-8 이면 UTF-8, 아니면 CP949</summary>
        static string Name(IntPtr w, IntPtr raw, bool bytes)
        {
            if (raw != IntPtr.Zero && (bytes || w == IntPtr.Zero))
            {
                int n = 0; while (Marshal.ReadByte(raw, n) != 0) n++; var b = new byte[n]; Marshal.Copy(raw, b, 0, n);
                try { return Strict.GetString(b); } catch (DecoderFallbackException) { return Kr.GetString(b); }
            }
            return w == IntPtr.Zero ? null : Marshal.PtrToStringUni(w);
        }
        // 글 파일을 항목 목록(mtree)으로 잘못 읽지 않게, 압축 · 보관 형식만 켬
        [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_7zip(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_ar(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_cab(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_cpio(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_iso9660(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_lha(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_rar(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_rar5(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_tar(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_warc(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_xar(IntPtr a); [DllImport(L, CallingConvention = C)] static extern int archive_read_support_format_zip(IntPtr a);
        static void Formats(IntPtr a) { archive_read_support_format_7zip(a); archive_read_support_format_ar(a); archive_read_support_format_cab(a); archive_read_support_format_cpio(a); archive_read_support_format_iso9660(a); archive_read_support_format_lha(a); archive_read_support_format_rar(a); archive_read_support_format_rar5(a); archive_read_support_format_tar(a); archive_read_support_format_warc(a); archive_read_support_format_xar(a); archive_read_support_format_zip(a); }
        static string Clean(string s) { if (s == null) return ""; s = s.Replace('\\', '/'); while (s.StartsWith("./")) s = s.Substring(2); return s; }

        /// <summary>한 파일 압축(.gz · .xz …) 안에 tar 가 들었는지: 풀어 본 첫 512바이트의 체크섬으로</summary>
        [DllImport(L, CallingConvention = C)] static extern int archive_filter_code(IntPtr a, int n);
        static bool Magic(string path)
        {
            var b = new byte[6]; using (var f = Parts.Open(path)) f.Read(b, 0, 6);
            return b[0] == 0x1F && b[1] == 0x8B && b[2] == 8 || b[0] == 'B' && b[1] == 'Z' && b[2] == 'h' || b[0] == 0xFD && b[1] == '7' && b[2] == 'z' || b[0] == 0x28 && b[1] == 0xB5 && b[2] == 0x2F && b[3] == 0xFD || b[0] == 4 && b[1] == 0x22 && b[2] == 0x4D && b[3] == 0x18 || b[0] == 0x5D && b[1] == 0 && b[2] == 0;
        }
        [DllImport(L, CallingConvention = C)] static extern int archive_read_open_filenames_w(IntPtr a, IntPtr[] names, IntPtr block); [DllImport(L, CallingConvention = C)] static extern int archive_read_open_memory(IntPtr a, IntPtr b, IntPtr n);
        /// <summary>파일 하나 · 나뉜 조각 모두 · 메모리에 든 것을 엶</summary>
        static int Open(IntPtr a, string path, ref GCHandle pin)
        {
            if (Parts.InMemory(path, out var m)) { pin = GCHandle.Alloc(m.Array, GCHandleType.Pinned); return archive_read_open_memory(a, pin.AddrOfPinnedObject() + m.Offset, (IntPtr)m.Count); }
            var l = Parts.All(path); if (l.Count < 2) return archive_read_open_filename_w(a, Disk.L(Path.GetFullPath(path)), (IntPtr)(1 << 17)); var p = l.Select(f => Marshal.StringToHGlobalUni(Disk.L(f))).Concat(new[] { IntPtr.Zero }).ToArray(); try { return archive_read_open_filenames_w(a, p, (IntPtr)(1 << 17)); } finally { foreach (var x in p) if (x != IntPtr.Zero) Marshal.FreeHGlobal(x); }
        }
        const string NotOne = "지원하지 않는 형식이거나 손상된 압축 파일입니다";
        /// <summary>null = 압축된 파일이 아님 (머리가 깨졌거나 이름만 .gz)</summary>
        public static bool? TarInside(string path)
        {
            _zip = false; var a = archive_read_new(); GCHandle pin = default;
            try
            {
                archive_read_support_filter_all(a); archive_read_support_format_raw(a); if (Open(a, path, ref pin) < Warn || archive_read_next_header(a, out _) < Warn || archive_filter_code(a, 0) == 0) return Magic(path) ? false : (bool?)null;   // 압축은 맞지만 잘림: 풀 때 어디까지 읽었는지 말함
                var b = new byte[512]; int n = 0; while (n < 512) { long k; fixed (byte* p = b) k = archive_read_data(a, p + n, (IntPtr)(512 - n)).ToInt64(); if (k <= 0) return false; n += (int)k; }
                int sum = 0, want = 0; for (int i = 0; i < 512; i++) sum += i >= 148 && i < 156 ? 32 : b[i]; for (int i = 148; i < 156; i++) if (b[i] >= '0' && b[i] <= '7') want = want * 8 + b[i] - '0'; else if (want > 0) break; return sum == want && b[0] != 0;
            }
            finally { archive_read_free(a); if (pin.IsAllocated) pin.Free(); }
        }

        [DllImport(L, CallingConvention = C)] static extern long archive_filter_bytes(IntPtr a, int n); [ThreadStatic] static Func<long> _at;
        /// <summary>이 스레드가 읽는 압축 파일의 어디까지 왔는지 (바이트)</summary>
        internal static long At => _at?.Invoke() ?? 0;

        /// <summary>압축 파일을 처음부터 끝까지 훑음. each(항목, 내용을 스트림에 쓰는 함수 → 쓴 바이트). raw = 이름 없는 한 파일 압축(.gz .xz .bz2 .zst)</summary>
        public static void Read(string path, string password, bool raw, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct, Action<string> warn = null)
        {
            _zip = Zip.IsZip(path); var a = archive_read_new(); Gz gz = null; GCHandle pin = default;
            try
            {
                archive_read_support_filter_all(a); if (raw) archive_read_support_format_raw(a); else Formats(a);
                if (!string.IsNullOrEmpty(password)) foreach (var e in new[] { Encoding.UTF8, Encoding.Default }) archive_read_add_passphrase(a, e.GetBytes(password + "\0"));
                _at = () => archive_filter_bytes(gz != null ? gz.Inner : a, -1); if (Gz.Is(path)) { gz = new Gz(path); Check(a, archive_read_open(a, IntPtr.Zero, null, gz.Feed, null)); } else Check(a, Open(a, path, ref pin)); var buf = new byte[1 << 20]; int skipped = 0;
                while (true)
                {
                    ct.ThrowIfCancellationRequested(); int r = archive_read_next_header(a, out var e); if (r == Eof) break; if (r == Retry) continue; if (r == Failed && ++skipped < 1000) { warn?.Invoke(Err(a)); continue; } Check(a, r); if (raw && gz == null && archive_filter_code(a, 0) == 0) throw new LaException(NotOne);
                    int f = archive_format(a), kind = f & 0xFF0000; bool bytes = kind == 0x10000 || kind == 0x30000 && f != 0x30002 && f != 0x30003; uint m = archive_entry_mode(e) & 0xFFFF;
                    string hard = Name(archive_entry_hardlink_w(e), archive_entry_hardlink(e), bytes), link = (m & 0xF000) == 0xA000 ? Name(archive_entry_symlink_w(e), archive_entry_symlink(e), bytes) : null; bool sized = archive_entry_size_is_set(e) != 0 && !raw;
                    var z = new ZEntry { Name = raw ? "data" : Clean(Name(archive_entry_pathname_w(e), archive_entry_pathname(e), bytes)), Mode = m, IsDir = (m & 0xF000) == 0x4000, USize = sized ? Look.Sane(archive_entry_size(e)) : 0, NoSize = !sized, CSize = -1, Encrypted = archive_entry_is_encrypted(e) != 0, Hard = !string.IsNullOrEmpty(hard), Link = !string.IsNullOrEmpty(hard) ? Clean(hard) : link, Eng = 1 };
                    if (z.IsDir && !z.Name.EndsWith("/")) z.Name += "/"; var ff = archive_entry_fflags_text(e); string fl = ff == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(ff); z.Attr = (fl.Contains("rdonly") || !z.IsDir && (m & 0x1FF) != 0 && (m & 0x92) == 0 ? 1u : 0) | (fl.Contains("hidden") ? 2u : 0) | (fl.Contains("system") ? 4u : 0);
                    if (archive_entry_mtime_is_set(e) != 0) try { z.Time = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(archive_entry_mtime(e)).AddTicks(archive_entry_mtime_nsec(e) / 100).ToLocalTime(); } catch (ArgumentOutOfRangeException) { }
                    each(z, o =>
                    {
                        long n = 0;
                        while (true)
                        {
                            ct.ThrowIfCancellationRequested(); long k; fixed (byte* b = buf) k = archive_read_data(a, b, (IntPtr)buf.Length).ToInt64(); if (k == 0) break;
                            if (k < 0) { if (k == Retry) continue; throw new LaException(Err(a)); }
                            if (sized && n + k > z.USize) throw new LaException("크기가 맞지 않음 (손상)"); o.Write(buf, 0, (int)k); n += k;
                        }
                        gz?.Check(raw); if (sized && n != z.USize) throw new LaException("크기가 맞지 않음 (손상)"); return n;
                    });
                }
                gz?.Finish(ct);   // tar 의 끝 뒤에 남은 것까지 읽어 CRC 확인
            }
            finally { _at = null; archive_read_free(a); gz?.Dispose(); if (pin.IsAllocated) pin.Free(); }
        }

        [UnmanagedFunctionPointer(C)] delegate IntPtr ReadCb(IntPtr a, IntPtr data, IntPtr* buf); [UnmanagedFunctionPointer(C)] delegate int OpenCb(IntPtr a, IntPtr data);
        [DllImport(L, CallingConvention = C)] static extern int archive_read_open(IntPtr a, IntPtr data, OpenCb open, ReadCb read, OpenCb close);
        [DllImport(L, CallingConvention = C, CharSet = CharSet.Ansi)] static extern void archive_set_error(IntPtr a, int code, string fmt);

        /// <summary>gz 를 먼저 풀어 넘겨 줌: libarchive 는 gz 의 CRC 를 보지 않아서, 깨진 .tar.gz · .gz 가 이상 없는 것처럼 풀림. 여러 조각을 이어 붙인 gz 도 조각마다 확인</summary>
        sealed class Gz : IDisposable
        {
            readonly IntPtr _a; public IntPtr Inner => _a; readonly byte[] _b = new byte[1 << 18]; readonly GCHandle _pin; public readonly ReadCb Feed; string _bad; bool _end;
            readonly List<KeyValuePair<uint, uint>> _tails = new List<KeyValuePair<uint, uint>>();   // 조각의 끝일 수 있는 자리들: CRC · 크기
            readonly SortedSet<long> _stops = new SortedSet<long>(); int _from; int _last; long _at, _start; uint _crc; bool _closed;
            public static bool Is(string p) { using (var f = Open(p)) return f.ReadByte() == 0x1F && f.ReadByte() == 0x8B && f.ReadByte() == 8; }
            static Stream Open(string p) => Parts.Open(p); GCHandle _hold;
            public Gz(string path)
            {
                _pin = GCHandle.Alloc(_b, GCHandleType.Pinned); Feed = Next; Tails(path); Stops();
                _a = archive_read_new(); archive_read_support_filter_all(_a); archive_read_support_format_raw(_a); int r = La.Open(_a, path, ref _hold); if (r >= Warn) r = archive_read_next_header(_a, out _); if (r == Eof) _end = true; else if (r < Warn) { string m = Err(_a); Dispose(); throw new LaException(m); }
            }
            void Tails(string path)
            {
                using (var f = Open(path))
                {
                    var b = new byte[1 << 20]; int keep = 0; long len = f.Length;
                    while (true)
                    {
                        int n = f.Read(b, keep, b.Length - keep), have = keep + n; if (n == 0) break;
                        for (int i = 8; i + 4 <= have; i++) if (b[i] == 0x1F && b[i + 1] == 0x8B && b[i + 2] == 8 && (b[i + 3] & 0xE0) == 0) _tails.Add(new KeyValuePair<uint, uint>(BitConverter.ToUInt32(b, i - 8), BitConverter.ToUInt32(b, i - 4)));
                        keep = Math.Min(11, have); Buffer.BlockCopy(b, have - keep, b, 0, keep);
                    }
                    _last = _tails.Count; if (len < 18) return;
                    int m = (int)Math.Min(len, 1 << 16); f.Position = len - m; int g = 0, k; while (g < m && (k = f.Read(b, g, m - g)) > 0) g += k; int z = g; while (z > 0 && b[z - 1] == 0) z--;   // 뒤에 0 을 채워 둔 파일도 있음
                    for (int e = Math.Min(g, z + 8); e >= Math.Max(8, z); e--) _tails.Add(new KeyValuePair<uint, uint>(BitConverter.ToUInt32(b, e - 8), BitConverter.ToUInt32(b, e - 4)));
                }
            }
            void Stops() { _stops.Clear(); for (int i = _from; i < _tails.Count; i++) _stops.Add(_start + _tails[i].Value); Hit(); }
            /// <summary>조각의 끝일 수 있는 자리에 왔을 때: 거기까지의 CRC 가 맞으면 조각 하나가 온전함</summary>
            void Hit()
            {
                while (_stops.Count > 0 && _stops.Min == _at)
                {
                    long s = _stops.Min; _stops.Remove(s); _stops.Add(s + 0x100000000L);
                    for (int i = _from; i < _tails.Count; i++) if (_tails[i].Value == (uint)(_at - _start) && _tails[i].Key == _crc) { _from = i + 1; _start = _at; _crc = 0; _closed = i >= _last; Stops(); return; }
                }
            }
            int Pull()
            {
                if (_end) return 0; long k; do k = archive_read_data(_a, (byte*)_pin.AddrOfPinnedObject(), (IntPtr)_b.Length).ToInt64(); while (k == Retry);
                if (k < 0) { _bad = Err(_a); _end = true; return -1; }
                if (k == 0) { _end = true; if (!_closed || _at != _start) { _bad = "CRC 오류 (손상)"; return -1; } return 0; }
                int o = 0, n = (int)k; while (o < n) { int c = (int)Math.Min(n - o, _stops.Count > 0 ? _stops.Min - _at : n - o); _crc = Crc32.Update(_crc, _b, o, c); _at += c; o += c; _closed = false; Hit(); }
                return n;
            }
            IntPtr Next(IntPtr a, IntPtr data, IntPtr* buf) { try { int n = Pull(); if (n < 0) { archive_set_error(a, 22, "CRC"); return (IntPtr)(-30); } *buf = _pin.AddrOfPinnedObject(); return (IntPtr)n; } catch (Exception) { _bad = "CRC 오류 (손상)"; return (IntPtr)(-30); } }
            public void Check(bool all) { if (all) while (!_end) Pull(); if (_bad != null) throw new LaException(_bad); }
            public void Finish(CancellationToken ct) { while (!_end) { ct.ThrowIfCancellationRequested(); Pull(); } if (_bad != null) throw new LaException(_bad); }
            public void Dispose() { if (_a != IntPtr.Zero) archive_read_free(_a); if (_pin.IsAllocated) _pin.Free(); if (_hold.IsAllocated) _hold.Free(); }
        }

        // ── 메모리 안에서 한 덩이씩 (Line · Lzma2) ──
        [DllImport(L, CallingConvention = C)] static extern int archive_write_set_format_raw(IntPtr a);
        /// <summary>이름 없는 한 파일 압축으로 (filter: gzip · xz · bzip2 · zstd)</summary>
        internal static byte[] Encode(byte[] b, int n, string filter, string options, CancellationToken ct)
        {
            bool whole = false; var a = archive_write_new(); var o = new MemoryStream(Math.Max(1024, n / 3)); var e = archive_entry_new(); WriteCb put = (x, d, p, k) => { int left = (int)k.ToInt64(); if (o.Length + left > o.Capacity) o.Capacity = (int)Math.Min(int.MaxValue - 64, Math.Max(o.Capacity * 3L / 2, o.Length + left)); long at = o.Length; o.SetLength(at + left); Marshal.Copy(p, o.GetBuffer(), (int)at, left); return k; };
            try { CheckW(a, archive_write_set_format_raw(a)); CheckW(a, archive_write_add_filter_by_name(a, filter)); if (options != null) CheckW(a, archive_write_set_options(a, options)); archive_write_set_bytes_in_last_block(a, 1); CheckW(a, archive_write_open(a, IntPtr.Zero, null, put, null)); archive_entry_copy_pathname_w(e, "data"); archive_entry_set_mode(e, 0x81A4); CheckW(a, archive_write_header(a, e)); fixed (byte* p = b) for (int at = 0; at < n;) { ct.ThrowIfCancellationRequested(); long k = archive_write_data(a, p + at, (IntPtr)Math.Min(1 << 18, n - at)).ToInt64(); if (k <= 0) throw new IOException(Err(a)); at += (int)k; } CheckW(a, archive_write_close(a)); whole = true; return o.ToArray(); }
            finally { if (!whole) archive_write_fail(a); archive_entry_free(e); archive_write_free(a); GC.KeepAlive(put); }   // fail: 그만두면 남은 것을 마저 압축하지 않게
        }
        /// <summary>한 파일 압축을 풀어 take 에 차례로</summary>
        internal static void Decode(byte[] b, Action<byte[], int> take, CancellationToken ct)
        {
            var a = archive_read_new(); var pin = GCHandle.Alloc(b, GCHandleType.Pinned); try { archive_read_support_filter_all(a); archive_read_support_format_raw(a); Check(a, archive_read_open_memory(a, pin.AddrOfPinnedObject(), (IntPtr)b.Length)); Check(a, archive_read_next_header(a, out _)); var o = new byte[1 << 20]; while (true) { ct.ThrowIfCancellationRequested(); long k; fixed (byte* p = o) k = archive_read_data(a, p, (IntPtr)o.Length).ToInt64(); if (k == 0) return; if (k < 0) { if (k == Retry) continue; throw new LaException(Err(a)); } take(o, (int)k); } }
            finally { archive_read_free(a); pin.Free(); }
        }

        [UnmanagedFunctionPointer(C)] delegate IntPtr WriteCb(IntPtr a, IntPtr data, IntPtr buf, IntPtr n);
        [DllImport(L, CallingConvention = C)] static extern int archive_write_set_bytes_in_last_block(IntPtr a, int n);
        [DllImport(L, CallingConvention = C)] static extern int archive_write_open(IntPtr a, IntPtr data, OpenCb open, WriteCb write, OpenCb close);
        /// <summary>tar.* 만들기 (7z 는 Seven.cs). squeeze = 압축을 여러 코어로 직접 할 때</summary>
        public static void Write(string file, List<Zip.Item> items, string filter, string options, OpResult res, Action<long, string> step, CancellationToken ct, Func<Stream, Line> squeeze = null)
        {
            var a = archive_write_new(); var buf = new byte[1 << 20]; bool done = false; var outS = new FileStream(Disk.L(file), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20); var line = squeeze?.Invoke(outS); Stream to = line ?? (Stream)outS; Exception fail = null; byte[] wb = new byte[1 << 16];
            // 쓰기를 직접 맡음: 디스크가 가득 찬 것을 정확히 알고, 취소해도 파일이 열린 채 남지 않게
            WriteCb put = (x, d, p, n) => { try { long left = n.ToInt64(); var s = (byte*)p; while (left > 0) { int k = (int)Math.Min(left, wb.Length); Marshal.Copy((IntPtr)s, wb, 0, k); to.Write(wb, 0, k); s += k; left -= k; } return n; } catch (Exception ex) { fail = ex; return (IntPtr)(-30); } };
            try
            {
                CheckW(a, archive_write_set_format_pax_restricted(a)); if (filter != null) CheckW(a, archive_write_add_filter_by_name(a, filter)); if (!string.IsNullOrEmpty(options)) CheckW(a, archive_write_set_options(a, options)); archive_write_set_bytes_in_last_block(a, 1); CheckW(a, archive_write_open(a, IntPtr.Zero, null, put, null));
                void Head(Zip.Item it, long size)
                {
                    var e = archive_entry_new();
                    try
                    {
                        archive_entry_copy_pathname_w(e, it.Name); bool ro = (it.Attr & FileAttributes.ReadOnly) != 0 && !it.Dir; archive_entry_set_mode(e, (ushort)(it.Dir ? 0x41ED : ro ? 0x8124 : 0x81A4)); long t = it.Time.ToUniversalTime().Ticks - new DateTime(1970, 1, 1).Ticks, sec = (long)Math.Floor(t / 1e7); archive_entry_set_mtime(e, sec, (int)((t - sec * 10000000) * 100));
                        var fl = new[] { ro ? "rdonly" : null, (it.Attr & FileAttributes.Hidden) != 0 ? "hidden" : null, (it.Attr & FileAttributes.System) != 0 ? "system" : null }.Where(x => x != null).ToArray(); if (fl.Length > 0) archive_entry_copy_fflags_text(e, string.Join(",", fl));
                        archive_entry_set_size(e, size); int r = archive_write_header(a, e); if (r < 0) throw new IOException(Disk.S(it.Full) + ": " + Err(a));
                    }
                    finally { archive_entry_free(e); }
                }
                void Data(byte[] b, int n) { fixed (byte* p = b) { int at = 0; while (at < n) { long k = archive_write_data(a, p + at, (IntPtr)(n - at)).ToInt64(); if (k <= 0) throw new IOException(Err(a)); at += (int)k; } } }
                foreach (var it in items)
                {
                    ct.ThrowIfCancellationRequested(); if (it.Dir) { Head(it, 0); continue; } FileStream f = null;
                    try
                    {
                        f = Zip.Open(it); long planned = it.Size, size = f.Length, left = size; int n;
                        if (size <= 16 << 20)   // 작은 파일은 다 읽은 뒤에 적음: 읽다가 실패하면 이 파일만 빠지고, 크기도 정확함
                        {
                            var all = new MemoryStream((int)size); while ((n = Zip.Get(f, buf, buf.Length)) > 0 && all.Length < 64 << 20) all.Write(buf, 0, n); if (n > 0) { all = null; f.Position = 0; }
                            if (all != null) { Head(it, all.Length); if (all.Length > 0) Data(all.GetBuffer(), (int)all.Length); step(all.Length, it.Name); Zip.Took(it, all.Length, planned, res); continue; }
                        }
                        Head(it, size); string cut = null;
                        while (left > 0)
                        {
                            ct.ThrowIfCancellationRequested(); n = 0; if (cut == null) try { n = Zip.Get(f, buf, (int)Math.Min(buf.Length, left)); if (n == 0) cut = NowKit.I18n.T("압축하는 동안 파일이 줄어들었습니다"); } catch (IOException ex) { cut = ex.Message; }
                            if (cut != null) { Array.Clear(buf, 0, buf.Length); n = (int)Math.Min(buf.Length, left); }   // 크기를 이미 적었으므로 0 으로 채우고, 오류로 알림
                            Data(buf, n); left -= n; step(n, it.Name);
                        }
                        if (cut != null) lock (res) { res.Files++; res.Errors.Add(Disk.S(it.Full) + ": " + cut + NowKit.I18n.T(" — 압축 파일 안의 이 파일은 온전하지 않습니다")); } else Zip.Took(it, size, planned, res);
                    }
                    catch (Exception ex) when (ex is IOException && ex.InnerException != null && Zip.IsSource(ex)) { res.Errors.Add(Disk.S(it.Full) + ": " + ex.Message); res.Skipped++; }
                    finally { f?.Dispose(); }
                }
                CheckW(a, archive_write_close(a)); line?.Finish(); outS.Flush(true); done = true;
            }
            catch (IOException) when (fail != null) { if (fail is OperationCanceledException) throw fail; throw new IOException(Disk.Full(fail) ? NowKit.I18n.T("디스크가 가득 차 압축을 멈췄습니다. 만들던 파일은 지웠습니다.") : fail.Message, fail); }
            finally { if (!done) archive_write_fail(a); archive_write_free(a); GC.KeepAlive(put); line?.Dispose(); try { outS.Dispose(); } catch (IOException) { } }
        }
    }
}
