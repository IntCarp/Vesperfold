[CmdletBinding()]
param([string]$Destination = $PSScriptRoot)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$target=(Resolve-Path -LiteralPath $Destination).Path
$project=(Resolve-Path -LiteralPath $PSScriptRoot).Path
$spec=[IO.File]::ReadAllText((Join-Path $project 'build.ps1'))
$modules=@([regex]::Matches($spec,"'([A-Za-z0-9]+\.cs)'")|ForEach-Object {$_.Groups[1].Value})
if($modules.Count -lt 30 -or $modules -notcontains 'Desk.cs' -or $modules -notcontains 'Brand.cs'){throw '找不到完整的源码清单'}
function Write-VesperfoldPackage([string]$title,[string[]]$entries){
    $outFile=Join-Path $target $title
    $part=Join-Path $target ('.'+[Guid]::NewGuid().ToString('N')+'.part')
    $zip=[IO.Compression.ZipFile]::Open($part,[IO.Compression.ZipArchiveMode]::Create,[Text.Encoding]::UTF8)
    try{
        foreach($relative in $entries){
            $source=Join-Path $project $relative
            if(!(Test-Path -LiteralPath $source -PathType Leaf)){throw "缺少文件 $relative"}
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$source,$relative.Replace('\','/'),[IO.Compression.CompressionLevel]::Optimal)
        }
    }finally{$zip.Dispose()}
    if([IO.File]::Exists($outFile)){
        # PowerShell converts an untyped null argument to an empty filename.
        [IO.File]::Replace($part,$outFile,[System.Management.Automation.Language.NullString]::Value)
    }else{[IO.File]::Move($part,$outFile)}
    Get-Item -LiteralPath $outFile |Select-Object Name,Length
}
Write-VesperfoldPackage 'Vesperfold-便携版.zip' @('Vesperfold.exe','使用说明.txt')
Write-VesperfoldPackage 'Vesperfold-源码.zip' ($modules+@('Vesperfold.ico','Vesperfold.png','Tests/InteractionCheck.cs','Tests/verify-ui.ps1','Tests/GestureCheck.cs','Tests/verify-gesture.ps1','Tests/ThemeLifetime.cs','Tests/verify-themes.ps1','Tests/MonitorCheck.cs','Tests/verify-monitor.ps1','Tests/AggregateLab.cs','Tests/verify-telemetry.ps1','build.ps1','package.ps1','verify-frames.ps1','使用说明.txt','开发说明.md'))
