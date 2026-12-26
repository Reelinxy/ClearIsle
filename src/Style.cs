using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace QingLi {
sealed class Entry : INotifyPropertyChanged {
    public readonly Row Row;
    readonly Action selected;
    public Entry(Row row,Action onPick){Row=row;selected=onPick;}
    public event PropertyChangedEventHandler PropertyChanged;
    void Change(string name){var notify=PropertyChanged;if(notify!=null)notify(this,new PropertyChangedEventArgs(name));}
    public bool IsOpen {get;set;}
    public bool ReserveCheck {get;set;}
    public double CheckWidth {get{return ReserveCheck?42:0;}}
    public bool Pick {get{return Row.Pick;}set{if(!Row.Can||Row.Pick==value)return;Row.Pick=value;Change("Pick");selected();}}
    public void Sync(){Change("Pick");}
    static Visibility If(bool b){return b?Visibility.Visible:Visibility.Collapsed;}
    public Visibility Selectable {get{return If(Row.Can);}}
    public Visibility LockVisible {get{return If(Row.Locked);}}
    public string RemovalLabel {get{return Row.PendingRemoval?"重新卸载…":"卸载";}}
    public Visibility BrowserPageVisible {get{return If(Row.BrowserPage!="");}}
    public string BrowserPageLabel {get{return Row.PolicyRow?"复制策略页地址":Row.Kind=="浏览器扩展"?"复制扩展页地址":"复制设置页地址";}}
    public string BrowserPageTip {get{return Row.BrowserPage+"   粘贴到浏览器地址栏";}}
    public Visibility RepairVisible {get{return If(Row.CanRepair);}}
    public Visibility CanRecheck {get{return If(Row.PendingRemoval);}}
    public void SyncRemoval(){
        foreach(string field in new[]{"CanRecheck","RemovalLabel","Status","StatusColor","Diagnosis","AdviceTitle","Advice"})Change(field);
    }
    public Visibility HasRelations {get{return If(Relations.Available(Row));}}
    public Visibility HasRemoval {get{return If(Row.Remove!=null);}}
    public Visibility CanMoveTree {get{return If(Row.Whole&&Row.Can);}}
    public Visibility HasDir {get{return If(!String.IsNullOrEmpty(DirectoryPath));}}
    public Visibility HasPath {get{return If(!String.IsNullOrWhiteSpace(Location));}}
    public string Name {get{return Row.Name;}}
    public string SelectName {get{return "勾选 "+Name;}}
    public string DetailLabel {get{return Row.Parts==null?"查看明细":"文件明细";}}
    public string DirectoryPath {get{
        if(Row.Folder!="")return Row.Folder;
        if(Row.Op==Op.Files && Row.Area!=null)return Row.Area.Path;
        if(Row.Kind.EndsWith("目录")&&Row.Place.Length>3&&Row.Place[1]==':')return Row.Place;
        return "";
    }}
    public string Location {get{return Row.LocationSpot!=null&&Row.ProgramFile==""&&Row.Folder==""?Row.LocationSpot.EditorPath:Row.LinkTarget!=""?Row.Place:Row.ProgramFile!=""?Row.ProgramFile:Row.Folder!=""?Row.Folder:Row.Place;}}
    public string Line {get{
        string text=Location;
        if(text==""||text==Row.Name)text=Row.Brand!=""?Row.Brand:Row.Kind;
        if(Row.Op==Op.Stored)text=Row.Stamp+"    "+text;
        return text.Replace('\r',' ').Replace('\n',' ');
    }}
    public string Status {get{
        if(Row.PendingRemoval)return "卸载待复查";
        if(Row.Locked)return "需管理员权限";
        if(Row.Broken)return "目标缺失";
        if(Row.Whole)return Row.Can?"疑似残留  ·  "+Row.Size:"残留  ·  需管理员";
        if(Row.Op==Op.Files&&Row.Can)return Row.Size;
        if(Row.Op==Op.Stored)return Row.Bytes>0?Row.Size:Row.Kind;
        if(Row.Unregistered)return Row.Remove!=null?"未登记  ·  可卸载":"未登记";
        if(Row.Op==Op.BrowserLink)return "可修复网址";
        if(Row.CanRepair)return Row.Tip=="导航网址"?"导航网址  ·  可修复":"可手动修复";
        if(Row.PolicyRow)return "仅查看";
        if(Row.Remove!=null)return Row.Kind=="隐藏卸载项"?"隐藏  ·  可卸载":"可卸载";
        if(Row.Missing&&!Row.Can&&Row.Action=="仅查看")return "路径失效";
        return Row.Action=="仅查看"?Row.Kind:Row.Action;
    }}
    public string Caption {get{
        if(Row.LinkTarget!=""){
            string dir=Path.GetFileName(Row.Folder);
            if(Sys.Eq.Equals(dir,"Desktop"))dir=Row.SystemWide?"公共桌面":"桌面";
            if(Row.Folder.IndexOf(@"\Start Menu\",StringComparison.OrdinalIgnoreCase)>=0)dir="开始菜单";
            return dir+"   ·   "+Path.GetFileName(Row.Place);
        }
        if(Row.PolicyRow)return (Row.RegistrySource.Machine?"整台电脑":"当前账户")+"   ·   "+Sys.Plain(Row.RegistrySource.Value)
            +(Row.RegistrySource.Key.IndexOf(@"\Recommended",StringComparison.OrdinalIgnoreCase)>=0?"   ·   推荐":"");
        if(Row.Kind=="浏览器偏好")return Row.BrowserProduct+"   ·   "+Path.GetFileName(Path.GetDirectoryName(Row.Place))+"   ·   "+Row.Kind;
        if(Row.Kind=="浏览器扩展")return Row.Why;
        if(Row.BrowserCheck)return Row.Kind+"   ·   "+Row.Place;
        return Line;
    }}
    public string StatusColor {get{return Row.Locked||Row.PendingRemoval?"#896009":Row.Missing?"#2465AD":"#616A78";}}
    public string Subtitle {get{return Row.LinkTarget!=""?"Windows 快捷方式":Row.Kind+(Row.Brand==""?"":"   ·   "+Row.Brand);}}
    public string LocationLabel {get{return Row.PolicyRow?"注册表地址栏路径":Row.LinkTarget!=""?"快捷方式位置":Row.Op==Op.Stored?"原始位置":Row.ProgramFile!=""?"程序路径":Registry?"注册表位置":"所在位置";}}
    public string SecondLabel {get{return Row.PolicyRow?"右侧值名":Row.LinkTarget!=""?"原目标":Row.Remove!=null?(Row.Remove.Msi?"产品编号":"卸载程序"):Row.Links!=null?"快捷方式":"占用空间";}}
    public string SecondValue {get{
        if(Row.PolicyRow)return Sys.Plain(Row.RegistrySource.Value);
        if(Row.LinkTarget!="")return Row.LinkTarget;
        if(Row.Remove!=null)return Row.Remove.Msi?Row.Remove.Product:Row.Remove.Exe;
        if(Row.Links!=null&&Row.Links.Count>0)return Row.Links[0].Replace("  →  "+Location,"");
        return Row.Parts!=null?Row.Parts.Count+" 个文件   ·   "+Row.Size:"";
    }}
    public Visibility HasSecond {get{return If(SecondValue!="");}}
    public string Diagnosis {get{
        if(Row.PendingRemoval)return Row.RemovalStatus;
        if(Row.Broken)return "目标程序已不存在";
        if(Row.Remove!=null)return (Row.Unregistered?"未找到卸载登记，已找到目录内的卸载程序。":Row.Remove.Msi?"已匹配本机 Windows Installer 产品。":"已找到卸载程序，运行前会核对文件来源。")+
            (Row.Links!=null&&Row.Links.Count>0?"\r\n快捷方式　"+Row.Links[0].Replace("  →  "+Location,""):"");
        if(Row.Why!="")return Row.Why;
        return Row.Action;
    }}
    public string AdviceTitle {get{
        if(Row.MutedId!="")return "只影响软件提示";
        if(Row.PendingRemoval)return "等待卸载完成";
        if(Row.Locked)return "需要管理员权限";
        if(Row.Broken)return "仅移走快捷方式";
        if(Row.Op==Op.BrowserLink)return "保留快捷方式";
        if(Row.BrowserPage!=""&&!Row.PolicyRow)return "在浏览器中核对";
        if(Row.BrowserCheck)return Row.CanRepair?"只移除这一条网址":"核对生效来源";
        if(Row.Remove!=null)return "卸载前请确认";
        if(Row.Whole)return "整目录隔离";
        if(Row.Op==Op.Stored)return "保留恢复记录";
        if(Row.Op==Op.Files)return "先隔离，再核对";
        if(Row.Op==Op.Value||Row.Op==Op.Key)return "操作前会备份";
        return Row.Tip!=""?Row.Tip:"查看说明";
    }}
    public string AdviceBackground {get{return Row.Locked?"#FFF1DD":"#EDF3FB";}}
    public string Advice {get{
        if(Row.MutedId!="")return "此操作不会停止安全检查。软件登记或路径发生变化后，相关提示可能再次出现。";
        if(Row.PendingRemoval)return "等所有向导关闭后，点「复查卸载结果」。只核对这款软件，不会再次启动卸载。";
        if(Row.Locked&&Row.BrowserCheck)return "本项作用于整台电脑。请用同一账户运行根目录的管理员版清屿，重新检查后再修复。";
        if(Row.Locked)return "请关闭清屿，用同一管理员账户打开解压目录下的「清屿.exe」，确认 Windows 权限请求。";
        if(Row.Broken)return "保留原程序目录和个人文件。可在「隔离与恢复」中找回已隔离的快捷方式。";
        if(Row.Remove!=null)return "请先保存工作。卸载由软件自己的向导完成，无法通过隔离区撤销。";
        if(Row.Op==Op.Stored)return "恢复不会覆盖同名项目。永久删除后无法撤销。";
        if(Row.Detail!="")return Row.Detail.Length>220?Row.Detail.Substring(0,220)+"…":Row.Detail;
        if(Row.BrowserCheck)return "在浏览器内核对政策和启动设置。组织管理的设备请联系管理员。";
        if(Row.Whole)return "确认没有其他用户在用后再隔离。";
        if(Row.Op==Op.Files)return "请查看文件明细，确认整组文件都不需要后再勾选。";
        if(Row.Op==Op.Key||Row.Op==Op.Value)return "仅处理标明的登记，确认已不再使用相关软件后再勾选。";
        return "请核对名称、来源和位置。未登记的软件也可能是便携应用或其他程序的组件。";
    }}
    public Visibility Badge {get{return If(Row.LinkTarget!="");}}
    int Hue {get{
        if(Name.Contains("夸克")||Name.IndexOf("quark",StringComparison.OrdinalIgnoreCase)>=0)return 2;
        if(Name.Contains("360")||Name.Contains("安全"))return 1;
        if(Name.Contains("微信"))return 0;
        if(Name.Contains("驱动")||Name.Contains("PDF"))return 3;
        if(Registry||Row.Op==Op.Stored)return 5;
        if(Web||Row.Op==Op.Files)return 4;
        return 0;
    }}
    static readonly string[] tops={"#55B6FF","#6BD782","#8EABFF","#FF9973","#52C9D9","#91A4BF"};
    static readonly string[] bottoms={"#0C6FE4","#12A861","#6254E6","#E54837","#1497BB","#607B9F"};
    public string TopColor {get{return tops[Hue];}}
    public string BottomColor {get{return bottoms[Hue];}}
    bool Web {get{return (Row.Tags&Tag.Web)!=0;}}
    bool Service {get{return (Row.Tags&Tag.Back)!=0;}}
    bool Registry {get{return (Row.Tags&Tag.Reg)!=0;}}
    public string Symbol {get{
        if(Row.Op==Op.Stored)return "\uE81C";
        if(Name.Contains("微信"))return "\uE8F2";
        if(Name.Contains("夸克")||Name.IndexOf("quark",StringComparison.OrdinalIgnoreCase)>=0)return "\uE753";
        if(Name.Contains("驱动"))return "\uE945";
        if(Registry)return "\uE8F1";
        if(Name.Contains("浏览器"))return "\uE774";
        if(Row.Whole)return "\uE8B7";
        if(Web)return "\uE774";
        if(Service)return "\uE713";
        if(Row.Kind.EndsWith("目录"))return "\uE8B7";
        if(Row.Tags==Tag.Notes)return "\uE946";
        if(Row.Name.Contains("照片"))return "\uEB9F";
        if(Row.Name.Contains("PDF"))return "\uEA90";
        if(Row.Name.Contains("安全")||Row.Name.Contains("防护"))return "\uEA18";
        if(Row.Links!=null)return "\uE71B";
        return "\uECAA";
    }}

    public Visibility Placeholder {get{return If(icon==null);}}
    static readonly SemaphoreSlim slots=new SemaphoreSlim(2);
    bool requested;
    ImageSource icon;
    public ImageSource Icon {get{
        if(!requested && !Row.Can && Row.ProgramFile!="" && Row.ProgramFile.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)){
            requested=true;ReadIcon(Row.ProgramFile);
        }
        return icon;
    }}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint PrivateExtractIcons(string file,int first,int cx,int cy,out IntPtr icon,IntPtr id,uint count,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    // Read resources only for local, visible program files. Never resolve or activate a shortcut.
    async void ReadIcon(string file){
        try{
            await slots.WaitAsync();
            try{
                icon=await Task.Run<BitmapSource>(()=> {
                    if(!Removal.RealFile(file))return null;
                    IntPtr h=IntPtr.Zero;
                    try{
                        if(PrivateExtractIcons(file,0,64,64,out h,IntPtr.Zero,1,0)!=1||h==IntPtr.Zero)return null;
                        var source=Imaging.CreateBitmapSourceFromHIcon(h,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                        source.Freeze();return source;
                    }finally{if(h!=IntPtr.Zero)DestroyIcon(h);}
                });
            } finally {slots.Release();}
            if(icon!=null){Change("Icon");Change("Placeholder");}
        }catch(Exception){/* An unreadable icon keeps the category glyph. */}
    }
}

partial class MainWindow {
    Window Dialog(string heading,string info,string action=null,bool danger=false,string notice=null){
        var screen=SystemParameters.WorkArea;
        var d=new Window{Title="清屿",Owner=this,Icon=Icon,Width=Math.Min(screen.Width,650),Height=Math.Min(screen.Height,action==null?506:490),
            MinWidth=Math.Min(screen.Width,380),MinHeight=Math.Min(screen.Height,315),Background=Brushes.White,FontFamily=System.Windows.Documents.TextElement.GetFontFamily(root),FontSize=14,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
        var frame=new DockPanel{Background=Brushes.White};
        d.Content=frame;
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(20,15,22,15)};
        var back=new Border{Background=Paint("#F4F5F7"),BorderBrush=Paint("#E3E6E9"),BorderThickness=new Thickness(0,1,0,0),Child=footer};
        DockPanel.SetDock(back,Dock.Bottom);frame.Children.Add(back);
        var cancelButton=new Button{Style=Look("Control"),IsCancel=true,MinWidth=104,Content=action==null?"关闭":"取消",Name="Stop"};
        footer.Children.Add(cancelButton);
        if(action!=null){
            var confirm=new Button{Style=Look("Primary"),Content=action,MinWidth=116,Margin=new Thickness(10,0,0,0)};
            if(danger)confirm.Background=Paint("#B52A30");
            confirm.Click+=delegate{d.DialogResult=true;};footer.Children.Add(confirm);
        }
        d.ContentRendered+=delegate{cancelButton.Focus();};
        var title=new TextBlock{Text=heading,ToolTip=heading,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=21,FontWeight=FontWeights.SemiBold,Margin=new Thickness(24,22,24,13)};
        DockPanel.SetDock(title,Dock.Top);frame.Children.Add(title);
        if(!String.IsNullOrEmpty(notice)){
            var alert=new TextBlock{Text=notice,TextWrapping=TextWrapping.Wrap,Foreground=Paint(danger?"#A52628":"#134F7A"),Margin=new Thickness(24,0,24,11)};
            DockPanel.SetDock(alert,Dock.Top);frame.Children.Add(alert);
        }
        var content=new TextBox{IsReadOnly=true,Text=info,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=TextWrapping.Wrap,BorderThickness=new Thickness(0),
            Padding=new Thickness(0),Margin=new Thickness(22,0,16,18),Foreground=Paint("#303740"),Background=Brushes.Transparent};
        TextBlock.SetLineHeight(content,23);frame.Children.Add(content);
        return d;
    }
    void Note(string heading,string body){Dialog(heading,body).ShowDialog();}
    bool Ask(string heading,string body,string action,bool danger=false,string notice=null){return Dialog(heading,body,action,danger,notice).ShowDialog()==true;}
}
}
