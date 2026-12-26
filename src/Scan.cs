using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using System.Windows.Forms;

namespace QingLi {
partial class Scanner {
    readonly List<Row> rows=new List<Row>();
    readonly HashSet<string> seen=new HashSet<string>(Sys.Eq);
    readonly Dictionary<string,string> evidence=new Dictionary<string,string>(Sys.Eq);
    readonly Dictionary<string,string> installed=new Dictionary<string,string>(Sys.Eq);
    readonly Action<int,string> status;
    readonly CancellationToken token;
    int skipped, noteCount;
    bool incomplete;
    public Scanner(Action<int,string> st,CancellationToken t){status=st;token=t;}
    void Note(string where,string why){
        noteCount++;
        if(noteCount<=120)rows.Add(new Row{Name="未完整扫描",Kind="扫描提示",Place=Sys.Plain(where),Why=Sys.Plain(why),Tags=Tag.Notes});
    }
    void Check(){token.ThrowIfCancellationRequested();}
    void Stage(int n,string what,Action fn){
        Check();status(n,what);
        try{fn();}catch(OperationCanceledException){throw;}catch(Exception e){Note(what,e.Message);if(n<=40)incomplete=true;}
    }
    public List<Row> Run(bool deep=false){
        full=deep;
        Stage(3,"读取软件与隐藏卸载项",delegate{EachHive(Apps);StoreApps();});
        Stage(13,"检查进程与服务",delegate{Processes();Services();});
        Stage(23,"检查计划任务",Tasks);
        Stage(32,"检查自启动与程序路径",delegate{EachHive(Start);StartupDirs();});
        Stage(39,"查找快捷方式和磁盘程序",Discover);
        Stage(42,"检查浏览器策略与扩展",delegate{ReadPolicies(false);EachHive(Associations);Browsers();});
        Stage(57,"核对厂商注册表",delegate{EachHive(VendorKeys);});
        Stage(68,"检查常用安装目录",Dirs);
        Stage(78,"计算可隔离的文件",delegate{foreach(Root a in Rules.Standard())FileGroup(a);});
        Stage(95,"读取本机隔离记录",delegate{rows.AddRange(Bundle.Inventory(Note));});
        if(incomplete)Note("软件或后台清单","部分清单无法核实，厂商目录与厂商键已改为仅查看。");
        if(skipped>0)Note("文件扫描","跳过了 "+skipped+" 个受保护、无法读取、含链接或过长的路径。");
        if(noteCount>120)rows.Add(new Row{Tags=Tag.Notes,Kind="扫描提示",Name="另有 "+(noteCount-120)+" 条提示未列出",Place="扫描范围",Why="可使用原账户的管理员权限重扫。"});
        return rows.OrderByDescending(r=>r.Tags==Tag.Vault?100:(r.Tags&Tag.Focus)!=0&&r.Links!=null?96:(r.Tags&Tag.Focus)!=0&&r.Remove!=null?92:(r.Tags&Tag.Focus)!=0?(r.Kind=="软件登记"||r.Kind=="隐藏卸载项"?85:80):r.Remove!=null?72:r.Links!=null?68:(r.Tags&Tag.Hidden)!=0?60:r.Can?50:0).ThenByDescending(r=>r.Tags==Tag.Vault?0:r.Bytes).ToList();
    }
    void VendorActivity(Row[] targets,IEnumerable<Row> known){
        EachHive(Apps);StoreApps();Processes();Services();Tasks();EachHive(Start);StartupDirs();CheckVendorPaths(targets);
        foreach(var app in known){
            Check();
            if(app.ProgramFile!=""&&Removal.RealFile(app.ProgramFile))
                Signal(app.Name,app.ProgramFile,DirOf(app.ProgramFile));
        }
    }
    public Dictionary<Row,string> Recheck(IEnumerable<Row> picked,IEnumerable<Row> known){
        var blocks=new Dictionary<Row,string>();
        var targets=picked.Where(r=>r.Op==Op.Key&&Rules.IsVendor(r.Reg)||r.Op==Op.Files&&r.Area!=null&&(r.Area.Mode==Mode.Leftover||r.Whole)).ToArray();
        if(targets.Length==0)return blocks;
        try{VendorActivity(targets,known);}
        catch(OperationCanceledException){throw;}
        catch(Exception ex){
            foreach(var t in targets)blocks[t]="无法核实软件状态。"+Sys.Plain(ex.Message);
            return blocks;
        }
        foreach(var t in targets){
            string reason=t.Brand==""?"缺少厂商信息，请重新扫描。":t.Area==null?Blocked(t.Brand,t.Name):FolderBlock(t.Area);
            if(reason!="")blocks[t]=reason;
        }
        return blocks;
    }
    void Add(Row r){
        if(r.Brand!=""){r.Tags|=Tag.Focus;if(r.Brand.Contains("浏览器")||r.Brand=="世界之窗"||Regex.IsMatch(r.Name,@"浏览器|360se|360chrome|2345explorer|browser",RegexOptions.IgnoreCase))r.Tags|=Tag.Web;}
        rows.Add(r);
    }
    void EachHive(Action<RegistryKey,bool,bool> fn){
        foreach(bool m in new[]{false,true})foreach(bool w in new[]{false,true}){
            Check();try{using(var h=new RegSpot(m,w,"").Hive())fn(h,m,w);}
            catch(OperationCanceledException){throw;}catch(Exception e){Note(m?"HKLM":"HKCU",e.Message);if(fn==Apps || fn==Start)incomplete=true;}
        }
    }
    void Apps(RegistryKey hive,bool m,bool w) {
        using(var root=hive.OpenSubKey(Rules.Un)){
            if(root==null)return;
            foreach(string sub in root.GetSubKeyNames()){
                Check();
                try{using(var k=root.OpenSubKey(sub)){
                    if(k==null)continue;
                    string title=Sys.Read(k,"DisplayName"),pub=Sys.Read(k,"Publisher"),ver=Sys.Read(k,"DisplayVersion"),folder=Sys.Read(k,"InstallLocation").Trim('"');
                    string un=Sys.Read(k,"UninstallString"),icon=Sys.Read(k,"DisplayIcon");
                    string b=Sys.Cat(title+" "+sub+" "+pub+" "+folder+" "+icon+" "+un);
                    bool hidden=Sys.Read(k,"SystemComponent")=="1",noname=title=="";
                    if(noname && un=="" && folder=="" && b==""&&!hidden)continue;
                    if(noname)title=Sys.Plain(sub);
                    if(!seen.Add("a"+m+sub+"\0"+title+"\0"+un+"\0"+folder+"\0"+hidden))continue;
                    Record(b,title+" "+sub+" "+folder+" "+icon+" "+un,"卸载登记「"+title+"」");
                    if(folder!="")installed[folder.TrimEnd('\\')]=title;
                    var spot=new RegSpot(m,w,Rules.Un+"\\"+sub);
                    string why=hidden?"标记为 SystemComponent=1，卸载列表可能不显示。常见于驱动和运行库，先核实用途。":noname?"缺少显示名称，普通软件列表中可能看不到。":"有卸载登记。确认不用时，先去系统设置卸载，重启后再扫描。";
                    var app=new Row{Name=title,Brand=b,Kind=hidden?"隐藏卸载项":noname?"无名称登记":"软件登记",Tags=Tag.App|((hidden||noname)?Tag.Hidden:0)|(Regex.IsMatch(title,"browser|浏览器|Firefox|Chrome|Edge",RegexOptions.IgnoreCase)?Tag.Web:0),
                        RegistrySource=spot,Place=spot.Label,Why=why,Tip=hidden||noname?"先核实":"系统卸载",Detail="发布者  "+(pub==""?"未知":pub)+"    版本  "+(ver==""?"未知":ver)+(folder==""?"":"    位置  "+folder)};
                    try{Register(app,spot,k,folder,icon,un,hidden||noname);}catch{app.Tip="需核对";app.Why="无法安全解析卸载登记。";}
                    Add(app);
                }}catch(Exception e){incomplete=true;Note("卸载项 "+sub,e.Message);}
            }
        }
    }
    void StoreApps(){
        const string root=@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
        try{using(var packages=Registry.CurrentUser.OpenSubKey(root)){
            if(packages==null)return;
            foreach(string id in packages.GetSubKeyNames()){
                Check();string family=id.Split('_')[0];
                try{using(var k=packages.OpenSubKey(id)){
                    if(k==null)continue;
                    string folder=Sys.Read(k,"PackageRootFolder"),title=Sys.Read(k,"DisplayName");
                    if(title.Length==0 || title.StartsWith("@")||title.StartsWith("ms-resource:",StringComparison.OrdinalIgnoreCase))title=family;
                    string b=Sys.Cat(family+" "+title);
                    Record(b,family+" "+title,"应用包「"+title+"」");
                    if(b==""&&(Sys.Inside(folder,Sys.Win)||Regex.IsMatch(family,@"^Microsoft\.(NET|VCLibs|WindowsAppRuntime|UI\.Xaml|WinAppRuntime|Windows\.|Services\.Store)",RegexOptions.IgnoreCase)))continue;
                    if(!seen.Add("pkg:"+family))continue;
                    Add(new Row{Kind="应用包登记",Tags=Tag.App,Brand=b,Name=Sys.Plain(title),Place=Sys.Plain(id),Detail="当前账户的应用包记录，相同标识已合并。",
                        Why="可能是商店应用或依赖组件。请在系统设置中确认用途和安装状态。",Tip="先核实"});
                }}catch(Exception e){Note("应用包 "+family,e.Message);}
            }
        }}catch(OperationCanceledException){throw;}catch(Exception e){Note("应用包登记",e.Message);}
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool QueryFullProcessImageName(IntPtr h,int flags,StringBuilder path,ref int size);
    [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(int access,bool inherit,int pid);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    void Processes(){
        int own;using(var self=Process.GetCurrentProcess())own=self.Id;
        foreach(Process p in Process.GetProcesses()){
            using(p){Check();try{
                if(p.Id==own)continue;
                string name=p.ProcessName,path="";
                IntPtr h=OpenProcess(4096,false,p.Id);
                if(h!=IntPtr.Zero)try{var s=new StringBuilder(2048);int n=s.Capacity;if(QueryFullProcessImageName(h,0,s,ref n))path=s.ToString();}finally{CloseHandle(h);}
                string b=Sys.Cat(name+" "+path);
                Record(b,name+" "+path,"运行进程「"+name+"」");
                if((path==""||Sys.Inside(path,Sys.Win))&&b=="")continue;
                if(!seen.Add("p"+name+path))continue;
                Evidence("运行进程",name,b,path,"正在运行，相同路径的进程已合并。",false,"",path);
            }catch(InvalidOperationException){}catch(Exception){skipped++;}}
        }
    }
    void Evidence(string kind,string name,string brand,string path,string why,bool hidden,string source,params string[] targets){
        bool temp=Regex.IsMatch(path,@"\\(Temp|Downloads|回收站|\$Recycle\.Bin)\\",RegexOptions.IgnoreCase);
        Add(new Row{Kind=kind,Targets=targets,EvidenceSource=source,Name=Sys.Plain(name),Place=path==""?"未取得本地路径":Sys.Plain(path),Brand=brand,
            Tags=Tag.Back|(hidden?Tag.Hidden:0)|(temp?Tag.Focus:0),Why=why+(temp?" 路径位于临时、下载或回收目录，请核对来源。":""),Tip=brand!=""||temp?"先核实":"仅查看"});
    }
    void Services(){
        using(var k=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services")){
            if(k==null){incomplete=true;return;}
            foreach(string n in k.GetSubKeyNames()){
                Check();try{using(var svc=k.OpenSubKey(n)){
                    if(svc==null)continue;
                    string title=Sys.Read(svc,"DisplayName"),command=Sys.Read(svc,"ImagePath"),b=Sys.Cat(n+" "+title+" "+command),p=Sys.Exe(command);
                    bool driver=Sys.Read(svc,"Type")=="1" || Sys.Read(svc,"Type")=="2";
                    if(b!="" && (p=="" || !Sys.MissingExe(p)))Record(b,n+" "+title+" "+command,"服务或驱动「"+n+"」");
                    if(b==""&&(driver || p=="" || Sys.Inside(p,Sys.Win)))continue;
                    string startup=Sys.Read(svc,"Start");
                    string mode=startup=="2"?"自动":startup=="3"?"按需":startup=="4"?"禁用":"系统";
                    Evidence(driver?"驱动登记":"系统服务",title==""||title.StartsWith("@")?n:title,b,p!=""?p:@"HKLM\SYSTEM\CurrentControlSet\Services\"+n,
                        "服务名 "+n+"，启动类型为"+mode+"。请通过所属软件处理。",false,@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\"+n,p);
                }}catch(Exception e){Note(n,e.Message);}
            }
        }
    }
    static void Free(object o){if(o!=null && Marshal.IsComObject(o))Marshal.FinalReleaseComObject(o);}
    void Tasks(){
        dynamic service=null,root=null;
        try{
            service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));service.Connect();
            root=service.GetFolder(@"\");WalkTasks(root,0);
        }finally{Free(root);Free(service);}
    }
    void WalkTasks(dynamic folder,int depth){
        if(depth>18){if(snapshotTasks!=null)snapshotTasks.Skip("任务目录层级过深");return;}
        Check();dynamic list=null,subs=null;
        try{
            list=folder.GetTasks(1);
            for(int j=1;j<=(int)list.Count;j++){
                Check();dynamic t=null,d=null,acts=null,settings=null;
                try{
                    t=list[j];string path=t.Path,name=t.Name;d=t.Definition;acts=d.Actions;settings=d.Settings;
                    bool hidden=settings.Hidden,enabled=t.Enabled;
                    bool ms=path.StartsWith(@"\Microsoft\",StringComparison.OrdinalIgnoreCase);
                    var paths=new List<string>();string match=path;
                    for(int i=1;i<=(int)acts.Count && i<=32;i++){
                        dynamic act=acts[i];
                        try{if((int)act.Type==0){
                            string cmd=Sys.Plain((string)act.Path),arg=Sys.Plain((string)act.Arguments);
                            paths.Add(cmd);match+=" "+cmd+" "+arg;
                        }}finally{Free(act);}
                    }
                    if(snapshotTasks!=null){
                        string xml=(string)d.XmlText;
                        CaptureTask(path,name,enabled,hidden,paths,xml??match);
                        continue;
                    }
                    string b=Sys.Cat(match);
                    if(b!="" && enabled && paths.Any(x=>!Sys.MissingExe(Environment.ExpandEnvironmentVariables(x.Trim('"')))))Record(b,match,"计划任务「"+name+"」");
                    if(ms && b=="" && !Regex.IsMatch(match,@"\\(AppData|Temp|Downloads)\\",RegexOptions.IgnoreCase))continue;
                    Evidence(hidden?"隐藏任务":"计划任务",name,b,path+(paths.Count>0?"  →  "+String.Join(" / ",paths):""),(enabled?"已启用":"已禁用")+(hidden?"，任务设置为隐藏。":"。")+"可在任务计划程序中核对。",hidden,path,paths.Select(x=>Sys.Exe(x)).ToArray());
                }catch(Exception e){if(snapshotTasks!=null)snapshotTasks.Skip(ReadFailure(e));else Note("计划任务",e.Message);}
                finally{Free(settings);Free(acts);Free(d);Free(t);}
            }
        }catch(OperationCanceledException){throw;}catch(Exception e){if(snapshotTasks!=null)snapshotTasks.Skip(ReadFailure(e));else Note("计划任务目录",e.Message);}
        finally{Free(list);}
        try{
            subs=folder.GetFolders(0);
            for(int n=1;n<=(int)subs.Count;n++){
                dynamic child=subs[n];
                try{WalkTasks(child,depth+1);}finally{Free(child);}
            }
        }catch(OperationCanceledException){throw;}catch(Exception e){if(snapshotTasks!=null)snapshotTasks.Skip(ReadFailure(e));else Note("计划任务子目录",e.Message);}
        finally{Free(subs);}
    }

    void Offer(Row row,RegSpot r){
        try{
            RegWork.CheckTarget(r);
            row.Hash=RegWork.Hash(RegWork.Capture(r));
            row.SystemWide=r.Machine;row.Reg=r;row.Op=r.Value==null?Op.Key:Op.Value;
        }catch(Exception e){
            row.Tip=r.Machine&&!Sys.Admin&&(e is UnauthorizedAccessException || e is System.Security.SecurityException || (e is System.ComponentModel.Win32Exception && ((System.ComponentModel.Win32Exception)e).NativeErrorCode==5))?"需管理员":"需复查";
            row.Detail+="  无法安全移除。"+Sys.Plain(e.Message);
        }
    }
    void Start(RegistryKey hive,bool m,bool w){
        foreach(string part in new[]{"Run","RunOnce",@"Policies\Explorer\Run"}){
            string key=Rules.CV+part;
            using(var k=hive.OpenSubKey(key)){
                if(k==null)continue;
                foreach(string name in k.GetValueNames()){
                    Check();
                    string cmd=Sys.Read(k,name),exe=Sys.Exe(cmd),brand=Sys.Cat(name+" "+cmd);
                    if(!seen.Add("r"+m+(m?w.ToString():"")+key+"\0"+name+"\0"+cmd))continue;
                    bool missing=Sys.MissingExe(exe);
                    if(brand!=""&&!missing)Record(brand,name+" "+cmd,"启动项「"+Sys.Plain(name)+"」");
                    var spot=new RegSpot(m,w,key,name);
                    var row=new Row{Targets=new[]{exe},Tags=Tag.Reg|Tag.Back,Brand=brand,Missing=missing,Tip=missing?"需复查":"启动登记",Kind=missing?"失效启动项":"启动项",Name=Sys.Plain(name)==""?"未命名启动项":Sys.Plain(name),RegistrySource=spot,Place=spot.Label,
                        Why=missing?"登记的本地 EXE 路径不存在。请确认程序确已卸载，避免移除待更新的启动项。":"登录启动登记。先通过软件设置或系统启动管理核实。",
                        Detail=exe==""?"命令未展开，保留此项。":"目标  "+exe};
                    if(Regex.IsMatch(cmd,@"\\(Temp|Downloads|AppData\\Local\\Temp)\\",RegexOptions.IgnoreCase)){row.Tags|=Tag.Focus;row.Why+=" 命令涉及临时或下载目录。";}
                    if(missing && part=="Run" && name!="" && cmd.IndexOfAny(new[]{'|','&','>','<'})<0 && !name.StartsWith("!") && !name.StartsWith("*") && !cmd.Contains("%") && (cmd.StartsWith("\"")||!exe.Contains(" ")))Offer(row,spot);
                    else if(missing)row.Why="路径失效，但属于临时或策略启动项，或命令无法明确解析。请核对原登记。";
                    Add(row);
                }
            }
        }
        string ap=Rules.AP.TrimEnd('\\');
        using(var root=hive.OpenSubKey(ap)){
            if(root==null)return;
            foreach(string n in root.GetSubKeyNames()){
                Check();try{using(var k=root.OpenSubKey(n)){
                    if(k==null)continue;
                    string cmd=Sys.Read(k,""),exe=Sys.Exe(cmd),brand=Sys.Cat(n+" "+cmd);
                    bool missing=Sys.MissingExe(exe);
                    if(brand==""&&!missing)continue;
                    if(brand!="" && !missing && exe!="")Record(brand,n+" "+exe,"应用路径「"+n+"」");
                    if(!seen.Add("ap"+m+(m?w.ToString():"")+n+"\0"+cmd))continue;
                    var spot=new RegSpot(m,w,Rules.AP+n);
                    var row=new Row{Targets=new[]{exe},Tags=Tag.Reg,Name=Sys.Plain(n),Kind="应用路径",Brand=brand,Missing=missing,Tip=missing?"需复查":"有程序路径",RegistrySource=spot,Place=spot.Label,Detail="目标  "+(exe==""?"未解析":exe),
                        Why=missing?"本地程序路径已失效。确认卸载后可移除对应的 App Paths 项。":"应用路径登记仍存在，请先确认是否还在使用。"};
                    if(missing && k.SubKeyCount==0 && !cmd.Contains("%") && Sys.Eq.Equals(n,Path.GetFileName(exe)) && Sys.Eq.Equals(exe,cmd.Trim('"')))Offer(row,spot);
                    else if(missing)row.Why="路径失效，但有子键、程序名不一致或路径含变量，请核对原登记。";
                    Add(row);
                }}catch(Exception e){Note(n,e.Message);}
            }
        }
    }
    void StartupDirs(){
        foreach(var folder in new[]{Environment.SpecialFolder.Startup,Environment.SpecialFolder.CommonStartup}){
            string dir=Sys.Env(folder);
            if(!Sys.Safe(dir))continue;
            foreach(var p in Directory.GetFiles(dir)){
                if(Sys.Eq.Equals(Path.GetFileName(p),"desktop.ini"))continue;
                string b=Sys.Cat(Path.GetFileName(p));Record(b,Path.GetFileName(p),"启动文件「"+Path.GetFileName(p)+"」");
                Evidence("启动文件夹",Path.GetFileName(p),b,p,"登录时可能执行。未打开快捷方式目标。",false,p,p.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)?Shortcut.Read(p):p);
            }
        }
    }
    // Product-specific locations get their own blockers. Shared vendor roots always use every signal.
    const string Qihoo="360 / 奇虎";
    static readonly string[][] products={
        new[]{@"^360(se6?|browser)$",@"360\s*(?:se(?!curity)|安全浏览器|browser(?!x)|浏览器)"},
        new[]{@"^360chrome$",@"360\s*(?:chrome(?![\s_-]*x)|极速浏览器(?!\s*x))"},
        new[]{@"^(360chromex|360browserx)$",@"360\s*(?:(?:chrome|browser)[\s_-]*x|极速浏览器\s*x)"},
        new[]{@"^(360safe|360guard|360security)$",@"360\s*(?:safe|guard|security|tray|安全卫士|卫士)|zhudongfangyu|qhsafe|qhactivedefense|qhwatchdog"},
        new[]{@"^360sd$",@"360\s*(?:sd|rp|杀毒)"},
        new[]{@"^360zip$",@"360\s*(?:zip|压缩)"},
        new[]{@"^360drvmgr$",@"360\s*(?:drv|驱动)"},
        new[]{@"^360wallpaper$",@"360\s*(?:wallpaper|壁纸|画报)"},
        new[]{@"^360desktop$",@"360\s*(?:desktop|桌面)"}
    };
    void Record(string b,string text,string why){
        if(b=="")return;
        if(!evidence.ContainsKey(b))evidence.Add(b,why);
        if(b!=Qihoo)return;
        foreach(var pair in products){
            if(Regex.IsMatch(text,pair[1],RegexOptions.IgnoreCase) && !evidence.ContainsKey(pair[0]))evidence.Add(pair[0],why);
        }
    }
    string Blocked(string brand,string name){
        string signal=brand, reason;
        if(brand==Qihoo){
            foreach(var pair in products)
                if(Regex.IsMatch(name,pair[0],RegexOptions.IgnoreCase)){signal=pair[0];break;}
        }
        if(evidence.TryGetValue(signal,out reason))return "关联到"+reason+"。请先核对是否还在用，卸载对应软件后重扫。";
        return incomplete?"部分软件或后台清单读取失败，请查看「扫描提示」。":"";
    }
    bool DirectoryUsed(string path){
        return installed.Keys.Any(p=>Sys.Eq.Equals(p,path)||Sys.Inside(p,path));
    }
    void VendorKeys(RegistryKey hive,bool m,bool w){VendorKeys(hive,m,w,null);}
    void VendorKeys(RegistryKey hive,bool m,bool w,HashSet<string> only){
        using(var software=hive.OpenSubKey("Software")){
            if(software==null)return;
            IEnumerable<string> all=only==null?software.GetSubKeyNames().Where(p=>Sys.Cat(p)!="").Concat(Rules.Nested).Distinct(Sys.Eq):only;
            foreach(string n in all){
                Check();try{using(var k=software.OpenSubKey(n)){
                    if(k==null)continue;
                    string b=Rules.Brand(n);if(b=="")continue;
                    var spot=new RegSpot(m,w,"Software\\"+n);
                    if(!seen.Add("v"+m+n+(m?w.ToString():"")))continue;
                    string why=Blocked(b,n);
                    var row=new Row{Tags=Tag.Reg,Name=n,Brand=b,Kind="厂商注册表",RegistrySource=spot,Place=spot.Label,Detail="直接子键 "+k.SubKeyCount+" 个，键值 "+k.ValueCount+" 个。此项包括下属内容。"};
                    if(!Rules.AllowSpot(spot)){row.Tip="范围外";why="仅名称匹配，无法确认整个键都属于目标软件。";}
                    else if(why!="")row.Tip=incomplete?"需复查":"有关联软件";
                    if(why==""){
                        why="未发现对应产品的活跃线索，可能是残留。请确认已卸载且不再需要其设置。";
                        Offer(row,spot);
                    }
                    row.Why=why;Add(row);
                }}catch(Exception e){Note(n,e.Message);}
            }
        }
    }
    void Associations(RegistryKey hive,bool m,bool w){
        if(!w && !m){
            foreach(string protocol in new[]{"http","https",".htm",".html"}){
                bool web=protocol.StartsWith("http");
                string path=(web?@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\":Rules.CV+@"Explorer\FileExts\")+protocol+@"\UserChoice";
                using(var k=hive.OpenSubKey(path)){
                    if(k==null)continue;
                    string id=Sys.Read(k,"ProgId");if(id=="")continue;
                    string brand=Sys.Cat(id);
                    Add(new Row{Name=protocol+"  →  "+id,Kind="默认打开方式",Brand=brand,RegistrySource=new RegSpot(false,false,path),Place=new RegSpot(false,false,path).Label,Tags=Tag.Web|Tag.Reg,
                        Why="当前账户的默认关联。如与预期不符，请从系统工具打开「默认应用」修改。",Tip="系统设置"});
                }
            }
        }
        foreach(string path in new[]{@"Software\Clients\StartMenuInternet",@"Software\Classes"}){
            bool client=path.EndsWith("StartMenuInternet");
            using(var parent=hive.OpenSubKey(path)){
                if(parent==null)continue;
                foreach(string n in parent.GetSubKeyNames()){
                    Check();
                    if(!client&&Sys.Cat(n)==""&&!Rules.Association(new RegSpot(m,w,Rules.Classes+n)))continue;
                    try{using(var cmd=parent.OpenSubKey(n+@"\shell\open\command")){
                        string exe=cmd==null?"":Sys.Exe(Sys.Read(cmd,""));
                        string b=Sys.Cat(n+" "+exe);
                        if(!client && cmd==null && !Regex.IsMatch(n,"seurl|sehtml|chromehtml|browser|html|document|url",RegexOptions.IgnoreCase))continue;
                        if(!seen.Add("class"+m+path+n+"\0"+exe))continue;
                        bool missing=Sys.MissingExe(exe);
                        var pos=new RegSpot(m,w,path+"\\"+n);
                        var item=new Row{Targets=new[]{exe},Name=Sys.Plain(n),Brand=b,Kind=client?"浏览器登记":"程序关联",Tags=Tag.Reg|Tag.Web,Missing=missing,
                            RegistrySource=pos,Place=pos.Label,Detail=exe==""?"未识别出本地程序路径。":"目标  "+exe,
                            Why="请在「系统工具 → 默认应用」中核对。不移除仍有可用程序或无法确认的关联。",Tip=exe==""?"未识别路径":"有关联程序"};
                        if(missing){
                            item.Why="路径失效。确认对应产品已卸载再选。将备份并移除此登记及子键，不改默认应用。";
                            if(Rules.Association(pos)){
                                Offer(item,pos);
                                if(item.Op==Op.Info)item.Why="路径失效，但未通过移除检查。请查看下方原因。";
                            }else{
                                item.Why="路径失效，但该登记可能由系统或多个软件共享，未开放整键移除。";
                                item.Tip="非专用关联";
                            }
                        }
                        Add(item);
                    }}catch(Exception e){Note(n,e.Message);}
                }
            }
        }
    }
    // The Software\Policies branch is shared between the 32/64-bit views.
    void ReadPolicies(bool strict){
        foreach(bool machine in new[]{false,true}){
            try{using(var h=new RegSpot(machine,false,"").Hive())Policies(h,machine,false);}
            catch(OperationCanceledException){throw;}
            catch(Exception e){
                if(strict)throw;
                Note(machine?"计算机浏览器策略":"用户浏览器策略",e.Message);
            }
        }
    }
    static readonly string[] PolicyBrowsers={@"Google\Chrome",@"Microsoft\Edge",@"Chromium",@"Mozilla\Firefox"};
    static readonly string[] PolicyBranches={"",@"\ExtensionInstallForcelist",@"\RestoreOnStartupURLs",@"\Extensions\Install",@"\Homepage",
                                        @"\Recommended",@"\Recommended\RestoreOnStartupURLs"};
    static bool RelevantPolicy(string sub,string key){
        return (sub!=""&&sub!=@"\Recommended")||Regex.IsMatch(key,"homepage|startup|newtabpage|defaultsearch|extension|proxy",RegexOptions.IgnoreCase);
    }
    void Policies(RegistryKey hive,bool m,bool w){
        foreach(string browser in PolicyBrowsers){
            string root=@"Software\Policies\"+browser;
            foreach(string sub in PolicyBranches){
                Check();
                using(var k=hive.OpenSubKey(root+sub)){
                    if(k==null)continue;
                    foreach(string key in k.GetValueNames()){
                        if(!RelevantPolicy(sub,key))continue;
                        string v=Sys.Read(k,key);
                        var spot=new RegSpot(m,w,root+sub,key);
                        string host=BrowserAudit.Host(v);
                        string b=Sys.Cat(v);
                        if(InspectPolicy(spot,browser,v,b))continue;
                        Add(new Row{BrowserCheck=true,RegistrySource=spot,Tags=Tag.Web|Tag.Reg|Tag.Focus,Kind="浏览器策略",
                            BrowserPage=browser==@"Google\Chrome"?"chrome://policy":browser==@"Microsoft\Edge"?"edge://policy":"",
                            Name=browser.Split('\\').Last()+"  ·  "+Sys.Plain(sub==""?key:sub.Substring(1)+"  "+key),Brand=b,Place=spot.Label,
                            Why="这是启动模式、搜索、扩展或其他策略。为避免更改无关设置，清屿只修复指定的网页地址。",
                            Detail=host==""?"请在浏览器策略页核实来源。":"指向域名  "+host,Tip="仅查看"});
                    }
                }
            }
        }
    }
    public List<Row> RefreshPolicies(List<Row> source){
        ReadPolicies(true);
        var prior=source.Where(r=>r.PolicyRow&&r.Pick&&r.CanRepair).ToList();
        foreach(var r in rows.Where(x=>x.CanRepair))
            r.Pick=prior.Any(old=>Sys.Eq.Equals(old.Place,r.Place)&&old.Hash==r.Hash);
        // Do not drop unrelated checked entries, preferences, shortcuts, or backups.
        return rows.Concat(source.Where(r=>!r.PolicyRow)).ToList();
    }
    void Browsers(){
        foreach(string sub in Rules.BrowPaths){
            Check();
            string dir=Path.Combine(Sys.Local,sub);if(!Directory.Exists(dir)||!Sys.Safe(dir))continue;
            bool ff=sub.StartsWith("Mozilla");string label=ff?"Firefox":sub.Split('\\').First(s=>!new[]{"360","Google","Microsoft","Tencent","2345Soft","BraveSoftware"}.Contains(s));
            string b=Sys.Cat(sub);
            try{foreach(string profile in Directory.GetDirectories(dir)){
                string id=Path.GetFileName(profile);if(!Rules.Profile(id,ff)||!Sys.Safe(profile))continue;
                if(label=="Chrome"||label=="Edge")ProfilePages(profile,label,id);
                foreach(string cache in Rules.CacheDirs){
                    string path=Path.Combine(profile,cache);if(!Directory.Exists(path))continue;
                    FileGroup(new Root(path,label+"  ·  "+id+"  ·  "+cache,Mode.Cache,false,b,label));
                }
                string ext=Path.Combine(profile,"Extensions");
                if(!ff&&Directory.Exists(ext)&&Sys.Safe(ext))Extensions(ext,label,id);
            }}catch(OperationCanceledException){throw;}catch(Exception e){Note(dir,e.Message);}
        }
    }
    string JsonValue(string path,string key){
        if(!File.Exists(path)||!Sys.Safe(path)||new FileInfo(path).Length>524288)return "";
        try{
            var j=new JavaScriptSerializer{MaxJsonLength=524288,RecursionLimit=32};
            var obj=j.DeserializeObject(File.ReadAllText(path)) as Dictionary<string,object>;
            foreach(string s in key.Split('/')){
                if(obj==null || !obj.ContainsKey(s))return "";
                if(obj[s] is string)return Sys.Plain((string)obj[s]);
                obj=obj[s] as Dictionary<string,object>;
            }
        }catch{}
        return "";
    }
    void Extensions(string ext,string label,string profile){
        foreach(string dir in Directory.GetDirectories(ext)){
            Check();if(!Sys.Safe(dir)||!Regex.IsMatch(Path.GetFileName(dir),"^[a-p]{32}$"))continue;
            string last=Directory.GetDirectories(dir).OrderByDescending(ExtensionVersion).ThenByDescending(v=>v).FirstOrDefault();
            if(last==null||!Sys.Safe(last))continue;
            Dictionary<string,object> manifest=null;
            try{manifest=ReadObject(Path.Combine(last,"manifest.json"),524288);}catch(Exception){}
            string title=Sys.Plain(Field(manifest,"name") as string);
            string changes=OverrideSummary(manifest);
            if(title.StartsWith("__MSG_")){
                string key=title.Substring(6).TrimEnd('_')+"/message";title="";
                foreach(string lang in new[]{"zh_CN","en","en_US","zh_TW"}){
                    title=JsonValue(Path.Combine(last,"_locales",lang,"messages.json"),key);
                    if(title!="")break;
                }
            }
            string page=label=="Edge"?"edge://extensions":label=="Chrome"?"chrome://extensions":"";
            string id=Path.GetFileName(dir);
            Add(new Row{Tags=Tag.Web,Brand=Sys.Cat(title),Kind="浏览器扩展",Name=title==""?id:title,
                Place=dir,BrowserPage=page,BrowserProduct=page==""?"":label,BrowserCheck=changes!="",
                Tip=changes==""?"浏览器扩展":"可能改动页面",
                Why=label+" / "+profile+" 中"+(changes!=""?"此扩展声明可更改"+changes+"。":"有此扩展目录。")+"目录存在不代表正在启用。",
                Detail=(page==""?"请到浏览器的扩展管理页":("在 "+page))+" 核对扩展名称和 ID。可先关闭不认识的扩展并重启浏览器确认。扩展 ID　"+id});
        }
    }

    void Dirs(){
        var roots=Rules.Residues().Concat(FolderRules.Secondary()).GroupBy(a=>a.Path,Sys.Eq).ToDictionary(g=>g.Key,g=>g.First(),Sys.Eq);
        var check=new HashSet<string>(new[]{Sys.Local,Sys.Roam,Sys.Common,Sys.PF,Sys.PF86,Path.Combine(Sys.Local,"Programs")},Sys.Eq);
        foreach(var d in DriveInfo.GetDrives()){
            if(d.DriveType!=DriveType.Fixed||!d.IsReady)continue;
            string dir=d.RootDirectory.FullName;
            check.Add(dir);
            foreach(string name in new[]{"Program Files","Program Files (x86)","ProgramData","Programs","Apps","Software","软件","应用","应用程序"})check.Add(Path.Combine(dir,name));
        }
        var matched=new HashSet<string>(Sys.Eq);
        foreach(string dir in check){
            Check();if(!Directory.Exists(dir)||!Sys.Fixed(dir)||(dir.Length>3&&!Sys.Safe(dir)))continue;
            try{
                foreach(var p in Directory.GetDirectories(dir)){
                    Check();string name=Path.GetFileName(p);
                    if(LocalRecords.IsPrivatePath(p)||name=="QingLi.Recovery.v1"||name.StartsWith("$")||name.Length>180||Sys.Eq.Equals(p,Sys.Win))continue;
                    string b=Sys.Cat(name);
                    if(roots.ContainsKey(p)||byDir.ContainsKey(p))continue;
                    bool inspect=dir.Length>3 && !Sys.Eq.Equals(dir,Sys.Common);
                    if(b=="" && !inspect)continue;
                    if(!Sys.Safe(p))continue;
                    bool hidden=(File.GetAttributes(p)&FileAttributes.Hidden)!=0;
                    if(b=="" && (!inspect || installed.ContainsKey(p)))continue;
                    if(b==""){
                        try{if(!Directory.EnumerateFiles(p,"*.exe",SearchOption.TopDirectoryOnly).Any())continue;}catch{continue;}
                    }
                    if(!matched.Add(p))continue;
                    bool downloads=Regex.IsMatch(name,"下载|downloads?",RegexOptions.IgnoreCase);
                    Add(new Row{Name=name,Kind=hidden?"隐藏程序目录":"程序目录",Brand=b,Tags=Tag.App|(hidden?Tag.Hidden:0),Place=p,Tip=downloads?"保留下载":"需核对目录",
                        Why=downloads?"名称含下载，可能保存用户文件，程序不会批量清除此目录。":b==""?"顶层含 EXE，未匹配到相同安装目录登记。可能是便携软件、组件或登记不完整。":"目录名称命中重点名单，请先核实对应软件。非指定目录仅供查看。"});
                }
            }catch(OperationCanceledException){throw;}catch(Exception e){Note(dir,e.Message);}
        }
        foreach(var a in roots.Values){Check();AssessRoot(a);}
    }
    void FileGroup(Root a,string reason=""){
        Check();if(!Directory.Exists(a.Path))return;
        if(!Rules.AllowRoot(a) || !Sys.Safe(a.Path)){Note(a.Path,"跳过链接、无权访问或超出范围的目录。");return;}
        var pieces=new List<Piece>();int examined=0;
        DateTime cutoff=Rules.Before(a.Mode);
        var stack=new Stack<string>();stack.Push(a.Path);
        bool limited=false;
        while(stack.Count>0){
            Check();
            string dir=stack.Pop();
            try{
                if(dir!=a.Path&&!Sys.Safe(dir)){skipped++;continue;}
                foreach(var f in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                    Check();
                    if(++examined>180000 || pieces.Count>=80000){limited=true;break;}
                    try{
                        string rel=f.FullName.Substring(a.Path.Length+1);
                        if(f.FullName.Length>=248 || (f.Attributes & (FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.Offline))!=0){skipped++;continue;}
                        if(f is DirectoryInfo){if(!Rules.ProtectedPath(rel) && rel.Split('\\').Length<=18)stack.Push(f.FullName);continue;}
                        if((f.Attributes&FileAttributes.ReadOnly)!=0 || f.LastWriteTimeUtc>=cutoff || f.CreationTimeUtc>=cutoff || !Rules.AllowFile(a.Mode,rel))continue;
                        pieces.Add(new Piece(rel,((FileInfo)f).Length,f.LastWriteTimeUtc.ToFileTimeUtc()));
                    }catch{skipped++;}
                }
            }catch(OperationCanceledException){throw;}catch{skipped++;}
            if(limited){Note(a.Path,"达到单目录扫描上限，本轮仅列出已检查的部分。");break;}
        }
        bool left=a.Mode==Mode.Leftover;
        if(!left&&pieces.Count==0)return;
        string kind=left?"厂商残留候选":a.Mode==Mode.Temp?"临时文件":a.Mode==Mode.Crash?"崩溃转储":a.Browser==""?"图形缓存":"浏览器缓存";
        var r=new Row{Tags=Tag.Junk|(a.Browser==""?0:Tag.Web),Name=a.Name,Kind=kind,Brand=a.Brand,Place=a.Path,Area=a,Parts=pieces,Bytes=pieces.Sum(x=>x.Length),SystemWide=a.Machine};
        r.Why=left?"未检测到对应产品的活跃线索。确认已卸载再选，可能含程序文件和设置。仅处理明细中的文件。":
            a.Mode==Mode.Temp?"仅含超过 7 天的临时文件、日志和转储。请先关闭安装程序。":
            a.Mode==Mode.Crash?"超过 30 天的程序崩溃转储。需要排查故障时请保留。":"仅含超过 24 小时的指定缓存。建议先关闭相关软件，缓存可能会重建。";
        r.Detail="共 "+pieces.Count.ToString("N0")+" 个文件，"+Sys.Size(r.Bytes)+"。";
        if(reason!="")r.Why=reason+(pieces.Count>0?" 仅可单独隔离下方明细中列出的文件。":"");
        if(pieces.Count==0){r.Detail="未找到可单独隔离的文件。";r.Tags=Tag.App;r.Tip="保留目录";}
        else if(!Bundle.SameDrive(a)){r.Detail+="与隔离区不在同一分区，仅展示。";r.Tip="不同分区";}
        else r.Op=Op.Files;
        Add(r);
    }
}
}
