param([switch]$Preview)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
$wpf  = Join-Path $fw 'WPF'

New-Item -ItemType Directory -Force "$here\bin", "$here\obj" | Out-Null
$level = if ($Preview) { 'asInvoker' } else { 'requireAdministrator' }
$manifest = "$here\obj\app.manifest"
(Get-Content "$here\app.manifest" -Raw).Replace('$LEVEL$', $level) | Set-Content -Encoding UTF8 $manifest
$out = if ($Preview) { "$here\bin\EmojisApple-preview.exe" } else { "$here\bin\EmojisApple.exe" }

$res = @("/resource:$here\src\Ui.xaml,EmojisApple.Ui.xaml")
foreach ($f in Get-ChildItem "$here\assets\fonts\*.ttf") { $res += "/resource:$($f.FullName),EmojisApple.$($f.Name)" }
$icon = @(); if (Test-Path "$here\assets\icon.ico") { $icon += "/win32icon:$here\assets\icon.ico" }

& $csc /nologo /target:winexe /optimize+ /codepage:65001 "/out:$out" "/win32manifest:$manifest" @icon @res `
    "/r:$wpf\PresentationFramework.dll" "/r:$wpf\PresentationCore.dll" "/r:$wpf\WindowsBase.dll" `
    "/r:$fw\System.Xaml.dll" "/r:System.dll" "/r:System.Core.dll" "/r:System.ServiceProcess.dll" `
    (Get-ChildItem "$here\src\*.cs" | ForEach-Object FullName)
if ($LASTEXITCODE -ne 0) { throw 'A compilação falhou.' }
Get-Item $out | Select-Object Name, @{n = 'KB'; e = { [math]::Round($_.Length / 1KB) } }
