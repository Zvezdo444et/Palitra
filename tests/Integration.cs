using System;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.IO;
class Integration {
    static int result=1;
    const System.Reflection.BindingFlags Hidden=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
    static object Field(object obj,string name) { return obj.GetType().GetField(name,Hidden).GetValue(obj); }
    static void Raw(Palette p,ushort scan,ushort vk,bool down) {
        var tray=Field(p,"tray");
        var method=typeof(Tray).GetMethod("Raw",Hidden);
        var type=method.GetParameters()[0].ParameterType;
        var info=Activator.CreateInstance(type);
        type.GetField("scan",Hidden).SetValue(info,scan);
        type.GetField("fallback",Hidden).SetValue(info,vk);
        type.GetField("flags",Hidden).SetValue(info,(ushort)(down?0:1));
        method.Invoke(tray,new[]{info});
    }
    static void Check(bool good,string message) {
        if(!good) throw new Exception(message);
        Console.WriteLine("Passed "+message);
    }
    [STAThread] public static int Main() {
        try {
            var probe=typeof(Keyboard911).GetMethod("Probe",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
            Check((bool)probe.Invoke(null,new object[]{DriverSources.Portable}),"signed app-local DLL connected");
            Check(Keyboard911.Describe().Contains("Рядом с EXE"),"app-local DLL really used");
            string path=Path.GetFullPath("work/test-integration-"+Guid.NewGuid().ToString("N")+".txt");
            var app=new Application();
            var p=new Palette(path,false,false);
            p.Window.Opacity=0;
            p.Window.ShowInTaskbar=false;
            p.Window.ShowActivated=false;
            p.Window.ContentRendered+=async delegate {
                if(result!=1) return;
                result=2;
                try {
                    var apply=p.Find<Button>("Apply");
                    var status=p.Find<TextBlock>("Status");
                    for(int i=0;i<30 && !apply.IsEnabled;i++) await Task.Delay(100);
                    Check(apply.IsEnabled && p.Window.FindName("Device")==null,"ready, header clean");
                    Check(Keyboard911.Describe().Contains("0x06"),"driver diagnosis");
                    p.Find<RadioButton>("Mode5").IsChecked=true;
                    p.Find<RadioButton>("Kind1").IsChecked=true;
                    apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    for(int i=0;i<30 && !apply.IsEnabled;i++) await Task.Delay(100);
                    Check(status.Text.StartsWith("Применено"),"Apply button");
                    Check(File.Exists(path) && File.ReadAllText(path).Contains("look=#32F7B5|5|5|4||1"),"RGB flash saved");
                    object a=new object(),b=new object();
                    p.KeyChange(a,true); await Task.Delay(700); p.KeyChange(a,true); await Task.Delay(150);
                    p.KeyChange(b,true); await Task.Delay(370); p.KeyChange(b,false); await Task.Delay(490);
                    p.KeyChange(a,false); await Task.Delay(550);
                    Check(status.Text.Contains("RGB"),"RGB flash activated");
                    Raw(p,17,87,true);
                    var w=Field(p,"previewColor");
                    for(int i=0;i<60;i++) Raw(p,17,87,true);
                    Check((bool)Field(p,"previewHeld") && w.Equals(Field(p,"previewColor")),"W stays solid despite repeats");
                    Raw(p,32,68,true);
                    Check(!w.Equals(Field(p,"previewColor")),"D covers W");
                    Raw(p,32,68,false);
                    Check((bool)Field(p,"previewHeld") && w.Equals(Field(p,"previewColor")),"W restored after D is released");
                    Raw(p,17,87,false);
                    Check(!(bool)Field(p,"previewHeld"),"last release begins fade");
                    await Task.Delay(420);
                    foreach(var pair in new[]{new ushort[]{42,16},new ushort[]{29,17},new ushort[]{57,32},new ushort[]{72,38},new ushort[]{28,13},new ushort[]{2,49}}) {
                        Raw(p,pair[0],pair[1],true);
                        Check((bool)Field(p,"previewHeld"),"hold scan "+pair[0]);
                        Raw(p,pair[0],pair[1],false);
                    }
                    await Task.Delay(470);
                    p.Find<RadioButton>("Kind2").IsChecked=true;
                    p.Find<Button>("Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    p.Choose(System.Windows.Media.Colors.Coral);
                    p.Find<Button>("Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(apply.IsEnabled,"custom two colors ready");
                    apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Task.Delay(450);
                    Check(status.Text.Contains("Вспышка из набора"),"custom keyboard input registered");
                    p.Window.Close();
                    Check(!p.Window.IsVisible,"minimize to tray");
                    p.KeyChange(a,true); await Task.Delay(640); p.KeyChange(a,false); await Task.Delay(600);
                    p.Power(-2); p.Power(-1);
                    await Task.Delay(250);
                    p.Power(1);
                    await Task.Delay(200);
                    p.Power(2);
                    await Task.Delay(1800);
                    Check(status.Text.StartsWith("Восстановлено"),"simulated resume + real driver");
                    p.KeyChange(b,true); await Task.Delay(170); p.KeyChange(b,false); await Task.Delay(580);
                    Check(Keyboard911.Describe().Contains("Рядом с EXE"),"app-local route maintained after resume");
                    p.Show();
                    Check(p.Window.IsVisible,"show from tray");
                    Check(File.ReadAllText(path).Contains("flash=#FF7F50,#32F7B5"),"custom pool maintained");
                    result=0;
                } catch(Exception e) { Console.WriteLine(e);result=3; }
                finally { p.Quit(); p.Window.Close(); }
            };
            app.Run(p.Window);
            return result;
        } catch(Exception e) { Console.WriteLine(e);return 1; }
    }
}
