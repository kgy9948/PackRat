// 압축 파일을 여는 한 곳: 나뉜 파일(.001 · .z01 · .part1.rar · .r00)은 이어 붙인 것처럼, 메모리에 든 것(압축 파일 안의 압축 파일)은 파일인 것처럼 읽음. 없는 조각의 이름도 여기서
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZipNow
{
    /// <summary>나뉜 압축 파일 한 벌. Missing = 있어야 하는데 없는 조각의 이름 (Open = 그 뒤로 더 있을 수도 있음)</summary>
    public sealed class PartSet { public string First; public List<string> Files = new List<string>(), Missing = new List<string>(); public bool Split, Open; public string Kind = ""; }

    public static class Parts
    {
        const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex Rar = new Regex(@"^(.+\.part)(\d{1,5})(\.rar)$", I), Num = new Regex(@"^(.+)\.(\d{3,4})$", I), Old = new Regex(@"^(.+)\.r(\d\d)$", I), Zed = new Regex(@"^(.+)\.z(\d\d+)$", I);

        // ── 메모리에 든 파일 ──
        static readonly ConcurrentDictionary<string, ArraySegment<byte>> Held = new ConcurrentDictionary<string, ArraySegment<byte>>(StringComparer.Ordinal); static readonly string Room = Path.Combine(Path.GetFullPath(Path.GetTempPath()), "packrat-in-memory"); static int _n;
        /// <summary>디스크에 쓰지 않고 압축 파일처럼 열 수 있게. 돌려준 경로로 열고, 끝나면 Drop</summary>
        internal static string Hold(byte[] b, int n, string name) { name = Regex.Replace(name.Substring(name.LastIndexOf('/') + 1), "[<>:\"|?*\\\\\\x00-\\x1f]", "_"); if (name.Length > 120) name = name.Substring(name.Length - 120); string p = Path.Combine(Room, System.Threading.Interlocked.Increment(ref _n).ToString(), name); Held[p] = new ArraySegment<byte>(b, 0, n); return p; }
        internal static void Drop(string p) => Held.TryRemove(p, out _);
        internal static bool InMemory(string p, out ArraySegment<byte> b) { b = default; return Held.Count > 0 && Held.TryGetValue(p, out b); }

        // ── 나뉜 파일 ──
        /// <summary>이 파일이 속한 한 벌 (나뉘지 않았으면 자기 하나). deep = 몇 조각이어야 하는지 머리 · 꼬리의 기록까지 봄</summary>
        public static PartSet Of(string path, bool deep = false)
        {
            var one = new PartSet { First = path, Files = { path } }; if (InMemory(path, out _)) return one; string full = Path.GetFullPath(path), dir = Path.GetDirectoryName(full), n = Path.GetFileName(full); Match m; if (dir == null) return one;
            if ((m = Rar.Match(n)).Success) return Run(dir, "rar", Seen(dir, m.Groups[1].Value, Rar), 1, int.Parse(m.Groups[2].Value), i => m.Groups[1].Value + i.ToString(new string('0', m.Groups[2].Length)) + m.Groups[3].Value, deep);
            if ((m = Num.Match(n)).Success && m.Groups[2].Value.Length <= 4) { string stem = m.Groups[1].Value; var seen = Seen(dir, stem, Num); if (seen.Count == 0 || seen.Max() > 2000) return one; var r = Run(dir, "001", seen, 1, int.Parse(m.Groups[2].Value), i => stem + "." + i.ToString(new string('0', m.Groups[2].Length)), deep); return r.Files.Count + r.Missing.Count > 1 || int.Parse(m.Groups[2].Value) == 1 ? r : one; }
            string bare = null; if ((m = Old.Match(n)).Success) bare = m.Groups[1].Value; else if (n.EndsWith(".rar", StringComparison.OrdinalIgnoreCase)) bare = n.Substring(0, n.Length - 4);
            if (bare != null) { var seen = Seen(dir, bare, Old); if (seen.Count == 0 && !(deep && More(full))) return one; string head = Named(dir, bare + ".rar"); var r = Run(dir, "rar", seen, 0, m.Success ? int.Parse(m.Groups[2].Value) : -1, i => bare + ".r" + i.ToString("00"), deep && seen.Count > 0); if (File.Exists(head)) r.Files.Insert(0, head); else r.Missing.Insert(0, Path.GetFileName(head)); if (seen.Count == 0) { r.Missing.Add(bare + ".r00"); r.Open = true; } r.First = head; return r; }
            bare = (m = Zed.Match(n)).Success ? m.Groups[1].Value : n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? n.Substring(0, n.Length - 4) : null; if (bare == null) return one;
            {
                string last = Named(dir, bare + ".zip"); var seen = Seen(dir, bare, Zed); int want = File.Exists(last) && (seen.Count > 0 || deep) ? Disks(last) : 0; if (seen.Count == 0 && want == 0 || want == 0 && File.Exists(last) && !m.Success) return one; var r = new PartSet { Split = true, Kind = "z01", First = last };
                int top = Math.Max(want, seen.Count > 0 ? seen.Max() : 0); for (int i = 1; i <= top && i < 2000; i++) { string f = Named(dir, bare + ".z" + i.ToString("00")); if (File.Exists(f)) r.Files.Add(f); else r.Missing.Add(Path.GetFileName(f)); } if (File.Exists(last)) r.Files.Add(last); else r.Missing.Add(Path.GetFileName(last)); return r;
            }
        }
        static string Named(string dir, string n) { string f = Path.Combine(dir, n); return f; }
        static List<int> Seen(string dir, string stem, Regex rx)
        {
            var l = new List<int>(); try { foreach (var f in Directory.EnumerateFiles(dir, stem.Replace('*', '?').Replace('[', '?') + "*")) { var m = rx.Match(Path.GetFileName(f)); if (m.Success && m.Groups[1].Value.Equals(stem, Zip.Cmp) && int.TryParse(m.Groups[2].Value, out int i)) l.Add(i); } } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { } return l;
        }
        static PartSet Run(string dir, string kind, List<int> seen, int from, int me, Func<int, string> name, bool deep)
        {
            var r = new PartSet { Kind = kind, Split = true }; int top = seen.Count > 0 ? Math.Min(seen.Max(), 5000) : me; for (int i = from; i <= top; i++) { string f = Path.Combine(dir, name(i)); if (File.Exists(f)) r.Files.Add(f); else r.Missing.Add(name(i)); } if (r.Files.Count == 0) r.Files.Add(Path.Combine(dir, name(Math.Max(from, me)))); r.First = Path.Combine(dir, name(from));
            if (!deep || r.Missing.Count > 0) return r; string tail = r.Files[r.Files.Count - 1];
            if (kind == "rar") { if (More(tail)) { r.Missing.Add(name(top + 1)); r.Open = true; } return r; }
            // .001: 7z 는 머리에 전체 크기가, ZIP 은 꼬리에 끝 표시가 있음
            try { long have = r.Files.Sum(f => new FileInfo(f).Length), each = new FileInfo(r.Files[0]).Length, want = SevenSize(r.Files[0]); if (want > have && each > 0) for (long k = (want - have + each - 1) / each; k > 0 && r.Missing.Count < 2000; k--) r.Missing.Add(name(++top)); else if (want == 0 && Head(r.Files[0], 4) is byte[] h && h[0] == 'P' && h[1] == 'K' && !HasEnd(r)) { r.Missing.Add(name(top + 1)); r.Open = true; } } catch (IOException) { } return r;
        }
        static byte[] Head(string f, int n) { var b = new byte[n]; using (var s = File.OpenRead(f)) { int at = 0, k; while (at < n && (k = s.Read(b, at, n - at)) > 0) at += k; } return b; }
        /// <summary>7z 의 머리에 적힌 전체 크기 (7z 가 아니면 0)</summary>
        internal static long SevenSize(string f) { try { var h = InMemory(f, out var m) ? m.Array.Take(Math.Min(32, m.Count)).ToArray() : Head(f, 32); if (h.Length < 32 || h[0] != 0x37 || h[1] != 0x7A || h[2] != 0xBC || h[3] != 0xAF) return 0; long off = BitConverter.ToInt64(h, 12), size = BitConverter.ToInt64(h, 20); return off < 0 || size < 0 || off > 1L << 50 || size > 1L << 40 || Crc32.Update(0, h, 12, 20) != BitConverter.ToUInt32(h, 8) ? 0 : 32 + off + size; } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return 0; } }
        static bool HasEnd(PartSet r) { using (var s = new Join(r.Files)) { int n = (int)Math.Min(s.Length, 65557); var b = new byte[n]; s.Position = s.Length - n; int at = 0, k; while (at < n && (k = s.Read(b, at, n - at)) > 0) at += k; for (int i = n - 22; i >= 0; i--) if (b[i] == 0x50 && b[i + 1] == 0x4B && b[i + 2] == 5 && b[i + 3] == 6) return true; return false; } }
        /// <summary>.zip 꼬리에 적힌 앞 조각(.z01 …)의 수</summary>
        static int Disks(string zip) { try { using (var s = File.OpenRead(zip)) { int n = (int)Math.Min(s.Length, 65557); var b = new byte[n]; s.Position = s.Length - n; int at = 0, k; while (at < n && (k = s.Read(b, at, n - at)) > 0) at += k; for (int i = n - 22; i >= 0; i--) if (b[i] == 0x50 && b[i + 1] == 0x4B && b[i + 2] == 5 && b[i + 3] == 6) { int d = BitConverter.ToUInt16(b, i + 4); return d == 0xFFFF || d > 2000 ? 0 : d; } } } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } return 0; }
        /// <summary>RAR 조각의 꼬리가 '다음 조각이 더 있음' 이라고 하는지</summary>
        static bool More(string rar)
        {
            try { using (var s = File.OpenRead(rar)) { if (s.Length < 64) return false; var h = new byte[8]; s.Read(h, 0, 8); if (h[0] != 'R' || h[1] != 'a' || h[2] != 'r' || h[3] != '!') return false; s.Position = s.Length - 32; var b = new byte[32]; int at = 0, k; while (at < 32 && (k = s.Read(b, at, 32 - at)) > 0) at += k; if (h[6] == 1) { for (int i = 31; i >= 7; i--) if (b[i - 3] == 3 && b[i - 2] == 5 && b[i - 1] == 4 && Crc32.Update(0, b, i - 3, 4) == BitConverter.ToUInt32(b, i - 7)) return (b[i] & 1) != 0; return false; } for (int i = 25; i >= 2; i--) if (b[i] == 0x7B && (b[i + 2] & 0x40) != 0 && b[i + 4] == 0) return (b[i + 1] & 1) != 0; return false; } }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        /// <summary>있는 조각 모두, 차례대로 (나뉘지 않았으면 자기 하나)</summary>
        public static List<string> All(string path) => Of(path).Files;
        /// <summary>.001 을 뗀 이름: 형식을 이름으로 알아볼 때 (a.tar.gz.001 → a.tar.gz)</summary>
        public static string Plain(string path) { var m = Num.Match(Path.GetFileName(path)); return m.Success && m.Groups[2].Value.TrimStart('0') == "1" ? path.Substring(0, path.Length - m.Groups[2].Length - 1) : path; }
        public static long Size(string path) => InMemory(path, out var b) ? b.Count : All(path).Sum(f => new FileInfo(Disk.L(f)).Length);
        public static DateTime Time(string path) => InMemory(path, out _) ? new DateTime(2000, 1, 1) : new FileInfo(path).LastWriteTimeUtc;
        public static bool Exists(string path) => InMemory(path, out _) || File.Exists(path);

        /// <summary>읽기: 메모리 · 여러 조각 · 보통 파일. starts = 조각마다 시작하는 자리 (.z01 꼴일 때만)</summary>
        internal static Stream Open(string path, out long[] starts, FileOptions o = FileOptions.None)
        {
            starts = null; if (InMemory(path, out var b)) return new MemoryStream(b.Array, b.Offset, b.Count, false); var s = Of(path); if (s.Files.Count < 2) return new FileStream(Disk.L(Path.GetFullPath(s.Files[0])), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, o); var j = new Join(s.Files, o); if (s.Kind == "z01") starts = j.Starts; return j;
        }
        internal static Stream Open(string path, FileOptions o = FileOptions.None) => Open(path, out _, o);

        /// <summary>여러 파일을 하나로 이어 읽음</summary>
        sealed class Join : Stream
        {
            readonly FileStream[] _f; public readonly long[] Starts; readonly long _len; long _at; int _i;
            public Join(List<string> files, FileOptions o = FileOptions.None) { _f = new FileStream[files.Count]; Starts = new long[files.Count]; try { for (int i = 0; i < _f.Length; i++) { _f[i] = new FileStream(Disk.L(files[i]), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, o); Starts[i] = _len; _len += _f[i].Length; } } catch { Dispose(); throw; } }
            public override int Read(byte[] b, int o, int c)
            {
                if (_at >= _len || c == 0) return 0; while (_i > 0 && _at < Starts[_i]) _i--; while (_i + 1 < _f.Length && _at >= Starts[_i + 1]) _i++; long local = _at - Starts[_i]; if (_f[_i].Position != local) _f[_i].Position = local; int n = _f[_i].Read(b, o, c); _at += n; return n;
            }
            public override long Seek(long v, SeekOrigin w) => Position = w == SeekOrigin.Begin ? v : w == SeekOrigin.Current ? _at + v : _len + v; public override long Position { get => _at; set => _at = Math.Max(0, value); } public override long Length => _len;
            public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => false; public override void Flush() { } public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
            protected override void Dispose(bool d) { if (d) foreach (var f in _f) f?.Dispose(); base.Dispose(d); }
        }
    }
}
