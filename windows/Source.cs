using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

static partial class Capsule {
 internal sealed class Source {
  public readonly string Distribution, User;
  private Source(string distro,string user) { Distribution=distro; User=user; }
  public static Source Config(string value) {
   if(value==null||value.Length>256)return null;
   var match=Regex.Match(value,@"\Adistribution=([a-zA-Z0-9][a-zA-Z0-9._-]{0,62})\r?\nuser=([a-z_][a-z0-9_-]{0,31})\r?\n?\z");
   if(!match.Success || match.Groups[2].Value=="root" || value.EndsWith("\r"))return null;
   return new Source(match.Groups[1].Value,match.Groups[2].Value);
  }
  public static Source Load(string path) {
   try {
    var file=new FileInfo(path);
    if(!file.Exists||file.Length>256||(file.Attributes&FileAttributes.ReparsePoint)!=0)return null;
    return Config(File.ReadAllText(path,new UTF8Encoding(false,true)));
   } catch(IOException){return null;}
     catch(UnauthorizedAccessException){return null;}
     catch(ArgumentException){return null;}
  }
  public bool Same(Source other) {
   return other!=null && Distribution==other.Distribution && User==other.User;
  }
  // The only variable arguments are single, validated ASCII tokens.
  // Resolve the selected UID's home in the guest, never through a login shell.
  const string Bootstrap=
   "import os,pwd,sys,runpy,pathlib; "+
   "u=pwd.getpwuid(os.getuid()); "+
   "u.pw_uid!=0 and u.pw_name==sys.argv[1] and os.geteuid()==u.pw_uid or sys.exit(2); "+
   "h=pathlib.Path(u.pw_dir); "+
   "h.is_absolute() and h.resolve()==h and h.stat().st_uid==u.pw_uid or sys.exit(2); "+
   "p=h/'.local/lib/pane-beacon/status.py'; "+
   "p.resolve()==p and p.stat().st_uid==u.pw_uid or sys.exit(2); "+
   "os.environ.clear(); os.environ.update(HOME=str(h),PATH='/usr/bin:/bin',LANG='C.UTF-8'); "+
   "sys.argv=[str(p),'snapshot']; runpy.run_path(str(p),run_name='__main__')";
  internal string Arguments {
   get { return "--distribution "+Distribution+" --user "+User+
    " --cd / --exec /usr/bin/python3 -I -B -c \""+Bootstrap+"\" "+User; }
  }
 }

 internal sealed class View {
  internal readonly Dictionary<string,bool> Panes=new Dictionary<string,bool>();
  internal readonly List<string[]> Events=new List<string[]>();
 }
 internal static View Parse(string wire) {
  if(wire==null||wire.Length>2048)throw new FormatException();
  string[] rows=wire.Replace("\r\n","\n").TrimEnd('\n').Split('\n');
  if(rows.Length<3||rows.Length>11||rows[0]!="PANEBEACON1")throw new FormatException();
  var result=new View();
  for(int i=1;i<rows.Length;i++) {
   var parts=rows[i].Split('\t');
   if(parts.Length<2||(parts[1]!="Codex"&&parts[1]!="AGY"))throw new FormatException();
   if(i<=2) {
    if(parts.Length!=3||parts[0]!="panel"||(parts[2]!="0"&&parts[2]!="1")||
       result.Panes.ContainsKey(parts[1]))throw new FormatException();
    result.Panes.Add(parts[1],parts[2]=="1");
   } else {
    if(parts.Length!=5||parts[0]!="event"||!Regex.IsMatch(parts[2],@"\A[0-9a-f]{8}\z")||
       !States.ContainsKey(parts[3])||!Regex.IsMatch(parts[4],@"\A[0-9]{10}\z"))throw new FormatException();
    long stamp=long.Parse(parts[4]);
    if(stamp<1600000000L||stamp>=4102444800L)throw new FormatException();
    result.Events.Add(parts);
   }
  }
  return result;
 }

