// 배포판에 들어 있는 libarchive(libarchive.so.13)를 직접 부름: 7z · rar · iso · cab · lzh · tar.* 읽기, 7z · tar.* 만들기.
// 없으면 Managed.cs (SharpCompress) 가 대신함.
using NowKit;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ZipNow
{
    sealed class LaException : IOException { public LaException(string m) : base(m) { } }

    static unsafe class La
    {
        const string L = "libarchive.so.13"; const int Eof = 1, Warn = -20, Failed = -25;
        [DllImport(L)] static extern int archive_version_number(); [DllImport(L)] static extern IntPtr archive_version_details();
        [DllImport(L)] static extern IntPtr archive_read_new(); [DllImport(L)] static extern int archive_read_support_filter_all(IntPtr a); [DllImport(L)] static extern int archive_read_support_format_all(IntPtr a); [DllImport(L)] static extern int archive_read_support_format_raw(IntPtr a);
        [DllImport(L)] static extern int archive_read_add_passphrase(IntPtr a, [MarshalAs(UnmanagedType.LPUTF8Str)] string p); [DllImport(L)] static extern int archive_read_open_filenames(IntPtr a, IntPtr* names, nint block); [DllImport(L)] static extern int archive_read_next_header(IntPtr a, out IntPtr e);
        [DllImport(L)] static extern nint archive_read_data(IntPtr a, byte* b, nint n); [DllImport(L)] static extern int archive_read_free(IntPtr a); [DllImport(L)] static extern int archive_filter_count(IntPtr a);
        [DllImport(L)] static extern int archive_read_open(IntPtr a, IntPtr data, IntPtr open, delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte**, nint> read, IntPtr close); [DllImport(L)] static extern void archive_set_error(IntPtr a, int no, byte* fmt);
        /// <summary>앱이 푼 줄기(GzIn)를 libarchive 에 넘겨 tar 로 읽힘: 이름 글자 · 링크는 libarchive 가, gzip 의 확인 값은 우리가</summary>
        sealed class Feed { public Stream S; public Exception Bad; public byte* Buf; public byte[] B = new byte[1 << 18]; }
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })] static nint More(IntPtr a, IntPtr data, byte** to)
        {
            var f = (Feed)GCHandle.FromIntPtr(data).Target; try { int n = f.S.Read(f.B, 0, f.B.Length); Marshal.Copy(f.B, 0, (IntPtr)f.Buf, n); *to = f.Buf; return n; } catch (Exception ex) { f.Bad = ex; return -1; }
        } [DllImport(L)] static extern long archive_entry_uid(IntPtr e); [DllImport(L)] static extern long archive_entry_gid(IntPtr e); [DllImport(L)] static extern IntPtr archive_error_string(IntPtr a); [DllImport(L)] static extern int archive_read_has_encrypted_entries(IntPtr a);
        [DllImport(L)] static extern IntPtr archive_entry_pathname(IntPtr e); [DllImport(L)] static extern long archive_entry_size(IntPtr e); [DllImport(L)] static extern int archive_entry_size_is_set(IntPtr e); [DllImport(L)] static extern long archive_entry_mtime(IntPtr e); [DllImport(L)] static extern int archive_entry_mtime_is_set(IntPtr e); [DllImport(L)] static extern uint archive_entry_mode(IntPtr e);
        [DllImport(L)] static extern IntPtr archive_entry_symlink(IntPtr e); [DllImport(L)] static extern IntPtr archive_entry_hardlink(IntPtr e); [DllImport(L)] static extern int archive_entry_is_encrypted(IntPtr e);
        [DllImport(L)] static extern IntPtr archive_write_new(); [DllImport(L)] static extern int archive_write_set_format_7zip(IntPtr a); [DllImport(L)] static extern int archive_write_set_format_pax_restricted(IntPtr a); [DllImport(L)] static extern int archive_write_add_filter_by_name(IntPtr a, [MarshalAs(UnmanagedType.LPUTF8Str)] string n);
        [DllImport(L)] static extern int archive_write_set_options(IntPtr a, [MarshalAs(UnmanagedType.LPUTF8Str)] string o); [DllImport(L)] static extern int archive_write_open_filename(IntPtr a, [MarshalAs(UnmanagedType.LPUTF8Str)] string f); [DllImport(L)] static extern int archive_write_header(IntPtr a, IntPtr e); [DllImport(L)] static extern nint archive_write_data(IntPtr a, byte* b, nint n); [DllImport(L)] static extern int archive_write_close(IntPtr a); [DllImport(L)] static extern int archive_write_free(IntPtr a);
        [DllImport(L)] static extern IntPtr archive_entry_new(); [DllImport(L)] static extern void archive_entry_free(IntPtr e); [DllImport(L)] static extern void archive_entry_set_pathname(IntPtr e, [MarshalAs(UnmanagedType.LPUTF8Str)] string n); [DllImport(L)] static extern void archive_entry_set_size(IntPtr e, long n); [DllImport(L)] static extern void archive_entry_set_mode(IntPtr e, uint m); [DllImport(L)] static extern void archive_entry_set_mtime(IntPtr e, long s, CLong ns);
        [DllImport(L)] static extern void archive_entry_set_symlink(IntPtr e, [MarshalAs(UnmanagedType.LPUTF8Str)] string n); [DllImport(L)] static extern void archive_entry_set_hardlink(IntPtr e, [MarshalAs(UnmanagedType.LPUTF8Str)] string n); [DllImport(L)] static extern void archive_entry_set_uid(IntPtr e, long n); [DllImport(L)] static extern void archive_entry_set_gid(IntPtr e, long n);

        static string _ver;
        /// <summary>"libarchive 3.7.2 zlib/1.3 liblzma/5.4.5 …" (없으면 "")</summary>
        public static string Version { get { if (_ver == null) try { _ver = Environment.GetEnvironmentVariable("ZIPNOW_ENGINE") != "managed" && archive_version_number() >= 3002000 ? Str(archive_version_details()) ?? "libarchive" : ""; } catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { _ver = ""; } return _ver; } }
        public static bool Ok => Version.Length > 0;

        // 이름 변환이 UTF-8 로 되게 이 스레드의 로캘만 잠깐 바꿈
        static readonly IntPtr Utf = new[] { "C.UTF-8", "C.utf8", "en_US.UTF-8", "ko_KR.UTF-8", "" }.Select(n => { try { return Nix.newlocale(1, n, IntPtr.Zero); } catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return IntPtr.Zero; } }).FirstOrDefault(p => p != IntPtr.Zero);
        readonly struct Loc : IDisposable { readonly IntPtr _old; public Loc() { _old = Utf == IntPtr.Zero ? IntPtr.Zero : Nix.uselocale(Utf); } public void Dispose() { if (_old != IntPtr.Zero) Nix.uselocale(_old); } }

        static byte[] Raw(IntPtr p) { if (p == IntPtr.Zero) return null; var b = (byte*)p; int n = 0; while (b[n] != 0) n++; return new ReadOnlySpan<byte>(b, n).ToArray(); }
        static string Str(IntPtr p) => Raw(p) is { } b ? Encoding.UTF8.GetString(b) : null;
        static string Err(IntPtr a) => Tar.Friendly(Str(archive_error_string(a)) ?? "");
        static void Check(IntPtr a, int r) { if (r < Warn) throw new LaException(Err(a)); }

        [DllImport(L)] static extern long archive_filter_bytes(IntPtr a, int n); [ThreadStatic] static Func<long> _at;
        /// <summary>이 스레드가 읽는 압축 파일의 어디까지 왔는지 (바이트)</summary>
        internal static long At => _at?.Invoke() ?? 0;

        /// <summary>압축 파일을 처음부터 끝까지 훑음. each(항목, 내용을 스트림에 쓰는 함수 → 쓴 바이트). 형식 이름이 없는 한 파일 압축(.xz 등)은 raw</summary>
        public static void Read(IList<string> parts, string password, bool raw, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct, Stream from = null)
        {
            using var loc = new Loc(); var a = archive_read_new(); var names = new IntPtr[parts.Count + 1]; var feed = from == null ? null : new Feed { S = from }; GCHandle pin = default;
            _at = () => from is GzIn g ? g.At : archive_filter_bytes(a, -1); try
            {
                archive_read_support_filter_all(a); if (raw) archive_read_support_format_raw(a); else archive_read_support_format_all(a); if (!string.IsNullOrEmpty(password)) archive_read_add_passphrase(a, password);
                for (int i = 0; i < parts.Count; i++) names[i] = Marshal.StringToCoTaskMemUTF8(parts[i]); if (feed != null) { feed.Buf = (byte*)NativeMemory.Alloc((nuint)feed.B.Length); pin = GCHandle.Alloc(feed); Check(a, archive_read_open(a, GCHandle.ToIntPtr(pin), IntPtr.Zero, &More, IntPtr.Zero)); } else fixed (IntPtr* p = names) Check(a, archive_read_open_filenames(a, p, 1 << 17)); var buf = new byte[1 << 20];
                while (true)
                {
                    ct.ThrowIfCancellationRequested(); int r = archive_read_next_header(a, out var e); if (r == Eof) break; Check(a, r); if (raw && archive_filter_count(a) <= 1) throw new LaException("지원하지 않는 형식이거나 손상된 압축 파일입니다"); uint m = archive_entry_mode(e); var link = Raw(archive_entry_symlink(e)); var hard = Raw(archive_entry_hardlink(e));
                    var z = new ZEntry { Name = Tar.Clean(raw ? null : Raw(archive_entry_pathname(e))), Mode = m, IsDir = (m & St.Fmt) == St.Dir, USize = archive_entry_size_is_set(e) != 0 ? Look.Sane(archive_entry_size(e)) : 0, CSize = -1, Encrypted = archive_entry_is_encrypted(e) != 0, Hard = hard != null, Link = hard != null ? Tar.Clean(hard) : link != null && (m & St.Fmt) == St.Lnk ? Tar.Text(link) : null, Uid = raw ? -1 : archive_entry_uid(e), Gid = raw ? -1 : archive_entry_gid(e), NoSize = !raw && archive_entry_size_is_set(e) == 0, Eng = 1 };
                    if (archive_entry_mtime_is_set(e) != 0) try { z.Time = DateTime.UnixEpoch.AddSeconds(archive_entry_mtime(e)).ToLocalTime(); } catch (ArgumentOutOfRangeException) { }
                    each(z, o => { long n = 0; while (true) { ct.ThrowIfCancellationRequested(); nint k; fixed (byte* b = buf) k = archive_read_data(a, b, buf.Length); if (k == 0) return n; if (k < 0) { if (k > Failed && k != Warn) continue; throw feed?.Bad != null ? new LaException(Managed.Say(feed.Bad)) : new LaException(Err(a)); } o.Write(buf, 0, (int)k); n += k; } });
                }
                if (feed != null) while (feed.S.Read(feed.B, 0, feed.B.Length) > 0) ct.ThrowIfCancellationRequested();   // tar 의 끝 뒤까지 읽어야 확인 값이 맞는지 앎
            }
            catch (Exception ex) when (feed?.Bad != null && ex is not OperationCanceledException) { throw new LaException(Managed.Say(feed.Bad)); }
            catch (Exception ex) when (feed != null && ex is InvalidDataException or EndOfStreamException) { throw new LaException(Managed.Say(ex)); }
            finally { _at = null; archive_read_free(a); if (pin.IsAllocated) pin.Free(); if (feed != null) NativeMemory.Free(feed.Buf); foreach (var p in names) Marshal.FreeCoTaskMem(p); }
        }

        // ── 메모리 안에서 한 덩이씩 (Line · Lzma2) ──
        [DllImport(L)] static extern int archive_write_set_format_raw(IntPtr a); [DllImport(L)] static extern int archive_write_fail(IntPtr a); [DllImport(L)] static extern int archive_write_open_memory(IntPtr a, byte* b, nint n, nint* used); [DllImport(L)] static extern int archive_read_open_memory(IntPtr a, byte* b, nint n); [DllImport(L)] static extern int archive_write_set_bytes_in_last_block(IntPtr a, int n);
        /// <summary>이름 없는 한 파일 압축으로 (filter: gzip · xz · bzip2 · zstd)</summary>
        internal static byte[] Encode(byte[] b, int n, string filter, string options, CancellationToken ct)
        {
            var o = new byte[(int)Math.Min(0x7FFFFFC7L, n + n / 50L + (1 << 17))]; nint used = 0; bool whole = false; var a = archive_write_new(); var e = archive_entry_new();
            try { fixed (byte* p = b, q = o) { Check(a, archive_write_set_format_raw(a)); Check(a, archive_write_add_filter_by_name(a, filter)); if (options != null) Check(a, archive_write_set_options(a, options)); archive_write_set_bytes_in_last_block(a, 1); Check(a, archive_write_open_memory(a, q, o.Length, &used)); archive_entry_set_pathname(e, "data"); archive_entry_set_mode(e, 0x81A4); Check(a, archive_write_header(a, e)); for (int at = 0; at < n;) { ct.ThrowIfCancellationRequested(); nint k = archive_write_data(a, p + at, Math.Min(1 << 18, n - at)); if (k <= 0) throw new LaException(Err(a)); at += (int)k; } Check(a, archive_write_close(a)); whole = true; } return o[..(int)used]; }
            finally { if (!whole) archive_write_fail(a); archive_entry_free(e); archive_write_free(a); }   // fail: 그만두면 남은 것을 마저 압축하지 않게
        }
        /// <summary>한 파일 압축을 풀어 take 에 차례로</summary>
        internal static void Decode(byte[] b, Action<byte[], int> take, CancellationToken ct)
        {
            var a = archive_read_new(); var pin = GCHandle.Alloc(b, GCHandleType.Pinned); try { archive_read_support_filter_all(a); archive_read_support_format_raw(a); Check(a, archive_read_open_memory(a, (byte*)pin.AddrOfPinnedObject(), b.Length)); Check(a, archive_read_next_header(a, out _)); var o = new byte[1 << 20]; while (true) { ct.ThrowIfCancellationRequested(); nint k; fixed (byte* p = o) k = archive_read_data(a, p, o.Length); if (k == 0) return; if (k < 0) { if (k > Failed && k != Warn) continue; throw new LaException(Err(a)); } take(o, (int)k); } }
            finally { archive_read_free(a); pin.Free(); }
        }

        /// <summary>tar.* 만들기 (7z 는 ../src/Seven.cs)</summary>
        public static void Write(string file, List<Zip.Src> items, string filter, string options, bool seven, OpResult res, Action<long, string> step, CancellationToken ct)
        {
            using var loc = new Loc(); var a = archive_write_new(); var seen = new Dictionary<(long, ulong), string>(); var buf = new byte[1 << 20];
            try
            {
                Check(a, seven ? archive_write_set_format_7zip(a) : archive_write_set_format_pax_restricted(a)); if (filter != null) Check(a, archive_write_add_filter_by_name(a, filter)); if (!string.IsNullOrEmpty(options)) Check(a, archive_write_set_options(a, options)); Check(a, archive_write_open_filename(a, file));
                foreach (var it in items)
                {
                    ct.ThrowIfCancellationRequested(); FileStream f = null; if (it.St.IsReg) try { f = new FileStream(it.Full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { res.Errors.Add(it.Full + ": " + Nix.Say(ex)); res.Skipped++; continue; }
                    using (f)
                    {
                        long size = f?.Length ?? 0; var e = archive_entry_new();
                        try
                        {
                            archive_entry_set_pathname(e, it.Rel); archive_entry_set_mode(e, it.St.Mode); archive_entry_set_mtime(e, new DateTimeOffset(it.St.Time).ToUnixTimeSeconds(), new CLong((nint)(it.St.Time.Ticks % TimeSpan.TicksPerSecond * 100))); if (NowKit.Kit.IsAdmin) { archive_entry_set_uid(e, it.St.Uid); archive_entry_set_gid(e, it.St.Gid); }   // 내 계정 이름 · 번호는 넣지 않음 (백업하는 root 만)
                            if (it.Link != null) archive_entry_set_symlink(e, it.Link); else if (!seven && it.St.IsReg && it.St.Links > 1 && it.St.Ino != 0) { if (seen.TryGetValue((it.St.Dev, it.St.Ino), out var first)) { archive_entry_set_hardlink(e, first); size = 0; } else seen[(it.St.Dev, it.St.Ino)] = it.Rel; }
                            archive_entry_set_size(e, size); Check(a, archive_write_header(a, e));
                        }
                        finally { archive_entry_free(e); }
                        long left = size; while (left > 0) { ct.ThrowIfCancellationRequested(); int n = f.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (n == 0) { Array.Clear(buf); n = (int)Math.Min(buf.Length, left); res.Errors.Add(it.Full + ": 압축하는 동안 파일이 줄어들었습니다"); } fixed (byte* b = buf) if (archive_write_data(a, b, n) < 0) throw new LaException(Err(a)); left -= n; step(n, it.Rel); }
                        if (!it.St.IsDir) { res.Files++; res.Bytes += size; }
                    }
                }
                Check(a, archive_write_close(a));
            }
            finally { archive_write_free(a); }
        }
    }
}
