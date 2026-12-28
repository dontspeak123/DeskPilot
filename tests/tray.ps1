param([string]$Exe="$PSScriptRoot\..\build\candidate\DeskPilot.exe")
$ErrorActionPreference='Stop'
if(Get-Process -Name DeskPilot -ErrorAction SilentlyContinue){throw 'Exit the running DeskPilot instance before this smoke test.'}
if(Test-Path "$env:LOCALAPPDATA\DeskPilot-Manual-RC\settings.json"){throw 'Use a clean test account without existing settings.'}
$exe=(Resolve-Path -LiteralPath $Exe).Path
$app=Start-Process -FilePath $exe -WindowStyle Hidden -PassThru
try{
    Start-Sleep -Seconds 3
    for($i=0;$i -lt 2;$i++){
        $second=Start-Process -FilePath $exe -WindowStyle Hidden -PassThru
        if(!$second.WaitForExit(5000)){throw 'Singleton check failed'}
        Start-Sleep -Seconds 1
        $app.Refresh()
        if($app.HasExited -or $app.MainWindowTitle -ne 'DeskPilot · Manual RC'){throw 'Reveal failed'}
        if(!$app.CloseMainWindow()){throw 'WM_CLOSE failed'}
        Start-Sleep -Seconds 1
        $app.Refresh()
        if($app.HasExited -or $app.MainWindowHandle -ne 0){throw 'Tray check failed'}
        Write-Output 'PASS reveal and hide to tray'
    }
}finally{
    if(!$app.HasExited -and $app.Path -eq $exe){$app.Kill();[void]$app.WaitForExit(5000)}
}
