using EP1Kit;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
class ToolCheck
{
    private static void Check(bool pass,string name)
    {
        if (!pass) throw new Exception("FAIL " + name);
        Console.WriteLine("PASS "+name);
    }
    public static async Task Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var dir=Directory.CreateDirectory(Path.GetFullPath("toolcheck-"+Guid.NewGuid().ToString("N")[..8]));
        string root=dir.FullName;
        Check(!DevTools.Allowed(@"D:\phpstudy_pro\Extensions\php") && !DevTools.Allowed(@"C:\phpStudy2018\php"), "exclude legacy tools");
        Console.WriteLine("Test workspace "+dir.Name);
        if (!DevTools.Allowed(root)) throw new IOException("Choose a test directory outside excluded tool roots.");
        var storage=new Storage(root);
        Check(ToolInstaller.Compatible("22.22.2","^22.22.2 || ^24.15.0 || >=26.0.0"),"npm engine accepted");
        Check(!ToolInstaller.Compatible("25.2.1","^22.22.2 || ^24.15.0 || >=26.0.0"),"npm engine mismatch");
        Check(ToolInstaller.Compatible("1.8.0_442",">=8.0.0"),"Java 8 version");
        Check(ToolInstaller.Compatible("17",">=17.0.0"),"Java major only");
        DevInstall Sample(string key,string version,string file,string range="") =>
            new(DevTools.Kinds.Single(k=>k.Key==key),Path.Combine(root,file),version,"",false,false,true,range);
        var node25=Sample("node","25.2.1",@"node25\node.exe");
        var node24=Sample("node","24.22.1",@"node24\node.exe");
        var npm12=Sample("npm","12.2.3",@"npm12\npm.cmd","^22.22.2 || ^24.15.0 || >=26.0.0");
        var yarn=Sample("yarn","1.22.22",@"yarn\yarn.cmd",">=4.0.0");
        var native=Sample("pnpm","12.29.0",@"pnpm\pnpm.exe");
        List<DevInstall> sample=[node25,node24,npm12,yarn,native];
        Dictionary<string,string> choices=[];
        DevTools.Choose(npm12,sample,choices);
        Check(choices["node"]==node24.FilePath && UserEnvironment.Related(npm12,sample,[]).Contains(node24),"choose compatible Node for npm and user preview");
        DevTools.Choose(yarn,sample,choices);
        Check(choices["npm"]==npm12.FilePath,"Yarn keeps standalone npm");
        Check(UserEnvironment.Related(native,[native],[]).Count==1,"native pnpm has no Node dependency");
        try { DevTools.Choose(npm12,[npm12,node25],[]); throw new Exception("Incompatible Node accepted"); }
        catch (InvalidOperationException) { Check(true,"incompatible Node cannot be paired"); }
        async Task Fixture(string key,string[] files, bool bad=false, bool corrupt=false)
        {
            string name=Guid.NewGuid().ToString("N")+".zip";
            var release = new ToolRelease(key,"1.0.0","fixture", name,"https://go.dev/dl/"+name,"");
            var zip = ToolInstaller.Package(root,release);
            Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
            using (var archive=ZipFile.Open(zip,ZipArchiveMode.Create))
                foreach(var entry in files)
                {
                    using var writer=new StreamWriter(archive.CreateEntry(entry).Open());
                    writer.Write("Test data only");
                }
            var sha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip)));
            release=release with { Digest = corrupt ? new string('0',64) : sha };
            try
            {
                var exe=await ToolInstaller.Install(root,release,_=>{},default);
                Check(!bad && File.Exists(exe) && ToolInstaller.ReadEntry(ToolInstaller.Folder(root,release),release)==exe,key+" fixture");
                Check(await ToolInstaller.Install(root,release,_=>{},default)==exe,key+" repeated install reuses verified marker");
            }
            catch(Exception e) when (bad && (corrupt ? e is IOException && e.Message.Contains("校验") : e is InvalidDataException))
            {
                Check(!Directory.Exists(ToolInstaller.Folder(root,release)),key+" rejected "+e.Message.Split('\n')[0]);
            }
        }
        await Fixture("go",["go/../escaped.txt","go/bin/go.exe"],true);
        await Fixture("go",["go/bin/go.exe"],true,true);
        await Fixture("go",["go/bin/go.exe"]);
        await Fixture("jdk",["jdk-21/bin/javac.exe","jdk-21/bin/java.exe"]);
        await Fixture("gradle",["gradle-9/bin/gradle.bat"]);
        await Fixture("dotnet",["dotnet.exe"]);
        var testPackage=Directory.GetFiles(Path.Combine(root,"downloads","tools","jdk")).Single();
        var testHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(testPackage)));
        var release2=new ToolRelease("jdk","2.0.0","fixture",Path.GetFileName(testPackage),"https://go.dev/dl/test.zip",testHash);
        using (var stop=new CancellationTokenSource())
        {
            try
            {
                await ToolInstaller.Install(root,release2,s=>{if(s.StartsWith("正在解压"))stop.Cancel();},stop.Token);
                throw new Exception("Cancellation ignored");
            }
            catch (OperationCanceledException) { Check(!Directory.Exists(ToolInstaller.Folder(root,release2)) && File.Exists(testPackage),"cancel before extraction leaves cache intact"); }
        }
        var keys = args.Where(a=>!a.StartsWith("--")).ToHashSet();
        if (args.Contains("--online") || keys.Count>0)
        {
            using var limit = new SemaphoreSlim(3);
            int failures=0;
            var checks=DevTools.Kinds.Where(k=>args.Contains("--online") || keys.Contains(k.Key));
            await Task.WhenAll(checks.Select(async k=>
            {
                try
                {
                    await limit.WaitAsync();
                    var releases=await ToolCatalog.Releases(k.Key,default);
                    var item=releases.FirstOrDefault(x=>ToolInstaller.PhpRuntimeIssue(x)==null) ?? releases.First();
                    Console.WriteLine("PASS catalog "+k.Key+" "+releases.Count+" "+item.Version);
                    if (!keys.Contains(k.Key)) return;
                    using var cancel=new CancellationTokenSource(); cancel.Cancel();
                    try { await ToolInstaller.Download(root,item,_=>{},cancel.Token); throw new Exception("cancel ignored"); }
                    catch(OperationCanceledException){}
                    foreach (var path in args.Where(a=>a.StartsWith("--cache=")).Select(a=>a["--cache=".Length..]))
                    {
                        var src=ToolInstaller.Package(Path.GetFullPath(path),item);
                        if (!File.Exists(src)) continue;
                        var dest=ToolInstaller.Package(root,item);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        File.Copy(src,dest); break;
                    }
                    var file=await ToolInstaller.Download(root,item,_=>{},default);
                    Check(File.Exists(file) && !Directory.Exists(ToolInstaller.Folder(root,item)),"download only "+k.Key);
                    var exe=await ToolInstaller.Install(root,item,_=>{},default);
                    Check(File.Exists(exe) && ToolInstaller.ReadEntry(ToolInstaller.Folder(root,item),item)==exe,"install "+k.Key+" "+item.Version);
                    Check(DevTools.Scan([], [root]).Any(i=>i.Managed && i.FilePath==exe && i.Version==item.Version),"discovery "+k.Key);
                }
                catch(Exception e) { Interlocked.Increment(ref failures); Console.WriteLine("FAILED "+k.Key+" "+e.GetBaseException().Message); }
                finally { limit.Release(); }
            }));
            Check(failures==0,"online checks");
        }
        Check(!Directory.EnumerateFiles(root,"*.part",SearchOption.AllDirectories).Any(),"no partial downloads");
        Check(!Directory.EnumerateDirectories(root,".staging-*",SearchOption.AllDirectories).Any(),"no staged tree");
        Console.WriteLine("PASS TOOL SUITE");
    }
}

