using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace QingLi {
// Only literal local paths are accepted. Text from a drop or the clipboard is
// never a command line, a shell namespace, a URL, or an expandable variable.
sealed class ScanLocation {
    public readonly string PathName;
    public readonly bool DirectoryTarget;
    public ScanLocation(string input,bool directoryOnly){
        string value=(input??"").Trim();
        if(value.Length>1&&value.StartsWith("\"")&&value.EndsWith("\""))
            value=value.Substring(1,value.Length-2);
        value=value.Replace('/','\\').TrimEnd('\\');
        if(Regex.IsMatch(value,@"^[A-Za-z]:$"))value+="\\";
        if(value.Length>247||!Sys.Fixed(value)||!Sys.Safe(value))
            throw new IOException("请输入本地固定盘的完整路径。网络位置、目录链接和不可访问的路径不支持扫描。");
        if(value.IndexOfAny(new[]{'\r','\n','\t'})>=0||LocalRecords.IsPrivatePath(value)||Sys.Eq.Equals(value,Sys.Win)||Sys.Inside(value,Sys.Win)||
            Regex.IsMatch(value,@"\\(WindowsApps|Windows\.old|System Volume Information|\$Recycle\.Bin|Recovery|QingLi\.Recovery\.v1)(?:\\|$)",RegexOptions.IgnoreCase))
            throw new IOException("此目录属于系统、恢复区或隔离区。请选择软件所在的位置。");
        var attrs=File.GetAttributes(value);
        if((attrs&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)
            throw new IOException("请先确认该文件或文件夹在本机可用。");
        DirectoryTarget=(attrs&FileAttributes.Directory)!=0;
        if(!DirectoryTarget&&(directoryOnly||!new[]{".exe",".lnk"}.Contains(Path.GetExtension(value),Sys.Eq)))
            throw new IOException(directoryOnly?"请选择一个文件夹或盘符。":"请选择文件夹、盘符、.exe 或 .lnk 文件。");
        PathName=value;
    }
    public bool Covers(string file){
        return !String.IsNullOrEmpty(file)&&(Sys.Eq.Equals(file,PathName)||DirectoryTarget&&Sys.Inside(file,PathName));
    }
    public static string LinkPath(string line){
        int at=line.IndexOf("  →  ",StringComparison.Ordinal);
        return at<0?line:line.Substring(0,at);
    }
    public bool Contains(Row r){
        if(r.Kind=="浏览器快捷方式")return Covers(r.Place);
        if((r.Tags&Tag.App)==0)return false;
        return Covers(r.ProgramFile)||Covers(r.Folder)||Covers(r.Place)
            ||r.Remove!=null&&Covers(r.Remove.Exe)||r.Links!=null&&r.Links.Any(line=>Covers(LinkPath(line)));
    }
}

sealed class LocationResults {
    public ScanLocation Scope;
    public List<Row> Rows;
    public int Found,Skipped,Deselected,Directories;
    public string Summary {get{
        return "检查 "+Directories.ToString("N0")+" 个目录，"+Found.ToString("N0")+" 个相关项目"+
            (Skipped>0?"，有 "+Skipped.ToString("N0")+" 处未能完整解析":"")+(Deselected>0?"，已取消 "+Deselected+" 个变化项目的勾选":"")+"。";
    }}
}

partial class Scanner {
    public LocationResults AtLocation(List<Row> previous,ScanLocation scope){
        Check();full=true;
        status(5,"核对软件卸载登记");
        EachHive(Apps);
        Check();
        string path=scope.PathName;
        status(40,"正在查找软件和快捷方式");
        if(scope.DirectoryTarget)Walk(path,int.MaxValue,false);
        else if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)){
            LinkFile(path);
            if(links.Count==0&&!rows.Any(r=>Sys.Eq.Equals(r.Place,path))){
                Add(new Row{Tags=Tag.App,Kind="快捷方式",Name=Sys.Plain(ShortName(path)),Place=path,Folder=DirOf(path),
                    Tip="未解析",Why="无法确认目标是本地 EXE。可能是应用入口、网址或系统快捷方式，未运行或更改它。"});
            }
        }else{
            var dir=DirOf(path);
            if(Removal.LooksLike(Path.GetFileName(path))){
                if(!rows.Any(x=>x.Remove!=null&&Sys.Eq.Equals(x.Remove.Exe,path)))
                    Add(new Row{Tags=Tag.App,Name=ShortName(path),Place=path,Folder=dir,Kind="独立卸载器",Tip="需核对",
                        Why="这是一个可能的卸载程序。请扫描它的安装目录以匹配主程序。"});
            }else{
                var uninstallers=new List<string>();
                if(Dedicated(dir)){
                    try{uninstallers.AddRange(Directory.EnumerateFiles(dir,"*.exe")
                        .Where(p=>Removal.LooksLike(Path.GetFileName(p))&&Removal.RealFile(p)).Take(3));}
                    catch(Exception){denied++;}
                }
                DiskApp(dir,new List<string>{path},uninstallers);
            }
        }
        status(80,"核对快捷方式指向的程序");
        foreach(var link in links){Check();AttachLinks(link.Key,link.Value);}
        if(!scope.DirectoryTarget&&!rows.Any(scope.Contains)){
            Add(new Row{Tags=Tag.App,Kind="指定文件",Name=Sys.Plain(ShortName(path)),Place=path,Folder=DirOf(path),
                Why="文件存在，但不能安全匹配卸载程序。可扫描同一目录进一步核对。",Tip="仅查看"});
        }

        status(95,"正在合并本次位置的结果");
        Check();
        return MergeLocation(previous,scope);
    }
    static string ApplicationKey(Row row){
        if(row.Kind=="浏览器快捷方式")return "web:"+row.Place;
        if((row.Tags&Tag.App)==0)return "";
        if(row.Registered&&row.RegistrySource!=null)return "reg:"+row.RegistrySource.Label;
        if(row.ProgramFile!="")return "app:"+row.ProgramFile;
        if(row.Kind=="快捷方式")return "link:"+row.Place;
        if(row.Kind=="独立卸载器"||row.Kind=="指定文件")return "file:"+row.Place;
        return "";
    }
    LocationResults MergeLocation(List<Row> previous,ScanLocation scope){
        // A cancelled scan cannot mutate previous rows or their checkboxes.
        var fresh=rows.Where(x=>scope.Contains(x)).ToList();
        var byId=new Dictionary<string,Row>(Sys.Eq);
        foreach(var r in fresh){
            string key=ApplicationKey(r);
            if(key!="")byId[key]=r;
            if(r.Registered&&r.ProgramFile!="")byId["app:"+r.ProgramFile]=r;
        }
        var result=new List<Row>(fresh);
        var notes=rows.Where(r=>r.Tags==Tag.Notes).ToList();
        if(denied>0||notParsed>0)notes.Add(new Row{Tags=Tag.Notes,Kind="位置扫描提示",Name="指定位置未完整解析",Place=scope.PathName,Why=denied+" 处无法读取，"+notParsed+" 个快捷方式未解析为本地 EXE。"});
        result.AddRange(notes);
        foreach(var prior in previous){
            Check();
            if(prior.Tags==Tag.Notes&&(prior.Kind=="位置扫描提示"&&Sys.Eq.Equals(prior.Place,scope.PathName)
                ||notes.Any(x=>x.Kind==prior.Kind&&x.Place==prior.Place&&x.Why==prior.Why)))continue;
            Row updated;
            if(byId.TryGetValue(ApplicationKey(prior),out updated)){
                if(prior.Pick&&updated.Can&&prior.Op==updated.Op&&prior.Hash==updated.Hash)updated.Pick=true;
                if(prior.PendingRemoval&&updated.Remove!=null&&Sys.Eq.Equals(prior.Remove.Exe,updated.Remove.Exe))
                    updated.RemovalStatus=prior.RemovalStatus;
                if(prior.Links!=null&&updated.ProgramFile!=""){
                    var extra=prior.Links.Where(x=>!scope.Covers(ScanLocation.LinkPath(x)));
                    var all=(updated.Links??new List<string>()).Concat(extra).Distinct(Sys.Eq).ToList();
                    if(all.Count>0)updated.Links=all;
                }
                continue;
            }
            if(scope.Covers(prior.Place)&&(prior.Kind=="浏览器快捷方式"||prior.Kind=="快捷方式"&&prior.ProgramFile=="")
                &&(seen.Contains("link:"+prior.Place)||!File.Exists(prior.Place)))continue;
            if(prior.Unregistered&&scope.Covers(prior.ProgramFile)&&Sys.MissingExe(prior.ProgramFile))continue;
            Row keep=prior;
            if(prior.Links!=null&&prior.ProgramFile!=""&&prior.Links.Any(x=>scope.Covers(ScanLocation.LinkPath(x)))){
                keep=prior.Copy();
                keep.Links=prior.Links.Where(x=>!scope.Covers(ScanLocation.LinkPath(x))||!seen.Contains("link:"+ScanLocation.LinkPath(x))&&File.Exists(ScanLocation.LinkPath(x))).ToList();
                if(keep.Links.Count==0){
                    keep.Links=null;
                    if(keep.Kind=="快捷方式"){
                        keep.Kind="磁盘程序";keep.Name=ShortName(keep.ProgramFile);
                        keep.Why="原快捷方式已移除或指向其他文件，请核对程序位置。";
                    }
                }
            }
            // More evidence may retract a cleanup candidate, never authorize a
            // new vendor removal from a partial scan.
            if(keep.Op==Op.Key&&Rules.IsVendor(keep.Reg)||keep.Op==Op.Files&&keep.Area!=null&&(keep.Whole||keep.Area.Mode==Mode.Leftover)){
                string blocker=keep.Area==null?Blocked(keep.Brand,keep.Name):FolderBlock(keep.Area);
                if(blocker!=""){
                    keep=keep.Copy();keep.Pick=false;keep.Op=Op.Info;keep.Tip="需重新核对";keep.Why=blocker;
                    keep.Reg=null;keep.Parts=null;keep.Area=null;keep.Bytes=0;
                    keep.Detail="请重新扫描以核对软件状态。";
                }
            }
            result.Add(keep);
        }
        return new LocationResults{Rows=result,Scope=scope,Directories=walked,Found=fresh.Count,
            Skipped=denied+notParsed+noteCount,Deselected=Math.Max(0,previous.Count(x=>x.Pick)-result.Count(x=>x.Pick))};
    }
}
}
