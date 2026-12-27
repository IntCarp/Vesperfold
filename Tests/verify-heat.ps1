# 默认使用内存样本，不读取真实硬件。仅在显式指定 -Live 时读取已安装的温度接口。
[CmdletBinding()]param([switch]$Live)
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path ([IO.Path]::GetTempPath()) ('Vesperfold.MeterHeatCheck.'+[Guid]::NewGuid().ToString('N')+'.exe')
try{
    & "$root\csc.exe" /nologo /optimize+ /platform:x64 /codepage:65001 /target:exe /main:MeterHeatCheck "/out:$out" "$project\MeterHeat.cs" "$PSScriptRoot\MeterHeatCheck.cs"
    if($LASTEXITCODE){throw '温度检查程序编译失败'}
    if($Live){& $out --live}else{& $out}
    if($LASTEXITCODE){throw '温度检查未通过'}
}finally{
    if(Test-Path -LiteralPath $out -PathType Leaf){Remove-Item -LiteralPath $out}
}
