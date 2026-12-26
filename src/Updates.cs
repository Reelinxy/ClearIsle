using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Win32;

namespace QingLi {
partial class Scanner {
    // Recheck installation/activity signals immediately before removing vendor data.
    // No traversal of unrelated applications or unrelated fixed-drive trees.
    void CheckVendorPaths(Row[] selected){
        var brands=new HashSet<string>(selected.Select(x=>x.Brand),Sys.Eq);
        var dirs=new HashSet<string>(Rules.Residues().Where(a=>brands.Contains(a.Brand)).Select(a=>a.Path),Sys.Eq);
        var subdirs=Rules.Paths.Where(p=>brands.Contains(Rules.Brand(p))).ToArray();
        foreach(var d in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed&&d.IsReady)){
            foreach(var baseName in new[]{"","Program Files","Program Files (x86)","ProgramData","Apps","Programs","Software","软件","应用","应用程序"})
                foreach(string sub in subdirs)dirs.Add(Path.Combine(d.RootDirectory.FullName,baseName,sub));
            Walk(d.RootDirectory.FullName,0,true);
        }
        foreach(var a in selected.Where(x=>x.Area!=null))dirs.Add(a.Area.Path);
        foreach(var dir in dirs)if(Directory.Exists(dir)&&Sys.Safe(dir))Walk(dir,5,false);
        foreach(var sf in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory,Environment.SpecialFolder.StartMenu,Environment.SpecialFolder.CommonStartMenu}){
            string dir=Sys.Env(sf);if(Sys.Safe(dir))Walk(dir,6,true);
        }
        foreach(var pair in links)AttachLinks(pair.Key,pair.Value);
    }
    // Empty only if every known local indicator is confirmed absent.
    public static string RemovalEvidence(Row old){
        var plan=old.Remove;
        if(plan==null)return "缺少卸载信息，无法确认。";
        var evidence=new List<string>();
        var src=plan.Source;
        if(src!=null){
            try{
                using(var h=src.Hive())using(var k=h.OpenSubKey(src.Key))
                    if(k!=null)evidence.Add("仍有卸载登记");
            }catch{evidence.Add("无法读取卸载登记");}
        }else if(old.Registered||plan.Msi)evidence.Add("无法核对卸载登记");
        CheckProgram(evidence,old.ProgramFile,"主程序");
        if(!Sys.Eq.Equals(plan.AppFile,old.ProgramFile))CheckProgram(evidence,plan.AppFile,"原目标");
        if(!plan.Msi){
            if(String.IsNullOrEmpty(plan.Exe))evidence.Add("缺少卸载程序路径");
            else CheckProgram(evidence,plan.Exe,"卸载程序");
        }
        return String.Join("，",evidence);
    }
    static void CheckProgram(List<string> evidence,string path,string label){
        if(String.IsNullOrEmpty(path)||Sys.MissingExe(path))return;
        evidence.Add(Removal.RealFile(path)?label+"仍在":label+"状态未知");
    }
    public readonly List<Row> RelatedAfterRemoval=new List<Row>();
    public string RemovalWarning="";
    void FindRemovalItems(List<Row> known,Row old,HashSet<string> targets){
        var names=Relations.ProductRoots(old);
        if(names.Count>0){
            var probes=names.Select(n=>new Row{Name=n,Brand=Rules.Brand(n)}).ToArray();
            VendorActivity(probes,known);
            var roots=Rules.Residues().Concat(FolderRules.Secondary()).Where(a=>names.Contains(a.Name))
                .GroupBy(a=>a.Path,Sys.Eq).Select(g=>g.First()).ToArray();
            foreach(var a in roots){Check();AssessRoot(a);}
            EachHive((h,m,w)=>VendorKeys(h,m,w,names));
        }else if(targets.Count>0)EachHive(Start);
        if(targets.Count>0)EachHive(Associations);
        if(incomplete||noteCount>0)RemovalWarning="部分位置未能完整核实，建议稍后重新扫描。";
        foreach(var r in rows){
            bool product=names.Contains(r.Name)&&(r.Kind=="厂商注册表"||r.Kind=="厂商目录"||r.Kind=="疑似卸载残留"||r.Kind=="厂商残留候选");
            bool stale=r.Missing&&(r.Targets!=null&&r.Targets.Any(targets.Contains)||r.LinkTarget!=""&&targets.Contains(r.LinkTarget));
            if(product||stale)RelatedAfterRemoval.Add(r);
        }
    }
    public List<Row> RefreshRemoval(List<Row> source,Row old){
        if(RemovalEvidence(old)!="")throw new IOException("卸载状态发生变化，请再复查一次。");
        var targets=new HashSet<string>(Sys.Eq);
        foreach(var p in new[]{old.ProgramFile,old.Remove.AppFile,old.Remove.Msi?"":old.Remove.Exe})
            if(!String.IsNullOrEmpty(p)&&Sys.MissingExe(p))targets.Add(p);
        var result=new List<Row>(source);result.Remove(old);
        var changed=new HashSet<string>(Sys.Eq);
        foreach(Row row in source){
            if(row!=old&&(row.Registered||row.Folder==""||old.Folder==""||!Sys.Eq.Equals(row.Folder,old.Folder)
                ||row.ProgramFile==""||!Sys.MissingExe(row.ProgramFile)))continue;
            result.Remove(row);
            if(row.ProgramFile!=""&&Sys.MissingExe(row.ProgramFile))targets.Add(row.ProgramFile);
            if(row.Links!=null)foreach(string line in row.Links){
                string link=line.Split(new[]{"  →  "},StringSplitOptions.None)[0];
                if(changed.Add(link)&&File.Exists(link))LinkFile(link);
            }
        }
        foreach(var pair in links)AttachLinks(pair.Key,pair.Value);
        var scan=new Scanner(status,token);
        try{scan.FindRemovalItems(result,old,targets);}
        catch(OperationCanceledException){throw;}
        catch(Exception ex){scan.RemovalWarning="部分位置复查失败。"+Sys.Plain(ex.Message);}
        RemovalWarning=scan.RemovalWarning;
        RelatedAfterRemoval.AddRange(rows.Where(r=>r.Missing&&targets.Contains(r.LinkTarget)));
        rows.AddRange(scan.RelatedAfterRemoval);
        RelatedAfterRemoval.AddRange(scan.RelatedAfterRemoval);
        // A dedicated but unknown installation directory is evidence only.
        if(old.Folder!=""&&Dedicated(old.Folder)&&Sys.Safe(old.Folder)&&Directory.Exists(old.Folder)
            &&targets.Any(p=>Sys.Inside(p,old.Folder))&&!rows.Any(r=>Sys.Eq.Equals(r.Place,old.Folder))
            &&!result.Any(r=>r.Registered&&Sys.Eq.Equals(r.Folder,old.Folder))){
            var folder=new Row{Tags=Tag.App,Name=old.Name,Place=old.Folder,Kind="原安装目录",Tip="核对内容",
                Why="主程序已移除，但原目录仍存在。可能含有个人文件或共享组件，请打开文件夹核对。"};
            rows.Add(folder);RelatedAfterRemoval.Add(folder);
        }
        var fresh=rows.GroupBy(r=>(r.Kind=="浏览器快捷方式"?"web:":"item:")+r.Place,Sys.Eq).Select(g=>g.First()).ToList();
        var reviews=new HashSet<Row>(RelatedAfterRemoval);
        RelatedAfterRemoval.Clear();
        foreach(var r in fresh){
            if(reviews.Contains(r))RelatedAfterRemoval.Add(r);
            result.RemoveAll(x=>x.Backup==null&&Sys.Eq.Equals(x.Place,r.Place)&&
                (x.Kind==r.Kind||x.RegistrySource!=null&&r.RegistrySource!=null||IsProductFolder(x)&&IsProductFolder(r)));
        }
        result.RemoveAll(x=>x.Kind=="浏览器快捷方式"&&changed.Contains(x.Place)&&!File.Exists(x.Place));
        result.InsertRange(0,fresh);return result;
    }
    static bool IsProductFolder(Row r){
        return r.Kind=="厂商目录"||r.Kind=="疑似卸载残留"||r.Kind=="厂商残留候选"||r.Kind=="原安装目录"||r.Kind=="程序目录"||r.Kind=="隐藏程序目录";
    }
    // Preserve all unrelated rows and selections. Only query selected file groups,
    // the exact restored registry locations and the vault index.
    public string PolicyRefreshError {get;private set;}
    public List<Row> RefreshChanges(List<Row> source,IList<Row> changed,Plan plan){
        var result=new List<Row>(source);
        var registry=new List<RegSpot>();
        foreach(Row item in changed){
            Root area=item.Backup==null?item.Area:item.Backup.Area;
            RegSpot reg=item.Backup==null?item.Reg:item.Backup.Reg;
            if(plan==Plan.Purge)continue;
            if(plan==Plan.Isolate)result.Remove(item);
            if(item.LinkRepair){
                result.RemoveAll(r=>r.Kind=="浏览器快捷方式"&&Sys.Eq.Equals(r.Place,item.Place));
                CheckBrowserLink(item.Place,Shortcut.Read(item.Place));
                continue;
            }
            if(reg!=null){if(plan==Plan.Restore&&!Rules.BrowserValue(reg))registry.Add(reg);continue;}
            if(area==null)continue;
            if(area.Mode==Mode.Link){
                if(plan==Plan.Isolate)result.RemoveAll(r=>r.Kind=="浏览器快捷方式"&&Sys.Eq.Equals(r.Place,item.Place));
                if(plan==Plan.Restore){
                    string link=Path.Combine(area.Path,item.Backup.Parts[0].Path);
                    if(File.Exists(link))LinkFile(link);
                }
                continue;
            }
            if(plan==Plan.Isolate&&area.Mode==Mode.Folder)continue;
            result.RemoveAll(r=>r.Area!=null&&Sys.Eq.Equals(r.Area.Path,area.Path)&&r.Area.Mode==area.Mode);
            if(area.Mode==Mode.Folder||area.Mode==Mode.Leftover){
                if(Directory.Exists(area.Path)){
                    string name=Path.GetFileName(area.Path);
                    var row=new Row{Name=name,Place=area.Path,Brand=Rules.Brand(name),Tags=Tag.App,Kind="厂商目录",Tip="待核对",
                        Why="目录内容已改变。需要再次处理这组厂商文件时，请先扫描以核对软件状态。"};Add(row);
                }
            }else FileGroup(area);
        }
        foreach(var pair in links)AttachLinks(pair.Key,pair.Value);
        foreach(var spot in registry){
            var restored=new Row{RegistrySource=spot,Place=spot.Label,Kind="已恢复登记",Name=spot.Value??Path.GetFileName(spot.Key),Tags=Tag.Reg,Tip="已恢复",
                Why="已恢复此登记。再次处理前，请先扫描核对当前软件状态。"};
            Add(restored);
        }
        var inventory=Bundle.Inventory(Note);
        foreach(Row backup in inventory)backup.Pick=source.Any(x=>x.Backup!=null&&x.Pick&&Sys.Eq.Equals(x.Backup.Dir,backup.Backup.Dir)&&!changed.Contains(x));
        result.RemoveAll(r=>r.Tags==Tag.Vault);
        result.InsertRange(0,rows);result.InsertRange(0,inventory);
        if(plan!=Plan.Purge&&changed.Any(x=>Rules.BrowserValue(x.LocationSpot))){
            try{return new Scanner((n,t)=>{},token).RefreshPolicies(result);}
            catch(Exception ex){PolicyRefreshError=ex.Message;}
        }
        return result;
    }
}
}
