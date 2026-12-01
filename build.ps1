$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
New-Item -ItemType Directory -Force release | Out-Null
& $compiler /nologo /codepage:65001 /target:winexe /win32manifest:src\app.manifest /platform:x64 /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:release\PeripheralBatteryTray.exe src\*.cs
if ($LASTEXITCODE) { throw 'Сборка завершилась ошибкой' }
Copy-Item vendor\* release -Force
