param([switch]$Test)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if(!(Test-Path $compiler)){throw '.NET Framework 4.x x64 compiler required'}
New-Item -ItemType Directory -Path build/candidate -Force | Out-Null
$files=(Get-ChildItem src/*.cs,third_party/WinMemoryCleaner/*.cs).FullName
$flags='/nologo','/resource:skills/deskpilot-import/SKILL.md,DeskPilot.Skill','/target:winexe','/platform:x64','/optimize+','/codepage:65001','/nowarn:1692','/r:System.Management.dll','/r:Microsoft.CSharp.dll','/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/win32manifest:src/app.manifest','/win32icon:src/DeskPilot.ico'
& $compiler @flags /out:build\candidate\DeskPilot.exe @files
if($LASTEXITCODE){throw 'Build failed'}
if($Test){
    $smoke=Start-Process -FilePath (Resolve-Path build\candidate\DeskPilot.exe).Path -ArgumentList '--smoke-test' -WindowStyle Hidden -PassThru -Wait
    if($smoke.ExitCode){throw ('Smoke failed: '+$smoke.ExitCode)}
    Write-Output 'PASS actual EXE blank-start smoke'
    & $compiler /nologo /platform:x64 /codepage:65001 /out:build\candidate\Tests.exe /r:build\candidate\DeskPilot.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll tests\Tests.cs tests\Candidate.cs
    if($LASTEXITCODE){throw 'Test compile failed'}
    & .\build\candidate\Tests.exe
    if($LASTEXITCODE){throw 'Tests failed'}
}
