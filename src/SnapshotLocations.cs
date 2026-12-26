using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace QingLi {
partial class Scanner {
    const FileAttributes Unavailable=FileAttributes.Offline|FileAttributes.ReparsePoint|(FileAttributes)0x40000|(FileAttributes)0x400000;
    // A missing root is distinct from access denied. Exists() alone hides both.
    static bool SnapshotPath(string path,bool directory){
        if(!Sys.Safe(path,true)||LocalRecords.IsPrivatePath(path))throw new IOException();
        FileAttributes flags;
        try{flags=File.GetAttributes(path);}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
        if((flags&Unavailable)!=0||directory!=((flags&FileAttributes.Directory)!=0))throw new IOException();
        return true;
    }
    static string AddressSummary(string value){
        string host=BrowserAudit.Host(value);
        return host!=""?host:String.IsNullOrWhiteSpace(value)?"空值":"已设置，内容已隐藏";
    }
    internal void CaptureBrowsers(Snapshot s){
        foreach(bool machine in new[]{false,true}){
            foreach(string product in PolicyBrowsers){
                string browser=product.Split('\\').Last();
                CapturePart(s,Track.Browser,"policy:"+machine+product,browser+(machine?" · 计算机策略":" · 用户策略"),part=>{
                    string root=@"Software\Policies\"+product;
                    using(var hive=new RegSpot(machine,false,root).Hive()){
                        foreach(string leaf in PolicyBranches)TryRead(part,()=>{
                            using(var k=hive.OpenSubKey(root+leaf)){
                                if(k==null)return;
                                foreach(string value in k.GetValueNames()){
                                    if(!RelevantPolicy(leaf,value))continue;
                                    TryRead(part,()=>{
                                        string raw=Sys.Read(k,value);
                                        var spot=new RegSpot(machine,false,root+leaf,value);
                                        string summary=k.GetValueKind(value)==RegistryValueKind.DWord?"数值 "+raw:AddressSummary(raw);
                                        string title=browser+" · "+(leaf.Length>0?leaf.Substring(1)+" ":"")+value;
                                        part.Add(leaf+"\0"+value,title,spot.Label,summary,k.GetValueKind(value)+"\0"+raw);
                                    });
                                }
                            }
                        });
                    }
                });
            }
        }
        foreach(var sub in new[]{@"Google\Chrome\User Data",@"Microsoft\Edge\User Data"}){
            string browser=sub.StartsWith("Google")?"Chrome":"Edge";
            string root=Path.Combine(Sys.Local,sub);
            CapturePart(s,Track.Browser,"prefs:"+root,browser+" · 个人配置",part=>{
                if(!SnapshotPath(root,true))return;
                foreach(var profile in Directory.EnumerateDirectories(root)){
                    string id=Path.GetFileName(profile);
                    if(!Rules.Profile(id,false))continue;
                    if(!SnapshotPath(profile,true)){part.Skip("配置目录不可用");continue;}
                    foreach(string file in new[]{"Preferences","Secure Preferences"}){
                        string path=Path.Combine(profile,file);
                        // A damaged profile must not hide valid changes in another.
                        try{CapturePreferences(part,browser,id,path);}
                        catch(OperationCanceledException){throw;}
                        catch(Exception ex){
                            if(ex is OutOfMemoryException)throw;
                            part.Skip(id+" · "+file+" "+ReadFailure(ex),path+"|home");
                            part.Unreadable.Add(SnapshotText.Key(path+"|blank"));
                            part.Unreadable.Add(SnapshotText.Key(path+"|mode"));
                            for(int j=0;j<64;j++)part.Unreadable.Add(SnapshotText.Key(path+"|page:"+j));
                        }
                    }
                }
            });
            CapturePart(s,Track.Browser,"extensions:"+root,browser+" · 扩展目录",part=>{
                if(!SnapshotPath(root,true))return;
                foreach(string profile in Directory.EnumerateDirectories(root)){
                    string id=Path.GetFileName(profile);
                    if(!Rules.Profile(id,false))continue;
                    TryRead(part,()=>{
                        if(!SnapshotPath(profile,true))throw new IOException();
                        string ext=Path.Combine(profile,"Extensions");
                        if(!SnapshotPath(ext,true))return;
                        foreach(var dir in Directory.EnumerateDirectories(ext)){
                            string key=Path.GetFileName(dir);
                            if(!Regex.IsMatch(key,"^[a-p]{32}$"))continue;
                            TryRead(part,()=>{
                                if(!SnapshotPath(dir,true))throw new IOException();
                                string last=Directory.EnumerateDirectories(dir).OrderByDescending(ExtensionVersion).ThenByDescending(x=>x).FirstOrDefault();
                                if(last==null||!SnapshotPath(last,true))throw new IOException();
                                string manifest=Path.Combine(last,"manifest.json");
                                if(!SnapshotPath(manifest,false))throw new InvalidDataException();
                                var obj=ReadObject(manifest,524288);
                                if(obj==null)throw new InvalidDataException();
                                string name=Sys.Plain(Field(obj,"name") as string),version=Sys.Plain(Field(obj,"version") as string);
                                if(name==""||name.StartsWith("__MSG_"))name=key;
                                string changes=OverrideSummary(obj);
                                part.Add(dir,browser+" · "+id+" · "+name,dir,JoinValues("扩展目录",version,changes==""?"":"声明修改"+changes));
                            },dir);
                        }
                    });
                }
            });
        }
    }
    void CapturePreferences(SnapshotPart part,string browser,string id,string file){
        if(!SnapshotPath(file,false))return;
        var obj=ReadObject(file,8*1024*1024);
        if(obj==null)throw new InvalidDataException();
        string prefix=browser+" · "+id+" · ";
        string home=Field(obj,"homepage") as string;
        if(home!=null)part.Add(file+"|home",prefix+"主页",file,AddressSummary(home),home);
        object blank=Field(obj,"homepage_is_newtabpage");
        if(blank is bool)part.Add(file+"|blank",prefix+"主页按钮",file,(bool)blank?"新标签页":"指定主页");
        var session=Field(obj,"session") as Dictionary<string,object>;
        object mode=Field(session,"restore_on_startup");
        if(mode is int)part.Add(file+"|mode",prefix+"启动模式",file,"模式 "+mode);
        object urls=Field(session,"startup_urls");
        if(urls==null)return;
        var list=urls as object[];
        if(list==null)throw new InvalidDataException();
        if(list.Length>64)part.Skip("启动网址超出 64 项");
        for(int i=0;i<Math.Min(list.Length,64);i++){
            string address=list[i] as string;
            if(address==null){part.Skip("无法识别部分启动网址");continue;}
            part.Add(file+"|page:"+i,prefix+"启动页 "+(i+1),file,AddressSummary(address),address);
        }
    }
    internal void CaptureShell(Snapshot s){
        foreach(var folder in new[]{Environment.SpecialFolder.Startup,Environment.SpecialFolder.CommonStartup,
            Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory,
            Environment.SpecialFolder.StartMenu,Environment.SpecialFolder.CommonStartMenu}){
            bool startup=folder==Environment.SpecialFolder.Startup||folder==Environment.SpecialFolder.CommonStartup;
            bool menu=folder==Environment.SpecialFolder.StartMenu||folder==Environment.SpecialFolder.CommonStartMenu;
            string path=Sys.Env(folder);
            string label=(folder.ToString().StartsWith("Common")?"公共":"个人")+(startup?"启动文件夹":menu?"开始菜单":"桌面");
            CapturePart(s,startup?Track.Startup:Track.Shortcut,folder+"|"+path,label,p=>CaptureLinks(p,path,0,startup));
            // The localized Start Menu can contain a junction to Programs.
            // Visit the canonical shell folder directly, once, without following it.
            if(menu){
                string programs=Sys.Env(folder==Environment.SpecialFolder.StartMenu?Environment.SpecialFolder.Programs:Environment.SpecialFolder.CommonPrograms);
                CapturePart(s,Track.Shortcut,"programs:"+folder+"|"+programs,label+" · 程序",p=>CaptureLinks(p,programs,12,false));
            }
        }
        string pin=Path.Combine(Sys.Roam,@"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        CapturePart(s,Track.Shortcut,"pinned:"+pin,"任务栏固定项",p=>CaptureLinks(p,pin,0,false));
    }
    internal void CaptureLinks(SnapshotPart part,string dir,int depth,bool startup){
        if(!SnapshotPath(dir,true))return;
        foreach(var file in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
            Check();
            if(file is DirectoryInfo){
                if(depth==0)continue;
                if(Sys.Eq.Equals(file.FullName,Sys.Env(Environment.SpecialFolder.Startup))||
                   Sys.Eq.Equals(file.FullName,Sys.Env(Environment.SpecialFolder.CommonStartup)))continue;
                TryRead(part,()=>CaptureLinks(part,file.FullName,depth-1,false));continue;
            }
            bool link=file.Extension.Equals(".lnk",StringComparison.OrdinalIgnoreCase);
            if(!link&&(!startup||Sys.Eq.Equals(file.Name,"desktop.ini")))continue;
            TryRead(part,()=>{
                string path=file.FullName;
                if((file.Attributes&Unavailable)!=0||!SnapshotPath(path,false))throw new IOException();
                if(!link){part.Add(path,file.Name,path,"启动文件");return;}
                string target,args;
                Shortcut.SnapshotTarget(path,out target,out args);
                var hosts=Regex.Matches(args,@"https?://[^\s""<>]+",RegexOptions.IgnoreCase)
                    .Cast<Match>().Select(m=>BrowserAudit.Host(m.Value)).Where(x=>x!="").Distinct(Sys.Eq).Take(4);
                string summary=JoinValues(target==""?"未解析为本地程序":target,String.Join("、",hosts));
                part.Add(path,file.Name,path,summary,args);
            },file.FullName);
        }
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetVolumeNameForVolumeMountPoint(string root,StringBuilder name,int size);
    void CaptureVolumes(Snapshot s){
        foreach(var d in DriveInfo.GetDrives()){
            Check();if(d.DriveType!=DriveType.Fixed)continue;
            string root=d.RootDirectory.FullName;var volume=new StringBuilder(128);
            if(!d.IsReady||!GetVolumeNameForVolumeMountPoint(root,volume,volume.Capacity)){
                s.Begin(Track.Directory,root+"unavailable",root+" 无法核对磁盘").Skip("磁盘不可用或无法识别");
                continue;
            }
            string identity=root+"|"+volume;
            CapturePart(s,Track.Shortcut,"root:"+identity,root+" 根目录",p=>CaptureLinks(p,root,0,false));
            CapturePart(s,Track.Directory,identity,"软件目录 · "+root,part=>{
                foreach(string sub in new[]{"Program Files","Program Files (x86)","Programs","Apps","Software","软件","应用","应用程序","360"})
                    TryRead(part,()=>CaptureProgramFolder(part,Path.Combine(root,sub)));
                CaptureVendorFolders(part,Path.Combine(root,"ProgramData"));
            });
        }
        CapturePart(s,Track.Directory,"user:"+Sys.Local,"当前账户 · 软件目录",part=>{
            CaptureProgramFolder(part,Path.Combine(Sys.Local,"Programs"));
            CaptureVendorFolders(part,Sys.Local);
            CaptureVendorFolders(part,Sys.Roam);
        });
    }
    void CaptureVendorFolders(SnapshotPart part,string root){
        if(!SnapshotPath(root,true))return;
        foreach(string name in Rules.Paths)TryRead(part,()=>{
            string path=Path.Combine(root,name);
            if(!SnapshotPath(path,true))return;
            part.Add(path,name,path,"厂商数据目录");
            if(Sys.Eq.Equals(root,Sys.Local)||Sys.Eq.Equals(root,Sys.Roam))
                CaptureProduct(part,new DirectoryInfo(path),SuiteFolders.Contains(name));
        });
    }
    static readonly HashSet<string> SuiteFolders=new HashSet<string>(
        new[]{"360","Qihoo","Qihoo360","Qihu360","2345","2345Soft","Tencent","Google","Sogou","Baidu","UCWeb"},Sys.Eq);
    static readonly HashSet<string> ProductFolders=new HashSet<string>(Rules.Paths.Concat(
        new[]{"Chrome","Edge","WeChat","Weixin","QQ","QQNT","Explorer","Browser","Brave-Browser"}),Sys.Eq);
    // Follow only a bounded, explicit layout: suite / product / Application.
    // An already present suite folder must not hide a new sibling product.
    void CaptureProduct(SnapshotPart part,DirectoryInfo dir,bool suite,bool allowApplication=true){
        if(!SnapshotPath(dir.FullName,true))throw new IOException();
        foreach(var item in dir.EnumerateFileSystemInfos()){
            Check();
            if(item is DirectoryInfo){
                bool child=suite&&ProductFolders.Contains(item.Name);
                bool app=allowApplication&&Sys.Eq.Equals(item.Name,"Application");
                if(!child&&!app)continue;
                TryRead(part,()=>{
                    if((item.Attributes&Unavailable)!=0)throw new IOException();
                    if(child)part.Add(item.FullName,item.Name,item.FullName,"产品子目录");
                    CaptureProduct(part,(DirectoryInfo)item,false,child);
                });
            }else if(item.Extension.Equals(".exe",StringComparison.OrdinalIgnoreCase)&&
                !helper.IsMatch(item.Name)&&!Removal.LooksLike(item.Name)){
                TryRead(part,()=>{
                    if((item.Attributes&Unavailable)!=0)throw new IOException();
                    long bytes=((FileInfo)item).Length;
                    part.Add(item.FullName,item.Name,item.FullName,"程序文件  ·  "+Sys.Size(bytes),bytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
                },item.FullName);
            }
        }
    }
    internal void CaptureProgramFolder(SnapshotPart part,string dir){
        if(!SnapshotPath(dir,true))return;
        foreach(var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
            Check();
            if(entry.Name.StartsWith("$")||entry.Name.Equals("QingLi.Recovery.v1",StringComparison.OrdinalIgnoreCase)
                ||entry.Name.Equals("WindowsApps",StringComparison.OrdinalIgnoreCase)||LocalRecords.IsPrivatePath(entry.FullName))continue;
            if(!(entry is DirectoryInfo)&&!entry.Extension.Equals(".exe",StringComparison.OrdinalIgnoreCase))continue;
            TryRead(part,()=>{
                if((entry.Attributes&Unavailable)!=0){part.Skip("部分目录含链接或脱机文件",entry.FullName);return;}
                if(entry.FullName.Length>=248){part.Skip("部分软件目录路径过长");return;}
                part.Add(entry.FullName,entry.Name,entry.FullName,entry is DirectoryInfo?"一级目录":"程序文件");
                if(entry is DirectoryInfo&&(SuiteFolders.Contains(entry.Name)||ProductFolders.Contains(entry.Name)))
                    CaptureProduct(part,(DirectoryInfo)entry,SuiteFolders.Contains(entry.Name));
            });
        }
    }
}
static partial class Shortcut {
    // Parse a single immutable byte buffer so targets and arguments cannot come
    // from different reads. Do not activate or resolve a shortcut through Shell.
    public static void SnapshotTarget(string path,out string target,out string arguments){
        using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var rd=new BinaryReader(stream)){
            if(stream.Length<76||stream.Length>1048576)throw new InvalidDataException();
            int length=(int)stream.Length;byte[] bytes=rd.ReadBytes(length);
            if(bytes.Length!=length||stream.Length!=length)throw new IOException();
            int start,end;target=Parse(bytes,path);
            arguments=ArgumentField(bytes,out start,out end,false);
        }
    }
}
}
