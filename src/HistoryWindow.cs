using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace QingLi {
sealed class ChangeLine {
    public readonly SnapshotChange Change;
    public ChangeLine(SnapshotChange value){Change=value;}
    public string Status{get{return Change.Status;}}
    public string Category{get{return Change.Category;}}
    public string Title{get{return Change.Name;}}
    public string Ink{get{return new[]{"#08745A","#1D61AB","#9A403A","#8B540B","#52637C"}[(int)Change.Kind];}}
    public string Tint{get{return new[]{"#DDF5EF","#DCEBFD","#FEE8E6","#FFF0D3","#E7ECF4"}[(int)Change.Kind];}}
    public string Source{get{return Change.Path==""?Change.Category:Change.Section+"   ·   "+Change.Path;}}
    public string Before{get{return Change.Old==null?"":"之前    "+Value(Change.Old);}}
    string Value(SnapshotItem item){
        if(item.Summary!=""&&item.Name==Title&&(Change.Old==null||Change.New==null||Change.Old.Name==Change.New.Name))return item.Summary;
        return item.Detail;
    }
    public string After{get{return Change.New==null?"":(Change.Kind==Difference.Present?"记录    ":"之后    ")+Value(Change.New);}}
    public string Note{get{return Change.Note;}}
    public Visibility HasBefore{get{return Before==""?Visibility.Collapsed:Visibility.Visible;}}
    public Visibility HasAfter{get{return After==""?Visibility.Collapsed:Visibility.Visible;}}
    public Visibility HasNote{get{return Note==""?Visibility.Collapsed:Visibility.Visible;}}
    public string Caption{get{
        if(Note!="")return Note;
        var previous=Change.Old;var next=Change.New;
        if(previous!=null&&next!=null&&previous.Summary!=next.Summary)
            return previous.Summary+"  →  "+next.Summary;
        return String.IsNullOrEmpty((next??previous).Summary)?Change.Path:(next??previous).Summary;
    }}
    public string Details{get{
        return String.Join("\r\n\r\n",new[]{Category+"  ·  "+Status,Source,
            Change.Old!=null&&Change.Old.Location!=Change.Path?"之前位置    "+Change.Old.Location:"",
            Before,After,Note,"本页只展示两次检查中可见的信息，不会执行、删除或恢复这些项目。"}
            .Where(x=>x!=""));
    }}
}
partial class MainWindow {
    HistoryWindow historyWindow;
    bool CapturingHistory{get{return historyWindow!=null&&historyWindow.Recording;}}
    void OpenHistory(){
        if(closed||busy)return;
        if(historyWindow!=null){
            if(historyWindow.WindowState==WindowState.Minimized)historyWindow.WindowState=WindowState.Normal;
            historyWindow.Activate();return;
        }
        var win=new HistoryWindow(this,new SnapshotStore(new LocalRecords()));
        historyWindow=win;win.Closed+=delegate{historyWindow=null;};win.Show();
    }
    sealed class HistoryWindow:Window {
        readonly MainWindow host;
        readonly SnapshotStore store;
        public readonly Grid view;
        readonly ListBox timeline,changes;
        readonly ComboBox against,section;
        readonly TextBox search;
        readonly ProgressBar progress;
        readonly Button[] filters=new Button[5];
        readonly DispatcherTimer typing=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(125)};
        SnapshotCatalog book=new SnapshotCatalog();
        SnapshotDiff diff;
        public bool Working{get;private set;}
        public bool Recording{get{return cancel!=null;}}
        public bool Loading{get;private set;}
        CancellationTokenSource cancel;
        bool gone,suppress,closeOwner,closeRequested;
        int generation,filter;
        SnapshotInfo Selected{get{return timeline.SelectedItem as SnapshotInfo;}}
        SnapshotInfo Reference{get{return against.SelectedItem as SnapshotInfo;}}
        ChangeLine CurrentLine{get{return changes.SelectedItem as ChangeLine;}}
        public T Field<T>(string id) where T:class{return (T)view.FindName(id);}
        Button B(string id){return Field<Button>(id);}
        TextBlock T(string id){return Field<TextBlock>(id);}
        void Visible(string id,bool value){Field<UIElement>(id).Visibility=value?Visibility.Visible:Visibility.Collapsed;}
        void Message(string text,bool warning=false){
            var t=T("Notice");t.Text=text;t.ToolTip=text;t.Foreground=Paint(warning?"#94540F":"#526783");
        }
        public HistoryWindow(MainWindow owner,SnapshotStore records){
            Owner=owner;Icon=owner.Icon;Title="系统快照  ·  清屿";host=owner;store=records;
            var work=SystemParameters.WorkArea;
            MinWidth=Math.Min(work.Width,760);MinHeight=Math.Min(work.Height,502);
            Width=Math.Min(work.Width-20,1080);Height=Math.Min(work.Height-20,735);
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            using(var xml=Assembly.GetExecutingAssembly().GetManifestResourceStream("QingLi.History.xaml"))view=(Grid)XamlReader.Load(xml);
            view.Resources.MergedDictionaries.Add(owner.root.Resources);
            Content=view;
            timeline=Field<ListBox>("Timeline");changes=Field<ListBox>("Changes");
            against=Field<ComboBox>("Against");section=Field<ComboBox>("Group");
            search=Field<TextBox>("Search");progress=Field<ProgressBar>("HistoryProgress");
            section.Items.Add("全部分类");foreach(string label in SnapshotText.Sections)section.Items.Add(label);
            section.SelectedIndex=0;
            for(int i=0;i<filters.Length;i++){
                int id=i;
                var b=new Button{Style=host.Look("Quiet"),FontSize=13,MinHeight=29,Margin=new Thickness(0,0,6,0)};
                b.Click+=delegate{filter=id;ApplyFilters();};
                Field<StackPanel>("Chips").Children.Add(b);filters[i]=b;
            }
            B("Before").Click+=delegate{StartCapture(CaptureKind.Before);};
            B("After").Click+=delegate{StartCapture(CaptureKind.After);};
            B("Create").Click+=BCreate;
            B("First").Click+=BCreate;
            B("Stop").Click+=delegate{Stop();};
            B("Reload").Click+=delegate{RefreshList(Selected==null?null:Selected.Id,"已刷新时间线。");};
            B("Rename").Click+=delegate{Rename();};
            B("Delete").Click+=delegate{DeleteSelected();};
            B("About").Click+=delegate{Explain();};
            B("ShowInventory").Click+=delegate{against.SelectedIndex=0;};
            B("Reset").Click+=delegate{ResetFilters();ApplyFilters();};
            B("Clear").Click+=delegate{search.Clear();search.Focus();};
            B("Details").Click+=delegate{ViewDetails();};
            B("Export").Click+=delegate{ExportCurrent();};
            changes.SelectionChanged+=delegate{B("Details").IsEnabled=CurrentLine!=null&&!Working&&!Loading;};
            changes.MouseDoubleClick+=delegate(object s,MouseButtonEventArgs e){
                if(ItemsControl.ContainerFromElement(changes,e.OriginalSource as DependencyObject) is ListBoxItem)ViewDetails();
            };
            timeline.SelectionChanged+=delegate{if(!suppress)SelectRecord();};
            against.SelectionChanged+=delegate{if(!suppress)ReadComparison();};
            section.SelectionChanged+=delegate{if(!suppress)ApplyFilters();};
            search.TextChanged+=delegate{
                Visible("Clear",search.Text.Length!=0);Visible("Placeholder",search.Text.Length==0);
                typing.Stop();if(!suppress)typing.Start();
            };
            typing.Tick+=delegate{typing.Stop();ApplyFilters();};
            SizeChanged+=delegate{Adapt();};PreviewKeyDown+=Keys;
            Loaded+=delegate{Adapt();RefreshList(null,"");};
            Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
                if(Working){closeRequested=true;e.Cancel=true;if(Recording)Stop();}
            };
            Closed+=delegate{gone=true;generation++;typing.Stop();if(cancel!=null)cancel.Cancel();};
        }
        public void RequestOwnerClose(){
            closeOwner=true;
            if(Recording)Stop();
        }
        void BCreate(object sender,RoutedEventArgs e){StartCapture(CaptureKind.Manual);}
        void Adapt(){
            bool small=view.ActualWidth<895;
            Field<ColumnDefinition>("TimeRail").Width=new GridLength(small?207:249);
            foreach(var b in filters){
                b.Padding=new Thickness(small?6:11,3,small?6:11,3);
                b.Margin=new Thickness(0,0,small?3:6,0);
            }
            Field<DockPanel>("HeadingRow").Margin=new Thickness(6,view.ActualHeight<580?6:15,7,9);
        }
        void Keys(object sender,KeyEventArgs e){
            if((against.IsDropDownOpen||section.IsDropDownOpen)&&e.Key==Key.Escape)return;
            bool ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
            if(e.Key==Key.Escape){
                if(Recording)Stop();else if(!Working){if(search.Text!="")search.Clear();else Close();}
            }else if(Working)return;
            else if(ctrl&&e.Key==Key.N)StartCapture(CaptureKind.Manual);
            else if(ctrl&&e.Key==Key.F&&search.IsVisible){search.Focus();search.SelectAll();}
            else if(e.Key==Key.F2)Rename();
            else if(e.Key==Key.F5)RefreshList(Selected==null?null:Selected.Id,"已刷新时间线。");
            else if(changes.IsKeyboardFocusWithin&&e.Key==Key.Enter)ViewDetails();
            else if(changes.IsKeyboardFocusWithin&&e.Key==Key.C&&ctrl&&CurrentLine!=null&&CurrentLine.Change.Path!=""){
                try{Clipboard.SetText(CurrentLine.Change.Path);Message("已复制当前记录的位置。");}
                catch{Message("剪贴板正忙，请稍后重试。",true);}
            }else return;
            e.Handled=true;
        }
        void Explain(){
            var modal=host.Dialog("快照能告诉你什么？",
                "每次点「新建快照」都会重新做一次固定范围的只读检查，独立于主窗口筛选、深度扫描和指定位置。程序不会定时检查，也不会自动保存。"+
                "\r\n\r\n检查范围\r\n卸载登记、当前账户的应用包、常用自启动位置、Windows 服务、可读计划任务、浏览器策略、Chrome 和 Edge 主页与扩展目录、桌面和开始菜单快捷方式，以及本地固定盘根目录快捷方式和常用软件目录的第一层。对部分已知厂商额外检查产品子目录与程序文件。"+
                "\r\n\r\n对比方法\r\n左侧选较新的记录，在对比基准中选择更早的记录。默认对比上一份同权限记录。安装前先点「安装前记录」，安装完成后选中该记录，点「安装后对比」。重新打开清屿也能接着比较。"+
                "\r\n\r\n判读变化\r\n只显示两个时间点之间的差异。期间若有 Windows 更新或其他程序运行，也可能留下变化。项目从清单中消失不等于软件已完整卸载。扩展目录存在不代表已启用。权限不足、磁盘变化或读取失败会影响覆盖。"+
                "\r\n\r\n本地数据\r\n每台电脑的当前账户最多保留 30 份记录。Windows 账户加密，未保存完整启动命令和网址参数。删除快照只会删除该记录。快照不能恢复系统。导出前请核对隐私信息。"+
                "\r\n\r\n记录目录\r\n"+store.Folder);
            modal.Owner=this;modal.ShowDialog();
        }
        void ViewDetails(){
            if(CurrentLine==null||Loading||Working)return;
            var d=host.Dialog(CurrentLine.Title,CurrentLine.Details);d.Owner=this;d.ShowDialog();
        }
        void Busy(bool yes,string message=""){
            Working=yes;
            if(yes){generation++;Loading=false;typing.Stop();Message(message);}
            Visible("Actions",!Recording);
            Visible("Stop",Recording);B("Stop").IsEnabled=Recording;
            Field<Grid>("ContentArea").IsEnabled=!yes;
            Field<StackPanel>("Actions").IsEnabled=!yes;
            B("Details").IsEnabled=!yes&&!Loading&&CurrentLine!=null;
            B("Export").IsEnabled=!yes&&!Loading&&changes.Items.Count>0;
            Visible("HistoryProgress",yes||Loading);progress.IsIndeterminate=yes&&!Recording;
            if(yes)progress.Value=0;
            else if(closeOwner||closeRequested)Dispatcher.BeginInvoke(new Action(()=>{
                if(gone||Working)return;
                if(closeOwner)host.Close();else Close();
            }));
        }
        async void RefreshList(string active,string notice){
            if(Working||gone)return;
            Busy(true,"正在读取本地记录…");
            SnapshotCatalog next;
            try{next=await Task.Run(()=>store.List());}
            catch(Exception ex){
                if(!gone){Busy(false);Message("未能读取快照。"+ex.Message,true);}
                return;
            }
            if(gone)return;
            Busy(false);UpdateList(next,active,notice);
        }
        void UpdateList(SnapshotCatalog next,string active,string notice){
            book=next;
            suppress=true;
            timeline.ItemsSource=book.List;
            timeline.SelectedItem=book.List.FirstOrDefault(x=>x.Id==active)??book.List.FirstOrDefault();
            if(Selected!=null)timeline.ScrollIntoView(Selected);
            suppress=false;
            bool any=Selected!=null;
            T("Limit").Text=(next.List.Count+next.Unreadable)+" / "+SnapshotStore.Limit;
            T("Limit").ToolTip="最多保留 30 份，达到上限时由你决定删除哪份。";
            Visible("NoRecords",!any);Visible("Manage",any);
            Visible("FirstUse",!any);Visible("ReportArea",any);
            T("Subheading").Text="本机  ·  "+(Sys.Admin?"管理员":"普通权限")+"  ·  "+(book.Unreadable==0?"手动记录，账户加密":book.Notice);
            T("Subheading").ToolTip=T("Subheading").Text;
            SelectRecord(notice);
        }
        void SelectRecord(string notice=""){
            var selected=Selected;
            suppress=true;against.Items.Clear();
            against.Items.Add("仅查看这份清单");
            bool missedPair=false;
            if(selected!=null){
                var options=book.List.Where(p=>p.Id!=selected.Id&&p.Started<=selected.Started).ToList();
                foreach(var option in options)against.Items.Add(option);
                var previous=selected.Kind==CaptureKind.After?options.FirstOrDefault(x=>x.Id==selected.Parent):options.FirstOrDefault(selected.Compatible);
                missedPair=selected.Kind==CaptureKind.After&&previous==null;
                if(previous!=null)against.SelectedItem=previous;else against.SelectedIndex=0;
                T("Title").Text=selected.Name;T("Title").ToolTip=selected.Hint;
                T("Meta").Text=selected.FullDate+"   ·   "+selected.Permission+"   ·   "+selected.Count.ToString("N0")+" 项";
                T("Meta").ToolTip=selected.Hint;
                Visible("After",selected.Kind==CaptureKind.Before);
                if(missedPair)notice="配对的安装前记录不可用，当前仅展示安装后清单。";
                else if(previous==null&&options.Count>0&&notice=="")notice="未找到同范围、同权限的较早记录，当前仅展示清单。";
            }
            suppress=false;ReadComparison(notice);
        }
        async void ReadComparison(string notice=""){
            if(gone||Working)return;
            int epoch=++generation;
            var current=Selected;var previous=Reference;
            diff=null;Loading=current!=null;
            ResetFilters();changes.ItemsSource=null;
            Visible("HistoryProgress",Loading);progress.IsIndeterminate=Loading;
            Field<StackPanel>("Chips").Visibility=Visibility.Collapsed;
            Field<Grid>("Filters").IsEnabled=false;
            B("ShowInventory").IsEnabled=previous!=null;
            B("Details").IsEnabled=B("Export").IsEnabled=false;
            against.IsEnabled=against.Items.Count>1;against.ToolTip=previous==null?"可选择左侧快照之前的记录":previous.Hint;
            if(!Loading){Message(notice!=""?notice:book.Unreadable>0?book.Notice:"记录只保存在当前账户，不会自动上传。",book.Unreadable>0);return;}
            Visible("Blank",true);Visible("Reset",false);T("Empty").Text="正在核对…";
            Message("正在核对快照…");
            SnapshotDiff result=null;string error="";
            try{
                result=await Task.Run(()=>new SnapshotDiff(previous==null?null:store.Load(previous),store.Load(current)));
            }catch(Exception ex){error="快照读取失败，请刷新后重试。"+ex.Message;}
            if(gone||epoch!=generation)return;
            Loading=false;Visible("HistoryProgress",false);progress.IsIndeterminate=false;
            if(error==""&&result.Error!="")error=result.Error;
            if(error!=""){
                T("Empty").Text=error;Message("无法比较。请核对所选记录或切换到「仅看清单」。",true);return;
            }
            diff=result;Field<Grid>("Filters").IsEnabled=true;Visible("Chips",true);
            ApplyFilters();
            if(notice!="")Message(notice+(result.Count(Difference.Uncertain)>0?" 有未核实范围。":""),result.Count(Difference.Uncertain)>0);
        }
        void ResetFilters(){
            suppress=true;filter=0;search.Clear();section.SelectedIndex=0;suppress=false;typing.Stop();
        }
        public void ApplyFilters(){
            typing.Stop();
            if(diff==null||gone||Working||Loading)return;
            var words=search.Text.Trim().Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            int group=section.SelectedIndex-1;
            var matches=diff.Entries.Where(x=>group<0||(int)x.Group==group)
                .Where(x=>words.Length==0||words.All(w=>x.Search.IndexOf(w,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
            bool inventory=diff.Earlier==null;
            for(int i=0;i<filters.Length;i++){
                var b=filters[i];
                b.Visibility=inventory&&i>0&&i<4?Visibility.Collapsed:Visibility.Visible;
                int count=i==0?matches.Count:matches.Count(x=>(int)x.Kind==i-1);
                b.Content=(i==0?"全部":SnapshotText.Kinds[i-1])+"  "+count.ToString("N0");
                b.Foreground=Paint(i==filter?"#0A5DB7":i==4&&count>0?"#925108":"#435468");
                b.Background=i==filter?Paint("#DFEEFF"):Brushes.Transparent;
                b.FontWeight=i==filter?FontWeights.SemiBold:FontWeights.Normal;
                b.ToolTip=i==4?"未核实按范围计数，不会算入新增或移除。":null;
            }
            var rows=matches.Where(x=>filter==0||(int)x.Kind==filter-1).Select(x=>new ChangeLine(x)).ToList();
            changes.ItemsSource=rows;changes.SelectedIndex=rows.Count==0?-1:0;
            if(rows.Count>0)changes.ScrollIntoView(rows[0]);
            bool filtered=group>=0||filter!=0||words.Length>0;
            Visible("Blank",rows.Count==0);
            Visible("Reset",filtered&&rows.Count==0);
            T("Empty").Text=filtered?"没有符合筛选条件的项目。":"在两次检查覆盖的范围内，未发现变化。";
            B("Export").IsEnabled=rows.Count>0;B("Details").IsEnabled=rows.Count>0;
            bool uncertain=diff.Count(Difference.Uncertain)>0;
            string info=inventory?"这是当时的清单。选择较早的快照可以查看变化。":
                diff.Changes+" 项变化。同期的操作和更新也可能造成变化。";
            if(Selected.Kind==CaptureKind.Before&&inventory)info="请自行安装软件，完成后选中这份记录并点「安装后对比」。";
            if(uncertain)info=(inventory?"":diff.Changes+" 项变化。")+"有 "+diff.Count(Difference.Uncertain)+" 个范围未核实，点「未核实」查看。";
            if(filtered){
                info="筛选结果 "+rows.Count+" 项。"+(inventory?"清单共 "+Selected.Count+" 项。":"完整对比共 "+diff.Changes+" 项变化。");
                if(uncertain)info+="另有 "+diff.Count(Difference.Uncertain)+" 个范围未核实。";
            }
            Message(info,uncertain);
        }

        Window NameDialog(string title,string suggestion,string description,string action){
            var work=SystemParameters.WorkArea;
            var modal=new Window{Title="清屿",Owner=this,Icon=Icon,Width=Math.Min(work.Width,520),MaxHeight=work.Height,
                SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
                ResizeMode=ResizeMode.NoResize,Background=Brushes.White,FontSize=14,FontFamily=System.Windows.Documents.TextElement.GetFontFamily(view)};
            var frame=new StackPanel{Margin=new Thickness(24,20,24,20)};
            modal.Content=new ScrollViewer{Content=frame,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Brushes.White};
            frame.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,FontSize=20});
            frame.Children.Add(new TextBlock{Text=description,TextWrapping=TextWrapping.Wrap,LineHeight=21,
                Margin=new Thickness(0,10,0,18),Foreground=Paint("#495971")});
            frame.Children.Add(new TextBlock{Text="快照名称",FontSize=13,Margin=new Thickness(0,0,0,7)});
            var name=new TextBox{Text=suggestion,MaxLength=60,Padding=new Thickness(9,7,9,7),MinHeight=36,
                VerticalContentAlignment=VerticalAlignment.Center,BorderBrush=Paint("#3C8DE6")};
            System.Windows.Automation.AutomationProperties.SetName(name,"快照名称");frame.Children.Add(name);
            var note=new TextBlock{Text="名称只保存在本机，最多 60 个字符。",Foreground=Paint("#5B6E82"),FontSize=12.5,Margin=new Thickness(0,7,0,15)};
            frame.Children.Add(note);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            actions.Children.Add(new Button{Content="取消",IsCancel=true,Style=host.Look("Control"),MinWidth=90});
            var confirm=new Button{Content=action,IsDefault=true,Style=host.Look("Primary"),MinWidth=100,Margin=new Thickness(10,0,0,0)};
            actions.Children.Add(confirm);frame.Children.Add(actions);
            confirm.Click+=delegate{
                try{modal.Tag=SnapshotText.Name(name.Text);modal.DialogResult=true;}
                catch(IOException ex){note.Text=ex.Message;note.Foreground=Paint("#953B36");name.Focus();}
            };
            modal.ContentRendered+=delegate{name.Focus();name.SelectAll();};
            return modal;
        }
        void StartCapture(CaptureKind kind){
            if(Working||gone)return;
            if(host.runningChild||host.writing){Message("请等卸载或清理完成后再记录，以免采集到中间状态。",true);return;}
            if(book.List.Count+book.Unreadable>=SnapshotStore.Limit){Message("已达到 30 份上限，请先删除不需要的快照。",true);return;}
            bool after=kind==CaptureKind.After;
            var baseline=Selected;
            if(after&&(baseline==null||baseline.Kind!=CaptureKind.Before))return;
            if(after&&(baseline.Admin!=Sys.Admin||baseline.Scope!=Snapshot.Scope)){
                Message("请用同一账户、相同权限及相同的快照范围再次打开清屿。",true);return;
            }
            string suggested=SnapshotText.Roles[(int)kind]+" · "+DateTime.Now.ToString("MM-dd HH:mm");
            string instructions=after?"请确认安装已经完成。将与「"+baseline.Title+"」对比。同期的其他活动也可能造成变化。":
                kind==CaptureKind.Before?"先记录当前状态。保存完成后再自行安装软件，回来选中这份记录并点「安装后对比」。":
                "将重新读取软件、启动、服务、任务、浏览器、快捷方式和常用软件目录。不会改变主窗口清单或运行安装程序。";
            var dialog=NameDialog(after?"安装后对比":kind==CaptureKind.Before?"记录安装前状态":"新建系统快照",suggested,
                instructions+"\n记录含软件名和本机路径，使用当前 Windows 账户加密。不能用来还原系统。",after?"记录并对比":"开始记录");
            if(dialog.ShowDialog()!=true||gone)return;
            Record((string)dialog.Tag,kind,after?baseline.Id:"");
        }
        void Stop(){
            if(!Recording)return;
            cancel.Cancel();B("Stop").IsEnabled=false;Message("正在停止，已保存的快照不受影响。");
        }
        internal Func<string,CaptureKind,string,CancellationToken,Action<int,string>,Snapshot> Collector=
            (name,kind,parent,token,update)=>new Scanner(update,token).Capture(name,kind,parent);
        async void Record(string name,CaptureKind kind,string parent){
            if(Working||gone)return;
            cancel=new CancellationTokenSource();var cts=cancel;
            Busy(true,"正在准备快照…");
            IProgress<Tuple<int,string>> display=new Progress<Tuple<int,string>>(step=>{
                if(gone||cts!=cancel||cts.IsCancellationRequested)return;
                T("Subheading").Text=step.Item2;progress.Value=step.Item1;
            });
            string previous=T("Subheading").Text;
            SnapshotInfo created=null;string error=null;SnapshotCatalog next=null;
            try{
                await Task.Run(()=>{
                    var s=Collector(name,kind,parent,cts.Token,(n,t)=>display.Report(Tuple.Create(n,t)));
                    cts.Token.ThrowIfCancellationRequested();
                    display.Report(Tuple.Create(98,"正在加密并保存记录"));
                    created=store.Save(s,cts.Token);
                    next=store.List();
                });
            }catch(OperationCanceledException){error="已停止，本次没有新增快照。";}
            catch(Exception ex){error=(created==null?"未保存快照。":"已保存，请刷新时间线。")+ex.Message;}
            cancel=null;cts.Dispose();if(gone)return;
            T("Subheading").Text=previous;Busy(false);
            if(next!=null)UpdateList(next,created.Id,kind==CaptureKind.Before?"已保存。现在可以自行安装软件，完成后点「安装后对比」。":"");
            else{
                if(Selected!=null&&diff==null)ReadComparison(error);
                else Message(error??"未保存快照。",true);
            }
        }
        void Rename(){
            var current=Selected;if(current==null||Working||gone)return;
            var modal=NameDialog("重命名快照",current.Title,"时间、检查内容和安装配对保持不变。","保存名称");
            if(modal.ShowDialog()!=true)return;
            string newName=(string)modal.Tag;
            Mutate(()=>store.Rename(current,newName),current.Id,"已更新快照名称。");
        }
        void DeleteSelected(){
            var current=Selected;if(current==null||Working||gone)return;
            bool parent=book.List.Any(x=>x.Parent==current.Id);
            var confirm=host.Dialog("删除「"+current.Title+"」？",current.Hint+"\r\n\r\n此操作只删除这份本地快照，无法撤销。系统文件、安装的软件和隔离区备份都不会改变。"+
                (parent?"\r\n\r\n与它配对的安装后快照仍会保留，但不能再与这份记录对比。":""),"删除快照",true);
            confirm.Owner=this;
            if(confirm.ShowDialog()!=true)return;
            var other=book.List.FirstOrDefault(x=>x.Id!=current.Id);
            Mutate(()=>store.Delete(current),other==null?null:other.Id,"已删除所选快照。");
        }
        async void Mutate(Action operation,string active,string notice){
            if(Working||gone)return;
            Busy(true,"正在更新本地记录…");
            try{
                var next=await Task.Run(()=>{operation();return store.List();});
                if(!gone){Busy(false);UpdateList(next,active,notice);}
            }catch(Exception ex){
                if(!gone){Busy(false);Message("未能更新记录。"+ex.Message,true);}
            }
        }
        async void ExportCurrent(){
            if(Working||Loading||diff==null)return;
            ApplyFilters();
            var visible=changes.Items.OfType<ChangeLine>().Select(x=>x.Change).ToList();
            if(visible.Count==0)return;
            Busy(true,"正在准备离线报告…");
            try{
                string path=await SaveHistoryReport(this,diff,visible);
                if(!gone)Message(path==""?"已取消导出。":"报告已保存到 "+path);
            }catch(Exception ex){if(!gone)Message("未能导出报告。"+ex.Message,true);}
            finally{if(!gone)Busy(false);}
        }
    }
}
}
