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
        string dir=e.DirectoryPath;
        try{
            if(!((dir.Length==3&&Sys.Fixed(dir))||Sys.Safe(dir))||!Directory.Exists(dir))throw new IOException("原目录已不存在，或无法核对本地路径。");
            Process.Start(new ProcessStartInfo(Path.Combine(Sys.Win,"explorer.exe"),"\""+dir+"\""){UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory});
        }catch(Exception ex){Note("无法打开文件夹",ex.Message);}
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
            bool found=await Task.Run(()=>Scanner.RegisteredStill(row));
            if(closed)return;
            string detail="卸载进程已退出，返回码 "+exit+"。\r\n"+plan.Exe;
            string result;
            if(exit==1602)result="已取消卸载。";
            else if(exit==3010||exit==1641)result="向导要求重启。重启后再检查。";
            else if(found)result="仍有登记或程序文件。若另一个向导仍在运行，请等它结束后再复查。";
            else{
                var copy=data.ToList();
                var next=await Task.Run(()=>new Scanner((n,t)=>{},System.Threading.CancellationToken.None).RefreshRemoval(copy,row));
                if(closed)return;
                InstallResults(next);
                result="已找不到原登记和已知程序文件。可在需要时手动扫描其他残留。";
            }
            WaitForWizard(false);
            Report("「"+row.Name+"」"+result,detail,found||exit!=0);
        }catch(Win32Exception e){
            if(!closed){WaitForWizard(false);Report(e.NativeErrorCode==1223?"已取消 Windows 权限请求。":e.NativeErrorCode==740?"卸载需要管理员权限，此文件没有通过受保护安装目录核对，请使用厂商提供的卸载方式。":"无法启动卸载程序。",e.Message+"\r\n"+plan.Exe,true);}
        }catch(Exception e){
            if(!closed){WaitForWizard(false);Report(started?"未能确认卸载结果，请在向导结束后手动复查。":"未能运行卸载程序。"+e.Message.Split('\r')[0],e.Message,true);}
        }finally{
            if(!closed){
                if(busy)SetBusy(false,false);
                if(runningChild)WaitForWizard(false);
                if(!state.Text.StartsWith("局部更新"))state.Text=previous;
            }
        }
    }
}
}
