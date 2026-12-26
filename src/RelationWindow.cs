using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading.Tasks;

namespace QingLi {
partial class MainWindow {
    RelationWindow related;
    void ShowRelations(Row row){
        if(busy||closed||!Relations.Available(row)||!data.Contains(row))return;
        if(related==null){
            related=new RelationWindow(this);
            related.Closed+=delegate{related=null;};
            related.Show();
        }
        if(related.WindowState==WindowState.Minimized)related.WindowState=WindowState.Normal;
        related.Activate();
        related.Read(row,data.ToArray());
    }
    sealed class RelationWindow:Window {
        public readonly Grid view;
        readonly ListBox evidence;
        readonly CheckBox only;
        readonly Button[] categories=new Button[8];
        readonly TextBlock[] badges=new TextBlock[8];
        List<Relation> all=new List<Relation>();
        int epoch,group;
        const string hint="只读 · 基于打开时的扫描结果，关联不代表可以安全删除。";
        public T Field<T>(string id) where T:class{return (T)view.FindName(id);}
        public RelationWindow(MainWindow host){
            Owner=host;Icon=host.Icon;Title="关联项目  ·  清屿";
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            var work=SystemParameters.WorkArea;
            MinWidth=Math.Min(work.Width,635);MinHeight=Math.Min(425,work.Height);
            Width=Math.Min(860,work.Width-18);Height=Math.Min(676,work.Height-18);
            view=(Grid)((DataTemplate)host.root.Resources["RelationsPage"]).LoadContent();
            view.Resources.MergedDictionaries.Add(host.root.Resources);Content=view;
            evidence=Field<ListBox>("Evidence");only=Field<CheckBox>("OnlyConfirmed");
            var panel=Field<StackPanel>("Categories");
            for(int i=0;i<categories.Length;i++){
                int n=i;
                var b=new Button{Style=host.Look("Nav"),MinHeight=37,Margin=new Thickness(0,0,0,i==0?12:2)};
                var line=new DockPanel{Margin=new Thickness(12,0,12,0)};
                badges[i]=new TextBlock{Style=host.Look("Meta"),Margin=new Thickness(6,0,0,0)};
                DockPanel.SetDock(badges[i],Dock.Right);line.Children.Add(badges[i]);
                line.Children.Add(new TextBlock{Text=i==0?"全部关联":Relations.Groups[i-1],VerticalAlignment=VerticalAlignment.Center});
                b.Content=line;b.Click+=delegate{group=n;Refresh();};categories[i]=b;panel.Children.Add(b);
            }
            SizeChanged+=delegate{
                foreach(var b in categories)b.MinHeight=ActualHeight<525?28:37;
            };
            only.Click+=delegate{Refresh();};
            evidence.SelectionChanged+=delegate{
                var r=evidence.SelectedItem as Relation;
                Field<Button>("Copy").IsEnabled=r!=null&&!String.IsNullOrEmpty(r.CopyPath);
                Field<Button>("Copy").ToolTip=r==null?null:r.CopyPath;
                Field<TextBlock>("Note").Text=hint;
            };
            Field<Button>("Close").Click+=delegate{Close();};
            Field<Button>("Copy").Click+=delegate{CopyLocation();};
            PreviewKeyDown+=delegate(object s,KeyEventArgs e){
                if(e.Key==Key.Escape){Close();e.Handled=true;}
                else if(e.Key==Key.C&&Keyboard.Modifiers==ModifierKeys.Control){CopyLocation();e.Handled=true;}
            };
            Closed+=delegate{epoch++;};
        }
        void CopyLocation(){
            var item=evidence.SelectedItem as Relation;
            if(item==null||String.IsNullOrEmpty(item.CopyPath))return;
            try{Clipboard.SetText(item.CopyPath);Field<TextBlock>("Note").Text="已复制所选位置。";}
            catch(Exception){Field<TextBlock>("Note").Text="剪贴板正忙，请稍后再试。";}
        }
        public async void Read(Row app,Row[] rows){
            int request=++epoch;
            group=0;only.IsChecked=false;all.Clear();Refresh();
            Field<TextBlock>("Name").Text=app.Name+"   ·   关联项目";
            var path=Field<TextBlock>("Path");path.Text=app.ProgramFile!=""?app.ProgramFile:app.Folder!=""?app.Folder:app.Place;path.ToolTip=path.Text;
            Field<TextBlock>("Empty").Text="正在比对路径…";
            view.IsEnabled=false;
            try{
                var found=await Task.Run(()=>Relations.Find(app,rows));
                if(request!=epoch)return;
                all=found;Refresh();
            }catch(Exception ex){
                if(request==epoch)Field<TextBlock>("Empty").Text="关联分析未完成。\n"+Sys.Plain(ex.Message);
            }finally{if(request==epoch)view.IsEnabled=true;}
        }
        void Refresh(){
            var active=only.IsChecked==true?all.Where(x=>x.Level==0).ToList():all;
            for(int i=0;i<categories.Length;i++){
                int count=i==0?active.Count:active.Count(x=>x.Group==i-1);
                badges[i].Text=count.ToString("N0");
                categories[i].Background=group==i?Paint("#DBEAFB"):Brushes.Transparent;
                categories[i].Foreground=group==i?Paint("#105FAF"):Paint("#283442");
                categories[i].FontWeight=group==i?FontWeights.SemiBold:FontWeights.Normal;
            }
            var result=active.Where(x=>group==0||x.Group==group-1).ToList();
            Field<TextBlock>("Counts").Text=String.Join("     ·     ",Enumerable.Range(0,3).Select(i=>Relations.Levels[i]+"  "+result.Count(x=>x.Level==i)));
            Field<TextBlock>("Note").Text=hint;
            Field<TextBlock>("Empty").Text=result.Count>0?"":only.IsChecked==true?"此范围没有已确认的关联。\n取消“仅已确认”可查看其他线索。":"本次扫描未发现相关证据。\n可在主窗口深度扫描后再查看。";
            evidence.ItemsSource=result;Field<Button>("Copy").IsEnabled=false;
            if(result.Count>0){evidence.SelectedIndex=0;evidence.ScrollIntoView(result[0]);}
        }
    }
}
}
