// ZipNow · Windows 11 기본 오른쪽 클릭 메뉴 (IExplorerCommand). 앱 신원 패키지(sparse package)로 등록되어
// '더 많은 옵션 표시' 를 누르지 않아도 첫 메뉴에 ZipNow 가 나온다. 누르면 같은 폴더의 ZipNow.exe 에 명령을 넘길 뿐이다.
//   압축 파일:  ZipNow › 압축 해제 (여기에) · …후 삭제 · 파일 이름 폴더로 · …후 삭제 · 알아서 · …후 삭제 · 형식 바꾸기 › … · 검사 · ZipNow 로 열기
//   모든 파일 · 폴더:  ZipNow 로 압축
#include <windows.h>
#include <shobjidl_core.h>
#include <shlwapi.h>
#include <wrl/module.h>
#include <wrl/implements.h>
#include <wrl/client.h>
#include <string>
#include <vector>
#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "runtimeobject.lib")
using namespace Microsoft::WRL;

extern "C" IMAGE_DOS_HEADER __ImageBase;

static bool Ko() { return PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_KOREAN; }
static const wchar_t* L2(const wchar_t* ko, const wchar_t* en) { return Ko() ? ko : en; }

/// ZipNow.exe: 이 DLL 이 든 폴더(…\shell11-<버전>\)의 위 폴더
static std::wstring ExePath()
{
    wchar_t p[MAX_PATH * 2]{};
    GetModuleFileNameW(reinterpret_cast<HMODULE>(&__ImageBase), p, ARRAYSIZE(p));
    PathRemoveFileSpecW(p);   // shell11-x
    PathRemoveFileSpecW(p);   // 설치 폴더
    return std::wstring(p) + L"\\PackRat.exe";
}

static void Launch(const std::wstring& verb, IShellItemArray* items)
{
    std::vector<std::wstring> paths;
    DWORD n = 0;
    if (items && SUCCEEDED(items->GetCount(&n)))
        for (DWORD i = 0; i < n; i++)
        {
            ComPtr<IShellItem> it;
            if (FAILED(items->GetItemAt(i, &it))) continue;
            PWSTR s = nullptr;
            if (SUCCEEDED(it->GetDisplayName(SIGDN_FILESYSPATH, &s)) && s) { paths.emplace_back(s); CoTaskMemFree(s); }
        }
    if (paths.empty()) return;
    // 명령줄 길이 한도(32K) 를 넘으면 나눠서 — ZipNow 가 거의 동시에 뜬 프로세스들의 경로를 하나로 모은다
    std::wstring exe = ExePath(), head = L"\"" + exe + L"\" " + verb, cmd = head;
    auto run = [&](std::wstring& c)
    {
        STARTUPINFOW si{ sizeof(si) }; PROCESS_INFORMATION pi{};
        std::vector<wchar_t> buf(c.begin(), c.end()); buf.push_back(0);
        if (CreateProcessW(exe.c_str(), buf.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi)) { CloseHandle(pi.hThread); CloseHandle(pi.hProcess); }
    };
    for (auto& p : paths)
    {
        std::wstring add = L" \"" + p + L"\"";
        if (cmd.size() + add.size() > 30000 && cmd.size() > head.size()) { run(cmd); cmd = head; }
        cmd += add;
    }
    if (cmd.size() > head.size()) run(cmd);
}

class Cmd : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand, IObjectWithSite>
{
public:
    std::wstring Title, Verb;
    bool SepBefore = false;
    std::vector<ComPtr<IExplorerCommand>> Subs;
    ComPtr<IUnknown> Site;

    static ComPtr<Cmd> New(const wchar_t* title, const wchar_t* verb, bool sep = false)
    {
        auto c = Microsoft::WRL::Make<Cmd>(); c->Title = title; c->Verb = verb ? verb : L""; c->SepBefore = sep; return c;
    }

    IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* name) override { return SHStrDupW(Title.c_str(), name); }
    IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* icon) override { std::wstring s = ExePath() + L",0"; return SHStrDupW(s.c_str(), icon); }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* tip) override { *tip = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* g) override { *g = GUID_NULL; return S_OK; }
    IFACEMETHODIMP GetState(IShellItemArray*, BOOL, EXPCMDSTATE* s) override { *s = ECS_ENABLED; return S_OK; }
    IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override { if (!Verb.empty()) Launch(Verb, items); return S_OK; }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* f) override
    {
        *f = !Subs.empty() ? ECF_HASSUBCOMMANDS : SepBefore ? ECF_SEPARATORBEFORE : ECF_DEFAULT;
        return S_OK;
    }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** e) override;
    IFACEMETHODIMP SetSite(IUnknown* s) override { Site = s; return S_OK; }
    IFACEMETHODIMP GetSite(REFIID r, void** p) override { return Site ? Site.CopyTo(r, p) : E_FAIL; }
};

