using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace QingLi {
partial class MainWindow {
    readonly System.Windows.Threading.DispatcherTimer noticeTimer=new System.Windows.Threading.DispatcherTimer();
    int noticeEpoch;
    bool lastWarning,hasResult;
    readonly HashSet<Row> removalItems=new HashSet<Row>();
    readonly HashSet<string> recentBackups=new HashSet<string>(Sys.Eq);
    int noticeFilter;
    void OfferJump(int id){
        noticeFilter=id;
        var link=Get<Button>("NoticeJump");
        link.Content=id==15?"查看相关项":"查看本次备份";
        Show("NoticeJump",true);
    }
    void OpenRecent(){
        if(busy||runningChild||noticeFilter==0)return;
        int id=noticeFilter;
        if(returnView==null)history[page]=CaptureView();
        returnView=null;HideNotice();Go(id==15?7:9);
        choice=id;Filter();
    }
    void InitStatus(){
        Get<Button>("NoticeJump").Click+=delegate{OpenRecent();};
        var panel=Get<Border>("Notice");
        noticeTimer.Tick+=delegate{FadeNotice();};
        panel.MouseEnter+=delegate{StopNoticeTimer();};
        panel.MouseLeave+=delegate{ArmNoticeTimer();};
        Get<Button>("Dismiss").Click+=delegate{HideNotice();};
        Get<Button>("MoreNotice").Click+=delegate{
            ShowDetails(Get<TextBox>("NoticeBody").Visibility!=Visibility.Visible);
        };
        Get<Button>("LastNotice").Click+=delegate{
            if(!hasResult||busy||runningChild)return;
            Show("LastNotice",false);Show("State",false);
            Show("Notice",true);ShowDetails(true);
        };
    }
    void StopNoticeTimer(){
        noticeEpoch++;
        noticeTimer.Stop();
        Get<Border>("Notice").BeginAnimation(UIElement.OpacityProperty,null);
    }
    void ArmNoticeTimer(){
        StopNoticeTimer();
        var panel=Get<Border>("Notice");
        if(closed||busy||runningChild||!panel.IsVisible||panel.IsMouseOver||Get<TextBox>("NoticeBody").IsVisible)return;
        noticeTimer.Interval=TimeSpan.FromSeconds(lastWarning?10:4);
        noticeTimer.Start();
    }
    async void FadeNotice(){
        noticeTimer.Stop();
        var panel=Get<Border>("Notice");
        if(closed||busy||runningChild||!panel.IsVisible||panel.IsMouseOver||Get<TextBox>("NoticeBody").IsVisible)return;
        if(!SystemParameters.ClientAreaAnimation){HideNotice();return;}
        int epoch=noticeEpoch;
        var fade=new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(175));
        panel.BeginAnimation(UIElement.OpacityProperty,fade);
        // A minimized or remote WPF window can stop delivering animation completion events.
        // Let elapsed time end the notice, and leave newer reports or user interaction alone.
        await System.Threading.Tasks.Task.Delay(200);
        if(!closed&&noticeEpoch==epoch)HideNotice();
    }
    void ShowDetails(bool visible){
        Show("NoticeBody",visible);
        Get<Button>("MoreNotice").Content=visible?"收起":"详情";
        if(visible){
            StopNoticeTimer();
            Get<TextBox>("NoticeBody").ScrollToHome();
        }else ArmNoticeTimer();
    }
    void HideNotice(){
        StopNoticeTimer();
        Show("NoticeBody",false);Show("Notice",false);
        Show("State",true);
        Show("LastNotice",hasResult&&!busy&&!runningChild);
    }
    void Report(string text,string detail="",bool warning=false){
        StopNoticeTimer();
        noticeFilter=0;Show("NoticeJump",false);
        lastWarning=warning;hasResult=!runningChild;
        Label("NoticeText",Sys.Plain(text));
        Get<TextBlock>("NoticeText").ToolTip=text;
        Label("NoticeIcon",warning?"\uE7BA":"\uE930");
        Get<TextBlock>("NoticeIcon").Foreground=Paint(warning?"#A56106":"#15845E");
        Get<TextBlock>("NoticeText").Foreground=Paint(warning?"#8A5107":"#344152");
        Get<TextBox>("NoticeBody").Text=text+(String.IsNullOrWhiteSpace(detail)?"":"\r\n"+detail);
        Show("State",false);Show("LastNotice",false);Show("NoticeIcon",!runningChild);
        Show("Dismiss",!runningChild);Show("Notice",true);
        ShowDetails(false);
    }
    void WaitForWizard(bool waiting){
        runningChild=waiting;
        Spin("Wheel",waiting);
        Get<Button>("UninstallSelected").IsEnabled=Get<Button>("IsolateSelected").IsEnabled=!waiting;
        Get<Button>("RepairSelected").IsEnabled=Get<Button>("RefreshPolicies").IsEnabled=!waiting;
        Get<Button>("RecheckSelected").IsEnabled=quick.IsEnabled=deep.IsEnabled=Get<Button>("Location").IsEnabled=Get<Button>("ScanScope").IsEnabled=!waiting;
        Get<Button>("Review").IsEnabled=Get<Button>("Purge").IsEnabled=!waiting;
        Get<Button>("Review").ToolTip=waiting?"请先完成正在运行的卸载向导。":null;
    }
    void InstallResults(List<Row> next){
        var scroll=Child<ScrollViewer>(list);
        double y=scroll==null?0:scroll.VerticalOffset;
        var previous=Current==null?null:Current.Row;
        int before=list.SelectedIndex;
        bool keepPanel=overlayOpen;
        data=next;
        for(int i=0;i<pages.Length;i++){
            int count=next.Count(r=>InPage(r,i));
            counts[i].Text=count>0?count.ToString("N0"):"";
        }
        Filter();
        var match=shown.FirstOrDefault(x=>x.Row==previous);
        if(match==null&&previous!=null&&previous.Backup!=null)match=shown.FirstOrDefault(x=>x.Row.Backup!=null&&Sys.Eq.Equals(x.Row.Backup.Dir,previous.Backup.Dir));
        if(match==null&&before>=0&&shown.Count>0)match=shown[Math.Min(before,shown.Count-1)];
        if(match!=null){overlayOpen=keepPanel;list.SelectedItem=match;SyncInspector();}
        list.UpdateLayout();
        scroll=Child<ScrollViewer>(list);
        if(scroll!=null)scroll.ScrollToVerticalOffset(y);
        state.Text="局部更新   "+DateTime.Now.ToString("HH:mm");state.ToolTip="仅更新本次操作涉及的项目。需要重新检查所有位置时，可按 F5。";
    }
}
}

