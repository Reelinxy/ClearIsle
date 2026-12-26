using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Security.Principal;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Windows.Forms;

namespace QingLi {
[Flags] enum Tag { None=0, Focus=1, Junk=2, Reg=4, App=8, Hidden=16, Back=32, Web=64, Notes=128, Vault=256, All=511 }
enum Op { Info, Files, Key, Value, Stored, BrowserLink }
enum Mode { Temp, Crash, Cache, Leftover, Folder, Link }

class Row {
    public Row Copy(){return (Row)MemberwiseClone();}
    public string Name="", Kind="", Place="", Why="", Tip="", Brand="", Detail="", Stamp="";
    public Tag Tags;
    public Op Op;
    public Root Area;
    public List<Piece> Parts;
    public List<string> Subdirs;
    public string LinkTarget="",MutedId="";
    // Structured evidence for the read-only relationship view. Never used to authorize cleanup.
    public string[] Targets;
    public string EvidenceSource="";
    public bool Broken {get{return Area!=null&&Area.Mode==Mode.Link;}}
    public bool Locked {get{return !Can&&(Op!=Op.Info&&SystemWide||Tip=="需管理员");}}
    public bool Whole {get{return Area!=null&&Area.Mode==Mode.Folder;}}
    public string Hash;
    public RegSpot Reg;
    // A displayed location does not by itself grant permission to modify it.
    public RegSpot RegistrySource;
    public RegSpot LocationSpot {get{return RegistrySource??Reg??(Backup==null?null:Backup.Reg);}}
    public bool PolicyRow {get{return BrowserCheck&&RegistrySource!=null;}}
    public bool CanRepair {get{return Can&&(Op==Op.BrowserLink||PolicyRow&&Op==Op.Value&&Rules.BrowserValue(Reg));}}
    public string BrowserPage="",BrowserHost="",BrowserProduct="";
    public bool LinkRepair {get{return Op==Op.BrowserLink||Backup!=null&&Backup.LinkFile!="";}}
    public long Bytes;
    public bool Pick=false, SystemWide, Missing;
    public Bundle Backup;
    public Removal Remove;
    public string RemovalStatus="";
    public bool PendingRemoval {get{return Remove!=null&&RemovalStatus!="";}}
    public string Folder="", ProgramFile="";
    public bool Unregistered, Registered, Restricted, BrowserCheck;
    public List<string> Links;
    public string Extra {
        get {return (ProgramFile==""||ProgramFile==Place?"":"\r\n程序　"+ProgramFile)+
             (Remove==null?"":"\r\n卸载　"+Remove.Exe+(Remove.Msi?"  "+Remove.Product:""))+
             (Links==null?"":"\r\n快捷方式　"+String.Join("\r\n　　　　　",Links));}
    }
    public bool Can { get { return Op!=Op.Info && (!SystemWide || Sys.Admin); } }
    public string Action { get {
        if (Remove!=null)return "卸载…";
        if (Op!=Op.Info && !Can) return "需管理员";
        if (Op==Op.BrowserLink)return "可修复快捷方式";
        if (BrowserCheck&&Op==Op.Value)return "可备份移除";
        if (Broken) return "失效快捷方式";
        if (Whole) return "可隔离目录";
        if (Op==Op.Files) return Area.Mode==Mode.Leftover ? "核对后隔离" : "可隔离";
        if (Op==Op.Key || Op==Op.Value) return Missing?"失效可移除":"备份后移除";
        if (Op==Op.Stored) return "已备份";
        return Tip=="" ? "仅查看" : Tip;
    } }
    public string Description {
        get { return Name + "  ·  " + Kind + (Brand==""?"":"  ·  "+Brand) + "\r\n" + Why + "\r\n" + Place +
             Extra + (Detail==""?"":"\r\n"+Detail) + (Op!=Op.Info && !Can ? "\r\n需使用同一个账户以管理员身份运行。":""); }
    }
    public string SearchText { get { return Name+" "+Kind+" "+Brand+" "+Place+" "+Why+" "+Detail+" "+Action+" "+Extra+" "+RemovalStatus+(PendingRemoval?" 待复查":"")+(Unregistered?" 未登记":"")+(Missing?" 路径失效":""); } }
    public string Size { get {return Op==Op.Files || Bytes>0 ? Sys.Size(Bytes) : "—";} }
}
class Piece {
    public string Path;
    public long Length, Time;
    public Piece(string path,long length,long time){Path=path;Length=length;Time=time;}
}
class Root {
    public string Path, Name, Brand, Browser;
    public Mode Mode;
    public bool Machine;
    public Root(string p,string n,Mode m,bool machine=false,string brand="",string browser=""){
        Path=p; Name=n; Mode=m; Machine=machine; Brand=brand; Browser=browser;
    }
}
class RegSpot {
    public bool Machine, Wow;
    public string Key, Value;
    public RegSpot(bool m,bool w,string key,string value=null){Machine=m; Wow=w; Key=key; Value=value;}
    public RegistryKey Hive(){return RegistryKey.OpenBaseKey(Machine?RegistryHive.LocalMachine:RegistryHive.CurrentUser,Wow? RegistryView.Registry32:RegistryView.Registry64);}
    public string EditorPath {get{
        // Only the redirected HKLM software branches scanned here need WOW6432Node.
        string actual=Key;
        if(Machine&&Wow&&Key.StartsWith(@"Software\",StringComparison.OrdinalIgnoreCase)
           &&!new[]{@"Software\Policies\",Rules.Classes,Rules.AP,@"Software\Clients\",@"Software\Microsoft\Windows\CurrentVersion\Policies\"}
             .Any(prefix=>Key.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)))
            actual=@"Software\WOW6432Node\"+Key.Substring(9);
        return (Machine?@"HKEY_LOCAL_MACHINE\":@"HKEY_CURRENT_USER\")+actual;
    }}
    public string Label {get{return EditorPath+(Value==null?"":"  →  "+Sys.Plain(Value));}}
}
static class Sys {
    public static readonly StringComparer Eq=StringComparer.OrdinalIgnoreCase;
    public static readonly bool Admin=new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    public static readonly string Local=Env(Environment.SpecialFolder.LocalApplicationData), Roam=Env(Environment.SpecialFolder.ApplicationData),
        Common=Env(Environment.SpecialFolder.CommonApplicationData), Win=Env(Environment.SpecialFolder.Windows),
        PF=Env(Environment.SpecialFolder.ProgramFiles), PF86=Env(Environment.SpecialFolder.ProgramFilesX86);
    public static string Env(Environment.SpecialFolder folder){return Environment.GetFolderPath(folder,Environment.SpecialFolderOption.DoNotVerify);}
    public static string Size(long b){
        string[] u={"B","KB","MB","GB","TB"}; double x=b;int i=0;while(x>=1024 && i<4){i++;x/=1024;}
        return x.ToString(i==0?"0":"0.#")+" "+u[i];
    }
    public static string Plain(string s){return Regex.Replace(s??"", @"[\x00-\x1f\u007f\u200e\u200f\u202a-\u202e\u2066-\u2069]", " ").Trim();}
    public static bool Inside(string p,string dir){return !String.IsNullOrEmpty(dir) && p.StartsWith(dir.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);}
    public static bool Fixed(string path){
        try{return path!=null && Regex.IsMatch(path,@"^[A-Za-z]:\\") && path.IndexOf(':',2)<0 && new DriveInfo(path.Substring(0,3)).DriveType==DriveType.Fixed && Directory.Exists(path.Substring(0,3)) && Eq.Equals(Path.GetFullPath(path),path);}
        catch{return false;}
    }
    public static bool Safe(string path,bool allowMissing=false) {
        if(!Fixed(path)) return false;
        if(path.Length==3)return true;
        string p=path.Substring(0,3);
        foreach(string part in path.Substring(3).Split('\\')){
            if(!ValidName(part)) return false;
            p=Path.Combine(p,part);
            try { if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0) return false; }
            catch(FileNotFoundException){if(!allowMissing)return false;}
            catch(DirectoryNotFoundException){if(!allowMissing)return false;}
            catch{return false;}
        }
        return true;
    }
    public static bool ValidName(string name){return !String.IsNullOrWhiteSpace(name) && name.TrimEnd(' ','.')==name && name.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !Regex.IsMatch(name,@"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)",RegexOptions.IgnoreCase);}
    public static bool MissingExe(string p){
        if(String.IsNullOrEmpty(p) || !p.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || !Fixed(p) || Inside(p,Win) || !Safe(p,true)) return false;
        try{File.GetAttributes(p);return false;}
        catch(FileNotFoundException){return true;}
        catch(DirectoryNotFoundException){return true;}
        catch{return false;}
    }
    public static string Exe(string command) {
        string s=Environment.ExpandEnvironmentVariables((command??"").Trim());
        var m=Regex.Match(s,"^(?:\"([a-z]:\\\\[^\"]+?\\.exe)\"|([a-z]:\\\\[^\"<>|?*]+?\\.exe))(?=\\s|$)",RegexOptions.IgnoreCase);
        return m.Success?(m.Groups[1].Value+m.Groups[2].Value):"";
    }
    public static string Read(RegistryKey k,string key){
        return Plain(Convert.ToString(k.GetValue(key,"",RegistryValueOptions.DoNotExpandEnvironmentNames)));
    }
    public static string Cat(string s){
        foreach(var p in Brands) if(p.Value.IsMatch(s??""))return p.Key;
        return "";
    }
    static KeyValuePair<string,Regex> Rule(string brand,string re){return new KeyValuePair<string,Regex>(brand,new Regex(re,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.Compiled));}
    static readonly KeyValuePair<string,Regex>[] Brands={
        Rule("360 / 奇虎",@"奇虎|qihoo|qihu360|(?<![a-z0-9])360\s*(?:safe|sd\b|rp\b|tray|se(?:curity|[0-9a-z]*\b|\d)|drv|chrome|zip|anti|browser|game|desktop|wallpaper|total|doctor|leak|speed|cloud|compass|extreme|news|mobile|soft|guard|wps|net|box|skydrv|bdoctor|web|wd\b|shellex|驱动|安全|极速|浏览器|杀毒|压缩|卫士|手机|画报|壁纸|看图|快剪辑|软件|桌面|搜索|助手|导航|清理|游戏|快压|随身|云盘|小助手)|(?:^|\\)360(?:\\|$)|zhudongfangyu|qhsafetray|qhsafemain|qhactivedefense|qhsrv|qhwatchdog|qhtm|qhprotected|qhdefense|360\.cn(?:/|$)|(?:^|\\)360(?:box|safe|chrome|se|tray|zip|sd)"),
        Rule("2345",@"(?<![\d.])2345(?!\d|\.\d)|二三四五|王牌浏览器|好压|haozip|看图王"),
        Rule("搜狗浏览器",@"搜狗(?:高速|安全|极速)?浏览器|sogou(?:explorer|browser)|sogou\\(?:explorer|browser)"),
        Rule("猎豹浏览器",@"猎豹(?:安全|极速)?浏览器|liebao|cheetahbrowser"),
        Rule("QQ 浏览器",@"QQ浏览器|QQBrowser|QQ\s+Browser"),
        Rule("百度浏览器",@"百度(?:高速|极速)?浏览器|baidubrowser|baiduspark|baidu\\browser"),
        Rule("UC 浏览器",@"UC浏览器|UCBrowser|UCWeb\\|UC\s+Browser"),
        Rule("傲游浏览器",@"傲游|遨游浏览器|maxthon"),
        Rule("115 浏览器",@"115浏览器|115browser|115chrome"),
        Rule("世界之窗",@"世界之窗|theworldbrowser|theworld\\"),
        Rule("桔子浏览器",@"桔子浏览器|juzibrowser"),
        Rule("夸克浏览器",@"夸克(?:网盘|浏览器)?|quark(?:pc|browser|cloud|html|url|pdf|update|drive)|(?:^|[\\\s])quark(?:$|\\|\s|\.exe|\.)"),
        Rule("其他浏览器",@"红芯浏览器|星愿浏览器|twinkstar|极速浏览器|安全浏览器|万能浏览器|瑞星安全浏览器|华为浏览器|hao123browser|金山猎豹|豆包浏览器|小白浏览器|寰宇浏览器|糖果浏览器|悟空浏览器|hao123|毒霸导航|上网导航"),
        Rule("快压 / 解压工具",@"快压|kuaizip|快解压|小黑压缩|迅捷压缩|极光压缩|万能压缩|金舟压缩|云压缩|风云压缩|金山压缩|小马压缩"),
        Rule("金山 / 猎豹",@"金山毒霸|金山卫士|毒霸|duba|kingsoft antivirus|kingsoft\\(?:kingsoft antivirus|kismain)|猎豹清理"),
        Rule("其他常见附带软件",@"鲁大师|ludashi|小黑记事本|小鸟壁纸|小智桌面|小鱼便签|驱动精灵|驱动人生|驱动总裁|万能驱动|驱动大师|迷你看图|快看图|桌面助手|护眼宝|快资讯|今日热点|热点资讯|头条资讯|搜狗壁纸|萝卜家园|软件管家|极速看图|桔梗导航|腾讯电脑管家|电脑管家|pcmanager\\|softmanager|壁纸助手|锁屏画报|万能看图|万能pdf|光速搜索|闪电搜索|百度卫士|百度杀毒|百度助手|迅雷影音|广告弹窗|流氓软件")
    };
}
}
