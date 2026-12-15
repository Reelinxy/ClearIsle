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
    public static bool RegisteredStill(Row old){
        try{
            if(old.Remove==null)return false;
            var src=old.Remove.Source;
            if(src!=null)using(var h=src.Hive())using(var k=h.OpenSubKey(src.Key))if(k!=null)return true;
            if(old.ProgramFile!=""&&!Sys.MissingExe(old.ProgramFile))return true;
            if(!old.Remove.Msi&&!Sys.MissingExe(old.Remove.Exe))return true;
            if(src==null&&old.Registered)return true;
            return false;
        }catch{return true;}
    }
    public List<Row> RefreshRemoval(List<Row> source,Row old){
        var result=new List<Row>(source);result.Remove(old);
        var changed=new HashSet<string>(Sys.Eq);
        foreach(Row row in source){
            if(row!=old&&(row.Registered||row.Folder==""||old.Folder==""||!Sys.Eq.Equals(row.Folder,old.Folder)
                ||row.ProgramFile==""||!Sys.MissingExe(row.ProgramFile)))continue;
            result.Remove(row);
            if(row.Links!=null)foreach(string line in row.Links){
                string link=line.Split(new[]{"  →  "},StringSplitOptions.None)[0];
                if(changed.Add(link)&&File.Exists(link))LinkFile(link);
            }
        }
        foreach(var pair in links)AttachLinks(pair.Key,pair.Value);
        result.InsertRange(0,rows);return result;
    }
    // Preserve all unrelated rows and selections. Only query selected file groups,
    // the exact restored registry locations and the vault index.
    public List<Row> RefreshChanges(List<Row> source,IList<Row> changed,Plan plan){
        var result=new List<Row>(source);
        var registry=new List<RegSpot>();
        foreach(Row item in changed){
            Root area=item.Backup==null?item.Area:item.Backup.Area;
            RegSpot reg=item.Backup==null?item.Reg:item.Backup.Reg;
            if(plan==Plan.Purge)continue;
            if(plan==Plan.Isolate)result.Remove(item);
            if(reg!=null){if(plan==Plan.Restore)registry.Add(reg);continue;}
            if(area==null)continue;
            if(area.Mode==Mode.Link){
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
            var restored=new Row{Place=spot.Label,Kind="已恢复登记",Name=spot.Value??Path.GetFileName(spot.Key),Tags=Tag.Reg,Tip="已恢复",
                Why="已恢复此登记。再次处理前，请先扫描核对当前软件状态。"};
            if(Rules.BrowserValue(spot))restored.Tags|=Tag.Web;
            Add(restored);
        }
        var inventory=Bundle.Inventory(Note);
        foreach(Row backup in inventory)backup.Pick=source.Any(x=>x.Backup!=null&&x.Pick&&Sys.Eq.Equals(x.Backup.Dir,backup.Backup.Dir)&&!changed.Contains(x));
        result.RemoveAll(r=>r.Tags==Tag.Vault);
        result.InsertRange(0,rows);result.InsertRange(0,inventory);
        return result;
    }
}
}
