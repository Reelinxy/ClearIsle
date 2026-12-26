using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.Diagnostics;
using System.Windows.Forms;

namespace QingLi {
partial class Scanner {
    readonly Dictionary<string,Row> byDir=new Dictionary<string,Row>(Sys.Eq), byExe=new Dictionary<string,Row>(Sys.Eq);
    readonly HashSet<string> scanned=new HashSet<string>(Sys.Eq);
    readonly Dictionary<string,List<string>> links=new Dictionary<string,List<string>>(Sys.Eq);
    readonly HashSet<string> realDirs=new HashSet<string>(Sys.Eq);
    readonly List<string> drives=new List<string>();
    readonly Stopwatch watch=Stopwatch.StartNew();
    int walked,denied,notParsed;
    bool full;
    public string Summary {get{return (full?"深度扫描":"快速扫描")+"覆盖 "+String.Join("、",drives)+"，检查 "+walked.ToString("N0")+" 个目录。";}}
    static readonly Regex protectedApps=new Regex(@"Visual C\+\+|Redistributable|Windows (?:SDK|Driver|Kit|Update|Runtime)|Microsoft \.NET|\.NET (?:Core|Runtime|Host)|WebView2|^KB\d+|驱动程序|运行库|系统更新|安全更新|Driver Package|Microsoft Edge Update",RegexOptions.IgnoreCase);
    static string DirOf(string path){return String.IsNullOrEmpty(path)?"":Path.GetDirectoryName(path)??"";}
    static bool Dedicated(string dir){
        return dir.Length>3&&Sys.Fixed(dir)&&!Sys.Inside(dir,Sys.Win)&&!Sys.Eq.Equals(dir,Sys.Win)
            && !new[]{Sys.PF,Sys.PF86,Sys.Local,Sys.Common,Sys.Roam,Sys.Env(Environment.SpecialFolder.DesktopDirectory),Sys.Env(Environment.SpecialFolder.UserProfile)}.Contains(dir,Sys.Eq)
            && !Regex.IsMatch(Path.GetFileName(dir),@"^(program files( \(x86\))?|programs|programdata|apps|software|软件|应用|temp|downloads?|下载|desktop|桌面|360|tencent|users)$",RegexOptions.IgnoreCase);
    }
    static void Index(Dictionary<string,Row> index,string path,Row row){
        if(path=="")return;
        Row old;
        if(index.TryGetValue(path,out old)&&old!=row)index[path]=null;
        else index[path]=row;
    }
    void Register(Row r,RegSpot spot,RegistryKey k,string folder,string icon,string un,bool hide){
        string type=Sys.Read(k,"ReleaseType");
        bool locked=Sys.Read(k,"NoRemove")=="1" || Sys.Read(k,"ParentKeyName")!="" || protectedApps.IsMatch(r.Name) ||
           Regex.IsMatch(type,@"Update|Hotfix|Security",RegexOptions.IgnoreCase) || (hide && Sys.Read(k,"Publisher").StartsWith("Microsoft",StringComparison.OrdinalIgnoreCase));
        string file=Sys.Exe(Regex.Replace(icon,@",\s*-?\d+\s*$",""));
        if(!Removal.RealFile(file))file="";
        if(!locked)r.Remove=Removal.Registered(spot,k,r.Name);
        folder=Environment.ExpandEnvironmentVariables(folder.TrimEnd('\\'));
        if(!Dedicated(folder)||!Directory.Exists(folder)||!Sys.Safe(folder))folder=DirOf(file);
        string ud=DirOf(Sys.Exe(un));
        if(!Dedicated(folder)&&Dedicated(ud)&&Sys.Safe(ud))folder=ud;
        if(Dedicated(folder))r.Folder=folder;
        r.ProgramFile=file;
        r.Registered=true;r.Restricted=locked;
        if(!locked&&r.Remove==null&&(String.IsNullOrEmpty(un)||Sys.MissingExe(Sys.Exe(un)))&&r.Folder!="")r.Remove=Neighbor(r.Folder,file,r.Name);
        Index(byExe,file,r);Index(byDir,r.Folder,r);
        if(r.Remove!=null){
            r.Tip="可卸载";
            r.Why=(hide?"系统卸载列表可能隐藏此项。":"")+"选中后点「卸载」，确认文件来源再运行。";
        }else{
            r.Tip=locked?"保留组件":un==""?"未找到卸载器":"需核对";
            r.Why=(hide?"隐藏或缺少显示名称。":"")+(locked?"可能是系统依赖、更新或已禁止移除的组件。":un==""?"没有找到独立卸载器。":"卸载文件缺失，或命令需要专用参数，未直接执行。");
        }
    }
    static Removal Neighbor(string dir,string target,string name){
        if(!Dedicated(dir)||!Sys.Safe(dir))return null;
        try{
            var found=Directory.EnumerateFiles(dir,"*.exe").Where(p=>Removal.LooksLike(Path.GetFileName(p))).Take(2).ToArray();
            return found.Length==1?Removal.Beside(target,found[0],name):null;
        }catch{return null;}
    }
    void Discover(){
        var fixedRoots=DriveInfo.GetDrives().Where(x=>x.DriveType==DriveType.Fixed&&x.IsReady).Select(x=>x.RootDirectory.FullName).ToArray();
        foreach(string dir in fixedRoots)drives.Add(dir.Substring(0,2));
        // Shortcuts are scanned before loose files to prefer the name that the user actually sees.
        foreach(var sf in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory,Environment.SpecialFolder.StartMenu,Environment.SpecialFolder.CommonStartMenu}){
            string path=Sys.Env(sf);if(Sys.Safe(path))Walk(path,8,true);
        }
        string pinned=Path.Combine(Sys.Roam,@"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        if(Sys.Safe(pinned))Walk(pinned,1,true);
        foreach(string d in fixedRoots)Walk(d,0,true);
        foreach(string d in fixedRoots){
            foreach(string sub in new[]{"Program Files (x86)","Program Files","Programs","Apps","Software","软件","应用","应用程序","360","ProgramData"}){
                var path=Path.Combine(d,sub);
                if(Directory.Exists(path)&&Sys.Safe(path))Walk(path,full?int.MaxValue:sub=="ProgramData"?2:4,false);
            }
        }
        foreach(string dir in new[]{Sys.Local,Sys.Roam,Sys.Env(Environment.SpecialFolder.DesktopDirectory)}){
            if(Sys.Safe(dir))Walk(dir,full?int.MaxValue:3,false);
        }
        foreach(string d in fixedRoots)Walk(d,full?int.MaxValue:2,false);
        foreach(var pair in links){
            Check();AttachLinks(pair.Key,pair.Value);
        }
        if(denied>0||notParsed>0)Note("软件发现",Summary+" 跳过 "+denied+" 个受限或超长位置，"+notParsed+" 个快捷方式未解析为本地 EXE。已排除系统目录、链接和常见缓存。");
    }
    static readonly HashSet<string> exclude=new HashSet<string>(new[]{"Windows","Windows.old","WinSxS","WindowsApps","Windows Installer","System Volume Information","Recovery","Config.Msi","MSOCache","QingLi.Recovery.v1","node_modules",".git",".svn","Cache","Code Cache","GPUCache","INetCache","CrashDumps","Service Worker","Package Cache","Temp","TempState"},Sys.Eq);
    static readonly Regex helper=new Regex(@"^(?:unins|setup(?:[._-]|$)|install(?:er)?(?:[._-]|$)|[a-z0-9_-]*(?:crashpad|crashreport|redist|updater|helper|uninstaller|patcher|unpack|setup\d*|installer)(?:[._-]|$))",RegexOptions.IgnoreCase);
    static bool RelevantDir(string p){
        string sub=Path.GetFileName(p);
        return p.Length<245&&!LocalRecords.IsPrivatePath(p)&&!sub.StartsWith("$")&&!exclude.Contains(sub)&&!Sys.Eq.Equals(p,Sys.Win);
    }
    void LinkFile(string path){
        if(!seen.Add("link:"+path))return;
        string to=Shortcut.Read(path);
        if(to==""||Sys.Inside(to,Sys.Win)){
            if(to==""){
                notParsed++;
                var b=Sys.Cat(Path.GetFileName(path));
                if(b!="")Add(new Row{Name=Path.GetFileNameWithoutExtension(path),Brand=b,Kind="快捷方式",Place=path,Why="未解析为本地 EXE。未打开链接。",Tags=Tag.App,Tip="未解析",Folder=DirOf(path)});
            }
            return;
        }
        CheckBrowserLink(path,to);
        List<string> list;
        if(!links.TryGetValue(to,out list))links[to]=list=new List<string>();
        list.Add(path);
    }
    // Each directory is enumerated once per mode. Skip junctions before traversing or reading anything.
    void Walk(string root,int maxDepth,bool onlyLinks){
        var q=new Queue<KeyValuePair<string,int>>();
        q.Enqueue(new KeyValuePair<string,int>(root,0));
        while(q.Count>0){
            Check();var pair=q.Dequeue();string dir=pair.Key;int depth=pair.Value;
            if(!scanned.Add((onlyLinks?"L:":"D:")+dir))continue;
            if(watch.ElapsedMilliseconds>250){
                status(40,"检查 "+Path.GetPathRoot(dir).TrimEnd('\\')+"  ·  "+walked.ToString("N0")+" 个目录");watch.Restart();
            }
            walked++;
            try{
                if(dir.Length>3&&(File.GetAttributes(dir)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)continue;
                var exes=new List<string>();var un=new List<string>();
                foreach(var f in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                    Check();
                    try{
                        var attr=f.Attributes;
                        if((attr&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)continue;
                        if(f is DirectoryInfo){
                            if(depth<maxDepth&&RelevantDir(f.FullName))q.Enqueue(new KeyValuePair<string,int>(f.FullName,depth+1));
                        }else if(f.Name.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))LinkFile(f.FullName);
                        else if(!onlyLinks&&f.Name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)){
                            if(Removal.LooksLike(f.Name))un.Add(f.FullName);
                            else if(!helper.IsMatch(f.Name))exes.Add(f.FullName);
                        }
                    }catch(Exception){denied++;}
                }
                if(!onlyLinks&&(exes.Count>0||un.Count>0))DiskApp(dir,exes,un);
            }catch(OperationCanceledException){throw;}catch(Exception){denied++;}
        }
    }
    static string ShortName(string path){return Path.GetFileNameWithoutExtension(path);}
    static int Rank(string exe,string dir){
        string title=ShortName(exe);
        return (Sys.Eq.Equals(title,Path.GetFileName(dir))?90:0)+(Sys.Cat(title)!=""?60:0)+
            (Regex.IsMatch(title,"service|daemon|update|sentry|dump|test|debug|report|broker|agent|plugin|host|monitor",RegexOptions.IgnoreCase)?-40:0);
    }
    void Signal(string name,string exe,string dir){
        string text=name+" "+exe+" "+dir;
        string brand=Sys.Cat(text);
        if(brand!=""){
            Record(brand,text,"磁盘程序「"+Path.GetFileName(exe)+"」");
            realDirs.Add(dir);
        }
    }
    Row Match(string dir,string app){
        Row r;
        if(app!=""&&byExe.TryGetValue(app,out r)&&r!=null)return r;
        return byDir.TryGetValue(dir,out r)?r:null;
    }
    void DiskApp(string dir,List<string> files,List<string> uninstallers){
        if(!Dedicated(dir)){
            if(full)foreach(string p in files){
                Check();
                if(!Removal.RealFile(p)||byExe.ContainsKey(p))continue;
                var portable=new Row{Name=Sys.Plain(ShortName(p)),ProgramFile=p,Place=p,Folder=dir,Brand=Sys.Cat(ShortName(p)),Tags=Tag.App|Tag.Hidden,Unregistered=true,
                  Kind="独立程序",Tip="无专用目录",Why="在共享目录发现单独的 EXE，可能是便携软件或安装包。不会为它匹配同目录的卸载器。"};
                Add(portable);Index(byExe,p,portable);Signal(ShortName(p),p,dir);
            }
            return;
        }
        if(!Sys.Safe(dir))return;
        string main=files.OrderByDescending(s=>Rank(s,dir)).ThenBy(s=>s.Length).FirstOrDefault()??"";
        if(main!="")Signal(ShortName(main),main,dir);
        string name=main==""?Path.GetFileName(dir):ShortName(main);
        string b=Sys.Cat(name+" "+dir);
        Row match=Match(dir,main);
        if(match!=null){
            if(match.ProgramFile==""&&main!="")match.ProgramFile=main;
            if(match.Remove==null&&!match.Restricted&&uninstallers.Count==1&&match.Tip=="未找到卸载器"){
                match.Remove=Removal.Beside(main,uninstallers[0],match.Name);
                if(match.Remove!=null)match.Why="已找到安装目录内的卸载器，请核对来源后运行。";
            }
            return;
        }
        if(!full&&b==""&&uninstallers.Count==0 && (main==""||Rank(main,dir)<1))return;
        if(main==""&&uninstallers.Count==0)return;
        bool onlyTool=main=="";
        if(!onlyTool&&!Removal.RealFile(main))return;
        if(onlyTool&&!Sys.Safe(uninstallers[0]))return;
        var r=new Row{Name=Sys.Plain(name),Kind=onlyTool?"独立卸载器":"磁盘程序",Place=onlyTool?uninstallers[0]:main,
            ProgramFile=main,Folder=dir,Brand=b,Tags=Tag.App|Tag.Hidden,Unregistered=true,
            Why="未匹配到相同程序路径的卸载登记。可能是便携软件、程序组件或缺少登记的软件。",Tip="未找到卸载器"};
        if(uninstallers.Count==1)r.Remove=Removal.Beside(main,uninstallers[0],r.Name);
        if(uninstallers.Count>1)r.Tip="多个卸载器";
        if(files.Count>1)r.Detail="同目录其他程序　"+String.Join("、",files.Where(p=>p!=main).Select(p=>Sys.Plain(Path.GetFileName(p))).Take(60))+(files.Count>61?" 等":"");
        if(uninstallers.Count>1)r.Detail+="\r\n可见多个卸载文件，请在原目录核对。";
        Add(r);Index(byDir,dir,r);Index(byExe,main,r);
    }
    void AttachLinks(string path,List<string> shortcuts){
        string dir=DirOf(path),name=Sys.Plain(ShortName(shortcuts[0]));
        string brand=Sys.Cat(name+" "+path);
        if(!Removal.RealFile(path)){
            bool missing=Sys.MissingExe(path);
            foreach(string link in shortcuts)Add(LinkRules.Make(link,path,missing));
            return;
        }
        if(Removal.LooksLike(Path.GetFileName(path)))return;
        Signal(name,path,dir);
        var r=Match(dir,path);
        if(r!=null && r.Registered && r.ProgramFile!="" && !Sys.Eq.Equals(r.ProgramFile,path) && !Sys.Eq.Equals(DirOf(r.ProgramFile),dir))r=null;
        if(r!=null && r.Unregistered && r.ProgramFile!="" && !Sys.Eq.Equals(r.ProgramFile,path)&&r.Links!=null)r=null;
        if(r==null){
            r=new Row{Name=name,ProgramFile=path,Folder=dir,Place=path,Tags=Tag.App|Tag.Hidden,Brand=brand,Unregistered=true,
                Why="快捷方式指向仍存在的 EXE，未匹配到对应卸载登记。",Tip="未找到卸载器"};
            r.Remove=Neighbor(dir,path,name);
            Add(r);Index(byExe,path,r);
        }
        if(!r.Registered){
            r.Name=name;r.Kind="快捷方式";r.Place=path;r.ProgramFile=path;
            if(r.Remove!=null&&r.Remove.Source==null){r.Remove.AppFile=path;r.Remove.App=name;}
            r.Why="快捷方式的目标程序仍存在，未匹配到对应卸载登记。";
        }else if(r.ProgramFile=="")r.ProgramFile=path;
        if(r.Links==null)r.Links=new List<string>();
        foreach(string l in shortcuts)r.Links.Add(l+"  →  "+path);
        if(brand!=""){r.Brand=brand;r.Tags|=Tag.Focus;}
        if(Sys.Eq.Equals(dir,Path.GetPathRoot(dir)))r.Tip="核对位置";
    }
}
}
