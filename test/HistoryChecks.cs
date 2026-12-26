using QingLi;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

static partial class HistoryChecks {
    static void Assert(bool ok,string why){Fixture.Assert(ok,"history: "+why);}
    static bool Reject(Action a){
        try{a();return false;}
        catch(IOException){return true;}
        catch(InvalidDataException){return true;}
        catch(System.Security.Cryptography.CryptographicException){return true;}
    }
    static Snapshot Mock(string name,int minute){
        var t=new DateTime(2026,1,2,8,0,0,DateTimeKind.Utc).AddMinutes(minute);
        return new Snapshot{Name=name,Started=t,Finished=t.AddSeconds(2),Owner=LocalRecords.Owner,Admin=false};
    }
    public static void Run(){
        Differences();Storage();CaptureFixture();Focus();Exports();
    }
    static void Focus(){
        var disk=new LocalRecords(Path.Combine(Fixture.home,"preferences"));
        var prefs=new FocusRules(disk);prefs.Load();
        Assert(prefs.Count==0&&!Directory.Exists(disk.Folder),"ignore preferences do not create files at startup");
        var program=new Row{Name="360 测试程序",Tags=Tag.Focus|Tag.App,Registered=true,Kind="软件登记",ProgramFile=@"D:\Tools\App.exe",
            RegistrySource=new RegSpot(false,false,Rules.Un+@"\App"),Detail="版本 1"};
        var other=program.Copy();other.ProgramFile=@"E:\Tools\App.exe";
        prefs.Set(program,true);
        var loaded=new FocusRules(disk);loaded.Load();
        Assert(loaded.Count==1&&loaded.Matches(program)&&!loaded.Matches(other),"ignore applies to exact app only and survives reload");
        other.ProgramFile=program.ProgramFile;other.Detail="版本 2";
        Assert(!loaded.Matches(other)&&program.Tags==(Tag.App|Tag.Focus),"a changed product version gets attention again");
        foreach(string condition in new[]{"policy","stale","vault","action"}){
            var review=program.Copy();
            if(condition=="policy")review.BrowserCheck=true;
            if(condition=="stale")review.Missing=true;
            if(condition=="vault")review.Backup=new Bundle();
            if(condition=="action")review.Op=Op.Value;
            Assert(!loaded.Matches(review)&&Reject(()=>loaded.Set(review,true)),"cannot suppress "+condition);
        }
        prefs.Set(program,false);
        Assert(Reject(()=>loaded.Set(other,true))&&!File.Exists(disk.RecordPath("ignored")),"stale preferences cannot recreate deleted list");
        loaded.Load();loaded.Set(program,true);loaded.Set(loaded.Entries().Single(),false);
        Assert(loaded.Count==0&&!File.Exists(disk.RecordPath("ignored")),"remove stale rule without original program");
        string bad=disk.RecordPath("ignored");File.WriteAllText(bad,"unreadable data");
        var broken=new FocusRules(disk);broken.Load();
        Assert(broken.Warning!=""&&!broken.Matches(program)&&Reject(()=>broken.Set(program,true))&&File.ReadAllText(bad)=="unreadable data","unreadable preferences leave all apps visible and preserve bytes");
    }
    static void Exports(){
        var rows=new[]{
            new Row{Tags=Tag.App,Name="<script>alert('x')</script>",Place=@"C:\Users\PrivateName\tool.exe",Why=@"先看 D:\Users\PrivateName\data",Kind="软件"},
            new Row{Tags=Tag.Reg,Kind="启动项",Name="demo@example.org",Place=@"HKEY_CURRENT_USER\Software\Secret",Detail="command --value private-argument"},
            new Row{Tags=Tag.Vault,Name="must-not-appear",Backup=new Bundle()},
            new Row{Tags=Tag.Web,Kind="首页",Name="网址 https://example.org/start?abc=hidden123#xyz",Why="启动页已改变"}
        };
        string safe=Reports.Inventory(rows,false),full=Reports.Inventory(rows,true),plain=Reports.TextInventory(rows,"demo");
        Assert(!safe.Contains("PrivateName")&&!safe.Contains("HKEY_CURRENT_USER")&&!safe.Contains("hidden123")&&!safe.Contains("private-argument")&&!safe.Contains("demo@example.org"),"summary omits location, arguments, emails and URL queries");
        Assert(!safe.Contains("<script>")&&safe.Contains("&lt;script&gt;")&&safe.Contains("default-src 'none'")&&!safe.Contains("<img")&&!full.Contains("<script>"),"HTML encodes arbitrary markup and is offline");
        Assert(full.Contains("PrivateName")&&plain.Contains("PrivateName")&&!new[]{safe,full,plain}.Any(x=>x.Contains("must-not-appear")),"all inventory exports omit the recovery vault");
        var a=Mock("私密名称",1);var b=Mock("另一个名称",3);
        a.Begin(Track.Startup,"test","HKCU").Add("one","<旧>","path","before");
        var part=b.Begin(Track.Startup,"test","HKCU");
        part.Add("one","<新>",@"C:\Users\PrivateName\app",@"C:\Users\PrivateName\new.exe");
        part.Add("two","not-in-filter","where","data");
        var d=new SnapshotDiff(a,b);
        string html=Reports.Changes(d,d.Entries.Where(x=>x.Kind==Difference.Modified).ToArray(),false);
        Assert(!html.Contains("PrivateName")&&!html.Contains("私密名称")&&!html.Contains("not-in-filter")&&html.Contains("&lt;旧&gt;")&&html.Contains("&lt;新&gt;"),"diff report includes only selected rows and omits custom titles");
        Assert(Reports.Brief(@"D:\Users\PrivateName\Tray.exe")==@"…\Tray.exe","retain executable basename but not account name");
        Assert(Reports.Brief(@"D:\Users\PrivateName\launch.exe --id hidden")=="[位置已省略]","never treat arguments as part of the executable name");
        string file=Path.Combine(Fixture.home,"report.html");
        Reports.Save(file,safe,false);Reports.Save(file,html,false);
        Assert(File.ReadAllText(file)==html&&Reject(()=>Reports.Save(Path.ChangeExtension(file,".exe"),safe,false)),"report extension checked and existing HTML replaced");
        Assert(Reject(()=>Reports.Save(Path.Combine(Bundle.Base(false),"out.html"),safe,false))&&Reject(()=>Reports.Save(Path.Combine(Sys.Local,"ClearIsle","out.txt"),plain,true)),"reports cannot be written inside vault or settings");
    }
    static Snapshot Collect(int m,string folder){
        var scan=new Scanner((n,t)=>{},CancellationToken.None);
        var record=Mock("软件测试 "+m,m);
        scan.CaptureRegistry(record);scan.CaptureBrowsers(record);scan.CaptureShell(record);
        var p=record.Begin(Track.Directory,"test-disk","模拟安装目录");
        if(Directory.Exists(folder))scan.CaptureProgramFolder(p,folder);
        return record;
    }
    static void CaptureFixture(){
        string apps=Path.Combine(Fixture.home,"快照安装目录");
        string dir=Path.Combine(apps,"Example");
        Directory.CreateDirectory(dir);
        string program=Path.Combine(dir,"Example.exe");
        File.WriteAllText(program,"inert");
        string profile=Path.Combine(Sys.Local,@"Google\Chrome\User Data\Profile 71");
        Directory.CreateDirectory(profile);
        string prefs=Path.Combine(profile,"Preferences");
        string link=Path.Combine(Sys.Env(Environment.SpecialFolder.DesktopDirectory),"Example.lnk");
        string command="\""+program+"\" --secret=never-keep-this";
        Directory.CreateDirectory(Path.Combine(apps,"360"));
        var before=Collect(1,apps);
        using(var hive=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Fixture.key,true)){
            using(var key=hive.CreateSubKey(Rules.Un+@"\SnapApp")){
                key.SetValue("DisplayName","Example app");key.SetValue("DisplayVersion","1.2.3");
                key.SetValue("UninstallString",command);
            }
            using(var key=hive.CreateSubKey(Rules.CV+"Run"))key.SetValue("ExampleTray",command);
            using(var key=hive.CreateSubKey(@"Software\Policies\Google\Chrome"))key.SetValue("HomepageLocation","https://first.example.com/?a=never-keep-this");
            using(var key=hive.CreateSubKey(@"Software\Policies\Microsoft\Edge"))key.SetValue("RestoreOnStartup",4);
        }
        Fixture.Link(link,program,"https://one.example.org/?token=never-keep-this");
        File.WriteAllText(prefs,"{\"homepage\":\"https://example.org/?a=never-keep-this\",\"session\":{\"startup_urls\":[\"https://one.example.org/\"]}}");
        Directory.CreateDirectory(Path.Combine(apps,"Second"));
        string nested=Path.Combine(apps,@"360\360Safe");
        Directory.CreateDirectory(nested);File.WriteAllText(Path.Combine(nested,"360Safe.exe"),"inert application");
        string personal=Path.Combine(apps,@"360\Documents");
        Directory.CreateDirectory(personal);File.WriteAllText(Path.Combine(personal,"DoNotScan.exe"),"private");
        var during=Collect(2,apps);
        var diff=new SnapshotDiff(before,during);
        Assert(diff.Entries.Any(x=>x.Name=="Example app"&&x.Kind==Difference.Added&&x.After.Contains("1.2.3")&&x.Group==Track.Software),"actual registry capture distinguishes app versions");
        Assert(diff.Entries.Any(x=>x.Name=="ExampleTray"&&x.After.Contains("Example.exe")&&x.Group==Track.Startup),"Run record keeps executable only");
        Assert(diff.Entries.Any(x=>x.Name=="Example.lnk"&&x.After.Contains("one.example.org")&&x.Group==Track.Shortcut),"actual shortcut host recorded");
        Assert(diff.Entries.Any(x=>x.Group==Track.Browser&&x.After.Contains("example.org")&&x.Name.Contains("Profile 71")),"browser profile with host only");
        Assert(diff.Entries.Any(x=>x.Name=="360Safe.exe"&&x.Kind==Difference.Added)&&diff.Entries.Any(x=>x.Name=="360Safe"&&x.Kind==Difference.Added)
            &&!diff.Entries.Any(x=>x.Name=="DoNotScan.exe"),"new unregistered product inside existing suite, unrelated subtree excluded");
        Assert(diff.Entries.Any(x=>x.Name=="Second"&&x.Group==Track.Directory),"top-level software folder detected");
        Assert(!diff.Entries.Any(x=>x.Search.Contains("never-keep-this")),"absence of command and URL arguments across collectors");
        using(var hive=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Fixture.key,true)){
            using(var key=hive.CreateSubKey(Rules.Un+@"\SnapApp"))key.SetValue("DisplayVersion","1.2.4");
            using(var key=hive.CreateSubKey(Rules.CV+"Run"))key.SetValue("ExampleTray",command+" --mode different");
            using(var key=hive.CreateSubKey(@"Software\Policies\Google\Chrome"))key.SetValue("HomepageLocation","https://second.example.com/");
            using(var key=hive.CreateSubKey(@"Software\Policies\Microsoft\Edge"))key.SetValue("RestoreOnStartup",5);
        }
        File.WriteAllText(prefs,"{\"homepage\":\"https://other.example.org/\"}");
        File.Delete(link);
        var after=Collect(3,apps);
        var changed=new SnapshotDiff(during,after);
        Assert(changed.Entries.Any(x=>x.Name=="Example app"&&x.Kind==Difference.Modified&&x.After.Contains("1.2.4")&&x.Before.Contains("1.2.3")),"upgrade retains identity");
        Assert(changed.Entries.Any(x=>x.Name=="ExampleTray"&&x.HiddenChange),"argument-only change is detected without storing the argument");
        Assert(changed.Entries.Any(x=>x.Group==Track.Browser&&x.Before.Contains("first.example.com")&&x.After.Contains("second.example.com")&&x.Kind==Difference.Modified),"policy URL retarget detected");
        Assert(changed.Entries.Any(x=>x.Group==Track.Browser&&x.Before.Contains("数值 4")&&x.After.Contains("数值 5")),"browser startup mode tracked");
        Assert(changed.Entries.Any(x=>x.Name=="Example.lnk"&&x.Kind==Difference.Removed),"removed shortcut tracked");
        File.WriteAllText(prefs,"{bad-json");
        var bad=new SnapshotDiff(after,Collect(4,apps));
        Assert(bad.Entries.Any(x=>x.Group==Track.Browser&&x.Kind==Difference.Uncertain)&&!bad.Entries.Any(x=>x.Group==Track.Browser&&x.Kind==Difference.Removed),"malformed preferences never reported as deleted");
        bool stopped=false;
        try{new Scanner((n,t)=>{},new CancellationToken(true)).Capture("取消",CaptureKind.Manual,"");}catch(OperationCanceledException){stopped=true;}
        Assert(stopped,"already cancelled capture does not touch live sources");
    }
    static void Differences(){
        var first=Mock("之前",1);var last=Mock("之后",2);
        var p=first.Begin(Track.Software,"un","软件登记");var q=last.Begin(Track.Software,"UN","软件登记");
        p.Add("First","浏览器","C:\\Example","版本 1.0");q.Add("first","浏览器","C:\\Example","版本 1.0");
        Assert(new SnapshotDiff(first,last).Entries.Count==0,"same results and case-insensitive keys");
        p.Add("gone","旧应用","path","old");q.Add("new","新应用","path","new");
        var old=first.Begin(Track.Startup,"login","用户启动");var next=last.Begin(Track.Startup,"login","用户启动");
        old.Add("a","更新服务","Run","old.exe");next.Add("a","更新服务","Run","new.exe");
        old.Add("b","工具","Run","file.exe","--private content");next.Add("b","工具","Run","file.exe","--other");
        var d=new SnapshotDiff(first,last);
        Assert(d.Count(Difference.Added)==1&&d.Count(Difference.Removed)==1&&d.Count(Difference.Modified)==2,"separate new, changed, removed");
        Assert(d.Entries.Single(x=>x.Name=="更新服务").After.Contains("new.exe")&&d.Entries.Single(x=>x.Name=="更新服务").Before.Contains("old.exe"),"before and after for retargeted entry");
        Assert(d.Entries.Count(x=>x.HiddenChange)==1&&!d.Entries.Any(x=>x.Search.Contains("private content")),"changed private argument hidden");
        var restricted=Mock("有限访问",4);var working=Mock("已读取",5);
        var bad=restricted.Begin(Track.Browser,"ext","扩展");var normal=working.Begin(Track.Browser,"ext","扩展");
        bad.Skip("拒绝读取","one");normal.Add("one","扩展甲","one","版本 1");normal.Add("two","扩展乙","two","版本 2");
        var selective=new SnapshotDiff(restricted,working);
        Assert(selective.Count(Difference.Added)==1&&selective.Entries.Single(x=>x.Kind==Difference.Added).Name=="扩展乙"&&selective.Entries.Sum(x=>x.UnknownCount)==1,"one unavailable extension does not suppress unrelated changes");
        var disk=first.Begin(Track.Directory,"D","D 盘");disk.Add("D:\\Program","程序","D:\\Program","exists");
        var more=last.Begin(Track.Directory,"E","E 盘");more.Add("E:\\Program","程序","E:\\Program","exists");
        d=new SnapshotDiff(first,last);
        Assert(d.Changes==4&&d.Count(Difference.Uncertain)==2,"missing and newly connected volumes are not removals or additions");
        q.Skip("无法访问");d=new SnapshotDiff(first,last);
        Assert(d.Count(Difference.Removed)==0&&d.Count(Difference.Added)==1,"partial second read prevents false removal");
        p.Skip("无法读取");d=new SnapshotDiff(first,last);
        Assert(d.Changes==2&&d.Entries.Sum(x=>x.UnknownCount)==4,"partial first read prevents false additions");
        Assert(new SnapshotDiff(null,last).Count(Difference.Present)==last.Count,"single inventory has no phantom changes");
        last.Admin=true;Assert(new SnapshotDiff(first,last).Error!=""&&new SnapshotDiff(first,last).Changes==0,"privilege mismatch");
        last.Admin=false;last.Owner="other";Assert(new SnapshotDiff(first,last).Error!="","identity mismatch");
        last.Owner=first.Owner;last.ScopeId="future";Assert(new SnapshotDiff(first,last).Error!="","scope mismatch");
        last.ScopeId=Snapshot.Scope;Assert(new SnapshotDiff(last,first).Error!=""&&new SnapshotDiff(first,first).Error!="","invalid chronology");
        Assert(SnapshotText.Clean("浏览器 https://example.com:8443/home?secret=abc#xyz")=="浏览器 example.com"&&
               !SnapshotText.Clean("https://me:secret@example.com/").Contains("secret"),"strip URL secrets");
    }
    static Snapshot Seed(string title,int minute){
        var s=Mock(title,minute);
        var group=s.Begin(Track.Browser,"B","浏览器");
        group.Add("1","首页","Chrome","https://example.com/?q=hidden-personal-query","password=never-stored");
        return s;
    }
    static void Storage(){
        var disk=new LocalRecords(Path.Combine(Fixture.home,"history"));
        var store=new SnapshotStore(disk);
        var token=CancellationToken.None;
        Assert(!Directory.Exists(disk.Folder)&&store.List().List.Count==0&&!Directory.Exists(disk.Folder),"opening history has no disk writes");
        Assert(Reject(()=>disk.RecordPath(@"..\bad"))&&Reject(()=>disk.RecordPath(Guid.NewGuid().ToString())),"only canonical IDs");
        var s=Seed("安装前记录",1);s.Kind=CaptureKind.Before;
        var a=store.Save(s,token);
        string path=disk.RecordPath(a.Id);
        string plain=Encoding.UTF8.GetString(File.ReadAllBytes(path));
        Assert(!plain.Contains("安装前记录")&&!plain.Contains("example.com"),"persisted data is protected");
        string revision;string clear=Encoding.UTF8.GetString(disk.Open(a.Id,out revision));
        Assert(clear.Contains("example.com")&&!clear.Contains("never-stored")&&!clear.Contains("hidden-personal-query"),"even decoded snapshot excludes arguments and URL query");
        var b=Seed("安装后",3);b.Kind=CaptureKind.After;b.Parent=a.Id;
        b.Begin(Track.Service,"S","服务").Skip("模拟受保护项目");
        var c=store.Save(b,token);
        var book=store.List();
        Assert(book.List.Count==2&&book.List[0].Id==c.Id&&book.List[0].Issues==1&&book.List[1].Count==1,"preserve timestamps, warnings and ordering");
        Assert(store.Load(c).Parent==a.Id&&store.Load(a).Parts.Values.Single().Items.Values.Single().Summary=="example.com","linked pair survives restart");
        var changed=store.Rename(a,"改名");
        Assert(store.Load(changed).Name=="改名"&&changed.Id==a.Id&&changed.Started==a.Started&&changed.Revision!=a.Revision,"rename retains baseline ID");
        Assert(Reject(()=>store.Delete(a))&&Reject(()=>store.Rename(a,"并发"))&&store.Load(changed).Name=="改名","stale windows cannot overwrite or delete another edit");
        Assert(Reject(()=>store.Rename(changed,"   "))&&Reject(()=>store.Rename(changed,new string('x',61))),"empty and overlong names rejected");
        bool cancelled=false;
        try{store.Save(Seed("取消",4),new CancellationToken(true));}catch(OperationCanceledException){cancelled=true;}
        Assert(cancelled&&store.List().List.Count==2&&!Directory.EnumerateFiles(store.Folder,"*.tmp").Any(),"cancel keeps prior history and leaves no temp files");
        Assert(Reject(()=>store.Save(Mock("空",4),token)),"empty capture never replaces history");
        var extra=Seed("提权",4);extra.Kind=CaptureKind.After;extra.Admin=true;extra.Parent=changed.Id;
        Assert(Reject(()=>store.Save(extra,token)),"wrong privilege post-install rejected on write");
        var moved=disk.RecordPath(Guid.NewGuid().ToString("N"));File.Copy(path,moved);
        var broken=disk.RecordPath(Guid.NewGuid().ToString("N"));File.WriteAllText(broken,"broken");
        var damaged=store.List();
        Assert(damaged.List.Count==2&&damaged.Unreadable==2&&File.Exists(broken),"corrupt and misnamed files ignored, valid records kept");
        store.Delete(changed);
        Assert(!File.Exists(path)&&store.Load(c).Count==1&&store.List().List.Count==1,"deleting a baseline retains the later inventory");
        var emptyDir=new LocalRecords(Path.Combine(Fixture.home,"limit"));
        var many=new SnapshotStore(emptyDir);
        for(int i=0;i<SnapshotStore.Limit;i++)many.Save(Seed("记录 "+i,i),token);
        Assert(Reject(()=>many.Save(Seed("溢出",80),token))&&many.List().List.Count==SnapshotStore.Limit,"retention limit never silently drops a record");
    }
}
