param([string]$Package=(Join-Path (Split-Path $PSScriptRoot -Parent) 'outputs'))
$ErrorActionPreference='Stop'
# Read resources as data without launching either application.
if (-not ('QingLiManifestResource' -as [type])) {
Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class QingLiManifestResource {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindResource(IntPtr h, IntPtr name, IntPtr type);
    [DllImport("kernel32.dll")] static extern uint SizeofResource(IntPtr h, IntPtr res);
    [DllImport("kernel32.dll")] static extern IntPtr LoadResource(IntPtr h,IntPtr res);
    [DllImport("kernel32.dll")] static extern IntPtr LockResource(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr h);
    public static string Read(string path){
        IntPtr h=LoadLibraryEx(path,IntPtr.Zero,0x22);
        if(h==IntPtr.Zero)throw new Exception("Could not read application resources");
        try{
            var r=FindResource(h,(IntPtr)1,(IntPtr)24);
            if(r==IntPtr.Zero)throw new Exception("No application manifest");
            var size=(int)SizeofResource(h,r);
            var p=LockResource(LoadResource(h,r));
            if(size==0||p==IntPtr.Zero)throw new Exception("Empty manifest");
            var data=new byte[size];Marshal.Copy(p,data,0,size);
            return Encoding.UTF8.GetString(data).TrimStart('\uFEFF').TrimEnd('\0');
        }finally{FreeLibrary(h);}
    }
}
"@
}
$cases=@{'清理助手.exe'='requireAdministrator';'普通权限版\清理助手.exe'='asInvoker'}
foreach($case in $cases.GetEnumerator()){
    $path=(Resolve-Path -LiteralPath (Join-Path $Package $case.Key)).Path
    [xml]$manifest=[QingLiManifestResource]::Read($path)
    $node=$manifest.SelectSingleNode("//*[local-name()='requestedExecutionLevel']")
    if ($node.level -ne $case.Value -or $node.uiAccess -ne 'false') {throw "Unexpected execution mode for $path"}
    if ((Get-Item -LiteralPath $path).VersionInfo.FileVersion -ne '1.5.1.0') {throw 'Version mismatch'}
    Write-Output ("OK " + $case.Key + " " + $node.level + " uiAccess=" + $node.uiAccess)
}
