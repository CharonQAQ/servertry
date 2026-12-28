using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
class LayoutCheck {
 static void Check(bool ok, string msg){if(!ok) throw new Exception(msg);}
 [STAThread] static int Main(){
 try{
 AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
 var f=new OptionsForm(60,true,true,true,false,System.Drawing.SystemIcons.Application);
 var root=(Grid)f.View.Content;
 var layout=(SettingsLayout)typeof(OptionsForm).GetField("layout",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);
 f.Display("自动计时已暂停 · 托盘可恢复",false,false,false);
 var sc=f.Find<ScrollViewer>("PageScroll");
 Check(SettingsLayout.KeepVisible(-1800,861,0,1920)==0 && SettingsLayout.KeepVisible(3100,861,0,3200)==2339 &&
  SettingsLayout.KeepVisible(10,550,-1920,0)==-550,"reposition bounds");
 f.ShowPage(false);
 f.Find<Expander>("UuOptions").IsExpanded=true;
 for(int i=0;i<24;i++){
   bool server=i%2==1;
   f.Find<StackPanel>("RoutePanel").Visibility=server?Visibility.Visible:Visibility.Collapsed;
   f.Find<StackPanel>("PhysicalPanel").Visibility=!server?Visibility.Visible:Visibility.Collapsed;
   f.Find<TextBlock>("Routes").Text="当前输出  ·  内屏  3200 × 2000\n独立虚拟屏  ·  已待命，未参与桌面输出\n接管分辨率  ·  3200 × 2000";
   f.Find<TextBlock>("RouteState").Text="普通模式 · 仅内屏输出";
   f.Find<TextBlock>("Reason").Text="当前布局已验证，可以接管。";
   f.Find<Button>("DisableRoute").Visibility=Visibility.Visible;
   f.Find<TextBlock>("RouteLabel").Text=server?"已验证 · 可手动接管":"全屏纯黑 · 保持当前显示布局";
   f.Find<TextBlock>("Hint").Text=server?"Ctrl + Alt + Shift + F10 退出接管":"按 Esc 或双击左键恢复画面";
   f.Find<Button>("StartRoute").IsEnabled=f.Find<Button>("Reconnect").IsEnabled=true;
   f.Find<TextBlock>("Reason").Text="正式接管不限时。按 Ctrl + Alt + Shift + F10 恢复显示。";
   f.Find<Expander>("Maintenance").IsExpanded=i>=12;
   int set=i/2%6;
   double w=new double[]{1828,1097,426,340,290,1920}[set],h=new double[]{1095,569,470,530,410,1040}[set];
   layout.Arrange(w,h);
   Check(f.View.Width==Math.Min(w-16,470) && f.View.MaxHeight==h-16,"window size");
   double width=f.View.Width-8,height=f.View.MaxHeight-36;
   var size=new Size(width,height);
   sc.ScrollToTop();root.InvalidateMeasure();root.Measure(size);root.Arrange(new Rect(new Size(width,Math.Min(height,root.DesiredSize.Height))));root.UpdateLayout();root.Measure(size);root.Arrange(new Rect(new Size(width,Math.Min(height,root.DesiredSize.Height))));root.UpdateLayout();
   var save=f.Find<Button>("Save");var cancel=f.Find<Button>("Cancel");var a=save.TranslatePoint(new Point(),root);
   Check(a.X>=0 && a.X+save.ActualWidth*save.TransformToAncestor(root).TransformBounds(new Rect(0,0,1,1)).Width<=width+1 && a.Y>=0 && save.TransformToAncestor(root).TransformBounds(new Rect(save.RenderSize)).Bottom<=height+2 && cancel.TranslatePoint(new Point(),root).X>=0,"footer "+i+" "+a);
   Check(sc.ViewportHeight>0 && (set!=1 || sc.ScrollableHeight>0),"scrolling");
   foreach(string item in server?new[]{"Trial","Reconnect","StartRoute","Scan","ServerAuto","ServerMore"}:new[]{"UseWatch","UseControl","Minutes","SecMore","Login","Automatic","ControlBlack"}){
      var el=f.Find<FrameworkElement>(item);
      var rect=el.TransformToAncestor(root).TransformBounds(new Rect(el.RenderSize));
      Check(rect.X>=0 && rect.Right<=width+1 && rect.Width>10,"clipped "+item+" "+rect+" "+width);
   }
   if(server){
      var n=f.Find<TextBlock>("Notice");var msg=new System.Windows.Documents.TextRange(n.ContentStart,n.ContentEnd).Text; if(i==1)Console.WriteLine("Notice: "+msg); Check(msg.Contains("不关闭") && msg.Contains("先在本机"),"notice");
      Check(f.Find<Button>("StartRoute").TransformToAncestor(root).TransformBounds(new Rect(f.Find<Button>("StartRoute").RenderSize)).Right<=width,"start visible");
   }
   if(i<12){
     if(i==1)Console.WriteLine("footer "+a+" root "+root.ActualHeight+" desired "+root.DesiredSize.Height);var img=new RenderTargetBitmap((int)width,(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
     img.Render(root);
     var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));
     using(var stream=File.Create("bin/layout-"+i+".png"))png.Save(stream);
   }
 }
 Console.WriteLine("PASS 24 simulated layouts and reflows, footer bounds, horizontal control bounds, negative monitor coordinates");
 return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}
 }
}
