using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;

namespace QingLi {
static partial class Rules {
    public const string CV=@"Software\Microsoft\Windows\CurrentVersion\", AP=CV+@"App Paths\", Un=CV+"Uninstall";
    public static readonly string[] Vendors=("360|360safe|360se|360se6|360chrome|360chromeX|360browser|360zip|360sd|360TotalSecurity|360Security|360MobileMgr|360Desktop|360DrvMgr|360SoftMgr|360Guard|360SafeBox|360BrowserX|360Game|360WallPaper|Qihoo|Qihoo360|Qihu360|2345|2345Soft|2345Explorer|2345Browser|2345Pic|2345Safe|HaoZip|SogouExplorer|SogouBrowser|Liebao|LiebaoBrowser|CheetahBrowser|BaiduBrowser|BaiduSpark|UCBrowser|QQBrowser|Maxthon|KuaiZip|115Browser|115Chrome|TheWorldBrowser|JuziBrowser|Quark|QuarkBrowser|QuarkPC").Split('|');
    public static readonly string[] Nested={@"Tencent\QQBrowser",@"Sogou\Explorer",@"Baidu\Browser",@"UCWeb\UCBrowser"};
    public static readonly string[] Paths=Vendors.Concat(Nested).ToArray();
    public const string Classes=@"Software\Classes\", Clients=@"Software\Clients\StartMenuInternet\";
    static readonly Regex ProgId=new Regex(@"^(?:360(?:safe|se|chrome|zip|browser|sd|total)|2345(?:explorer|browser|pic|soft|hao|image|safe)|quark|qqbrowser|sogou(?:explorer|browser)|liebao|cheetahbrowser|baidu(?:browser|spark)|ucbrowser|maxthon|115browser|115chrome|haozip|kuaizip|juzibrowser|theworldbrowser)[a-z0-9._+-]{0,120}$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public static bool Association(RegSpot r){
        if(r==null || r.Value!=null || r.Key==null)return false;
        foreach(string prefix in new[]{Classes,Clients}){
            if(!r.Key.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))continue;
            string n=r.Key.Substring(prefix.Length);
            return n.Length>0 && n.IndexOf('\\')<0 && Sys.ValidName(n) && !n.Contains("..") && ProgId.IsMatch(n);
        }
        return false;
    }
    public static bool IsVendor(RegSpot r){
        return r!=null && r.Value==null && Paths.Any(p=>Sys.Eq.Equals(r.Key,@"Software\"+p));
    }
    public static bool AllowSpot(RegSpot r){
        if(r.Key==null || r.Key.Length>512) return false;
        if(BrowserValue(r))return true;
        if(r.Value!=null) return r.Value.Length>0 && r.Value.Length<=256 && Sys.Plain(r.Value)==r.Value && Sys.Eq.Equals(r.Key,CV+"Run");
        return IsVendor(r) || Association(r) || (r.Key.StartsWith(AP,StringComparison.OrdinalIgnoreCase) &&
            Sys.ValidName(r.Key.Substring(AP.Length)) && r.Key.EndsWith(".exe",StringComparison.OrdinalIgnoreCase));
    }
    public static string Brand(string sub) {
        if(Sys.Eq.Equals(sub,"TheWorldBrowser"))return "世界之窗";
        return Sys.Cat(sub);
    }
    public static IEnumerable<Root> Residues(){
        foreach(string dir in new[]{Sys.Local,Sys.Roam,Sys.Common,Sys.PF,Sys.PF86,Path.Combine(Sys.Local,"Programs")}.Distinct(Sys.Eq)){
            bool machine=dir==Sys.PF||dir==Sys.PF86||dir==Sys.Common;
            foreach(string sub in Paths){
                string b=Brand(sub);
                if(dir!="" && b!="")yield return new Root(Path.Combine(dir,sub),sub,Mode.Leftover,machine,b);
            }
        }
    }
    public static IEnumerable<Root> Standard(){
        yield return new Root(Path.Combine(Sys.Local,"Temp"),"个人临时文件",Mode.Temp);
        yield return new Root(Path.Combine(Sys.Win,"Temp"),"Windows 临时文件",Mode.Temp,true);
        yield return new Root(Path.Combine(Sys.Local,"CrashDumps"),"应用崩溃转储",Mode.Crash);
        foreach(string sub in new[]{"D3DSCache",@"NVIDIA\DXCache",@"NVIDIA\GLCache",@"AMD\DxCache",@"AMD\GLCache"})
            yield return new Root(Path.Combine(Sys.Local,sub),sub.Replace("\\"," ")+" 缓存",Mode.Cache);
    }
    public static readonly string[] CacheDirs={"Cache","Code Cache","GPUCache","DawnCache","ShaderCache","GrShaderCache","GraphiteDawnCache","cache2"};
    public static readonly string[] BrowPaths=(@"Google\Chrome\User Data|Microsoft\Edge\User Data|BraveSoftware\Brave-Browser\User Data|Vivaldi\User Data|360se6\User Data|360se\User Data|360Chrome\Chrome\User Data|360Chrome\User Data|360ChromeX\Chrome\User Data|360ChromeX\User Data|360\360se6\User Data|360\360Chrome\Chrome\User Data|360\360ChromeX\Chrome\User Data|2345Explorer\User Data|2345Soft\2345Explorer\User Data|Tencent\QQBrowser\User Data|QQBrowser\User Data|Liebao\User Data|UCBrowser\User Data|Baidu\Browser\User Data|SogouExplorer\Webkit|SogouExplorer\User Data|115Browser\User Data|Quark\User Data|QuarkBrowser\User Data|Quark\Quark Browser\User Data|Mozilla\Firefox\Profiles").Split('|');
    public static bool Profile(string p,bool firefox){
        return Sys.ValidName(p) && (firefox?Regex.IsMatch(p,@"^[a-z0-9]{8}\.[^\\]+$",RegexOptions.IgnoreCase):Regex.IsMatch(p,@"^(Default|Profile \d+|Guest Profile)$",RegexOptions.IgnoreCase));
    }
    public static bool AllowRoot(Root r){
        if(r==null || !Sys.Fixed(r.Path))return false;
        if(r.Mode==Mode.Link)return LinkRules.AllowedParent(r.Path,r.Machine);
        if(Standard().Concat(Residues()).Any(a=>a.Machine==r.Machine && a.Mode==r.Mode && Sys.Eq.Equals(a.Path,r.Path)))return true;
        if(r.Mode!=Mode.Cache||r.Machine)return false;
        foreach(var sub in BrowPaths){
            string dir=Path.Combine(Sys.Local,sub);
            if(!Sys.Inside(r.Path,dir))continue;
            string[] parts=r.Path.Substring(dir.Length+1).Split('\\');
            if(parts.Length==2 && Profile(parts[0],sub.StartsWith("Mozilla")) && CacheDirs.Contains(parts[1],Sys.Eq))return true;
        }
        return false;
    }
    static readonly HashSet<string> VendorExt=new HashSet<string>(".log .tmp .temp .cache .dmp .etl .exe .dll .pdb .mui .pak .ico .bin .ini .config .cfg .manifest .qm .lng .lang .rcc .dat .res .idx .old .ver .lib .rdb .cab .ocx .ax .skin .xml .json".Split(' '),Sys.Eq);
    static readonly HashSet<string> TempExt=new HashSet<string>(".log .tmp .temp .cache .dmp .etl .hdmp .mdmp".Split(' '),Sys.Eq);
    static readonly Regex Protected=new Regex(@"(^|\\)(user[ _-]?data|default|profile[^\\]*|bookmarks?[^\\]*|favorites|downloads?|my documents|desktop|documents|pictures|videos|photos|music|extensions?|sessions?|cookies|login data|passwords?|web data|local storage|indexeddb|history|sync data|backups?|backup[^\\]*|recover[^\\]*|quarant[^\\]*|sandbox|cloud[^\\]*|网盘|保险箱|safe[ _-]?box|profiles?|用户数据|vault|隔离区|恢复区|云盘|收藏夹|下载|桌面|文档|备份)(\\|$)",RegexOptions.IgnoreCase);
    public static bool ProtectedPath(string rel){return Protected.IsMatch(rel);}
    public static bool AllowFile(Mode mode,string rel,bool existingBackup=false){
        if(mode==Mode.Link)return Sys.ValidName(rel)&&Sys.Plain(rel)==rel&&rel.Length>4&&rel.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase);
        if(String.IsNullOrEmpty(rel)||rel.Length>245|| !rel.Split('\\').All(Sys.ValidName) || ProtectedPath(rel))return false;
        // Previously isolated files must remain recoverable even when scan exclusions are tightened.
        if(!existingBackup && mode==Mode.Leftover && Regex.IsMatch(rel,"下载|云盘|网盘|同步盘|保险箱|quarkclouddrive",RegexOptions.IgnoreCase))return false;
        string ext=Path.GetExtension(rel);
        if(mode==Mode.Cache)return !Regex.IsMatch(ext,@"^\.(docx?|xlsx?|pptx?|pdf|txt|zip|rar|7z|sqlite|db|exe|dll|msi|lnk|html?|bat|ps1|cmd|jpg|png|mp4|mp3|csv|bak)$",RegexOptions.IgnoreCase);
        if(mode==Mode.Temp)return TempExt.Contains(ext);
        if(mode==Mode.Crash)return Sys.Eq.Equals(ext,".dmp");
        return mode==Mode.Leftover && VendorExt.Contains(ext) && !Regex.IsMatch(rel,"bookmark|password|history|cookie|收藏|账号|密码|书签|userprofile|userprefs|userconfig|account|passport|userdb|wallet",RegexOptions.IgnoreCase);
    }
    public static DateTime Before(Mode m){return DateTime.UtcNow.AddDays(m==Mode.Crash?-30:m==Mode.Temp?-7:m==Mode.Cache?-1:0);}
}
// Rename or delete only the specific, exclusively opened file that passed the checks.
static class MoveFile {
    [StructLayout(LayoutKind.Sequential)]
    struct Info { public uint Attr;public longPad Created, Access,Write;public uint Volume,Hi,Lo,Links,IndexHi,IndexLo; }
    [StructLayout(LayoutKind.Sequential)] struct longPad {public uint Lo,Hi;}
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr sec,uint create,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetFileInformationByHandle(SafeFileHandle file,out Info info);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern uint GetFinalPathNameByHandle(SafeFileHandle h,StringBuilder s,uint len,uint flags);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetFileInformationByHandle(SafeFileHandle h,int cls,IntPtr info,uint size);
    public static void ChangeFolder(string src,string dst){
        if(!Sys.Safe(src)||src.Length>=248)throw new IOException("目录位置已变化或包含链接");
        if(dst!=null && (!Sys.Safe(Path.GetDirectoryName(dst))||dst.Length>=248||!Sys.Eq.Equals(Path.GetPathRoot(src),Path.GetPathRoot(dst))||Directory.Exists(dst)||File.Exists(dst)))throw new IOException("同名项已存在、父目录不可用或分区不同。已保留原有数据。");
        using(var h=CreateFile(src,0x10080,0,IntPtr.Zero,3,0x02200000,IntPtr.Zero)){
            if(h.IsInvalid)throw new Win32Exception();
            Info info;if(!GetFileInformationByHandle(h,out info))throw new Win32Exception();
            if((info.Attr & (uint)FileAttributes.Directory)==0 || (info.Attr & (uint)(FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.ReadOnly|FileAttributes.Offline))!=0)throw new IOException("不是可核对的普通目录");
            CheckPath(h,src);
            // A disposition request on a directory can only succeed if it is empty.
            RenameOrDelete(h,dst);
        }
    }
    // The handle is kept exclusive from validation through the final read-back.
    // Updating its bytes in place preserves the original ACL, streams and file identity.
    public static FileStream OpenShortcut(string src){
        if(!Sys.Safe(src)||!src.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))
            throw new IOException("快捷方式路径异常。");
        var h=CreateFile(src,0xC0000000,0,IntPtr.Zero,3,0x80200000,IntPtr.Zero);
        try{
            if(h.IsInvalid)throw new Win32Exception();
            Info i;
            if(!GetFileInformationByHandle(h,out i))throw new Win32Exception();
            if(i.Links!=1||i.Hi!=0||i.Lo<76||i.Lo>1048576||
                (i.Attr&(uint)(FileAttributes.ReparsePoint|FileAttributes.ReadOnly|FileAttributes.System|FileAttributes.Offline|FileAttributes.Directory))!=0)
                throw new IOException("快捷方式含链接、受保护或大小异常。");
            CheckPath(h,src);
            return new FileStream(h,FileAccess.ReadWrite);
        }catch{h.Dispose();throw;}
    }
    public static void VerifyLeaf(string src){
        using(var h=CreateFile(src,0x80,7,IntPtr.Zero,3,0x00200000,IntPtr.Zero)){
            if(h.IsInvalid)throw new Win32Exception();
            Info i;if(!GetFileInformationByHandle(h,out i))throw new Win32Exception();
            if(i.Links!=1||(i.Attr&(uint)(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)throw new IOException("文件含链接");
            CheckPath(h,src);
        }
    }
    public static void Change(string src,string dst,Piece p){
        if(!Sys.Safe(src))throw new IOException("路径缺失、无权访问或包含链接");
        if(dst!=null && (!Sys.Safe(Path.GetDirectoryName(dst)) || !Sys.Eq.Equals(Path.GetPathRoot(src),Path.GetPathRoot(dst)) || dst.Length>=248))throw new IOException("目标目录不安全、过长或跨卷");
        using(var h=CreateFile(src,0x10080,0,IntPtr.Zero,3,0x00200000,IntPtr.Zero)){
            if(h.IsInvalid)throw new Win32Exception();
            Info i;if(!GetFileInformationByHandle(h,out i))throw new Win32Exception();
            if(i.Links!=1 || (i.Attr & (uint)(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.System|FileAttributes.ReadOnly|FileAttributes.Offline))!=0 ||
               (((long)i.Hi<<32)|i.Lo)!=p.Length || (((long)i.Write.Hi<<32)|i.Write.Lo)!=p.Time)throw new IOException("文件已变化、受保护或有硬链接");
            CheckPath(h,src);
            RenameOrDelete(h,dst);
        }
    }
    static void CheckPath(SafeFileHandle h,string src){
            var path=new StringBuilder(1024);
            if(GetFinalPathNameByHandle(h,path,1024,0)==0 || !Sys.Eq.Equals(path.ToString(),@"\\?\"+src))throw new IOException("文件实际位置已变化");
    }
    static void RenameOrDelete(SafeFileHandle h,string dst){
            byte[] name=dst==null?new byte[0]:Encoding.Unicode.GetBytes(dst);
            int len=dst==null?4:24+name.Length;
            IntPtr mem=Marshal.AllocHGlobal(len);
            try{
                Marshal.Copy(new byte[len],0,mem,len);
                if(dst==null)Marshal.WriteInt32(mem,1);
                else {Marshal.WriteInt32(mem,16,name.Length);Marshal.Copy(name,0,IntPtr.Add(mem,20),name.Length);}
                if(!SetFileInformationByHandle(h,dst==null?4:3,mem,(uint)len))throw new Win32Exception();
            }finally{Marshal.FreeHGlobal(mem);}
    }
}
}
