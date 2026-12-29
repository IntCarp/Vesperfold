# 仅编译真实文件操作代码和隔离测试。测试自带内存剪贴板、确认框及模拟桌面。
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path ([IO.Path]::GetTempPath()) ('Vesperfold.Files.'+[Guid]::NewGuid().ToString('N')+'.exe')
$common=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.Xaml.dll',
    "/r:$root\WPF\PresentationCore.dll","/r:$root\WPF\PresentationFramework.dll","/r:$root\WPF\WindowsBase.dll")
try{
    & "$root\csc.exe" @common /target:exe /main:FileCommandsCheck "/out:$out" "$project\LocalFiles.cs" "$project\FileIdentity.cs" "$PSScriptRoot\FileCommandsCheck.cs"
    if($LASTEXITCODE){throw '文件操作检查程序编译失败'}
    & $out
    if($LASTEXITCODE){throw '文件操作检查未通过'}
}finally{
    if(Test-Path -LiteralPath $out -PathType Leaf){Remove-Item -LiteralPath $out}
}
