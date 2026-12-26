using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Diagnostics;

namespace QingLi {
sealed class SpaceEntry {
    public readonly string PathName;
    public readonly bool Folder;
    public long Bytes,Files;
    public SpaceEntry(string path,bool dir){PathName=path;Folder=dir;}
    public string Label{get{return Sys.Plain(Path.GetFileName(PathName));}}
}

// Count directory entries by logical length without reading file contents.
// No recursive deletion, shell activation, link traversal or persistent index.
sealed class SpaceReport {
    internal const int Limit=100;
    public readonly List<SpaceEntry> Items=new List<SpaceEntry>(),Largest=new List<SpaceEntry>();
    public readonly List<string> Examples=new List<string>();
    public long Bytes,Files,Directories,Direct,Ignored,Errors;
    public string Location;
    static readonly HashSet<string> skip=new HashSet<string>(new[]{"Windows","Windows.old","WindowsApps","System Volume Information",
        "$Recycle.Bin","Recovery","QingLi.Recovery.v1","pagefile.sys","swapfile.sys","hiberfil.sys","DumpStack.log.tmp"},Sys.Eq);
    const FileAttributes Excluded=FileAttributes.Offline|FileAttributes.ReparsePoint|(FileAttributes)0x40000|(FileAttributes)0x400000;
    static void Keep(List<SpaceEntry> list,SpaceEntry item){
        if(list.Count==Limit&&item.Bytes<=list[Limit-1].Bytes)return;
        int i=list.Count;
        while(i>0&&list[i-1].Bytes<item.Bytes)i--;
        list.Insert(i,item);
        if(list.Count>Limit)list.RemoveAt(Limit);
    }
    void Unreadable(string path){
        Errors++;if(Examples.Count<8)Examples.Add(Sys.Plain(path));
    }
    public string Counts {get{return Files.ToString("N0")+" 个文件  ·  "+Directories.ToString("N0")+" 个目录";}}
    public string Notes {get{return "跳过 "+Ignored.ToString("N0")+" 项  ·  无法读取 "+Errors.ToString("N0")+" 处";}}
    public static SpaceReport Analyze(string path,CancellationToken token,Action<string> progress){
        token.ThrowIfCancellationRequested();
        var r=new SpaceReport{Location=new ScanLocation(path,true).PathName};
        var watch=Stopwatch.StartNew();
        r.Visit(r.Location,null,token,()=>{
            if(watch.ElapsedMilliseconds<230)return;
            if(progress!=null)progress(r.Counts+"  ·  "+Sys.Size(r.Bytes));watch.Restart();
        });
        token.ThrowIfCancellationRequested();
        return r;
    }
    // Maximum path length bounds the recursion depth, while both lists are capped.
    void Visit(string dir,SpaceEntry group,CancellationToken token,Action tick){
        token.ThrowIfCancellationRequested();
        try{
            if(dir.Length>247){Unreadable(dir);return;}
            if((File.GetAttributes(dir)&Excluded)!=0){Ignored++;return;}
            Directories++;
            foreach(var item in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                token.ThrowIfCancellationRequested();tick();
                try{
                    if((item.Attributes&Excluded)!=0||skip.Contains(item.Name)||LocalRecords.IsPrivatePath(item.FullName)||Sys.Eq.Equals(item.FullName,Sys.Win)){
                        Ignored++;continue;
                    }
                    if(item.FullName.Length>=260){Unreadable(item.FullName);continue;}
                    if(item is DirectoryInfo){
                        var child=group??new SpaceEntry(item.FullName,true);
                        Visit(item.FullName,child,token,tick);
                        if(group==null){Direct++;Keep(Items,child);}
                    }else{
                        long length=((FileInfo)item).Length;
                        Files++;Bytes+=length;
                        if(group!=null){group.Files++;group.Bytes+=length;}
                        if(group==null||Largest.Count<Limit||length>Largest[Limit-1].Bytes){
                            var file=new SpaceEntry(item.FullName,false){Bytes=length,Files=1};
                            if(group==null){Direct++;Keep(Items,file);}
                            Keep(Largest,file);
                        }
                    }
                }catch(OperationCanceledException){throw;}
                catch(IOException){Unreadable(item.FullName);}
                catch(UnauthorizedAccessException){Unreadable(item.FullName);}
                catch(System.Security.SecurityException){Unreadable(item.FullName);}
            }
        }catch(OperationCanceledException){throw;}
        catch(IOException){if(group==null)throw;Unreadable(dir);}
        catch(UnauthorizedAccessException){if(group==null)throw;Unreadable(dir);}
        catch(System.Security.SecurityException){if(group==null)throw;Unreadable(dir);}
    }
}
}
