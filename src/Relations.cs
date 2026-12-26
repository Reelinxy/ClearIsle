using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.RegularExpressions;

namespace QingLi {
// These immutable findings are deliberately separate from actionable scan rows.
sealed class Relation {
    public readonly int Group,Level;
    public string Name{get;private set;}
    public string Location{get;private set;}
    public string Why{get;private set;}
    public string CopyPath{get;private set;}
    public string Label{get{return Relations.Groups[Group]+"   ·   "+Relations.Levels[Level];}}
    public string Color{get{return Level==0?"#097457":Level==1?"#945508":"#56677C";}}
    public Relation(int group,int level,string name,string where,string why,string copy){
        Group=group;Level=level;Name=Sys.Plain(name);Location=Sys.Plain(where);Why=why;CopyPath=copy;
    }
}
sealed class Relations {
    public static readonly string[] Groups={"运行进程","后台服务","开机启动","计划任务","注册表","快捷方式","配置与缓存"};
    public static readonly string[] Levels={"已确认关联","可能关联","仅供参考"};
    public static bool Available(Row app){
        return app!=null&&(app.Tags&Tag.App)!=0&&(app.Registered||app.Unregistered||app.ProgramFile!=""||app.Remove!=null);
    }
    static readonly string[][] aliases={
        new[]{"360Safe","360安全卫士","360Guard","360Security"},
        new[]{"360se","360se6","360安全浏览器","360browser"},
        new[]{"360chrome","360极速浏览器"},new[]{"360chromex","360极速浏览器X","360browserx"},
        new[]{"Quark","QuarkPC","QuarkBrowser","夸克","夸克浏览器"},
        new[]{"QQ","腾讯QQ","QQNT"},new[]{"WeChat","Weixin","微信"},new[]{"QQBrowser","QQ浏览器"},
        new[]{"chrome","Google Chrome"},new[]{"msedge","Microsoft Edge","Edge"}
    };
    static readonly HashSet<string> shared=new HashSet<string>(new[]{"360","Tencent","Microsoft","Google","Program Files","Program Files (x86)","ProgramData","Programs","Apps","Applications","Software","Users","Desktop","Downloads","Temp","Local","Roaming","AppData","软件","应用","下载","桌面","游戏","安装包"},Sys.Eq);
    static readonly HashSet<string> generic=new HashSet<string>(new[]{"app","update","updater","setup","installer","uninstall","uninst","launcher","client","helper","service","browser","application","main","start","bin","tools","data","default","程序","浏览器"},Sys.Eq);
    readonly Dictionary<string,Relation> items=new Dictionary<string,Relation>(Sys.Eq);
    readonly HashSet<string> names=new HashSet<string>(Sys.Eq);
    readonly HashSet<string> otherDirs=new HashSet<string>(Sys.Eq),otherPrograms=new HashSet<string>(Sys.Eq);
    string main,dir;
    static bool Literal(string p){
        if(String.IsNullOrWhiteSpace(p)||p.Length<4||p.Length>=260||p[1]!=':'||p[2]!='\\'||p.IndexOf(':',2)>=0||p!=Sys.Plain(p))return false;
        try{return Sys.Eq.Equals(Path.GetFullPath(p),p)&&p.Substring(3).Split('\\').All(Sys.ValidName);}catch{return false;}
    }
    static string Stem(string name){return name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?name.Substring(0,name.Length-4):name;}
    static string[] ProductFamily(string name){
        string label=name.Replace(" ","");
        return aliases.FirstOrDefault(a=>a.Any(alias=>Sys.Eq.Equals(alias.Replace(" ",""),label)));
    }
    public static HashSet<string> ProductRoots(Row app){
        // Never infer product ownership from the publisher or a shared suite folder.
        var matches=new HashSet<string>(Sys.Eq);
        string[] keys={Literal(app.ProgramFile)?Path.GetFileNameWithoutExtension(app.ProgramFile):"",
            Literal(app.Folder)?Path.GetFileName(app.Folder):"",app.Name};
        foreach(string key in keys){
            if(String.IsNullOrEmpty(key)||!Useful(key))continue;
            var family=ProductFamily(key)??new[]{key};
            var names=Rules.Paths.Where(p=>!shared.Contains(p)&&family.Contains(p.Split('\\').Last(),Sys.Eq)).ToArray();
            if(names.Length==0)continue;
            if(matches.Count!=0&&!matches.SetEquals(names))return new HashSet<string>(Sys.Eq);
            matches.UnionWith(names);
        }
        return matches;
    }
    static bool Useful(string n){return n.Length>=2&&!shared.Contains(n)&&!generic.Contains(n);}
    void Add(int group,int level,string title,string path,string reason,string key,string copy=null){
        if(String.IsNullOrWhiteSpace(key))return;
        string id=(group==2||group==5?"link":group.ToString())+"|"+key;
        Relation prev;
        if(!items.TryGetValue(id,out prev)||prev.Level>level||prev.Level==level&&prev.Group==5&&group==2)
            items[id]=new Relation(group,level,title,path,reason,copy??key);
    }
    void Inspect(Row r){
        int g;
        switch(r.Kind){
            case "运行进程":g=0;break;
            case "系统服务":case "驱动登记":g=1;break;
            case "启动项":case "启动文件夹":case "失效启动项":g=2;break;
            case "计划任务":case "隐藏任务":g=3;break;
            case "应用路径":case "程序关联":case "浏览器登记":case "厂商注册表":g=4;break;
            case "浏览器缓存":case "厂商目录":case "厂商残留候选":case "疑似卸载残留":g=6;break;
            default:return;
        }
        if(r.Missing||r.Backup!=null)return;
        string target="";
        int level=3;
        foreach(var p in r.Targets??new string[0]){
            if(!Literal(p))continue;
            if(Sys.Eq.Equals(main,p)){target=p;level=0;break;}
            if(dir!=""&&Sys.Inside(p,dir)&&!otherPrograms.Contains(p)&&!otherDirs.Any(x=>Sys.Inside(p,x))){
                target=p;level=1;
            }
        }
        if(level==3){
            // An unrelated known path always beats a similar name.
            if(r.Targets!=null&&r.Targets.Any(x=>!String.IsNullOrEmpty(x)))return;
            if(!names.Contains(Stem(r.Area!=null&&r.Area.Browser!=""?r.Area.Browser:r.Name.Split('\\').Last())))return;
            level=2;
        }
        var spot=r.RegistrySource;
        string key=spot!=null?spot.Label:r.EvidenceSource!=""?r.EvidenceSource:r.Place;
        if(g==0&&level==2)key=r.Name;
        string copy=spot!=null?spot.EditorPath:g==0&&level==2?"":key;
        string label=(r.Kind=="系统服务"||r.Kind=="驱动登记")?r.Kind+" · "+r.Name:r.Name;
        string why=level==0?(g==0?"进程路径与主程序完全相同。":"目标路径与主程序完全相同。"):
            level==1?"目标位于同一安装目录，可能是共享组件。":"仅产品名称或别名相符，无法确认归属。";
        Add(g,level,label,key+(target!=""&&!Sys.Eq.Equals(key,target)?"   →   "+target:""),why,key,copy);
    }
    void Links(Row owner){
        if(owner.Links==null)return;
        foreach(string line in owner.Links){
            string file=ScanLocation.LinkPath(line);
            string target=file==line?owner.ProgramFile:line.Substring(file.Length+"  →  ".Length);
            if(!Literal(file)||!file.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||!Literal(target))continue;
            bool exact=Sys.Eq.Equals(target,main);
            if(!exact&&(dir==""||!Sys.Inside(target,dir)||otherPrograms.Contains(target)||otherDirs.Any(x=>Sys.Inside(target,x))))continue;
            Add(5,exact?0:1,Path.GetFileName(file),file+"   →   "+target,exact?"快捷方式直接指向主程序。":"快捷方式指向同一安装目录中的其他程序。",file);
        }
    }
    void Profiles(){
        string[] sub=names.Contains("WeChat")?new[]{@"Tencent\WeChat",@"Tencent\Weixin"}:
            names.Contains("QQ")?new[]{@"Tencent\QQ",@"Tencent\QQNT"}:new string[0];
        foreach(string root in new[]{Sys.Roam,Sys.Local})foreach(string id in sub){
            if(String.IsNullOrEmpty(root))continue;
            string p=Path.Combine(root,id);
            if(Sys.Safe(p)&&Directory.Exists(p)&&!Sys.Eq.Equals(p,dir))
                Add(6,2,id,p,"当前账户下存在同名目录，未读取其内容。",p);
        }
    }
    public static List<Relation> Find(Row app,IList<Row> rows){
        return new Relations().Build(app,rows);
    }
    List<Relation> Build(Row app,IList<Row> rows){
        if(!Available(app))return new List<Relation>();
        main=Literal(app.ProgramFile)&&!Removal.LooksLike(Path.GetFileName(app.ProgramFile))?app.ProgramFile:"";
        dir=Literal(app.Folder)?app.Folder:"";
        if(dir!=""&&(shared.Contains(Path.GetFileName(dir))||new[]{Sys.PF,Sys.PF86,Sys.Roam,Sys.Local,Sys.Common,Sys.Win,Sys.Env(Environment.SpecialFolder.UserProfile)}.Contains(dir,Sys.Eq)
            ||main!=""&&!Sys.Inside(main,dir)))dir="";
        string stem=main==""?"":Path.GetFileNameWithoutExtension(main);
        var family=ProductFamily(stem)??ProductFamily(app.Name);
        if(family!=null)names.UnionWith(family);
        else foreach(string n in new[]{stem,app.Name})if(Useful(n))names.Add(n);
        foreach(var r in rows){
            if(r==app||!Available(r)||main!=""&&Sys.Eq.Equals(main,r.ProgramFile))continue;
            if(r.ProgramFile!="")otherPrograms.Add(r.ProgramFile);
            if(r.Folder!="")otherDirs.Add(r.Folder);
        }
        if(otherDirs.Contains(dir))dir="";
        if(app.Registered&&app.RegistrySource!=null){
            var spot=app.RegistrySource;
            Add(4,0,"软件卸载登记",spot.Label,"此登记是当前软件条目的来源。",spot.Label,spot.EditorPath);
        }
        foreach(var r in rows){
            if(r!=app)Inspect(r);
            if(Available(r))Links(r);
        }
        Profiles();
        return items.Values.OrderBy(x=>x.Level).ThenBy(x=>x.Group).ThenBy(x=>x.Name).ToList();
    }
}
}
