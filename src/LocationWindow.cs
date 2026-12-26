using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace QingLi {
partial class MainWindow {
    ScanLocation locationScope;
    string lastPlace="";
    static string DropPath(IDataObject data){
        try{
            if(data==null||!data.GetDataPresent(DataFormats.FileDrop,false))return "";
            var paths=data.GetData(DataFormats.FileDrop,false) as string[];
            return paths!=null&&paths.Length==1?paths[0]:"";
        }catch{return "";}
    }
    void SetupLocations(){
        Get<Button>("Location").Click+=delegate{ChooseLocation(null);};
        Get<Button>("ExitScope").Click+=delegate{ExitScope();};
        Get<Button>("ScanScope").Click+=delegate{if(locationScope!=null)BeginLocation(locationScope,true);};
        root.AllowDrop=true;
        root.PreviewDragOver+=delegate(object sender,DragEventArgs e){
            e.Effects=!busy&&!runningChild&&DropPath(e.Data)!=""?DragDropEffects.Copy:DragDropEffects.None;
            e.Handled=true;
        };
        root.PreviewDrop+=delegate(object sender,DragEventArgs e){
            e.Handled=true;e.Effects=DragDropEffects.None;
            string path=DropPath(e.Data);
            if(!busy&&!runningChild&&path!="")Dispatcher.BeginInvoke(new Action(()=>ChooseLocation(path)));
        };
    }
    bool LocationActive{get{return page==3&&locationScope!=null;}}
    bool InView(Row r){
        if(LocationActive)return locationScope.Contains(r);
        return InPage(r,page);
    }
    void ShowScope(){
        Show("ScopeBar",LocationActive);
        if(!LocationActive)return;
        Label("ScopeText",locationScope.PathName);
        Get<TextBlock>("ScopeText").ToolTip=locationScope.PathName;
        Show("ScanScope",true);
    }
    void ExitScope(){
        if(LocationActive)locationScope=null;
        Reset();
    }
    sealed class PickerOwner:Forms.IWin32Window{
        public IntPtr Handle{get;private set;}
        public PickerOwner(Window win){Handle=new System.Windows.Interop.WindowInteropHelper(win).Handle;}
    }
    Window PathDialog(string initial,bool disk){
        var work=SystemParameters.WorkArea;
        var d=new Window{Owner=this,Icon=Icon,Title="清屿",Background=Brushes.White,Width=Math.Min(work.Width,614),
            SizeToContent=SizeToContent.Height,MaxHeight=work.Height,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=System.Windows.Documents.TextElement.GetFontFamily(root),FontSize=14};
        var stack=new StackPanel{Margin=new Thickness(24,20,24,19)};
        d.Content=new ScrollViewer{Background=Brushes.White,Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        stack.Children.Add(new TextBlock{Text=disk?"空间分析":"指定位置",FontSize=21,FontWeight=FontWeights.SemiBold});
        stack.Children.Add(new TextBlock{Text=disk?"选择本地磁盘或文件夹，查看哪些文件占用空间。只读统计。":
            "检查本地磁盘、文件夹、.exe 或 .lnk 文件。结果会合并到软件清单，保留其他项目的勾选。",
            TextWrapping=TextWrapping.Wrap,Foreground=Paint("#535E70"),Margin=new Thickness(0,8,0,16),LineHeight=21});
        var line=new DockPanel();
        var path=new TextBox{Text=initial??"",MinHeight=38,Padding=new Thickness(9,6,7,6),VerticalContentAlignment=VerticalAlignment.Center,
            BorderBrush=Paint("#448DE2"),BorderThickness=new Thickness(1),Background=Brushes.Transparent,Name="PathValue",MaxLength=1024};
        System.Windows.Automation.AutomationProperties.SetName(path,"本地路径");
        var browse=new Button{Content="浏览文件夹…",Style=Look("Control"),Margin=new Thickness(10,0,0,0)};
        DockPanel.SetDock(browse,Dock.Right);line.Children.Add(browse);line.Children.Add(path);stack.Children.Add(line);
        var chips=new WrapPanel{Margin=new Thickness(0,11,0,0)};
        stack.Children.Add(chips);
        try{
            foreach(var drive in DriveInfo.GetDrives()){
                if(drive.DriveType!=DriveType.Fixed||!drive.IsReady)continue;
                string value=drive.Name;
                var b=new Button{Content=value,Style=Look("Control"),MinWidth=56,MinHeight=28,Background=Paint("#F3F6FB"),
                    FontSize=13,Padding=new Thickness(10,3,10,3),Margin=new Thickness(0,0,7,4)};
                b.Click+=delegate{path.Text=value;path.Focus();path.CaretIndex=value.Length;};chips.Children.Add(b);
            }
        }catch(IOException){}
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,MinHeight=40,Margin=new Thickness(0,7,0,12),FontSize=13};
        stack.Children.Add(hint);
        Action reset=()=>{
            hint.Text=disk?"会跳过链接、脱机占位和受保护的目录。":@"可以粘贴资源管理器中“复制为路径”的内容，例如 D:\Program Files (x86)\360";
            hint.Foreground=Paint("#606B7D");
        };
        reset();path.TextChanged+=delegate{reset();};
        browse.Click+=delegate{
            try{
                using(var picker=new Forms.FolderBrowserDialog{Description="选择要检查的本地目录",ShowNewFolderButton=false,RootFolder=Environment.SpecialFolder.MyComputer}){
                    if(Sys.Fixed(path.Text)&&Directory.Exists(path.Text)&&Sys.Safe(path.Text))picker.SelectedPath=path.Text;
                    if(picker.ShowDialog(new PickerOwner(d))==Forms.DialogResult.OK){path.Text=picker.SelectedPath;path.Focus();path.CaretIndex=path.Text.Length;}
                }
            }catch(Exception ex){hint.Foreground=Paint("#A52628");hint.Text=ex.Message;}
        };
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var okay=new Button{Content=disk?"开始分析":"扫描此处",MinWidth=104,Style=Look("Primary"),IsDefault=true};
        footer.Children.Add(new Button{Content="取消",IsCancel=true,Style=Look("Control"),MinWidth=88,Margin=new Thickness(0,0,10,0)});
        footer.Children.Add(okay);stack.Children.Add(footer);
        okay.Click+=delegate{
            try{d.Tag=new ScanLocation(path.Text,disk);d.DialogResult=true;}
            catch(Exception ex){hint.Text=ex.Message;hint.Foreground=Paint("#A52628");path.Focus();}
        };
        d.Loaded+=delegate{path.Focus();path.SelectAll();};
        return d;
    }
    void ChooseLocation(string path){
        if(busy||runningChild||closed)return;
        var d=PathDialog(path??lastPlace,false);
        if(d.ShowDialog()==true)BeginLocation((ScanLocation)d.Tag,false);
    }
    async void BeginLocation(ScanLocation scope,bool refresh){
        if(busy||runningChild||closed)return;
        var original=data;
        string previous=state.Text;
        debounce.Stop();SetBusy(true,false);
        state.Text="正在检查指定位置";bar.IsIndeterminate=true;
        cancel=new CancellationTokenSource();
        var token=cancel.Token;
        IProgress<Tuple<int,string>> progress=new Progress<Tuple<int,string>>(s=>{
            if(closed||!busy||writing||cancel==null||cancel.Token!=token)return;
            bar.IsIndeterminate=s.Item1==40;bar.Value=s.Item1;state.Text=s.Item2;
        });
        LocationResults result=null;string error="";
        try{
            var scanner=new Scanner((n,s)=>progress.Report(Tuple.Create(n,s)),token);
            result=await Task.Run(()=>scanner.AtLocation(original,new ScanLocation(scope.PathName,false)));
        }catch(OperationCanceledException){}catch(Exception ex){error=ex.Message;}
        if(token.IsCancellationRequested)result=null;
        cancel.Dispose();cancel=null;if(closed)return;
        SetBusy(false,false);
        if(result==null){
            state.Text=previous;
            Report(error==""?"已停止扫描，保留原来的清单。":"无法检查该位置，保留原来的清单。",error,error!="");
            return;
        }
        lastPlace=result.Scope.PathName;
        locationScope=result.Scope;returnView=null;history[3]=null;
        if(refresh&&page==3)InstallResults(result.Rows);
        else{if(page!=3)history[page]=CaptureView();data=result.Rows;Go(3);}
        state.Text="指定位置扫描完成   "+DateTime.Now.ToString("HH:mm");
        state.ToolTip=lastPlace+"\n"+result.Summary;
        Report(result.Summary,lastPlace+"\r\n"+result.Summary+(result.Skipped>0?"\r\n请在“扫描提示”中查看未完整解析的内容。":""),result.Skipped>0);
    }
}
}
