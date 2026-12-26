using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Cat=QingLi.Tag;

[assembly:AssemblyTitle("清屿 · ClearIsle")]
[assembly:AssemblyVersion("0.5.0.0")]
[assembly:AssemblyInformationalVersion("0.5.0-dev")]
[assembly:AssemblyProduct("清屿 · ClearIsle")]
[assembly:AssemblyCompany("Reelinxy")]
namespace QingLi {
class Program {
    [STAThread] public static void Main(){
        var app=new Application();
        try {app.Run(new MainWindow());}
        catch(Exception e){MessageBox.Show(e.GetBaseException().Message,"清屿",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
}
partial class MainWindow:Window {
    readonly Cat[] pages={Cat.Focus,Cat.Junk,Cat.Reg,Cat.App,Cat.Hidden,Cat.Back,Cat.Web,Cat.All,Cat.Notes,Cat.Vault};
    readonly string[] titles={"重点关注","垃圾文件","注册表","软件与卸载","隐藏项目","启动与后台","浏览器","全部结果","扫描提示","隔离与恢复"};
    readonly string[] icons={"\uE734","\uE74D","\uE8F1","\uE71D","\uE7B3","\uE916","\uE774","\uE8FD","\uE946","\uE81C"};
    readonly string[] guides={"按名称和路径匹配，仅供核查。","文件先隔离，核对后再永久删除。","移除前会先复查和备份。","点选一行，查看卸载和文件位置。","隐藏标识也常见于驱动和运行库。","核对启动项、服务和计划任务。","包含程序、关联、策略和扩展。","同一项目只显示一次。","扫描时跳过的内容和其他限制。","可以恢复，也可以永久删除。"};
    readonly string[] order={"默认排序","名称升序","名称降序","大小优先","来源类型","可处理优先","最新备份"};
    readonly string[] options={"全部项目","未登记","来自快捷方式","可卸载","仅可处理","仅失效路径","失效且可处理","已勾选","全部应用","仅缓存","残留目录","失效快捷方式","主页与启动页","需管理员权限","卸载待复查","上次卸载相关","最近一批备份","忽略名单"};
    readonly Grid root;
    readonly ListBox list;
    readonly TextBox search;
    readonly TextBlock state;
    readonly ProgressBar bar;
    readonly Button quick,deep,cache,filter,sort;
    readonly Button[] nav=new Button[10];
    readonly TextBlock[] counts=new TextBlock[10];
    readonly DispatcherTimer debounce=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(105)};
    List<Row> data=new List<Row>();
    List<Entry> shown=new List<Entry>();
    int page=3,choice=8,sortBy;
    bool busy,writing,closed,runningChild,suppress;
    string report="";
    CancellationTokenSource cancel;
    bool Saved{get{return page==9;}}
    bool Software{get{return page==3||page==4;}}
    IEnumerable<Row> Scope{get{return data.Where(r=>(r.Tags==Cat.Vault)==Saved);}}
    List<Row> Picks{get{return Scope.Where(r=>r.Pick&&r.Can).ToList();}}
    FocusRules focusRules=new FocusRules(new LocalRecords());
    bool InPage(Row r,int i){
        if(i==7)return r.Tags!=Cat.Vault&&r.Tags!=Cat.Notes;
        return (r.Tags&pages[i])!=0&&(i!=0||!focusRules.Matches(r));
    }
    bool CacheEligible(Row r){return r.Can&&r.Op==Op.Files&&r.Area.Mode==Mode.Cache;}
    Entry Current{get{return list.SelectedItem as Entry;}}
    Entry open;
    sealed class ViewState {
        public int Choice,Order;
        public string Query;
        public double Offset;
        public Row Open;
    }
    readonly ViewState[] history=new ViewState[10];
    ViewState returnView;
    int returnPage;
    ViewState CaptureView(){
        var sc=Child<ScrollViewer>(list);
        return new ViewState{Choice=choice,Order=sortBy,Query=search.Text,
            Offset=sc==null?0:sc.VerticalOffset,Open=open==null?null:open.Row};
    }
    void ViewPicks(){
        if(busy)return;
        if(returnView!=null){
            var previous=returnView;
            returnView=null;
            Go(returnPage);
            RestoreView(previous);
            return;
        }
        if(Picks.Count==0)return;
        returnView=CaptureView();returnPage=page;
        history[page]=returnView;
        Go(Saved?9:7);
        choice=7;Filter();
    }
    void Navigate(int id){
        if(busy||id==page&&returnView==null)return;
        if(returnView==null)history[page]=CaptureView();
        returnView=null;
        Go(id);
        RestoreView(history[id]);
    }
    void RestoreView(ViewState previous){
        if(previous==null)return;
        suppress=true;search.Text=previous.Query;suppress=false;
        choice=previous.Choice;sortBy=previous.Order;Filter();
        var match=shown.FirstOrDefault(x=>x.Row==previous.Open);
        if(match!=null){overlayOpen=true;list.SelectedItem=match;SyncInspector();}
        list.UpdateLayout();
        var sc=Child<ScrollViewer>(list);if(sc!=null)sc.ScrollToVerticalOffset(previous.Offset);
    }
    T Get<T>(string name) where T:class{return (T)root.FindName(name);}
    void Show(string name,bool yes){Get<UIElement>(name).Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    void Label(string name,string value){Get<TextBlock>(name).Text=value;}
    static Brush Paint(string code){return (Brush)new BrushConverter().ConvertFromString(code);}
    Style Look(string name){return (Style)root.Resources[name];}
    public MainWindow():this(true){}
    internal MainWindow(bool autoScan){
        Title="清屿 · ClearIsle";WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var screen=SystemParameters.WorkArea;
        MinWidth=Math.Min(824,screen.Width);MinHeight=Math.Min(549,screen.Height);
        Width=Math.Min(1220,screen.Width-24);Height=Math.Min(780,screen.Height-22);
        var assembly=Assembly.GetExecutingAssembly();
        using(var x=assembly.GetManifestResourceStream("QingLi.Main.xaml"))root=(Grid)XamlReader.Load(x);
        Content=root;
        using(var i=assembly.GetManifestResourceStream("QingLi.ico")){
            var frames=new IconBitmapDecoder(i,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames;
            Icon=frames.OrderByDescending(x=>x.PixelWidth).First();Get<Image>("Logo").Source=Icon;
        }
        Label("Access",Sys.Admin?"管理员权限":"普通权限");
        list=Get<ListBox>("Rows");search=Get<TextBox>("Search");state=Get<TextBlock>("State");bar=Get<ProgressBar>("Bar");
        quick=Get<Button>("Quick");deep=Get<Button>("Deep");cache=Get<Button>("Cache");filter=Get<Button>("FilterButton");sort=Get<Button>("SortButton");
        BuildNav();InitStatus();InitNavigation();InitInspector();
        root.SizeChanged+=delegate{Adapt();};
        search.TextChanged+=delegate{
            Show("Hint",search.Text.Length==0);Show("ResetQuery",search.Text.Length>0);
            if(!suppress){debounce.Stop();debounce.Start();}
        };
        debounce.Tick+=delegate{debounce.Stop();Filter();};
        Get<Button>("ResetQuery").Click+=delegate{search.Clear();search.Focus();};
        Get<Button>("ResetAll").Click+=delegate{Reset();};
        quick.Click+=delegate{if(busy){if(cancel!=null)cancel.Cancel();}else BeginScan(false);};
        deep.Click+=delegate{BeginScan(false,true);};
        SetupLocations();
        filter.Click+=delegate{Choose(filter,options,Choices(),choice,i=>{choice=i;Filter();});};
        sort.Click+=delegate{Choose(sort,order,Sorts(),sortBy,i=>{sortBy=i;Filter();});};
        cache.Click+=delegate{ToggleBatch();};
        Get<Button>("FirstFilter").Click+=delegate{ShortcutFilter(page==2?5:1);};
        Get<Button>("SecondFilter").Click+=delegate{ShortcutFilter(page==2?6:3);};
        Get<Button>("BrokenFilter").Click+=delegate{ShortcutFilter(11);};
        search.ToolTip=@"输入多个关键词，用空格隔开，例如 D:\ 360";
        Get<Button>("PageChecks").Click+=delegate{ShortcutFilter(12);};
        Get<Button>("Muted").Click+=delegate{
            if(busy)return;
            bool already=choice==17;Reset();if(!already){choice=17;Filter();}
        };
        Get<Button>("RefreshPolicies").Click+=delegate{RefreshBrowserPolicies();};
        Get<Button>("ViewPicks").Click+=delegate{ViewPicks();};
        Get<Button>("Clear").Click+=delegate{ClearPicks();};
        Get<Button>("Review").Click+=delegate{Apply(Saved?Plan.Restore:Plan.Isolate);};
        Get<Button>("Purge").Click+=delegate{if(Saved)Apply(Plan.Purge);};
        list.AddHandler(Button.ClickEvent,new RoutedEventHandler(OnAction));
        list.PreviewMouseRightButtonUp+=OnMenu;
        PreviewKeyDown+=Keys;
        Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){
            if(exporting){e.Cancel=true;state.Text="正在导出，请稍候";return;}
            if(historyWindow!=null&&historyWindow.Working){
                e.Cancel=true;historyWindow.RequestOwnerClose();return;
            }
            if(writing&&!runningChild){e.Cancel=true;MessageBox.Show(this,"正在处理，请等待本次操作结束。","清屿");}
            else if(busy&&cancel!=null)cancel.Cancel();
        };
        Closed+=delegate{closed=true;debounce.Stop();noticeTimer.Stop();};
        Go(3);
        if(autoScan)Loaded+=delegate{BeginScan(true);};
    }
    void Adapt(){
        bool narrow=root.ActualWidth<980,small=root.ActualHeight<670,tiny=root.ActualHeight<593;
        SetRailWidth(false);
        Get<Grid>("FindBar").Width=narrow?160:210;
        Show("LocationLabel",!narrow);
        Get<TextBlock>("LocationSymbol").Margin=new Thickness(0,0,narrow?0:6,0);
        Label("Hint",narrow?"搜索":"搜索名称或路径");
        Get<Grid>("BrandBox").Margin=small?new Thickness(0,tiny?8:12,0,8):new Thickness(0,19,0,12);
        Get<Grid>("StatusLine").Margin=small?new Thickness(6,6,6,5):new Thickness(6,13,6,9);
        double height=Math.Max(25,Math.Min(36,Math.Floor((root.ActualHeight-(tiny?71:small?144:206))/15)-2));
        foreach(var b in nav)b.MinHeight=height;
        foreach(var b in Get<StackPanel>("NavList").Children.OfType<TextBlock>()){
            b.Visibility=tiny?Visibility.Collapsed:Visibility.Visible;
            b.Margin=new Thickness(12,small?4:14,0,small?1:5);
        }
        foreach(var b in Get<StackPanel>("Utilities").Children.OfType<Button>())b.MinHeight=height;
        if(busy)state.MaxWidth=Math.Max(150,root.ActualWidth-521);
        ResizeInspector();
    }
    Button SideButton(string glyph,string name,int number,Action click){
        var b=new Button{Style=Look("Nav"),ToolTip=name};
        var row=new Grid{ClipToBounds=true};
        var count=new TextBlock{Style=Look("Meta"),FontSize=12,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,0,13,0)};
        row.Children.Add(new TextBlock{Text=glyph,Style=Look("Symbol"),FontSize=17,Foreground=Paint("#136DDD"),Margin=new Thickness(15,0,0,0)});
        var labels=new Grid{Margin=new Thickness(44,0,0,0),ClipToBounds=true};
        labels.ColumnDefinitions.Add(new ColumnDefinition());
        labels.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        labels.Children.Add(new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
        Grid.SetColumn(count,1);
        labels.Children.Add(count);row.Children.Add(labels);b.Content=row;b.Click+=delegate{click();};
        System.Windows.Automation.AutomationProperties.SetName(b,name);
        if(number>=0){nav[number]=b;counts[number]=count;}
        return b;
    }
    void BuildNav(){
        var top=Get<StackPanel>("NavList");
        foreach(int n in new[]{3,0,4,5,6,1,2,9,7,8}){
            int i=n;
            if(i==3||i==1||i==7)top.Children.Add(new TextBlock{Text=i==3?"浏览":i==1?"清理":"报告",FontSize=12,Foreground=Paint("#5E6C80")});
            var b=SideButton(icons[i],titles[i],i,()=>Navigate(i));b.ToolTip=titles[i]+"　"+guides[i];top.Children.Add(b);
        }
        var tools=Get<StackPanel>("Utilities");
        var snapshots=SideButton("\uE823","系统快照",-1,OpenHistory);
        snapshots.ToolTip="系统快照与安装前后对比 (Ctrl + Shift + S)";
        tools.Children.Add(snapshots);
        tools.Children.Add(SideButton("\uEDA2","空间分析",-1,ChooseSpace));
        tools.Children.Add(SideButton("\uE898","导出清单",-1,()=>{if(data.Count!=0)Export();}));
        Button system=null;system=SideButton("\uE713","系统工具",-1,()=>OpenTools(system));tools.Children.Add(system);
        tools.Children.Add(SideButton("\uE897","使用说明",-1,()=>Note("使用说明",HelpText)));
    }
    void Go(int id){
        page=id;Label("Heading",titles[id]);
        for(int i=0;i<10;i++){
            bool now=i==id;
            if(now)MoveIndicator(i,true);
            nav[i].Background=now?Paint("#160D1F3B"):Brushes.Transparent;
            int count=data.Count(r=>InPage(r,i));
            counts[i].Text=count>0?count.ToString("N0"):"";
        }
        Reset();
    }
    void Reset(){
        suppress=true;search.Clear();suppress=false;choice=page==3?8:0;sortBy=0;Filter();
    }
    int[] Choices(){
        if(page==0&&focusRules.Count>0)return new[]{0,17,1,2,3,4,5,6,10,11,12,13,7};
        if(page==3)return data.Any(r=>r.PendingRemoval)?new[]{8,14,1,2,3,11,10,13,7}:new[]{8,1,2,3,11,10,13,7};
        if(page==9)return recentBackups.Count==0?new[]{0,4,13,7}:new[]{0,16,4,13,7};
        if(page==7&&removalItems.Count>0)return new[]{0,15,1,2,3,4,5,6,10,11,12,13,7};
        if(page==1)return new[]{0,4,9,10,11,13,7};
        if(page==2||page==5)return new[]{0,4,5,6,13,7};
        if(page==6)return new[]{0,12,3,4,5,6,11,10,13,7};
        return new[]{0,1,2,3,4,5,6,10,11,12,13,7};
    }
    int[] Sorts(){
        if(Saved)return new[]{0,6,1,2,3,4};
        if(page==3||page==2||page==5)return new[]{0,1,2,4,5};
        return new[]{0,1,2,3,4,5};
    }
    bool Match(Row r){
        switch(choice){
            case 1:return r.Unregistered;
            case 2:return r.Links!=null&&r.Links.Count>0;
            case 3:return r.Remove!=null;
            case 4:return r.Can||r.Remove!=null;
            case 5:return r.Missing;
            case 6:return r.Missing&&r.Can;
            case 7:return r.Pick&&r.Can;
            case 9:return CacheEligible(r);
            case 10:return r.Whole;
            case 11:return r.Kind=="快捷方式"&&r.Missing;
            case 12:return r.BrowserCheck;
            case 13:return r.Locked;
            case 14:return r.PendingRemoval;
            case 15:return removalItems.Contains(r);
            case 16:return r.Backup!=null&&recentBackups.Contains(r.Backup.Dir);
            default:return true;
        }
    }
    static bool MatchesTerms(Row row,string[] terms){
        if(terms.Length==0)return true;
        var text=row.SearchText;
        return terms.All(term=>text.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0);
    }
    void Filter(){
        debounce.Stop();open=null;
        string q=search.Text.Trim();
        var terms=q.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
        ShowScope();
        if(choice==17&&(page!=0||focusRules.Count==0))choice=0;
        var source=choice==17?focusRules.Entries():data.Where(InView);
        var matches=source.Where(r=>MatchesTerms(r,terms)).ToList();
        var rows=matches.Where(Match);
        switch(sortBy){
            case 0:
                if(page==6&&choice==12)rows=rows.OrderByDescending(x=>x.CanRepair).ThenByDescending(x=>x.Tip=="导航网址").ThenByDescending(x=>Rules.BrowserValue(x.RegistrySource));
                break;
            case 1: rows=rows.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase);break;
            case 2: rows=rows.OrderByDescending(x=>x.Name,StringComparer.CurrentCultureIgnoreCase);break;
            case 3: rows=rows.OrderByDescending(x=>x.Bytes);break;
            case 4: rows=rows.OrderBy(x=>x.Kind);break;
            case 5: rows=rows.OrderByDescending(x=>x.Can||x.Remove!=null);break;
            case 6: rows=rows.OrderByDescending(x=>x.Backup.Date);break;
        }
        shown=rows.Select(x=>new Entry(x,PickChanged)).ToList();
        if(shown.Any(x=>x.Row.Can||x.Row.Locked))
            foreach(var e in shown)e.ReserveCheck=true;
        overlayOpen=false;
        list.ItemsSource=shown;
        list.SelectedIndex=shown.Count==0?-1:0;
        SyncInspector();
        var scroll=Child<ScrollViewer>(list);if(scroll!=null)scroll.ScrollToTop();
        bool none=shown.Count==0,reset=q!=""||(choice!=0&&choice!=8);
        Show("Blank",none);Show("ResetAll",reset&&!busy);
        Label("Empty",choice==15&&q==""?"上次卸载相关项目已不在当前清单中":choice==16&&q==""?"最近一批备份已恢复或移除":choice==14&&q==""?"没有待复查的卸载项目":busy?"正在扫描本机…":choice==12&&q==""?"未发现已知导航网址或相关策略。\n仍有跳转时，请在浏览器中检查启动设置与扩展。":reset?"没有符合条件的项目":Saved?"隔离区为空":page==8?"本次扫描没有提示":data.Count==0?"点击快速扫描开始检查":"未发现相关项目");
        Label("EmptySymbol",reset?"\uE721":Saved?"\uE81C":busy?"\uE9D9":"\uE73E");
        Label("FilterText",options[choice]);Label("SortText",order[sortBy]);
        Show("FilterButton",page!=8);Show("SortButton",page!=8);
        Label("Count",shown.Count.ToString("N0")+" 项");
        bool showCache=BatchEntries().Count>0;
        bool stats=(Software||page==2)&&matches.Count>0&&choice!=10&&!showCache&&choice!=13;
        Show("Shortcuts",stats&&!busy&&!compactCenter);
        int checks=page==6?matches.Count(r=>r.BrowserCheck):0;
        bool showChecks=page==6&&(choice==0||choice==12)&&!showCache;
        Show("RefreshPolicies",page==6&&choice==12);
        Show("PageChecks",showChecks&&(!compactCenter||choice!=12));
        Get<Button>("PageChecks").Content=choice==12?"显示全部":"主页修复"+(checks>0?"  "+checks:"");
        bool showMuted=page==0&&focusRules.Count>0&&!showCache;
        Show("Muted",showMuted);
        Get<Button>("Muted").Content=choice==17?"返回关注":"忽略名单  "+focusRules.Count;
        if(page==0&&none&&!reset&&focusRules.Count>0)Label("Empty","没有其他关注项。可在上方查看忽略名单。");
        Label("Summary",showMuted||showChecks||showCache||stats||none?"":choice==10?"确认不用后可隔离整个目录，支持恢复。":choice==13?"请用同一账户以管理员身份运行。":choice==12?"核对来源后再处理，单位设备请联系管理员。":guides[page]);
        if(stats){
            var first=Get<Button>("FirstFilter");var second=Get<Button>("SecondFilter");
            int lost=Software?matches.Count(x=>x.Kind=="快捷方式"&&x.Missing):0;
            Get<Button>("BrokenFilter").Content=lost>0?lost+" 个失效快捷方式":"";
            Show("BrokenShortcut",lost>0&&Get<Grid>("Center").ActualWidth>=620);
            first.Content=page==2?matches.Count(x=>x.Missing)+" 个路径失效":matches.Count(x=>x.Unregistered)+" 个未登记";
            second.Content=page==2?matches.Count(x=>x.Can&&x.Missing)+" 个失效可处理":matches.Count(x=>x.Remove!=null)+" 个可卸载";
            first.Background=choice==(page==2?5:1)?Paint("#DCEAF8"):Brushes.Transparent;
            second.Background=choice==(page==2?6:3)?Paint("#DCEAF8"):Brushes.Transparent;
        }
        RefreshPicks();
    }
    void ShortcutFilter(int id){
        choice=choice==id?(page==3?8:0):id;Filter();
    }
    bool BatchMissing{get{return (choice==5||choice==6||choice==11||choice==15)&&shown.Any(e=>e.Row.Can&&e.Row.Missing);}}
    List<Entry> BatchEntries(){
        if(choice==7)return new List<Entry>();
        bool missing=BatchMissing;
        return shown.Where(e=>e.Row.Can&&(missing?e.Row.Missing:
            Saved?e.Row.Backup!=null:page==1&&CacheEligible(e.Row))).ToList();
    }
    void ToggleBatch(){
        if(busy)return;
        var targets=BatchEntries();
        bool select=targets.Any(e=>!e.Row.Pick);
        foreach(var e in targets){e.Row.Pick=select;e.Sync();}
        RefreshPicks();
    }
    void ClearPicks(){
        foreach(var r in Picks)r.Pick=false;
        if(returnView!=null){ViewPicks();return;}
        if(choice==7){choice=0;Filter();return;}
        foreach(var e in shown)e.Sync();RefreshPicks();
    }
    void PickChanged(){
        RefreshPicks();
        if(choice==7)Dispatcher.BeginInvoke(new Action(delegate{
            if(busy||choice!=7)return;
            if(returnView!=null&&Picks.Count==0){ViewPicks();return;}
            int index=list.SelectedIndex;
            var view=CaptureView();
            RestoreView(view);
            if(open==null&&index>=0&&shown.Count>0)list.SelectedIndex=Math.Min(index,shown.Count-1);
        }));
    }
    void RefreshPicks(){
        var targets=BatchEntries();
        Show("Cache",targets.Count>0);
        if(targets.Count>0){
            string kind=Saved?"备份":BatchMissing?"失效项":"缓存";
            cache.Content=(targets.All(e=>e.Row.Pick)?"取消":"勾选")+"本页"+kind;
            cache.ToolTip="只影响当前筛选下可勾选的 "+targets.Count+" 项"+kind+"，保留其他勾选。";
        }
        var picks=Picks;Show("Tray",picks.Count>0&&!busy);Show("Purge",Saved);
        Get<Button>("Review").Content=Saved?"恢复所选":"核对并处理";
        bool back=returnView!=null;
        var view=Get<Button>("ViewPicks");
        view.ToolTip=back?"返回之前的列表和搜索位置":Saved?"查看全部勾选的备份":"跨分类查看全部勾选项";
        Label("PickArrow",back?"\uE72B":"\uE76C");
        string label=back?"返回  ·  已选 "+picks.Count+" 项":"已选 "+picks.Count+" 项";
        long bytes=picks.Sum(r=>r.Bytes);
        int other=picks.Count-shown.Count(e=>e.Row.Can&&e.Row.Pick);
        if(other>0)label+="   ·   "+other+" 项未显示";
        if(bytes>0)label+="   ·   "+Sys.Size(bytes);
        System.Windows.Automation.AutomationProperties.SetName(view,view.ToolTip+"，"+label);
        Label("Selected",label);Get<TextBlock>("Selected").ToolTip=label;
    }
    public static T Child<T>(DependencyObject d) where T:DependencyObject{
        if(d==null)return null;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++){
            var c=VisualTreeHelper.GetChild(d,i);
            T child=c as T??Child<T>(c);if(child!=null)return child;
        }return null;
    }
    void Expand(Entry e){
        if(e==null||busy)return;
        list.SelectedItem=e;
        inspectorHidden=false;overlayOpen=true;
        SyncInspector();
        list.ScrollIntoView(e);
    }
    void OnAction(object sender,RoutedEventArgs a){
        var button=a.OriginalSource as Button;
        if(button==null||button.Tag==null||busy)return;
        var e=button.DataContext as Entry;if(e==null)return;
        list.SelectedItem=e;
        switch(button.Tag as string){
            case "expand":
                var container=list.ItemContainerGenerator.ContainerFromItem(e) as ListBoxItem;
                if(container!=null)container.Focus();
                Expand(e);break;
            case "focus":ToggleFocus(e.Row);break;
            case "relations":ShowRelations(e.Row);break;
            case "uninstall":Uninstall(e.Row);break;
            case "recheck":RecheckRemoval(e.Row);break;
            case "repair":if(e.Row.CanRepair&&data.Contains(e.Row))Apply(Plan.Isolate,e.Row);break;
            case "isolateFolder":if(e.Row.Whole&&e.Row.Can)Apply(Plan.Isolate,e.Row);break;
            case "folder":OpenDir(e);break;
            case "copy":Copy(e,button);break;
            case "browserPage":
                if(e.Row.BrowserPage!=""){
                    try{
                        Clipboard.SetText(e.Row.BrowserPage);
                        if(!runningChild)Report("已复制 "+e.Row.BrowserPage+"，请粘贴到对应浏览器的地址栏。",e.Row.Detail);
                    }catch(Exception ex){Note("未能复制",ex.Message);}
                }
                break;
            case "detail":ShowDetail(e.Row);break;
        }
    }
    // Remember only locations for this session, never the old URLs.
    readonly HashSet<string> repairedLinks=new HashSet<string>(Sys.Eq);
    readonly HashSet<string> repairedPolicies=new HashSet<string>(Sys.Eq);
    void TrackRepairs(IEnumerable<Row> changed,Plan plan){
        foreach(var row in changed.Where(x=>x.LinkRepair)){
            if(plan==Plan.Isolate)repairedLinks.Add(row.Place);
            if(plan==Plan.Restore)repairedLinks.Remove(row.Place);
        }
        foreach(var row in changed.Where(x=>Rules.BrowserValue(x.LocationSpot))){
            string spot=row.LocationSpot.Label;
            if(plan==Plan.Isolate)repairedPolicies.Add(spot);
            if(plan==Plan.Restore)repairedPolicies.Remove(spot);
        }
    }
    List<Row> ReturnedPolicies(IEnumerable<Row> items){
        return items.Where(x=>x.PolicyRow&&repairedPolicies.Contains(x.Place)||x.Kind=="浏览器快捷方式"&&repairedLinks.Contains(x.Place)).ToList();
    }
    async void RefreshBrowserPolicies(){
        if(busy||runningChild)return;
        string previous=state.Text;
        var source=data.ToList();
        SetBusy(true,false);quick.IsEnabled=false;
        state.Text="正在复查网址、扩展和快捷方式";bar.IsIndeterminate=true;
        try{
            var scanner=new Scanner((n,t)=>{},CancellationToken.None);
            var next=await Task.Run(()=>scanner.RefreshBrowser(source,repairedLinks));
            if(closed)return;
            SetBusy(false,false);
            InstallResults(next);
            int urls=next.Count(r=>r.PolicyRow&&Rules.BrowserValue(r.RegistrySource));
            int dropped=source.Count(r=>r.BrowserCheck&&r.Pick)-next.Count(r=>r.BrowserCheck&&r.Pick);
            var again=ReturnedPolicies(next);
            string summary=again.Count>0?"有 "+again.Count+" 处修复过的位置再次出现网址，请核对来源。":
                "复查完成，网址策略 "+urls+" 条，带网址的快捷方式 "+next.Count(r=>r.Kind=="浏览器快捷方式")+" 个。";
            if(scanner.BrowserWarnings>0)summary+="部分位置未读完，请看扫描提示。";
            string detail=String.Join("\r\n",again.Select(r=>r.Name+"\r\n"+r.Place+"\r\n"));
            Report(summary+
                (dropped>0?"已取消 "+dropped+" 条已变化或消失的勾选。":""),
                detail+"已复查注册表策略、Chrome 和 Edge 用户设置、扩展声明及已发现的浏览器快捷方式。若网址再次出现，请排查安装的软件、启动项和管理策略。新建快捷方式需重新扫描。",dropped>0||again.Count>0||scanner.BrowserWarnings>0);
        }catch(Exception ex){
            if(closed)return;
            SetBusy(false,false);state.Text=previous;Filter();
            Report("浏览器复查未完成，已保留上次结果。",ex.Message,true);
        }
    }
    async void Copy(Entry e,Button button){
        if(e.Location=="")return;
        try{
            Clipboard.SetText(e.Location);
            if(button==null)return;
            button.Content="已复制";await Task.Delay(1100);button.Content="复制路径";
        }catch(Exception ex){Note("未能复制",ex.Message);}
    }
    void Keys(object sender,KeyEventArgs e){
        if(busy)return;
        bool ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
        var item=Current;
        if(e.Key==Key.F5)BeginScan(false,(Keyboard.Modifiers&ModifierKeys.Shift)!=0);
        else if(ctrl&&e.Key==Key.S&&(Keyboard.Modifiers&ModifierKeys.Shift)!=0)OpenHistory();
        else if(ctrl&&e.Key==Key.L)ChooseLocation(null);
        else if(ctrl&&e.Key==Key.I)ToggleInspector();
        else if(ctrl&&e.Key==Key.F){search.Focus();search.SelectAll();}
        else if(e.Key==Key.Escape){
            if(Get<Border>("Notice").IsVisible&&!runningChild)HideNotice();
            else if(returnView!=null)ViewPicks();
            else if(overlayOpen&&Get<Border>("Inspector").IsVisible)HideInspector();else if(search.Text!="")search.Clear();else if(LocationActive)ExitScope();else Reset();
        }
        else if(search.IsKeyboardFocusWithin&&(e.Key==Key.Down||e.Key==Key.Enter)&&shown.Count>0){
            Filter();if(shown.Count>0){list.SelectedIndex=0;list.UpdateLayout();var c=list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;if(c!=null)c.Focus();}
        }
        else if(item!=null&&list.IsKeyboardFocusWithin){
            if(ctrl&&e.Key==Key.U)Uninstall(item.Row);
            else if(ctrl&&e.Key==Key.O)OpenDir(item);
            else if(ctrl&&e.Key==Key.C)Copy(item,null);
            else if(e.Key==Key.Apps)EntryMenu(item,list);
            else if(!(Keyboard.FocusedElement is ListBoxItem))return;
            else if(e.Key==Key.Enter||(e.Key==Key.Space&&!item.Row.Can))Expand(item);
            else if(e.Key==Key.Space)item.Pick=!item.Pick;
            else if(e.Key==Key.Right)Expand(item);
            else if(e.Key==Key.Left)HideInspector();
            else return;
        }else return;
        e.Handled=true;
    }
    void OnMenu(object sender,MouseButtonEventArgs a){
        var f=a.OriginalSource as FrameworkElement;
        var item=f==null?null:f.DataContext as Entry;
        if(item==null||busy)return;
        list.SelectedItem=item;EntryMenu(item,null);a.Handled=true;
    }
    ContextMenu Menu(FrameworkElement target){
        return new ContextMenu{Style=Look("Flyout"),PlacementTarget=target,Placement=target==null?PlacementMode.MousePoint:PlacementMode.Bottom,
           FontFamily=System.Windows.Documents.TextElement.GetFontFamily(root),FontSize=14,MinWidth=166,Background=Brushes.White,BorderBrush=Paint("#CFD5DF")};
    }
    void AddOption(ContextMenu m,string text,Action click,string glyph=""){
        var item=new MenuItem{Style=Look("Option"),Header=text,MinHeight=33,Padding=new Thickness(8,5,14,5)};
        if(glyph!="")item.Icon=new TextBlock{FontFamily=(FontFamily)root.Resources["Glyph"],Text=glyph,Foreground=Paint("#0067C0")};
        item.Click+=delegate{click();};m.Items.Add(item);
    }
    void EntryMenu(Entry e,FrameworkElement target){
        var m=Menu(target);
        if(FocusRules.Id(e.Row)!="")AddOption(m,FocusLabel(e.Row),()=>ToggleFocus(e.Row),"\uE734");
        if(Relations.Available(e.Row))AddOption(m,"关联项目",()=>ShowRelations(e.Row),"\uE8FD");
        if(e.HasDir==Visibility.Visible)AddOption(m,"打开文件夹",()=>OpenDir(e),"\uE8B7");
        if(e.Location!="")AddOption(m,"复制路径",()=>Copy(e,null),"\uE8C8");
        AddOption(m,e.DetailLabel,()=>ShowDetail(e.Row),"\uE946");
        if(!runningChild&&e.Row.PendingRemoval)AddOption(m,"复查卸载结果",()=>RecheckRemoval(e.Row),"\uE72C");
        if(!runningChild&&e.Row.Remove!=null){m.Items.Add(new Separator());AddOption(m,"卸载…",()=>Uninstall(e.Row),"\uE74D");}
        m.IsOpen=true;
    }
    void Choose(Button b,string[] text,int[] ids,int active,Action<int> selected){
        var m=Menu(b);
        foreach(int id in ids){int i=id;AddOption(m,text[i],()=>selected(i),i==active?"\uE73E":"");}
        m.IsOpen=true;
    }
    void OpenTools(Button b){
        var m=Menu(b);m.Placement=PlacementMode.Right;
        foreach(var pair in new[]{"已安装的应用|ms-settings:appsfeatures","程序和功能|appwiz.cpl","默认应用|ms-settings:defaultapps","启动应用|ms-settings:startupapps","任务计划程序|taskschd.msc","服务|services.msc","Windows 安全中心|windowsdefender:"}){
            var a=pair.Split('|');AddOption(m,a[0],()=>Launch(a[1]));
        }
        m.IsOpen=true;
    }
    void SetBusy(bool v,bool change){
        busy=v;writing=v&&change;
        Spin("Wheel",v);Spin("BigWheel",v);Show("EmptySymbol",!v);
        Get<DockPanel>("Side").IsEnabled=Get<Grid>("FindBar").IsEnabled=list.IsEnabled=deep.IsEnabled=cache.IsEnabled=!v;
        Get<Button>("Location").IsEnabled=Get<Border>("ScopeBar").IsEnabled=!v&&!runningChild;
        Get<Border>("Inspector").IsEnabled=filter.IsEnabled=sort.IsEnabled=Get<Button>("InspectorToggle").IsEnabled=!v;
        quick.IsEnabled=!writing;
        Get<Grid>("StatusLine").IsEnabled=!v;
        Label("ScanText",writing?"处理中":v?"停止扫描":"快速扫描");Label("ScanGlyph",v?"\uE71A":"\uE72C");
        quick.ToolTip=v?"停止本轮扫描，保留上次结果":"扫描常用目录、快捷方式和软件登记 (F5)";
        bar.Value=0;bar.IsIndeterminate=writing;Show("Bar",v);Show("Summary",!v);Show("Shortcuts",!compactCenter&&!v&&shown.Count>0&&choice!=10&&choice!=13&&!BatchMissing&&(Software||page==2));
        state.MaxWidth=v?Math.Max(150,root.ActualWidth-521):250;
        if(v){HideNotice();Show("ResetAll",false);Label("Empty",writing?"正在处理…":"正在扫描本机…");}
        else if(Get<Border>("Notice").IsVisible)ArmNoticeTimer();
        else Show("LastNotice",hasResult&&!runningChild);
        RefreshPicks();
    }
    async void BeginScan(bool after,bool longer=false){
        if(busy||runningChild)return;
        if(!after&&data.Any(r=>r.Pick)&&!Ask("重新扫描？","重新扫描会清空所有勾选。","重新扫描"))return;
        debounce.Stop();SetBusy(true,false);state.Text=longer?"准备深度扫描":"准备扫描";
        cancel=new CancellationTokenSource();
        var token=cancel.Token;
        IProgress<Tuple<int,string>> progress=new Progress<Tuple<int,string>>(s=>{
            if(closed||!busy||writing||cancel==null||cancel.Token!=token)return;
            bar.IsIndeterminate=longer&&s.Item1==40;bar.Value=s.Item1;state.Text=s.Item2;
        });
        List<Row> result=null;
        try{
            var scanner=new Scanner((n,s)=>progress.Report(Tuple.Create(n,s)),token);
            var rules=new FocusRules(new LocalRecords());
            result=await Task.Run(()=>{rules.Load();return scanner.Run(longer);});
            if(token.IsCancellationRequested)result=null;
            if(result!=null){focusRules=rules;report=scanner.Summary;}
        }catch(OperationCanceledException){}catch(Exception e){if(!closed)Note("本次扫描未完成",e.Message);}
        cancel.Dispose();cancel=null;if(closed)return;
        if(result!=null){
            returnView=null;Array.Clear(history,0,history.Length);data=result;locationScope=null;
            removalItems.Clear();
            if(noticeFilter==15){noticeFilter=0;Show("NoticeJump",false);}
            state.Text=(longer?"深度扫描完成":"快速扫描完成")+"   "+DateTime.Now.ToString("HH:mm");state.ToolTip=report;
        }else state.Text=data.Count==0?"扫描未完成":"已保留上次结果";
        SetBusy(false,false);
        string lastQuery=search.Text;int lastChoice=choice,lastSort=sortBy;
        Go(page);
        if(lastQuery!=""||lastChoice!=choice||lastSort!=0){
            suppress=true;search.Text=lastQuery;suppress=false;
            choice=(lastChoice==7||lastChoice==14||lastChoice==15)&&result!=null?(page==3?8:0):lastChoice;sortBy=lastSort;Filter();
        }
        HideNotice();
        if(result!=null&&focusRules.Warning!="")Report(focusRules.Warning,"请检查当前账户的数据目录后重新扫描。",true);
    }
    string Bsize(IEnumerable<Row> p){return "文件 "+Sys.Size(p.Sum(r=>r.Bytes));}
    string ReviewText(List<Row> p,Plan plan){
        var s=new StringBuilder();
        if(plan==Plan.Isolate&&p.All(r=>r.CanRepair)){
            if(p.Any(r=>r.PolicyRow))s.AppendLine("仅备份并移除选中的网址策略。不会指定新首页或改动其他策略。");
            if(p.Any(r=>r.LinkRepair))s.AppendLine("先备份快捷方式，再移除单独附加的网址。保留程序、图标和其他参数。手动创建的网站入口请不要勾选。");
            s.AppendLine("修复后请完全退出并重开浏览器。需要撤销时，前往「隔离与恢复」。");
            foreach(var r in p){
                s.AppendLine("\r\n"+r.Name);
                if(r.LinkRepair)s.AppendLine("快捷方式　"+r.Place+"\r\n移除的域名　"+r.BrowserHost);
                else s.AppendLine(r.RegistrySource.EditorPath+"\r\n右侧值名　"+r.RegistrySource.Value);
                s.AppendLine(r.Why);
            }
            return s.ToString();
        }
        if(plan==Plan.Isolate)s.AppendLine("文件移入本机隔离区，暂不释放空间。注册表备份校验后才移除。\r\n厂商残留可能含程序设置，请确认对应软件已卸载。");
        if(plan==Plan.Isolate&&p.Any(x=>x.Whole))s.AppendLine("「疑似卸载残留」会连同子目录一起移走。请先确认没有其他账户或便携版正在使用。可在「隔离与恢复」中找回。");
        if(plan==Plan.Isolate&&p.Any(x=>x.LinkRepair))s.AppendLine("快捷方式先备份后移除单独附加的网址。请保留主动创建的网站入口。");
        if(plan==Plan.Restore&&p.Any(x=>x.LinkRepair))s.AppendLine("恢复快捷方式将重新附加原网址。文件已改变时将跳过。");
        if(plan==Plan.Isolate&&p.Any(x=>x.PolicyRow))s.AppendLine("将备份并移除所选网址策略。处理后重启浏览器复查，其他管理策略可能仍然生效。");
        if(plan==Plan.Isolate&&p.Any(x=>x.Broken))s.AppendLine("失效快捷方式仅移走 .lnk 文件，目标程序及目录不受影响。");
        if(plan==Plan.Restore)s.AppendLine("将恢复至原位置，同名项不会被覆盖。恢复启动项可能使软件在登录时启动。");
        if(plan==Plan.Purge)s.AppendLine("永久删除下列隔离文件和注册表备份，无法撤销。请先确认电脑使用正常。");
        s.AppendLine("\r\n共 "+p.Count+" 项　"+p.Sum(r=>r.Parts==null?0:r.Parts.Count).ToString("N0")+" 个文件　"+Bsize(p)+"　注册表 "+p.Count(r=>r.Parts==null)+" 项\r\n");
        foreach(var r in p)s.AppendLine("•  "+r.Name+"    "+r.Kind+"    "+(r.Missing?"路径失效    ":"")+(r.Parts==null?"":r.Parts.Count+" 个文件  "+r.Size)+"\r\n    "+r.Place+(r.Missing?"\r\n    "+r.Detail:"")+"\r\n");
        return s.ToString();
    }
    async void Apply(Plan plan,Row single=null){
        if(busy||runningChild)return;
        if(CapturingHistory){Report("正在记录系统快照，完成后再处理。");return;}
        var picks=single==null?Picks:new List<Row>{single};if(picks.Count==0)return;
        string label=plan==Plan.Purge?"永久删除":plan==Plan.Restore?"确认恢复":"确认处理";
        if(plan!=Plan.Purge&&picks.Any(r=>Rules.BrowserValue(r.LocationSpot)||r.LinkRepair)){
            if(!Ask("确认浏览器策略的管理权限","请核对快捷方式及网址来源。浏览器策略可在 chrome://policy 或 edge://policy 里查看。只在你自己管理的个人电脑上操作。公司、学校、共享办公设备请先联系管理员。\r\n\r\n只修改明确选中的项目。若策略被其他程序反复写回，请先排查来源。","我管理此电脑"))return;
        }
        bool repair=plan==Plan.Isolate&&picks.All(x=>x.CanRepair);
        if(repair)label="备份并修复";
        else if(single!=null)label="确认隔离";
        string title=repair?"修复 "+picks.Count+" 个浏览器项目？":single==null?"请核对全部勾选项":"隔离「"+single.Name+"」文件夹？";
        if(!Ask(title,ReviewText(picks,plan),label,plan==Plan.Purge,
            single!=null&&data.Any(x=>x.Pick&&x!=single)?"仅处理当前项目，保留其他勾选。":null))return;
        if(plan==Plan.Purge && MessageBox.Show(this,"最后确认，永久删除这 "+picks.Count+" 份备份？删除后无法恢复。","永久删除",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        var changed=new List<Row>();var original=data.ToList();var log=new Log();SetBusy(true,true);state.Text="正在复查";bar.IsIndeterminate=false;bar.Value=0;
        IProgress<Tuple<int,string>> progress=new Progress<Tuple<int,string>>(t=>{if(writing){bar.Value=t.Item1;state.Text=t.Item2;}});
        try{
            await Task.Run(()=>Bundle.ProcessBatch(picks,plan,original,log,changed,(n,s)=>progress.Report(Tuple.Create(n,s))));
        }catch(Exception e){log.Bad("操作中断",e.Message);}
        state.Text="处理结束";bar.Value=100;
        string msg=plan==Plan.Isolate?"成功处理的项目已保留在「隔离与恢复」。确认使用正常后，可永久删除隔离文件以释放空间。":
            plan==Plan.Restore?"成功恢复的条目已移出隔离区。若同名项冲突，原备份将保留。":"永久删除操作已结束。";
        TrackRepairs(changed,plan);
        var refresh=new Scanner((n,t)=>{},CancellationToken.None);
        List<Row> next=null;
        try{
            if(changed.Count>0){
                state.Text="正在更新相关项目";
                next=await Task.Run(()=>refresh.RefreshChanges(original,changed,plan));
                if(refresh.PolicyRefreshError!=null)log.Bad("浏览器策略复查未完成",refresh.PolicyRefreshError);
            }
        }catch(Exception ex){log.Bad("部分列表未更新，请手动扫描",ex.Message);}
        foreach(var blocked in log.Blocked){
            var r=blocked.Key;
            r.Pick=false;r.Op=Op.Info;r.Area=null;r.Parts=null;r.Subdirs=null;r.Bytes=0;
            r.Reg=null;r.Tip="需重新核对";r.Why=blocked.Value;r.Detail="本次已跳过。请确认软件状态后重新扫描。";
        }
        SetBusy(false,false);
        if(next!=null)InstallResults(next);
        else if(changed.Count>0||log.Blocked.Count>0)InstallResults(original.Except(changed).ToList());
        if(returnView!=null&&Picks.Count==0)ViewPicks();
        string done=plan==Plan.Isolate?"已移入隔离区":plan==Plan.Restore?"已恢复":"已永久删除";
        string summary=done+" "+log.OK+" 项"+(log.Fail>0?"，跳过或失败 "+log.Fail+" 项":"");
        bool checkWeb=plan==Plan.Isolate&&changed.Any(x=>x.CanRepair);
        bool returned=checkWeb&&next!=null&&changed.Any(x=>x.CanRepair&&next.Any(r=>r.BrowserCheck&&Sys.Eq.Equals(r.Place,x.Place)));
        if(checkWeb){
            if(repair)summary="已备份并修复 "+log.OK+" 个浏览器项目"+(log.Fail>0?"，异常 "+log.Fail+" 项":"");
            if(next==null||refresh.PolicyRefreshError!=null)summary+="。请重新复查浏览器。";
            else if(returned)summary+="。同一位置又出现网址，请核对写入来源。";
            else summary+="。请完全退出并重开浏览器。";
            msg="可在「隔离与恢复」中撤销。若网址再次出现，请排查写回策略的程序。其他策略仍可能使浏览器显示受管理。\r\n"+msg;
        }else if(repair&&log.Fail>0)summary="修复未完成。请查看详情并复查浏览器。";
        Report(summary,(log.OK>0?msg+"\r\n":"")+log.Summary,log.Fail>0||returned);
        if(plan==Plan.Isolate&&log.Created.Count>0){
            recentBackups.Clear();recentBackups.UnionWith(log.Created);
            if(data.Any(x=>x.Backup!=null&&recentBackups.Contains(x.Backup.Dir)))OfferJump(16);
        }
    }
    void ShowDetail(Row r){
        if(r==null||busy)return;
        var s=new StringBuilder(r.Description);s.AppendLine().AppendLine();
        if(r.PolicyRow)s.AppendLine("按 Win + R 输入 regedit。将「复制路径」得到的键路径粘贴进地址栏，回车后在右侧查找值名。\r\n"+r.RegistrySource.EditorPath+"\r\n右侧值名　"+Sys.Plain(r.RegistrySource.Value)+"\r\n");
        if(r.Brand!="")s.AppendLine("名称或路径命中「"+r.Brand+"」。仅为核查线索，可能包含正常或无关软件。\r\n");
        if(r.Parts!=null){
            if(r.Subdirs!=null){s.AppendLine("整目录处理，包括根目录及以下子目录");foreach(string d in r.Subdirs)s.AppendLine("    "+d);s.AppendLine();}
            s.AppendLine("文件清单（相对原目录）    "+r.Parts.Count.ToString("N0")+" 个    "+r.Size+"\r\n");
            foreach(var p in r.Parts.OrderByDescending(x=>x.Length))s.AppendLine(Sys.Size(p.Length)+"     "+Sys.Plain(p.Path));
        }
        if(r.Op==Op.BrowserLink)s.AppendLine("先备份整个快捷方式，再移除单独附加的网址。不会运行快捷方式或访问网址。");
        else if(r.BrowserCheck&&r.Op==Op.Value)s.AppendLine("只备份和移除列出的导航网址策略。请先在浏览器中核对来源。");
        else if(r.Op==Op.Key||r.Op==Op.Value)s.AppendLine("将先备份并回读验证，只移除上述键及其子键，或箭头所指的单个值。请在卸载对应软件后操作。");
        if(r.Remove!=null)s.AppendLine("点击「卸载」会先核对文件并显示确认窗口，确认后才会执行。");
        else if(r.Op==Op.Info)s.AppendLine("当前状态为「"+r.Action+"」。可以复制名称或位置，使用左侧「系统工具」进一步核实。");
        Note("项目明细",s.ToString());
    }
    bool exporting;
    async void Export(){
        var items=data.Select(r=>r.Copy()).ToList();string overview=report;
        if(exporting)return;
        exporting=true;
        try{
            string target=await SaveReport(this,"扫描清单",true,mode=>mode==3?Reports.TextInventory(items,overview):Reports.Inventory(items,mode==2));
            if(target!=""&&!closed&&!busy&&!runningChild)Report("扫描清单已导出，请在分享前检查隐私信息。",target);
        }catch(Exception ex){if(!closed)Note("未能导出清单",ex.Message);}
        finally{exporting=false;}
    }
    static Task<string> SaveHistoryReport(Window owner,SnapshotDiff diff,IList<SnapshotChange> lines){
        return SaveReport(owner,diff.Earlier==null?"快照清单":"系统变化",false,mode=>Reports.Changes(diff,lines,mode==2));
    }
    static async Task<string> SaveReport(Window owner,string title,bool allowText,Func<int,string> render){
        var dialog=new SaveFileDialog{Title="导出"+title+"（分享前请检查个人信息）",
            Filter="离线 HTML · 精简版（省略位置）|*.html|离线 HTML · 详细版（含路径）|*.html"+(allowText?"|原始 TXT 清单（含路径）|*.txt":""),
            FileName="清屿-"+title+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),OverwritePrompt=true,AddExtension=true};
        if(dialog.ShowDialog(owner)!=true)return "";
        string path=dialog.FileName;int mode=dialog.FilterIndex;
        await Task.Run(()=>Reports.Save(path,render(mode),mode==3));
        return path;
    }
    void Launch(string target){
        try{
            if(target=="ms-settings:appsfeatures"||target=="ms-settings:startupapps"||target=="ms-settings:defaultapps"||target=="windowsdefender:")Process.Start(new ProcessStartInfo(target){UseShellExecute=true});
            else if(target=="taskschd.msc"||target=="services.msc")Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"mmc.exe"),"\""+Path.Combine(Environment.SystemDirectory,target)+"\""){UseShellExecute=false});
            else if(target=="appwiz.cpl")Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"control.exe"),"appwiz.cpl"){UseShellExecute=false});
        }catch(Exception e){MessageBox.Show(this,"可从 Windows 开始菜单手动打开。\r\n"+e.Message,"无法打开");}
    }
    const string HelpText=@"查找软件
