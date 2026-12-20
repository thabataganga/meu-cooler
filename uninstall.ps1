#Requires -RunAsAdministrator
# Fecha o app e remove tudo o que o install.ps1 e a opção "Abrir no boot" criaram.
Get-Process MeuCooler -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1
if (Get-ScheduledTask -TaskName MeuCooler -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskName MeuCooler -Confirm:$false
}
Remove-Item -LiteralPath (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Meu Cooler.lnk') -ErrorAction SilentlyContinue
Remove-Item -LiteralPath (Join-Path $env:ProgramFiles 'MeuCooler') -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'Meu Cooler removido. Reinicie para o firmware voltar ao modo automático.'
