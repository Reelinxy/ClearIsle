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
    public static readonly string home=Path.Combine(TestPaths.Parent,"sample-"+id);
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
        if(Sys.Env(Environment.SpecialFolder.UserProfile)!=home)throw new Exception("test profile must be the sandbox root");
        if(TestPaths.Create(id)!=home)throw new IOException("Unexpected test folder.");
        try{
            foreach(bool machine in new[]{true,false})foreach(bool wow in new[]{true,false})
                using(var root=new RegSpot(machine,wow,"").Hive())
                    if(!String.Equals(root.Name,@"HKEY_CURRENT_USER\"+key,StringComparison.OrdinalIgnoreCase))
                        throw new Exception("Refusing to run tests outside the temporary registry root.");
            Files();RegistryChecks();BrandChecks();ScanChecks();DiscoveryChecks();RelationChecks();SpaceChecks();FolderChecks();NewChecks();RemovalReviewChecks();
            HistoryChecks.Run();
            Console.WriteLine("ALL "+pass+" PASSED");
        }catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;
        }finally{
            if(key=="Software\\QingLi_Test_"+id)Registry.CurrentUser.DeleteSubKeyTree(key,false);
            if(TestPaths.Owns(home,id))Directory.Delete(home,true);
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
    public static void Link(string path,string target,string args){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        dynamic sh=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic l=sh.CreateShortcut(path);l.TargetPath=target;l.Arguments=args;l.WorkingDirectory=Path.GetDirectoryName(target);l.Save();
        Marshal.FinalReleaseComObject(l);Marshal.FinalReleaseComObject(sh);
    }
    static Scanner Fresh(){return new Scanner((n,t)=>{},CancellationToken.None);}
    static Row LinkCheck(string link){
        var s=Fresh();s.TestFiles(Path.GetDirectoryName(link),false);
        return s.TestItems().Single(x=>x.Place==link&&x.Kind=="浏览器快捷方式");
    }
    static string ShellArguments(string link){
        dynamic sh=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic l=sh.CreateShortcut(link);string result=l.Arguments;
        Marshal.FinalReleaseComObject(l);Marshal.FinalReleaseComObject(sh);
        return result;
    }
    static void BrowserLinkChecks(string path,string chrome,Row row){
        Assert(row.CanRepair&&!row.Pick,"browser link eligible: "+row.Detail);
        byte[] before=File.ReadAllBytes(path);
        Do(row,Plan.Isolate,1,0);
        var backup=Stored().Single();
        Assert(backup.LinkRepair&&backup.Backup.Data.SequenceEqual(before)&&ShellArguments(path)==""&&Shortcut.Read(path)==chrome,"remove URL only, verified by Windows");
        Do(backup,Plan.Restore,1,0);
        Assert(File.ReadAllBytes(path).SequenceEqual(before)&&Stored().Count==0,"restore browser link byte for byte");
        const string flags="--profile-directory=\"Profile 1\" --incognito";
        Link(path,chrome,"--profile-directory=\"Profile 1\" \"https://news.example.org/start?keep=private\" --incognito");
        var candidate=LinkCheck(path);
        Assert(candidate.CanRepair&&!candidate.Description.Contains("private")&&candidate.BrowserHost=="news.example.org","non-listed host recognized, query not disclosed");
        File.SetAttributes(path,FileAttributes.ReadOnly);
        try{Do(candidate,Plan.Isolate,0,1);Assert(Stored().Count==0&&!LinkCheck(path).CanRepair,"read-only link retained");}
        finally{File.SetAttributes(path,FileAttributes.Normal);}
        managed=true;
        try{Do(candidate,Plan.Isolate,0,1);Assert(!LinkCheck(path).CanRepair&&Stored().Count==0,"managed browser shortcut protected");}
        finally{managed=false;}
        Do(candidate,Plan.Isolate,1,0);
        Assert(Shortcut.Arguments(path)==flags&&ShellArguments(path)==flags&&Shortcut.Read(path)==chrome,"profile switches and target preserved");
        backup=Stored().Single();
        Link(path,chrome,"https://changed.example.org/");
        Do(backup,Plan.Restore,0,1);
        Assert(Stored().Count==1&&ShellArguments(path)=="https://changed.example.org/","never overwrite a changed shortcut");
        Do(backup,Plan.Purge,1,0);
        Do(candidate,Plan.Isolate,0,1);
        Assert(Stored().Count==0&&Shortcut.Arguments(path)=="https://changed.example.org/","changed-before-write link skipped");
        foreach(string a in new[]{"--app=https://site.example.com","https://one.example.org https://two.example.org","--unknown https://example.org","--app-id=abc https://example.org","\"https://example.org"}){
            Link(path,chrome,a);
            Assert(!LinkCheck(path).CanRepair,"special or ambiguous launch preserved");
        }
        Link(path,chrome,"https://www.2345.com/");
    }
    static void BrowserProfileChecks(string webLink,string chrome){
        string chromeDir=Path.Combine(Sys.Local,@"Google\Chrome\User Data\Profile 12");
        string edge=Path.Combine(Sys.Local,@"Microsoft\Edge\User Data\Default");
        string extension=Path.Combine(chromeDir,"Extensions",new string('a',32));
        Directory.CreateDirectory(Path.Combine(extension,"10.1_0"));
        Directory.CreateDirectory(Path.Combine(extension,"9.5_0"));
        Directory.CreateDirectory(edge);
        string protectedFile=Path.Combine(chromeDir,"Secure Preferences"),prefs=Path.Combine(chromeDir,"Preferences");
        const string json=@"{""homepage"":""https://www.2345.com/?private=do-not-show"",""homepage_is_newtabpage"":true,""session"":{""startup_urls"":[""https://work.example.org/news?private=demo"",""https://work.example.org/test"",""file:///a"",""javascript:alert(1)""]}}";
        File.WriteAllText(protectedFile,json);
        File.WriteAllText(prefs,@"{""homepage"":""https://www.2345.com/?private=duplicate""}");
        File.WriteAllText(Path.Combine(edge,"Preferences"),@"{""session"":{""restore_on_startup"":4,""startup_urls"":[""https://edge.example.com/""]}}");
        File.WriteAllText(Path.Combine(extension,"9.5_0","manifest.json"),@"{""name"":""old""}");
        File.WriteAllText(Path.Combine(extension,"10.1_0","manifest.json"),@"{""name"":""new"",""chrome_url_overrides"":{""newtab"":""home.html""},""chrome_settings_overrides"":{""homepage"":""https://example.com/"",""startup_pages"":[""https://example.com/""],""search_provider"":{""name"":""local""}}}");
        var other=new Row{Name="other",Op=Op.Key,Pick=true};
        var result=Fresh().RefreshBrowser(new List<Row>{other},new[]{webLink});
        var profile=result.Where(x=>x.Kind=="浏览器偏好").ToList();
        Assert(profile.Count==3&&profile.All(x=>!x.Can&&!x.Description.Contains("private")),"preferences include protected store without query strings, duplicates or non-web URLs");
        Assert(profile.Any(x=>x.BrowserPage=="chrome://settings/onStartup")&&profile.Any(x=>x.BrowserPage=="edge://settings/startHomeNTP")&&profile.Any(x=>x.BrowserPage=="chrome://settings/appearance"&&x.Why.Contains("未生效")),"browser-specific guidance and inactive setting caveat");
        var ext=result.Single(x=>x.Kind=="浏览器扩展");
        Assert(ext.Name=="new"&&ext.BrowserCheck&&ext.BrowserPage=="chrome://extensions"&&ext.Why.Contains("新标签页")&&ext.Why.Contains("启动页")&&ext.Why.Contains("搜索引擎"),"extension overrides use newest numeric version without claiming activation");
        var link=result.Single(x=>x.Op==Op.BrowserLink);link.Pick=true;
        var refreshed=Fresh().RefreshBrowser(result,new string[0]);
        Assert(refreshed.Single(x=>x.Op==Op.BrowserLink).Pick&&refreshed.Contains(other)&&other.Pick,"targeted web refresh preserves checked items");
        Link(webLink,chrome,"--incognito");
        refreshed=Fresh().RefreshBrowser(refreshed,new string[0]);
        Assert(!refreshed.Any(x=>x.Op==Op.BrowserLink)&&refreshed.Count(x=>x.Kind=="浏览器扩展")==1&&File.ReadAllText(protectedFile)==json,"external link repair reflected, protected profile file untouched");
        File.WriteAllText(prefs,"{broken");
        var changed=Fresh();changed.RefreshBrowser(refreshed,new string[0]);
        Assert(changed.BrowserWarnings>0,"malformed preference reads are reported");
        Link(webLink,chrome,"https://www.2345.com/");
    }
    static void NewChecks(){
        Assert(!LinkRules.AllowedParent(Path.Combine(Path.GetPathRoot(home),@"Users\AnotherFixtureUser\Desktop"),false),"another user profile remains excluded from shortcut actions");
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
        BrowserLinkChecks(webLink,chrome,check.TestItems().Single(x=>x.Kind=="浏览器快捷方式"));
        BrowserProfileChecks(webLink,chrome);
        string policy=@"Software\Policies\Google\Chrome";
        using(var h=Registry.CurrentUser.CreateSubKey(key))using(var k=h.CreateSubKey(policy)){
            k.SetValue("HomepageLocation","https://www.2345.com/welcome");
            k.SetValue("NewTabPageLocation","https://example.net/");
            k.SetValue("RestoreOnStartup",4);
            using(var urls=k.CreateSubKey("RestoreOnStartupURLs"))urls.SetValue("1","https://hao123.com/");
            using(var ext=k.CreateSubKey("ExtensionInstallForcelist"))ext.SetValue("1","blocked");
        }
        var audit=Fresh();audit.TestBrowser();var results=audit.TestItems();
        Assert(results.Count(x=>x.CanRepair)==3&&results.All(x=>x.BrowserCheck&&!x.Pick),"eligible sites are never preselected");
        Assert(!BrowserAudit.WebAddress("javascript:alert(1)")&&!BrowserAudit.WebAddress("file:///test")&&!BrowserAudit.WebAddress("https://user@example.net")&&!BrowserAudit.WebAddress("https://site.test/\0spoof"),"reject non-web, hidden and credential URLs");
        Assert(new RegSpot(true,true,policy,"HomepageLocation").EditorPath==@"HKEY_LOCAL_MACHINE\Software\Policies\Google\Chrome","machine policies use shared Regedit path");
        Assert(new RegSpot(true,true,@"Software\360Safe").EditorPath==@"HKEY_LOCAL_MACHINE\Software\WOW6432Node\360Safe","32-bit vendor keys use redirected path");
        Assert(!Rules.AllowSpot(new RegSpot(false,false,policy,"RestoreOnStartup"))&&!Rules.AllowSpot(new RegSpot(false,false,policy+@"\ExtensionInstallForcelist","1")),"no removal of startup mode or enforced extensions");
        var hp=results.Single(x=>x.Name.Contains("主页按钮"));
        managed=true;
        Do(hp,Plan.Isolate,0,1);Assert(Stored().Count==0,"organization management blocks policy cleanup");
        var blocked=Fresh();blocked.TestBrowser();
        Assert(blocked.TestItems().All(r=>!r.CanRepair&&r.RegistrySource!=null&&r.Reg==null),"managed PC shows locations without granting writes");
        managed=false;
        Do(hp,Plan.Isolate,1,0);
        using(var h=Registry.CurrentUser.CreateSubKey(key))using(var k=h.OpenSubKey(policy))
            Assert(k.GetValue("HomepageLocation")==null&&(int)k.GetValue("RestoreOnStartup")==4&&k.GetValue("NewTabPageLocation")!=null,"remove only approved URL");
        Do(Stored().Single(),Plan.Restore,1,0);
        Assert(RegWork.Hash(RegWork.Capture(hp.Reg))==hp.Hash,"exact navigation value restoration");
        using(var h=Registry.CurrentUser.CreateSubKey(key))using(var k=h.OpenSubKey(policy,true))k.SetValue("HomepageLocation","https://example.com");
        Do(hp,Plan.Isolate,0,1);
        Assert(Stored().Count==0,"changed navigation address preserved");
        string edge=@"Software\Policies\Microsoft\Edge\Recommended";
        string custom="https://odd-start.example.org/?private=test";
        using(var h=Registry.CurrentUser.CreateSubKey(key))using(var k=h.CreateSubKey(edge)){
            k.SetValue("HomepageLocation","file:///local");
            k.SetValue("NewTabPageLocation",123);
            using(var urls=k.CreateSubKey("RestoreOnStartupURLs")){
                urls.SetValue("1",custom);
                urls.SetValue("2","https://keep.example.org/");
                urls.SetValue("other","https://blocked.example.org/");
            }
        }
        var demo=Fresh();demo.TestBrowser();
        var sites=demo.TestItems();
        var address=sites.Single(x=>x.Name.Contains("odd-start.example.org"));
        Assert(address.CanRepair&&!address.Pick&&!address.Description.Contains("private")&&address.LocationSpot.EditorPath==@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Edge\Recommended\RestoreOnStartupURLs","custom recommended startup site with correct location and redaction");
        Assert(sites.Count(x=>x.RegistrySource.Key.StartsWith(edge)&&x.CanRepair)==2,"ignore wrong types, non-http and non-index list values");
        var keep=sites.Single(x=>x.Name.Contains("keep.example.org"));keep.Pick=true;
        var unrelated=new Row{Tags=Tag.Junk,Pick=true,Op=Op.Files,Name="test cache"};sites.Add(unrelated);
        Do(address,Plan.Isolate,1,0);
        var after=Fresh().RefreshChanges(sites,new[]{address},Plan.Isolate);
        Assert(!after.Any(x=>x.PolicyRow&&x.Name.Contains("odd-start"))&&after.Contains(unrelated)&&unrelated.Pick&&after.Any(x=>x.PolicyRow&&x.Pick&&x.Name.Contains("keep.example.org")),"targeted policy refresh keeps unrelated picks");
        var saved=Stored().Single();
        managed=true;Do(saved,Plan.Restore,0,1);managed=false;
        Assert(Stored().Count==1,"protected restore leaves backup intact");
        using(var h=Registry.CurrentUser.CreateSubKey(key))using(var k=h.OpenSubKey(edge+@"\RestoreOnStartupURLs",true)){
            Assert(k.GetValue("1")==null&&(string)k.GetValue("2")=="https://keep.example.org/"&&k.GetValue("other")!=null,"only the chosen list value removed");
            k.SetValue("1","https://rewritten.example.org/");
            k.SetValue("2","https://changed.example.org/");
        }
        var again=Fresh().RefreshPolicies(after);
        Assert(again.Any(x=>x.Name.Contains("rewritten.example.org"))&&!again.Any(x=>x.PolicyRow&&x.Pick),"detect rewritten sites and drop stale selection");
        Do(saved,Plan.Restore,0,1);
        using(var h=Registry.CurrentUser.CreateSubKey(key))using(var k=h.OpenSubKey(edge+@"\RestoreOnStartupURLs",true)){
            Assert((string)k.GetValue("1")=="https://rewritten.example.org/","restore never overwrites new site");
            k.DeleteValue("1");
        }
        Do(saved,Plan.Restore,1,0);
        var back=Fresh().RefreshChanges(again,new[]{saved},Plan.Restore);
        Assert(back.Any(x=>x.CanRepair&&x.Name.Contains("odd-start")&&x.Hash==address.Hash)&&Stored().Count==0,"restored exact address is visible again");
        var app=new Row{Name="app",Remove=new Removal{Exe=target},ProgramFile=target};
        Assert(Scanner.RemovalEvidence(app)=="","missing local uninstaller and app detected without rescan");
        app.Registered=true;
        Assert(Scanner.RemovalEvidence(app).Contains("无法核对"),"registration with no source stays pending");
        app.Registered=false;
        app.Remove.AppFile=@"\\server\share\test.exe";
        Assert(Scanner.RemovalEvidence(app).Contains("未知"),"unverifiable app path stays pending");
        app.Remove.AppFile="";
        File.WriteAllText(target,"returned");
        Assert(Scanner.RemovalEvidence(app).Contains("主程序仍在"),"existing program retained after wizard exit");
    }
    public static bool simulateIncomplete;
    static void RemovalReviewChecks(){
        var root=Rules.Residues().Single(a=>a.Name=="QuarkPC"&&Sys.Eq.Equals(Path.GetDirectoryName(a.Path),Sys.Roam));
        Directory.CreateDirectory(root.Path);
        var item=new Row{Tags=Tag.App,Name="夸克浏览器",ProgramFile=Path.Combine(home,@"gone\Quark.exe"),
            Remove=new Removal{Exe=Path.Combine(home,@"gone\Uninstall.exe")}};
        var reg=new RegSpot(false,false,@"Software\QuarkPC");
        var safe=new RegSpot(false,false,@"Software\LiebaoBrowser");
        var run=new RegSpot(false,false,Rules.CV+"Run","GoneQuark");
        using(var h=reg.Hive()){
            using(var k=h.CreateSubKey(reg.Key))k.SetValue("Demo","v");
            using(var k=h.CreateSubKey(safe.Key))k.SetValue("Demo","v");
            using(var k=h.CreateSubKey(run.Key))k.SetValue(run.Value,"\""+item.ProgramFile+"\"");
        }
        var unrelated=new Row{Tags=Tag.Reg,RegistrySource=safe,Name="LiebaoBrowser",Place=safe.Label,Pick=true,Op=Op.Key};
        var prior=new Row{Tags=Tag.Reg,Kind="启动项",RegistrySource=run,Place=run.Label};
        var scan=Fresh();
        var next=scan.RefreshRemoval(new List<Row>{item,unrelated,prior},item);
        var group=scan.RelatedAfterRemoval;
        Assert(group.Any(x=>x.Place==root.Path&&!x.Can)&&group.Any(x=>x.Place==reg.Label&&!x.Can),"remaining installation protects matching roots during followup");
        using(var sandbox=Registry.CurrentUser.OpenSubKey(key,true)){
            sandbox.DeleteSubKey(Rules.Un+@"\Quark");
        }
        scan=Fresh();
        next=scan.RefreshRemoval(new List<Row>{item,unrelated,prior},item);
        group=scan.RelatedAfterRemoval;
        Assert(!next.Contains(item)&&!next.Contains(prior)&&next.Contains(unrelated)&&unrelated.Pick,"targeted refresh keeps unrelated selections");
        Assert(group.Any(x=>x.Place==run.Label&&x.Missing)&&group.Any(x=>x.Place==root.Path&&x.Whole)&&group.Any(x=>x.Place==reg.Label&&x.Can),"refresh finds known product folder, Run entry and registration");
        Assert(group.All(x=>!x.Pick&&x.Name!="LiebaoBrowser"),"review never checks candidates automatically or mixes products");
        var confirmed=group.First(x=>x.Place==reg.Label);
        var app=new Row{Tags=Tag.App,Name="夸克浏览器",ProgramFile=Path.Combine(home,@"other\Quark.exe")};
        Directory.CreateDirectory(Path.GetDirectoryName(app.ProgramFile));
        File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"MockWizard.exe"),app.ProgramFile);
        var safeItem=Reg(safe);safeItem.Name="LiebaoBrowser";safeItem.Brand=Rules.Brand("LiebaoBrowser");
        var cache=new Row{Op=Op.Files,Area=new Root(home,"cache",Mode.Cache)};
        var picked=new[]{confirmed,safeItem,cache};
        var changed=Fresh().Recheck(picked,new[]{app});
        Assert(changed.Count==1&&changed.ContainsKey(confirmed),"active program blocks only its vendor entry");
        simulateIncomplete=true;
        var unknown=Fresh().Recheck(picked,new Row[0]);
        simulateIncomplete=false;
        Assert(unknown.Count==2&&!unknown.ContainsKey(cache),"incomplete app evidence protects vendors while unrelated cache remains eligible");
        var first=new Log();var applied=new List<Row>();
        Bundle.ProcessBatch(new[]{confirmed,safeItem},Plan.Isolate,new[]{app},first,applied,(n,s)=>{});
        Assert(first.OK==1&&first.Fail==1&&applied.Single()==safeItem&&first.Blocked.ContainsKey(confirmed)
            &&RegWork.Hash(RegWork.Capture(reg))==confirmed.Hash,"skip stale vendor, preserve its registry data, continue the same batch");
        var second=Do(confirmed,Plan.Isolate,1,0);
        Assert(first.Created.Count==1&&second.Created.Count==1&&!first.Created.Overlaps(second.Created),"separate quarantine batches retain only their own backup IDs");
        foreach(var stored in Stored().Where(r=>first.Created.Contains(r.Backup.Dir)||second.Created.Contains(r.Backup.Dir)))Do(stored,Plan.Restore,1,0);
        var names=Relations.ProductRoots(new Row{Name="360 安全卫士",ProgramFile=Path.Combine(home,"360Safe.exe")});
        Assert(names.Contains("360safe")&&!names.Contains("360")&&!names.Contains("360se6"),"suite parent and sibling roots excluded");
        var mixed=Relations.ProductRoots(new Row{Name="360 安全卫士",ProgramFile=Path.Combine(home,"360se.exe")});
        Assert(mixed.Count==0,"ambiguous product identity leaves vendor data alone");
        var keep=new Row{Name="夸克浏览器",ProgramFile=app.ProgramFile,Remove=item.Remove};bool rejected=false;
        try{Fresh().RefreshRemoval(new List<Row>{keep},keep);}catch(IOException){rejected=true;}
        Assert(rejected,"reappearing executable prevents removal review");
    }
    static void RelationChecks(){
        string dir=@"D:\Program Files (x86)\360\360Safe",main=dir+@"\360Safe.exe",link=@"D:\360.lnk";
        var app=new Row{Name="360 安全卫士",Folder=dir,ProgramFile=main,Registered=true,Tags=Tag.App,
            RegistrySource=new RegSpot(true,true,Rules.Un+@"\360Safe"),Links=new List<string>{link+"  →  "+main}};
        var sub=new Row{Name="其他软件",Tags=Tag.App,Folder=dir+@"\Other",ProgramFile=dir+@"\Other\App.exe"};
        var all=new List<Row>{app,sub,
            new Row{Kind="运行进程",Name="360Safe",Place=main,Targets=new[]{main.ToUpperInvariant()}},
            new Row{Kind="系统服务",Name="A",EvidenceSource="service:A",Targets=new[]{dir+@"\helper.exe"}},
            new Row{Kind="隐藏任务",Name="多目标",EvidenceSource=@"\任务",Targets=new[]{dir+@"\helper.exe",main}},
            new Row{Kind="厂商注册表",Name="360Safe",RegistrySource=new RegSpot(true,true,@"Software\360Safe")},
            new Row{Kind="厂商注册表",Name="360se6",Brand="360 / 奇虎",RegistrySource=new RegSpot(true,true,@"Software\360se6")},
            new Row{Kind="系统服务",Name="360Safe",EvidenceSource="other",Targets=new[]{dir+@"Extra\helper.exe"}},
            new Row{Kind="系统服务",Name="360Safe",EvidenceSource="other2",Targets=new[]{dir+@"\Other\helper.exe"}},
            new Row{Kind="系统服务",Name="360Safe",EvidenceSource="other3",Targets=new[]{dir+@"\..\360se6\helper.exe"}},
            new Row{Kind="启动文件夹",Name="启动",EvidenceSource=link,Targets=new[]{main}},
            new Row{Kind="启动项",Name="托盘",RegistrySource=new RegSpot(false,false,Rules.CV+"Run","tray"),Targets=new[]{main},Pick=true},
            new Row{Kind="疑似卸载残留",Name="360Safe",Place=@"D:\ProgramData\360Safe"}};
        var a=Relations.Find(app,all);
        Assert(a.Count==8&&a.Count(x=>x.Level==0)==5&&a.Count(x=>x.Level==1)==1,"mixed evidence sorted and cross-product paths rejected");
        Assert(a.Count(x=>x.CopyPath==link)==1&&a.Single(x=>x.CopyPath==link).Group==2,"startup links counted once");
        Assert(a.Any(x=>x.Level==2&&x.CopyPath==@"HKEY_LOCAL_MACHINE\Software\WOW6432Node\360Safe")&&!a.Any(x=>x.Name=="360se6"),"registry WOW path and distinct 360 products");
        Assert(a.Single(x=>x.Name=="多目标").Level==0&&all.Count(x=>x.Pick)==1,"strongest target wins without affecting picks");
        all.Add(new Row{Name="其他",Tags=Tag.App,Folder=dir,ProgramFile=dir+@"\other.exe"});
        Assert(!Relations.Find(app,all).Any(x=>x.Level==1),"shared application directory does not establish ownership");
        var qq=new Row{Name="腾讯QQ",Tags=Tag.App,ProgramFile=@"D:\Tencent\QQ.exe",Folder=@"D:\Tencent"};
        var samples=new List<Row>{qq,new Row{Kind="运行进程",Name="微信",Place=@"D:\Tencent\Weixin.exe",Targets=new[]{@"D:\Tencent\Weixin.exe"}},
            new Row{Kind="厂商目录",Name="QQBrowser",Place=@"D:\Tencent\QQBrowser"}};
        Directory.CreateDirectory(Path.Combine(Sys.Roam,@"Tencent\QQNT"));
        Directory.CreateDirectory(Path.Combine(Sys.Roam,@"Tencent\Weixin"));
        Assert(Relations.Find(qq,samples).Single().Name==@"Tencent\QQNT","QQ profile excludes Weixin and QQBrowser");
        var wx=new Row{Name="微信",Tags=Tag.App,ProgramFile=@"D:\Tencent\Weixin.exe",Folder=@"D:\Tencent"};
        Assert(Relations.Find(wx,samples).Count==2,"Weixin identifies own profile and direct process");
        var q=new Row{Name="夸克浏览器",Tags=Tag.App,ProgramFile=@"D:\Quark\Quark.exe",Folder=@"D:\Quark"};
        samples.Add(new Row{Kind="厂商目录",Name="Quark",Place=@"D:\ProgramData\Quark"});
        Assert(Relations.Find(q,samples).Single().Level==2,"Quark names alone only provide reference");
        Assert(!Relations.Available(new Row{Tags=Tag.Vault})&&!Relations.Available(new Row{Tags=Tag.App,Kind="快捷方式",Missing=true}),"unrelated or missing app does not have a relationship action");
    }
    static void SpaceChecks(){
        string top=Path.Combine(home,"磁盘统计"),inner=Path.Combine(top,"相册"),inside=Path.Combine(inner,"假期");
        Directory.CreateDirectory(inside);
        string biggest=Path.Combine(inside,"原件.测试"),small=Path.Combine(top,"小文件.测试");
        File.WriteAllBytes(biggest,new byte[31000]);File.WriteAllBytes(small,new byte[1600]);
        File.WriteAllBytes(Path.Combine(inner,"其他"),new byte[700]);
        string vault=Path.Combine(top,"QingLi.Recovery.v1");Directory.CreateDirectory(vault);
        File.WriteAllBytes(Path.Combine(vault,"不可遍历"),new byte[44000]);
        var scan=SpaceReport.Analyze(top,CancellationToken.None,null);
        Assert(scan.Bytes==33300&&scan.Files==3&&scan.Directories==3&&scan.Items.Count==2&&scan.Ignored==1,
            "logical sizes skip private backup tree");
        Assert(scan.Items.First().PathName==inner&&scan.Items.First().Bytes==31700&&scan.Items.First().Files==2
            &&scan.Largest.First().PathName==biggest&&scan.Largest.Last().Bytes==700,
            "nested files by descending size and top-level folder by total");
        for(int i=0;i<130;i++)File.WriteAllBytes(Path.Combine(top,"文件"+i),new byte[i]);
        var capped=SpaceReport.Analyze(top,CancellationToken.None,null);
        Assert(capped.Largest.Count==SpaceReport.Limit&&capped.Items.Count==SpaceReport.Limit&&capped.Files==133
            &&capped.Direct==132&&capped.Largest.Last().Bytes==33&&capped.Items.Last().Bytes==32&&capped.Bytes==41685,
            "top lists bounded without truncating the sum");
        bool cancelled=false;try{SpaceReport.Analyze(top,new CancellationToken(true),null);}catch(OperationCanceledException){cancelled=true;}
        Assert(cancelled&&File.ReadAllBytes(biggest).Length==31000,"cancel is read only");
        bool refused=false;try{SpaceReport.Analyze(small,CancellationToken.None,null);}catch(IOException){refused=true;}
        Assert(refused,"disk report requires a directory");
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
        var unrelated=new Row{Pick=true,Name="保留选择",Op=Op.Files,Tags=Tag.Junk};
        var baseRows=new List<Row>{unrelated};
        var scope=new ScanLocation("\""+Path.GetDirectoryName(link)+"\\\"",false);
        var local=Fresh().AtLocation(baseRows,scope);
        var located=local.Rows.Single(x=>x.ProgramFile==program);
        Assert(located.Remove!=null&&located.Remove.Exe==wizard,"normal sample resolves an adjacent uninstaller");
        Assert(local.Found>=2&&local.Directories>1&&local.Skipped==1,
            "location scan finds nested application and reports unparsed shortcut");
        var secondScan=Fresh().AtLocation(local.Rows,scope);
        Assert(secondScan.Rows.Count==local.Rows.Count&&secondScan.Rows.Single(x=>x.Name=="保留选择").Pick&&secondScan.Rows.Single(x=>x.ProgramFile==program).Links.Count==1,
            "repeat location scan deduplicates results, notes and shortcuts, keeps other picks");
        var byLink=Fresh().AtLocation(baseRows,new ScanLocation(link,false));
        var linked=byLink.Rows.Single(r=>r.ProgramFile==program);
        Assert(byLink.Found==1&&linked.Remove!=null&&linked.Remove.Exe==wizard,"scan a shortcut directly without opening or running its target");
        foreach(string unsafeDir in new[]{"Temp","Downloads","Cache","下载"}){
            string folder=Path.Combine(home,unsafeDir,"App");
            Directory.CreateDirectory(folder);
            string target=Path.Combine(folder,"App.exe"),tool=Path.Combine(folder,"uninst.exe");
            File.WriteAllText(target,"inert test file");File.WriteAllText(tool,"inert test file");
            var blockedResult=Fresh().AtLocation(baseRows,new ScanLocation(target,false));
            Assert(Removal.RealFile(tool)&&!Removal.GoodLocation(tool)&&
                blockedResult.Rows.Single(x=>x.ProgramFile==target).Remove==null,
                "restricted "+unsafeDir+" app remains visible without an uninstall action");
        }
        var byFile=Fresh().AtLocation(secondScan.Rows,new ScanLocation(program,false));
        Assert(byFile.Found==1&&byFile.Rows.Single(r=>r.ProgramFile==program).Links.Count==1&&byFile.Rows.Any(r=>r.ProgramFile==Path.Combine(loose,"Demo.exe")),"single executable scan keeps links and other findings");
        var unreadable=Fresh().AtLocation(baseRows,new ScanLocation(bad,false));
        Assert(unreadable.Found==1&&!unreadable.Rows.Single(r=>r.Place==bad&&r.Tags!=Tag.Notes).Can,"an unreadable link can be explained without enabling deletion");
        foreach(string val in new[]{@"\\server\share",program+" /quiet",Path.Combine(dir,"test-only-marker"),Path.Combine(home,"x\\..\\模拟D盘"),Sys.Win}){
            bool rejected=false;try{new ScanLocation(val,false);}catch(IOException){rejected=true;}
            Assert(rejected,"unsupported or nonliteral scan location rejected");
        }
        bool cancelled=false;
        using(var source=new CancellationTokenSource()){
            try{new Scanner((n,s)=>{if(n==40)source.Cancel();},source.Token).AtLocation(baseRows,scope);}
            catch(OperationCanceledException){cancelled=true;}
        }
        Assert(cancelled&&baseRows.Count==1&&unrelated.Pick,"location cancellation leaves the original list intact");
        var fast=new Scanner((n,msg)=>{},CancellationToken.None);fast.TestFiles(Path.GetDirectoryName(link),false);
        var row=fast.TestItems().Single(r=>r.Name=="360安全卫士");
        Assert(row.ProgramFile==program && row.Unregistered && row.Links.Count==1,"live unregistered launch target listed");
        Assert(row.Remove!=null&&row.Remove.Exe==wizard && row.Remove.Args=="","uses adjacent uninstall executable, never shortcut arguments");
        Assert(Relations.Find(row,fast.TestItems()).Any(x=>x.Level==0&&x.Group==5&&x.CopyPath==link),"real shortcut links to the unregistered app");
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
