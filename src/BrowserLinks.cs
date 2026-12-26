using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace QingLi {
static partial class Shortcut {
    // Known flags with no URL payload. Unknown flags can bind a following argument
    // (for example --app) and therefore make the entire link ineligible.
    static readonly Regex BrowserFlag=new Regex(
        @"\A(?:--(?:inprivate|incognito|guest|new-window|new-tab)|--profile-directory=(?:Default|""(?:Default|Profile [0-9]{1,5})"")|""--profile-directory=(?:Default|Profile [0-9]{1,5})"")\z",
        RegexOptions.CultureInvariant);
    static string StripWebToken(string args,out string host){
        host="";
        if(args==""||args.Length>16384||Sys.Plain(args)!=args.Trim()||args.Any(c=>c<' '&&c!='\t'))
            throw new IOException("快捷方式参数含有特殊字符，无法单独移除网址。");
        int start=-1,end=-1;
        for(int i=0;i<args.Length;){
            if(args[i]==' '||args[i]=='\t'){i++;continue;}
            int at=i;bool quoted=false;
            while(i<args.Length){
                char c=args[i];
                if(c=='\\')throw new IOException("参数包含转义或路径，请手动核对。");
                if(c=='"')quoted=!quoted;
                if(!quoted&&(c==' '||c=='\t'))break;
                i++;
            }
            if(quoted)throw new IOException("参数引号不完整。");
            string t=args.Substring(at,i-at);
            if(BrowserFlag.IsMatch(t))continue;
            if(t.Length>=2&&t[0]=='"'&&t[t.Length-1]=='"')t=t.Substring(1,t.Length-2);
            if(!BrowserAudit.WebAddress(t)||t.Contains("\""))
                throw new IOException("包含网页应用或其他启动参数。为保留原用途，请在快捷方式属性里核对。");
            if(start>=0)throw new IOException("同一快捷方式包含多个网址，请在属性中逐个核对。");
            start=at;end=i;host=BrowserAudit.Host(t);
        }
        if(start<0)throw new IOException("未找到独立的网页地址。");
        string left=args.Substring(0,start).TrimEnd(' ','\t');
        string right=args.Substring(end).TrimStart(' ','\t');
        return (left+(left!=""&&right!=""?" ":"")+right).Trim(' ','\t');
    }
    public static string BrowserName(string target){
        string file=Path.GetFileName(target);
        return Sys.Eq.Equals(file,"chrome.exe")?"Chrome":Sys.Eq.Equals(file,"msedge.exe")?"Edge":"";
    }
    public static byte[] WithoutWebAddress(byte[] source,string link,out string host){
        int start,end;
        string args=ArgumentField(source,out start,out end,true);
        string target=Parse(source,link);
        if(args==""||start<76||BrowserName(target)=="")
            throw new IOException("仅支持指向本地 Chrome 或 Edge 的标准快捷方式。");
        string keep=StripWebToken(args,out host);
        byte[] bytes=Encoding.Unicode.GetBytes(keep);
        int length=bytes.Length==0?0:2+bytes.Length;
        var result=new byte[source.Length-(end-start)+length];
        Buffer.BlockCopy(source,0,result,0,start);
        if(length==0)result[20]&=0xdf;
        else{
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)keep.Length),0,result,start,2);
            Buffer.BlockCopy(bytes,0,result,start+2,bytes.Length);
        }
        Buffer.BlockCopy(source,end,result,start+length,source.Length-end);
        if(!Sys.Eq.Equals(Parse(result,link),target)||ArgumentField(result,out start,out end,false)!=keep)
            throw new IOException("快捷方式预览校验失败。");
        return result;
    }
}