左侧选分类，中间点一行，右侧看详情和操作。勾选框只用于批量处理，锁形图标表示需要管理员权限。窄窗口点一行才显示详情。左上角按钮可收起侧栏。
先看「软件与卸载」。点「全部应用」可筛选未登记程序、来自快捷方式的项目或可卸载软件。点列表上方的蓝色数字可直接筛选，再点一次就会取消。用空格隔开多个关键词，例如 D:\ 360，可同时限定盘符和名称。要查所有分类，请先点「全部结果」。
找不到时试试深度扫描。它会继续检查本地固定盘的自建目录，跳过系统目录、目录链接和部分缓存。扫描提示会列出部分遗漏。隐藏、未登记或命中厂商名都不能说明软件有害。

系统快照
按 Ctrl + Shift + S 打开时间线。在安装软件前点「安装前记录」，保存完成后自行安装。安装结束选回同一份记录，再点「安装后对比」。也可以点「新建快照」并手动选择基准。使用同一电脑、账户和权限。只对比两个时间点的可见信息，不能撤销安装或还原系统。
记录最多 30 份，使用当前账户加密，保存在 %LOCALAPPDATA%\ClearIsle\Records。未核实的范围会单独列出。

忽略与导出
从「重点关注」可忽略一条软件提示，点「忽略名单」可以恢复。其他分类、快照和清理规则不变。「导出清单」支持离线 HTML 与 TXT。快照窗口只导出当前筛选结果。精简版省略位置栏，分享之前仍需检查。

