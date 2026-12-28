$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if (!(Test-Path build/candidate/DeskPilot.exe)) {throw 'Run build.ps1 -Test first'}
$dist=New-Item -ItemType Directory -Path dist/manual-rc3 -Force
$tmp=New-Item -ItemType Directory -Path ("build/stage-"+[guid]::NewGuid().ToString('N'))
$source=New-Item -ItemType Directory -Path "$tmp/source"
$names=@('README.md','THIRD_PARTY.md','LICENSE','RELEASING.md','build.ps1','package.ps1','.gitignore','.clang-format','.github/workflows/windows.yml','docs/game.png','docs/apps.png','docs/DeskPilot-mark.svg','docs/DeskPilot-mark.png','docs/MANUAL-EDITION.md','src/Main.cs','src/Engine.cs','src/Discovery.cs','src/app.manifest','src/DeskPilot.ico','src/Groups.cs','src/Bridge.cs','skills/deskpilot-import/SKILL.md','src/Catalog.cs','src/Editor.cs','src/Safety.cs','docs/AUDIT.md','samples/Make-Sample.ps1','tests/Candidate.cs','tests/Tests.cs','tests/tray.ps1')
$names+=@('Constants.cs','NativeMethods.cs','OperatingSystem.cs','Reclaimer.cs','Structs.cs','LICENSE')|ForEach-Object {"third_party/WinMemoryCleaner/$_"}
foreach($file in $names){
    $out=Join-Path $source $file
    [void][IO.Directory]::CreateDirectory((Split-Path $out))
    Copy-Item -LiteralPath $file -Destination $out
}
Copy-Item build/candidate/DeskPilot.exe,README.md,LICENSE,THIRD_PARTY.md -Destination $tmp
[void][IO.Directory]::CreateDirectory("$tmp/docs")
Copy-Item docs/game.png,docs/apps.png,docs/DeskPilot-mark.svg,docs/DeskPilot-mark.png,docs/MANUAL-EDITION.md,docs/AUDIT.md -Destination "$tmp/docs"
Copy-Item "$source/skills" -Destination "$tmp/skills" -Recurse
Copy-Item RELEASING.md -Destination $tmp
Add-Type -AssemblyName System.IO.Compression.FileSystem
$hashes=foreach($name in 'source','windows-x64'){
    $zip=Join-Path $dist "DeskPilot-0.2.0-rc3-$name.zip"
    if(Test-Path $zip){Remove-Item -LiteralPath $zip}
    $from=if($name -eq 'source'){$source.FullName}else{$tmp.FullName}
    [IO.Compression.ZipFile]::CreateFromDirectory($from,$zip)
    (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()+'  '+(Split-Path $zip -Leaf)
}
$hashes|Set-Content "$dist/SHA256SUMS.txt" -Encoding ascii
$hashes

