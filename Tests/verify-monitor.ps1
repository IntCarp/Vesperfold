# 在隔离的离屏窗口中测试监控和图标工作线程。读取本机汇总指标，不启动桌面接管。
param([switch]$Measure)
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path ([IO.Path]::GetTempPath()) ('Vesperfold.RuntimeCheck.'+[Guid]::NewGuid().ToString('N')+'.exe')
$common=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Accessibility.dll',"/r:$root\WPF\PresentationCore.dll","/r:$root\WPF\PresentationFramework.dll","/r:$root\WPF\WindowsBase.dll")
Push-Location -LiteralPath $project
try{
    $spec=[IO.File]::ReadAllText((Join-Path $project 'build.ps1'))
    $src=@([regex]::Matches($spec,"'([A-Za-z0-9]+\.cs)'")|ForEach-Object {$_.Groups[1].Value})
    if($src.Count -lt 30){throw '找不到待检查的源码'}
    & "$root\csc.exe" @common /target:exe /main:MonitorCheck "/out:$out" @src "$PSScriptRoot\MonitorCheck.cs"
    if($LASTEXITCODE){throw '运行时检查程序编译失败'}
    if($Measure){ & $out '--measure' }else{ & $out }
    if($LASTEXITCODE){throw '运行时检查未通过'}
}finally{
    if(Test-Path -LiteralPath $out -PathType Leaf){Remove-Item -LiteralPath $out}
    Pop-Location
}