 internal const int BudgetMs=3200, SlowMs=1500;
 static async Task<string> Limited(StreamReader reader,int maximum) {
  var buffer=new char[maximum+1];
  int have=0;
  while(have<buffer.Length) {
   int count=await reader.ReadAsync(buffer,have,buffer.Length-have).ConfigureAwait(false);
   if(count==0)return new string(buffer,0,have);
   have+=count;
  }
  throw new FormatException();
 }
 static string Invoke(string args,int limit,Stopwatch clock) {
  var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"wsl.exe"),args);
  info.UseShellExecute=false;
  info.CreateNoWindow=true;
  info.RedirectStandardInput=info.RedirectStandardOutput=info.RedirectStandardError=true;
  info.StandardOutputEncoding=new UTF8Encoding(false,true);
  info.EnvironmentVariables["WSL_UTF8"]="1";
  using(var child=Process.Start(info))
  using(var stdout=child.StandardOutput)
  using(var stderr=child.StandardError) {
   child.StandardInput.Close();
   var output=Limited(stdout,limit);
   var errors=Limited(stderr,8192);
   try {
    if(!child.WaitForExit(Math.Max(0,BudgetMs-(int)clock.ElapsedMilliseconds))||
       !Task.WaitAll(new Task[]{output,errors},Math.Max(0,BudgetMs-(int)clock.ElapsedMilliseconds)))
     throw new TimeoutException();
    if(child.ExitCode!=0)throw new IOException();
    return output.Result;
   } finally {
    if(!child.HasExited)try{child.Kill();}catch(InvalidOperationException){}
   }
  }
 }
 internal static View Query(Source source,Func<string,int,Stopwatch,string> invoke) {
  var clock=Stopwatch.StartNew();
  string list=invoke("--list --running --quiet",16384,clock);
  foreach(string line in list.Split('\n')) {
   if(line.Trim('\r','\uFEFF')==source.Distribution)
    return Parse(invoke(source.Arguments,2048,clock));
  }
  return null;
 }

 // Only the UI thread advances this state machine. A detached query cannot
 // publish; its task is only observed to release resources.
 internal sealed class Feed {
  Source current;
  Task<View> pending;
  long start,next;
  bool slow,initialized;
  readonly Func<Source,Task<View>> begin;
  readonly Action<View,string,string> show;
  internal Feed(Action<View,string,string> publish,Func<Source,Task<View>> launch=null) {
   show=publish;
   begin=launch??(s=>Task.Run(()=>Query(s,Invoke)));
  }
  static async void Discard(Task<View> t) {
   if(t==null)return;
   try {await t;}catch(Exception){}
  }
  internal void Tick(Source selected,long ms) {
   if(!initialized || (current==null?selected!=null:!current.Same(selected))) {
    initialized=true;
    Discard(pending); pending=null; current=selected; next=ms;
    if(current==null)show(null,"未配置","请检查 source.conf");
    else show(null,"读取中","正在读取 WSL");
   }
   if(current==null)return;
   if(pending!=null) {
    if(ms-start>=BudgetMs) {
     Discard(pending); pending=null;
     show(null,"未知","WSL 只读 · 超时重试");
    } else if(pending.IsCompleted) {
     var done=pending; pending=null;
     View result;
     try {result=done.GetAwaiter().GetResult();}
     catch(Exception){show(null,"未知","WSL 只读 · 读取失败");return;}
     show(result,"离线",result==null?"WSL 未运行":"WSL 只读");
    } else if(!slow && ms-start>=SlowMs) {
     slow=true;
     show(null,"更新中","WSL 只读 · 更新较慢");
    }
   }
   if(pending==null && ms>=next) {
    start=ms; next=ms+6000; slow=false;
    try {pending=begin(current);}
    catch(Exception){show(null,"未知","WSL 只读 · 读取失败");}
   }
  }
 }
}
