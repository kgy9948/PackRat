// 푼 것을 디스크에 놓는 곳: 어떤 형식이든 여기를 거침 (Windows 판: ../src/Sink.cs, 규칙은 같음).
//  - 대상 폴더 밖으로 나가지 않음 (../ · 절대 경로 · 밖을 가리키는 심볼릭 링크)
//  - 옆에 다 쓰고 확인한 뒤에 제 이름으로 → 멈추거나 깨져 있어도 있던 파일은 그대로, 덜 풀린 파일이 제 이름으로 남지 않음
//  - 압축 파일 안에 같은 이름이 둘이면 (USB 처럼 대소문자를 가리지 않는 디스크에서는 대소문자만 다른 것도) 둘 다 남김   - 깨진 파일은 읽은 데까지 '(손상)' 을 붙여 따로 남김
//  - 권한 · 시간을 되살리고, root 로 풀면 주인도   - 심볼릭 링크는 맨 끝에 만듦 (압축 파일 속 링크를 통해 다른 곳에 쓰지 못하게)
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NowKit;

namespace ZipNow
{
    public sealed partial class ZEntry { public long Uid = -1, Gid = -1; }

    sealed class Sink
    {
        readonly string _dest, _real; readonly Conflict _conflict; public readonly OpResult Res; public readonly bool Test;
        readonly HashSet<string> _mine = new(StringComparer.Ordinal); readonly Dictionary<string, string> _low = new(StringComparer.OrdinalIgnoreCase);   // 이번에 맡은 자리 (_low 는 대소문자만 다른 것을 찾는 데)
        readonly ConcurrentDictionary<string, bool> _dirs = new(), _new = new(); readonly List<ZEntry> _links = new(), _folders = new();
        const int Small = 1 << 20;
        public Sink(string dest, Conflict conflict, OpResult res, bool test)
        {
            Res = res; Test = test; _conflict = conflict; if (test) return; _dest = Zip.NoSlash(Path.GetFullPath(dest)); if (_dest.Length == 0) _dest = "/"; if (!Directory.Exists(_dest)) { Directory.CreateDirectory(_dest); _new[_dest] = true; } _real = Real(_dest); _dirs[_dest] = true;
        }
        static string Real(string p) { try { return new DirectoryInfo(p).ResolveLinkTarget(true)?.FullName ?? p; } catch (IOException) { return p; } }
        public void Error(string name, string why) { lock (Res) { Res.Errors.Add(Look.Show(name) + ": " + I18n.T(why)); Res.Bad.Add(new(name, why)); } }
        void Note(string name, string text) { lock (Res) Res.Notes.Add(Look.Show(name) + ": " + text); }
        public void Skip() { lock (Res) Res.Skipped++; }

        /// <summary>풀 공간이 있는지 먼저 봄 (모자라면 하나도 쓰지 않고 그만둠)</summary>
        public void Room(IEnumerable<ZEntry> files)
        {
            if (Test) return; long need = files.Select(e => e.USize).Total(), free; try { free = new DriveInfo(_real).AvailableFreeSpace; } catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return; }
            if (need > free) throw new IOException(I18n.F("디스크에 남은 공간이 모자랍니다. {0} 이(가) 필요한데 {1} 남았습니다. 아무것도 풀지 않았습니다.", Kit.Size(need), Kit.Size(free)));
        }

        /// <summary>폴더를 만들고, 이 폴더에 써도 되는지 (이미 있는 링크가 푸는 폴더 밖을 가리키면 안 됨)</summary>
        bool Into(string dir) => _dirs.GetOrAdd(dir, d =>
        {
            if (!Into(Path.GetDirectoryName(d))) return false; var i = new DirectoryInfo(d);
            if (i.LinkTarget != null) { string t = Zip.NoSlash(Path.GetFullPath(i.ResolveLinkTarget(true)?.FullName ?? "/")) + "/"; return t.StartsWith(Zip.NoSlash(_real) + "/", StringComparison.Ordinal) || t.StartsWith(Zip.NoSlash(_dest) + "/", StringComparison.Ordinal); }
            if (!i.Exists) { Directory.CreateDirectory(d); _new[d] = true; } return true;
        });

