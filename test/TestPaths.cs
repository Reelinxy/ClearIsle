using System;
using System.IO;
using QingLi;

// Compiled only in the two test runners. Source archives can live in Downloads,
// Temp, or a deep checkout. A real uninstaller there must still be rejected.
static class TestPaths {
    public static readonly string Parent=LocalParent();
    static string LocalParent(){
        string path=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(String.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path))
            throw new IOException("No local application-data folder for the test sandbox.");
        return Path.GetFullPath(path).TrimEnd('\\');
    }
    public static string Create(string id){
        Guid value;
        if(!Guid.TryParseExact(id,"N",out value)||!Sys.Safe(Parent))
            throw new IOException("Unsafe test parent or ID.");
        string root=Path.Combine(Parent,"sample-"+id);
        if(Directory.Exists(root)||File.Exists(root))throw new IOException("Test folder already exists.");
        Directory.CreateDirectory(root);
        if(!Sys.Safe(root))throw new IOException("Unsafe test folder.");
        return root;
    }
    public static bool Owns(string root,string id){
        Guid value;
        return Guid.TryParseExact(id,"N",out value)&&Path.GetFullPath(root)==Path.Combine(Parent,"sample-"+id)
            &&Path.GetDirectoryName(root)==Parent&&Sys.Safe(root);
    }
}
