$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if (-not (Test-Path -LiteralPath .\outputs)) {New-Item -ItemType Directory -Path .\outputs | Out-Null}
$cc="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$flags=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/r:System.Web.Extensions.dll','/r:System.Security.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Microsoft.CSharp.dll',"/lib:$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\WPF",'/r:WindowsBase.dll','/r:PresentationFramework.dll','/r:PresentationCore.dll','/r:System.Xaml.dll','/resource:src\Main.xaml,QingLi.Main.xaml','/resource:src\History.xaml,QingLi.History.xaml','/resource:src\QingLi.ico,QingLi.ico')

$std=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src\app.manifest'))
if ($std -notmatch 'level="asInvoker"') {throw 'Cannot find the expected execution level'}
$admin=$std.Replace('level="asInvoker"','level="requireAdministrator"')
$generated=Join-Path $PSScriptRoot 'build'
$null=New-Item -ItemType Directory -Path $generated -Force
[IO.File]::WriteAllText((Join-Path $generated 'admin.manifest'),$admin,[Text.UTF8Encoding]::new($false))
$null=New-Item -ItemType Directory -Path 'outputs\普通权限版' -Force
& $cc @flags /target:winexe '/out:outputs\清屿.exe' /win32manifest:build\admin.manifest /win32icon:src\QingLi.ico src\*.cs
if ($LASTEXITCODE -ne 0) {throw 'Admin build failed'}
& $cc @flags /target:winexe '/out:outputs\普通权限版\清屿.exe' /win32manifest:src\app.manifest /win32icon:src\QingLi.ico src\*.cs
if ($LASTEXITCODE -ne 0) {throw 'Standard build failed'}
Get-FileHash -Algorithm SHA256 -LiteralPath '.\outputs\清屿.exe','.\outputs\普通权限版\清屿.exe' | Format-List
