$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$cc="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$flags=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Microsoft.CSharp.dll',"/lib:$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\WPF",'/r:WindowsBase.dll','/r:PresentationFramework.dll','/r:PresentationCore.dll','/r:System.Xaml.dll','/resource:src\Main.xaml,QingLi.Main.xaml','/resource:src\History.xaml,QingLi.History.xaml','/resource:src\QingLi.ico,QingLi.ico')
& $cc /nologo /platform:x64 /optimize+ /codepage:65001 /target:winexe /out:test\MockWizard.exe test\SimulatedUninstaller.cs
if($LASTEXITCODE -ne 0){throw 'failed compiling wizard sample'}
& $cc @flags /out:test\GuiTest.exe /win32manifest:src\app.manifest /win32icon:src\QingLi.ico /main:QingLi.GuiTest src\*.cs test\GuiTest.cs test\HistoryUiChecks.cs test\TestPaths.cs
if($LASTEXITCODE -eq 0){& .\test\GuiTest.exe}
if($LASTEXITCODE -ne 0){throw "GUI test failed"}
$cc="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$flags=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Microsoft.CSharp.dll',"/lib:$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\WPF",'/r:WindowsBase.dll','/r:PresentationFramework.dll','/r:PresentationCore.dll','/r:System.Xaml.dll','/resource:src\Main.xaml,QingLi.Main.xaml','/resource:src\History.xaml,QingLi.History.xaml','/resource:src\QingLi.ico,QingLi.ico')
& $cc @flags /win32manifest:src\app.manifest /out:test\ReleaseCheck.exe test\ReleaseCheck.cs
if($LASTEXITCODE -eq 0){& .\test\ReleaseCheck.exe .\outputs\普通权限版\清屿.exe}
if($LASTEXITCODE -ne 0){throw "Release test failed"}
