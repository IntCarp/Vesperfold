# Compile only the read-only sampler and its test harness. No main app or installer.
$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$probe=Join-Path ([IO.Path]::GetTempPath()) ('AggregateLab-'+[Guid]::NewGuid().ToString('N')+'.exe')
$source=Join-Path $PSScriptRoot '..\Telemetry.cs'
$thermal=Join-Path $PSScriptRoot '..\MeterHeat.cs'
$harness=Join-Path $PSScriptRoot 'AggregateLab.cs'
try {
    & $compiler /nologo /optimize+ /target:exe /platform:x64 /codepage:65001 "/out:$probe" $source $thermal $harness
    if ($LASTEXITCODE -ne 0) { throw 'Sampler harness compilation failed.' }
    & $probe
    if ($LASTEXITCODE -ne 0) { throw 'Sampler harness failed.' }
} finally {
    if (Test-Path -LiteralPath $probe -PathType Leaf) { Remove-Item -LiteralPath $probe }
}
