using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace QingLi {
partial class MainWindow {
    static Snapshot HistorySample(string name,CaptureKind kind,string parent,int minute,bool installed){
        var start=new DateTime(2026,12,25,16,10,0,DateTimeKind.Local).ToUniversalTime().AddMinutes(minute);
        var s=new Snapshot{Started=start,Finished=start.AddSeconds(2),Name=name,Admin=Sys.Admin,Kind=kind,Parent=parent,Owner=LocalRecords.Owner};
        var apps=s.Begin(Track.Software,"app","当前账户 · 卸载登记");
        var login=s.Begin(Track.Startup,"login","开机启动");
        var jobs=s.Begin(Track.Task,"tasks","任务计划程序");
        var web=s.Begin(Track.Browser,"web","Chrome · 计算机策略");
        var links=s.Begin(Track.Shortcut,"desk","个人桌面");
        var directories=s.Begin(Track.Directory,"pf","软件目录 · D:");
        var services=s.Begin(Track.Service,"services","Windows 服务");
        for(int i=0;i<30;i++)apps.Add("key"+i,"应用 "+i,@"C:\Apps\Application"+i,"版本 1.0");
        web.Add("home","Chrome · HomepageLocation",@"HKEY_LOCAL_MACHINE\Software\Policies\Google\Chrome  →  HomepageLocation",installed?"www.2345.com":"example.org");
        apps.Add("lib","示例运行库",@"HKEY_LOCAL_MACHINE\Software\Example",installed?"版本 2.1":"版本 2.0");
        if(installed){
            apps.Add("app","示例阅读器",@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\DemoReader","版本 3.2.1  ·  示例软件  ·  D:\\Apps\\Reader");
            login.Add("autorun","阅读器托盘",@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run  →  ReaderTray",@"D:\Apps\Reader\Tray.exe");
            jobs.Add("task","自动检查更新",@"\Reader\Update",@"启用  ·  D:\Apps\Reader\Update.exe");
            links.Add("new","示例阅读器.lnk",@"C:\Users\Demo\Desktop\示例阅读器.lnk",@"D:\Apps\Reader\Reader.exe");
            directories.Add("new","Reader",@"D:\Apps\Reader","一级目录");
            services.Skip("部分服务信息无法读取");
        }else{
            links.Add("old","旧版阅读器.lnk",@"C:\Users\Demo\Desktop\旧版阅读器.lnk",@"D:\Apps\Reader\Old.exe");
            services.Add("helper","示例服务","service","按需");
        }
        return s;
    }
    static void AwaitHistory(HistoryWindow window){
        var sw=Stopwatch.StartNew();
        Tick();while((window.Loading||window.Working)&&sw.ElapsedMilliseconds<10000)Pump(15);
        Tick();if(window.Loading||window.Working)throw new Exception("history did not settle");
    }
    static void PushButton(Button b){
        if(!b.IsEnabled||!b.IsVisible)throw new Exception("unavailable: "+b.Name+" "+b.Content);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));Tick();
    }
    static void ReplyToHistory(HistoryWindow w,string button,string name,bool accept){
        bool handled=false;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
        timer.Tick+=delegate{
            var modal=w.OwnedWindows.OfType<Window>().FirstOrDefault(x=>x.IsVisible);
            if(modal==null)return;
            timer.Stop();handled=true;
            var controls=Tree((DependencyObject)modal.Content).ToList();
            var edit=controls.OfType<TextBox>().FirstOrDefault(t=>!t.IsReadOnly);
            if(edit!=null)edit.Text=name;
            if(!accept){modal.DialogResult=false;return;}
            var action=controls.OfType<Button>().First(b=>!b.IsCancel);
            action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,action));
        };
        timer.Start();PushButton(w.Field<Button>(button));timer.Stop();
        if(!handled)throw new Exception("missing prompt "+button);
        AwaitHistory(w);
    }
    void CheckIgnoreUi(){
        string id=Guid.NewGuid().ToString("N"),dir=TestPaths.Create(id);
        var settings=focusRules;
        try{
            focusRules=new FocusRules(new LocalRecords(dir));
            Go(0);Tick();
            var item=Current.Row;int initial=shown.Count;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
            timer.Tick+=delegate{
                var modal=OwnedWindows.OfType<Window>().FirstOrDefault(x=>x.IsVisible);
                if(modal==null)return;
                timer.Stop();modal.DialogResult=true;
            };
            timer.Start();Click(0,"focus");timer.Stop();Tick();
            Verify(focusRules.Matches(item)&&!shown.Any(x=>x.Row==item)&&shown.Count==initial-1&&Get<Button>("Muted").IsVisible,"ignore hides only selected application in Focus");
            Go(3);Tick();Verify(shown.Any(x=>x.Row==item)&&Picks.Count==0,"software remains searchable and unselected");
            Go(0);Tick();PushButton(Get<Button>("Muted"));
            Verify(choice==17&&shown.Count==1&&Current.Row.MutedId!=""&&!Current.Row.Can&&Current.Row.Remove==null,"ignored application can be reviewed without actions");
            Click(0,"focus");Tick();
            Verify(focusRules.Count==0&&shown.Count==initial&&shown.Any(x=>x.Row==item),"restore original focus list");
        }finally{
            focusRules=settings;HideNotice();Go(3);
            if(TestPaths.Owns(dir,id))Directory.Delete(dir,true);
        }
    }
    void HistorySampleTests(){
        string id=Guid.NewGuid().ToString("N"),dir=TestPaths.Create(id);
        var store=new SnapshotStore(new LocalRecords(dir));
        var win=new HistoryWindow(this,store);
        var previous=Current.Row;
        try{
            HideWindow(win);win.Show();AwaitHistory(win);
            Verify(win.Field<Grid>("FirstUse").IsVisible&&!Directory.Exists(store.Folder)&&!Directory.EnumerateFileSystemEntries(dir).Any(),"empty history is read-only");
            Snap("history-start",win.view);
            win.Collector=(name,kind,parent,token,report)=>HistorySample(name,kind,parent,1,false);
            ReplyToHistory(win,"Before","安装示例阅读器前",true);
            Verify(store.List().List.Count==1&&win.Field<Button>("After").IsVisible,"create installation baseline");
            var baseline=store.List().List.First();
            Snap("history-before",win.view);
            win.Close();
            store.Save(HistorySample("中间记录",CaptureKind.Manual,"",3,false),CancellationToken.None);
            win=new HistoryWindow(this,store);HideWindow(win);win.Show();AwaitHistory(win);
            var timeline=win.Field<ListBox>("Timeline");
            timeline.SelectedIndex=1;AwaitHistory(win);
            win.Collector=(name,kind,parent,token,report)=>HistorySample(name,kind,parent,9,true);
            ReplyToHistory(win,"After","安装示例阅读器后",true);
            var list=win.Field<ListBox>("Changes");
            var against=win.Field<ComboBox>("Against");
            Verify(((SnapshotInfo)against.SelectedItem).Id==baseline.Id&&list.Items.Count==9,"post-install matches chosen earlier baseline after reopening, includes uncertainty");
            Snap("history",win.view);
            against.IsDropDownOpen=true;Pump(140);
            Verify(against.IsDropDownOpen&&against.Items.Count==3&&against.ItemContainerGenerator.ContainerFromIndex(1)!=null,"baseline list opens and all earlier options are rendered");
            against.IsDropDownOpen=false;against.SelectedIndex=1;AwaitHistory(win);
            Verify(((SnapshotInfo)against.SelectedItem).Id!=baseline.Id&&list.Items.Count==9,"manually select another baseline");
            against.SelectedIndex=2;AwaitHistory(win);
            var sampleDiff=new SnapshotDiff(store.Load(baseline),store.Load(store.List().List.First()));
            Reports.Save(Path.GetFullPath("build/history-example.html"),Reports.Changes(sampleDiff,sampleDiff.Entries,false),false);
            var chips=win.Field<StackPanel>("Chips").Children.OfType<Button>().ToArray();
            PushButton(chips[2]);Verify(list.Items.Count==2,"filter only modifications");
            win.Field<TextBox>("Search").Text="example.org";Pump(200);
            Verify(list.Items.Count==1&&((ChangeLine)list.SelectedItem).Change.After.Contains("2345.com"),"search matches an old domain");
            win.Width=760;win.Height=510;Tick();Snap("history-small",win.view);
            Verify(win.Field<Button>("Export").IsVisible&&win.Field<Button>("Before").ActualWidth>80&&chips.Last().TranslatePoint(new Point(chips.Last().ActualWidth,0),win.view).X<win.view.ActualWidth,"compact chips fit and export reachable");
            PushButton(win.Field<Button>("Clear"));Pump(200);PushButton(chips[4]);
            Verify(list.Items.Count==1&&((ChangeLine)list.SelectedItem).Change.Kind==Difference.Uncertain,"unreadable source does not inflate removals");
            PushButton(win.Field<Button>("ShowInventory"));AwaitHistory(win);
            Verify(against.SelectedIndex==0&&list.Items.Count>30,"can view the complete later inventory");
            win.Field<ComboBox>("Group").SelectedIndex=(int)Track.Directory+1;Tick();
            Verify(list.Items.Count==1,"category filter");
            ReplyToHistory(win,"Rename","阅读器安装完成",true);
            Verify(store.List().List.First().Title=="阅读器安装完成","rename via history dialog");
            ReplyToHistory(win,"Delete","",false);
            Verify(store.List().List.Count==3,"cancel delete");
            ReplyToHistory(win,"Delete","",true);
            Verify(store.List().List.Count==2&&store.List().List.Last().Id==baseline.Id,"delete selected copy only");
            win.Collector=(name,kind,parent,token,report)=>{
                while(!token.WaitHandle.WaitOne(15))token.ThrowIfCancellationRequested();
                token.ThrowIfCancellationRequested();return null;
            };
            var stop=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
            stop.Tick+=delegate{
                if(win.Recording){stop.Stop();PushButton(win.Field<Button>("Stop"));}
            };
            stop.Start();ReplyToHistory(win,"Create","取消示例",true);stop.Stop();
            Verify(store.List().List.Count==2&&previous==Current.Row&&!busy,"cancel leaves timeline and main selection unchanged");
            var next=HistorySample("不同权限",CaptureKind.Manual,"",45,true);next.Admin=!Sys.Admin;
            store.Save(next,CancellationToken.None);
            PushButton(win.Field<Button>("Reload"));AwaitHistory(win);
            timeline.SelectedIndex=0;AwaitHistory(win);
            Verify(against.SelectedIndex==0&&list.Items.Count>0,"different privileges default to inventory only");
            against.SelectedIndex=1;AwaitHistory(win);
            Verify(list.Items.Count==0&&!win.Field<Button>("Export").IsEnabled&&win.Field<TextBlock>("Empty").Text.Contains("权限不同"),"explicit mismatch shows explanation without fabricated changes");
            PushButton(win.Field<Button>("ShowInventory"));AwaitHistory(win);
            Verify(list.Items.Count>0&&win.Field<Button>("Export").IsEnabled,"return to inventory from mismatch");
            var paired=HistorySample("已删除之前的记录",CaptureKind.After,baseline.Id,55,true);
            store.Save(paired,CancellationToken.None);store.Delete(baseline);
            PushButton(win.Field<Button>("Reload"));AwaitHistory(win);timeline.SelectedIndex=0;AwaitHistory(win);
            Verify(against.SelectedIndex==0&&win.Field<TextBlock>("Notice").Text.Contains("配对"),"deleted baseline does not silently switch installed pair");
        }finally{
            if(win.IsVisible)win.Close();
            if(TestPaths.Owns(dir,id))
                Directory.Delete(dir,true);
        }
    }
}
}
