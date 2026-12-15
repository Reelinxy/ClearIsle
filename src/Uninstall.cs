using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.Security.AccessControl;
using System.Security.Principal;

namespace QingLi {
// A removal plan contains only a local binary and a small set of interactive arguments.
// Never pass raw uninstall strings, shortcut arguments or shell scripts to Windows.
class Removal {
    public string Exe="", Args="", Product="", Origin="", App="", Digest="", Signer="", AppFile="";
    public RegSpot Source;
    string display="";
    public bool Verified;
    public bool Msi {get{return Product!="";}}
    static readonly Regex UnName=new Regex(@"^(?:unins(?:t(?:all(?:er)?)?)?(?:[0-9]{1,4}|32|64)?|unwise|360uninst|360uninstall|卸载)\.exe$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex AllowedArgs=new Regex(@"^(?:/uninstall|-uninstall|--uninstall|/remove|--remove|--system-level|--channel=(?:stable|beta|dev|canary)|--verbose-logging|--multi-install|--msedge|--chrome|--sxs|--user-level|--product=(?:chrome|browser)|/uninst|/maintenance)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public static bool LooksLike(string n){return UnName.IsMatch(n);}
    public static bool RealFile(string path){
        return !String.IsNullOrEmpty(path)&&path.Length<248 && path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)
            && Sys.Plain(path)==path && Sys.Fixed(path) && !Sys.Inside(path,Sys.Win) && File.Exists(path) && Sys.Safe(path);
    }
    public static bool GoodLocation(string path){
        if(!RealFile(path))return false;
        string dir=Path.GetDirectoryName(path);
        return dir.Length>3 && !new[]{Sys.PF,Sys.PF86,Sys.Local,Sys.Roam,Sys.Common,Sys.Env(Environment.SpecialFolder.DesktopDirectory),Sys.Env(Environment.SpecialFolder.UserProfile)}.Contains(dir,Sys.Eq)
           && !Regex.IsMatch(dir,@"\\(?:Temp|Downloads|Cache|下载|\$Recycle\.Bin|QingLi\.Recovery\.v1|WindowsApps|System Volume Information)(?:\\|$)",RegexOptions.IgnoreCase);
    }
    [DllImport("msi.dll",CharSet=CharSet.Unicode)]
    static extern uint MsiGetProductInfo(string code,string property,StringBuilder value,ref uint size);
    public static string MsiName(string id){
        var value=new StringBuilder(1024);uint n=1024;
        return MsiGetProductInfo(id,"ProductName",value,ref n)==0?Sys.Plain(value.ToString()):"";
    }
    public static string MsiId(string command,string sub,bool installer){
        Guid g;if(!Guid.TryParseExact(sub,"B",out g)||g==Guid.Empty)return "";
        string s=(command??"").Trim();
        if(s=="" && installer)return g.ToString("B").ToUpperInvariant();
        var m=Regex.Match(s,@"^(?:""?(?:[a-z]:\\Windows\\(?:System32|SysWOW64)\\)?msiexec(?:\.exe)?""?)\s+/[ix]\s*""?(\{[0-9a-f-]+\})""?(?:\s+/(?:q[nbrf]?|quiet|passive|norestart))*$",RegexOptions.IgnoreCase);
        Guid id;
        return m.Success&&Guid.TryParseExact(m.Groups[1].Value,"B",out id)&&id==g?g.ToString("B").ToUpperInvariant():"";
    }
    public static Removal Registered(RegSpot key,RegistryKey k,string name){
        if(Sys.Read(k,"NoRemove")=="1"||Sys.Read(k,"ParentKeyName")!="")return null;
        object raw=k.GetValue("UninstallString","",RegistryValueOptions.DoNotExpandEnvironmentNames);
        var cmd=raw as string;
        if(cmd==null || cmd.Trim()!=Sys.Plain(cmd) || cmd.Length>2048)return null;
        cmd=Environment.ExpandEnvironmentVariables(cmd.Trim());
        if(cmd!=Sys.Plain(cmd))return null;
        string id=MsiId(cmd,key.Key.Substring(key.Key.LastIndexOf('\\')+1),Sys.Read(k,"WindowsInstaller")=="1");
        if(id!=""){
            string msiName=MsiName(id);
            if(msiName=="")return null;
            return new Removal{Exe=Path.Combine(Environment.SystemDirectory,"msiexec.exe"),Product=id,Args="/x "+id+" /norestart",Origin="Windows Installer",Source=key,App=msiName,display=Sys.Read(k,"DisplayName")};
        }
        string p=Sys.Exe(cmd);
        if(!GoodLocation(p))return null;
        int start=p.Length+(cmd.StartsWith("\"")?2:0);
        string args=cmd.Substring(start).Trim();
        var flags=args.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
        if(flags.Any(f=>!AllowedArgs.IsMatch(f)))return null;
        string basename=Path.GetFileName(p);
        bool interactive=flags.Any(f=>Regex.IsMatch(f,@"^[-/]{1,2}(uninstall|remove|uninst)$",RegexOptions.IgnoreCase));
        if(!LooksLike(basename) && (!interactive||!Regex.IsMatch(basename,@"^(?:setup|installer|update|[a-z0-9._-]+setup|360safe|360se|360chrome|quark)\.exe$",RegexOptions.IgnoreCase)))return null;
        return new Removal{Exe=p,Args=String.Join(" ",flags),Source=key,App=name,Origin="软件卸载登记",display=Sys.Read(k,"DisplayName")};
    }
    public static Removal Beside(string target,string uninstall,string name){
        if(!GoodLocation(uninstall)||!LooksLike(Path.GetFileName(uninstall)))return null;
        if(target!=""&&(!RealFile(target)||!Sys.Eq.Equals(Path.GetDirectoryName(target),Path.GetDirectoryName(uninstall))))return null;
        return new Removal{Exe=uninstall,AppFile=target,App=name,Origin="程序目录内的卸载器"};
    }
    public void ConfirmBinding(){
        if(Source!=null){
            using(var hive=Source.Hive())using(var k=hive.OpenSubKey(Source.Key)){
                var current=k==null?null:Registered(Source,k,App);
                if(current==null||!Sys.Eq.Equals(current.Exe,Exe)||current.Args!=Args||current.Product!=Product||current.App!=App||current.display!=display)
                    throw new IOException("原卸载信息已变化，请重新扫描。");
            }
        } else if(Beside(AppFile,Exe,App)==null)throw new IOException("程序路径有变化，请重新扫描。");
    }
    static string Hash(Stream s){s.Position=0;using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","");}
    public bool MachineWizard {get;private set;}
    static bool SystemOwner(SecurityIdentifier id){
        return id!=null&&(id.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)||id.IsWellKnown(WellKnownSidType.LocalSystemSid)||
            id.Value=="S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");
    }
    static bool LockedDown(FileSystemSecurity acl){
        if(!SystemOwner(acl.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier))return false;
        var descriptor=new RawSecurityDescriptor(acl.GetSecurityDescriptorBinaryForm(),0);
        if(descriptor.DiscretionaryAcl==null)return false;
        const int modify=0x500D0156; // generic write/all, delete, owner/ACL, data, attributes, child creation/removal
        foreach(FileSystemAccessRule rule in acl.GetAccessRules(true,true,typeof(SecurityIdentifier))){
            if(rule.AccessControlType!=AccessControlType.Allow||(rule.PropagationFlags&PropagationFlags.InheritOnly)!=0)continue;
            if(((int)rule.FileSystemRights&modify)!=0&&!SystemOwner(rule.IdentityReference as SecurityIdentifier))return false;
        }
        return true;
    }
    // An unsigned candidate can request Windows consent only for the exact machine registration,
    // with no arguments, a protected installation folder and a second digest check before start.
    bool MachineBinding(){
        try{
            if(Source==null||!Source.Machine||Source.Value!=null||Args!=""||Msi||
                !Source.Key.StartsWith(Rules.Un+"\\",StringComparison.OrdinalIgnoreCase)||
                !LooksLike(Path.GetFileName(Exe))||!GoodLocation(Exe))return false;
            string root=new[]{Sys.PF,Sys.PF86}.FirstOrDefault(p=>Sys.Inside(Exe,p));
            if(root==null||!LockedDown(File.GetAccessControl(Exe)))return false;
            string dir=Path.GetDirectoryName(Exe);
            using(var h=Source.Hive())using(var key=h.OpenSubKey(Source.Key)){
                if(key==null||Sys.Read(key,"Publisher")==""||Sys.Read(key,"DisplayName")!=App||
                    !Sys.Eq.Equals(Sys.Read(key,"InstallLocation").Trim('"').TrimEnd('\\'),dir)||
                    !Sys.Eq.Equals(Sys.Read(key,"UninstallString").Trim('"'),Exe))return false;
            }
            for(string d=dir;;d=Path.GetDirectoryName(d)){
                if(!LockedDown(Directory.GetAccessControl(d)))return false;
                if(Sys.Eq.Equals(d,root))break;
                if(!Sys.Inside(d,root))return false;
            }
            MoveFile.VerifyLeaf(Exe);
            return true;
        }catch{return false;}
    }
    public void Inspect(){
        Digest="";MachineWizard=false;ConfirmBinding();
        using(var file=File.Open(Exe,FileMode.Open,FileAccess.Read,FileShare.Read)){
            string digest=Hash(file);
            Verified=Msi||Trust.Check(Exe);
            Signer=Msi?"Windows Installer":Verified?"本地签名验证通过":"未能离线验证签名";
            if(Verified&&!Msi){
                try{using(var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(Exe)))Signer=Sys.Plain(cert.GetNameInfo(X509NameType.SimpleName,false));}catch{}
            }
            MachineWizard=!Verified&&MachineBinding()&&Trust.Unsigned(Exe);
            if(!Verified && !MachineWizard && (Sys.Admin||!LooksLike(Path.GetFileName(Exe))|| (Source==null && AppFile=="")))
                throw new IOException("无法离线验证卸载器签名，已停止启动。\r\n"+Exe+"\r\n"+"此文件未通过本机受保护目录和卸载登记检查。请核实厂商来源，使用厂商提供的卸载方式。");
            Digest=digest;
        }
    }

