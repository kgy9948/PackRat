// 화면에서 돌리는 검사 하나 (Windows · 리눅스가 함께 씀): 시작 · 잠깐 멈춤 · 그만 · 고른 것만 다시
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NowKit;

namespace ZipNow
{
    /// <summary>돌고 있거나 끝난 검사 하나. 페이지를 다시 그려도 남아 있음</summary>
    sealed class CheckJob
    {
        public static CheckJob Now; public CheckState St = new CheckState(); public CheckOptions Opt = new CheckOptions(); public CancellationTokenSource Cts = new CancellationTokenSource(); public bool Running, Paused, Listing; public int Version; public readonly List<string> Inputs = new List<string>();
        public static CheckJob Start(IEnumerable<string> inputs, bool nested, bool gentle)
        {
            Now?.Cts.Cancel(); var j = Now = new CheckJob { Running = true, Listing = true }; j.Inputs.AddRange(inputs); j.Opt.Nested = nested; j.Opt.Gentle = gentle; Interlocked.Increment(ref Ops.Busy);
            Task.Run(() => { try { var rows = Check.Collect(j.Inputs, j.Cts.Token); j.St = new CheckState { Rows = rows }; j.Listing = false; j.Version++; Check.Run(j.St, j.Opt, r => j.Version++, j.Cts.Token); } catch (OperationCanceledException) { } catch (Exception ex) { Kit.Log("검사 실패: " + ex); } finally { j.Listing = j.Running = false; j.Version++; Interlocked.Decrement(ref Ops.Busy); } }); return j;
        }
        /// <summary>고른 줄만 다시 (암호를 넣었을 때 · 다시 받은 뒤)</summary>
        public void Again(List<CheckRow> rows)
        {
            if (Running || rows.Count == 0) return; Running = true; Cts = new CancellationTokenSource(); foreach (var r in rows) { var s = Parts.Of(r.Path, true); r.Files_ = s.Files; r.Missing = s.Missing; r.MissingOpen = s.Open; r.Why = ""; r.State = Health.Wait; r.Stash.Clear(); r.Finds = new List<Finding>(); } var all = St.Rows; var st = new CheckState { Rows = rows }; Interlocked.Increment(ref Ops.Busy); Part = st; Version++;
            Task.Run(() => { try { Check.Run(st, Opt, r => Version++, Cts.Token); } catch (Exception ex) { Kit.Log("검사 실패: " + ex); } finally { Running = false; Part = null; Version++; Interlocked.Decrement(ref Ops.Busy); } });
        }
        public CheckState Part;
        /// <summary>화면용 지어낸 결과 (DevShot)</summary>
        internal static void Demo()
        {
            CheckRow R(string n, string kind, Health s, long size, long files, string why = "") => new CheckRow { Path = @"D:\Backup\" + n, Kind = kind, State = s, Size = size, Files = files, Bytes = size * 2, Why = why, Seconds = .4, Files_ = { @"D:\Backup\" + n } };
            var bad = R("프로젝트 2026.zip", "ZIP", Health.Damaged, 412L << 20, 1204, I18n.F("{0}개 항목의 내용이 처음과 다릅니다", 2)); bad.Bad.Add(("프로젝트/docs/설계.pdf", "CRC 오류 (손상)", 18_204_113)); bad.Bad.Add(("프로젝트/assets/intro.mp4", "CRC 오류 (손상)", 96_530_227)); bad.BadCount = 2; var cut = R("영화 모음.7z", "7z", Health.Cut, 2L << 30, 0, I18n.F("전체 {0} 가운데 {1} 까지만 있습니다 (다운로드가 덜 끝남)", "3.10 GB", "2.00 GB")); var miss = R("게임.part1.rar", "–", Health.Missing, 700L << 20, 0, "조각이 빠졌습니다"); miss.Missing.Add("게임.part3.rar"); var sum = R("드라이버.zip", "ZIP", Health.Fine, 88L << 20, 214); sum.Sums.Add(new SumHit { File = sum.Path, From = "드라이버.zip.sha256", Kind = SumKind.Sha256, Same = true, Want = "9f2c", Got = "9f2c" }); var odd = R("영수증.zip", "ZIP", Health.Fine, 1200000, 2); odd.Finds.Add(new Finding { Level = 3, Id = "disguise", Text = "다른 종류로 보이게 꾸민 이름입니다. 열면 프로그램이 실행될 수 있습니다", Count = 1, Names = { "영수증/영수증.pdf.exe" } });
            var tar = R("server-logs.tar", "tar", Health.Shape, 512L << 20, 88); tar.Proof = "이 형식에는"; var rows = new List<CheckRow> { bad, cut, miss, R("급여명세.zip", "ZIP", Health.Password, 240000, 0, "암호가 있어야 내용을 확인할 수 있습니다"), R("자료실.zip", "", Health.NotArchive, 18000, 0, "웹 페이지가 압축 파일 이름으로 저장된 것입니다. 로그인이 풀렸거나 주소가 만료됐을 때 이렇게 됩니다"), sum, R("사진 2026.zip", "ZIP", Health.Fine, 3L << 30, 2210), tar, odd }; Now = new CheckJob { St = new CheckState { Rows = rows, Total = rows.Sum(r => r.Size) } }; Now.St.Held(-12.4); Now.St.Stop();
        }
        public void Pause(bool on) { Paused = on; Opt.Pause(on); Version++; } public void Stop() { Cts.Cancel(); Opt.Pause(false); Paused = false; }
    }
}
