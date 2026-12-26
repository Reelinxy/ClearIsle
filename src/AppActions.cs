using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;

namespace QingLi {
partial class MainWindow {

    void OpenDir(Entry e){
        if(e==null||busy||e.DirectoryPath=="")return;
        try{ShowFolder(e.DirectoryPath);}catch(Exception ex){Note("无法打开文件夹",ex.Message);}
    }
    static void ShowFolder(string dir){
            if(!((dir.Length==3&&Sys.Fixed(dir))||Sys.Safe(dir))||!Directory.Exists(dir))throw new IOException("原目录已不存在，或无法核对本地路径。");
            Process.Start(new ProcessStartInfo(Path.Combine(Sys.Win,"explorer.exe"),"\""+dir+"\""){UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory});
    }
    Window RemovalDialog(Row row){
        var plan=row.Remove;
        string status=plan.MachineWizard?"签名未验证。已核对系统卸载登记和安装目录权限。仅在你信任该软件时运行，Windows 可能请求管理员权限。":plan.Msi?"Windows Installer    已核对本机产品编号":plan.Verified?"签名核对通过    "+plan.Signer:"签名未验证。只有在你确认文件来源可信时才继续。";
        string body="卸载无法通过隔离区撤销。请在向导中选择要保留的数据。\r\n向导运行时可继续浏览和勾选。结束后只复查相关项目。\r\n\r\n产品　"+plan.App+"\r\n来源　"+plan.Origin+
            "\r\n\r\n卸载程序\r\n"+plan.Exe+(plan.Args==""?"":"\r\n参数　"+plan.Args)+(plan.AppFile==""?"":"\r\n\r\n主程序\r\n"+plan.AppFile);
        return Dialog("卸载「"+row.Name+"」？",body,plan.Verified||plan.Msi?"运行卸载":"信任并运行",!plan.Verified&&!plan.Msi,status);
    }
    async void Uninstall(Row row){
        if(row==null||row.Remove==null||busy||runningChild)return;
        if(CapturingHistory){Report("正在记录系统快照，完成后再卸载。");return;}
        var plan=row.Remove;
        string previous=state.Text;
        int exit=-1;bool started=false;
        try{
            SetBusy(true,true);state.Text="核对卸载文件和数字签名";
            await Task.Run(()=>plan.Inspect());
            if(closed||RemovalDialog(row).ShowDialog()!=true)return;
            state.Text="启动卸载程序";
            using(var child=plan.Start(plan.MachineWizard)){
                if(child==null)throw new IOException("未取得卸载进程，请在向导结束后手动复查。");
                started=true;
                SetBusy(false,false);WaitForWizard(true);
                state.Text="卸载进行中";
                Report("正在卸载「"+row.Name+"」，可以继续浏览、搜索和勾选。","请在软件自己的卸载向导中完成操作。为避免冲突，向导退出前暂停其他卸载、写入和扫描操作。\r\n"+plan.Exe);
                exit=await Task.Run(delegate{child.WaitForExit();return child.ExitCode;});
                if(closed)return;
            }
            string detail="卸载进程已退出，返回码 "+exit+"。\r\n"+plan.Exe;
            if(exit==1602){
                WaitForWizard(false);
                Report("「"+row.Name+"」已取消卸载。",detail,true);
            }else if(exit==3010||exit==1641){
                SetRemovalStatus(row,"向导要求重启，请在重启后重新扫描。");
                WaitForWizard(false);
                Report("「"+row.Name+"」向导要求重启。重启后再检查。",detail,true);
            }else await UpdateRemoval(row,detail,exit!=0);
        }catch(Win32Exception e){
            if(!closed){WaitForWizard(false);Report(e.NativeErrorCode==1223?"已取消 Windows 权限请求。":e.NativeErrorCode==740?"卸载需要管理员权限，此文件没有通过受保护安装目录核对，请使用厂商提供的卸载方式。":"无法启动卸载程序。",e.Message+"\r\n"+plan.Exe,true);}
        }catch(Exception e){
            if(!closed&&started)SetRemovalStatus(row,"上次复查未完成。");
            if(!closed){WaitForWizard(false);Report(started?"未能确认卸载结果，请在向导结束后手动复查。":"未能运行卸载程序。"+e.Message.Split('\r')[0],e.Message,true);}
        }finally{
            if(!closed){
                if(busy)SetBusy(false,false);
                if(runningChild)WaitForWizard(false);
                if(!state.Text.StartsWith("局部更新"))state.Text=previous;
            }
        }
    }
    void SetRemovalStatus(Row row,string status){
        row.RemovalStatus=status;
        foreach(var e in shown.Where(item=>item.Row==row))e.SyncRemoval();
    }
    async Task UpdateRemoval(Row row,string detail,bool warning){
        var evidence=await Task.Run(()=>Scanner.RemovalEvidence(row));
        if(closed)return;
        if(evidence!=""){
            SetRemovalStatus(row,evidence+"。");
            WaitForWizard(false);
            Report("「"+row.Name+"」"+evidence+"。向导关闭后可单独复查。",detail,true);
            return;
        }
        var copy=data.ToList();
        var scan=new Scanner((n,t)=>{},System.Threading.CancellationToken.None);
        state.Text="正在检查卸载残留";
        var next=await Task.Run(()=>scan.RefreshRemoval(copy,row));
        if(closed)return;
        removalItems.Clear();removalItems.UnionWith(scan.RelatedAfterRemoval);
        InstallResults(next);
        WaitForWizard(false);
        string stats=removalItems.Count==0?"本次复查未发现相关残留。":"发现 "+removalItems.Count+" 个相关项，可处理 "+removalItems.Count(r=>r.Can)+" 个。";
        string message="「"+row.Name+"」"+stats;
        if(scan.RemovalWarning!="")message+=" 复查不完整。";
        Report(message,detail+"\r\n未发现原卸载登记或已知程序文件。仅复查原目标、相关登记和已知目录，未自动清理。\r\n"+
            scan.RemovalWarning+String.Join("",removalItems.Select(x=>"\r\n"+x.Kind+"  ·  "+x.Place)),warning||scan.RemovalWarning!="");
        if(removalItems.Count>0)OfferJump(15);
    }
    async void RecheckRemoval(Row row){
        if(busy||runningChild||!row.PendingRemoval||!data.Contains(row))return;
        var previous=state.Text;
        WaitForWizard(true);
        Report("正在复查「"+row.Name+"」…");
        try{await UpdateRemoval(row,"手动复查卸载结果和关联项目。",false);}
        catch(Exception e){
            if(closed)return;
            WaitForWizard(false);
            Report("复查未完成，已保留原项目。",e.Message,true);
        }finally{
            if(!closed&&runningChild){WaitForWizard(false);state.Text=previous;}
        }
    }

}
}
