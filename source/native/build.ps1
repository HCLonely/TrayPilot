param([string]$OutputDirectory = "$PSScriptRoot/bin")
$ErrorActionPreference = 'Stop'
$vswhere = "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe"
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install Visual Studio C++ build tools and Windows SDK to build TrayPilot.Xaml.dll.' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$outputPath = (Resolve-Path -LiteralPath $OutputDirectory).Path
$sourcePath = Join-Path $PSScriptRoot 'TrayPilot.Xaml.cpp'

$msvcRoot = Join-Path $vs 'VC\Tools\MSVC'
$msvc = Get-ChildItem -LiteralPath $msvcRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'bin\Hostx64\x64\cl.exe') } |
    Sort-Object Name -Descending | Select-Object -First 1
if (!$msvc) { throw "No x64 MSVC toolset found under $msvcRoot" }

$sdkRoot = "${env:ProgramFiles(x86)}\Windows Kits\10"
if (!(Test-Path -LiteralPath $sdkRoot) -and $env:WindowsSdkDir) { $sdkRoot = $env:WindowsSdkDir }
$sdkIncludeRoot = Join-Path $sdkRoot 'Include'
$sdk = Get-ChildItem -LiteralPath $sdkIncludeRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'um\Windows.h') } |
    Sort-Object Name -Descending | Select-Object -First 1
if (!$sdk) { throw "No Windows SDK with windows.h found under $sdkIncludeRoot" }

$msvcBin = Join-Path $msvc.FullName 'bin\Hostx64\x64'
$include = @(
    (Join-Path $msvc.FullName 'include'),
    (Join-Path $sdk.FullName 'um'),
    (Join-Path $sdk.FullName 'winrt'),
    (Join-Path $sdk.FullName 'cppwinrt'),
    (Join-Path $sdk.FullName 'shared'),
    (Join-Path $sdk.FullName 'ucrt')
) -join ';'
$lib = @(
    (Join-Path $msvc.FullName 'lib\x64'),
    (Join-Path $sdkRoot "Lib\$($sdk.Name)\um\x64"),
    (Join-Path $sdkRoot "Lib\$($sdk.Name)\ucrt\x64")
) -join ';'

$commandFile = Join-Path $outputPath 'compile.cmd'
@"
@echo off
set "INCLUDE=$include"
set "LIB=$lib"
set "PATH=$msvcBin;%PATH%"
cl /nologo /std:c++20 /EHsc /O2 /MT /LD /DUNICODE /D_UNICODE "$sourcePath" /Fo"$outputPath\TrayPilot.Xaml.obj" /link /OUT:"$outputPath\TrayPilot.Xaml.dll" /IMPLIB:"$outputPath\TrayPilot.Xaml.lib" /EXPORT:DllGetClassObject,PRIVATE /EXPORT:DllCanUnloadNow,PRIVATE runtimeobject.lib windowsapp.lib ole32.lib oleaut32.lib user32.lib dbghelp.lib shcore.lib
"@ | Set-Content -LiteralPath $commandFile -Encoding ascii
& $env:ComSpec /d /c $commandFile
if ($LASTEXITCODE) { throw "Native build failed: $LASTEXITCODE" }
