# Compila o Prime Câmeras com o compilador C# que já vem no Windows. Resultado em dist\: o programa e o instalador
# Uso: powershell -ExecutionPolicy Bypass -File build.ps1 [-Simula]
# -Simula gera build\PrimeCamerasTeste.exe, que troca os gravadores por um arquivo .dav (variável PRIMECAMERAS_SIMULA).
param([switch]$Simula)
$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot 'build'
$dist = Join-Path $PSScriptRoot 'dist'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
New-Item -ItemType Directory -Force $build, $dist | Out-Null
if (-not (Test-Path "$build\icon.ico")) { & (Join-Path $PSScriptRoot 'make-icon.ps1') -OutDir $build }
$exe = if ($Simula) { "$build\PrimeCamerasTeste.exe" } else { "$dist\PrimeCameras.exe" }
$opts = @('/nologo', '/optimize+', '/target:winexe', '/platform:x64', '/codepage:65001', '/utf8output', "/out:$exe",
    "/win32icon:$build\icon.ico", "/win32manifest:$PSScriptRoot\src\app.manifest", '/r:System.Security.dll', '/r:System.Web.Extensions.dll', '/r:System.Data.dll', '/r:System.IO.Compression.dll', '/r:System.Xml.Linq.dll')
# Motor de IA do próprio Windows, para o reconhecimento
$meta = "$env:WINDIR\System32\WinMetadata"; $net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$opts += "/r:$meta\Windows.AI.winmd", "/r:$meta\Windows.Foundation.winmd", "/r:$meta\Windows.Storage.winmd", "/r:$net\System.Runtime.dll", "/r:$net\System.Runtime.WindowsRuntime.dll", "/r:$net\System.Runtime.InteropServices.WindowsRuntime.dll"
$opts += "/resource:$PSScriptRoot\modelos\detector.onnx,detector.onnx", "/resource:$PSScriptRoot\modelos\pessoa.onnx,pessoa.onnx", "/resource:$PSScriptRoot\modelos\licencas.txt,licencas.txt"
if ($Simula) { $opts += '/define:SIMULA' }
& $csc @opts "$PSScriptRoot\src\*.cs"
if ($LASTEXITCODE) { throw 'Falha na compilação.' }
Write-Host "Pronto: $exe ($([math]::Round((Get-Item $exe).Length / 1KB)) KB)"
if ($Simula) { return }

$version = (Get-Item $exe).VersionInfo.FileVersion -replace '\.0$'
$setup = "$dist\Prime-Cameras-Setup-$version.exe"
& $csc /nologo /optimize+ /target:winexe /platform:anycpu /codepage:65001 /utf8output "/out:$setup" "/win32icon:$build\icon.ico" "/win32manifest:$PSScriptRoot\src\app.manifest" `
    "/resource:$exe,PrimeCameras.exe" "/resource:$build\icon.png,icon.png" "$PSScriptRoot\setup\Setup.cs" "$PSScriptRoot\src\AppInfo.cs"
if ($LASTEXITCODE) { throw 'Falha ao compilar o instalador.' }
Write-Host "Pronto: $setup ($([math]::Round((Get-Item $setup).Length / 1KB)) KB)"
