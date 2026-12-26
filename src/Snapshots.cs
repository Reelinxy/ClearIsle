using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace QingLi {
// Snapshot data is intentionally not a Row. No operation, executable arguments,
// recovery data or permission to change Windows can travel through this model.
enum Track { Software, Startup, Service, Task, Browser, Shortcut, Directory }
enum CaptureKind { Manual, Before, After }
enum Difference { Added, Modified, Removed, Uncertain, Present }

static class SnapshotText {
    public static readonly string[] Sections={"软件登记","开机启动","系统服务","计划任务","浏览器","快捷方式","软件目录"};
    public static readonly string[] Kinds={"新增","修改","移除","未核实","已记录"};
    public static readonly string[] Roles={"手动快照","安装前","安装后"};
    static readonly Regex link=new Regex(@"(?i)\b[a-z][a-z0-9+.-]*://[^\s""'<>]+");
    static readonly Regex credentials=new Regex(@"(?i)(?:\b(?:access_token|password|passwd|secret|token|api[-_]?key|authorization|bearer)\s*[:= ]\s*).+");
    public static string Clean(string s){
        if(String.IsNullOrEmpty(s))return "";
        s=Sys.Plain(s);
        s=link.Replace(s,m=>{string host=BrowserAudit.Host(m.Value);return host==""?"[网址]":host;});
        s=credentials.Replace(s,"[已隐藏]");
        if(s.Length<=1600)return s;
        int n=Char.IsHighSurrogate(s[1599])?1599:1600;
        return s.Substring(0,n)+"…";
    }
    public static string Name(string value){
        string s=Clean(value);
        if(s.Length==0||s.Length>60)throw new IOException("请填写 1 到 60 个字符的快照名称。");
        return s;
    }
    public static string Digest(string value){return RegWork.Hash(Encoding.UTF8.GetBytes(value??""));}
    public static string Key(string value){return Digest((value??"").ToUpperInvariant());}
    public static string Clock(DateTime time){return time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture);}
}
sealed class SnapshotItem {
    public readonly string Id,Name,Location,Summary,Signature;
    public SnapshotItem(string id,string name,string location,string summary,string signature){
        Id=id;Name=name;Location=location;Summary=summary;Signature=signature;
    }
    public string Detail{get{return Name+(Summary==""?"":"  ·  "+Summary);}}
}
sealed class SnapshotPart {
    public readonly Track Group;
    public readonly string Key,Label;
    public readonly Dictionary<string,SnapshotItem> Items=new Dictionary<string,SnapshotItem>(StringComparer.Ordinal);
    public readonly HashSet<string> Unreadable=new HashSet<string>(StringComparer.Ordinal);
    public bool BlockAll;
    public string Warning="";
    public int Skipped;
    public bool Complete{get{return Skipped==0;}}
    public SnapshotPart(Track group,string key,string label){Group=group;Key=key;Label=label;}
    public void Skip(string reason,string item=null){
        if(item==null||Unreadable.Count>=Snapshot.MaxItems)BlockAll=true;
        else Unreadable.Add(SnapshotText.Key(item));
        if(Skipped<Int32.MaxValue)Skipped++;
        if(Warning=="")Warning=SnapshotText.Clean(reason);
    }
    public bool CouldMiss(string id){return BlockAll||Unreadable.Contains(id);}
    public void Add(string id,string name,string location,string summary,string extra=""){
        if(String.IsNullOrWhiteSpace(id)){Skip("项目没有可比对的标识");return;}
        string key=SnapshotText.Key(id);
        // The signature also detects a change to a hidden parameter. No plaintext
        // command line, URL parameter, or task definition is stored in the snapshot.
        string signature=SnapshotText.Digest(name+"\0"+location+"\0"+summary+"\0"+extra);
        var item=new SnapshotItem(key,SnapshotText.Clean(name),SnapshotText.Clean(location),SnapshotText.Clean(summary),signature);
        SnapshotItem old;
        if(Items.TryGetValue(key,out old)){
            if(old.Signature!=signature){Skip("存在同名项目，未能逐项核对",id);Items.Remove(key);}
            return;
        }
        if(Unreadable.Contains(key))return;
        if(Items.Count>=Snapshot.MaxItems){Skip("本组项目过多");return;}
        Items.Add(key,item);
    }
}
sealed class Snapshot {
    public const int MaxItems=40000, MaxParts=512;
    public const string Scope="windows-fixed-1";
    public string Id=Guid.NewGuid().ToString("N"),Name="",Owner="",ScopeId=Scope,Parent="",Revision="";
    public CaptureKind Kind;
    public bool Admin;
    public DateTime Started=DateTime.UtcNow,Finished=DateTime.UtcNow;
    public readonly Dictionary<string,SnapshotPart> Parts=new Dictionary<string,SnapshotPart>(StringComparer.Ordinal);
    public SnapshotPart Begin(Track group,string source,string label){
        if(Parts.Count>=MaxParts)throw new InvalidDataException("检查范围超过上限，未保存不完整的快照。");
        string key=SnapshotText.Key((int)group+"\0"+source);
        var part=new SnapshotPart(group,key,SnapshotText.Clean(label));Parts.Add(key,part);return part;
    }
    public int Count{get{return Parts.Values.Sum(p=>p.Items.Count);}}
    public int Issues{get{return Parts.Values.Count(p=>!p.Complete);}}
    public string Permission{get{return Admin?"管理员":"普通权限";}}
    public string Role{get{return SnapshotText.Roles[(int)Kind];}}
    public string TimeLabel{get{return SnapshotText.Clock(Started);}}
    public string Caption{get{return Name+"  ·  "+TimeLabel;}}
    public string Incompatible(Snapshot earlier){
        if(earlier==null)return "缺少用于对比的快照。";
        if(earlier.Id==Id)return "请选取两份不同的快照。";
        if(Owner!=earlier.Owner)return "两次记录来自不同的电脑或账户，请使用同一电脑和账户。";
        if(ScopeId!=earlier.ScopeId)return "两次记录的检查范围不同，请使用同一范围重新记录。";
        if(Admin!=earlier.Admin)return "两次权限不同。请用同一账户的"+earlier.Permission+"版本再创建快照。";
        if(earlier.Finished>Started)return "两次检查的时间有重叠，请按时间顺序重新记录。";
        return "";
    }
}
sealed class SnapshotChange {
    public readonly Difference Kind;
    public readonly Track Group;
    public readonly string Section,Reason;
    public readonly SnapshotItem Old,New;
    public readonly int UnknownCount;
    public SnapshotChange(Difference change,SnapshotPart part,SnapshotItem old,SnapshotItem current,string reason="",int count=0){
        Group=part.Group;Section=part.Label;Kind=change;Old=old;New=current;Reason=reason;UnknownCount=count;
    }
    public string Category{get{return SnapshotText.Sections[(int)Group];}}
    public string Status{get{return SnapshotText.Kinds[(int)Kind];}}
    public string Name{get{return (New??Old)==null?Section:(New??Old).Name;}}
    public string Path{get{return (New??Old)==null?"":(New??Old).Location;}}
    public bool HiddenChange{get{return Kind==Difference.Modified&&Old.Detail==New.Detail&&Old.Location==New.Location;}}
    public string Before{get{return Old==null?"":Old.Detail;}}
    public string After{get{return New==null?"":New.Detail;}}
    public string Note{get{
        if(HiddenChange)return "参数或其他未展示的字段发生变化，原始内容未保存。";
        if(Kind==Difference.Uncertain)return Reason+(UnknownCount>0?"。有 "+UnknownCount.ToString("N0")+" 项未计入增减。":"。");
        return Reason;
    }}
    public string Search{get{return Category+" "+Name+" "+Section+" "+Path+" "+(Old==null?"":Old.Location)+" "+Before+" "+After+" "+Note;}}
}
sealed class SnapshotDiff {
    public readonly Snapshot Earlier,Later;
    public readonly List<SnapshotChange> Entries=new List<SnapshotChange>();
    public readonly string Error;
    public SnapshotDiff(Snapshot earlier,Snapshot later){
        Earlier=earlier;Later=later;
        Error=earlier==null?"":later.Incompatible(earlier);
        if(Error!="")return;
        if(earlier==null){
            foreach(var part in later.Parts.Values){
                if(!part.Complete)Entries.Add(new SnapshotChange(Difference.Uncertain,part,null,null,part.Warning));
                foreach(var x in part.Items.Values)Entries.Add(new SnapshotChange(Difference.Present,part,null,x));
            }
        }else{
            foreach(var key in earlier.Parts.Keys.Union(later.Parts.Keys,StringComparer.Ordinal)){
                SnapshotPart old,current;
                earlier.Parts.TryGetValue(key,out old);later.Parts.TryGetValue(key,out current);
                ComparePart(old,current);
            }
        }
        Entries.Sort((a,b)=>{
            int order=a.Kind.CompareTo(b.Kind);
            if(order==0)order=a.Group.CompareTo(b.Group);
            if(order==0)order=StringComparer.CurrentCultureIgnoreCase.Compare(a.Name,b.Name);
            return order==0?Sys.Eq.Compare(a.Path,b.Path):order;
        });
    }
    void ComparePart(SnapshotPart old,SnapshotPart current){
        if(old==null||current==null){
            var only=old??current;
            Entries.Add(new SnapshotChange(Difference.Uncertain,only,null,null,
                (old==null?"上次":"本次")+"没有覆盖此位置，可能是磁盘、账户目录或检查范围发生变化",only.Items.Count));
            return;
        }
        int unknown=0;
        foreach(var item in current.Items.Values){
            SnapshotItem previous;
            if(!old.Items.TryGetValue(item.Id,out previous)){
                if(!old.CouldMiss(item.Id))Entries.Add(new SnapshotChange(Difference.Added,current,null,item));
                else unknown++;
            }else if(previous.Signature!=item.Signature)
                Entries.Add(new SnapshotChange(Difference.Modified,current,previous,item));
        }
        foreach(var item in old.Items.Values){
            if(current.Items.ContainsKey(item.Id))continue;
            if(!current.CouldMiss(item.Id))Entries.Add(new SnapshotChange(Difference.Removed,old,item,null));
            else unknown++;
        }
        if(!old.Complete||!current.Complete){
            string note=String.Join("，",new[]{old.Complete?"":"前次："+old.Warning,current.Complete?"":"本次："+current.Warning}.Where(t=>t!=""));
            Entries.Add(new SnapshotChange(Difference.Uncertain,current,null,null,note,unknown));
        }
    }
    public int Count(Difference kind){return Entries.Count(x=>x.Kind==kind);}
    public int Changes{get{return Entries.Count(x=>x.Kind!=Difference.Uncertain&&x.Kind!=Difference.Present);}}
    public string Summary{get{
        if(Error!="")return Error;
        int gaps=Count(Difference.Uncertain);
        return (Earlier==null?"已记录 "+Later.Count.ToString("N0")+" 项":
            "新增 "+Count(Difference.Added)+"   ·   修改 "+Count(Difference.Modified)+"   ·   移除 "+Count(Difference.Removed))+
            (gaps>0?"   ·   "+gaps+" 个范围未核实":"");
    }}
}
}
