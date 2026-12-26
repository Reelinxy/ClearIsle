using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;

namespace QingLi {
// Read local LinkInfo and StringData only. No shell resolution, COM activation or target launch.
static partial class Shortcut {
    static readonly byte[] Id=new Guid("00021401-0000-0000-c000-000000000046").ToByteArray();
    static int I(byte[] b,int p){if(p<0||p>b.Length-4)throw new InvalidDataException();return BitConverter.ToInt32(b,p);}
    static int W(byte[] b,int p){if(p<0||p>b.Length-2)throw new InvalidDataException();return BitConverter.ToUInt16(b,p);}
    static string Z(byte[] b,int at,int end,bool unicode){
        if(at<0||end>b.Length||at>=end)return "";
        int i=at;
        for(;i<end;i+=unicode?2:1){
            if(unicode?i+1>=end||W(b,i)==0:b[i]==0)break;
        }
        return (unicode?Encoding.Unicode:Encoding.Default).GetString(b,at,i-at);
    }
    static string Local(string p){
        if(String.IsNullOrWhiteSpace(p)||p.Length>247||p!=Sys.Plain(p)||!Regex.IsMatch(p,@"^[a-z]:\\",RegexOptions.IgnoreCase))return "";
        p=Path.GetFullPath(p);
        return Sys.Fixed(p)&&p.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?p:"";
    }
    // Locate StringData without asking the shell to resolve a target. CountCharacters
    // includes neither the leading 16-bit count nor any terminating null.
    static string ArgumentField(byte[] b,out int start,out int end,bool edit){
        start=end=-1;
        if(b.Length<76||b.Length>1048576||I(b,0)!=76||!Id.SequenceEqual(b.Skip(4).Take(16)))return "";
        int flags=I(b,20),pos=76;
        if((flags&32)==0)return "";
        if((flags&1)!=0)pos+=2+W(b,pos);
        if((flags&2)!=0){
            int len=I(b,pos);
            if(len<28||len>b.Length-pos)return "";
            if(edit&&(I(b,pos+8)!=1||I(b,pos+4)<28||I(b,pos+4)>len))return "";
            pos+=len;
        }
        bool unicode=(flags&128)!=0;
        if(edit&&(!unicode||(flags&2)==0||(flags&(0x100|0x200|0x1000|0x2000|0x20000|0x2000000))!=0))return "";
        string result="";
        for(int bit=4;bit<=64;bit*=2)if((flags&bit)!=0){
            int n=W(b,pos)*(unicode?2:1);pos+=2;
            if(n>b.Length-pos)throw new InvalidDataException();
            if(bit==32){
                start=pos-2;end=pos+n;
                result=(unicode?new UnicodeEncoding(false,false,true):Encoding.Default).GetString(b,pos,n);
                if(!edit)return result;
            }
            pos+=n;
        }
        if(edit){
            // Reject truncated, advertised, and environment-dependent links.
            while(pos<=b.Length-4){
                int size=I(b,pos);
                if(size==0&&pos==b.Length-4)return result;
                if(size<8||size>b.Length-pos)throw new InvalidDataException();
                uint signature=(uint)I(b,pos+4);
                if(signature==0xa0000001||signature==0xa0000006)return "";
                pos+=size;
            }
            throw new InvalidDataException();
        }
        return result;
    }
    public static string Arguments(string link){
        try{
            if(!Sys.Safe(link)||!link.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return "";
            using(var stream=File.Open(link,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var rd=new BinaryReader(stream)){
                if(stream.Length<76||stream.Length>1048576)return "";
                int start,end;
                return ArgumentField(rd.ReadBytes((int)stream.Length),out start,out end,false);
            }
        }catch{return "";}
    }
    public static string Read(string link){
        try{
            if(!Sys.Safe(link)||!link.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return "";
            using(var f=new FileStream(link,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new BinaryReader(f)){
                if(f.Length<76||f.Length>1024*1024)return "";
                return Parse(reader.ReadBytes((int)f.Length),link);
            }
        }catch{return "";}
    }
    public static string Parse(byte[] b,string link){
        try{
            if(b.Length<76||I(b,0)!=76||!Id.SequenceEqual(b.Skip(4).Take(16)))return "";
            int flags=I(b,20),p=76;
            bool unicode=(flags&128)!=0;
            if((flags&1)!=0)p+=2+W(b,p);
            if((flags&2)!=0){
                int len=I(b,p),header=I(b,p+4);
                if(len<28||len>b.Length-p||header<28||header>len)return "";
                if((I(b,p+8)&1)!=0){
                    int baseU=header>=36?I(b,p+28):0,tailU=header>=36?I(b,p+32):0;
                    int root=baseU!=0?baseU:I(b,p+16),suffix=tailU!=0?tailU:I(b,p+24);
                    if(root>=header&&root<len){
                        string part=Z(b,p+root,p+len,baseU!=0);
                        string tail=suffix>=header&&suffix<len?Z(b,p+suffix,p+len,tailU!=0):"";
                        if(tail!=""&&!part.EndsWith(tail,StringComparison.OrdinalIgnoreCase))part=part.TrimEnd('\\')+"\\"+tail.TrimStart('\\');
                        string result=Local(part);if(result!="")return result;
                    }
                }else if((I(b,p+8)&2)!=0)return "";
                p+=len;
            }
            string rel="",work="";
            for(int bit=4;bit<=64;bit*=2){
                if((flags&bit)==0)continue;
                int n=W(b,p)*(unicode?2:1);p+=2;
                if(n>b.Length-p)return "";
                if(bit==8||bit==16){
                    string s=(unicode?Encoding.Unicode:Encoding.Default).GetString(b,p,n);
                    if(bit==8)rel=s;else work=s;
                }
                p+=n;
            }
            while(p<=b.Length-8){
                int size=I(b,p);if(size<8||size>b.Length-p)break;
                if(size>=788 && I(b,p+4)==unchecked((int)0xA0000001)){
                    string s=Z(b,p+268,p+788,true);
                    if(s=="")s=Z(b,p+8,p+268,false);
                    string result=Local(Environment.ExpandEnvironmentVariables(s));
                    if(result!="")return result;
                }
                p+=size;
            }
            if(rel==""||rel.StartsWith("\\")||rel.IndexOf(':')>=0)return "";
            string first=Local(Path.Combine(Path.GetDirectoryName(link),rel));
            if(first!=""&&File.Exists(first))return first;
            if(Sys.Fixed(work)){
                string other=Local(Path.Combine(work,rel));
                if(other!=""&&File.Exists(other))return other;
            }
            return first;
        }catch{return "";}
    }
}
}

namespace QingLi {
static class LinkRules {
    static bool Within(string path,string root){return root!=""&&(Sys.Eq.Equals(path,root)||Sys.Inside(path,root));}
    public static bool Shared(string path){
        if(Within(path,Sys.Env(Environment.SpecialFolder.CommonDesktopDirectory))||Within(path,Sys.Env(Environment.SpecialFolder.CommonStartMenu))||Within(path,Sys.Common)||Within(path,Sys.PF)||Within(path,Sys.PF86))return true;
        return Regex.IsMatch(path,@"^[a-z]:\\(?:Program Files(?: \(x86\))?|ProgramData|Users\\Public)(?:\\|$)",RegexOptions.IgnoreCase);
    }
    public static bool AllowedParent(string dir,bool machine){
        if(!Sys.Fixed(dir)||machine!=Shared(dir)||Within(dir,Sys.Win)||Sys.Plain(dir)!=dir)return false;
        if(Regex.IsMatch(dir,@"^[a-z]:\\(?:Windows|Windows.old)(?:\\|$)|\\(?:WindowsApps|System Volume Information|Recovery|\$Recycle.Bin|QingLi.Recovery.v1|WinSxS|Installer|Package Cache)(?:\\|$)",RegexOptions.IgnoreCase))return false;
        if(Regex.IsMatch(dir,@"^[a-z]:\\Users(?:\\|$)",RegexOptions.IgnoreCase)&&!machine&&!Within(dir,Sys.Env(Environment.SpecialFolder.UserProfile)))return false;
        return dir.Length<=230;
    }
    static string Digest(byte[] b){return RegWork.Hash(b);}
    public static void Check(Row row,bool first){
        if(!row.Broken||!AllowedParent(row.Area.Path,row.Area.Machine)||row.SystemWide!=row.Area.Machine||
           !Rules.AllowFile(Mode.Link,Path.GetFileName(row.Place))||!Sys.Eq.Equals(Path.GetDirectoryName(row.Place),row.Area.Path)||
           !Sys.Safe(row.Place))throw new IOException("不属于允许清理的本地快捷方式位置。");
        var f=new FileInfo(row.Place);
        if(f.Length<76||f.Length>1048576||(f.Attributes&(FileAttributes.System|FileAttributes.ReadOnly|FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)throw new IOException("快捷方式受保护或格式异常。");
        MoveFile.VerifyLeaf(row.Place);
        var bytes=File.ReadAllBytes(row.Place);
        int flags=BitConverter.ToInt32(bytes,20);
        if((flags&(0x1000|0x200|0x20000))!=0||(flags&2)==0)throw new IOException("可能是安装器、环境变量或特殊快捷方式，仅供查看。");
        var target=Shortcut.Parse(bytes,row.Place);
        if(!Sys.Eq.Equals(target,row.LinkTarget)||!Sys.MissingExe(target))throw new IOException("目标已恢复、无法核实或链接已改变。");
        var p=new Piece(f.Name,f.Length,f.LastWriteTimeUtc.ToFileTimeUtc());
        if(first){row.Hash=Digest(bytes);row.Parts=new System.Collections.Generic.List<Piece>{p};row.Bytes=f.Length;}
        else if(row.Hash!=Digest(bytes)||row.Parts==null||row.Parts.Count!=1||row.Parts[0].Path!=p.Path||row.Parts[0].Time!=p.Time||row.Parts[0].Length!=p.Length)
            throw new IOException("快捷方式自扫描后发生变化。");
    }
    public static Row Make(string link,string target,bool missing){
        string dir=Path.GetDirectoryName(link),name=Path.GetFileNameWithoutExtension(link);
        var row=new Row{Name=Sys.Plain(name),Kind="快捷方式",Brand=Sys.Cat(name+" "+target),Tags=Tag.App|Tag.Hidden,Missing=missing,Tip=missing?"目标缺失":"无法核对",
            Place=link,Folder=dir,LinkTarget=target,Detail="目标程序　"+target,Links=new System.Collections.Generic.List<string>{link},
            Why=missing?"目标程序已不存在。只隔离此 .lnk 快捷方式，不会处理目标程序或所在文件夹。":"无法核实本地目标，保留快捷方式。"};
        if(missing){
            row.Area=new Root(dir,name,Mode.Link,Shared(dir));row.SystemWide=row.Area.Machine;
            try{Check(row,true);row.Op=Op.Files;row.Tags|=Tag.Junk;}
            catch(Exception e){row.Area=null;row.Why=Sys.Plain(e.Message);row.Tip="需核对";}
        }
        return row;
    }
    public static string Vault(Root a){
        if(Bundle.SameDrive(a))return Bundle.Base(a.Machine);
        return OtherVault(Path.GetPathRoot(a.Path),a.Machine);
    }
    public static string OtherVault(string drive,bool m){
        using(var id=System.Security.Principal.WindowsIdentity.GetCurrent())
            return Path.Combine(drive,"QingLi.Recovery.v1",id.User.Value,m?"shared":"personal");
    }
}
}
