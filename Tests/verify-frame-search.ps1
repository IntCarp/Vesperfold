# 框内搜索测试，离屏 WPF 控件，独立内存布局
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path ([IO.Path]::GetTempPath()) ('Vesperfold.FrameSearchCheck.'+[Guid]::NewGuid().ToString('N')+'.exe')
$common=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Accessibility.dll',"/r:$root\WPF\PresentationCore.dll","/r:$root\WPF\PresentationFramework.dll","/r:$root\WPF\WindowsBase.dll")
Push-Location -LiteralPath $project
try{
    $spec=[IO.File]::ReadAllText((Join-Path $project 'build.ps1'))
    $src=@([regex]::Matches($spec,"'([A-Za-z0-9]+\.cs)'")|ForEach-Object {$_.Groups[1].Value})
    if($src -notcontains 'FrameSearch.cs'){throw '未找到框内搜索测试，离屏 WPF 控件，独立内存布局源码'}
    & "$root\csc.exe" @common /target:exe /main:FrameSearchCheck "/out:$out" @src "$PSScriptRoot\FrameSearchCheck.cs"
    if($LASTEXITCODE){throw 'FrameSearchCheck 检查程序编译失败'}
    & $out
    if($LASTEXITCODE){throw 'FrameSearchCheck 检查未通过'}
}finally{
    if(Test-Path -LiteralPath $out -PathType Leaf){Remove-Item -LiteralPath $out}
    Pop-Location
}