关联项目
选中一款软件，在右侧点「关联项目」或用右键打开。按分类查看进程、服务、启动项、计划任务、注册表、快捷方式和配置目录。「仅已确认」只显示路径直接匹配或本条软件的卸载登记。点击「复制位置」可以复制注册表键路径，值名在箭头后。此处只供核对，不会勾选或清理。重新扫描后再打开可更新结果。

查看最近操作
卸载后点「查看相关项」，也可从「全部结果」筛选「上次卸载相关」。只自动核对，清理由你逐项确认。重新扫描会清除此分组。处理后点「查看本次备份」或在「隔离与恢复」筛选「最近一批备份」。批次筛选只在本次运行中保留。被跳过的项目及原因可在底部「详情」中查看。

直接卸载
选中软件，在右侧点「卸载」。核对程序、路径和签名，确认后直接运行原厂卸载器或 Windows Installer。卸载不能通过隔离区撤销。等待卸载期间可以切换分类、搜索和勾选，其他写入操作需要等待向导退出。结束后会局部复查并保留其他勾选。若显示「卸载待复查」，等向导全部关闭后点「复查卸载结果」。没有可用卸载器时，请核对目录和软件来源，不要强删整个文件夹。

失效快捷方式
在「软件与卸载」筛选「失效快捷方式」，点「勾选本页失效项」。仅处理失效 .lnk 文件，确认前请核对清单。带锁的项目需要管理员权限。

