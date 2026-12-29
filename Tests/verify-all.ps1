# 逐项编译独立的测试进程，避免不同 WPF 夹具共享状态。不会启动常驻桌面程序。
# -Hardware 包括短时只读硬件探测。默认不读取温度或性能计数器。
[CmdletBinding()]
param([switch]$Hardware)
$ErrorActionPreference='Stop'
$checks=@('ui','gesture','hover','frame-search','menu','native-menu','frame-drop','desktop-drop','positions','navigation','file-commands','inline-rename','explorer','ole','themes','meter-extras','meter-panel','heat')
if($Hardware){$checks+=@('monitor','telemetry')}
foreach($name in $checks){
    Write-Output "== $name =="
    $file=Join-Path $PSScriptRoot ("verify-"+$name+".ps1")
    if($Hardware -and $name -eq 'heat'){ & $file -Live }else{ & $file }
    if($LASTEXITCODE -ne 0){throw "检查失败 $name"}
}
Write-Output "COMPLETE $($checks.Count) independent suites"
