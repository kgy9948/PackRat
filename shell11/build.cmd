@echo off
rem ZipNowShell.dll (x64) for the Windows 11 context menu. Needs MSVC Build Tools.
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul
cd /d "%~dp0"
if not exist out mkdir out
cl /nologo /O2 /EHsc /MT /LD /std:c++17 /DUNICODE /D_UNICODE /utf-8 ZipNowShell.cpp /Fo:out\ /Fe:out\ZipNowShell.dll /link /DEF:ZipNowShell.def shlwapi.lib runtimeobject.lib ole32.lib shell32.lib user32.lib
