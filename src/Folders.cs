using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;

namespace QingLi {
// Only named application roots with an entirely understood tree may be renamed.
// An absent registration alone is never enough to offer a folder for removal.
static class FolderRules {
    public static IEnumerable<string> OtherData(){
        foreach(var d in DriveInfo.GetDrives()){
            if(d.DriveType!=DriveType.Fixed||!d.IsReady)continue;
            string dir=Path.Combine(d.RootDirectory.FullName,"ProgramData");
            if(!Sys.Eq.Equals(dir,Sys.Common)&&Directory.Exists(dir)&&Sys.Safe(dir))yield return dir;
        }
    }
    public static IEnumerable<Root> Secondary(){
        foreach(string dir in OtherData())foreach(string sub in Rules.Paths){
            string brand=Rules.Brand(sub);if(brand!="")yield return new Root(Path.Combine(dir,sub),sub,Mode.Folder,true,brand);
        }
    }
    public static bool Allowed(Root a){
        return a!=null && a.Mode==Mode.Folder && Sys.Fixed(a.Path) && Rules.Residues().Concat(Secondary()).Any(x=>
             x.Machine==a.Machine&&Sys.Eq.Equals(x.Path,a.Path)&&Sys.Eq.Equals(x.Name,a.Name));
    }
    static readonly Regex dataName=new Regex(@"下载|网盘|同步|保险箱|用户|书签|收藏|口令|密码|账号|凭据|文档|备份|恢复|照片|相册|钱包|downloads?|bookmarks?|password|history|cookie|account|passport|userdata|userprofile|userconfig|userprefs|userdb|wallet|backup|sync|cloud|profile|login|credential|settings",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex scraps=new Regex(@"[.](log|tmp|temp|cache|dmp|etl|pdb|mui|pak|ver|lng|res|qm|rcc)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public static bool Relative(string rel){
        return !String.IsNullOrEmpty(rel)&&rel.Length<232&&Sys.Plain(rel)==rel&&rel.Split('\\').All(Sys.ValidName)&&!Rules.ProtectedPath(rel)&&!dataName.IsMatch(rel);
    }
    public static bool FileAllowed(Root r,string rel){
        if(!Relative(rel))return false;
        if(scraps.IsMatch(rel))return true;
        string prefix=Sys.Eq.Equals(r.Name,"Quark")?@"videoCache\apolloCache\":
            Sys.Eq.Equals(r.Name,"360browser")?@"bkinfo\videoinfo\":"";
        return prefix!=""&&rel.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(rel.Substring(prefix.Length),@"\A[a-fA-F0-9]{32}\z");
    }
    public static Row Inspect(Root area,string location,CancellationToken token,bool original){
        if(!Allowed(area)||!Sys.Safe(location)||!Directory.Exists(location))throw new IOException("目录位置已变化、不可访问或含链接。");
        var items=new List<Piece>();var subdirs=new List<string>();
        var pending=new Stack<string>();pending.Push(location);
        var limit=DateTime.UtcNow.AddDays(-1);
        const FileAttributes blocked=FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.ReadOnly|FileAttributes.Offline|FileAttributes.Encrypted;
        while(pending.Count>0){
            token.ThrowIfCancellationRequested();
            string dir=pending.Pop();
            if(!Sys.Safe(dir)||(File.GetAttributes(dir)&blocked)!=0)throw new IOException("目录含链接或受保护，无法完整核对。");
            foreach(var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                token.ThrowIfCancellationRequested();
                string rel=entry.FullName.Substring(location.Length+1);
                if(items.Count+subdirs.Count>=10000||rel.Split('\\').Length>16||entry.FullName.Length>=246)
                    throw new IOException("项目过多或路径过长，无法完整核对。");
                if(!Relative(rel)||(entry.Attributes&blocked)!=0)throw new IOException("含个人资料、受保护项目或链接，保留整个目录。");
                if(entry is DirectoryInfo){subdirs.Add(rel);pending.Push(entry.FullName);continue;}
                if(!FileAllowed(area,rel))throw new IOException("含程序文件或未识别的文件，保留整个目录。");
                if(original && entry.LastWriteTimeUtc>=limit)throw new IOException("近 24 小时内仍有文件写入，暂时保留。");
                MoveFile.VerifyLeaf(entry.FullName);
                items.Add(new Piece(rel,((FileInfo)entry).Length,entry.LastWriteTimeUtc.ToFileTimeUtc()));
            }
        }
        return new Row{Name=area.Name,Brand=area.Brand,Kind="疑似卸载残留",Tags=Tag.Junk|Tag.App,Area=area,Place=area.Path,Op=Op.Files,SystemWide=area.Machine,
            Parts=items.OrderBy(x=>x.Path,StringComparer.Ordinal).ToList(),Subdirs=subdirs.OrderBy(x=>x,StringComparer.Ordinal).ToList(),Bytes=items.Sum(x=>x.Length),
            Hash=Directory.GetCreationTimeUtc(location).ToFileTimeUtc().ToString(),
            Why="在已检查的位置未发现安装登记、程序文件或后台活动。请先核对其他账户和便携版是否还需要此目录。",
            Detail=(items.Count==0?"仅含空目录。":"仅发现符合规则的旧缓存或临时文件，最近 24 小时没有文件更新。")+
                "共 "+items.Count+" 个文件、"+subdirs.Count+" 个子目录，占用 "+Sys.Size(items.Sum(x=>x.Length))+"。确认后可将整个目录移入本盘隔离区。"};
    }
    public static void Verify(Row expected,string location,CancellationToken token,bool original,bool subset){
        var current=Inspect(expected.Area,location,token,original);
        if((original&&expected.Hash!=current.Hash) || (!subset&&(expected.Parts.Count!=current.Parts.Count||expected.Subdirs.Count!=current.Subdirs.Count)))
            throw new IOException("目录或文件数量已变化，请重新扫描。");
        var names=new HashSet<string>(expected.Subdirs,StringComparer.Ordinal);
        var files=expected.Parts.ToDictionary(p=>p.Path,StringComparer.Ordinal);
        if(current.Subdirs.Any(d=>!names.Contains(d)))throw new IOException("目录结构已变化。");
        foreach(var p in current.Parts){
            Piece old;
            if(!files.TryGetValue(p.Path,out old)||old.Length!=p.Length||old.Time!=p.Time)throw new IOException("文件已变动，保留目录。");
        }
    }
}
partial class Scanner {
    string FolderBlock(Root a){
        if(DirectoryUsed(a.Path))return "软件安装登记仍在使用此目录。";
        if(realDirs.Any(d=>Sys.Eq.Equals(d,a.Path)||Sys.Inside(d,a.Path)))return "发现可用程序，请先到「软件与卸载」核对。";
        var signal=Blocked(a.Brand,a.Name);
        if(signal!="")return signal;
        if(Sys.Eq.Equals(a.Name,"360browser")){
            foreach(string other in new[]{"360chrome","360chromex"}){
                signal=Blocked(a.Brand,other);if(signal!="")return signal;
            }
        }
        return "";
    }
    void AssessRoot(Root a){
        if(!Directory.Exists(a.Path))return;
        string reason=FolderBlock(a);
        if(reason!=""){
            Add(new Row{Name=a.Name,Kind="厂商目录",Place=a.Path,Brand=a.Brand,Tags=Tag.App,Why=reason,Tip=incomplete?"需复查":"有关联软件"});return;
        }
        var dir=new Root(a.Path,a.Name,Mode.Folder,a.Machine,a.Brand);
        try{
            var r=FolderRules.Inspect(dir,dir.Path,token,true);
            if(!Bundle.Fits(r))throw new IOException("隔离后的路径过长，保留整个目录。");
            Add(r);return;
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){reason=Sys.Plain(ex.Message);}
        if(a.Mode==Mode.Folder){
            Add(new Row{Name=a.Name,Kind="厂商目录",Place=a.Path,Brand=a.Brand,Tags=Tag.App,Why=reason,Tip="保留目录"});return;
        }
        FileGroup(a,reason);
    }
}
}

namespace QingLi {
partial class Bundle {
    public List<string> Subdirs;
    bool Whole {get{return Area!=null&&Area.Mode==Mode.Folder;}}
    string Tree {get{return Path.Combine(Dir,"tree");}}
    static string DataVault(string directory){
        using(var user=System.Security.Principal.WindowsIdentity.GetCurrent())
            return Path.Combine(directory,"QingLi.Recovery.v1",user.User.Value);
    }
    static string FolderBase(Root a){
        if(SameDrive(a))return Base(a.Machine);
        if(a.Machine){
            foreach(string dir in FolderRules.OtherData())if(Sys.Inside(a.Path,dir))return DataVault(dir);
        }
        throw new IOException("找不到安全的同卷隔离区。");
    }
    static IEnumerable<string> AllBases(){
        yield return Base(false);yield return Base(true);
        foreach(var dir in FolderRules.OtherData())yield return DataVault(dir);
        foreach(var drive in DriveInfo.GetDrives()){
            if(drive.DriveType!=DriveType.Fixed||!drive.IsReady)continue;
            string root=drive.RootDirectory.FullName;
            if(!Directory.Exists(Path.Combine(root,"QingLi.Recovery.v1")))continue;
            yield return LinkRules.OtherVault(root,true);yield return LinkRules.OtherVault(root,false);
        }
    }
    public static bool InsideVault(string p){return AllBases().Any(dir=>Sys.Inside(p,dir));}
    public static bool Fits(Row r){
        string tree=Path.Combine(FolderBase(r.Area),Guid.Empty.ToString("N"),"tree");
        return tree.Length<236 && r.Parts.Select(p=>p.Path).Concat(r.Subdirs).All(s=>tree.Length+1+s.Length<246);
    }
    Row FolderRow(){
        return new Row{Area=Area,Parts=Parts,Subdirs=Subdirs,Name=Name,Bytes=Parts.Sum(x=>x.Length)};
    }
    void ProcessTree(Row row,Plan plan,Log log,Action<int,int> progress){
        var known=FolderRow();var token=CancellationToken.None;
        if(plan==Plan.Isolate){
            bool moved=false;
            try{
                FolderRules.Verify(row,Area.Path,token,true,false);
                MoveFile.ChangeFolder(Area.Path,Tree);moved=true;
                FolderRules.Verify(known,Tree,token,false,false);
            }catch{
                if(moved){
                    try{MoveFile.ChangeFolder(Tree,Area.Path);}
                    catch{throw new IOException("移动后发现变化，无法自动退回。已保留隔离目录和记录，请核对 "+Dir);}
                }
                Forget();throw;
            }
        }else{
            FolderRules.Verify(known,Tree,token,false,true);
            if(plan==Plan.Restore){
                Ensure(Path.GetDirectoryName(Area.Path));
                MoveFile.ChangeFolder(Tree,Area.Path);
            }else{
                // Never recursively erase a directory. Only touch manifest entries that are still present.
                int done=0;
                foreach(Piece part in Parts){
                    string path=Path.Combine(Tree,part.Path);
                    if(File.Exists(path))MoveFile.Change(path,null,part);
                    if(++done%50==0)progress(done,Parts.Count);
                }
                foreach(string rel in Subdirs.OrderByDescending(x=>x.Length)){
                    string dir=Path.Combine(Tree,rel);
                    if(Directory.Exists(dir))MoveFile.ChangeFolder(dir,null);
                }
                MoveFile.ChangeFolder(Tree,null);
            }
            Forget();
        }
        log.OK++;log.Bytes+=known.Bytes;
    }
}
}
