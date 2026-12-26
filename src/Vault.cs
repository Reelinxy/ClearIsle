using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Security.Principal;

namespace QingLi {
enum Plan { Isolate, Restore, Purge }
class Log {
    public int OK,Fail;
    public long Bytes;
    public Dictionary<Row,string> Blocked=new Dictionary<Row,string>();
    public readonly HashSet<string> Created=new HashSet<string>(Sys.Eq);
    public List<string> Errors=new List<string>();
    public void Bad(string p,string error){Fail++;if(Errors.Count<80)Errors.Add(Sys.Plain(p)+"  ·  "+Sys.Plain(error));}
    public string Summary {get{return "成功 "+OK+" 项  ·  文件 "+Sys.Size(Bytes)+"  ·  跳过或失败 "+Fail+" 项"+(Fail>80?"（仅列前 80 项）":"")+"\r\n\r\n"+String.Join("\r\n",Errors);}}
}
partial class Bundle {
    public string Dir,Name;
    public string LinkFile="";
    public bool Machine;
    public RegSpot Reg;
    public Root Area;
    public List<Piece> Parts;
    public byte[] Data;
    public DateTime Date;
    public static string Base(bool machine){
        return machine?Path.Combine(Sys.PF,"QingLi.Recovery.v1",WindowsIdentity.GetCurrent().User.Value):Path.Combine(Sys.Local,"QingLi.Recovery.v1");
    }
    string Index {get{return Path.Combine(Dir,"record.bin");}}
    string Item(int i){return Path.Combine(Dir,i.ToString("D6")+".bin");}
    static readonly byte[] Salt=Encoding.UTF8.GetBytes("QingLi.Recovery.v1");
    public static bool SameDrive(Root a){return Sys.Eq.Equals(Path.GetPathRoot(a.Path),Path.GetPathRoot(Base(a.Machine)));}
    void Validate(bool existingBackup=false){
        if(!Sys.Eq.Equals(Path.GetDirectoryName(Dir),Whole?FolderBase(Area):Area!=null&&Area.Mode==Mode.Link?LinkRules.Vault(Area):Base(Machine))||!Sys.Safe(Dir)||!IsId(Path.GetFileName(Dir)))throw new IOException("备份目录不安全");
        if(LinkFile!=""){
            if(Area!=null||Reg!=null||Data==null||Data.Length<76||Data.Length>1048576||!BrowserLink.Allowed(LinkFile,Machine))
                throw new IOException("快捷方式备份位置无效。");
            string host;Shortcut.WithoutWebAddress(Data,LinkFile,out host);
        } else if(Reg!=null){
            if(Reg.Machine!=Machine || !Rules.AllowSpot(Reg) || Data==null || Data.Length<8 || Data.Length>18000000)throw new IOException("无效注册表记录");
        } else if(Whole){
            if(Machine!=Area.Machine || !FolderRules.Allowed(Area)||Parts==null||Subdirs==null||
                Parts.Count+Subdirs.Count>10000||Parts.Any(p=>p.Length<0||!FolderRules.FileAllowed(Area,p.Path))||
                Subdirs.Any(d=>!FolderRules.Relative(d))||!Fits(FolderRow()))throw new IOException("目录备份不在允许的范围内");
        } else if(Area==null||Area.Machine!=Machine || !Rules.AllowRoot(Area)||(Area.Mode!=Mode.Link&&!SameDrive(Area))||Parts==null||(Area.Mode==Mode.Link&&Parts.Count!=1)||Parts.Count==0||Parts.Count>100000||Parts.Any(p=>!Rules.AllowFile(Area.Mode,p.Path,existingBackup)||p.Length<0))throw new IOException("文件不在限定清理范围");
    }
    static bool IsId(string s){Guid g;return Guid.TryParseExact(s,"N",out g);}
    static void Ensure(string dir){
        if(!Sys.Safe(dir,true)||dir.Length>=235)throw new IOException("目录不可用或含链接");
        Directory.CreateDirectory(dir);
        if(!Sys.Safe(dir))throw new IOException("目录不安全");
    }
    byte[] Encode(){
        using(var m=new MemoryStream())using(var w=new BinaryWriter(m,new UTF8Encoding(false,true))){
            w.Write(LinkFile!=""?"QL3":Whole?"QL2":"QL1");w.Write(Path.GetFileName(Dir));w.Write(Machine);w.Write(Date.ToBinary());w.Write(Name);w.Write(Reg!=null);
            if(LinkFile!=""){
                w.Write(LinkFile);w.Write(Data.Length);w.Write(Data);
            }else if(Reg!=null){
                w.Write(Reg.Wow);w.Write(Reg.Key);w.Write(Reg.Value??"");w.Write(Data.Length);w.Write(Data);
            }else{
                w.Write(Area.Path);w.Write((int)Area.Mode);w.Write(Parts.Count);
                foreach(Piece p in Parts){w.Write(p.Path);w.Write(p.Length);w.Write(p.Time);}
                if(Whole){w.Write(Subdirs.Count);foreach(string d in Subdirs)w.Write(d);}
            }
            w.Flush();return m.ToArray();
        }
    }
    void Save(){
        Ensure(Dir);Validate();
        byte[] raw=Encode();
        if(raw.Length>30000000)throw new IOException("备份过大");
        var data=ProtectedData.Protect(raw,Salt,DataProtectionScope.CurrentUser);
        using(var fs=new FileStream(Index,FileMode.CreateNew,FileAccess.Write,FileShare.None)){fs.Write(data,0,data.Length);fs.Flush(true);}
        if(!Read(Dir,Machine).Encode().SequenceEqual(raw))throw new IOException("备份回读失败");
    }
    static Bundle Read(string dir,bool machine){
        var b=new Bundle{Dir=dir,Machine=machine};
        if(!Sys.Safe(b.Index) || new FileInfo(b.Index).Length>32000000)throw new IOException("无法读取备份或文件过大");
        byte[] raw=ProtectedData.Unprotect(File.ReadAllBytes(b.Index),Salt,DataProtectionScope.CurrentUser);
        using(var rd=new BinaryReader(new MemoryStream(raw),new UTF8Encoding(false,true))){
            string version=rd.ReadString();
            if((version!="QL1"&&version!="QL2"&&version!="QL3")||rd.ReadString()!=Path.GetFileName(dir)||rd.ReadBoolean()!=machine)throw new IOException("记录来源不一致");
            b.Date=DateTime.FromBinary(rd.ReadInt64());b.Name=rd.ReadString();
            bool hasReg=rd.ReadBoolean();
            if(version=="QL3"){
                if(hasReg)throw new IOException("备份标记不一致。");
                b.LinkFile=rd.ReadString();int count=rd.ReadInt32();
                if(b.LinkFile==""||count<76||count>1048576)throw new IOException("无效的快捷方式备份。");
                b.Data=rd.ReadBytes(count);if(b.Data.Length!=count)throw new IOException("备份不完整。");
            }else if(hasReg){
                b.Reg=new RegSpot(machine,rd.ReadBoolean(),rd.ReadString(),rd.ReadString());
                if(b.Reg.Value=="")b.Reg.Value=null;
                int n=rd.ReadInt32();if(n<8||n>18000000)throw new IOException("备份长度错误");
                b.Data=rd.ReadBytes(n);if(n!=b.Data.Length)throw new IOException("记录不完整");
            }else{
                b.Area=new Root(rd.ReadString(),b.Name,(Mode)rd.ReadInt32(),machine);
                int n=rd.ReadInt32();if(n<0||(n==0&&!b.Whole)||n>100000)throw new IOException("数量无效");
                b.Parts=new List<Piece>(n);
                for(int i=0;i<n;i++)b.Parts.Add(new Piece(rd.ReadString(),rd.ReadInt64(),rd.ReadInt64()));
            }
            if(b.Whole!=(version=="QL2"))throw new IOException("目录备份版本不匹配");
            if(b.Whole){
                int n=rd.ReadInt32();if(n<0||n>10000)throw new IOException("子目录数量异常");
                b.Subdirs=new List<string>();for(int i=0;i<n;i++)b.Subdirs.Add(rd.ReadString());
            }
            if(rd.BaseStream.Position!=raw.Length)throw new IOException("额外数据");
        }
        b.Validate(true);return b;
    }
    Row ToRow(){
        var r=new Row{Op=Op.Stored,Backup=this,Name=Name,Tags=Tag.Vault,SystemWide=Machine,Stamp=Date.ToLocalTime().ToString("MM-dd HH:mm"),Detail="备份位置  "+Dir};
        if(LinkFile!=""){
            r.Kind="网址修复备份";r.Place=LinkFile;r.Why="恢复会放回原快捷方式附带的网址。若文件有其他改动，将跳过并保留备份。";
        }else if(Reg!=null){r.Kind="注册表备份";r.Place=Reg.Label;r.Why="恢复会重新创建此项。永久删除备份后将无法通过本工具恢复。";}
        else if(Whole){
            if(!Sys.Safe(Tree)||!Directory.Exists(Tree))throw new IOException("未找到已隔离的目录，请核对备份位置。");
            r.Kind="目录隔离";r.Place=Area.Path;r.Parts=Parts;r.Subdirs=Subdirs;r.Bytes=Parts.Sum(p=>p.Length);
            r.Why="已将整个文件夹移出原位置。恢复不会覆盖同名目录。永久删除将清除隔离的文件及文件夹。";
        }
        else{
            var live=new HashSet<string>(Directory.GetFiles(Dir).Select(p=>Path.GetFileName(p)),Sys.Eq);
            r.Parts=Parts.Where((p,i)=>live.Contains(Path.GetFileName(Item(i)))).ToList();
            r.Kind="文件隔离";r.Place=Area.Path;r.Bytes=r.Parts.Sum(p=>p.Length);
            if(Area.Mode==Mode.Link){r.Kind="快捷方式隔离";r.Place=Path.Combine(Area.Path,Parts[0].Path);}
            r.Why="隔离区中有 "+r.Parts.Count+" 个文件。恢复不会覆盖同名文件。永久删除才会释放空间。";
        }
        return r;
    }
    public static List<Row> Inventory(Action<string,string> warn){
        var rows=new List<Row>();
        foreach(string folder in AllBases()){
            bool machine=!Sys.Eq.Equals(folder,Base(false))&&!Sys.Eq.Equals(Path.GetFileName(folder),"personal");
            try{
                if(!Directory.Exists(folder))continue;
                if(!Sys.Safe(folder))throw new IOException("无法验证备份目录");
                foreach(string d in Directory.GetDirectories(folder)){
                    if(!IsId(Path.GetFileName(d)))continue;
                    try{rows.Add(Read(d,machine).ToRow());}catch(Exception e){warn(d,e.Message);}
                }
            }catch(Exception e){warn(folder,e.Message);}
        }
        return rows.OrderByDescending(r=>r.Backup.Date).ToList();
    }
    static Bundle Prepare(Row r){
        var b=new Bundle{Date=DateTime.Now,Dir=Path.Combine(r.Whole?FolderBase(r.Area):r.Broken?LinkRules.Vault(r.Area):Base(r.SystemWide),Guid.NewGuid().ToString("N")),Machine=r.SystemWide,Name=r.Name,Area=r.Area,Reg=r.Reg,Parts=r.Parts,Subdirs=r.Subdirs};
        if(r.Op==Op.BrowserLink){
            BrowserAudit.RequirePersonal();
            b.LinkFile=r.Place;
            b.Data=BrowserLink.Inspect(r.Place,Shortcut.Read(r.Place),r.BrowserHost,r.SystemWide);
            if(RegWork.Hash(b.Data)!=r.Hash)throw new IOException("快捷方式已变化，请复查后再处理。");
        }
        if(r.Broken)LinkRules.Check(r,false);
        if(r.Whole)FolderRules.Verify(r,r.Area.Path,System.Threading.CancellationToken.None,true,false);
        if(b.Reg!=null){
            RegWork.CheckTarget(r.Reg);
            b.Data=RegWork.Capture(r.Reg);
            if(RegWork.Hash(b.Data)!=r.Hash)throw new IOException("注册表已变化，请重扫");
        }
        b.Save();
        return b;
    }
    void Forget(){
        if(!Sys.Safe(Index)||Directory.GetFileSystemEntries(Dir).Length!=1)throw new IOException("隔离区尚有文件，保留索引");
        File.Delete(Index);Directory.Delete(Dir,false);
    }
    public static void ProcessBatch(IList<Row> picked,Plan plan,IList<Row> snapshot,Log log,List<Row> changed,Action<int,string> report){
        if(plan==Plan.Isolate)
            log.Blocked=new Scanner((n,s)=>{},System.Threading.CancellationToken.None).Recheck(picked,snapshot);
        for(int i=0;i<picked.Count;i++){
            Row item=picked[i];
            report(i*100/picked.Count,"正在处理 "+(i+1)+" / "+picked.Count);
            string reason;
            if(log.Blocked.TryGetValue(item,out reason)){log.Bad(item.Place,reason);continue;}
            int before=log.OK;
            Process(item,plan,log,(n,m)=>report((int)(100.0*(i+(double)n/Math.Max(1,m))/picked.Count),"文件 "+n+" / "+m));
            if(log.OK>before)changed.Add(item);
        }
    }
    public static void Process(Row r,Plan plan,Log log,Action<int,int> progress){
        try{
            if(!r.Can || (plan==Plan.Isolate)==(r.Backup!=null))throw new IOException("权限不足或操作无效");
            Bundle b=plan==Plan.Isolate?Prepare(r):Read(r.Backup.Dir,r.SystemWide);
            if(plan!=Plan.Isolate && !b.Encode().SequenceEqual(r.Backup.Encode()))throw new IOException("记录已变化，请重扫");
            int before=log.OK;
            try{ProcessVerified(r,plan,log,progress,b);}
            finally{if(plan==Plan.Isolate&&log.OK>before)log.Created.Add(b.Dir);}
        }catch(Exception e){log.Bad(r.Place,e.Message);}
    }
    static void ProcessVerified(Row r,Plan plan,Log log,Action<int,int> progress,Bundle b){
            if(b.LinkFile!=""){
                if(plan!=Plan.Purge)BrowserLink.Apply(b.LinkFile,b.Machine,b.Data,plan==Plan.Restore);
                if(plan!=Plan.Isolate)b.Forget();
                log.OK++;return;
            }
            if(b.Whole){b.ProcessTree(r,plan,log,progress);return;}
            if(b.Reg!=null){
                if(plan==Plan.Isolate)RegWork.Remove(b.Reg,b.Data);
                else {
                    if(plan==Plan.Restore)RegWork.Restore(b.Reg,b.Data);
                    b.Forget();
                }
                log.OK++;return;
            }
            var staged=plan==Plan.Isolate?null:new HashSet<string>(Directory.GetFiles(b.Dir),Sys.Eq);
            int ok=0;
            for(int i=0;i<b.Parts.Count;i++){
                Piece p=b.Parts[i];string file=b.Item(i);
                if(i%100==0)progress(i,b.Parts.Count);
                if(staged!=null&&!staged.Contains(file))continue;
                string original=Path.Combine(b.Area.Path,p.Path);
                try{
                    if(!Sys.Inside(original,b.Area.Path) || !Sys.Fixed(original))throw new IOException("路径越界");
                    if(plan==Plan.Isolate){if(r.Broken)LinkRules.Check(r,false);MoveFile.Change(original,file,p);}
                    if(plan==Plan.Restore){Ensure(Path.GetDirectoryName(original));MoveFile.Change(file,original,p);}
                    if(plan==Plan.Purge)MoveFile.Change(file,null,p);
                    log.OK++;ok++;log.Bytes+=p.Length;
                }catch(Exception e){log.Bad(original,e.Message);}
            }
            if((plan!=Plan.Isolate || ok==0) && Directory.GetFileSystemEntries(b.Dir).Length==1)b.Forget();
    }
}
}
