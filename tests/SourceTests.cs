using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Source = Capsule.Source;
using View = Capsule.View;

static class SourceTests {
 const string Empty="PANEBEACON1\npanel\tAGY\t1\npanel\tCodex\t1\n";
 const string Active=Empty+"event\tAGY\t01234567\tworking\t1760000000\n";
 const string Reply=Empty+"event\tCodex\t89abcdef\treply\t1760000001\n";
 static void Check(bool condition,string message) {
  if(!condition)throw new Exception(message);
 }

 // Run a separate copy of this test binary, never the real WSL client.
 static int Fake(string[] args) {
  if(String.Join(" ",args)=="--list --running --quiet") {
   Console.WriteLine("Test-One\nTest.Two");return 0;
  }
  if(args.Length!=13||args[0]!="--distribution"||args[2]!="--user"||
     args[4]!="--cd"||args[5]!="/"||args[6]!="--exec"||args[7]!="/usr/bin/python3"||
     args[8]!="-I"||args[9]!="-B"||args[10]!="-c"||args[3]!=args[12]||
     !args[11].Contains("getpwuid")||!args[11].Contains("'snapshot'")||
     !args[11].Contains(".local/lib/pane-beacon/status.py"))return 2;
  if(args[1]=="Test-One"&&args[3]=="sample_a")Console.Write(Active);
  else if(args[1]=="Test.Two"&&args[3]=="sample-b")Console.Write(Reply);
  else return 3;
  return 0;
 }

 static string Transport(string args,int limit,Stopwatch clock) {
  var start=new ProcessStartInfo(typeof(SourceTests).Assembly.Location,args);
  start.UseShellExecute=false;
  start.RedirectStandardOutput=true;
  start.CreateNoWindow=true;
  using(var child=Process.Start(start)) {
   string data=child.StandardOutput.ReadToEnd();
   Check(child.WaitForExit(3000),"stub blocked");
   if(child.ExitCode!=0)throw new IOException("rejected");
   return data;
  }
 }
 static void RejectWire(string wire) {
  try {Capsule.Parse(wire);} catch(FormatException){return;}
  throw new Exception("malformed data accepted");
 }

 static int Main(string[] args) {
  if(args.Length!=0)return Fake(args);
  var a=Source.Config("distribution=Test-One\nuser=sample_a\n");
  var b=Source.Config("distribution=Test.Two\r\nuser=sample-b\r\n");
  var missing=Source.Config("distribution=Absent\nuser=sample_a");
  Check(a!=null&&b!=null&&missing!=null,"valid source");
  foreach(var bad in new[]{"","-x","a b","a\"b","a/other","a&b","a;b","$x","a\nb","a\\b","a\0b","*","a\tb"}) {
   Check(Source.Config("distribution="+bad+"\nuser=sample_a")==null,"invalid distro");
   Check(Source.Config("distribution=Test-One\nuser="+bad)==null,"invalid user");
  }
  foreach(var bad in new[]{"user=root","user=sample_a\nuser=sample_b","user=a\ncommand=other","user=a\n\n"})
   Check(Source.Config("distribution=Test-One\n"+bad)==null,"invalid record");
  Check(Source.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"missing-test.conf"))==null,"no default");
  var va=Capsule.Query(a,Transport);
  var vb=Capsule.Query(b,Transport);
  Check(Capsule.Query(missing,Transport)==null,"offline");
  bool denied=false;
  try {Capsule.Query(Source.Config("distribution=Test-One\nuser=sample-b"),Transport);}
  catch(IOException){denied=true;}
  Check(denied,"no alternate user");
  RejectWire("unrelated");
  RejectWire(Active+"unexpected\n");
  RejectWire(Active.Replace("working","success"));
  RejectWire(Empty.Replace("Codex","AGY"));
  Check(new Capsule.Signal(va,"Codex","").Label=="无事件","panel is not an event");
  Check(new Capsule.Signal(vb,"Codex","").Detail=="本轮回复结束","reply semantics");
  Console.WriteLine("PASS config, command tokenization, fake source, strict wire protocol");

  string label="";
  var job=new TaskCompletionSource<View>();
  int calls=0;
  var feed=new Capsule.Feed((v,f,s)=>label=v==null?f:
    new Capsule.Signal(v,"AGY",f).Label+"/"+new Capsule.Signal(v,"Codex",f).Label,
    src=>{calls++;return job.Task;});
  feed.Tick(null,0);
  Check(calls==0,"invalid configuration started a read");
  feed.Tick(a,1);job.SetResult(va);feed.Tick(a,2);
  Check(label=="运行中/无事件","first result");
  var late=job=new TaskCompletionSource<View>();
  feed.Tick(a,6001);
  job=new TaskCompletionSource<View>();
  feed.Tick(b,6100);
  Check(label=="读取中","source switch clears old data");
  late.SetResult(va);feed.Tick(b,6200);
  Check(label=="读取中","old reply leaked");
  job.SetResult(vb);feed.Tick(b,6300);
  Check(label=="无事件/已回复","second result");
  job=new TaskCompletionSource<View>();feed.Tick(a,6600);
  job.SetResult(va);feed.Tick(a,6700);
  job=new TaskCompletionSource<View>();feed.Tick(a,12600);
  feed.Tick(a,14101);Check(label=="更新中","old running persisted");
  feed.Tick(a,15900);Check(label=="未知","deadline");
  job.SetResult(va);feed.Tick(a,16000);Check(label=="未知","late completion");
  job=new TaskCompletionSource<View>();feed.Tick(a,18600);
  job.SetResult(null);feed.Tick(a,18700);Check(label=="离线","offline leaked");
  job=new TaskCompletionSource<View>();feed.Tick(a,24600);
  job.SetResult(va);feed.Tick(a,24700);Check(label=="运行中/无事件","recovery");
  job=new TaskCompletionSource<View>();feed.Tick(a,30600);
  job.SetException(new IOException());feed.Tick(a,30700);
  Check(label=="未知","failed read leaked");
  feed.Tick(null,30900);Check(label=="未配置","invalid source retained data");
  Console.WriteLine("PASS switch in flight, late reply, timeout, offline, recovery, failed read");
  return 0;
 }
}