    public Process Start(bool allowMachine=false){
        if(MachineWizard&&!allowMachine)throw new IOException("未确认运行无签名卸载器。");
        if(String.IsNullOrEmpty(Digest))throw new IOException("请先检查卸载文件。");
        ConfirmBinding();
        using(var f=File.Open(Exe,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(Hash(f)!=Digest || (!Msi && Verified&&!Trust.Check(Exe)))throw new IOException("确认后文件已变化，操作取消。");
            if(MachineWizard&&(!MachineBinding()||!Trust.Unsigned(Exe)))throw new IOException("卸载登记或文件权限已变动，已停止。");
            var start=new ProcessStartInfo(Exe,Args){WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false};
            try{return Process.Start(start);}
            catch(System.ComponentModel.Win32Exception e){
                if(e.NativeErrorCode!=740 || Sys.Admin || !(Verified||(MachineWizard&&allowMachine)))throw;
                start.UseShellExecute=true;start.Verb="runas";return Process.Start(start);
            }
        }
    }
}
static class Trust {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileData {public uint size;public IntPtr path,handle,subject;}
    [StructLayout(LayoutKind.Sequential)]
    struct Data {
        public uint size; public IntPtr policy,sip;public uint ui,revocation,choice;
        public IntPtr file;public uint stateAction;public IntPtr state,url;
        public uint flags,context;public IntPtr signature;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref Data data);
    public static bool Check(string file){return Result(file)==0;}
    public static bool Unsigned(string file){return Result(file)==unchecked((int)0x800B0100);}
    static int Result(string file){
        Guid action=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        var f=new FileData{size=(uint)Marshal.SizeOf(typeof(FileData)),path=Marshal.StringToCoTaskMemUni(file)};
        var d=new Data{size=(uint)Marshal.SizeOf(typeof(Data)),ui=2,choice=1,file=Marshal.AllocCoTaskMem((int)f.size),flags=0x1000|0x10};
        try{Marshal.StructureToPtr(f,d.file,false);return WinVerifyTrust(new IntPtr(-1),ref action,ref d);}
        catch{return -1;}
        finally{Marshal.FreeCoTaskMem(f.path);Marshal.FreeCoTaskMem(d.file);}
    }
}
}
