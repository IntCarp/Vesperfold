# 监控项目、盘符、托盘双击离屏测试
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path ([IO.Path]::GetTempPath()) ('Vesperfold.MeterExtrasCheck.'+[Guid]::NewGuid().ToString('N')+'.exe')
$common=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Accessibility.dll',"/r:$root\WPF\PresentationCore.dll","/r:$root\WPF\PresentationFramework.dll","/r:$root\WPF\WindowsBase.dll")
Push-Location -LiteralPath $project
try{
    $spec=[IO.File]::ReadAllText((Join-Path $project 'build.ps1'))
    $src=@([regex]::Matches($spec,"'([A-Za-z0-9]+\.cs)'")|ForEach-Object {$_.Groups[1].Value})
    if($src -notcontains 'MeterHeat.cs'){throw '未找到监控项目、盘符、托盘双击离屏测试源码'}
    & "$root\csc.exe" @common /target:exe /main:MeterExtrasCheck "/out:$out" @src "$PSScriptRoot\MeterExtrasCheck.cs"
    if($LASTEXITCODE){throw 'MeterExtrasCheck 检查程序编译失败'}
    & $out
    if($LASTEXITCODE){throw 'MeterExtrasCheck 检查未通过'}
}finally{
    if(Test-Path -LiteralPath $out -PathType Leaf){Remove-Item -LiteralPath $out}
    Pop-Location
}
