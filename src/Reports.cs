using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace QingLi {
static class Reports {
    // All markup and CSS are constant. Untrusted names, file paths and registry
    // values appear only as HTML-encoded text. No network, scripts or external fonts.
    const string Style=@"*{box-sizing:border-box}html{color-scheme:light}
body{margin:0;background:#f3f7fc;color:#1b2d43;font:15px/1.65 'Segoe UI','Microsoft YaHei UI',sans-serif}
main{max-width:1060px;margin:auto;padding:36px 26px 64px}header{padding:24px 27px;background:linear-gradient(120deg,#ddf1ff,#fff);border:1px solid #d3e6f8;border-radius:17px}
header b{color:#1563ae}h1{font-size:25px;margin:8px 0}p{margin:4px 0;overflow-wrap:anywhere}small,footer{color:#546882;font-size:13px}
nav{margin:17px 0;color:#475d77;line-height:1.7}label{display:inline-block;border-radius:9px;margin:0 5px 8px 0;background:white;color:#24547e;padding:6px 12px;cursor:pointer}
input{position:absolute;opacity:0;width:1px;height:1px}input:focus-visible+label{outline:2px solid #2867be}input:checked+label{background:#156ac7;color:white}
section{margin:19px 0 28px}h2{font-size:17px;margin:0 0 10px}article{background:white;border:1px solid #dce6ef;border-radius:12px;padding:13px 18px;margin-bottom:8px;break-inside:avoid}
h3{font-size:15px;font-weight:600;margin:3px 0 4px;overflow-wrap:anywhere}article p{font-size:14px}i{font-style:normal;color:#12689e;background:#e8f3ff;padding:2px 8px;border-radius:6px;margin-right:9px;font-size:13px}
.path{color:#55677c;font-family:Consolas,'Microsoft YaHei UI',monospace;font-size:13px}.old{color:#8c4231}.new{color:#106658}.warn{color:#905115}footer{border-top:1px solid #cdd9e8;padding:12px 0}
@media(max-width:660px){main{padding:14px}header{padding:15px}h1{font-size:21px}label{font-size:13px;padding:6px 8px}article{padding:12px}}
@media print{body{background:white}main{padding:0}input,label,nav{display:none}article{border:0;border-bottom:1px solid #ccc;border-radius:0}section{display:block!important}}";
    static readonly Regex path=new Regex(@"(?i)(?:[a-z]:[\\/]|\\\\|HKEY_(?:CURRENT_USER|LOCAL_MACHINE)\\|HK(?:CU|LM)\\)[^\r\n]*");
    static readonly Regex email=new Regex(@"[^\s@]+@[^\s@]+\.[^\s@]+");
    static readonly Regex sid=new Regex(@"(?i)\bS-1-(?:\d+-){2,}\d+\b");
    static string H(string value){return WebUtility.HtmlEncode(value??"");}
    internal static string Brief(string value){
        value=SnapshotText.Clean(value);
        value=path.Replace(value,m=>{
            // In the compact view keep a plain executable's file name useful,
            // never the account or directory that contained it.
            var leaf=Regex.Match(m.Value,@"[\\/]([\p{L}\p{N}\-_.+ ()]{1,100}\.exe)\z",RegexOptions.IgnoreCase);
            return leaf.Success?"…\\"+leaf.Groups[1].Value:"[位置已省略]";
        });
        value=email.Replace(value,"[邮箱已省略]");
        value=sid.Replace(value,"[标识已省略]");
        if(Environment.UserName.Length>=3)
            value=Regex.Replace(value,@"(?<![a-zA-Z0-9])"+Regex.Escape(Environment.UserName)+@"(?![a-zA-Z0-9])","[用户]",RegexOptions.IgnoreCase);
        return value;
    }
    static string Field(string value,bool detailed){
        return H(detailed?SnapshotText.Clean(value):Brief(value));
    }
    static StringBuilder Begin(string title,string summary,string note,bool detailed,int count){
        var s=new StringBuilder("<!doctype html><html lang='zh-CN'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\"><title>清屿 · ");
        s.Append(H(title)).Append("</title><style>").Append(Style);
        for(int i=0;i<count;i++)s.Append("#g").Append(i).Append(":checked~section:not(.g").Append(i).Append("){display:none}");
        s.Append("</style></head><body><main><header><b>清屿 · ClearIsle</b><h1>").Append(H(title)).Append("</h1><p>").Append(H(summary)).Append("</p><small>")
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append(" 导出　·　").Append(detailed?"本机详细版，含位置和系统信息，请妥善保管":"精简版，已省略位置栏。可能含软件名称、域名或个人信息，分享前请检查").Append("</small></header>");
        s.Append("<nav>").Append(H(note)).Append("　使用 Ctrl + F 查找，打印时会列出报告中的全部分组。</nav>");
        s.Append("<input id='all' type='radio' name='group' checked><label for='all'>全部</label>");
        return s;
    }
    static void Filter(StringBuilder s,int i,string name,int count){
        s.Append("<input type='radio' name='group' id='g").Append(i).Append("'><label for='g").Append(i).Append("'>").Append(H(name)).Append(" · ").Append(count).Append("</label>");
    }
    static void Section(StringBuilder s,int i,string name,int count){
        s.Append("<section class='g").Append(i).Append("'><h2>").Append(H(name)).Append("　").Append(count).Append("</h2>");
    }
    static string End(StringBuilder s){
        return s.Append("<footer>清屿 · 离线报告　　请在原电脑上核对。此报告不包含隔离文件，也不能用于还原系统。</footer></main></body></html>").ToString();
    }
    public static string Changes(SnapshotDiff diff,IList<SnapshotChange> rows,bool detailed){
        if(diff.Error!="")throw new IOException(diff.Error);
        bool single=diff.Earlier==null;
        string summary=(single?"":diff.Earlier.TimeLabel+" → ")+diff.Later.TimeLabel+"　·　"+diff.Later.Permission+"　·　已列 "+rows.Count+" 条";
        string note=single?"仅列出所选快照中符合筛选条件的项目。":"仅列出符合筛选条件的变化。同期其他程序或系统更新也可能造成变化，不能据此确认安装来源。";
        if(diff.Count(Difference.Uncertain)>0)note+=" 共有 "+diff.Count(Difference.Uncertain)+" 个范围未完整核实。";
        var groups=rows.GroupBy(r=>r.Kind).ToArray();
        var s=Begin(single?"快照清单":"系统变化",summary,note,detailed,groups.Length);
        for(int i=0;i<groups.Length;i++)Filter(s,i,groups[i].First().Status,groups[i].Count());
        for(int i=0;i<groups.Length;i++){
            var group=groups[i];
            Section(s,i,group.First().Status,group.Count());
            foreach(var x in group){
                s.Append("<article><h3><i>").Append(H(x.Category)).Append("</i>").Append(Field(x.Name,detailed)).Append("</h3>");
                if(detailed)s.Append("<p class='path'>").Append(H(x.Section)).Append("　").Append(H(x.Path)).Append("</p>");
                if(x.Before!="")s.Append("<p class='old'>之前　").Append(Field(x.Before,detailed)).Append("</p>");
                if(x.After!="")s.Append("<p class='new'>").Append(single?"记录　":"之后　").Append(Field(x.After,detailed)).Append("</p>");
                if(!detailed&&!x.HiddenChange&&x.Kind==Difference.Modified&&Brief(x.Before)==Brief(x.After))
                    s.Append("<p class='warn'>完整记录有变化，精简版已隐藏位置等细节。</p>");
                if(x.Note!="")s.Append("<p class='warn'>").Append(Field(x.Note,detailed)).Append("</p>");
                s.Append("</article>");
            }
            s.Append("</section>");
        }
        return End(s);
    }
    static string Category(Row row){
        if(row.Tags==Tag.Notes)return "扫描提示";
        if(row.BrowserCheck||(row.Tags&Tag.Web)!=0)return "浏览器";
        if((row.Tags&Tag.Back)!=0)return "启动与后台";
        if((row.Tags&Tag.Reg)!=0)return "注册表";
        if((row.Tags&Tag.Junk)!=0)return "垃圾文件";
        return "软件与目录";
    }
    public static string Inventory(IEnumerable<Row> source,bool detailed){
        var rows=source.Where(r=>r.Tags!=Tag.Vault&&r.Backup==null).ToArray();
        var groups=rows.GroupBy(Category).OrderBy(g=>g.Key).ToArray();
        string summary=rows.Length+" 项　·　"+rows.Count(x=>x.Missing)+" 项路径失效　·　"+rows.Count(x=>x.Can)+" 项可处理";
        var s=Begin("扫描清单",summary,"每项仅列一次。隐藏、未登记和名称匹配均不能直接判定有害。此报告不含隔离记录。",detailed,groups.Length);
        for(int i=0;i<groups.Length;i++)Filter(s,i,groups[i].Key,groups[i].Count());
        for(int i=0;i<groups.Length;i++){
            Section(s,i,groups[i].Key,groups[i].Count());
            foreach(var r in groups[i]){
                s.Append("<article><h3><i>").Append(H(r.Kind)).Append("</i>").Append(Field(r.Name,detailed)).Append("</h3>");
                s.Append("<p>").Append(H(r.Action)).Append(r.Missing?"　·　路径失效":"").Append(r.Size=="—"?"":"　·　"+H(r.Size)).Append("</p>");
                if(detailed)s.Append("<p class='path'>").Append(Field(r.Place,true)).Append("</p>");
                if(r.Why!="")s.Append("<p>").Append(Field(r.Why,detailed)).Append("</p>");
                if(detailed&&r.Detail!="")s.Append("<p>").Append(Field(r.Detail,true)).Append("</p>");
                if(detailed&&r.ProgramFile!=""&&r.ProgramFile!=r.Place)s.Append("<p class='path'>程序　").Append(Field(r.ProgramFile,true)).Append("</p>");
                s.Append("</article>");
            }
            s.Append("</section>");
        }
        return End(s);
    }

    public static string TextInventory(IEnumerable<Row> rows,string report){
        var s=new StringBuilder("清屿  ·  本地扫描结果    导出于 "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"\r\n含本机路径和软件清单，请谨慎分享。名称匹配或隐藏标志不代表恶意。未包含隔离区记录。\r\n");
        s.AppendLine(report);
        foreach(var r in rows.Where(x=>x.Tags!=Tag.Vault&&x.Backup==null)){
            s.AppendLine("\r\n"+((r.Tags&Tag.Focus)!=0?"[重点] ":"")+((r.Tags&Tag.Hidden)!=0?"[隐藏] ":"")+"["+r.Action+"]   "+r.Size);
            s.AppendLine(r.Description);
        }
        return s.ToString();
    }
    public static void Save(string file,string content,bool text){
        string path=Path.GetFullPath(file),parent=Path.GetDirectoryName(path);
        if(!Sys.Eq.Equals(Path.GetExtension(path),text?".txt":".html")||path.IndexOf(':',2)>=0||
            Bundle.InsideVault(path)||LocalRecords.IsPrivatePath(path)||!Sys.ValidName(Path.GetFileName(path)))
            throw new IOException("请选择隔离区与记录目录以外的 "+(text?"TXT":"HTML")+" 文件。");
        if(String.IsNullOrEmpty(parent)||!Directory.Exists(parent))throw new IOException("保存目录不可用。");
        for(var d=new DirectoryInfo(parent);d!=null;d=d.Parent)
            if((d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("请选择不含目录链接的保存位置。");
        string temp=Path.Combine(parent,Guid.NewGuid().ToString("N")+".tmp");
        bool created=false;
        try{
            using(var fileStream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;
                using(var writer=new StreamWriter(fileStream,new UTF8Encoding(true)))writer.Write(content);
            }
            if(File.Exists(path)){
                MoveFile.VerifyLeaf(path);
                File.Replace(temp,path,null);
            }else File.Move(temp,path);
            created=false;
        }finally{
            if(created)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
}
