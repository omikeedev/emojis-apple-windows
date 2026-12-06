<# :
@echo off
set "EMOJI_BAT=%~f0"
fltmc >nul 2>&1 || goto :elevate
powershell -NoProfile -ExecutionPolicy Bypass -Command "iex ([IO.File]::ReadAllText($env:EMOJI_BAT, [Text.Encoding]::UTF8))"
exit /b
:elevate
powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath $env:EMOJI_BAT"
exit /b
#>
# Desfaz o "Instalar Emojis Apple.bat": volta o seguiemj.ttf original e tira as fontes do Firefox.

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$Host.UI.RawUI.WindowTitle = 'Restaurar emojis do Windows'

$work   = Join-Path $env:ProgramData 'EmojisApple'
$sys    = Join-Path $env:WINDIR 'Fonts\seguiemj.ttf'
$backup = Join-Path $work 'backup\seguiemj.ttf'

Add-Type -Namespace Win -Name Kernel -MemberDefinition '[DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] public static extern bool MoveFileEx(string a, string b, int f);'

try {
    Write-Host ''
    Write-Host '[1/2] Voltando os emojis originais do Windows...' -ForegroundColor Cyan
    if (Test-Path $backup) {
        takeown /f $sys /a | Out-Null
        icacls $sys /grant '*S-1-5-32-544:F' '*S-1-5-18:F' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Nao consegui liberar o arquivo de emojis do Windows.' }
        $staged = Join-Path $env:WINDIR 'Fonts\seguiemj_original_pending.ttf'
        Copy-Item $backup $staged -Force
        if (-not [Win.Kernel]::MoveFileEx($staged, $sys, 0x5)) { throw 'Nao consegui agendar a troca.' }
        $cache = Join-Path $env:WINDIR 'ServiceProfiles\LocalService\AppData\Local\FontCache'
        foreach ($f in @("$env:WINDIR\System32\FNTCACHE.DAT") + @(Get-ChildItem $cache -File -ErrorAction SilentlyContinue | ForEach-Object FullName)) {
            if (Test-Path $f) { [void][Win.Kernel]::MoveFileEx($f, $null, 0x4) }
        }
        Write-Host '  Feito. Volta ao normal quando o PC reiniciar.'
    } else {
        Write-Host '  Backup nao encontrado; pedindo pro Windows reparar a fonte original...'
        sfc /scanfile=$sys
    }

    Write-Host ''
    Write-Host '[2/2] Tirando os emojis da Apple do Firefox...' -ForegroundColor Cyan
    $roots = @($env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:LOCALAPPDATA, "$env:LOCALAPPDATA\Programs") |
        Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique
    foreach ($r in $roots) {
        Get-ChildItem $r -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            foreach ($n in 'AppleColorEmoji-Firefox.ttf', 'SegoeUIEmoji-Firefox.ttf') {
                $f = Join-Path $_.FullName "fonts\$n"
                if (Test-Path $f) {
                    try { Remove-Item $f -Force } catch { [void][Win.Kernel]::MoveFileEx($f, $null, 0x4) }
                    Write-Host "  Removido de $(Split-Path $f)"
                }
            }
        }
    }

    Write-Host ''
    Write-Host 'Pronto! Reinicie o PC pra voltar aos emojis do Windows.' -ForegroundColor Green
    if ((Read-Host 'Reiniciar agora? (S/N)') -match '^[sS]') { Restart-Computer -Force }
} catch {
    Write-Host ''
    Write-Host "ERRO: $($_.Exception.Message)" -ForegroundColor Red
    Read-Host 'Aperte Enter pra fechar' | Out-Null
}
