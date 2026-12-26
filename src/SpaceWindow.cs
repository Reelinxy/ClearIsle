using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QingLi {
partial class MainWindow {
    SpaceWindow spaceWindow;
    void ChooseSpace(){
        if(spaceWindow!=null){
            if(spaceWindow.WindowState==WindowState.Minimized)spaceWindow.WindowState=WindowState.Normal;
            spaceWindow.Activate();return;
        }
        var picker=PathDialog(locationScope!=null&&locationScope.DirectoryTarget?locationScope.PathName:"",true);
        if(picker.ShowDialog()!=true)return;
        var win=new SpaceWindow(this);
        spaceWindow=win;win.Closed+=delegate{spaceWindow=null;};
        win.Show();win.LoadPath(((ScanLocation)picker.Tag).PathName);
    }
    sealed class SizeLine {
        public readonly SpaceEntry Item;
        readonly double pct;
        public SizeLine(SpaceEntry entry,long sum){Item=entry;pct=sum==0?0:100.0*entry.Bytes/sum;}
        public string FullPath {get{return Sys.Plain(Item.PathName);}}
        public string Name {get{return Item.Label;}}
        public string Color {get{return Item.Folder?"#187AE5":"#25857B";}}
        public string Glyph {get{return Item.Folder?"\uE8B7":"\uE8A5";}}
        public string Detail {get{return Item.Folder?Item.Files.ToString("N0")+" 个文件":Sys.Plain(Path.GetDirectoryName(Item.PathName));}}
        public string Size {get{return Sys.Size(Item.Bytes);}}
        public double Pixels {get{return pct==0?0:Math.Max(1.5,Math.Min(100,pct));}}
        public string Share {get{return pct>0&&pct<.1?"<0.1%":pct.ToString("0.#")+"%";}}
    }
    sealed class SpaceWindow:Window {
        readonly MainWindow host;
        public readonly Grid view;
        readonly ListBox results;
        public SpaceReport current;
        public CancellationTokenSource pending;
        string requested;
        bool gone,large;
        public T Field<T>(string name) where T:class{return (T)view.FindName(name);}
        Button B(string name){return Field<Button>(name);}
        TextBlock T(string name){return Field<TextBlock>(name);}
        SizeLine Selected{get{return results.SelectedItem as SizeLine;}}
        public SpaceWindow(MainWindow owner){
            host=owner;Owner=owner;Icon=owner.Icon;Title="空间分析  ·  清屿";
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            var work=SystemParameters.WorkArea;
            MinWidth=Math.Min(650,work.Width);MinHeight=Math.Min(465,work.Height);
            Width=Math.Min(860,work.Width-18);Height=Math.Min(690,work.Height-20);
            view=(Grid)((DataTemplate)host.root.Resources["SpacePage"]).LoadContent();
            view.Resources.MergedDictionaries.Add(host.root.Resources);
            Content=view;
            results=Field<ListBox>("Results");
            results.SelectionChanged+=delegate{Selection();};
            results.MouseDoubleClick+=delegate(object s,MouseButtonEventArgs e){
                if(ItemsControl.ContainerFromElement(results,e.OriginalSource as DependencyObject) is ListBoxItem)EnterSelected();
            };
            results.PreviewKeyDown+=delegate(object s,KeyEventArgs e){
                if(e.Key==Key.Enter){EnterSelected();e.Handled=true;}
                if(e.Key==Key.C&&Keyboard.Modifiers==ModifierKeys.Control){CopySelection();e.Handled=true;}
            };
            B("Refresh").Click+=delegate{if(pending!=null)Stop();else if(requested!=null)LoadPath(requested);};
            B("Up").Click+=delegate{ParentLocation();};
            B("Choose").Click+=delegate{
                var picker=host.PathDialog(requested,true);picker.Owner=this;
                if(picker.ShowDialog()==true)LoadPath(((ScanLocation)picker.Tag).PathName);
            };
            B("Children").Click+=delegate{large=false;Display();};
            B("Largest").Click+=delegate{large=true;Display();};
            B("Explore").Click+=delegate{EnterSelected();};
            B("Reveal").Click+=delegate{
                if(Selected==null||pending!=null)return;
                try{
                    var item=Selected.Item;
                    ShowFolder(item.Folder?item.PathName:Path.GetDirectoryName(item.PathName));
                }catch(Exception ex){Message(ex.Message,true);}
            };
            B("Copy").Click+=delegate{CopySelection();};
            B("Skipped").Click+=delegate{
                if(current==null)return;
                var popup=host.Dialog("统计范围",current.Location+"\r\n"+current.Counts+"  ·  "+current.Notes+
                    "\r\n\r\n按逻辑大小计算。硬链接按路径分别计入，稀疏文件或压缩文件的实际占用可能更少。结果不等同于可释放空间。"+
                    "\r\n\r\n跳过系统和恢复目录、隔离区、重解析点及脱机文件。当前目录和最大文件各列出前 "+SpaceReport.Limit+" 项。"+
                    (current.Examples.Count==0?"":"\r\n\r\n无法读取的路径（最多 8 处）\r\n"+String.Join("\r\n",current.Examples)));
                popup.Owner=this;popup.ShowDialog();
            };
            PreviewKeyDown+=delegate(object s,KeyEventArgs e){
                if(e.Key==Key.Escape){if(pending!=null)Stop();else Close();e.Handled=true;}
                else if(e.Key==Key.F5&&pending==null&&requested!=null){LoadPath(requested);e.Handled=true;}
                else if(e.SystemKey==Key.Up&&Keyboard.Modifiers==ModifierKeys.Alt){ParentLocation();e.Handled=true;}
            };
            Closed+=delegate{gone=true;if(pending!=null)pending.Cancel();};
            Selection();
        }
        void Stop(){
            pending.Cancel();B("Refresh").IsEnabled=false;T("Stats").Text="正在停止…";
        }
        void ParentLocation(){
            if(pending!=null||current==null||current.Location.Length<=3)return;
            LoadPath(Path.GetDirectoryName(current.Location));
        }
        void CopySelection(){
            if(pending!=null||Selected==null)return;
            try{Clipboard.SetText(Selected.Item.PathName);Message("已复制  ·  "+Selected.FullPath,false);}
            catch(Exception ex){Message(ex.Message,true);}
        }
        void EnterSelected(){
            if(Selected==null||pending!=null)return;
            var item=Selected.Item;
            var dir=item.Folder?item.PathName:Path.GetDirectoryName(item.PathName);
            if(!item.Folder&&Sys.Eq.Equals(dir,current.Location)){
                large=false;Display();SelectPath(item.PathName);return;
            }
            LoadPath(dir,item.Folder?null:item.PathName);
        }
        void SelectPath(string path){
            var match=results.Items.OfType<SizeLine>().FirstOrDefault(x=>Sys.Eq.Equals(x.Item.PathName,path));
            if(match!=null){results.SelectedItem=match;results.ScrollIntoView(match);}
            else Message("已进入文件所在目录，该文件未列入当前前 "+SpaceReport.Limit+" 项。",false);
        }
        void Message(string message,bool warning){
            var label=T("Status");label.Text=Sys.Plain(message);label.ToolTip=label.Text;
            label.Foreground=Paint(warning?"#963D19":"#505D6D");
        }
        void Selection(){
            var row=Selected;
            B("Reveal").IsEnabled=B("Explore").IsEnabled=B("Copy").IsEnabled=row!=null&&pending==null;
            B("Explore").Content=row==null||row.Item.Folder?"进入目录":"定位目录";
            B("Explore").IsEnabled&=row==null||row.Item.Folder||large;
            Message(row==null?"双击文件夹可查看下一层。":row.FullPath,false);
        }
        public void Display(){
            if(current==null||gone)return;
            requested=current.Location;
            var rows=large?current.Largest:current.Items;
            T("CurrentPath").Text=Sys.Plain(requested);T("CurrentPath").ToolTip=T("CurrentPath").Text;
            T("Total").Text=Sys.Size(current.Bytes);T("Stats").Text=current.Counts;
            B("Skipped").Content=current.Notes;B("Skipped").Foreground=Paint(current.Errors>0?"#A25012":"#195DA7");
            B("Skipped").IsEnabled=true;
            B("Up").IsEnabled=current.Location.Length>3;
            B("Children").Background=large?Brushes.Transparent:Paint("#DCEEFF");
            B("Largest").Background=!large?Brushes.Transparent:Paint("#DCEEFF");
            long amount=large?current.Files:current.Direct;
            T("SortNote").Text=(amount>rows.Count?"前 "+rows.Count+" / ":"")+amount.ToString("N0")+" 项   ·   按大小排序";
            results.ItemsSource=rows.Select(x=>new SizeLine(x,current.Bytes)).ToList();
            results.SelectedIndex=rows.Count==0?-1:0;
            if(results.SelectedItem!=null)results.ScrollIntoView(results.SelectedItem);
            T("Empty").Text=rows.Count==0?"此处未统计到"+(large?"文件。":"内容。"):"";
            Selection();
        }
        public async void LoadPath(string directory,string toSelect=null){
            if(gone||pending!=null||String.IsNullOrEmpty(directory))return;
            requested=directory;
            var cts=new CancellationTokenSource();pending=cts;
            var token=cts.Token;
            var bar=Field<ProgressBar>("Busy");bar.Visibility=Visibility.Visible;bar.IsIndeterminate=true;
            T("Total").Text="统计中…";T("CurrentPath").Text=Sys.Plain(directory);T("CurrentPath").ToolTip=T("CurrentPath").Text;
            T("Stats").Text="";T("Empty").Text="正在分析文件大小，可随时停止。";T("SortNote").Text="";
            results.Visibility=Visibility.Hidden;B("Skipped").Content="";
            B("Refresh").Content="停止";
            foreach(var id in new[]{"Up","Choose","Children","Largest","Skipped"})B(id).IsEnabled=false;
            Selection();Message("清屿主窗口可以继续使用。",false);
            IProgress<string> state=new Progress<string>(s=>{if(!gone&&pending==cts&&!token.IsCancellationRequested)T("Stats").Text=s;});
            SpaceReport next=null;string error=null;
            try{next=await Task.Run(()=>SpaceReport.Analyze(directory,token,s=>state.Report(s)));}
            catch(OperationCanceledException){}
            catch(Exception ex){error=ex.Message;}
            if(token.IsCancellationRequested)next=null;
            cts.Dispose();pending=null;
            if(gone)return;
            bar.IsIndeterminate=false;bar.Visibility=Visibility.Collapsed;
            B("Refresh").IsEnabled=B("Choose").IsEnabled=true;B("Refresh").Content="刷新";
            B("Children").IsEnabled=B("Largest").IsEnabled=next!=null||current!=null;
            results.Visibility=Visibility.Visible;
            if(next!=null){
                if(current==null||!Sys.Eq.Equals(current.Location,next.Location)||toSelect!=null)large=false;
                current=next;
            }
            if(current!=null)Display();
            else{T("Total").Text="未完成";T("Stats").Text="";T("Empty").Text="可刷新重试或选择其他位置。";}
            if(next==null)Message((error??"已停止分析。")+(current!=null?" 已保留上次结果。":""),error!=null);
            else if(toSelect!=null)SelectPath(toSelect);
        }
    }
}
}
