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
        foreach(string root in new[]{@"Software\Policies\Google\Chrome",@"Software\Policies\Microsoft\Edge"}){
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
        return uri.IdnHost.TrimEnd('.').ToLowerInvariant();
    }
    public static bool Navigation(string v){
        string host=Host(v);
        return new[]{"2345.com","2345.cn","hao123.com"}.Any(domain=>host==domain||host.EndsWith("."+domain,StringComparison.OrdinalIgnoreCase));
    }
    [DllImport("netapi32.dll",CharSet=CharSet.Unicode)]static extern int NetGetJoinInformation(string server,out IntPtr name,out int join);
    [DllImport("netapi32.dll")]static extern int NetApiBufferFree(IntPtr p);
    [DllImport("mdmregistration.dll",CharSet=CharSet.Unicode)]static extern int IsDeviceRegisteredWithManagement(out int registered,uint length,IntPtr upn);
    public static bool Unmanaged(){
        IntPtr n=IntPtr.Zero;
        try{
            int join,managed;
            if(NetGetJoinInformation(null,out n,out join)!=0||join!=2)return false;
            if(IsDeviceRegisteredWithManagement(out managed,0,IntPtr.Zero)!=0||managed!=0)return false;
            foreach(bool m in new[]{true,false})using(var root=new RegSpot(m,false,"").Hive()){
                using(var key=root.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo"))if(key!=null&&key.SubKeyCount>0)return false;
                using(var key=root.OpenSubKey(@"Software\Policies\Google\Chrome"))if(key!=null&&Sys.Read(key,"CloudManagementEnrollmentToken")!="")return false;
                using(var key=root.OpenSubKey(@"Software\Microsoft\Enrollments"))if(key!=null)foreach(string sub in key.GetSubKeyNames()){
                    using(var enrollment=key.OpenSubKey(sub))if(enrollment!=null&&Sys.Read(enrollment,"DiscoveryServiceFullURL")!="")return false;
                }
            }
            return true;
        }catch{return false;}finally{if(n!=IntPtr.Zero)NetApiBufferFree(n);}
    }
    public static void Validate(RegSpot r){
        if(!Rules.BrowserValue(r)||!Unmanaged())throw new IOException("检测到组织管理线索或无法确认管理状态，仅供查看。");
        using(var h=r.Hive())using(var key=h.OpenSubKey(r.Key)){
            if(key==null||key.GetValueKind(r.Value)!=RegistryValueKind.String||!Navigation(Sys.Read(key,r.Value)))throw new IOException("策略已改变或不属于限定导航地址。");
        }
    }
}
partial class Scanner {
    bool InspectPolicy(RegSpot r,string browser,string sub,string key,string value,string host,string brand){
        if(!Rules.BrowserValue(r))return false;
        string type=sub!=""?"启动页":Sys.Eq.Equals(key,"HomepageLocation")?"主页按钮":"新标签页";
        bool suspect=BrowserAudit.Navigation(value);
        var row=new Row{Tags=Tag.Web|Tag.Reg|Tag.Focus,Name=browser.Split('\\').Last()+"  ·  "+type+(host==""?"":"  ·  "+host),
            Place=r.Label,Kind="浏览器策略",BrowserCheck=true,Brand=brand,Tip=suspect?"核对导航页":"策略控制",
            Why=type=="主页按钮"?"此策略指定点击主页按钮时打开的页面。若启动时跳转，请同时检查启动页、扩展和快捷方式。":
                "此策略指定"+type+"的地址，可能来自系统管理配置或本机软件。",
            Detail="可在 "+(browser.Contains("Chrome")?"chrome://policy":"edge://policy")+" 核对来源和生效状态。"};
        if(suspect){
            row.Detail+="  仅限自行管理的个人电脑。移除前先备份单个网址，不改其他策略。";
            Offer(row,r);
            if(row.Reg==null&&row.Tip!="需管理员")row.Tip="需核对来源";
        }
        Add(row);return true;
    }
    void CheckBrowserLink(string file,string exe){
        string app=Path.GetFileName(exe);
        if(!Sys.Eq.Equals(app,"chrome.exe")&&!Sys.Eq.Equals(app,"msedge.exe"))return;
        foreach(Match m in Regex.Matches(Shortcut.Arguments(file),@"https?://[^\s""<>]+",RegexOptions.IgnoreCase)){
            if(!BrowserAudit.Navigation(m.Value))continue;
            Add(new Row{Tags=Tag.Web|Tag.Focus,Kind="浏览器快捷方式",BrowserCheck=true,Name=Path.GetFileNameWithoutExtension(file)+"  ·  "+BrowserAudit.Host(m.Value),
                Place=file,Folder=Path.GetDirectoryName(file),Tip="附带网址",Why="快捷方式带有导航网址，可能在启动时打开。请核实是否为自建网页快捷方式。",Detail="可从原始安装目录重新建立不带网址的浏览器快捷方式。未启动目标或保存参数。"});
            break;
        }
    }
    void ProfilePages(string profile,string browser,string id){
        string file=Path.Combine(profile,"Preferences");
        if(!File.Exists(file)||!Sys.Safe(file))return;
        try{
            if(new FileInfo(file).Length>8388608){Note(browser+" "+id,"配置文件过大，未读取启动页。");return;}
            var obj=new JavaScriptSerializer{MaxJsonLength=8388608,RecursionLimit=90}.DeserializeObject(File.ReadAllText(file)) as Dictionary<string,object>;
            if(obj==null)return;
            object val;
            if(obj.TryGetValue("homepage",out val))PageHint(browser,id,file,"主页按钮",val as string);
            if(!obj.TryGetValue("session",out val))return;
            var session=val as Dictionary<string,object>;
            if(session!=null&&session.TryGetValue("startup_urls",out val)&&val is object[])
                foreach(string url in ((object[])val).OfType<string>().Take(64))PageHint(browser,id,file,"启动页",url);
        }catch(Exception){Note(browser+" "+id,"读取主页或启动页配置失败。");}
    }
    void PageHint(string browser,string id,string file,string label,string url){
        if(!BrowserAudit.Navigation(url)||!seen.Add(file+label+BrowserAudit.Host(url)))return;
        Add(new Row{Tags=Tag.Web|Tag.Focus,Name=browser+"  ·  "+id+"  ·  "+BrowserAudit.Host(url),Kind="浏览器偏好",BrowserCheck=true,Tip=label,
            Place=file,Why=label+"配置中保存了此导航网址，是否生效取决于当前设置和策略。",Detail="请在浏览器的设置中检查「启动时」和「外观」。不会改写个人配置文件。"});
    }
}
}
