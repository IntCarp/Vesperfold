# Build in-memory Shell menus only. No menu is displayed or invoked.
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path ([IO.Path]::GetTempPath()) ('Vesperfold.NativeMenuCheck.'+[Guid]::NewGuid().ToString('N')+'.exe')
$common=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Accessibility.dll',"/r:$root\WPF\PresentationCore.dll","/r:$root\WPF\PresentationFramework.dll","/r:$root\WPF\WindowsBase.dll")
Push-Location -LiteralPath $project
try{
    $spec=[IO.File]::ReadAllText((Join-Path $project 'build.ps1'))
    $src=@([regex]::Matches($spec,"'([A-Za-z0-9]+\.cs)'")|ForEach-Object {$_.Groups[1].Value})
    if($src -notcontains 'NativeFileMenu.cs'){throw 'Missing NativeFileMenu.cs in build.ps1'}
    & "$root\csc.exe" @common /target:exe /main:NativeFileMenuCheck "/out:$out" @src "$PSScriptRoot\NativeFileMenuCheck.cs"
    if($LASTEXITCODE){throw 'Native menu test build failed'}
    & $out
    if($LASTEXITCODE){throw 'Native menu tests failed'}
}finally{
    if(Test-Path -LiteralPath $out -PathType Leaf){Remove-Item -LiteralPath $out}
    Pop-Location
}
