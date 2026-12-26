using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace QingLi {
partial class Scanner {
    // A snapshot is collected from scratch. The main window may have a mixture
    // of partial, filtered, or post-uninstall rows and is never our source.
    public Snapshot Capture(string name,CaptureKind kind,string parent){
        var s=new Snapshot{Name=SnapshotText.Name(name),Kind=kind,Owner=LocalRecords.Owner,Admin=Sys.Admin,
            Started=DateTime.UtcNow,Parent=parent??""};
        Check();status(5,"核对应用登记");
        CaptureRegistry(s);
        Check();status(25,"读取服务与计划任务");
        CapturePart(s,Track.Service,"scm","Windows 服务",CaptureServices);
        CapturePart(s,Track.Task,"scheduler","任务计划程序",part=>{
            try{snapshotTasks=part;Tasks();}
            finally{snapshotTasks=null;}
        });
        Check();status(48,"检查浏览器策略和用户配置");
        CaptureBrowsers(s);
        Check();status(70,"核对桌面、开始菜单和启动文件夹");
        CaptureShell(s);
        Check();status(83,"检查固定盘的软件目录和快捷方式");
        CaptureVolumes(s);
        Check();s.Finished=DateTime.UtcNow;
        status(96,"核对记录完整性");
        return s;
    }
    SnapshotPart snapshotTasks;
    static string ReadFailure(Exception ex){
        if(ex is UnauthorizedAccessException||ex is System.Security.SecurityException)return "此权限无法读取部分项目";
        if(ex is PathTooLongException)return "部分路径过长";
        if(ex is ArgumentException)return "配置格式异常";
        if(ex is InvalidDataException)return "部分项目格式异常或超出读取上限";
        if(ex is IOException)return "位置不可用、被占用或含链接";
        return "部分内容未能完整读取";
    }
    void TryRead(SnapshotPart part,Action work,string item=null){
        Check();
        try{work();}
        catch(OperationCanceledException){throw;}
        catch(Exception ex){
            if(ex is OutOfMemoryException)throw;
            part.Skip(ReadFailure(ex),item);
        }
    }
    void CapturePart(Snapshot s,Track group,string key,string label,Action<SnapshotPart> read){
        var part=s.Begin(group,key,label);
        TryRead(part,()=>read(part));
        Check();
    }

    // The user software branch is shared. The machine software branches are
    // distinct; keep both paths even when their display names happen to match.
    internal void CaptureRegistry(Snapshot s){
        foreach(var source in new[]{new RegSpot(false,false,""),new RegSpot(true,false,""),new RegSpot(true,true,"")}){
            string scope=source.Machine?(source.Wow?"计算机 32 位":"计算机 64 位"):"当前账户";
            string id=source.Machine?(source.Wow?"lm32":"lm64"):"cu";
            CapturePart(s,Track.Software,id+"-uninstall",scope+" · 卸载登记",part=>{
                using(var hive=source.Hive())using(var root=hive.OpenSubKey(Rules.Un)){
                    if(root==null)return;
                    foreach(string sub in root.GetSubKeyNames())TryRead(part,()=>{
                        using(var k=root.OpenSubKey(sub)){
                            if(k==null)throw new IOException();
                            string title=Sys.Read(k,"DisplayName"),publisher=Sys.Read(k,"Publisher"),version=Sys.Read(k,"DisplayVersion");
                            string un=Sys.Read(k,"UninstallString"),location=Sys.Read(k,"InstallLocation").Trim('"');
                            bool hidden=Sys.Read(k,"SystemComponent")=="1";
                            if(title==""&&un==""&&location==""&&!hidden)return;
                            string path=new RegSpot(source.Machine,source.Wow,Rules.Un+"\\"+sub).EditorPath;
                            string summary=JoinValues(version==""?"":"版本 "+version,publisher,
                                hidden?"隐藏登记":"",FolderValue(location),Executable(un));
                            part.Add(sub,title==""?sub:title,path,summary==""?"存在卸载登记":summary,un+"\0"+location);
                        }
                    });
                }
            });
            foreach(string leaf in new[]{"Run","RunOnce",@"Policies\Explorer\Run"}){
                string key=Rules.CV+leaf;
                var spot=new RegSpot(source.Machine,source.Wow,key);
                CapturePart(s,Track.Startup,id+"-"+leaf,scope+" · "+leaf,part=>{
                    using(var hive=spot.Hive())using(var k=hive.OpenSubKey(key)){
                        if(k==null)return;
                        foreach(string value in k.GetValueNames())TryRead(part,()=>{
                            string command=Sys.Read(k,value),exe=Executable(command);
                            string title=value==""?"默认值":value;
                            part.Add(key+"\0"+value,title,spot.EditorPath+"  →  "+title,exe==""?"命令已登记，参数已隐藏":exe,command);
                        });
                    }
                });
            }
        }
        CapturePart(s,Track.Software,"packages","当前账户 · 应用包",part=>{
            const string key=@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
            using(var hive=new RegSpot(false,false,key).Hive())using(var root=hive.OpenSubKey(key)){
                if(root==null)return;
                // Keep identities distinct by architecture, resource ID and publisher.
                var packages=new Dictionary<string,List<string>>(Sys.Eq);
                foreach(string id in root.GetSubKeyNames()){
                    Check();
                    string[] fields=id.Split('_');
                    string family=fields.Length==5?String.Join("_",fields.Where((x,i)=>i!=1)):id;
                    List<string> versions;
                    if(!packages.TryGetValue(family,out versions))packages[family]=versions=new List<string>();
                    versions.Add(fields.Length==5?fields[1]:"已登记");
                }
                foreach(var pkg in packages){
                    string versions=String.Join("、",pkg.Value.OrderBy(x=>x,StringComparer.Ordinal));
                    part.Add(pkg.Key,pkg.Key.Split('_')[0],pkg.Key,"应用包  ·  "+versions);
                }
            }
        });
    }
    static string JoinValues(params string[] parts){
        return String.Join("  ·  ",parts.Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct(Sys.Eq));
    }
    static string FolderValue(string value){
        return Regex.IsMatch(value,@"^[a-zA-Z]:\\[^""?*|<>]*$")?value:"";
    }
    static string Executable(string command){
        if(String.IsNullOrEmpty(command)||command.Length>32768)return "";
        // Deliberately omit argument strings, including embedded website URLs.
        string cmd=command.Trim();
        var m=Regex.Match(cmd,@"^(?:""(?<p>[^""]+\.exe)""|(?<p>[^""<>|?*]+?\.exe))(?=\s|$)",RegexOptions.IgnoreCase);
        if(!m.Success)return "";
        string path=m.Groups["p"].Value;
        if(path.Contains("://")||Regex.IsMatch(path,@"\s[-/]|[;&]|[\r\n]"))return "";
        return Regex.IsMatch(path,@"^(?:[a-zA-Z]:\\|%[A-Za-z0-9_()]+%\\|\\(?:SystemRoot|\\)|[^\\/: ]+\.exe$)",RegexOptions.IgnoreCase)?path:"";
    }
    void CaptureServices(SnapshotPart part){
        const string root=@"SYSTEM\CurrentControlSet\Services";
        using(var hive=new RegSpot(true,false,root).Hive())using(var parent=hive.OpenSubKey(root)){
            if(parent==null)throw new IOException();
            foreach(var key in parent.GetSubKeyNames())TryRead(part,()=>{
                using(var sub=parent.OpenSubKey(key)){
                    if(sub==null)throw new IOException();
                    int type;
                    if(!Int32.TryParse(Sys.Read(sub,"Type"),out type)||(type&0x30)==0)return;
                    string title=Sys.Read(sub,"DisplayName");
                    if(title==""||title.StartsWith("@"))title=key;
                    string start=Sys.Read(sub,"Start"),image=Sys.Read(sub,"ImagePath");
                    string mode=start=="2"?(Sys.Read(sub,"DelayedAutoStart")=="1"?"延迟自动":"自动"):start=="3"?"按需":start=="4"?"禁用":"启动类型 "+start;
                    part.Add(key,title,@"HKEY_LOCAL_MACHINE\"+root+"\\"+key,JoinValues(mode,Executable(image)),image);
                }
            });
        }
    }
    void CaptureTask(string path,string name,bool enabled,bool hidden,List<string> paths,string signature){
        var executables=paths.Select(Executable).Where(x=>x!="").Distinct(Sys.Eq).Take(4);
        snapshotTasks.Add(path,name,path,JoinValues(enabled?"启用":"禁用",hidden?"隐藏":"",String.Join("、",executables)),signature);
    }
}
}
