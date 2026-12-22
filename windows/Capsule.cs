using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

static partial class Capsule {
 static readonly Dictionary<string,string> States = new Dictionary<string,string> {
  {"working","处理中"},{"pending","等待或有后台任务"},{"reply","本轮回复结束"},{"interrupted","已中断"},{"error","本轮异常"},{"ended","本轮已停止"},{"unknown","状态久未更新"}
 };
 static readonly Color Ink=Color.FromArgb(247,248,252), Secondary=Color.FromArgb(184,193,208),
   Edge=Color.FromArgb(69,74,86), Blue=Color.FromArgb(131,203,255),
   Purple=Color.FromArgb(189,169,255), Green=Color.FromArgb(108,224,185),
   Gold=Color.FromArgb(255,205,125), Red=Color.FromArgb(255,146,151);
 internal sealed class Signal {
  public string Name,Label,Detail,Time="",Panel;
  public Color Tone=Secondary;
  public Signal(View view,string name,string fallback) {
   Name=name;
   Label=Detail=fallback;
   Panel="面板状态未知";
   if(view==null) return;
   Panel=view.Panes[name]?"面板已打开":"面板未打开";
   Label="无事件"; Detail="暂无事件";
   long latest=0;
   string state=null;
   foreach(string[] row in view.Events) {
    if(row[1]!=name) continue;
    long stamp=long.Parse(row[4]);
    if(stamp<=latest) continue; // Snapshot order breaks same-second ties.
    latest=stamp; state=row[3];
   }
   if(state==null) return;
   DateTime local=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(latest).ToLocalTime();
   Time=local.ToString(local.Date==DateTime.Today?"今天 HH:mm":"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture);
   Detail=States[state];
   switch(state) {
    case "working": Label=Detail="运行中"; Tone=Green; break;
    case "pending": Label="待定"; Detail="等待或后台任务"; Tone=Gold; break;
    case "reply": Label="已回复"; Tone=Blue; break;
    case "interrupted": Label="中断"; Tone=Gold; break;
    case "error": Label="异常"; Tone=Red; break;
    case "ended": Label="停止"; break;
    case "unknown": Label="过期"; break;
   }
  }
  public override string ToString(){return Name+" "+Detail+" "+Time+" "+Panel;}
 }
 [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,int flags);
 [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dst,ref Point pt,ref Size size,IntPtr src,ref Point origin,int key,ref int blend,int flags);
 [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
 [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr handle);
 [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
 [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr handle);
 static GraphicsPath Round(float x,float y,float w,float h,float r) {
  var p=new GraphicsPath(); float d=r*2;
  p.AddArc(x,y,d,d,180,90); p.AddArc(x+w-d,y,d,d,270,90);
  p.AddArc(x+w-d,y+h-d,d,d,0,90); p.AddArc(x,y+h-d,d,d,90,90);
  p.CloseFigure(); return p;
 }
 static Pen Stroke(Color color,float width) {
  return new Pen(color,width){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
 }
 static void TextAt(Graphics g,string str,float x,float y,float size,Color color,bool latin=false,bool right=false) {
  using(var f=new Font(latin?"Segoe UI Semibold":"Microsoft YaHei UI",size,FontStyle.Regular,GraphicsUnit.Pixel))
  using(var b=new SolidBrush(color))
  using(var fmt=StringFormat.GenericTypographic) {
   fmt.Alignment=right?StringAlignment.Far:StringAlignment.Near;
   fmt.LineAlignment=StringAlignment.Center;
   fmt.FormatFlags|=StringFormatFlags.NoWrap;
   g.DrawString(str,f,b,new PointF(x,y),fmt);
  }
 }
 static void Mark(Graphics g,float x,float y,bool agy) {
  var save=g.Save(); g.TranslateTransform(x,y);
  if(agy) {
   using(var pen=Stroke(Purple,2.15f)) {
    g.DrawBezier(pen,-7,5,-3.25f,4,-3.65f,-6,0,-6);
    g.DrawBezier(pen,0,-6,3.65f,-6,3.25f,4,7,5);
    g.DrawBezier(pen,-4,2.4f,-2,1.1f,2,1.1f,4,2.4f);
   }
  } else {
   using(var pen=Stroke(Blue,1.65f)) {
    using(var p=Round(-8,-6.6f,16,13.2f,3.8f)) g.DrawPath(pen,p);
    g.DrawLines(pen,new[]{new PointF(-4,-2.5f),new PointF(-1,0),new PointF(-4,2.5f)});
    g.DrawLine(pen,1,2.5f,4,2.5f);
   }
  }
  g.Restore(save);
 }
 static void Chevron(Graphics g,float x,float y,int dir) {
  using(var p=Stroke(Secondary,1.45f)) g.DrawLines(p,new[]{
   new PointF(x-4,y-dir*1.75f),new PointF(x,y+dir*1.75f),new PointF(x+4,y-dir*1.75f)});
 }
 internal static void Compact(Graphics g,Signal a,Signal c,bool down) {
  Mark(g,19,20,true); TextAt(g,"AGY",32,19.6f,14,Ink,true);
  TextAt(g,a.Label,65,20,12.5f,a.Tone);
  using(var p=new Pen(Edge,.85f)) g.DrawLine(p,109,13,109,27);
  Mark(g,126,20,false); TextAt(g,"Codex",139,19.6f,14,Ink,true);
  TextAt(g,c.Label,184,20,12.5f,c.Tone);
  Chevron(g,233,20,down?1:-1);
 }
 // Align the visible ink, including digits with a wider right side bearing.
 // Only rendered on changes to the expanded view, never on idle polls.
 static void RightLabel(Graphics g,string text,int y,float size,Color color) {
  if(String.IsNullOrEmpty(text))return;
  float z;
  using(var transform=g.Transform)z=transform.Elements[0];
  int w=(int)Math.Ceiling(132*z),h=(int)Math.Ceiling(24*z);
  using(var line=new Bitmap(w,h,PixelFormat.Format32bppPArgb)) {
   using(var ctx=Graphics.FromImage(line)) {
    ctx.TextRenderingHint=g.TextRenderingHint;
    ctx.ScaleTransform(z,z);
    TextAt(ctx,text,129,12,size,color,false,true);
   }
   int right=w-1;
   for(;right>=0;right--) {
    int row=0;
    while(row<h&&line.GetPixel(right,row).A<100)row++;
    if(row<h)break;
   }
   var state=g.Save();
   g.ResetTransform();
   g.DrawImageUnscaled(line,(int)Math.Round((Pad+WidthDip-17)*z)-1-right,
                       (int)Math.Round((Pad+y-12)*z));
   g.Restore(state);
  }
 }
 static void Row(Graphics g,Signal s,int y) {
  Mark(g,23,y,s.Name=="AGY"); TextAt(g,s.Name,41,y,14,Ink,true);
  RightLabel(g,s.Detail,y,13,s.Tone);
  TextAt(g,s.Panel,41,y+18,11.5f,Secondary);
  RightLabel(g,s.Time,y+18,11.5f,Secondary);
 }
 const int WidthDip=248, Pad=8;
 internal static void Details(Graphics g,Signal a,Signal c,string connection,bool down) {
  Row(g,a,19); Row(g,c,65);
  using(var p=new Pen(Edge,.8f)) g.DrawLine(p,16,99,WidthDip-16,99);
  using(var p=Stroke(Secondary,1.3f)) {
   g.DrawArc(p,20,110,6,7,180,180);
   using(var path=Round(18,113,10,7,1.7f)) g.DrawPath(p,path);
  }
  TextAt(g,connection,36,115,12,Secondary);
  TextAt(g,"收起",WidthDip-34,115,12,Secondary,false,true);
  Chevron(g,WidthDip-20,115,down?-1:1);
 }
 static void MenuContent(Graphics g,bool pinned,int hot) {
  string[] items={pinned?"取消置顶":"置顶","重置位置","退出挂件"};
  for(int i=0;i<3;i++) {
   int y=22+i*32;
   if(i==hot) using(var p=Round(6,y-16,WidthDip-12,32,10))
    using(var b=new SolidBrush(Color.FromArgb(57,62,73))) g.FillPath(b,p);
   TextAt(g,items[i],41,y,13,Ink);
   var save=g.Save();g.TranslateTransform(23,y);
   using(var p=Stroke(Secondary,1.5f)) {
    if(i==0) {
     g.DrawLine(p,-4,-6,4,-6);g.DrawLines(p,new[]{new Point(-3,-6),new Point(-3,-1),new Point(-6,2),new Point(6,2),new Point(3,-1),new Point(3,-6)});
     g.DrawLine(p,0,2,0,7);
    } else if(i==1) {
     g.DrawArc(p,-6,-6,12,12,205,292);
     g.DrawLines(p,new[]{new Point(-6,-6),new Point(-6,-2),new Point(-2,-2)});
    } else {
     g.DrawLine(p,-4,-4,4,4);g.DrawLine(p,4,-4,-4,4);
    }
   }
   g.Restore(save);
  }
 }
 internal static Bitmap Paint(float scale,int height,Action<Graphics> content) {
  var bmp=new Bitmap((int)Math.Round((WidthDip+2*Pad)*scale),(int)Math.Round((height+2*Pad)*scale),PixelFormat.Format32bppPArgb);
  using(var g=Graphics.FromImage(bmp)) {
   g.SmoothingMode=SmoothingMode.AntiAlias;
   g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
   g.ScaleTransform(scale,scale);g.TranslateTransform(Pad,Pad);
   int radius=height==40?20:17;
   for(int i=6;i>=1;i--) using(var shadow=Round(-i,1.6f-i,WidthDip+2*i,height+2*i,radius+i))
    using(var brush=new SolidBrush(Color.FromArgb(3+(6-i)*3,6,11,20))) g.FillPath(brush,shadow);
   using(var path=Round(.45f,.45f,WidthDip-.9f,height-.9f,radius-.45f))
   using(var brush=new SolidBrush(Color.FromArgb(28,31,39)))
   using(var pen=new Pen(Color.FromArgb(77,82,94),.9f)) {g.FillPath(brush,path);g.DrawPath(pen,path);}
   content(g);
  }
  return bmp;
 }

 sealed class Widget:Form {
  const int NoActivate=0x10;
  readonly Timer refresh=new Timer{Interval=300}, dismiss=new Timer{Interval=320};
  readonly Stopwatch uptime=Stopwatch.StartNew();
  readonly Feed feed;
  readonly string config=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"source.conf");
  Signal a,c;
  string connection;
  float scale=1;
  bool open,menu,pinned=true,down,ready,pressed,dragging;
  int hot=-1,armed=-1;
  Point anchor,start,dragOrigin;
  // Anchor always denotes the visible, collapsed capsule, in physical pixels.
  int Dip(int n){return (int)Math.Round(n*scale);}
  int Body {get{return menu?108:open?132:40;}}
  Point WindowOrigin {get{return new Point(anchor.X-Dip(Pad),anchor.Y-Dip(Pad+(down?0:Body-40)));}}
  protected override bool ShowWithoutActivation {get{return true;}}
  protected override CreateParams CreateParams {
   get { var p=base.CreateParams;p.ExStyle|=0x08080080;return p; } // NOACTIVATE, LAYERED, TOOLWINDOW
  }
  public Widget() {
   AutoScaleMode=AutoScaleMode.None;
   Text="PaneBeacon"; FormBorderStyle=FormBorderStyle.None;
   ShowInTaskbar=false; MaximizeBox=MinimizeBox=false;
   StartPosition=FormStartPosition.Manual; Location=Screen.PrimaryScreen.WorkingArea.Location;
   Cursor=Cursors.Hand;
   Data(null,"读取中","正在读取 WSL");
   feed=new Feed(Data);
   refresh.Tick+=(s,e)=>Poll();
   dismiss.Tick+=(s,e)=>{dismiss.Stop();if(menu&&!Bounds.Contains(Cursor.Position)) ShowOptions(false);};
   FormClosed+=(s,e)=>{ready=false;refresh.Dispose();dismiss.Dispose();};
  }
  protected override void OnLoad(EventArgs e) {
   base.OnLoad(e); scale=GetDpiForWindow(Handle)/96f; ready=true;
   ResetPosition();Pin(true);
  }
  protected override void OnShown(EventArgs e){base.OnShown(e);Poll();refresh.Start();}
  void Pin(bool value) {
   pinned=value;
   SetWindowPos(Handle,new IntPtr(value?-1:-2),0,0,0,0,NoActivate|3);
  }
  void ResetPosition() {
   open=menu=false;
   var wa=Screen.PrimaryScreen.WorkingArea;
   anchor=new Point(wa.Right-Dip(WidthDip+16),wa.Bottom-Dip(40+12));
   Place(wa,false);
  }
  void Place(Rectangle area,bool snap) {
   int x=anchor.X,y=anchor.Y;
   int minX=area.Left+Dip(8),maxX=area.Right-Dip(WidthDip+8);
   int minY=area.Top+Dip(8),maxY=area.Bottom-Dip(48);
   if(snap) {
    int t=Dip(14);
    if(x<=minX+t)x=minX;else if(x>=maxX-t)x=maxX;
    if(y<=minY+t)y=minY;else if(y>=maxY-t)y=maxY;
   }
   anchor=new Point(Math.Max(minX,Math.Min(x,maxX)),Math.Max(minY,Math.Min(y,maxY)));
   down=anchor.Y<area.Top+Dip(100);
   Repaint();
  }
  void Repaint() {
   if(!ready)return;
   string description=menu?"右键返回，"+(pinned?"取消置顶":"置顶")+"，重置位置，退出挂件":
    a+"，"+c+"，"+connection+(open?"，单击收起":"，单击展开");
   if(AccessibleName!=description){
    AccessibleName=description;AccessibilityNotifyClients(AccessibleEvents.NameChange,-1);
   }
   using(var bitmap=Capsule.Paint(scale,Body,g=>{
    if(menu) MenuContent(g,pinned,hot);
    else if(open) Details(g,a,c,connection,down);
    else Compact(g,a,c,down);
   })) {
    IntPtr dc=CreateCompatibleDC(IntPtr.Zero);
    IntPtr hb=bitmap.GetHbitmap(Color.FromArgb(0));
    IntPtr old=SelectObject(dc,hb);
    try {
     Point pos=WindowOrigin,zero=Point.Empty; Size size=bitmap.Size;
     int blend=0x01ff0000;
     UpdateLayeredWindow(Handle,IntPtr.Zero,ref pos,ref size,dc,ref zero,0,ref blend,2);
    } finally {SelectObject(dc,old);DeleteObject(hb);DeleteDC(dc);}
   }
  }
  void Data(View view,string fallback,string status) {
   var nextA=new Signal(view,"AGY",fallback); var nextC=new Signal(view,"Codex",fallback);
   if(a!=null&&a.ToString()==nextA.ToString()&&c.ToString()==nextC.ToString()&&status==connection)return;
   a=nextA;c=nextC;connection=status;Repaint();
  }
  void Poll() {
   if(ready)feed.Tick(Source.Load(config),uptime.ElapsedMilliseconds);
  }
  protected override void WndProc(ref Message m) {
   if(m.Msg==0x21){m.Result=new IntPtr(3);return;} // MA_NOACTIVATE
   if(ready&&m.Msg==0x84){
    long v=m.LParam.ToInt64();
    Point pos=PointToClient(new Point((short)v,(short)(v>>16)));
    using(var shape=Round(Pad,Pad,WidthDip,Body,Body==40?20:17))
     if(!shape.IsVisible(pos.X/scale,pos.Y/scale)){m.Result=new IntPtr(-1);return;}
   }
   if(ready&&m.Msg==0x02E0){
    scale=(m.WParam.ToInt64()&65535)/96f;
    BeginInvoke((Action)(()=>{if(ready)Place(Screen.FromPoint(anchor).WorkingArea,false);}));
    return;
   }
   base.WndProc(ref m);
   if(ready&&(m.Msg==0x7e||m.Msg==0x1a))Place(Screen.FromPoint(anchor).WorkingArea,false);
  }
  void ShowOptions(bool value){menu=value;hot=armed=-1;dismiss.Stop();Repaint();}
  int Hit(Point p) {
   float y=p.Y/scale-Pad-6;
   return p.X<Dip(Pad)||p.X>Dip(Pad+WidthDip)||y<0||y>=96?-1:(int)(y/32);
  }
  protected override void OnMouseLeave(EventArgs e) {
   base.OnMouseLeave(e);if(menu&&!pressed){hot=-1;Repaint();dismiss.Start();}
  }
  protected override void OnMouseDown(MouseEventArgs e) {
   base.OnMouseDown(e);
   if(e.Button!=MouseButtons.Left)return;
   pressed=true;dragging=false;start=PointToScreen(e.Location);dragOrigin=anchor;
   armed=menu?Hit(e.Location):-1;Capture=true;
  }
  protected override void OnMouseCaptureChanged(EventArgs e) {
   base.OnMouseCaptureChanged(e);
   if(!Capture)pressed=false;
  }
  protected override void OnMouseMove(MouseEventArgs e) {
   base.OnMouseMove(e);
   if(menu) {
    int i=Hit(e.Location);
    if(i!=hot){hot=i;Repaint();}
    return;
   }
   if(!pressed)return;
   var p=PointToScreen(e.Location);int dx=p.X-start.X,dy=p.Y-start.Y;
   if(!dragging&&Math.Abs(dx)<Dip(4)&&Math.Abs(dy)<Dip(4))return;
   if(!dragging&&open){open=false;dragOrigin.Y=start.Y-Dip(20);}
   dragging=true;Cursor=Cursors.SizeAll;
   anchor=new Point(dragOrigin.X+dx,dragOrigin.Y+dy);
   Place(Screen.FromPoint(p).WorkingArea,true);
  }
  protected override void OnMouseUp(MouseEventArgs e) {
   base.OnMouseUp(e);
   if(e.Button==MouseButtons.Right){ShowOptions(!menu);return;}
   if(e.Button!=MouseButtons.Left||!pressed)return;
   pressed=false;Capture=false;Cursor=Cursors.Hand;
   if(dragging){dragging=false;return;}
   if(menu) {
    int item=Hit(e.Location);
    if(item==armed&&item>=0) {
     if(item==2){Close();return;}
     if(item==1){ResetPosition();return;}
     Pin(!pinned);
    }
    ShowOptions(false);return;
   }
   open=!open;Repaint();
  }
 }
 [STAThread] static int Main() {
  SetProcessDpiAwarenessContext(new IntPtr(-4));
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  bool first;
  using(var mutex=new System.Threading.Mutex(true,@"Local\PaneBeaconPreview",out first)) {
   if(first) Application.Run(new Widget());
  }
  return 0;
 }
}
