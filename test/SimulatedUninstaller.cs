using System;
using System.IO;
class SimulatedUninstaller {
    [STAThread]static int Main(string[] args){
        string folder=AppDomain.CurrentDomain.BaseDirectory;
        string flag=Path.Combine(folder,"test-only-marker");
        if(!File.Exists(flag) || File.ReadAllText(flag)!="QingLi simulated application" || args.Length!=0)return 12;
        File.WriteAllText(Path.Combine(folder,"wizard-opened"),Path.GetFileName(Environment.GetCommandLineArgs()[0]));
        if(File.Exists(Path.Combine(folder,"ui-delay")))System.Threading.Thread.Sleep(1400);
        return 0;
    }
}
