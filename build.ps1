# Compila o Meu Cooler com o compilador C# que já vem no Windows (.NET Framework 4).
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$out = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force $out | Out-Null

& $csc /nologo /target:winexe "/out:$out\MeuCooler.exe" `
    "/win32manifest:$PSScriptRoot\src\app.manifest" "/win32icon:$PSScriptRoot\assets\icon.ico" `
    /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll /r:System.Core.dll `
    "$PSScriptRoot\src\MeuCooler.cs"

if ($LASTEXITCODE -ne 0) { throw "Falha na compilação ($LASTEXITCODE)." }
Write-Host "Pronto: $out\MeuCooler.exe"
