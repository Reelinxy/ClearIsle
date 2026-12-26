using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Threading;

namespace QingLi {
// A presentation preference, never used by scanning, uninstall or cleanup code.
sealed class FocusRules {
    const int Limit=500;
    readonly LocalRecords disk;
    readonly Dictionary<string,Row> muted=new Dictionary<string,Row>(StringComparer.Ordinal);
    string revision="";
    public int Count{get{return muted.Count;}}
    public string Warning{get;private set;}
    public FocusRules(LocalRecords records){disk=records;Warning="";}
    public static string Id(Row row){
        if(row==null)return "";
        if(row.MutedId!="")return row.MutedId;
        if((row.Tags&(Tag.Focus|Tag.App))!=(Tag.Focus|Tag.App)||row.Missing||row.PendingRemoval||
            row.Op!=Op.Info||row.BrowserCheck||row.Backup!=null||row.Area!=null)return "";
        if(!Relations.Available(row)&&row.Kind!="应用包登记")return "";
        string location=Location(row);
        if(location=="")return "";
        string record=row.RegistrySource==null?"":row.RegistrySource.Label;
        // Distinguish applications by exact identity and registered details. A
        // publisher alone must never suppress another program or a new policy.
        return SnapshotText.Key(String.Join("\0",new[]{row.Kind,row.Name,location,record,row.ProgramFile,
            row.Folder,row.Detail,row.Remove==null?"":row.Remove.Exe,row.Remove==null?"":row.Remove.Args}));
    }
    static string Location(Row r){
        if(r.ProgramFile!="")return r.ProgramFile;
        if(r.RegistrySource!=null)return r.RegistrySource.Label;
        if(r.Folder!="")return r.Folder;
        return r.Kind=="应用包登记"?r.Place:"";
    }
    public bool Matches(Row row){return Count!=0&&muted.ContainsKey(Id(row));}
    public IEnumerable<Row> Entries(){return muted.Values.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase);}
    static Row Reminder(string key,string title,string location){
        return new Row{MutedId=key,Tags=Tag.Focus,Kind="已忽略的软件",Name=title,Place=location,Tip="已忽略",
            Why="只从「重点关注」隐藏了当时这条软件记录。重新关注不会更改软件，也不会影响其他项目。",
            Detail="即使原软件已卸载，这条偏好仍可在这里移除。"};
    }
    public void Load(){
        muted.Clear();revision="";Warning="";
        try{
            string version;var data=disk.Open("ignored",out version);
            if(data==null)return;
            using(var buf=new MemoryStream(data,false))using(var r=new BinaryReader(buf,new UTF8Encoding(false,true))){
                if(r.ReadString()!="CIF1")throw new InvalidDataException();
                int n=r.ReadInt32();if(n<0||n>Limit)throw new InvalidDataException();
                for(int i=0;i<n;i++){
                    string key=r.ReadString(),name=r.ReadString(),place=r.ReadString();
                    if(key.Length!=44||name.Length>1600||place.Length>1600)throw new InvalidDataException();
                    muted.Add(key,Reminder(key,name,place));
                }
                if(buf.Position!=buf.Length)throw new InvalidDataException();
            }
            revision=version;
        }catch(Exception ex){
            if(ex is OutOfMemoryException)throw;
            muted.Clear();Warning="未能读取忽略名单，已显示全部关注项。未修改原记录。";
        }
    }
    public void Set(Row app,bool ignore){
        if(Warning!="")throw new IOException(Warning);
        string id=Id(app);if(id==""||app.MutedId!=""&&ignore)throw new IOException("这条记录不能忽略。");
        if(muted.ContainsKey(id)==ignore)return;
        if(ignore&&Count>=Limit)throw new IOException("忽略名单已达到 500 项，请先恢复部分关注项。");
        var next=new Dictionary<string,Row>(muted,StringComparer.Ordinal);
        if(ignore)next.Add(id,Reminder(id,SnapshotText.Clean(app.Name),SnapshotText.Clean(Location(app))));
        else next.Remove(id);
        byte[] data=null;
        if(next.Count>0){
            using(var m=new MemoryStream())using(var w=new BinaryWriter(m,new UTF8Encoding(false,true))){
                w.Write("CIF1");w.Write(next.Count);
                foreach(var item in next.Values){w.Write(item.MutedId);w.Write(item.Name);w.Write(item.Place);}
                w.Flush();data=m.ToArray();
            }
        }
        revision=disk.Write("ignored",data,revision,CancellationToken.None);
        muted.Clear();foreach(var pair in next)muted.Add(pair.Key,pair.Value);
    }
}
}
