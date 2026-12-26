using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.IO;
using System.Threading;
using System.Windows.Threading;
using System.Diagnostics;
namespace QingLi {
partial class MainWindow {
    static int asserts;
    static void Verify(bool value,string msg){if(!value)throw new Exception(msg);Console.WriteLine("OK "+msg);asserts++;}
    static void Tick(){Dispatcher.CurrentDispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);}
    static void HideWindow(Window f){f.WindowStartupLocation=WindowStartupLocation.Manual;f.Left=-4200;f.Top=-3500;f.ShowInTaskbar=false;f.Opacity=0;}
    static void Snap(string name,FrameworkElement element){
        Tick();element.UpdateLayout();
        var main=Window.GetWindow(element) as MainWindow;
        if(main!=null){main.MoveIndicator(main.page,false);Tick();}
        var bmp=new RenderTargetBitmap((int)element.ActualWidth,(int)element.ActualHeight,96,96,PixelFormats.Pbgra32);
        bmp.Render(element);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
        using(var s=File.Create("test\\"+name+".png"))png.Save(s);
    }
    IEnumerable<Button> ActionButtons(int i){
        var container=list.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem;
        if(container==null)throw new Exception("No item at "+i);
        return Tree(container).OfType<Button>().Concat(list.SelectedIndex==i?Tree(Get<Border>("Inspector")).OfType<Button>():Enumerable.Empty<Button>());
    }
    static IEnumerable<DependencyObject> Tree(DependencyObject element){
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++){
            var c=VisualTreeHelper.GetChild(element,i);yield return c;foreach(var d in Tree(c))yield return d;
        }
    }
    void Click(int index,string id){
        var b=ActionButtons(index).First(x=>(string)x.Tag==id);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));Tick();
    }
    static void Pump(int ms){
        var sw=Stopwatch.StartNew();
        while(sw.ElapsedMilliseconds<ms){Tick();Thread.Sleep(10);}
        Tick();
    }
    void CheckFold(bool collapse){
        var rail=Get<ColumnDefinition>("Rail");
        double start=rail.ActualWidth,target=collapse?72:ExpandedRail;
        var observed=new List<double>();
        var surface=Get<Border>("RailSurface");
        SizeChangedEventHandler changed=delegate(object sender,SizeChangedEventArgs args){
            if(args.WidthChanged)observed.Add(args.NewSize.Width);
        };
        surface.SizeChanged+=changed;
        Fold(collapse);
        Pump(520);
        surface.SizeChanged-=changed;
        Console.WriteLine("Rail: "+string.Join(",",observed));
        Verify(!SystemParameters.ClientAreaAnimation||observed.Any(w=>w>76&&w<ExpandedRail-4),"sidebar passes through intermediate widths");
        Verify(observed.All(w=>w>=72&&w<=ExpandedRail)&&Math.Abs(target-rail.ActualWidth)<1&&Math.Abs(start-target)>1,"sidebar settles cleanly");
    }
    void CheckMessages(){
        var n=Get<Border>("Notice");
        var details=Get<Button>("MoreNotice");
        var body=Get<TextBox>("NoticeBody");
        var last=Get<Button>("LastNotice");
        var h=list.ActualHeight;
        var normal=state.Text;
        var access=Get<TextBlock>("Access");
        string had=access.Text;
        access.Text="管理员权限";
        Report("已移入隔离区 1 项","可在「隔离与恢复」中找回。");Tick();
        Snap("status",root);
        Verify(access.TranslatePoint(new Point(access.ActualWidth,0),root).X+8<Get<Button>("Fold").TranslatePoint(new Point(),root).X,"admin label leaves a gap before sidebar button");
        access.Text=had;
        Verify(n.IsVisible&&!state.IsVisible&&noticeTimer.IsEnabled&&noticeTimer.Interval.TotalSeconds==4&&list.ActualHeight==h,"inline success has timer without resizing list");
        Pump(4650);
        Console.WriteLine("Notice trace: visible="+n.IsVisible+", alpha="+n.Opacity+", timer="+noticeTimer.IsEnabled+", hover="+n.IsMouseOver+", last="+last.IsVisible+", state="+state.IsVisible+"/"+state.Text+", before="+normal+", height="+list.ActualHeight+"/"+h+", B="+busy+", C="+runningChild);
        Verify(!n.IsVisible&&last.IsVisible&&state.IsVisible&&state.Text==normal&&list.ActualHeight==h,"auto-dismiss returns to prior status");
        last.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(body.IsVisible&&body.Text.Contains("找回")&&!noticeTimer.IsEnabled,"last operation details can be recalled");
        details.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(!body.IsVisible&&noticeTimer.IsEnabled,"timeout resumes when details close");
        FadeNotice();
        Report("目标发生变化，保留该文件。","核对详情",true);
        Pump(250);
        Verify(n.IsVisible&&noticeTimer.Interval.TotalSeconds==10&&Get<TextBlock>("NoticeText").Text.Contains("保留"),"new warning survives previous fade");
        HideNotice();Tick();
        Verify(!noticeTimer.IsEnabled&&last.IsVisible&&state.IsVisible,"manual dismiss stops timeout");
        SetBusy(true,true);Report("未能启动卸载程序。","演示",true);SetBusy(false,false);
        Verify(noticeTimer.IsEnabled&&n.IsVisible,"pre-launch failures also auto-dismiss");
        HideNotice();
    }
    public static void Demo(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var f=new MainWindow(false);HideWindow(f);
        f.Width=1220;f.Height=780;f.Show();Tick();f.Samples();f.Go(3);
        f.state.Text="演示数据";Tick();
        f.CheckIgnoreUi();
        Verify(Child<ScrollViewer>(f.Get<DockPanel>("Side")).ScrollableHeight==0,"normal navigation fits including snapshots");
        var chooser=f.PathDialog(@"D:\Program Files (x86)\360",false);
        HideWindow(chooser);
        bool refused=false;
        chooser.ContentRendered+=delegate{
            Snap("location-dialog",(FrameworkElement)chooser.Content);
            var choicePath=Tree((DependencyObject)chooser.Content).OfType<TextBox>().Single();
            choicePath.Text=@"\\server\share";
            Tree((DependencyObject)chooser.Content).OfType<Button>().Single(x=>x.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            refused=chooser.IsVisible&&chooser.Tag==null;
            chooser.DialogResult=false;
        };
        Verify(chooser.ShowDialog()==false&&refused,"choicePath chooser rejects network and keeps dialog open");
        var scopePlace=new ScanLocation(Path.GetFullPath("test"),true);
        var sampleSpot=new Row{Name="演示程序",ProgramFile=Path.Combine(scopePlace.PathName,"App.exe"),Tags=QingLi.Tag.App};
        f.data.Add(sampleSpot);f.locationScope=scopePlace;f.Filter();Tick();
        Verify(f.Get<Border>("ScopeBar").IsVisible&&f.shown.Count==1&&f.Current.Row==sampleSpot,"scoped application list");
        f.Navigate(1);Tick();Verify(!f.Get<Border>("ScopeBar").IsVisible,"other pages stay unfiltered");
        f.Navigate(3);Tick();Verify(f.shown.Count==1&&f.Get<Border>("ScopeBar").IsVisible,"return keeps location");
        f.Get<Button>("ExitScope").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        f.data.Remove(sampleSpot);f.Go(3);Tick();
        Verify(f.locationScope==null&&!f.Get<Border>("ScopeBar").IsVisible,"exit location returns to all software");
        Verify(f.shown.Count==8,"software group");
        var menu=f.Menu(f.filter);bool clicked=false;
        f.AddOption(menu,"来自快捷方式",()=>clicked=true,"\uE73E");
        var option=(MenuItem)menu.Items[0];
        menu.ApplyTemplate();option.ApplyTemplate();
        option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,option));
        Verify(clicked&&menu.Style!=null&&option.Style!=null,"filter menu option");
        Verify(f.Get<Button>("FilterButton").ActualWidth>100,"filter button available");
        Verify(f.Get<Border>("Inspector").IsVisible&&f.Get<Border>("Inspector").DataContext==f.Current,"automatic preview on wide window");
        f.Click(0,"expand");Snap("software",f.root);
        f.HistorySampleTests();
        f.RelationSample();
        Verify(f.Picks.Count==0,"viewing details does not select for cleanup");
        Verify(f.open==f.shown[0]&&f.Current==f.shown[0],"whole row toggles");
        Verify(f.ActionButtons(0).Count(x=>x.IsVisible&&(string)x.Tag=="uninstall")==1,"one visible uninstall action");
        Verify(!f.ActionButtons(1).Any(x=>x.IsVisible&&(string)x.Tag=="uninstall"),"no action on collapsed row");
        var prompt=f.RemovalDialog(f.open.Row);
        HideWindow(prompt);
        bool safe=false;
        prompt.ContentRendered+=delegate{
            var buttons=Tree((DependencyObject)prompt.Content).OfType<Button>().ToList();
            safe=buttons.Any(x=>x.IsCancel)&&buttons.All(x=>!x.IsDefault);
            Snap("confirm",(FrameworkElement)prompt.Content);
            prompt.DialogResult=false;
        };
        Verify(prompt.ShowDialog()==false&&safe,"confirmation defaults to cancel");
        f.Click(1,"expand");Verify(!f.shown[0].IsOpen&&f.shown[1].IsOpen,"one open entry");
        Verify(f.ActionButtons(1).Any(x=>x.IsVisible&&(string)x.Tag=="folder")&&!f.ActionButtons(1).Any(x=>x.IsVisible&&(string)x.Tag=="uninstall"),"missing uninstaller has only directory");
        f.Get<Button>("CloseInspector").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();Verify(f.open==null&&!f.Get<Border>("Inspector").IsVisible,"close inspector");f.ToggleInspector();Tick();
        for(int j=0;j<f.pages.Length;j++){f.Go(j);Tick();Verify(f.list.Items.Count==f.shown.Count,"category "+j);}
        f.Go(3);f.choice=1;f.Filter();Verify(f.shown.Count==3&&f.shown.All(x=>x.Row.Unregistered),"unregistered");
        f.choice=2;f.Filter();Verify(f.shown.Count==2&&f.shown.All(x=>x.Row.Links!=null),"shortcuts");
        f.choice=3;f.Filter();Verify(f.shown.Count==5&&f.shown.All(x=>x.Row.Remove!=null),"removable");
        f.search.Text=@"D:\Program Files";f.Filter();Verify(f.shown.Count==1,"D drive");
        f.search.Text=@"360   D:\";f.Filter();Verify(f.shown.Count==1&&f.shown[0].Row.Name.Contains("360"),"words can match drive and product in reverse order");
        f.search.Text="missing----";f.Filter();Verify(f.shown.Count==0&&f.Get<StackPanel>("Blank").IsVisible,"empty result");
        f.Reset();f.sortBy=1;f.Filter();Verify(f.shown.First().Name.StartsWith("2345"),"name sort");
        f.Go(2);f.choice=5;f.Filter();Verify(f.shown.Count==3,"missing paths");
        f.choice=6;f.Filter();Verify(f.shown.Count==2&&f.shown.All(x=>x.Row.Can),"actionable missing");
        f.choice=0;f.Filter();Tick();
        Verify(f.Picks.Count==0&&!f.Get<Border>("Tray").IsVisible,"unchecked by default");
        var check=Child<CheckBox>(f.list.ItemContainerGenerator.ContainerFromIndex(0));check.IsChecked=true;Tick();
        Verify(f.Picks.Count==1&&f.Get<Border>("Tray").IsVisible,"checkbox opens review");
        f.Click(0,"expand");Snap("registry",f.root);
        f.Go(3);Verify(f.Picks.Count==1,"cross category");
        f.Go(9);Verify(f.Picks.Count==0,"separate restore scope");
        f.Go(1);f.ClearPicks();f.ToggleBatch();Tick();Verify(f.Picks.Count==1&&f.CacheEligible(f.Picks[0]),"cache only");
        f.ClearPicks();Verify(f.Picks.Count==0,"clear picks");
        f.Go(3);f.Width=840;f.Height=580;Tick();
        Verify(!f.Get<Border>("Inspector").IsVisible,"narrow window shows full list by default");
        f.Click(0,"expand");Snap("small",f.root);
        Verify(f.Get<Border>("Inspector").IsVisible&&f.Get<Grid>("Center").TranslatePoint(new Point(f.Get<Grid>("Center").ActualWidth,0),f.root).X<=f.Get<Border>("Inspector").TranslatePoint(new Point(),f.root).X,"inspector never overlaps list");
        Verify(!f.Get<TextBlock>("LocationLabel").IsVisible&&f.Get<Button>("Location").IsVisible&&f.Get<TextBlock>("Heading").ActualWidth>108,"compact location shortcut preserves title");
        Verify(f.Get<Grid>("FindBar").ActualWidth>=155&&f.search.ActualWidth>75,"compact width");
        var scroll=Child<ScrollViewer>(f.list);
        Verify(scroll.ScrollableWidth==0,"no horizontal scroll");
        Verify(Child<ScrollViewer>(f.Get<DockPanel>("Side")).ScrollableHeight==0,"compact navigation fits");
        f.Get<Button>("FirstFilter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(f.choice==1&&f.shown.Count==3,"one click unregistered");
        f.Get<Button>("SecondFilter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(f.choice==3&&f.shown.Count==5,"one click uninstallable");
        f.Get<Button>("SecondFilter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(f.shown.Count==8,"clear inline filter");
        f.Go(2);f.Get<Button>("SecondFilter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(f.choice==6&&f.shown.Count==2,"one click actionable stale paths");
        f.Go(3);f.search.Text="360";f.choice=2;f.Filter();Tick();
        f.Click(0,"expand");var expanded=f.open.Row;f.Navigate(2);Tick();f.Navigate(3);Tick();
        Verify(f.choice==2&&f.search.Text=="360"&&f.open!=null&&f.open.Row==expanded,"navigation restores query and open item");
        string path=@"D:\Program Files (x86)\"+new string('B',175)+@"\App.exe";
        for(int i=0;i<3500;i++)f.data.Add(new Row{Name="程序 "+i,Place=path,Kind="独立程序",Tags=QingLi.Tag.App,Unregistered=true,Tip="未找到卸载器"});
        f.Go(3);Tick();
        Verify(f.shown.Count==3508&&Tree(f.list).OfType<ListBoxItem>().Count()<50,"virtual list for 3508 entries");
        scroll.ScrollToVerticalOffset(8600);Tick();
        double pos=scroll.VerticalOffset;
        Verify(pos>8000,"scroll deep");
        f.Navigate(1);Tick();f.Navigate(3);Tick();
        Verify(Math.Abs(pos-scroll.VerticalOffset)<2,"restore scroll offset");
        var last=f.shown.Last();f.list.ScrollIntoView(last);Tick();
        f.Click(f.shown.Count-1,"expand");
        Verify(f.open==last&&scroll.ScrollableWidth==0,"long path expands and wraps");
        var header=f.ActionButtons(f.shown.Count-1).First(x=>(string)x.Tag=="expand");
        Verify(header.ActualHeight<=72&&Tree(f.Get<Border>("Inspector")).OfType<TextBlock>().Any(x=>x.Text==last.Location&&x.ActualHeight>28),"long path wraps in inspector only");
        Verify(f.Get<Button>("FilterButton").IsEnabled,"toolbar operable");
        f.Go(2);f.shown[0].Pick=true;Tick();
        var dialog=f.Dialog("核对",f.ReviewText(f.Picks,Plan.Isolate),"确认处理");
        HideWindow(dialog);
        dialog.ContentRendered+=delegate{dialog.DialogResult=false;};
        Verify(dialog.ShowDialog()==false&&f.Picks.Count==1,"cancel review keeps selection");
        f.Go(9);f.shown[0].Pick=true;Tick();
        Verify(f.Get<Button>("Purge").IsVisible&&(string)f.Get<Button>("Review").Content=="恢复所选","restore actions isolated from cleanup");
        f.Samples();f.Width=1220;f.Height=780;
        string root360=@"C:\Users\Demo\AppData\Roaming\360browser";
        var candidate=new Row{Tags=QingLi.Tag.App|QingLi.Tag.Focus|QingLi.Tag.Web|QingLi.Tag.Junk,Name="360browser",Kind="疑似卸载残留",Op=Op.Files,Place=root360,
            Area=new Root(root360,"360browser",Mode.Folder),Parts=new List<Piece>{new Piece(@"bkinfo\videoinfo\"+new string('a',32),30520072,0)},
            Subdirs=new List<string>{"bkinfo",@"bkinfo\videoinfo"},Bytes=30520072,Why="在已检查的位置未发现安装登记、程序文件或后台活动。请先核对其他账户和便携版是否还需要此目录。",
            Detail="仅发现符合规则的旧缓存或临时文件，最近 24 小时没有文件更新。共 1 个文件、2 个子目录，占用 29.1 MB。确认后可将整个目录移入本盘隔离区。"};
        f.data.Insert(0,candidate);
        string shared=@"D:\ProgramData\Quark";
        f.data.Insert(1,new Row{Tags=QingLi.Tag.App|QingLi.Tag.Focus|QingLi.Tag.Web|QingLi.Tag.Junk,Name="Quark",Kind="疑似卸载残留",Op=Op.Files,Place=shared,
            Area=new Root(shared,"Quark",Mode.Folder,true),SystemWide=true,Parts=new List<Piece>{new Piece(@"videoCache\apolloCache\"+new string('b',32),326648,0)},
            Subdirs=new List<string>{"videoCache",@"videoCache\apolloCache"},Bytes=326648,Why=candidate.Why,Detail="共 1 个文件、2 个子目录，占用 319 KB。"});
        f.Go(3);f.choice=10;f.Filter();Tick();f.Click(0,"expand");Snap("folder",f.root);
        Verify(f.shown.Count==2&&f.shown.All(x=>x.Row.Whole),"residue folder filter");
        Verify(f.ActionButtons(0).Any(b=>b.IsVisible&&(string)b.Tag=="isolateFolder"),"direct folder confirmation button");
        Verify(f.ReviewText(new List<Row>{candidate},Plan.Isolate).Contains(root360),"review shows full directory path");
        Verify(!f.shown[1].Row.Can||Sys.Admin,"shared locations protected");
        f.Go(1);f.ToggleBatch();Verify(!candidate.Pick,"select caches never includes whole folders");
        f.Samples();f.state.Text="演示数据";
        int nr=0;
        foreach(string name in new[]{"企业微信","360 安全浏览器","夸克浏览器","驱动精灵","2345 看图王","软件管家"}){
            string dir=nr>=4?@"C:\Users\Public\Desktop":nr%2==1?@"C:\Users\Demo\AppData\Roaming\Microsoft\Windows\Start Menu\Programs":@"C:\Users\Demo\Desktop";
            string target=nr==0?@"D:\Program Files (x86)\WXWork\WXWork.exe":@"D:\Program Files\"+name+@"\App.exe";
            string place=Path.Combine(dir,name+".lnk");
            f.data.Add(new Row{Name=name,Kind="快捷方式",Area=new Root(dir,name,Mode.Link,nr>=4),SystemWide=nr>=4,Place=place,Folder=dir,Links=new List<string>{place},
                Tags=QingLi.Tag.App|QingLi.Tag.Junk|QingLi.Tag.Hidden,Op=Op.Files,Missing=true,Bytes=1450,LinkTarget=target,Why="目标程序已不存在。只隔离此 .lnk 快捷方式，不会处理目标程序或所在文件夹。",Detail="目标程序　"+target});
            nr++;
        }
        f.Go(3);Tick();
        Verify(f.Get<Button>("BrokenFilter").IsVisible,"stale shortcut filter discoverable in default list");
        f.Get<Button>("BrokenFilter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(f.shown.Count==6&&f.BatchMissing&&f.cache.IsVisible,"missing filter enables batch control");
        f.cache.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(f.Picks.Count==(Sys.Admin?6:4)&&f.Picks.All(x=>x.Broken&&x.Can),"batch picks only eligible shortcuts");
        Verify(Sys.Admin||f.shown[4].LockVisible==Visibility.Visible&&f.shown[4].Status.Contains("管理员"),"locked items explain admin requirement");
        f.shown[2].Pick=f.shown[3].Pick=false;f.Click(0,"expand");Snap("batch",f.root);
        Verify(f.Current.Row.Name=="企业微信"&&f.Picks.Count==(Sys.Admin?4:2),"preview and checked items remain independent");
        var elsewhere=f.data.First(r=>r.Can&&r.Op==Op.Key);
        elsewhere.Pick=true;
        f.ToggleBatch();Tick();
        Verify(f.cache.Content.ToString()=="取消本页失效项"&&f.shown.All(x=>!x.Row.Can||x.Pick),"select all eligible on current page");
        f.ToggleBatch();Tick();
        Verify(f.Picks.Single()==elsewhere,"clear visible batch keeps other categories");
        f.shown[0].Pick=true;f.shown[1].Pick=true;
        f.search.Text="企业";f.Filter();Tick();
        f.Get<Button>("ViewPicks").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(f.page==7&&f.choice==7&&f.shown.Count==f.Picks.Count&&f.shown.Any(e=>e.Row==elsewhere),"review sees checked items beyond search and category");
        f.shown.Single(e=>e.Row==elsewhere).Pick=false;Tick();
        f.Get<Button>("ViewPicks").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(f.page==3&&f.choice==11&&f.search.Text=="企业"&&f.shown.Count==1&&!elsewhere.Pick,"back restores query and filter but preserves unchecks");
        f.search.Clear();f.Filter();Tick();f.Click(0,"expand");
        f.Width=824;f.Height=549;Tick();
        var shortLabel=f.Get<TextBlock>("Access");var role=shortLabel.Text;shortLabel.Text="管理员权限";Tick();
        Verify(shortLabel.TranslatePoint(new Point(shortLabel.ActualWidth,0),f.root).X+6<f.Get<Button>("Fold").TranslatePoint(new Point(),f.root).X,"admin label fits narrow header");shortLabel.Text=role;
        Verify(f.Get<Button>("Review").IsVisible&&f.Get<Button>("Review").TranslatePoint(new Point(f.Get<Button>("Review").ActualWidth,0),f.root).X<=f.Get<Border>("Inspector").TranslatePoint(new Point(),f.root).X,"compact review button remains reachable");
        f.Width=1220;f.Height=780;Tick();
        Pump(260);f.CheckFold(true);Tick();Verify(f.Get<ColumnDefinition>("Rail").ActualWidth<80,"sidebar compact");
        f.WaitForWizard(true);
        Verify(!f.Get<Button>("UninstallSelected").IsEnabled&&!f.Get<Button>("IsolateSelected").IsEnabled,"concurrent inspector writes blocked");
        f.Report("正在卸载「360 安全卫士」，可以继续浏览、搜索和勾选。","退出后仅复查本程序。");
        f.state.Text="卸载进行中";Tick();Snap("background",f.root);
        Verify(!f.noticeTimer.IsEnabled&&!f.Get<Button>("Dismiss").IsVisible,"running process status stays visible");
        Verify(f.list.IsEnabled&&f.search.IsEnabled&&f.nav.All(x=>x.IsEnabled)&&!f.quick.IsEnabled&&!f.Get<Button>("Review").IsEnabled,"navigation while wizard active and conflicting writes blocked");
        f.Navigate(2);f.search.Text="360";f.Filter();Tick();
        Verify(f.shown.Count>0&&f.page==2,"search during wizard");
        f.Navigate(3);Tick();
        f.WaitForWizard(false);f.Report("「360 安全卫士」仍有程序文件。若另一个向导仍在运行，请等它结束后再复查。","返回码 1",true);
        Verify(f.Get<Border>("Notice").IsVisible&&f.Get<Button>("Dismiss").IsVisible,"inline result replaces modal window");
        f.Get<Button>("Dismiss").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(!f.Get<Border>("Notice").IsVisible,"dismiss result");
        f.CheckFold(false);
        f.Fold(true);Pump(110);f.Fold(false);Pump(360);
        Verify(f.Get<ColumnDefinition>("Rail").ActualWidth==f.ExpandedRail&&f.Get<StackPanel>("Brand").Opacity==1,"quick reversal restores header and layout");
        f.ClearPicks();f.Go(3);f.state.Text="演示数据";Tick();f.CheckMessages();
        f.SetBusy(true,false);Tick();
        Verify(f.Get<FrameworkElement>("Wheel").IsVisible&&f.Get<FrameworkElement>("BigWheel").Visibility==Visibility.Visible&&!f.Get<TextBlock>("EmptySymbol").IsVisible,"spinner during scan");
        f.SetBusy(false,false);f.Go(6);Tick();
        Verify(f.Choices().Contains(12),"homepage diagnosis filter");
        f.Get<Button>("PageChecks").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(f.shown.Count==1&&f.shown.All(e=>e.Row.BrowserCheck),"homepage shortcut filters out unrelated browsers");
        var testPolicy=new RegSpot(false,false,@"Software\Policies\Google\Chrome","HomepageLocation");
        var web=new Row{Tags=QingLi.Tag.Reg|QingLi.Tag.Web,Name="Chrome  ·  主页按钮  ·  www.2345.com",Place=testPolicy.Label,
            Tip="导航网址",BrowserCheck=true,BrowserPage="chrome://policy",Kind="浏览器策略",RegistrySource=testPolicy,Reg=testPolicy,Op=Op.Value,
            Why="当前账户的强制策略。影响主页按钮，打开浏览器时的跳转还需检查启动页。",
            Detail="在 chrome://policy 核对来源。 常见导航网址也可能是主动设置的。只备份并移除此值。"};
        f.data.Add(web);f.Filter();Tick();f.Click(0,"expand");
        Verify(f.Current.Row==web&&f.Current.Location==@"HKEY_CURRENT_USER\Software\Policies\Google\Chrome"&&f.Current.SecondValue=="HomepageLocation","Regedit address and right-hand name are separate");
        Verify(f.Get<Button>("RepairSelected").IsVisible&&f.Get<Button>("RefreshPolicies").IsVisible&&!web.Pick,"direct repair visible with no auto-selection");
        Verify(f.ReviewText(new List<Row>{web},Plan.Isolate).Contains("HomepageLocation")&&!f.ReviewText(new List<Row>{web},Plan.Isolate).Contains("文件夹"),"single policy review explains URL removal");
        var example=f.data.Single(x=>x.BrowserCheck&&x!=web);
        example.Name="Edge  ·  RestoreOnStartup";example.Tip="仅查看";
        example.RegistrySource=new RegSpot(true,false,@"Software\Policies\Microsoft\Edge","RestoreOnStartup");
        example.Place=example.RegistrySource.Label;
        f.Go(6);f.ShortcutFilter(12);Tick();f.Click(0,"expand");
        var linkRow=new Row{Tags=QingLi.Tag.Web,Name="Google Chrome  ·  www.2345.com",Place=@"D:\Google Chrome.lnk",
            BrowserCheck=true,Kind="浏览器快捷方式",Op=Op.BrowserLink,BrowserHost="www.2345.com",BrowserProduct="Chrome",Folder=@"D:\",
            Why="从这个快捷方式打开 Chrome 时，参数中带有网址。自建网页快捷方式也可能如此。",
            Detail="只移除单独附加的网页地址，保留程序、图标和其他参数。手动创建的网站入口请保留。"};
        f.data.Add(linkRow);
        f.data.Add(new Row{Tags=QingLi.Tag.Web,Name="Chrome  ·  启动页  ·  www.hao123.com",Place=@"C:\Users\Demo\AppData\Local\Google\Chrome\User Data\Default\Secure Preferences",
            Kind="浏览器偏好",BrowserProduct="Chrome",BrowserPage="chrome://settings/onStartup",Tip="在浏览器中改",BrowserCheck=true});
        f.data.Add(new Row{Tags=QingLi.Tag.Web,Name="示例标签页扩展",Kind="浏览器扩展",BrowserProduct="Edge",BrowserPage="edge://extensions",BrowserCheck=true,
            Tip="可能改动页面",Why="Edge / Default 中此扩展声明可更改新标签页。目录存在不代表正在启用。"});
        f.Go(6);f.ShortcutFilter(12);Tick();f.Click(0,"expand");
        Verify(f.Get<Button>("CopyBrowserPage").IsVisible&&f.Current.BrowserPageLabel.Contains("策略"),"dedicated policy-page copy button");
        Verify(f.ReviewText(new List<Row>{web,linkRow},Plan.Isolate).Contains(linkRow.Place),"mixed policy and link review lists exact scope");
        Snap("browser",f.root);
        f.TrackRepairs(new[]{web},Plan.Isolate);
        Verify(f.ReturnedPolicies(f.data).Single()==web,"warn only for previously repaired locations");
        f.TrackRepairs(new[]{new Row{Backup=new Bundle{Reg=testPolicy}}},Plan.Restore);
        Verify(f.ReturnedPolicies(f.data).Count==0,"intentional restore clears write-back warning");
        bool sawPrompt=false;
        var cancelRepair=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(35)};
        cancelRepair.Tick+=delegate{
            foreach(Window popup in f.OwnedWindows){
                if(!popup.IsVisible)continue;
                sawPrompt=true;popup.DialogResult=false;break;
            }
        };
        cancelRepair.Start();f.Click(0,"repair");cancelRepair.Stop();
        Verify(sawPrompt&&!f.busy&&!web.Pick&&f.data.Contains(web),"single repair requires explicit confirmation and respects cancel");
        f.WaitForWizard(true);Verify(!f.Get<Button>("RepairSelected").IsEnabled&&!f.Get<Button>("RefreshPolicies").IsEnabled,"wizard prevents competing repair");f.WaitForWizard(false);
        f.Click(1,"expand");Verify(f.Get<Button>("RepairSelected").IsVisible&&!f.Get<Button>("CopyBrowserPage").IsVisible,"shortcut repair separated from policy settings");
        Snap("browser-link",f.root);
        f.Click(2,"expand");Verify(!f.Get<Button>("RepairSelected").IsVisible,"non-actionable setting has no repair action");
        f.Get<Button>("PageChecks").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(f.choice==0&&f.shown.Count>1,"homepage shortcut resets");
        f.Go(9);Tick();f.ToggleBatch();Verify(f.Picks.Count==1,"vault bulk selection");
        f.DiskSample();
        f.ClearPicks();
        var recent=new Row{Tags=QingLi.Tag.Vault,Backup=new Bundle{Dir="recent"},Name="最近备份",Op=Op.Stored};
        f.data.Add(recent);f.recentBackups.Add("recent");
        f.Report("已备份");f.OfferJump(16);
        f.Get<Button>("NoticeJump").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(f.page==9&&f.choice==16&&f.shown.Count==1&&f.Current.Row==recent&&f.Picks.Count==0,"jump to latest batch excludes earlier backups");
        f.Report("演示");Tick();Verify(!f.Get<Button>("NoticeJump").IsVisible,"a new message clears old jumps");
        f.HideNotice();f.data.Remove(recent);f.Reset();
        if(!Sys.Admin)f.WizardSample();
        f.Close();app.Shutdown();Console.WriteLine("UI OK "+asserts);
    }
    void RelationSample(){
        var app=data[0];string exe=app.ProgramFile,folder=app.Folder;
        var mock=new[]{
            new Row{Kind="运行进程",Name="360Safe.exe",Place=exe,Targets=new[]{exe}},
            new Row{Kind="系统服务",Name="防护服务",EvidenceSource=@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Example",Targets=new[]{folder+@"\Service.exe"}},
            new Row{Kind="启动项",Name="安全卫士托盘",RegistrySource=new RegSpot(false,false,Rules.CV+"Run","360Tray"),Targets=new[]{folder+@"\360Tray.exe"}},
            new Row{Kind="计划任务",Name="更新检查",EvidenceSource=@"\示例\360 更新",Targets=new[]{folder+@"\Update.exe"}},
            new Row{Kind="厂商注册表",Name="360Safe",RegistrySource=new RegSpot(true,true,@"Software\360Safe")},
            new Row{Kind="厂商目录",Name="360Safe",Place=@"C:\ProgramData\360Safe"},
            new Row{Kind="厂商注册表",Name="360se6",RegistrySource=new RegSpot(true,true,@"Software\360se6")}
        };
        data.AddRange(mock);
        Click(0,"relations");var win=related;HideWindow(win);
        var sw=Stopwatch.StartNew();
        while(!win.view.IsEnabled&&sw.ElapsedMilliseconds<5000)Pump(20);
        var rows=win.Field<ListBox>("Evidence");
        Verify(win.Field<CheckBox>("OnlyConfirmed").ActualWidth>60,"confirmed checkbox label visible");
        Verify(rows.Items.Count==7&&Picks.Count==0,"seven evidence groups without selecting items");
        Snap("relations",win.view);
        var check=win.Field<CheckBox>("OnlyConfirmed");
        check.IsChecked=true;check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(rows.Items.Count==2,"confirmed only excludes other evidence");
        var buttons=win.Field<StackPanel>("Categories").Children.OfType<Button>().ToList();
        buttons[5].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(rows.Items.Count==0&&!win.Field<Button>("Copy").IsEnabled,"empty evidence group is read only");
        check.IsChecked=false;check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
        Verify(rows.Items.Count==1&&((Relation)rows.SelectedItem).CopyPath.Contains("WOW6432Node"),"copy uses registry editor location");
        win.Width=645;win.Height=445;Tick();Snap("relations-small",win.view);
        win.Close();data.RemoveAll(x=>mock.Contains(x));
        Verify(related==null&&Current.Row==app&&Picks.Count==0,"return retains inspector and selection");
    }
    void DiskSample(){
        var win=new SpaceWindow(this);HideWindow(win);win.Show();Tick();
        var sample=new SpaceReport{Location=@"D:\资料",Directories=1434,Files=5621,Ignored=16,Bytes=40L<<30};
        string[] titles={"视频","软件安装包","课程资料","旅行照片","归档","应用设置","其他"};
        int[] sizes={18,10,4,3,2,2,1};
        for(int i=0;i<titles.Length;i++){
            string path=Path.Combine(sample.Location,titles[i]);
            sample.Items.Add(new SpaceEntry(path,true){Files=1854/(i+1),Bytes=(long)sizes[i]<<30});
            sample.Largest.Add(new SpaceEntry(Path.Combine(path,"示例文件 "+(i+1)+".zip"),false){Bytes=(long)sizes[i]<<28});
        }
        sample.Direct=titles.Length;
        win.current=sample;win.Display();Snap("space",win.view);
        Verify(win.Field<ListBox>("Results").Items.Count==7&&win.Field<Button>("Explore").IsEnabled,"space analysis displays immediate children");
        win.Field<Button>("Largest").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        win.Width=660;win.Height=480;Tick();Snap("space-files",win.view);
        Verify(((SizeLine)win.Field<ListBox>("Results").SelectedItem).Item.PathName.EndsWith("1.zip")&&win.Field<Button>("Explore").IsEnabled,"switch to largest files locally");
        var pathName=Path.GetFullPath("test");
        win.LoadPath(pathName);
        win.Field<Button>("Refresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var sw=Stopwatch.StartNew();
        while(win.pending!=null&&sw.ElapsedMilliseconds<5000)Pump(20);
        Verify(win.current==sample&&win.Field<Button>("Refresh").IsEnabled,"stop preserves space report");
        win.LoadPath(pathName);sw.Restart();
        while(win.pending!=null&&sw.ElapsedMilliseconds<5000)Pump(20);
        Verify(win.current.Location==pathName&&win.current.Bytes>0&&!busy,"real read-only disk analysis in test folder leaves main window usable");
        win.Close();
    }
    void WizardSample(){
        string parent=Path.GetFullPath("test");
        string wizardId=Guid.NewGuid().ToString("N");
        string dir=TestPaths.Create(wizardId);
        string exe=Path.Combine(dir,"uninstall.exe"),demo=Path.Combine(dir,"demo.exe"),marker=Path.Combine(dir,"wizard-opened");
        try{
            File.Copy(Path.Combine(parent,"MockWizard.exe"),exe);
            File.WriteAllText(demo,"inert test target");
            File.WriteAllText(Path.Combine(dir,"test-only-marker"),"QingLi simulated application");
            File.WriteAllText(Path.Combine(dir,"ui-delay"),"wait");
            var row=new Row{Tags=QingLi.Tag.App,Name="QingLi UI Test",Folder=dir,Place=demo,ProgramFile=demo,Remove=Removal.Beside(demo,exe,"QingLi UI Test")};
            Verify(row.Remove!=null&&row.Remove.Exe==exe,"mock wizard path is an isolated executable");
            data=new List<Row>{row,new Row{Tags=QingLi.Tag.Reg,Name="Pending",Op=Op.Key,Pick=true}};
            var expected=data[1];Array.Clear(history,0,history.Length);Go(3);Tick();Click(0,"expand");
            bool accepted=false;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
            timer.Tick+=delegate{
                foreach(Window w in OwnedWindows){
                    if(accepted||w.Content==null)continue;
                    var title=Tree((DependencyObject)w.Content).OfType<TextBlock>().Any(t=>t.Text=="卸载「QingLi UI Test」？");
                    if(title&&w.IsVisible){accepted=true;w.DialogResult=true;break;}
                }
            };
            timer.Start();Click(0,"uninstall");var sw=Stopwatch.StartNew();
            while(!runningChild&&busy&&sw.ElapsedMilliseconds<10000){Tick();Thread.Sleep(25);}timer.Stop();
            Verify(accepted&&runningChild&&!busy&&list.IsEnabled&&search.IsEnabled,"real test child leaves window interactive");
            Navigate(2);Tick();Verify(shown.Count==1&&shown[0].Pick&&list.IsEnabled,"browse during test process");
            while(runningChild&&sw.ElapsedMilliseconds<10000){Tick();Thread.Sleep(25);}
            Verify(File.Exists(marker)&&!runningChild&&!busy&&page==2&&Picks.Count==1&&Picks[0]==expected&&OwnedWindows.Count==0&&Get<Border>("Notice").IsVisible,"wizard exits with inline notice, no rescan, selection intact");
            Navigate(3);Tick();Click(0,"expand");
            Verify(row.PendingRemoval&&Get<Button>("RecheckSelected").IsVisible&&Current.Status=="卸载待复查","unfinished wizard can be rechecked in place");
            Verify(Choices().Contains(14),"pending removals have their own filter");
            choice=14;Filter();Tick();Click(0,"expand");
            Verify(shown.Count==1&&Get<Button>("UninstallSelected").Content.ToString()=="重新卸载…","pending view distinguishes recheck from running uninstaller again");
            File.Delete(marker);File.Delete(exe);
            Click(0,"recheck");sw.Restart();while(runningChild&&sw.ElapsedMilliseconds<5000)Pump(20);
            Verify(!runningChild&&data.Contains(row)&&row.RemovalStatus.Contains("主程序仍在")&&!File.Exists(marker),"one remaining file keeps item, recheck does not run wizard");
            File.Delete(demo);
            Click(0,"recheck");sw.Restart();while(runningChild&&sw.ElapsedMilliseconds<5000)Pump(20);
            Verify(!runningChild&&!data.Contains(row)&&data.Count==2&&Picks.Single()==expected&&OwnedWindows.Count==0,"delayed removal updates related items without disturbing picks");
            Verify(removalItems.Single().Place==dir&&!removalItems.Single().Can&&Get<Button>("NoticeJump").IsVisible,"unknown install folder remains read-only");
            Get<Button>("NoticeJump").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Tick();
            Verify(page==7&&choice==15&&shown.Count==1&&Current.Row.Kind=="原安装目录"&&Picks.Single()==expected,"jump to review only the last uninstalled product");
        }finally{
            if(!runningChild&&TestPaths.Owns(dir,wizardId)){
                foreach(string f in new[]{exe,demo,marker,Path.Combine(dir,"test-only-marker"),Path.Combine(dir,"ui-delay")})if(File.Exists(f))File.Delete(f);
                Directory.Delete(dir,false);
            }
        }
    }
    void Samples(){
        data=new List<Row>();
        string loc=@"D:\Program Files (x86)\360\360Safe";
        data.Add(new Row{Tags=QingLi.Tag.Focus|QingLi.Tag.App|QingLi.Tag.Hidden,Name="360 安全卫士",Brand="360 / 奇虎",Kind="快捷方式",Folder=loc,Place=loc+@"\360Safe.exe",ProgramFile=loc+@"\360Safe.exe",Links=new List<string>{@"D:\360安全卫士.lnk"},Remove=new Removal{Exe=loc+@"\uninst.exe",Origin="程序目录内的卸载器",AppFile=loc+@"\360Safe.exe",App="360安全卫士"},Unregistered=true,Why="快捷方式的目标程序仍存在，未匹配到对应卸载登记。"});
        data.Add(new Row{Tags=QingLi.Tag.App|QingLi.Tag.Hidden,Name="照片管理器",Kind="磁盘程序",ProgramFile=@"D:\应用\PhotoLibrary\Photos.exe",Folder=@"D:\应用\PhotoLibrary",Unregistered=true,Tip="未找到卸载器"});
        data.Add(new Row{Tags=QingLi.Tag.App,Name="PDF 阅读器",Kind="软件登记",Registered=true,ProgramFile=@"C:\Program Files\Reader\Reader.exe",Remove=new Removal{Product="sample"}});
        data.Add(new Row{Tags=QingLi.Tag.App|QingLi.Tag.Hidden,Name="夸克浏览器",Kind="快捷方式",Folder=@"D:\Quark",Unregistered=true,Links=new List<string>{@"D:\夸克.lnk"},ProgramFile=@"D:\Quark\quark.exe",Remove=new Removal{Exe=@"D:\Quark\uninstall.exe"}});
        data.Add(new Row{Tags=QingLi.Tag.App,Name="示例办公套件",Kind="软件登记",Registered=true,Folder=@"C:\Program Files\Office",Remove=new Removal{Exe=@"C:\Program Files\Office\Uninstall.exe"}});
        data.Add(new Row{Tags=QingLi.Tag.App|QingLi.Tag.Focus|QingLi.Tag.Web,Name="360 安全浏览器",Brand="360 / 奇虎",Kind="软件登记",Tip="可卸载",Registered=true,Remove=new Removal{Exe=@"C:\Program Files (x86)\360\360se6\uninst.exe"},Folder=@"C:\Program Files (x86)\360\360se6",Place=@"HKLM (32 位)\Software\Microsoft\Windows\CurrentVersion\Uninstall\360se6",Why="有卸载登记。确认不用时，点击「卸载」，核对来源后再执行。",Detail=@"发布者  示例软件公司    位置  C:\Program Files (x86)\360\360se6"});
        data.Add(new Row{Tags=QingLi.Tag.App|QingLi.Tag.Focus|QingLi.Tag.Hidden,Name="2345 软件更新组件",Brand="2345",Kind="隐藏卸载项",Tip="先核实"});
        data.Add(new Row{Tags=QingLi.Tag.App|QingLi.Tag.Focus|QingLi.Tag.Back,Name="360 安全防护服务",Brand="360 / 奇虎",Kind="系统服务",Tip="先核实"});
        foreach(string name in new[]{"360Safe.ext.1","360SeSES","QuarkHTML"}){
            bool keep=name=="QuarkHTML";
            data.Add(new Row{Tags=QingLi.Tag.Focus|QingLi.Tag.Reg|QingLi.Tag.Web,Name=name,Op=keep?Op.Info:Op.Key,Missing=true,Brand=keep?"夸克浏览器":"360 / 奇虎",Kind="程序关联",Tip=keep?"需复查":"",Place=@"HKCU (64 位)\Software\Classes\"+name,Why=keep?"该登记仍为默认关联。":"路径失效。确认对应产品已卸载再选。将备份并移除此登记及子键，不改默认应用。",Detail=@"目标  C:\Program Files (x86)\Demo\missing.exe"});
        }
        data.Add(new Row{Tags=QingLi.Tag.Focus|QingLi.Tag.Reg|QingLi.Tag.Web,Name="Quark",Op=Op.Key,Brand="夸克浏览器",Kind="厂商注册表"});
        data.Add(new Row{Tags=QingLi.Tag.Reg|QingLi.Tag.Web,Name="360se6",Brand="360 / 奇虎",Kind="厂商注册表",Tip="有关联软件"});
        data.Add(new Row{Tags=QingLi.Tag.Reg|QingLi.Tag.Web,Name="360ChromeX",Brand="360 / 奇虎",Kind="厂商注册表",Op=Op.Key});
        data.Add(new Row{Tags=QingLi.Tag.Focus|QingLi.Tag.Web|QingLi.Tag.Reg,Name=@"Microsoft\Edge  ·  HomepageLocation",Kind="浏览器策略",BrowserCheck=true,Tip="先核实"});
        var a=new Root(@"C:\Users\Demo\AppData\Local\360se6\User Data\Default\Cache","360se6  ·  Default  ·  Cache",Mode.Cache);
        data.Add(new Row{Tags=QingLi.Tag.Focus|QingLi.Tag.Junk|QingLi.Tag.Web,Name=a.Name,Place=a.Path,Area=a,Op=Op.Files,Parts=new List<Piece>(),Kind="浏览器缓存",Bytes=232498265,Why="仅含超过 24 小时的指定缓存。建议先关闭相关软件，缓存可能会重建。",Detail="共 1,327 个文件，221.7 MB。"});
        data.Add(new Row{Tags=QingLi.Tag.Focus|QingLi.Tag.Junk,Name="KuaiZip",Area=new Root("x","",Mode.Leftover),Op=Op.Files,Kind="厂商残留候选",Bytes=18765432});
        data.Add(new Row{Tags=QingLi.Tag.Focus|QingLi.Tag.Back|QingLi.Tag.Hidden,Name="2345 更新任务",Kind="隐藏任务",Tip="先核实"});
        data.Add(new Row{Tags=QingLi.Tag.Focus|QingLi.Tag.Back,Name="360tray",Kind="启动项"});
        data.Add(new Row{Tags=QingLi.Tag.Junk,Name="个人临时文件",Area=new Root("x","",Mode.Temp),Op=Op.Files,Kind="临时文件",Bytes=63365432});
        data.Add(new Row{Tags=QingLi.Tag.Junk,Name="Windows 临时文件",Area=new Root("x","",Mode.Temp),Op=Op.Files,SystemWide=true,Kind="临时文件",Bytes=12489732});
        data.Add(new Row{Tags=QingLi.Tag.Vault,Name="示例备份",Backup=new Bundle(),Op=Op.Stored,Stamp="12-15 15:30",Kind="注册表备份",Why="恢复会重新创建此项。永久删除备份后将无法通过本工具恢复。"});
    }
}
class GuiTest{
    [STAThread]public static int Main(){try{MainWindow.Demo();return 0;}catch(Exception e){Console.WriteLine(e);return 1;}}
}
}
