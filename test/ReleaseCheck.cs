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
    static void CheckTimeline(Assembly a){
        // Exercise the packaged assembly against this PC, without saving a snapshot
        // or logging actual names, IDs, paths, URLs or change details.
        var type=a.GetType("QingLi.Scanner",true);var kind=a.GetType("QingLi.CaptureKind",true);
        var job=System.Threading.Tasks.Task.Run(delegate{
            var samples=new object[2];
            for(int i=0;i<2;i++){
                int calls=0;
                var scanner=Activator.CreateInstance(type,new object[]{new Action<int,string>((percent,label)=>calls++),CancellationToken.None});
                samples[i]=type.GetMethod("Capture",Flags).Invoke(scanner,new object[]{"只读验证",Enum.ToObject(kind,0),""});
                var parts=(IDictionary)Get(samples[i],"Parts");
                int groups=parts.Values.Cast<object>().Select(p=>Get(p,"Group")).Distinct().Count();
                if(calls<4||groups!=7)throw new Exception("unexpected snapshot coverage");
                int total=(int)samples[i].GetType().GetProperty("Count").GetValue(samples[i],null);
                if(total==0)throw new Exception("empty inventory");
                Console.WriteLine("SNAPSHOT OK  groups="+groups+" items="+total+" sources="+parts.Count);
            }
            var comparison=Activator.CreateInstance(a.GetType("QingLi.SnapshotDiff",true),samples);
            if((string)Get(comparison,"Error")!="")throw new Exception("unexpected comparison error");
            Console.WriteLine("DIFF OK  "+comparison.GetType().GetProperty("Summary").GetValue(comparison,null));
        });
        var sw=Stopwatch.StartNew();
        while(!job.IsCompleted&&sw.Elapsed.TotalSeconds<85){Tick();Thread.Sleep(20);}
        if(!job.IsCompleted)throw new TimeoutException("Read-only capture timed out");
        job.GetAwaiter().GetResult();
    }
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
            var finder=a.GetType("QingLi.Relations");
            int analyzed=0,links=0;
            foreach(object item in data){
                if(!(bool)finder.GetMethod("Available",Flags).Invoke(null,new object[]{item}))continue;
                var evidence=(IList)finder.GetMethod("Find",Flags).Invoke(null,new object[]{item,data});
                analyzed++;links+=evidence.Count;
            }
            if(analyzed==0||data.Cast<object>().Any(r=>(bool)Get(r,"Pick")))throw new Exception("Read-only relationship check failed");
            Console.WriteLine("RELATIONS OK  apps="+analyzed+" evidence="+links+" auto-selected=0");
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
            CheckTimeline(a);
            Console.WriteLine("RELEASE OK  items="+data.Count+"  auto-selected=0  groups=10  read-only scan and scroll ms="+elapsed.ElapsedMilliseconds);
            f.Close();app.Shutdown();
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
