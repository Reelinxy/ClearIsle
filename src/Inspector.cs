using System;
using System.Windows;
using System.Windows.Controls;

namespace QingLi {
partial class MainWindow {
    bool inspectorHidden,overlayOpen,compactCenter;
    void InitInspector(){
        Get<Border>("Inspector").AddHandler(Button.ClickEvent,new RoutedEventHandler(OnAction));
        Get<Button>("InspectorToggle").Click+=delegate{ToggleInspector();};
        Get<Button>("CloseInspector").Click+=delegate{HideInspector();};
        Get<Grid>("Workspace").SizeChanged+=delegate{ResizeInspector();};
        Get<Grid>("Center").SizeChanged+=delegate{
            double w=Get<Grid>("Center").ActualWidth;
            Show("SortText",w>=540);
            Show("BrokenShortcut",w>=620&&!String.IsNullOrEmpty(Get<Button>("BrokenFilter").Content as string));
            compactCenter=w<465;
            if(page==6&&choice==12)Show("PageChecks",!compactCenter);
            Show("Shortcuts",!compactCenter&&!busy&&shown.Count>0&&choice!=10&&choice!=13&&!BatchMissing&&(Software||page==2));
            var clear=Get<Button>("Clear");
            clear.Content=compactCenter?"清空":"清空勾选";
            Get<Button>("Review").MinWidth=compactCenter?86:110;
            Get<Button>("Purge").Content="永久删除";
            Get<Button>("Purge").ToolTip="永久删除所选备份";
            Get<Button>("Review").Padding=Get<Button>("Purge").Padding=clear.Padding=compactCenter?new Thickness(6,4,6,4):new Thickness(12,4,12,4);
        };
        list.SelectionChanged+=delegate{SyncInspector();};
    }
    string FocusLabel(Row row){return focusRules.Matches(row)?"恢复重点关注":"忽略此软件提示";}
    void ToggleFocus(Row row){
        if(row==null||busy||runningChild||FocusRules.Id(row)=="")return;
        bool ignore=!focusRules.Matches(row);
        if(ignore&&!Ask("忽略「"+row.Name+"」的提示？",
            "只在「重点关注」中隐藏当前软件记录。软件与卸载、浏览器、快照和其他页面仍正常显示。不会放行任何清理操作。\r\n\r\n可在「重点关注 → 忽略名单」恢复。","忽略提示"))return;
        try{
            focusRules.Set(row,ignore);
            InstallResults(data);SyncInspector();
            Report(ignore?"已忽略此软件提示，可在「重点关注 → 忽略名单」恢复。":"已移除这条忽略记录。");
        }catch(Exception ex){
            focusRules.Load();InstallResults(data);
            Report("无法保存忽略名单，已重新核对。",ex.Message,true);
        }
    }
    void ToggleInspector(){
        if(Get<Border>("Inspector").IsVisible)HideInspector();
        else if(Current!=null)Expand(Current);
    }
    void HideInspector(){
        inspectorHidden=true;overlayOpen=false;ResizeInspector();
        list.Focus();
    }
    void SyncInspector(){
        var panel=Get<Border>("Inspector");
        var app=Current==null?null:Current.Row;
        Show("IgnoreFocus",FocusRules.Id(app)!="");
        if(app!=null)Get<Button>("IgnoreFocus").Content=FocusLabel(app);
        if(panel.DataContext!=Current){
            panel.DataContext=Current;
            Get<ScrollViewer>("InspectorScroll").ScrollToTop();
        }
        ResizeInspector();
    }
    void ResizeInspector(){
        double width=Get<Grid>("Workspace").ActualWidth;
        bool narrow=root.ActualWidth-ExpandedRail<820;
        bool visible=Current!=null&&!inspectorHidden&&(!narrow||overlayOpen);
        double w=narrow?Math.Max(240,Math.Min(274,Math.Round(width*0.40))):Math.Max(270,Math.Min(335,Math.Round(width*0.30)));
        Get<ColumnDefinition>("InspectorSpace").Width=new GridLength(visible?w:0);
        Show("Inspector",visible);
        Get<Button>("InspectorToggle").Background=visible?Paint("#E6ECF5"):System.Windows.Media.Brushes.Transparent;
        if(open!=Current||!visible){
            if(open!=null)open.IsOpen=false;
            open=visible?Current:null;
            if(open!=null)open.IsOpen=true;
        }
    }
}
}
