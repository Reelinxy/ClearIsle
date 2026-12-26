using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.Web.Script.Serialization;

namespace QingLi {
static partial class Rules {
    public static bool BrowserValue(RegSpot r){
        if(r==null||r.Value==null)return false;
        foreach(string root in new[]{@"Software\Policies\Google\Chrome",@"Software\Policies\Microsoft\Edge",
                                   @"Software\Policies\Google\Chrome\Recommended",@"Software\Policies\Microsoft\Edge\Recommended"}){
            if(Sys.Eq.Equals(r.Key,root))return Sys.Eq.Equals(r.Value,"HomepageLocation")||Sys.Eq.Equals(r.Value,"NewTabPageLocation");
            if(Sys.Eq.Equals(r.Key,root+@"\RestoreOnStartupURLs"))return Regex.IsMatch(r.Value,@"\A[1-9][0-9]{0,3}\z");
        }
        return false;
    }
}
static class BrowserAudit {
    public static string Host(string value){
        Uri uri;
        if(!Uri.TryCreate(value,UriKind.Absolute,out uri)||(uri.Scheme!="http"&&uri.Scheme!="https")||uri.UserInfo!="")return "";
        try{return uri.IdnHost.TrimEnd('.').ToLowerInvariant();}catch(UriFormatException){return ""; }
    }
    public static bool WebAddress(string v){
        return !String.IsNullOrEmpty(v)&&v.Length<=8192&&v==Sys.Plain(v)
            && !Regex.IsMatch(v,@"[\s\\]")&&Regex.IsMatch(v,@"\Ahttps?://",RegexOptions.IgnoreCase)
            &&Host(v)!="";
    }
    public static string StoredAddress(uint type,byte[] bytes){
        if(type!=1||bytes.Length<2||bytes.Length>16386||bytes.Length%2!=0)throw new IOException("只支持普通字符串网址。");
        string address=new System.Text.UnicodeEncoding(false,false,true).GetString(bytes);
        if(address.EndsWith("\0",StringComparison.Ordinal))address=address.Substring(0,address.Length-1);
        if(!WebAddress(address))throw new IOException("网址格式不支持，已保留原值。");
        return address;
    }
    public static bool Navigation(string v){
        string host=Host(v);
        return new[]{"2345.com","2345.cn","hao123.com"}.Any(domain=>host==domain||host.EndsWith("."+domain,StringComparison.OrdinalIgnoreCase));
    }
    [DllImport("netapi32.dll",CharSet=CharSet.Unicode)]static extern int NetGetJoinInformation(string server,out IntPtr name,out int join);
    [DllImport("netapi32.dll")]static extern int NetApiBufferFree(IntPtr p);
    [DllImport("mdmregistration.dll",CharSet=CharSet.Unicode)]static extern int IsDeviceRegisteredWithManagement(out int registered,uint length,IntPtr upn);
    public static string ManagementBlock(){
        IntPtr n=IntPtr.Zero;
        try{
            int join,managed;
            if(NetGetJoinInformation(null,out n,out join)!=0||join==0)return "无法确认域加入状态。";
            if(join!=1&&join!=2)return "电脑已加入组织域，请联系管理员。";
            if(IsDeviceRegisteredWithManagement(out managed,0,IntPtr.Zero)!=0)return "无法确认设备管理状态。";
            if(managed!=0)return "电脑已注册设备管理，请联系管理员。";
            foreach(bool m in new[]{true,false})using(var root=new RegSpot(m,false,"").Hive()){
                using(var key=root.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo"))if(key!=null&&key.SubKeyCount>0)return "检测到组织账户加入记录。";
                using(var key=root.OpenSubKey(@"Software\Policies\Google\Chrome"))if(key!=null&&Sys.Read(key,"CloudManagementEnrollmentToken")!="")return "检测到 Chrome 云管理注册信息。";
                using(var key=root.OpenSubKey(@"Software\Microsoft\Enrollments"))if(key!=null)foreach(string sub in key.GetSubKeyNames()){
                    using(var enrollment=key.OpenSubKey(sub))if(enrollment!=null&&Sys.Read(enrollment,"DiscoveryServiceFullURL")!="")return "检测到设备管理注册记录。";
                }
            }
            return "";
        }catch(Exception e){return "无法核对组织管理状态。"+Sys.Plain(e.Message);}finally{if(n!=IntPtr.Zero)NetApiBufferFree(n);}
    }
    public static void RequirePersonal(){
        string reason=ManagementBlock();
        if(reason!="")throw new IOException(reason);
    }
    public static void Validate(RegSpot r){
        if(!Rules.BrowserValue(r))throw new IOException("非指定浏览器网址策略。");
        RequirePersonal();
        using(var h=r.Hive())using(var key=h.OpenSubKey(r.Key)){
            if(key==null||key.GetValueKind(r.Value)!=RegistryValueKind.String||!WebAddress(key.GetValue(r.Value) as string))
                throw new IOException("策略已改变或不属于可处理的网页地址。");
        }
    }
}
partial class Scanner {
    string managementBlock;
    bool InspectPolicy(RegSpot r,string browser,string value,string brand){
        if(!Rules.BrowserValue(r))return false;
        string type=r.Key.EndsWith(@"\RestoreOnStartupURLs",StringComparison.OrdinalIgnoreCase)?"启动页":
            Sys.Eq.Equals(r.Value,"HomepageLocation")?"主页按钮":"新标签页";
        string host=BrowserAudit.Host(value);
        string level=r.Key.IndexOf(@"\Recommended",StringComparison.OrdinalIgnoreCase)>=0?"推荐":"强制";
        bool known=BrowserAudit.Navigation(value);
        var row=new Row{Tags=Tag.Web|Tag.Reg|Tag.Focus,Name=browser.Split('\\').Last()+"  ·  "+type+(host==""?"":"  ·  "+host),
            RegistrySource=r,Place=r.Label,Kind="浏览器策略",BrowserCheck=true,Brand=brand,Tip="仅核对",
            BrowserPage=browser.Contains("Chrome")?"chrome://policy":"edge://policy",BrowserHost=host,
            Why=(r.Machine?"整台电脑":"当前账户")+"的"+level+"策略。"+(type=="主页按钮"?"影响主页按钮，打开浏览器时的跳转还需检查启动页。":
                type=="启动页"?"在启动设置指定打开网址列表时生效。":"指定新标签页打开的网址。"),
            Detail="在 "+(browser.Contains("Chrome")?"chrome://policy":"edge://policy")+" 核对来源。"};
        try{
            if(!BrowserAudit.WebAddress(value))throw new IOException("仅支持 HTTP 或 HTTPS 网页地址。");
            if(managementBlock==null)managementBlock=BrowserAudit.ManagementBlock();
            if(managementBlock!="")throw new IOException(managementBlock);
            byte[] snapshot=RegWork.Capture(r);
            if(RegWork.BrowserAddress(r,snapshot)!=value)throw new IOException("网址已变化，请复查。");
            row.Hash=RegWork.Hash(snapshot);row.Reg=r;row.Op=Op.Value;row.SystemWide=r.Machine;
            row.Tip=known?"导航网址":"核对网址";
            row.Detail+=(known?" 常见导航网址也可能是主动设置的。":" 仅在确认网址未经你同意时修复。")+"只备份并移除此值。";
        }catch(Exception e){
            row.Tip="仅查看";
            row.Detail=Sys.Plain(e.Message)+" "+row.Detail;
        }
        Add(row);return true;
    }
    static Dictionary<string,object> ReadObject(string file,int limit){
        if(!File.Exists(file)||!Sys.Safe(file))return null;
        if((File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)throw new IOException();
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(stream.Length>limit)throw new InvalidDataException();
            byte[] buffer=new byte[(int)stream.Length];
            int length=0;
            while(length<buffer.Length){
                int n=stream.Read(buffer,length,buffer.Length-length);
                if(n==0)throw new InvalidDataException();
                length+=n;
            }
            if(stream.Length!=length)throw new IOException();
            string json=new System.Text.UTF8Encoding(false,true).GetString(buffer).TrimStart('\uFEFF');
            return new JavaScriptSerializer{MaxJsonLength=limit,RecursionLimit=90}.DeserializeObject(json) as Dictionary<string,object>;
        }
    }
    static object Field(Dictionary<string,object> obj,string name){
        object value;
        return obj!=null&&obj.TryGetValue(name,out value)?value:null;
    }
    void ProfilePages(string profile,string browser,string id){
        // These settings can live in either store. We only report the host and
        // where to change it. Never write, reset, or sign browser preferences.
        foreach(string kind in new[]{"Secure Preferences","Preferences"}){
            string file=Path.Combine(profile,kind);
            if(!File.Exists(file))continue;
            try{
                var obj=ReadObject(file,8*1024*1024);
                if(obj==null)throw new InvalidDataException();
                var session=Field(obj,"session") as Dictionary<string,object>;
                PageHint(browser,id,file,"主页按钮",Field(obj,"homepage") as string,Equals(Field(obj,"homepage_is_newtabpage"),true));
                var urls=Field(session,"startup_urls") as object[];
                if(urls==null)continue;
                int n=0;
                foreach(string url in urls.OfType<string>()){
                    if(++n>64){Note(browser+" "+id,"启动网址过多，仅列出前 64 个。");break;}
                    PageHint(browser,id,file,"启动页",url,Equals(Field(session,"restore_on_startup"),5));
                }
            }catch(Exception){Note(browser+" "+id,"未完整读取 "+kind+"，请在浏览器中核对首页和启动设置。");}
        }
    }
    void PageHint(string browser,string id,string file,string label,string url,bool inactive){
        if(!BrowserAudit.WebAddress(url))return;
        string host=BrowserAudit.Host(url);
        if(!seen.Add(Path.GetDirectoryName(file)+"|"+label+"|"+host))return;
        bool home=label=="主页按钮";
        string page=browser=="Edge"?"edge://settings/startHomeNTP":home?"chrome://settings/appearance":"chrome://settings/onStartup";
        Add(new Row{Tags=Tag.Web|(BrowserAudit.Navigation(url)?Tag.Focus:0),Name=browser+"  ·  "+label+"  ·  "+host,
            Kind="浏览器偏好",BrowserCheck=true,BrowserProduct=browser,BrowserHost=host,BrowserPage=page,Tip="在浏览器中改",
            Place=file,Why=id+" 保存了这个"+label+"网址。"+(inactive?"另有使用新标签页的设置，网址可能未生效。":"实际打开的页面还取决于浏览器设置和策略。"),
            Detail="请在对应用户配置的地址栏粘贴 "+page+"，"+(home?"检查「主页按钮」，选择新标签页或改回自己的网址。":"检查「启动时」，仅移除不需要的网址。")+"完成后回到清屿复查。"});
    }
    static string OverrideSummary(Dictionary<string,object> manifest){
        var flags=new List<string>();
        var urls=Field(manifest,"chrome_url_overrides") as Dictionary<string,object>;
        var settings=Field(manifest,"chrome_settings_overrides") as Dictionary<string,object>;
        if(Field(urls,"newtab") is string)flags.Add("新标签页");
        if(Field(settings,"homepage") is string)flags.Add("主页");
        if(Field(settings,"startup_pages") is object[])flags.Add("启动页");
        if(Field(settings,"search_provider") is Dictionary<string,object>)flags.Add("搜索引擎");
        return String.Join("、",flags);
    }
    static Version ExtensionVersion(string folder){
        string value=Path.GetFileName(folder).Split('_')[0];Version v;
        return Version.TryParse(value.Contains(".")?value:value+".0",out v)?v:new Version(0,0);
    }
    // Re-read web control points, not cache contents or an entire disk.
    public List<Row> RefreshBrowser(List<Row> source,IEnumerable<string> repairedLinks){
        ReadPolicies(true);
        foreach(var sub in new[]{@"Google\Chrome\User Data",@"Microsoft\Edge\User Data"}){
            string dir=Path.Combine(Sys.Local,sub);
            if(!Directory.Exists(dir)||!Sys.Safe(dir))continue;
            string label=sub.StartsWith("Google")?"Chrome":"Edge";
            foreach(string profile in Directory.EnumerateDirectories(dir)){
                Check();
                string id=Path.GetFileName(profile);
                if(!Rules.Profile(id,false)||!Sys.Safe(profile))continue;
                ProfilePages(profile,label,id);
                string ext=Path.Combine(profile,"Extensions");
                if(Directory.Exists(ext)&&Sys.Safe(ext))Extensions(ext,label,id);
            }
        }
        var paths=new HashSet<string>(repairedLinks,Sys.Eq);
        foreach(var r in source){
            if(r.Kind=="浏览器快捷方式")paths.Add(r.Place);
            if(r.Links==null)continue;
            foreach(var line in r.Links){
                int at=line.IndexOf("  →  ",StringComparison.Ordinal);
                if(at>0&&Shortcut.BrowserName(line.Substring(at+5))!="")paths.Add(line.Substring(0,at));
            }
        }
        foreach(string file in paths){
            Check();CheckBrowserLink(file,Shortcut.Read(file));
        }
        var prior=source.Where(x=>x.CanRepair&&x.Pick).ToList();
        foreach(var r in rows.Where(x=>x.CanRepair))
            r.Pick=prior.Any(old=>Sys.Eq.Equals(old.Place,r.Place)&&old.Hash==r.Hash);
        return rows.Concat(source.Where(x=>!x.PolicyRow&&x.BrowserProduct=="")).ToList();
    }
    public int BrowserWarnings {get{return noteCount;}}
}
}
