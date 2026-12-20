#Requires -RunAsAdministrator
# Instala em Arquivos de Programas e cria o atalho no menu Iniciar.
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'build.ps1')

$dir = Join-Path $env:ProgramFiles 'MeuCooler'
$exe = Join-Path $dir 'MeuCooler.exe'
Get-Process MeuCooler -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'bin\MeuCooler.exe') -Destination $exe -Force

$lnk = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Meu Cooler.lnk'))
$lnk.TargetPath = $exe
$lnk.Save()

Start-Process $exe
Write-Host 'Meu Cooler instalado.'
