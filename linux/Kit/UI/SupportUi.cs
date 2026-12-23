using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using NowKit.UI;

namespace NowKit
{
    public static partial class Support
    {
        /// <summary>버그 리포트: 적은 내용 + 가린 기록 ZIP → 폴더를 열고 메일 창</summary>
        public static async Task BugReport(Visual owner)
        {
            var what = new TInput(0, null, "", 3); var err = new TInput(0, null, "", 3); var when = new TInput(0, null, DateTime.Now.ToString("yyyy-MM-dd HH:mm")); string auto = AutoSummary();
            await Dialogs.Custom(owner, "버그 리포트", Tx("무엇을 하다가 어떤 문제가 생겼는지 적어 주세요. 기록은 개인정보(사용자 이름 · 경로 · 이메일 · 토큰)를 가려 ZIP 으로 만듭니다. 메일 창이 열리면 함께 열린 폴더의 ZIP 을 첨부해 주세요.", "Tell us what you were doing and what went wrong. Logs are zipped with personal data (user name, paths, emails, tokens) removed. When the mail window opens, attach the ZIP from the folder that opens with it."),
                new[] { Tx("ZIP 만들고 메일 쓰기", "Create ZIP and write email"), Tx("요약 복사", "Copy summary"), Tx("닫기", "Close") }, b =>
                {
                    void F(string l, Control c) => b.Body.Children.Add(L.Stack(L.Text(l, true), c)); F(Tx("무엇을 하고 있었나요", "What were you doing"), what); F(Tx("무엇이 잘못됐나요", "What went wrong"), err); F(Tx("언제", "When"), when); F(Tx("함께 넣는 정보", "Added automatically"), L.Text(auto, true)); b.FirstFocus = what;
                    b.CanCloseAsync = async r =>
                    {
                        string sum = Summary(what.Text, err.Text, when.Text, auto); if (r == 1) { await NowApp.Copy(sum); return false; } if (r != 0) return true;
                        try { string zip = MakeZip(sum); Kit.Log("버그 리포트 ZIP 만듦"); await NowApp.Copy(sum); Kit.Reveal(zip); Kit.Open(Mailto(sum)); return true; } catch (Exception ex) { b.Body.Children.Add(L.Color_(Tx("ZIP 을 만들지 못했습니다: ", "Could not create the ZIP: ") + ex.Message, T.Danger)); return false; }
                    };
                }, 600);
        }
    }
}
