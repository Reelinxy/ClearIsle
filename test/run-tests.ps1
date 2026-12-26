$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$target=New-Item -ItemType Directory -Force -Path '.\fixture-src'
foreach ($f in Get-ChildItem ..\src\*.cs) {
  if ($f.Name -notin 'Core.cs','Files.cs','Registry.cs','Vault.cs','Scan.cs','Discovery.cs','Uninstall.cs','Shortcut.cs','Folders.cs','Updates.cs','Browser.cs','BrowserLinks.cs','Locations.cs','Space.cs','Relations.cs','Snapshots.cs','LocalRecords.cs','SnapshotCapture.cs','SnapshotLocations.cs','Reports.cs','FocusRules.cs') {continue}
  $s=[System.IO.File]::ReadAllText($f.FullName)
  $s=$s.Replace('return RegistryKey.OpenBaseKey(Machine?RegistryHive.LocalMachine:RegistryHive.CurrentUser,Wow? RegistryView.Registry32:RegistryView.Registry64);','return Registry.CurrentUser.CreateSubKey(Fixture.key);')
  $s=$s.Replace('return Environment.GetFolderPath(folder,Environment.SpecialFolderOption.DoNotVerify);','return folder==Environment.SpecialFolder.UserProfile?Fixture.home:Path.Combine(Fixture.home,folder.ToString());')
  if ($f.Name -eq 'Core.cs' -and (
        -not $s.Contains('return Registry.CurrentUser.CreateSubKey(Fixture.key);') -or
        -not $s.Contains('return folder==Environment.SpecialFolder.UserProfile?Fixture.home:Path.Combine(Fixture.home,folder.ToString());') -or
        $s.Contains('RegistryKey.OpenBaseKey(') -or $s.Contains('Environment.GetFolderPath('))) {
      throw 'Test paths or registry roots are not isolated. No tests were started.'
  }
  if ($f.Name -eq 'Folders.cs') {
    $s=$s.Replace('user.User.Value','"sampleUser"')
    $s=$s.Replace('public static IEnumerable<string> OtherData(){','public static IEnumerable<string> OtherData(){yield return Fixture.second;} static IEnumerable<string> Unused(){')
    $s=$s.Replace('if(SameDrive(a))return Base(a.Machine);','if(!Sys.Inside(a.Path,Fixture.second)&&SameDrive(a))return Base(a.Machine);')
  }
  if ($f.Name -eq 'Core.cs') {
    $s=$s.Replace('!SystemWide || Sys.Admin','!SystemWide || Sys.Admin || Fixture.simulatedMachine')
  }
  if ($f.Name -eq 'Browser.cs') {
    $s=$s.Replace('public static string ManagementBlock(){','public static string ManagementBlock(){return Fixture.managed?"managed":"";} static string Unused(){')
    if(-not $s.Contains('Fixture.managed?')){throw 'Managed device simulation missing'}
  }
  if ($f.Name -eq 'Scan.cs') {
    $s=$s.Replace('EachHive(Apps);StoreApps();Processes();Services();Tasks();EachHive(Start);StartupDirs();CheckVendorPaths(targets);','EachHive(Apps);EachHive(Start);incomplete=Fixture.simulateIncomplete;')
    if(-not $s.Contains('incomplete=Fixture.simulateIncomplete;')){throw 'Activity tests require redirection'}
    $s=$s.Replace('partial class Scanner {','partial class Scanner {
    public void TestFolder(Root a,string active,bool partial=false){
        incomplete=partial;
        if(active!="")Record(Sys.Cat(active),active,"模拟进程"+active);
        AssessRoot(a);
    }
    public void TestBrowser(){
        using(var hive=new RegSpot(false,false,"").Hive())Policies(hive,false,false);
    }
    public void TestRun(){
        using(var h=new RegSpot(false,false,"").Hive()){Apps(h,false,false);Start(h,false,false);Associations(h,false,false);VendorKeys(h,false,false);}
        FileGroup(Rules.Standard().First());
        FileGroup(Rules.Residues().First(r=>r.Name=="2345" && r.Path.StartsWith(Sys.Local+"\\")));
    }
    public void TestFiles(string dir,bool deep){
        full=deep;
        Walk(dir,deep?200:2,false);
        foreach(var link in links)AttachLinks(link.Key,link.Value);
    }
    public List<Row> TestItems(){return rows;}') }
  [System.IO.File]::WriteAllText((Join-Path $target.FullName $f.Name),$s,[System.Text.UTF8Encoding]::new($true))
}
$cc="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $cc /nologo /platform:x64 /optimize+ /codepage:65001 /target:winexe /out:MockWizard.exe SimulatedUninstaller.cs
if($LASTEXITCODE -ne 0){throw 'failed compiling test double'}
$inputs=@('Core','Files','Registry','Vault','Scan','Discovery','Uninstall','Shortcut','Folders','Updates','Browser','BrowserLinks','Locations','Space','Relations','Snapshots','LocalRecords','SnapshotCapture','SnapshotLocations','Reports','FocusRules') | ForEach-Object {Join-Path $target.FullName "$_.cs"}
& $cc /nologo /platform:x64 /optimize+ /codepage:65001 /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll /out:Fixture.exe /main:Fixture @inputs Fixture.cs HistoryChecks.cs TestPaths.cs
if($LASTEXITCODE -ne 0){throw 'build failed'}
& .\Fixture.exe
if($LASTEXITCODE -ne 0){throw 'tests failed'}
