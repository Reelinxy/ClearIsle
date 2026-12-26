using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace QingLi {
// Only explicit user actions write here. Keep these files separate from both the
// portable program directory and the vault, and protect each file for this user.
sealed class LocalRecords {
    public readonly string Folder;
    public static readonly string Owner=OwnerKey();
    const int MaxBytes=16*1024*1024;
    static string OwnerKey(){
        using(var user=WindowsIdentity.GetCurrent())
            return SnapshotText.Key(Environment.MachineName+"\0"+user.User.Value);
    }
    public LocalRecords():this(Sys.Local){}
    internal LocalRecords(string parent){Folder=Path.Combine(parent,"ClearIsle","Records");}
    static readonly string PrivateRoot=Path.Combine(Sys.Local,"ClearIsle");
    public static bool IsPrivatePath(string path){
        return !String.IsNullOrEmpty(path)&&(Sys.Eq.Equals(PrivateRoot,path)||Sys.Inside(path,PrivateRoot));
    }
    internal static bool IsId(string s){
        Guid id;return s!=null&&Guid.TryParseExact(s,"N",out id)&&s==id.ToString("N");
    }
    public string RecordPath(string id){
        if(id!="ignored"&&!IsId(id))throw new InvalidDataException("记录编号不正确。");
        return Path.Combine(Folder,id+(id=="ignored"?".bin":".cis"));
    }
    bool Ready(bool create){
        if(Folder.Length>198||!Sys.Safe(Folder,true))throw new IOException("本地数据目录不可用，可能包含链接或路径过长。");
        if(!Directory.Exists(Folder)){
            if(!create)return false;
            Directory.CreateDirectory(Folder);
        }
        if(!Sys.Safe(Folder))throw new IOException("本地数据目录已变化。");
        return true;
    }
    public IEnumerable<string> Ids(){
        if(!Ready(false))return Enumerable.Empty<string>();
        return Directory.EnumerateFiles(Folder,"*.cis").Where(p=>Sys.Eq.Equals(Path.GetExtension(p),".cis"))
            .Select(p=>Path.GetFileNameWithoutExtension(p)).Where(IsId);
    }
    static byte[] Context(string id){return Encoding.UTF8.GetBytes("ClearIsle/records/1/"+Owner+"/"+id);}
    static byte[] ReadBounded(string path){
        if(!Sys.Safe(path)||(File.GetAttributes(path)&(FileAttributes.System|FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)
            throw new IOException("记录不可读取或包含链接。");
        MoveFile.VerifyLeaf(path);
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var rd=new BinaryReader(stream)){
            if(stream.Length<16||stream.Length>MaxBytes+65536)throw new IOException("记录长度异常。");
            int expected=(int)stream.Length;var data=rd.ReadBytes(expected);
            if(data.Length!=expected)throw new IOException("记录不完整。");
            return data;
        }
    }
    public byte[] Open(string id,out string revision){
        string path=RecordPath(id);revision="";
        if(!Ready(false))return null;
        try{File.GetAttributes(path);}catch(FileNotFoundException){return null;}
        byte[] blob=ReadBounded(path);
        byte[] clear=ProtectedData.Unprotect(blob,Context(id),DataProtectionScope.CurrentUser);
        if(clear.Length>MaxBytes)throw new IOException("记录过大。");
        revision=RegWork.Hash(blob);
        return clear;
    }
    // Optimistic revision checks prevent an earlier window from silently
    // replacing a later edit. The writer holds the lock across the limit check.
    public string Write(string id,byte[] data,string expected,CancellationToken cancel,Action validate=null){
        string dest=RecordPath(id);
        if(data!=null&&data.Length>MaxBytes)throw new IOException("记录超过 16 MB，未写入。");
        if(data==null&&String.IsNullOrEmpty(expected))throw new IOException("只允许删除已核对的记录。");
        cancel.ThrowIfCancellationRequested();
        if(!Ready(data!=null))throw new IOException("记录已不存在，请刷新。");
        string guard=Path.Combine(Folder,"write.lock");
        if(!Sys.Safe(guard,true))throw new IOException("记录目录包含链接。");
        using(var reservation=new FileStream(guard,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
            cancel.ThrowIfCancellationRequested();
            if(!Sys.Safe(dest,true))throw new IOException("目标位置含有链接。");
            if(validate!=null)validate();
            bool replace=!String.IsNullOrEmpty(expected);
            if(replace){
                if(expected!=RegWork.Hash(ReadBounded(dest)))throw new IOException("此记录已经变化，请刷新后重试。");
            }else if(File.Exists(dest))throw new IOException("此记录已存在，请刷新后重试。");
            if(data==null){
                cancel.ThrowIfCancellationRequested();
                File.Delete(dest);return "";
            }
            byte[] blob=ProtectedData.Protect(data,Context(id),DataProtectionScope.CurrentUser);
            string tmp=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
            bool created=false;
            try{
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    created=true;f.Write(blob,0,blob.Length);f.Flush(true);
                }
                if(!ReadBounded(tmp).SequenceEqual(blob))throw new IOException("本地记录写入校验失败。");
                cancel.ThrowIfCancellationRequested();
                if(!Sys.Safe(dest,true))throw new IOException("记录位置已变化。");
                if(replace){
                    if(expected!=RegWork.Hash(ReadBounded(dest)))throw new IOException("此记录已经变化，请刷新后重试。");
                    File.Replace(tmp,dest,null);
                }else File.Move(tmp,dest);
                created=false;
                return RegWork.Hash(blob);
            }finally{
                if(created&&Sys.Safe(tmp))try{File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}

sealed class SnapshotInfo {
    public readonly string Id,Name,Revision,Parent,Scope;
    public readonly DateTime Started,Finished;
    public readonly CaptureKind Kind;
    public readonly bool Admin;
    public readonly int Count,Issues;
    public SnapshotInfo(Snapshot snap,int count,int issues){
        Id=snap.Id;Name=snap.Name;Revision=snap.Revision;Started=snap.Started;Finished=snap.Finished;
        Admin=snap.Admin;Parent=snap.Parent;Kind=snap.Kind;Count=count;Issues=issues;Scope=snap.ScopeId;
    }
    public string Title{get{return Name;}}
    public string Stamp{get{return Started.ToLocalTime().ToString("MM-dd  HH:mm:ss");}}
    public string FullDate{get{return SnapshotText.Clock(Started);}}
    public string Role{get{return SnapshotText.Roles[(int)Kind];}}
    public string Permission{get{return Admin?"管理员":"普通权限";}}
    public string Caption{get{return Name+"  ·  "+Stamp;}}
    public string Detail{get{return Permission+"  ·  "+Count.ToString("N0")+" 项"+(Issues>0?"  ·  未完整":"");}}
    public string Hint{get{return FullDate+"   "+Role+"\n"+Name+"\n"+Detail;}}
    public override string ToString(){return Caption;}
    public bool Compatible(SnapshotInfo earlier){
        return earlier!=null&&earlier.Id!=Id&&Scope==earlier.Scope&&Admin==earlier.Admin&&Started>=earlier.Finished;
    }
}
sealed class SnapshotCatalog {
    public readonly List<SnapshotInfo> List=new List<SnapshotInfo>();
    public int Unreadable;
    public string Notice{get{return Unreadable==0?"":"有 "+Unreadable+" 份记录无法读取，已保留原文件。";}}
}
sealed class SnapshotStore {
    public const int Limit=30;
    readonly LocalRecords disk;
    public SnapshotStore(LocalRecords records){disk=records;}
    public string Folder{get{return disk.Folder;}}
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    static void Check(bool ok){if(!ok)throw new InvalidDataException("快照格式不一致或内容损坏。");}
    static int Bound(int n,int max){Check(n>=0&&n<=max);return n;}
    static string Text(BinaryReader r,int max=1600){
        string value=r.ReadString();Check(value.Length<=max);return value;
    }
    static string Digest(BinaryReader r){string s=Text(r,44);Check(s.Length==44);return s;}
    static void Validate(Snapshot s){
        Check(LocalRecords.IsId(s.Id)&&s.Owner==LocalRecords.Owner&&s.ScopeId.Length>0&&s.ScopeId.Length<=80&&s.Name==SnapshotText.Name(s.Name));
        Check(s.Finished>=s.Started&&s.Started.Kind==DateTimeKind.Utc&&s.Finished.Kind==DateTimeKind.Utc);
        Check((int)s.Kind>=0&&(int)s.Kind<SnapshotText.Roles.Length);
        Check(s.Kind==CaptureKind.After?LocalRecords.IsId(s.Parent)&&s.Parent!=s.Id:s.Parent=="");
    }
    static byte[] Encode(Snapshot s){
        Validate(s);
        if(s.Count==0||s.Parts.Count==0)throw new IOException("未能读取有效项目，没有保存空快照。");
        if(s.Count>Snapshot.MaxItems||s.Parts.Count>Snapshot.MaxParts)throw new IOException("记录超出快照容量，未写入。");
        using(var buf=new MemoryStream())using(var w=new BinaryWriter(buf,Utf8)){
            w.Write("CIS1");w.Write(s.Id);w.Write(s.Owner);w.Write(s.ScopeId);w.Write(s.Name);
            w.Write(s.Started.Ticks);w.Write(s.Finished.Ticks);w.Write(s.Admin);w.Write((byte)s.Kind);w.Write(s.Parent);
            w.Write(s.Count);w.Write(s.Issues);w.Write(s.Parts.Count);
            foreach(var part in s.Parts.Values){
                w.Write((byte)part.Group);w.Write(part.Key);w.Write(part.Label);
                w.Write(part.Warning);w.Write(part.Skipped);w.Write(part.BlockAll);
                w.Write(part.Unreadable.Count);foreach(string key in part.Unreadable)w.Write(key);
                w.Write(part.Items.Count);
                foreach(var item in part.Items.Values){
                    w.Write(item.Id);w.Write(item.Name);w.Write(item.Location);w.Write(item.Summary);w.Write(item.Signature);
                    if(buf.Length>16*1024*1024)throw new IOException("快照过大，未写入。");
                }
            }
            w.Flush();return buf.ToArray();
        }
    }
    Snapshot Read(string id,string revision,bool header,out SnapshotInfo info){
        string actual;byte[] buf=disk.Open(id,out actual);
        if(buf==null||revision!=null&&actual!=revision)throw new IOException("快照已被移动或修改，请刷新。");
        using(var mem=new MemoryStream(buf,false))using(var r=new BinaryReader(mem,Utf8)){
            Check(Text(r,4)=="CIS1"&&Text(r,32)==id);
            var s=new Snapshot{Id=id,Revision=actual,Owner=Digest(r),ScopeId=Text(r,80),Name=Text(r,60),
                Started=new DateTime(r.ReadInt64(),DateTimeKind.Utc),Finished=new DateTime(r.ReadInt64(),DateTimeKind.Utc),
                Admin=r.ReadBoolean(),Kind=(CaptureKind)r.ReadByte(),Parent=Text(r,32)};
            Validate(s);
            int count=Bound(r.ReadInt32(),Snapshot.MaxItems),issues=Bound(r.ReadInt32(),Snapshot.MaxParts),parts=Bound(r.ReadInt32(),Snapshot.MaxParts);
            Check(count>0&&parts>0&&issues<=parts);
            info=new SnapshotInfo(s,count,issues);
            if(header)return s;
            int total=0;
            for(int idx=0;idx<parts;idx++){
                var group=(Track)Bound(r.ReadByte(),SnapshotText.Sections.Length-1);
                var part=new SnapshotPart(group,Digest(r),Text(r)){Warning=Text(r),Skipped=Bound(r.ReadInt32(),Int32.MaxValue)};
                part.BlockAll=r.ReadBoolean();
                int missing=Bound(r.ReadInt32(),Snapshot.MaxItems);
                for(int j=0;j<missing;j++)Check(part.Unreadable.Add(Digest(r)));
                Check(part.Complete?(!part.BlockAll&&missing==0):(part.BlockAll||missing>0));
                s.Parts.Add(part.Key,part);
                int entries=Bound(r.ReadInt32(),Snapshot.MaxItems);
                total+=entries;Check(total<=count);
                for(int j=0;j<entries;j++){
                    var item=new SnapshotItem(Digest(r),Text(r),Text(r),Text(r),Digest(r));
                    part.Items.Add(item.Id,item);
                }
            }
            Check(s.Count==count&&s.Issues==issues&&mem.Position==mem.Length);
            return s;
        }
    }
    public SnapshotCatalog List(){
        var result=new SnapshotCatalog();
        foreach(string id in disk.Ids().Take(Limit+1)){
            try{SnapshotInfo info;Read(id,null,true,out info);result.List.Add(info);}
            catch(Exception ex){
                if(ex is OutOfMemoryException)throw;
                result.Unreadable++;
            }
        }
        result.List.Sort((x,y)=>y.Started.CompareTo(x.Started));
        return result;
    }
    public Snapshot Load(SnapshotInfo info){
        SnapshotInfo unused;return Read(info.Id,info.Revision,false,out unused);
    }
    public SnapshotInfo Save(Snapshot s,CancellationToken cancel){
        cancel.ThrowIfCancellationRequested();
        if(s.Revision!="")throw new IOException("本快照已有记录，请使用新的采集结果。");
        byte[] bytes=Encode(s);
        s.Revision=disk.Write(s.Id,bytes,"",cancel,delegate{
            if(disk.Ids().Take(Limit).Count()>=Limit)throw new IOException("已达 30 份上限。请先删除不需要的快照，不会自动覆盖旧记录。");
            if(s.Kind==CaptureKind.After){
                SnapshotInfo before;Read(s.Parent,null,true,out before);
                if(before.Kind!=CaptureKind.Before||!new SnapshotInfo(s,s.Count,s.Issues).Compatible(before))
                    throw new IOException("请用与安装前相同的权限和检查范围重新记录。");
            }
        });
        return new SnapshotInfo(s,s.Count,s.Issues);
    }
    public SnapshotInfo Rename(SnapshotInfo info,string name){
        var s=Load(info);s.Name=SnapshotText.Name(name);
        s.Revision=disk.Write(s.Id,Encode(s),info.Revision,CancellationToken.None);
        return new SnapshotInfo(s,s.Count,s.Issues);
    }
    public void Delete(SnapshotInfo info){
        Load(info);disk.Write(info.Id,null,info.Revision,CancellationToken.None);
    }
}
}
