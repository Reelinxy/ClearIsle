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
