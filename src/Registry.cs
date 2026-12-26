using System;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.IO;
using System.ComponentModel;
using System.Text.RegularExpressions;

namespace QingLi {
static class RegWork {
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern int RegOpenKeyEx(SafeRegistryHandle parent,string sub,uint options,int access,out SafeRegistryHandle h);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern int RegQueryValueEx(SafeRegistryHandle h,string name,IntPtr reserved,out uint type,byte[] data,ref uint size);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern int RegSetValueEx(SafeRegistryHandle h,string name,uint reserved,uint type,byte[] data,int size);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern int RegCreateKeyEx(SafeRegistryHandle parent,string sub,int reserved,string cls,int options,int access,IntPtr sec,out SafeRegistryHandle h,out int disposition);
    static void Check(int e){if(e!=0)throw new Win32Exception(e);}
    // Avoid RegistryKey.Handle on a predefined writable root. The Framework may request write access.
    static int OpenLinkForRead(RegistryKey root,string path,bool wow,out SafeRegistryHandle sh){
        int access=0x20019 | (wow?512:256);
        if(root.Name=="HKEY_LOCAL_MACHINE" || root.Name=="HKEY_CURRENT_USER"){
            RegistryHive h=root.Name=="HKEY_LOCAL_MACHINE"?RegistryHive.LocalMachine:RegistryHive.CurrentUser;
            using(var borrowed=new SafeRegistryHandle(new IntPtr((int)h),false))
                return RegOpenKeyEx(borrowed,path,8,access,out sh);
        }
        return RegOpenKeyEx(root.Handle,path,8,access,out sh);
    }
    static void NoLinks(RegistryKey baseKey,string path,bool wow,bool absentOK){
        string k="";
        foreach(string sub in path.Split('\\')){
            k=k==""?sub:k+"\\"+sub;
            SafeRegistryHandle sh;int code=OpenLinkForRead(baseKey,k,wow,out sh);
            using(sh){
                if((code==2||code==3)&&absentOK)return;
                Check(code);
                uint type,n=0; code=RegQueryValueEx(sh,"SymbolicLinkValue",IntPtr.Zero,out type,null,ref n);
                if(code!=2 && (code!=0 || type==6))throw new IOException("注册表链接或无法验证");
            }
        }
    }
    public static string Hash(byte[] b){using(var alg=SHA256.Create())return Convert.ToBase64String(alg.ComputeHash(b));}
    public static byte[] Capture(RegSpot r){
        if(!Rules.AllowSpot(r))throw new IOException("不允许的注册表位置");
        using(var ms=new MemoryStream())
        using(var w=new BinaryWriter(ms,new UTF8Encoding(false,true)))
        using(var hive=r.Hive()){
            int count=0;
            Take(hive,r,r.Key,w,0,ref count);
            return ms.ToArray();
        }
    }
    static void Take(RegistryKey hive,RegSpot r,string path,BinaryWriter w,int depth,ref int count){
        if(depth>25 || ++count>3000 || path.Length>1024)throw new IOException("键过深或数量过多");
        NoLinks(hive,path,r.Wow,false);
        using(var k=hive.OpenSubKey(path)){
            if(k==null)throw new IOException("键已消失");
            var names=r.Value!=null? new[]{r.Value}:k.GetValueNames().OrderBy(n=>n,StringComparer.Ordinal).ToArray();
            var subs=r.Value!=null? new string[0]:k.GetSubKeyNames().OrderBy(n=>n,StringComparer.Ordinal).ToArray();
            w.Write(names.Length);
            foreach(string name in names){
                uint size=0,type;
                Check(RegQueryValueEx(k.Handle,name,IntPtr.Zero,out type,null,ref size));
                if(size>4194304 || type==6 || w.BaseStream.Length+size>16777216)throw new IOException("键值过大或含链接");
                var data=new byte[size];
                Check(RegQueryValueEx(k.Handle,name,IntPtr.Zero,out type,data,ref size));
                if(size!=data.Length || type==6)throw new IOException("键值有变化");
                w.Write(name);w.Write(type);w.Write(data.Length);w.Write(data);
            }
            w.Write(subs.Length);
            foreach(string sub in subs){if(!GoodSub(sub))throw new IOException("不支持的子键名称");w.Write(sub);Take(hive,r,path+"\\"+sub,w,depth+1,ref count);}
        }
    }
    static bool GoodSub(string s){return s.Length>0 && s.Length<=255 && !s.Contains("\\") && !s.Contains("\0") && s!="." && s!="..";}
    static bool CurrentDefault(string id){
        using(var user=new RegSpot(false,false,"").Hive()){
            foreach(string path in new[]{Rules.CV+@"Explorer\FileExts",@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations"}){
                using(var list=user.OpenSubKey(path)){
                    if(list==null)continue;
                    foreach(string n in list.GetSubKeyNames()){
                        using(var choice=list.OpenSubKey(n+@"\UserChoice")){
                            if(choice!=null && Sys.Eq.Equals(Sys.Read(choice,"ProgId"),id))return true;
                        }
                        using(var latest=list.OpenSubKey(n+@"\UserChoiceLatest\ProgId")){
                            if(latest!=null && (Sys.Eq.Equals(Sys.Read(latest,"ProgId"),id)||Sys.Eq.Equals(Sys.Read(latest,""),id)))return true;
                        }
                    }
                }
            }
        }
        return false;
    }
    static void CheckAssociation(RegSpot r){
        string id=r.Key.Substring(r.Key.LastIndexOf('\\')+1);
        using(var h=r.Hive()){
            NoLinks(h,r.Key+@"\shell\open\command",r.Wow,false);
            using(var k=h.OpenSubKey(r.Key))
            using(var shell=h.OpenSubKey(r.Key+@"\shell")){
                if(k==null || shell==null)throw new IOException("关联已变化，请重扫");
                if(k.GetSubKeyNames().Any(s=>new[]{"CLSID","CurVer","shellex","PersistentHandler","DropTarget"}.Contains(s,Sys.Eq)))
                    throw new IOException("还包含其他组件登记，保留此项");
                var verbs=shell.GetSubKeyNames();
                if(!verbs.Contains("open",Sys.Eq))throw new IOException("未找到打开命令");
                foreach(string verb in verbs){
                    using(var v=shell.OpenSubKey(verb))
                    using(var c=shell.OpenSubKey(verb+@"\command")){
                        if(v==null || c==null || v.GetSubKeyNames().Any(s=>!Sys.Eq.Equals(s,"command")) ||
                          v.GetValueNames().Any(s=>Sys.Eq.Equals(s,"ExplorerCommandHandler")||Sys.Eq.Equals(s,"DelegateExecute")) ||
                          c.SubKeyCount>0 || c.GetValueNames().Any(n=>n!=""))
                            throw new IOException("关联还有其他处理方式，保留此项");
                        object raw=c.GetValue("",null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                        string cmd=raw as string;
                        if(String.IsNullOrWhiteSpace(cmd)||cmd.Trim()!=Sys.Plain(cmd))throw new IOException("关联命令无法核实");
                        string exe=Sys.Exe(cmd);
                        if(!Sys.MissingExe(exe) || !cmd.TrimStart().TrimStart('"').StartsWith(exe,StringComparison.OrdinalIgnoreCase))
                            throw new IOException("程序已恢复、另有可用命令或位置不明确");
                        if(!cmd.TrimStart().StartsWith("\"") && exe.Contains(" ")){
                            for(int i=exe.IndexOf(' ');i>0;i=exe.IndexOf(' ',i+1)){
                                if(!Sys.MissingExe(exe.Substring(0,i)+".exe"))throw new IOException("命令中有多个可能的程序路径");
                            }
                        }
                    }
                }
            }
        }
        if(CurrentDefault(id))throw new IOException("仍是当前用户的默认关联，请先在「系统工具 → 默认应用」更换并重扫");
    }
    public static string BrowserAddress(RegSpot r,byte[] snapshot){
        using(var b=new BinaryReader(new MemoryStream(snapshot),new UTF8Encoding(false,true))){
            if(!Rules.BrowserValue(r)||b.ReadInt32()!=1||b.ReadString()!=r.Value)throw new IOException("不是单个网址策略。");
            uint type=b.ReadUInt32();int len=b.ReadInt32();
            if(len<0||len>16386||len+4!=b.BaseStream.Length-b.BaseStream.Position)throw new IOException("网址长度异常。");
            string address=BrowserAudit.StoredAddress(type,b.ReadBytes(len));
            if(b.ReadInt32()!=0)throw new IOException("备份包含子键。");
            return address;
        }
    }
    public static void CheckTarget(RegSpot r){
        if(!Rules.AllowSpot(r))throw new IOException("不允许的注册表位置");
        if(Rules.BrowserValue(r)){BrowserAudit.Validate(r);return;}
        if(Rules.Association(r)){CheckAssociation(r);return;}
        if(Rules.IsVendor(r))return;
        using(var hive=r.Hive())using(var k=hive.OpenSubKey(r.Key)){
            if(k==null || !Sys.MissingExe(Sys.Exe(Sys.Read(k,r.Value??""))))throw new IOException("目标程序状态有变化");
        }
    }
    public static void Remove(RegSpot r,byte[] expected){
        CheckTarget(r);
        if(!Capture(r).SequenceEqual(expected))throw new IOException("注册表已变化，请重新扫描");
        using(var hive=r.Hive()){
            if(r.Value!=null){using(var k=hive.OpenSubKey(r.Key,true)){k.DeleteValue(r.Value,true);}}
            else hive.DeleteSubKeyTree(r.Key,true);
        }
    }
    public static void Restore(RegSpot r,byte[] data){
        if(!Rules.AllowSpot(r))throw new IOException("无效备份位置");
        if(Rules.BrowserValue(r)){BrowserAudit.RequirePersonal();BrowserAddress(r,data);}
        using(var b=new BinaryReader(new MemoryStream(data),new UTF8Encoding(false,true)))
        using(var hive=r.Hive()){
            NoLinks(hive,r.Key,r.Wow,true);
            if(r.Value!=null){
                using(var k=hive.OpenSubKey(r.Key,true)){
                    if(k==null)throw new IOException("原注册表父键已不存在");
                    if(k.GetValueNames().Contains(r.Value,Sys.Eq))throw new IOException("同名值已存在，未覆盖");
                    Put(k.Handle,r,b,0);
                }
            } else {
                string parent=r.Key.Substring(0,r.Key.LastIndexOf('\\'));
                using(var p=hive.OpenSubKey(parent,true)){
                    if(p==null)throw new IOException("父键已不存在");
                    NewKey(p.Handle,r.Key.Substring(parent.Length+1),r,b,0);
                }
            }
            if(b.BaseStream.Position!=data.Length || !Capture(r).SequenceEqual(data))throw new IOException("恢复校验未通过，请保留备份");
        }
    }
    static void NewKey(SafeRegistryHandle parent,string name,RegSpot r,BinaryReader b,int depth){
        if(!GoodSub(name)||depth>25)throw new IOException("无效子键");
        SafeRegistryHandle sh;int d;
        Check(RegCreateKeyEx(parent,name,0,null,0,0x2001f|(r.Wow?512:256),IntPtr.Zero,out sh,out d));
        using(sh){if(d!=1)throw new IOException("原键已存在，未覆盖");Put(sh,r,b,depth);}
    }
    static void Put(SafeRegistryHandle sh,RegSpot r,BinaryReader b,int depth){
        int n=b.ReadInt32();
        if(n<0 || (r.Value!=null && n!=1))throw new IOException("无效备份");
        for(int j=0;j<n;j++){
            string key=b.ReadString();uint type=b.ReadUInt32();int len=b.ReadInt32();
            if(len<0||len>4194304||type==6||key.Contains("\0")||(r.Value!=null&&r.Value!=key))throw new IOException("无效键值");
            byte[] bytes=b.ReadBytes(len);if(bytes.Length!=len)throw new IOException("备份不完整");
            if(Rules.BrowserValue(r)){
                BrowserAudit.StoredAddress(type,bytes);
                BrowserAudit.RequirePersonal();
            }
            Check(RegSetValueEx(sh,key,0,type,bytes,bytes.Length));
        }
        int children=b.ReadInt32();
        if(children<0 || children>3000 || (r.Value!=null && children!=0))throw new IOException("无效备份");
        for(int j=0;j<children;j++)NewKey(sh,b.ReadString(),r,b,depth+1);
    }
}
}
