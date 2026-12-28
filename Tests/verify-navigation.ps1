# Offscreen WPF navigation tests. No real desktop or keyboard input.
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path ([IO.Path]::GetTempPath()) ('Vesperfold.NavigationCheck.'+[Guid]::NewGuid().ToString('N')+'.exe')
$common=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Accessibility.dll',"/r:$root\WPF\PresentationCore.dll","/r:$root\WPF\PresentationFramework.dll","/r:$root\WPF\WindowsBase.dll")
Push-Location -LiteralPath $project
try{
    $spec=[IO.File]::ReadAllText((Join-Path $project 'build.ps1'))
    $src=@([regex]::Matches($spec,"'([A-Za-z0-9]+\.cs)'")|ForEach-Object {$_.Groups[1].Value})
    if($src -notcontains 'IconNavigation.cs' -or $src -notcontains 'FileSelection.cs'){throw 'Navigation sources missing'}
    & "$root\csc.exe" @common /target:exe /main:NavigationCheck "/out:$out" @src "$PSScriptRoot\NavigationCheck.cs"
    if($LASTEXITCODE){throw 'Navigation test build failed'}
    & $out
    if($LASTEXITCODE){throw 'Navigation test failed'}
}finally{
    if(Test-Path -LiteralPath $out -PathType Leaf){Remove-Item -LiteralPath $out}
    Pop-Location
}
