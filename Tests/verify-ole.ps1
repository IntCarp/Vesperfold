# 只测试独立桌面中的临时窗口。编译临时的测试入口，不执行产品程序。
# 在 Windows x64 项目根目录运行 .\Tests\verify-ole.ps1，依赖现有 FrameDropCheck.cs 夹具。
# 真实测试 ole32.DoDragDrop、WPF 和原生接收层、窗口命中及前后顺序。
# 本地模型窗口代替 Explorer 的宿主、视图和图标列表。测试不依赖 Wallpaper Engine。
# 无法验证独立桌面时直接失败，绝不在当前输入桌面降级执行。
$ErrorActionPreference='Stop'
$project=Split-Path -Parent $PSScriptRoot
$root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out=Join-Path ([IO.Path]::GetTempPath()) ('Vesperfold.IsolatedOle.'+[Guid]::NewGuid().ToString('N')+'.exe')
$generated=@()
$common=@('/nologo','/optimize+','/platform:x64','/codepage:65001','/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Accessibility.dll',"/r:$root\WPF\PresentationCore.dll","/r:$root\WPF\PresentationFramework.dll","/r:$root\WPF\WindowsBase.dll")
Push-Location -LiteralPath $project
try{
    $spec=[IO.File]::ReadAllText((Join-Path $project 'build.ps1'))
    $src=@([regex]::Matches($spec,"'([A-Za-z0-9]+\.cs)'")|ForEach-Object {$_.Groups[1].Value})
    if($src -notcontains 'DragItems.cs'){throw '未找到拖放交互源码'}
    # 仅在临时编译副本中指定模拟的桌面宿主。保持 Desk.Testing 开启。
    $overrides=@{
        'NativeLayer.cs'=@('[DllImport("user32")] static extern IntPtr GetShellWindow();','static IntPtr GetShellWindow(){return SceneHost.Shell;}')
        'DesktopDrop.cs'=@('!Desk.Testing && Desk.LiveSourcesAllowed','Desk.Testing && SceneHost.Shell!=IntPtr.Zero && Desk.LiveSourcesAllowed')
        'FrameSearch.cs'=@('!FrameSearching||!IsVisible||Desk.Testing','!FrameSearching||!IsVisible||(Desk.Testing&&!IsolatedQueryAllowed)')
        # 非输入桌面不能拿到全局前台。仅在私有窗口中以本线程的活动窗口替代这项判断。
        'FileSelection.cs'=@('Desk.Testing||!IsVisible||!Desk.LiveSourcesAllowed','(Desk.Testing&&!IsolatedFileAllowed)||!IsVisible||!Desk.LiveSourcesAllowed')
        'FileKeys.cs'=@('FileForeground()==Hwnd','IsolatedFileAllowed&&SceneHost.ActiveLocal(Hwnd)')
        'InlineRename.cs'=@('if(!Desk.Testing){ActivateForInput();','if(IsolatedFileAllowed){ActivateForInput();')
        # 在专用场景中恢复刷新后的窗口显示，并把映射结果放到调度队列末尾，模拟实际异步读取。
        'Desk.cs'=@('if(Hidden||Testing)return;','if(Testing){ShowHistoryFrames();return;}if(Hidden)return;')
        'Catalog.cs'=@('if(Testing){try{finish(Listing(source),"");','if(Testing&&historyScene&&source==Dirs[0]){Post(()=>finish(Listing(source),""));return;}if(Testing){try{finish(Listing(source),"");')
        # 只有私有非输入桌面才允许测试程序实际创建框选矩形窗口。
        'FileBand.cs'=@('if(final||Desk.Testing)','if(final||Desk.Testing&&!IsolatedOle.Safe())')
    }
    foreach($file in $overrides.Keys){
        $i=[Array]::IndexOf($src,$file)
        $body=[IO.File]::ReadAllText((Join-Path $project $file))
        $token=$overrides[$file][0]
        if($i -lt 0 -or [regex]::Matches($body,[regex]::Escape($token)).Count -ne 1){throw "测试接口已变更 $file"}
        $temp="$out.$file"
        $stream=[IO.File]::Open($temp,[IO.FileMode]::CreateNew)
        try{
            $generated+=$temp
            $bytes=[Text.Encoding]::UTF8.GetBytes($body.Replace($token,$overrides[$file][1]))
            $stream.Write($bytes,0,$bytes.Length)
        }finally{$stream.Dispose()}
        $src[$i]=$temp
    }
    & "$root\csc.exe" @common /target:exe /main:IsolatedOle "/out:$out" @src "Tests\FrameDropCheck.cs" "$PSScriptRoot\IsolatedOle.cs"
    if($LASTEXITCODE){throw '独立桌面测试编译失败'}
    & $out
    if($LASTEXITCODE){throw "独立桌面测试未完成（退出码 $LASTEXITCODE）"}
}finally{
    foreach($temp in $generated){if(Test-Path -LiteralPath $temp -PathType Leaf){Remove-Item -LiteralPath $temp}}
    if(Test-Path -LiteralPath $out -PathType Leaf){Remove-Item -LiteralPath $out}
    Pop-Location
}
