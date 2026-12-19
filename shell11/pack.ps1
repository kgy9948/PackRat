# ZipNow Windows 11 menu package: builds ZipNowShell.dll, makes ZipNowShell.msix (sparse, signed) into <out>.
#   powershell -ExecutionPolicy Bypass -File shell11\pack.ps1 -Version 1.6.0 -Out <stage folder>
#   Puts into <Out>: shell11-<ver>\ZipNowShell.dll, ZipNowShell.msix, ZipNowShell.cer
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot; $root = Split-Path $here
$sdk = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Directory | Where-Object Name -like '10.*' | Sort-Object Name | Select-Object -Last 1
$makeappx = Join-Path $sdk.FullName 'x64\makeappx.exe'; $signtool = Join-Path $sdk.FullName 'x64\signtool.exe'
cmd /c "`"$here\build.cmd`"" | Out-Null
if (-not (Test-Path "$here\out\ZipNowShell.dll")) { throw 'ZipNowShell.dll build failed' }
$dllDir = "shell11-$Version"
New-Item -ItemType Directory -Force "$Out\$dllDir" | Out-Null
Copy-Item "$here\out\ZipNowShell.dll" "$Out\$dllDir\ZipNowShell.dll" -Force
$pkg = Join-Path $env:TEMP ("zipnow-pkg-" + [guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Force $pkg | Out-Null
(Get-Content "$here\AppxManifest.template.xml" -Raw).Replace('{VER}', "$Version.0").Replace('{DLL}', "$dllDir\ZipNowShell.dll") | Set-Content "$pkg\AppxManifest.xml" -Encoding UTF8
Copy-Item "$here\logo.png" "$pkg\logo.png"
& $makeappx pack /d $pkg /p "$Out\ZipNowShell.msix" /nv /o | Out-Null
if ($LASTEXITCODE) { throw 'makeappx failed' }
$pw = Get-Content "$root\signing\win\password.txt" -Raw
& $signtool sign /q /fd SHA256 /f "$root\signing\win\zipnow-shell.pfx" /p $pw "$Out\ZipNowShell.msix"
if ($LASTEXITCODE) { throw 'signtool failed' }
Copy-Item "$here\ZipNowShell.cer" "$Out\ZipNowShell.cer" -Force
Remove-Item -Recurse -Force $pkg
"ok: $Out\ZipNowShell.msix ($dllDir)"
