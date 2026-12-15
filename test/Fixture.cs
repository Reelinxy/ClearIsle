using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using QingLi;

// This test is compiled only against the private, redirected copies in run-tests.ps1.
class Fixture {
    public static string id=Guid.NewGuid().ToString("N");
    public static string home=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sample-"+id);
    public static string key="Software\\QingLi_Test_"+id;
    static int pass;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool CreateHardLink(string file,string target,IntPtr attributes);
    public static void Assert(bool ok,string name){if(!ok){Console.WriteLine("FAIL "+name);throw new Exception("FAILED "+name);}Console.WriteLine("OK   "+name);pass++;}
    static Log Do(Row r,Plan p,int count,int fail){
        var l=new Log();Bundle.Process(r,p,l,(i,n)=>{});
        if(l.OK!=count || l.Fail!=fail){Console.WriteLine(l.Summary);throw new Exception(l.Summary);}
        return l;
    }
    static List<Row> Stored(){return Bundle.Inventory((a,b)=>{throw new Exception(a+" "+b);});}
    static Row Reg(RegSpot spot){
        return new Row{Name="模拟项",Place=spot.Label,Op=spot.Value==null?Op.Key:Op.Value,Reg=spot,Hash=RegWork.Hash(RegWork.Capture(spot))};
    }
    static Piece FileAt(Root root,string s){
        string f=Path.Combine(root.Path,s);
        Directory.CreateDirectory(Path.GetDirectoryName(f));File.WriteAllText(f,"旧缓存"+s);
        File.SetCreationTimeUtc(f,DateTime.UtcNow.AddDays(-60));File.SetLastWriteTimeUtc(f,DateTime.UtcNow.AddDays(-60));
        return new Piece(s,new FileInfo(f).Length,File.GetLastWriteTimeUtc(f).ToFileTimeUtc());
    }
    static void Main(){
        if(!Sys.Local.StartsWith(home) || !Bundle.Base(false).StartsWith(home))throw new Exception("fixture redirection required");
        Directory.CreateDirectory(home);
        try{
            foreach(bool machine in new[]{true,false})foreach(bool wow in new[]{true,false})
                using(var root=new RegSpot(machine,wow,"").Hive())
                    if(!String.Equals(root.Name,@"HKEY_CURRENT_USER\"+key,StringComparison.OrdinalIgnoreCase))
                        throw new Exception("Refusing to run tests outside the temporary registry root.");
            Files();RegistryChecks();BrandChecks();ScanChecks();DiscoveryChecks();FolderChecks();NewChecks();
            Console.WriteLine("ALL "+pass+" PASSED");
        }catch(Exception e){Console.WriteLine(e.Message);Environment.ExitCode=1;
        }finally{
            if(key=="Software\\QingLi_Test_"+id)Registry.CurrentUser.DeleteSubKeyTree(key,false);
            if(Path.GetFileName(home)=="sample-"+id && Path.GetDirectoryName(home).TrimEnd('\\')==AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'))Directory.Delete(home,true);
        }
    }
    public static string second=Path.Combine(home,@"diskD\ProgramData");
    public static bool simulatedMachine;
    static Row ScanFolder(Root root,string active="",bool partial=false){
        var scanner=new Scanner((n,t)=>{},CancellationToken.None);
        scanner.TestFolder(root,active,partial);
        return scanner.TestItems().Single(x=>x.Place==root.Path);
    }
    static void FolderChecks(){
        string hash=new string('b',32);
        var c=Rules.Residues().First(a=>a.Name=="360browser"&&Sys.Inside(a.Path,Sys.Roam));
        string rel=@"bkinfo\videoinfo\"+hash;
        FileAt(c,rel);
        Directory.CreateDirectory(Path.Combine(c.Path,"empty"));
        var before=ScanFolder(c);
        Assert(before.Whole&&before.Can&&before.Parts.Count==1&&before.Subdirs.Count==3,"specific extensionless 360 cache and empty directory");
        Assert(!ScanFolder(c,"360安全浏览器").Can&&!ScanFolder(c,"360chrome.exe").Can,"360 browser evidence blocks cleanup");
        Assert(!ScanFolder(c,"",true).Can,"incomplete inventory blocks folder");
        Assert(!FolderRules.FileAllowed(before.Area,@"other\"+hash)&&!FolderRules.FileAllowed(before.Area,@"bkinfo\videoinfo\personal"),"unknown extensionless files rejected");
        Assert(!FolderRules.Allowed(new Root(Path.Combine(home,"360browser"),"360browser",Mode.Folder)),"lookalike directory rejected");
        string file=Path.Combine(c.Path,rel);
        FileAt(c,"family.pdf");
        Assert(!ScanFolder(c).Whole,"unknown file blocks entire tree");
        Do(before,Plan.Isolate,0,1);
        Assert(Stored().Count==0&&File.Exists(file),"new file aborts old selection");
        File.Delete(Path.Combine(c.Path,"family.pdf"));
        FileAt(c,@"User Data\Default\old.log");
        Assert(!ScanFolder(c).Whole,"keep profiles");
        File.Delete(Path.Combine(c.Path,@"User Data\Default\old.log"));
        Directory.Delete(Path.Combine(c.Path,@"User Data\Default"));Directory.Delete(Path.Combine(c.Path,"User Data"));
        FileAt(c,"setup.exe");
        Assert(!ScanFolder(c).Whole,"executable blocks entire tree");
        File.Delete(Path.Combine(c.Path,"setup.exe"));
        File.SetLastWriteTimeUtc(file,DateTime.UtcNow);
        Assert(!ScanFolder(c).Whole,"recent writes block entire tree");
        FileAt(c,rel);
        string outside=Path.Combine(home,"link-target");
        if(CreateHardLink(outside,file,IntPtr.Zero)){
            Assert(!ScanFolder(c).Whole,"hard linked file blocks tree");
            File.Delete(outside);
        }
        var updated=ScanFolder(c);
        Directory.CreateDirectory(Path.Combine(c.Path,"after"));
        Do(updated,Plan.Isolate,0,1);
        Assert(Directory.Exists(c.Path)&&Stored().Count==0,"new empty directory detected before isolation");
        string content=File.ReadAllText(file);
        Do(ScanFolder(c),Plan.Isolate,1,0);
        var saved=Stored().Single();
        Assert(!Directory.Exists(c.Path)&&saved.Kind=="目录隔离"&&saved.Parts.Count==1,"whole directory leaves original path and survives vault reload");
        Directory.CreateDirectory(c.Path);
        Do(saved,Plan.Restore,0,1);
        Assert(!File.Exists(file)&&Stored().Count==1,"conflicting directory preserved");
        Directory.Delete(c.Path);
        Do(saved,Plan.Restore,1,0);
        Assert(File.ReadAllText(file)==content&&Directory.Exists(Path.Combine(c.Path,"empty"))&&Stored().Count==0,"restore exact names and empty folders");
        Do(ScanFolder(c),Plan.Isolate,1,0);
        var purge=Stored().Single();
        string added=Path.Combine(purge.Backup.Dir,"tree","new.tmp");
        File.WriteAllText(added,"new");
        Do(purge,Plan.Purge,0,1);
        Assert(File.Exists(added)&&Stored().Count==1,"never purge post-scan files");
        File.Delete(added);Do(Stored().Single(),Plan.Purge,1,0);
        Assert(!Directory.Exists(purge.Backup.Dir)&&!Directory.Exists(c.Path)&&Stored().Count==0,"purge named files and empty directories");
        Directory.CreateDirectory(Path.Combine(c.Path,"empty"));
        var empty=ScanFolder(c);Assert(empty.Whole&&empty.Parts.Count==0,"empty folder eligible");
        Do(empty,Plan.Isolate,1,0);Do(Stored().Single(),Plan.Restore,1,0);
        Assert(Directory.Exists(Path.Combine(c.Path,"empty")),"restore an entirely empty tree");
        var d=FolderRules.Secondary().Single(a=>a.Name=="Quark");
        string rel2=@"videoCache\apolloCache\"+hash;
        FileAt(d,rel2);
        var secondary=ScanFolder(d);
        if(!secondary.Whole)Console.WriteLine("SECOND "+secondary.Why+" "+secondary.Detail);
        Assert(secondary.Whole&&secondary.SystemWide&&(Sys.Admin||!secondary.Can),"secondary ProgramData requires administrator");
        Assert(!ScanFolder(d,"Quark.exe").Whole,"active Quark blocks secondary folder");
        Assert(!FolderRules.FileAllowed(d,@"bkinfo\videoinfo\"+hash),"cache name cannot match the wrong brand");
        simulatedMachine=true;
        try{
            Do(secondary,Plan.Isolate,1,0);
            var other=Stored().Single();
            Assert(!Directory.Exists(d.Path)&&Sys.Inside(other.Backup.Dir,second)&&Bundle.InsideVault(other.Backup.Dir),"secondary drive local vault and automatic discovery");
            Do(other,Plan.Restore,1,0);
            Assert(File.Exists(Path.Combine(d.Path,rel2))&&Stored().Count==0,"secondary drive cache restored");
        }finally{simulatedMachine=false;}
    }
    public static bool managed=false;
    static void Link(string path,string target,string args){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        dynamic sh=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic l=sh.CreateShortcut(path);l.TargetPath=target;l.Arguments=args;l.WorkingDirectory=Path.GetDirectoryName(target);l.Save();
        Marshal.FinalReleaseComObject(l);Marshal.FinalReleaseComObject(sh);
    }
    static Scanner Fresh(){return new Scanner((n,t)=>{},CancellationToken.None);}
    static void NewChecks(){
        string path=Path.Combine(home,@"user\Microsoft\Windows\Start Menu\Programs\One.lnk"),target=Path.Combine(home,@"missing\Old.exe");
        string moved=Path.Combine(Path.GetDirectoryName(path),"Two.lnk");
        Directory.CreateDirectory(Path.GetDirectoryName(target));File.WriteAllText(target,"sample");
        Link(path,target,"--old");Link(moved,target,"");File.Delete(target);
        var scan=Fresh();scan.TestFiles(Path.GetDirectoryName(path),false);
        var links=scan.TestItems().Where(x=>x.Broken&&x.Can).ToList();
        Assert(links.Count==2&&links.All(x=>x.Missing&&x.LinkTarget==target&&x.Place.EndsWith(".lnk")),"two individually selectable start-menu shortcuts");
        Assert(!LinkRules.AllowedParent(Sys.Win,false)&&!LinkRules.AllowedParent(Path.Combine(home,"QingLi.Recovery.v1"),false),"system and backup shortcuts excluded");
        Assert(!LinkRules.Make(path,Path.Combine(home,"other.exe"),true).Can,"mismatched target blocked");
        Assert(!LinkRules.Make(path,@"\\server\share\app.exe",true).Can,"remote target blocked");
        Assert(!LinkRules.Make(path,target,false).Can,"uncertain link is view only");
        File.WriteAllText(target,"returned");
        Do(links.First(),Plan.Isolate,0,1);
        Assert(File.Exists(path)&&Stored().Count==0,"reappeared target preserves link");
        File.Delete(target);
        Link(path,target,"--changed-argument");
        Do(links.Single(x=>x.Place==path),Plan.Isolate,0,1);
        Assert(Stored().Count==0&&File.Exists(path),"edited shortcut retained");
        scan=Fresh();scan.TestFiles(Path.GetDirectoryName(path),false);
        links=scan.TestItems().Where(x=>x.Broken).ToList();
        var other=new Row{Name="keep",Pick=true,Op=Op.Key,Tags=Tag.Reg};
        var old=links.Concat(new[]{other}).ToList();
        foreach(var link in links)Do(link,Plan.Isolate,1,0);
        var refreshed=Fresh().RefreshChanges(old,links,Plan.Isolate);
        Assert(refreshed.Count(x=>x.Backup!=null)==2&&refreshed.Contains(other)&&other.Pick&&!File.Exists(path)&&!File.Exists(moved),"batch quarantine and local update keep unrelated choices");
        var backups=Stored();
        foreach(var item in backups)Do(item,Plan.Restore,1,0);
        refreshed=Fresh().RefreshChanges(refreshed,backups,Plan.Restore);
        Assert(refreshed.Count(x=>x.Broken)==2&&File.Exists(path)&&File.Exists(moved)&&Stored().Count==0,"link batch restoration and targeted recheck");
        Assert(Shortcut.Arguments(path)=="--changed-argument","preserved exact shortcut arguments");
        Do(refreshed.First(x=>x.Broken),Plan.Isolate,1,0);Do(Stored().Single(),Plan.Purge,1,0);
        Assert(Stored().Count==0&&Directory.Exists(Path.GetDirectoryName(path)),"link purge keeps containing directory");
        string chrome=Path.Combine(home,"web","chrome.exe"),webLink=Path.Combine(home,"web","Web.lnk");
        Directory.CreateDirectory(Path.GetDirectoryName(chrome));File.WriteAllText(chrome,"sample");Link(webLink,chrome,"https://www.2345.com/?private=demo");
        var check=Fresh();check.TestFiles(Path.GetDirectoryName(chrome),false);
        Assert(check.TestItems().Any(x=>x.BrowserCheck&&x.Name.Contains("2345.com")&&!x.Description.Contains("private")),"browser shortcut reports host without query");
        Assert(!BrowserAudit.Navigation("https://2345.com.example.com")&&!BrowserAudit.Navigation("https://example.com/2345.com")&&!BrowserAudit.Navigation("file:///2345.com"),"URL boundary and scheme checked");
        Assert(BrowserAudit.Navigation("https://www.2345.com/")&&BrowserAudit.Navigation("http://hao123.com"),"navigation host recognition");
        string policy=@"Software\Policies\Google\Chrome";
        using(var h=Registry.CurrentUser.CreateSubKey(key))using(var k=h.CreateSubKey(policy)){
            k.SetValue("HomepageLocation","https://www.2345.com/welcome");
            k.SetValue("NewTabPageLocation","https://example.net/");
            k.SetValue("RestoreOnStartup",4);
            using(var urls=k.CreateSubKey("RestoreOnStartupURLs"))urls.SetValue("1","https://hao123.com/");
            using(var ext=k.CreateSubKey("ExtensionInstallForcelist"))ext.SetValue("1","blocked");
        }
        var audit=Fresh();audit.TestBrowser();var results=audit.TestItems();
        Assert(results.Count(x=>x.Can)==2&&results.All(x=>x.BrowserCheck),"only known navigation values can be selected");
        Assert(!Rules.AllowSpot(new RegSpot(false,false,policy,"RestoreOnStartup"))&&!Rules.AllowSpot(new RegSpot(false,false,policy+@"\ExtensionInstallForcelist","1")),"no removal of startup mode or enforced extensions");
        var hp=results.Single(x=>x.Name.Contains("主页按钮"));
        managed=true;
        Do(hp,Plan.Isolate,0,1);Assert(Stored().Count==0,"organization management blocks policy cleanup");
        managed=false;
        Do(hp,Plan.Isolate,1,0);
        using(var h=Registry.CurrentUser.CreateSubKey(key))using(var k=h.OpenSubKey(policy))
            Assert(k.GetValue("HomepageLocation")==null&&(int)k.GetValue("RestoreOnStartup")==4&&k.GetValue("NewTabPageLocation")!=null,"remove only approved URL");
        Do(Stored().Single(),Plan.Restore,1,0);
        Assert(RegWork.Hash(RegWork.Capture(hp.Reg))==hp.Hash,"exact navigation value restoration");
        using(var h=Registry.CurrentUser.CreateSubKey(key))using(var k=h.OpenSubKey(policy,true))k.SetValue("HomepageLocation","https://example.com");
        Do(hp,Plan.Isolate,0,1);
        Assert(Stored().Count==0,"changed navigation address preserved");
        var app=new Row{Name="app",Remove=new Removal{Exe=target},ProgramFile=target};
        Assert(!Scanner.RegisteredStill(app),"missing local uninstaller and app detected without rescan");
        File.WriteAllText(target,"returned");
        Assert(Scanner.RegisteredStill(app),"existing program retained after wizard exit");
    }
    static void DiscoveryChecks(){
        var dir=Path.Combine(home,@"模拟D盘\Program Files (x86)\360\360Safe");
        Directory.CreateDirectory(dir);
        var program=Path.Combine(dir,"360Safe.exe");
        var wizard=Path.Combine(dir,"uninst.exe");
        var simulated=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"MockWizard.exe");
        File.Copy(simulated,program);File.Copy(simulated,wizard);
        File.WriteAllText(Path.Combine(dir,"test-only-marker"),"QingLi simulated application");
        string marker=Path.Combine(dir,"wizard-opened");
        string link=Path.Combine(home,"模拟D盘","360安全卫士.lnk");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic l=shell.CreateShortcut(link);
        l.TargetPath=program;l.WorkingDirectory=dir;l.Arguments="--extra-test-argument";l.Save();
        Marshal.FinalReleaseComObject(l);Marshal.FinalReleaseComObject(shell);
        Assert(Sys.Eq.Equals(Shortcut.Read(link),program),"real .lnk points to program in nested Program Files (x86)");
        string bad=Path.Combine(home,"模拟D盘","corrupt.lnk");
        File.WriteAllBytes(bad,new byte[90]);
        Assert(Shortcut.Read(bad)=="","invalid .lnk ignored");
        string loose=Path.Combine(home,@"模拟D盘\自定义\应用\测试\偏深目录\便携");
        Directory.CreateDirectory(loose);File.Copy(simulated,Path.Combine(loose,"Demo.exe"));
        var fast=new Scanner((n,msg)=>{},CancellationToken.None);fast.TestFiles(Path.GetDirectoryName(link),false);
        var row=fast.TestItems().Single(r=>r.Name=="360安全卫士");
        Assert(row.ProgramFile==program && row.Unregistered && row.Links.Count==1,"live unregistered launch target listed");
        Assert(row.Remove!=null&&row.Remove.Exe==wizard && row.Remove.Args=="","uses adjacent uninstall executable, never shortcut arguments");
        Assert(!File.Exists(marker),"no scan time execution");
        var deepScan=new Scanner((n,msg)=>{},CancellationToken.None);deepScan.TestFiles(Path.GetDirectoryName(link),true);
        Assert(deepScan.TestItems().Any(r=>r.ProgramFile==Path.Combine(loose,"Demo.exe")&&r.Remove==null),"deep scan finds standalone app without uninstaller");
        Assert(deepScan.TestItems().Count(r=>r.ProgramFile==program)==1,"shortcut and binary deduplicated");
        Assert(!Removal.LooksLike("setup.exe")&&!Removal.LooksLike("360safe.exe")&&Removal.LooksLike("unins000.exe"),"only dedicated uninstall names");
        string code="{717A2987-CF32-4D52-810D-3846265DB92D}";
        Assert(Removal.MsiId("MsiExec.exe /I"+code,code,true)==code,"MSI product GUID recognized");
        Assert(Removal.MsiId("msiexec /x "+code+" & calc",code,true)==""&&Removal.MsiId("msiexec /x "+code,Guid.NewGuid().ToString("B"),true)=="","MSI foreign identifier and appended commands rejected");
        var spot=new RegSpot(false,false,Rules.Un+@"\SimulatedWizard");
        Removal registered;
        using(var h=spot.Hive())using(var k=h.CreateSubKey(spot.Key)){
            k.SetValue("DisplayName","Test Wizard");
            k.SetValue("UninstallString","\""+wizard+"\" /S");
            Assert(Removal.Registered(spot,k,"Test Wizard")==null,"silent option rejected");
            k.SetValue("UninstallString","\""+wizard+"\" & echo no");
            Assert(Removal.Registered(spot,k,"Test Wizard")==null,"shell operators rejected");
            k.SetValue("UninstallString","\""+wizard+"\"");
            registered=Removal.Registered(spot,k,"Test Wizard");
            Assert(registered!=null&&registered.Exe==wizard,"quoted registry executable");
            k.SetValue("UninstallString","\""+program+"\"");
            bool stopped=false;try{registered.ConfirmBinding();}catch{stopped=true;}
            Assert(stopped,"changed uninstall registration rejected");
            k.SetValue("UninstallString","\""+wizard+"\"");
            k.SetValue("NoRemove",1);
            Assert(Removal.Registered(spot,k,"Test Wizard")==null,"respect NoRemove");
            k.DeleteValue("NoRemove");
        }
        if(!Sys.Admin){
            row.Remove.Inspect();
            Assert(!row.Remove.Verified&&!File.Exists(marker),"unsigned sample explicitly marked, no execution at review");
            using(var proc=row.Remove.Start()){Assert(proc.WaitForExit(8000)&&proc.ExitCode==0,"launch local test wizard directly");}
            Assert(File.ReadAllText(marker)=="uninst.exe","test wizard executed, main application did not");
            File.Delete(marker);
            registered.Inspect();
            using(var proc=registered.Start()){Assert(proc.WaitForExit(8000)&&proc.ExitCode==0,"registered route launches test wizard");}
            Assert(File.ReadAllText(marker)=="uninst.exe","registered route verified");
            File.Delete(marker);
            File.AppendAllText(wizard,"change");
            bool blocked=false;try{row.Remove.Start();}catch{blocked=true;}
            Assert(blocked&&!File.Exists(marker),"executable change blocked after preview");
        }
    }
    static void BrandChecks(){
        foreach(string n in new[]{"360安全卫士","360极速浏览器X","Qihoo 360 Technology","360se6","360sd","360tray.exe","2345王牌浏览器","QQBrowser","SogouExplorer","Liebao","快压","UC浏览器","鲁大师","360DrvMgr","夸克浏览器","360 Chrome","360seURL","360 安全卫士"})
            Assert(Sys.Cat(n)!="","match "+n);
        foreach(string n in new[]{"Fusion 360 Education Edition","Autodesk Fusion 360","Norton 360","版本 1.0.2345.0","WallpaperEngine","Google Chrome","Microsoft Edge","firefox.exe","NVIDIA 536.00"})
            Assert(Sys.Cat(n)=="","ignore "+n);
    }
    static void ScanChecks(){
        using(var hive=Registry.CurrentUser.CreateSubKey(key)){
            using(var k=hive.CreateSubKey(Rules.Un+@"\fake360")){k.SetValue("DisplayName","360安全浏览器");k.SetValue("SystemComponent",1);}
            using(var k=hive.CreateSubKey(@"Software\360safe"))k.SetValue("id",24);
            using(var k=hive.CreateSubKey(@"Software\2345"))k.SetValue("id",24);
            foreach(string name in new[]{"360se","360chrome","360chromex","360"})
                using(var k=hive.CreateSubKey(@"Software\"+name))k.SetValue("id",24);
            using(var k=hive.CreateSubKey(@"Software\Quark\Extensions"))k.SetValue("val","sample");
            foreach(string n in new[]{"360Safe.ext.1","360SeSES","QuarkHTML","360ChromeHTML","360seURL","360sePDF","360seDoc","360seExisting"}){
                string exe=Path.Combine(home,"non existent","360se.exe");
                if(n=="360seExisting")exe=typeof(Fixture).Assembly.Location;
                if(n=="360seDoc")exe=@"\\server\disk\a.exe";
                using(var k=hive.CreateSubKey(Rules.Classes+n+@"\shell\open\command")){
                    k.SetValue("","\""+exe+"\" \"%1\"");
                    if(n=="360sePDF")k.SetValue("DelegateExecute","example");
                }
            }
            using(var k=hive.CreateSubKey(Rules.Clients+@"360Chrome.exe\shell\open\command"))k.SetValue("","\""+Path.Combine(home,"missing.exe")+"\"");
            using(var k=hive.CreateSubKey(Rules.Classes+@"360ChromeHTML\shell\print\command"))k.SetValue("","\""+typeof(Fixture).Assembly.Location+"\"");
            using(var k=hive.CreateSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice"))k.SetValue("ProgId","360seURL");
            using(var k=hive.CreateSubKey(Rules.AP+"360se.exe"))k.SetValue("",Path.Combine(home,"360se.exe"));
            using(var k=hive.CreateSubKey(Rules.CV+"Run"))k.SetValue("missingDemo","\""+Path.Combine(home,"missing.exe")+"\" -test");
        }
        var temp=Rules.Standard().First();
        FileAt(temp,"keep.txt");FileAt(temp,"remove.tmp");FileAt(temp,"recent.tmp");
        File.SetLastWriteTimeUtc(Path.Combine(temp.Path,"recent.tmp"),DateTime.UtcNow);
        var root=Rules.Residues().First(r=>r.Name=="2345" && r.Path.StartsWith(Sys.Local+"\\"));
        FileAt(root,"old.dll");FileAt(root,@"User Data\Default\about.dll");FileAt(root,"family.docx");FileAt(root,@"Downloads\setup.exe");
        var s=new Scanner((i,msg)=>{},CancellationToken.None);
        s.TestRun();
        var rows=s.TestItems();
        Assert(rows.Any(r=>r.Name=="360安全浏览器"&&(r.Tags&Tag.Hidden)!=0&&!r.Can),"hidden app read-only");
        Assert(rows.Any(r=>r.Name=="360se"&&!r.Can&&r.Why.Contains("360安全浏览器")),"installed product blocked with evidence");
        Assert(rows.Any(r=>r.Name=="360safe"&&r.Can),"separate 360 security from browser");
        Assert(rows.Any(r=>r.Name=="360chrome"&&r.Can)&&rows.Any(r=>r.Name=="360chromex"&&r.Can),"other 360 browsers offered separately");
        Assert(rows.Any(r=>r.Name=="360"&&!r.Can),"shared 360 key protected");
        foreach(string name in new[]{"Quark","360Safe.ext.1","360SeSES","QuarkHTML","360Chrome.exe"}){
            Row row=rows.Single(x=>x.Name==name);
            Assert(row.Can&&row.Op==Op.Key && (name=="Quark"||row.Missing),"can remove "+name);
            Do(row,Plan.Isolate,1,0);
            using(var hive=Registry.CurrentUser.CreateSubKey(key))
            using(var k=hive.OpenSubKey(row.Reg.Key))Assert(k==null,"deleted sample "+name);
            Do(Stored().Single(),Plan.Restore,1,0);
            Assert(row.Hash==RegWork.Hash(RegWork.Capture(row.Reg)),"restored exactly "+name);
        }
        foreach(string name in new[]{"360seURL","360sePDF","360seDoc","360seExisting","360ChromeHTML"})
            Assert(rows.Any(r=>r.Name==name&&!r.Can),"preserve default / delegate / remote / present / other handler "+name);
        Row pending=rows.Single(r=>r.Name=="360SeSES");
        string live=Path.Combine(home,"non existent","360se.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(live));File.WriteAllText(live,"back");
        Do(pending,Plan.Isolate,0,1);
        Assert(Stored().Count==0 && pending.Hash==RegWork.Hash(RegWork.Capture(pending.Reg)),"reappeared association target rechecked");
        File.Delete(live);
        using(var hive=Registry.CurrentUser.CreateSubKey(key))
            using(var k=hive.CreateSubKey(Rules.CV+@"Explorer\FileExts\.ses\UserChoice"))k.SetValue("ProgId","360SeSES");
        Do(pending,Plan.Isolate,0,1);
        Assert(Stored().Count==0,"changed default rechecked");
        foreach(string path in new[]{Rules.Classes+"http",Rules.Classes+"exefile",Rules.Classes+@".exe",Rules.Classes+@"360se\shell",Rules.Classes+"Folder",Rules.Clients+"IEXPLORE.EXE",Rules.Classes+"360se..123",Rules.Classes+"CLSID"})
            Assert(!Rules.AllowSpot(new RegSpot(false,false,path)),"deny "+path);
        Assert(Rules.Residues().Any(r=>r.Name=="Quark" && r.Brand=="夸克浏览器"),"Quark folder covered");
        Assert(!Rules.AllowFile(Mode.Leftover,@"360安全浏览器下载\setup.exe")&&!Rules.AllowFile(Mode.Leftover,@"夸克网盘\setup.exe"),"protect named download and cloud folders");
        using(var h=Registry.CurrentUser.CreateSubKey(key)){
            using(var k=h.CreateSubKey(Rules.Un+@"\360w"))k.SetValue("DisplayName","360安全卫士");
            using(var k=h.CreateSubKey(Rules.Un+@"\Quark"))k.SetValue("DisplayName","夸克浏览器");
        }
        Assert(Rules.AllowFile(Mode.Leftover,@"360安全浏览器下载\setup.exe",true),"legacy backups retain restore access");
        var second=new Scanner((i,msg)=>{},CancellationToken.None);
        second.TestRun();
        Assert(second.TestItems().Any(r=>r.Name=="360safe"&&!r.Can&&r.Why.Contains("360安全卫士")),"active 360 security protects its key");
        Assert(second.TestItems().Any(r=>r.Name=="Quark"&&!r.Can&&r.Why.Contains("夸克浏览器")),"installed Quark protects its key");
        Assert(rows.Any(r=>r.Name=="2345"&&r.Op==Op.Key&&r.Can),"uninstalled registry eligible");
        Assert(rows.Any(r=>r.Name=="360se.exe"&&r.Op==Op.Key),"orphan app paths");
        Assert(rows.Any(r=>r.Name=="missingDemo"&&r.Op==Op.Value),"orphan startup");
        Assert(rows.Any(r=>r.Area==null?false:r.Area.Path==temp.Path && r.Parts.Count==1&&r.Parts[0].Path=="remove.tmp"),"age and extension filter");
        Assert(rows.Any(r=>r.Area==null?false:r.Area.Path==root.Path&&r.Parts.Count==1&&r.Parts[0].Path=="old.dll"),"profile/downloads/docs preserved");
        Assert(!rows.Any(r=>r.Pick),"no preselection");
    }
    static void Files(){
        var a=Rules.Standard().First();
        var ps=new List<Piece>{FileAt(a,"abc.tmp"),FileAt(a,@"子目录\测试.log")};
        string file=Path.Combine(a.Path,ps[0].Path),file2=Path.Combine(a.Path,ps[1].Path);
        var r=new Row{Name="缓存",Place=a.Path,Op=Op.Files,Area=a,Parts=ps};
        Do(r,Plan.Isolate,2,0);
        Assert(!File.Exists(file)&&!File.Exists(file2)&&Stored().Single().Parts.Count==2,"move to vault and reload");
        var saved=Stored().Single();
        string index=Path.Combine(saved.Backup.Dir,"record.bin");
        byte[] record=File.ReadAllBytes(index);var edited=(byte[])record.Clone();edited[edited.Length-1]^=1;
        File.WriteAllBytes(index,edited);Do(saved,Plan.Purge,0,1);
        Assert(Directory.GetFiles(saved.Backup.Dir).Length==3,"damaged index blocks purge");
        File.WriteAllBytes(index,record);
        File.WriteAllText(file,"new");
        Do(Stored().Single(),Plan.Restore,1,1);
        Assert(File.ReadAllText(file)=="new"&&File.Exists(file2)&&Stored().Single().Parts.Count==1,"restore never overwrites");
        File.Delete(file);Do(Stored().Single(),Plan.Restore,1,0);
        Assert(File.ReadAllText(file)=="旧缓存abc.tmp"&&Stored().Count==0,"retry after conflict");
        File.AppendAllText(file,"changed");
        using(var f=new FileStream(file2,FileMode.Open,FileAccess.Read,FileShare.None))Do(r,Plan.Isolate,0,2);
        Assert(File.Exists(file)&&File.Exists(file2)&&Stored().Count==0,"changed and locked files skipped");
        string hl=Path.Combine(home,"second-link");
        if(CreateHardLink(hl,file2,IntPtr.Zero)){
            Do(r,Plan.Isolate,0,2);Assert(File.Exists(file2),"hard link skipped");File.Delete(hl);
        }
        Do(r,Plan.Isolate,1,1);Do(Stored().Single(),Plan.Purge,1,0);
        Assert(Stored().Count==0 && !File.Exists(file2) && File.Exists(file),"only staged files purged");
        Assert(!Rules.AllowFile(Mode.Temp,@"..\x.tmp")&&!Rules.AllowFile(Mode.Temp,@"C:\a.tmp")&&!Rules.AllowRoot(new Root(home,"test",Mode.Temp)),"deny traversal or unknown root");
        Assert(!Rules.AllowFile(Mode.Leftover,@"User Data\Default\tmp.dll")&&!Rules.AllowFile(Mode.Leftover,@"Downloads\my.exe")&&!Rules.AllowFile(Mode.Leftover,@"data.pdf"),"profile and document safety");
        Assert(!Sys.MissingExe(@"\\server\share\foo.exe")&&!Sys.MissingExe(Path.Combine(Sys.Win,"missing.exe"))&&!Sys.MissingExe("ghost.exe"),"remote, Windows and relative paths rejected");
    }
    static void RegistryChecks(){
        var spot=new RegSpot(false,false,@"Software\360se6");
        using(var h=spot.Hive())using(var k=h.CreateSubKey(spot.Key)){
            k.SetValue("","默认");k.SetValue("int",999);k.SetValue("bin",new byte[]{0,255});k.SetValue("long",123456789101L,RegistryValueKind.QWord);
            k.SetValue("path","%LOCALAPPDATA%",RegistryValueKind.ExpandString);k.SetValue("multi",new[]{"测试","test"});
            using(var c=k.CreateSubKey("子键"))c.SetValue("empty",new byte[0]);
        }
        var row=Reg(spot);var original=RegWork.Capture(spot);
        using(var h=spot.Hive())using(var k=h.OpenSubKey(spot.Key,true))k.SetValue("changed",1);
        Do(row,Plan.Isolate,0,1);Assert(Stored().Count==0,"changed registry refused");
        using(var h=spot.Hive())using(var k=h.OpenSubKey(spot.Key,true))k.DeleteValue("changed");
        Do(row,Plan.Isolate,1,0);
        using(var h=spot.Hive()){using(var k=h.OpenSubKey(spot.Key))Assert(k==null,"only simulated key removed");using(var k=h.CreateSubKey(spot.Key))k.SetValue("keep",1);}
        Do(Stored().Single(),Plan.Restore,0,1);
        using(var h=spot.Hive()){using(var k=h.OpenSubKey(spot.Key))Assert(k.GetValue("keep").ToString()=="1","existing key preserved");h.DeleteSubKeyTree(spot.Key);}
        Do(Stored().Single(),Plan.Restore,1,0);
        Assert(original.SequenceEqual(RegWork.Capture(spot))&&Stored().Count==0,"exact registry roundtrip");
        var value=new RegSpot(false,false,Rules.CV+"Run","Demo");
        using(var h=value.Hive())using(var k=h.CreateSubKey(value.Key)){k.SetValue("Demo","\""+Path.Combine(home,"missing.exe")+"\" -start");k.SetValue("Other",1);}
        var rv=Reg(value);Do(rv,Plan.Isolate,1,0);
        using(var h=value.Hive())using(var k=h.OpenSubKey(value.Key))Assert(k.GetValue("Demo")==null && k.GetValue("Other")!=null,"startup neighbors preserved");
        Do(Stored().Single(),Plan.Restore,1,0);Assert(RegWork.Hash(RegWork.Capture(value))==rv.Hash,"single value restored");
        File.WriteAllText(Path.Combine(home,"missing.exe"),"dummy");
        Do(rv,Plan.Isolate,0,1);Assert(Stored().Count==0,"reappeared EXE prevents startup cleanup");File.Delete(Path.Combine(home,"missing.exe"));
        Do(rv,Plan.Isolate,1,0);Do(Stored().Single(),Plan.Purge,1,0);Assert(Stored().Count==0,"registry backup discarded");
        var redirect=new RegSpot(false,true,@"Software\360zip");
        using(var h=redirect.Hive())using(var k=h.CreateSubKey(redirect.Key))k.SetValue("test","wow");
        var rr=Reg(redirect);
        Directory.Move(Bundle.Base(false),Bundle.Base(false)+".off");
        File.WriteAllText(Bundle.Base(false),"do not touch");
        Do(rr,Plan.Isolate,0,1);
        Assert(RegWork.Hash(RegWork.Capture(redirect))==rr.Hash,"backup failure leaves key intact");
        File.Delete(Bundle.Base(false));Directory.Move(Bundle.Base(false)+".off",Bundle.Base(false));
        Do(rr,Plan.Isolate,1,0);Assert(Stored().Single().Backup.Reg.Wow,"WOW flag retained");
        Do(Stored().Single(),Plan.Restore,1,0);Assert(RegWork.Hash(RegWork.Capture(redirect))==rr.Hash,"WOW view roundtrip");
        Assert(!Rules.AllowSpot(new RegSpot(false,false,@"Software\Microsoft"))&&!Rules.AllowSpot(new RegSpot(false,false,Rules.CV+"Run")),"forbid generic registry cleanup");
    }
}
