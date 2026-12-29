param([string]$Out='Vesperfold.exe',[switch]$Icon)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
$root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$common=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Accessibility.dll',"/r:$root\WPF\PresentationCore.dll","/r:$root\WPF\PresentationFramework.dll","/r:$root\WPF\WindowsBase.dll")
if($Icon -or !(Test-Path .\Vesperfold.ico)){
    $gen=Join-Path $PSScriptRoot ('Vesperfold.IconBuilder.'+[Guid]::NewGuid().ToString('N')+'.exe')
    try {
        & "$root\csc.exe" @common /target:exe /define:GENERATE_ICON "/out:$gen" Brand.cs
        if($LASTEXITCODE){throw '图标生成器编译失败'}
        & $gen 'Vesperfold.ico' 'Vesperfold.png'
        if($LASTEXITCODE){throw '写入应用图标失败'}
    }finally{if(Test-Path -LiteralPath $gen -PathType Leaf){Remove-Item -LiteralPath $gen}}
}
$src=@('Brand.cs','Desk.cs','Models.cs','Catalog.cs','Art.cs','MenuDesign.cs','Frame.cs','FileSelection.cs','FileKeys.cs','FileClipboard.cs','FileHistory.cs','FileIdentity.cs','InlineRename.cs','BlankInput.cs','FileBand.cs','IconNavigation.cs','FrameSearch.cs','HoverMotion.cs','FrameImages.cs','FrameMenu.cs','NativeFileMenu.cs','MenuDismiss.cs','Dialogs.cs','Hub.cs','Finder.cs','Activity.cs','LocalFiles.cs','NativeLayer.cs','DesktopActions.cs','DoubleClick.cs','ShellIcons.cs','SelfTest.cs','Lab.cs','TraySkin.cs','MapEntry.cs','Rules.cs','RuleList.cs','QuickDrop.cs','DesktopDrop.cs','DragItems.cs','DesktopPositions.cs','SystemAccent.cs','MeterHeat.cs','Telemetry.cs','MonitorView.cs','MeterRuntime.cs','MeterWindow.cs','MeterPanel.cs')
& "$root\csc.exe" @common /target:winexe "/out:$Out" /win32icon:Vesperfold.ico @src
if($LASTEXITCODE){throw '编译失败'}
}finally{Pop-Location}
