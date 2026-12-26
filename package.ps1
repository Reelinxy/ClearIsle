# Run explicitly in a standard, non-elevated PowerShell window.
# Nothing is published. A unique folder keeps the previous package intact.
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$work=Join-Path $root ('build\pack-'+[guid]::NewGuid().ToString('N').Substring(0,10))
$null=New-Item -ItemType Directory -Path $work
Write-Output "Workspace: $work"
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$versionText=[IO.File]::ReadAllText((Join-Path $root 'src\Window.cs'))
if($versionText -notmatch 'AssemblyInformationalVersion\("([0-9a-z.-]+)"\)'){throw 'Missing version'}
$version=$Matches[1]

function Write-ClearIsleZip([string]$file,[System.Collections.IDictionary]$entries,[string]$unpacked) {
    $archive=[IO.Compression.ZipFile]::Open($file,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach($label in $entries.Keys) {
            $src=Get-Item -LiteralPath $entries[$label] -Force
            if($src.PSIsContainer -or ($src.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Invalid file: $label"}
            $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$src.FullName,$label.Replace('\','/'),[IO.Compression.CompressionLevel]::Optimal)
        }
    } finally {$archive.Dispose()}
    [IO.Compression.ZipFile]::ExtractToDirectory($file,$unpacked)
    $actual=@(Get-ChildItem -LiteralPath $unpacked -File -Recurse -Force)
    if($actual.Count -ne $entries.Count){throw "Archive entry count mismatch: $file"}
    foreach($label in $entries.Keys) {
        $copy=Join-Path $unpacked $label
        if ((Get-FileHash -LiteralPath $entries[$label]).Hash -ne (Get-FileHash -LiteralPath $copy).Hash) {
            throw "Archive content mismatch: $label"
        }
    }
    Write-Output "Verified $($actual.Count) files: $file"
}

$files=[ordered]@{}
foreach($name in '.gitattributes','.gitignore','build.ps1','package.ps1','README.md','README.en.md','ROADMAP.md','使用说明.txt','preview.png','history.png') {
    $files[$name]=Join-Path $root $name
}
foreach($folder in 'src','test') {
    $ext=if($folder -eq 'src'){@('.cs','.xaml','.manifest','.ico','.md')}else{@('.cs','.ps1')}
    foreach($f in Get-ChildItem -LiteralPath (Join-Path $root $folder) -File | Sort-Object Name) {
        if($f.Extension -in $ext){$files[$folder+'\'+$f.Name]=$f.FullName}
    }
}
# Use a different, deeper path, including Unicode and spaces. Never compile the
# working tree for distribution. Missing resources must fail here.
$clean=Join-Path $work 'Downloads\清屿 源码\独立验证'
$source=Join-Path $work "ClearIsle-$version-source.zip"
Write-ClearIsleZip $source $files $clean
Push-Location -LiteralPath $clean
try {
    & .\build.ps1 | Out-Null
    & .\test\verify-manifests.ps1
    foreach($suite in 'run-tests','run-ui') {
        $log=Join-Path $work ($suite+'.log')
        try {
            & (Join-Path $clean ('test\'+$suite+'.ps1')) *> $log
        } finally {
            Set-Location -LiteralPath $clean
            if(Test-Path -LiteralPath $log){Get-Content -LiteralPath $log -Tail 8}
        }
    }
    $bin=[ordered]@{}
    foreach($name in '清屿.exe','普通权限版\清屿.exe'){
        $bin[$name]=Join-Path (Join-Path $clean 'outputs') $name
        if((Get-Item -LiteralPath $bin[$name]).VersionInfo.ProductVersion -ne $version){throw 'Unexpected product version'}
    }
    $bin['使用说明.txt']=Join-Path $clean '使用说明.txt'
    $bin['示例\安装前后对比.png']=Join-Path $clean 'test\history.png'
    $bin['示例\关联项目.png']=Join-Path $clean 'test\relations.png'
    $bin['示例\变化报告.html']=Join-Path $clean 'build\history-example.html'
    $unpacked=Join-Path $work '测试包'
    $package=Join-Path $work "ClearIsle-$version-win-x64.zip"
    Write-ClearIsleZip $package $bin $unpacked
    & .\test\verify-manifests.ps1 -Package $unpacked
    # Run only the packaged standard executable through the read-only test harness.
    & .\test\ReleaseCheck.exe (Join-Path $unpacked '普通权限版\清屿.exe')
    if($LASTEXITCODE -ne 0){throw 'Packaged application check failed'}
    Get-FileHash -LiteralPath $source,$package -Algorithm SHA256 | Format-List
    Write-Output "PACKAGE OK $work"
} finally {Pop-Location}