        /// <summary>이 항목이 놓일 자리. 이번에 이미 쓴 이름이면 (2) 를 붙여 둘 다 남김. null = 놓지 않음 (까닭은 적어 둠)</summary>
        string Claim(ZEntry e, out bool replace)
        {
            replace = false; string p = Zip.SafeJoin(_dest, e.Name); if (p == null || !Into(Path.GetDirectoryName(p))) { Error(e.Name, "안전하지 않은 경로라 건너뜀"); Skip(); return null; }
            lock (_mine)
            {
                // 대소문자를 가리지 않는 디스크: 이름은 달라도 앞서 맡은 자리와 같은 파일이면 우리 것 (아직 쓰는 중이면 Put 이 알아챔)
                bool near = _low.TryGetValue(p, out var twin); var old = _new.ContainsKey(Path.GetDirectoryName(p)) && !near ? null : Nix.Stat(p); bool ours = !_mine.Add(p) || near && old is { } o && Nix.Stat(twin) is { } t && t.Ino == o.Ino && t.Dev == o.Dev; _low.TryAdd(p, p);
                if (ours) { p = Free(p); Note(e.Name, I18n.F("같은 이름이 이미 있어 '{0}' (으)로 풀었습니다", Path.GetFileName(p))); return p; }
                if (old == null) return p; if (old.Value.IsDir) { Error(e.Name, "같은 이름의 폴더가 있어 건너뜀"); Skip(); return null; }
                if (_conflict == Conflict.Skip) { Skip(); return null; } if (_conflict == Conflict.Rename) p = Free(p); else replace = true; return p;
            }
        }
        string Free(string path)
        {
            string dir = Path.GetDirectoryName(path), name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path); if (name.Length == 0) { name = ext; ext = ""; }   // .bashrc
            lock (_mine) for (int i = 2; ; i++) { var p = Path.Combine(dir, name + " (" + i + ")" + ext); if (!_low.ContainsKey(p) && Nix.Stat(p) == null) { _mine.Add(p); _low.TryAdd(p, p); return p; } }
        }
        static string Temp(string p) => Path.Combine(Path.GetDirectoryName(p), ".zipnow-" + Guid.NewGuid().ToString("N").Substring(0, 12));
        /// <summary>임시 파일을 제 이름으로. 그 사이 (대소문자를 가리지 않는 디스크에서) 같은 자리가 찼으면 (2) 로</summary>
        string Put(ZEntry e, string tmp, string p, bool replace)
        {
            if (replace) { Nix.Rename(tmp, p); return p; } if (Nix.RenameNew(tmp, p)) return p; do p = Free(p); while (!Nix.RenameNew(tmp, p)); Note(e.Name, I18n.F("같은 이름이 이미 있어 '{0}' (으)로 풀었습니다", Path.GetFileName(p))); return p;
        }

        /// <summary>파일 하나를 놓음. copy(쓸 곳) → 쓴 바이트 (크기 · CRC 까지 확인하고, 틀리면 예외). 놓았으면 true</summary>
        public bool File_(ZEntry e, Func<Stream, long> copy)
        {
            e.Out = null; if (Test) { long k = copy(Stream.Null); lock (Res) { Res.Files++; Res.Bytes += k; } return true; }
            string p = Claim(e, out bool replace); if (p == null) return false; string tmp = Temp(p); MemoryStream mem = null;
            try
            {
                long n; if (e.USize is >= 0 and < Small && !e.Cut && !e.NoSize) { mem = new MemoryStream((int)e.USize); n = copy(mem); using var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1); f.Write(mem.GetBuffer(), 0, (int)mem.Length); Stamp(f, e); }
                else using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16)) { n = copy(f); f.Flush(); Stamp(f, e); }
                p = Put(e, tmp, p, replace); lock (Res) { Res.Files++; Res.Bytes += n; } e.Out = p; return true;
            }
            catch (Exception ex) when (ex is InvalidDataException or LaException or EndOfStreamException) { Save(e, p, tmp, mem, ex, replace); return false; }
            finally { try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        static void Stamp(FileStream f, ZEntry e)
        {
            if (e.Uid >= 0 && Kit.IsAdmin) Nix.Chown(f.Name, e.Uid, e.Gid);
            if ((e.Mode & 0x1FF) != 0) try { Nix.Chmod(f.SafeFileHandle, e.Mode); } catch (IOException) { } catch (UnauthorizedAccessException) { }   // FAT · NTFS 등은 권한이 없음
            if (e.Time != default) try { File.SetLastWriteTime(f.SafeFileHandle, e.Time); } catch (IOException) { } catch (ArgumentOutOfRangeException) { } catch (UnauthorizedAccessException) { }
        }

        /// <summary>깨진 파일: 읽은 데까지 '이름 (손상).확장자' 로 남기고 오류로 적음. 있던 파일은 건드리지 않음</summary>
        void Save(ZEntry e, string p, string tmp, MemoryStream mem, Exception ex, bool had)
        {
            string say = I18n.T(Managed.Say(ex)); bool pw = ex.Message == Zip.Wrong;
            try
            {
                long n = pw ? 0 : mem?.Length ?? new FileInfo(tmp).Length;
                if (n > 0)
                {
                    if (mem != null) File.WriteAllBytes(tmp, mem.ToArray()); string q = Path.Combine(Path.GetDirectoryName(p), Path.GetFileNameWithoutExtension(p) + " " + I18n.T("(손상)") + Path.GetExtension(p)); lock (_mine) if (!_mine.Add(q) || Nix.Stat(q) != null) q = Free(q);
                    q = Put(e, tmp, q, false); say += " — " + I18n.F("읽은 데까지 '{0}' (으)로 남겼습니다", Path.GetFileName(q)); lock (Res) Res.Hurt.Add(q);
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (had && !pw) say += " · " + I18n.T("있던 파일은 그대로 두었습니다"); lock (Res) { Res.Errors.Add(Look.Show(e.Name) + ": " + say); Res.Bad.Add(new(e.Name, ex.Message)); }
        }

        /// <summary>폴더 · 링크 (파일이 아닌 것). 링크와 폴더의 권한 · 시간은 Finish 에서</summary>
        public void Dir(ZEntry e) { if (Test) return; string p = Zip.SafeJoin(_dest, e.Name); if (p == null) return; try { if (Nix.Stat(p, true) is { IsDir: false } || !Into(p)) { Error(e.Name, Nix.Stat(p, true) is { IsDir: false } ? "같은 이름의 파일이 있어 폴더를 만들지 못했습니다" : "안전하지 않은 경로라 건너뜀"); return; } } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error(e.Name, Nix.Say(ex)); return; } lock (_folders) _folders.Add(e); }
        public void Link(ZEntry e) { e.Out = null; if (Test) { lock (Res) Res.Files++; return; } lock (_links) _links.Add(e); }

        public void Finish()
        {
            if (Test) return; var outs = new List<string>();
            foreach (var e in _links.OrderBy(x => !x.Hard))   // 하드 링크(내용이 있는 것)부터
                try
                {
                    string from = null; if (e.Hard) { from = Zip.SafeJoin(_dest, e.Link); if (from == null || !Into(Path.GetDirectoryName(from)) || Nix.Stat(from) is not { IsReg: true }) { Error(e.Name, I18n.F("가리키는 파일이 없습니다: {0}", e.Link)); continue; } }
                    string p = Claim(e, out bool replace); if (p == null || p == from) continue; string tmp = Temp(p);
                    if (e.Hard) { if (!Nix.HardLink(from, tmp)) File.Copy(from, tmp); } else { File.CreateSymbolicLink(tmp, e.Link); if (e.Uid >= 0 && Kit.IsAdmin) Nix.Chown(tmp, e.Uid, e.Gid); string to = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(p), e.Link)); if (!(to + "/").StartsWith(Zip.NoSlash(_dest) + "/", StringComparison.Ordinal)) outs.Add(e.Path + " → " + e.Link); }
                    if (!e.Hard && e.Time != default) Nix.LinkTime(tmp, e.Time); try { p = Put(e, tmp, p, replace); } finally { try { if (Nix.Stat(tmp) != null) File.Delete(tmp); } catch (IOException) { } } e.Out = p; lock (Res) Res.Files++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error(e.Name, Nix.Say(ex)); }
            if (outs.Count > 0) lock (Res) Res.Notes.Add(I18n.F("링크 {0}개는 푼 폴더 밖을 가리킵니다 (그대로 만들었습니다): {1}", outs.Count, string.Join(", ", outs.Take(3)) + (outs.Count > 3 ? " …" : "")));
            foreach (var e in _folders.OrderByDescending(x => x.Name.Length))
            {
                string p = Zip.SafeJoin(_dest, e.Name); if (p == null || !_new.ContainsKey(p)) continue;   // 이미 있던 폴더는 그대로
                try { if (e.Uid >= 0 && Kit.IsAdmin) Nix.Chown(p, e.Uid, e.Gid); if ((e.Mode & 0x1FF) != 0) Nix.Chmod(p, e.Mode | 0x1C0); if (e.Time != default) Directory.SetLastWriteTime(p, e.Time); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException) { }
            }
        }
    }
}