static class BrowserLink {
    public static bool Allowed(string file,bool machine){
        if(String.IsNullOrEmpty(file)||file.Length>=248||!Sys.Fixed(file)||
           !Rules.AllowFile(Mode.Link,Path.GetFileName(file)))return false;
        string dir=Path.GetDirectoryName(file);
        return LinkRules.AllowedParent(dir,machine);
    }
    static byte[] ReadBytes(FileStream stream){
        if(stream.Length<76||stream.Length>1048576)throw new IOException("快捷方式大小异常。");
        stream.Position=0;
        byte[] bytes=new byte[stream.Length];
        for(int n=0;n<bytes.Length;){
            int read=stream.Read(bytes,n,bytes.Length-n);
            if(read==0)throw new IOException("快捷方式未读完。");
            n+=read;
        }
        return bytes;
    }
    public static byte[] Inspect(string file,string target,string expectedHost,bool machine){
        if(!Allowed(file,machine)||!Sys.Safe(file)||!Removal.RealFile(target))
            throw new IOException("位置受限或原浏览器已不存在。");
        if((File.GetAttributes(file)&(FileAttributes.Directory|FileAttributes.System|FileAttributes.ReadOnly|FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)
            throw new IOException("快捷方式为只读、离线或受保护文件。");
        MoveFile.VerifyLeaf(file);
        byte[] original;
        using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            original=ReadBytes(f);
        string host;Shortcut.WithoutWebAddress(original,file,out host);
        if(!Sys.Eq.Equals(target,Shortcut.Parse(original,file))||host!=expectedHost)
            throw new IOException("快捷方式自扫描以来已变化。");
        return original;
    }
    static void WriteChecked(FileStream file,byte[] bytes){
        file.Position=0;
        file.Write(bytes,0,bytes.Length);
        file.SetLength(bytes.Length);file.Flush(true);
        if(!ReadBytes(file).SequenceEqual(bytes))throw new IOException("写入后回读不一致。");
    }
    public static void Apply(string path,bool machine,byte[] original,bool restore){
        BrowserAudit.RequirePersonal();
        if(!Allowed(path,machine)||machine&&!Sys.Admin)throw new IOException("位置或权限已变化。");
        string host;
        byte[] edited=Shortcut.WithoutWebAddress(original,path,out host);
        string target=Shortcut.Parse(original,path);
        if(!Removal.RealFile(target))throw new IOException("无法核对原浏览器，保留现有快捷方式。");
        using(var f=MoveFile.OpenShortcut(path)){
            var expected=restore?edited:original;
            if(!ReadBytes(f).SequenceEqual(expected))
                throw new IOException("快捷方式内容已变化，未覆盖。请复查。");
            try{WriteChecked(f,restore?original:edited);}
            catch{
                try{WriteChecked(f,expected);}
                catch{throw new IOException("写入失败，无法确认文件是否完整。请保留备份。");}
                throw;
            }
        }
    }
}

partial class Scanner {
    void CheckBrowserLink(string file,string exe){
        string app=Shortcut.BrowserName(exe);
        if(app=="")return;
        var hosts=Regex.Matches(Shortcut.Arguments(file),@"https?://[^\s""<>]+",RegexOptions.IgnoreCase)
            .Cast<Match>().Select(m=>BrowserAudit.Host(m.Value)).Where(h=>h!="").Distinct(Sys.Eq).Take(4).ToArray();
        if(hosts.Length==0||!seen.Add("web-link:"+file))return;
        string host=hosts[0],site=String.Join("、",hosts);
        var row=new Row{Tags=Tag.Web,Kind="浏览器快捷方式",BrowserCheck=true,Name=Sys.Plain(Path.GetFileNameWithoutExtension(file))+"  ·  "+site,
            Place=file,Folder=Path.GetDirectoryName(file),Tip="附带网址",BrowserHost=host,BrowserProduct=app,
            Why="从这个快捷方式打开 "+app+" 时，参数中带有网址。自建网页快捷方式也可能如此。",
            Detail="可在快捷方式的「属性 → 目标」中核对。"};
        if(hosts.Any(h=>BrowserAudit.Navigation("https://"+h)))row.Tags|=Tag.Focus;
        try{
            if(managementBlock==null)managementBlock=BrowserAudit.ManagementBlock();
            if(managementBlock!="")throw new IOException(managementBlock);
            bool machine=LinkRules.Shared(file);
            var bytes=BrowserLink.Inspect(file,exe,host,machine);
            row.Hash=RegWork.Hash(bytes);row.Op=Op.BrowserLink;row.SystemWide=machine;
            row.Detail="只移除单独附加的网页地址，保留程序、图标和其他参数。手动创建的网站入口请保留。";
        }catch(Exception ex){
            row.Detail=Sys.Plain(ex.Message)+" "+row.Detail;row.Tip="仅查看";
        }
        Add(row);
    }
}
}