namespace QingLi {
partial class MainWindow {
    bool collapsed;
    readonly TranslateTransform slide=new TranslateTransform();
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int data,int size);
    void InitNavigation(){
        SourceInitialized+=delegate{
            if(SystemParameters.HighContrast)return;
            try{int color=0xFCF8F5;DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle,35,ref color,4);}catch{}
        };
        Get<Border>("Indicator").RenderTransform=slide;
        Get<StackPanel>("NavList").SizeChanged+=delegate{MoveIndicator(page,false);};
        Loaded+=delegate{MoveIndicator(page,false);};
        Get<Border>("RailSurface").SizeChanged+=delegate{FadeRailLabels();};
        Get<Button>("Fold").Click+=delegate{Fold(!collapsed);};
    }
    double ExpandedRail {get{return root.ActualWidth<980?194:216;}}
    void FadeRailLabels(){
        double width=Get<Border>("RailSurface").ActualWidth;
        double opacity=Math.Max(0,Math.Min(1,(width-125)/(ExpandedRail-125)));
        Get<StackPanel>("Brand").Opacity=opacity;
        foreach(var b in nav.Concat(Get<StackPanel>("Utilities").Children.OfType<Button>()))
            ((Grid)b.Content).Children[1].Opacity=opacity;
        foreach(var h in Get<StackPanel>("NavList").Children.OfType<TextBlock>())h.Opacity=opacity;
    }
    double railTarget;
    int railEpoch;
    void SetRailWidth(bool animate){
        var rail=Get<Border>("RailSurface");
        double target=collapsed?72:ExpandedRail;
        double from=rail.Width;
        if(railTarget==target)return;
        int epoch=++railEpoch;
        railTarget=target;
        rail.BeginAnimation(FrameworkElement.WidthProperty,null);
        if(!animate||!SystemParameters.ClientAreaAnimation||Math.Abs(from-target)<0.5){rail.Width=target;return;}
        rail.Width=from;
        var motion=new DoubleAnimation(from,target,TimeSpan.FromMilliseconds(245)){
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseInOut}};
        motion.Completed+=delegate{
            if(epoch!=railEpoch||closed)return;
            rail.Width=target;
            rail.BeginAnimation(FrameworkElement.WidthProperty,null);
        };
        rail.BeginAnimation(FrameworkElement.WidthProperty,motion);
    }
    void Fold(bool yes){
        collapsed=yes;
        Label("FooterInfo",(yes?(Sys.Admin?"管理员权限   ·   ":"普通权限   ·   "):"")+"离线版 0.5.0-dev");
        var f=Get<Button>("Fold");
        f.ToolTip=yes?"展开侧边栏":"收起侧边栏";
        System.Windows.Automation.AutomationProperties.SetName(f,(string)f.ToolTip);
        SetRailWidth(true);
    }
    void MoveIndicator(int index,bool animate){
        var target=nav[index];if(target.ActualHeight<=0)return;
        var y=target.TranslatePoint(new Point(0,0),Get<StackPanel>("NavList")).Y+(target.ActualHeight-18)/2;
        double from=slide.Y;
        slide.BeginAnimation(TranslateTransform.YProperty,null);slide.Y=y;
        if(animate&&SystemParameters.ClientAreaAnimation&&Math.Abs(y-from)>0.1){
            var move=new DoubleAnimation(from,y,TimeSpan.FromMilliseconds(205)){
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};
            slide.BeginAnimation(TranslateTransform.YProperty,move);
        }
    }
    void Spin(string name,bool on){
        var node=Get<FrameworkElement>(name);Show(name,on);
        var a=node.RenderTransform as RotateTransform;
        if(a==null||a.IsFrozen){a=new RotateTransform();node.RenderTransform=a;}
        a.BeginAnimation(RotateTransform.AngleProperty,on?new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(850)){RepeatBehavior=RepeatBehavior.Forever}:null);
    }
}
}
