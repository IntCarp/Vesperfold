# 仅测试本进程的鼠标注册、离屏交互与状态，不发送鼠键事件，不改变系统桌面。
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path ([IO.Path]::GetTempPath()) ('Vesperfold.GestureCheck.'+[Guid]::NewGuid().ToString('N')+'.exe')
$common=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Accessibility.dll',"/r:$root\WPF\PresentationCore.dll","/r:$root\WPF\PresentationFramework.dll","/r:$root\WPF\WindowsBase.dll")
Push-Location -LiteralPath $project
try{
    $spec=[IO.File]::ReadAllText((Join-Path $project 'build.ps1'))
    $src=@([regex]::Matches($spec,"'([A-Za-z0-9]+\.cs)'")|ForEach-Object {$_.Groups[1].Value})
    if($src.Count -lt 30){throw '找不到待检查的源码'}
    & "$root\csc.exe" @common /target:exe /main:GestureCheck "/out:$out" @src "$PSScriptRoot\GestureCheck.cs"
    if($LASTEXITCODE){throw '手势检查程序编译失败'}
    & $out
    if($LASTEXITCODE){throw '手势检查未通过'}
}finally{
    if(Test-Path -LiteralPath $out -PathType Leaf){Remove-Item -LiteralPath $out}
    Pop-Location
}