class Enum : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IEnumExplorerCommand>
{
public:
    std::vector<ComPtr<IExplorerCommand>> Items; ULONG Pos = 0;
    IFACEMETHODIMP Next(ULONG n, IExplorerCommand** out, ULONG* got) override
    {
        ULONG k = 0;
        for (; k < n && Pos < Items.size(); k++, Pos++) Items[Pos].CopyTo(&out[k]);
        if (got) *got = k;
        return k == n ? S_OK : S_FALSE;
    }
    IFACEMETHODIMP Skip(ULONG n) override { Pos = (ULONG)((Pos + n < Items.size()) ? Pos + n : Items.size()); return S_OK; }
    IFACEMETHODIMP Reset() override { Pos = 0; return S_OK; }
    IFACEMETHODIMP Clone(IEnumExplorerCommand** out) override { *out = nullptr; return E_NOTIMPL; }
};

IFACEMETHODIMP Cmd::EnumSubCommands(IEnumExplorerCommand** e)
{
    if (Subs.empty()) { *e = nullptr; return E_NOTIMPL; }
    auto en = Microsoft::WRL::Make<Enum>(); en->Items = Subs;
    return en.CopyTo(e);
}

static bool HasWinRar()
{
    wchar_t pf[MAX_PATH]{};
    for (auto var : { L"ProgramFiles", L"ProgramFiles(x86)" })
        if (GetEnvironmentVariableW(var, pf, MAX_PATH)) { std::wstring p = std::wstring(pf) + L"\\WinRAR\\Rar.exe"; if (PathFileExistsW(p.c_str())) return true; }
    return false;
}

/// 압축 파일 메뉴 (ZipNow ›)
class __declspec(uuid("70451b29-b140-452e-a853-f2c9bbd5470a")) Root : public Cmd
{
public:
    Root()
    {
        Title = L"PackRat";
        Subs.push_back(New(L2(L"압축 해제 (여기에)", L"Extract here"), L"--extract-here"));
        Subs.push_back(New(L2(L"압축 해제 후 삭제 (여기에)", L"Extract here, then delete"), L"--extract-here-del"));
        Subs.push_back(New(L2(L"파일 이름 폴더로 압축 해제", L"Extract to a folder named after the file"), L"--extract-folder", true));
        Subs.push_back(New(L2(L"파일 이름 폴더로 압축 해제 후 삭제", L"Extract to a named folder, then delete"), L"--extract-folder-del"));
        Subs.push_back(New(L2(L"알아서 압축 해제", L"Extract smartly"), L"--extract-smart", true));
        Subs.push_back(New(L2(L"알아서 압축 해제 후 삭제", L"Extract smartly, then delete"), L"--extract-smart-del"));
        auto conv = New(L2(L"형식 바꾸기", L"Convert to"), nullptr, true);
        const wchar_t* fmts[][2] = { { L"ZIP", L"zip" }, { L"7z", L"7z" }, { L"tar.zst", L"tar.zst" }, { L"tar.xz", L"tar.xz" }, { L"tar.gz", L"tar.gz" }, { L"tar.bz2", L"tar.bz2" }, { L"tar", L"tar" } };
        for (auto& f : fmts)
        {
            std::wstring t = Ko() ? std::wstring(f[0]) + L" 로" : L"To " + std::wstring(f[0]);
            conv->Subs.push_back(New(t.c_str(), (std::wstring(L"--convert-") + f[1]).c_str()));
        }
        if (HasWinRar()) conv->Subs.push_back(New(Ko() ? L"RAR (WinRAR) 로" : L"To RAR (WinRAR)", L"--convert-rar"));
        Subs.push_back(conv);
        Subs.push_back(New(L2(L"PackRat 으로 검사", L"Test with PackRat"), L"--test", true));
        Subs.push_back(New(L2(L"PackRat 으로 열기", L"Open with PackRat"), L"--open", true));
    }
};

/// 모든 파일 · 폴더 메뉴 (ZipNow 로 압축)
class __declspec(uuid("927ec991-6337-48a1-b5ca-ec97df8ba3e4")) Compress : public Cmd
{
public:
    Compress() { Title = L2(L"PackRat 으로 압축", L"Compress with PackRat"); Verb = L"--compress"; }
};

/// 폴더 메뉴 (안에 든 압축 파일 모두 검사)
class __declspec(uuid("5d0c5f0e-3f0b-4f5e-9a55-0f6f2a1c7e13")) TestFolder : public Cmd
{
public:
    TestFolder() { Title = L2(L"PackRat 으로 검사 (안의 압축 파일)", L"Test with PackRat (archives inside)"); Verb = L"--test"; }
};

CoCreatableClass(Root)
CoCreatableClass(TestFolder)
CoCreatableClass(Compress)

STDAPI DllGetActivationFactory(HSTRING id, IActivationFactory** f) { return Module<ModuleType::InProc>::GetModule().GetActivationFactory(id, f); }
STDAPI DllCanUnloadNow() { return Module<InProc>::GetModule().GetObjectCount() == 0 ? S_OK : S_FALSE; }
STDAPI DllGetClassObject(REFCLSID c, REFIID r, void** p) { return Module<InProc>::GetModule().GetClassObject(c, r, p); }
BOOL APIENTRY DllMain(HMODULE m, DWORD reason, LPVOID) { if (reason == DLL_PROCESS_ATTACH) DisableThreadLibraryCalls(m); return TRUE; }