主页跳转
在「浏览器」点「主页修复」，用 chrome://policy 或 edge://policy 核对来源。个人电脑上，选中被篡改的主页、启动页或新标签页网址，点「备份并修复」。完全退出并重开浏览器，点「复查策略」检查是否被写回。单位设备请联系管理员。
在注册表编辑器地址栏粘贴「复制路径」所得路径，回车后在右侧查找值名。恢复旧网址请到「隔离与恢复」。

判断卸载残留
在「软件与卸载」或「垃圾文件」里筛选「残留目录」。程序会核对安装、后台、快捷方式及磁盘程序等线索，并检查目录内容。没有发现线索也可能是便携软件，请先核对。点「隔离文件夹」并确认，原位置的目录将整体移到同一盘的隔离区。恢复不会合并同名目录。共享位置需要管理员权限。若是其他账户仍在使用的目录，请保留。

处理文件和登记
先卸载不需要的软件，再重启复查。注册表可以筛选「失效且可处理」。仍是默认关联时，先到系统工具的「默认应用」选择需要的软件，再扫描。仅可处理的项目有勾选框。「文件明细」列出这一组文件。点底部「已选」集中查看所有分类的勾选项，点「返回」回到原处。勾满本页后可取消本页勾选，保留其他分类。
主程序启动时申请管理员权限，普通权限版可检查原账户的个人项目。结果会在状态栏短暂显示，点「上次操作」可再看详情。

恢复和释放空间
隔离文件仍占用空间。确认电脑运行正常后，到「隔离与恢复」选中不需要的备份再永久删除。恢复不会覆盖同名文件或注册表项。注册表备份不保存原键权限。保留原账户及备份文件。

快捷键
Ctrl + F 搜索，F5 快速扫描，Shift + F5 深度扫描，Ctrl + L 指定位置，Ctrl + Shift + S 系统快照。
上下键选中项目，Enter 查看详情，Ctrl + I 显示或隐藏详情栏，空格切换勾选。
Ctrl + C 复制路径，Ctrl + O 打开文件夹，Ctrl + U 核对卸载。
Esc 关闭提示、收起详情、清除搜索或取消确认。";
}
}
