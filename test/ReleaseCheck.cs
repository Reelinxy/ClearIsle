using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Reflection;
using System.Collections;
using System.Linq;

class ReleaseCheck {
    const BindingFlags Flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    static object Get(object target,string field){return target.GetType().GetField(field,Flags).GetValue(target);}
    static void Tick(){Dispatcher.CurrentDispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);}
    [STAThread]static int Main(string[] args){
        try{
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Assembly a=Assembly.LoadFile(Path.GetFullPath(args[0]));
            var kind=a.GetType("QingLi.MainWindow");
            var f=(Window)Activator.CreateInstance(kind);
            f.WindowStartupLocation=WindowStartupLocation.Manual;f.ShowInTaskbar=false;f.Left=-5000;f.Top=-5000;f.Opacity=0;
            f.Show();Tick();
            var elapsed=Stopwatch.StartNew();
            while((bool)Get(f,"busy") && elapsed.Elapsed.TotalSeconds<85){Tick();Thread.Sleep(20);}
            var data=(IList)Get(f,"data");
            if(data.Count==0||(bool)Get(f,"busy")||(bool)Get(f,"writing")||data.Cast<object>().Any(r=>(bool)Get(r,"Pick")))throw new Exception("Release scan failed");
            var list=(ListBox)Get(f,"list");
            if(list.Items.Count==0||list.ItemContainerGenerator.ContainerFromIndex(0)==null)throw new Exception("no app rendered");
            for(int j=0;j<10;j++){
                kind.GetMethod("Go",Flags).Invoke(f,new object[]{j});
                Tick();
                if(list.Items.Count!=((IList)Get(f,"shown")).Count)throw new Exception("list binding");
                if(list.Items.Count>0){
                    list.ScrollIntoView(list.Items[list.Items.Count-1]);Tick();
                    kind.GetMethod("Expand",Flags).Invoke(f,new object[]{list.Items[list.Items.Count-1]});Tick();
                    if(list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count-1)==null)throw new Exception("last item is unreachable");
                }
            }
            Console.WriteLine("RELEASE OK  items="+data.Count+"  auto-selected=0  groups=10  read-only scan and scroll ms="+elapsed.ElapsedMilliseconds);
            f.Close();app.Shutdown();
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
