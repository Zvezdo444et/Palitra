using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.IO;
using System.Threading;
using System.Linq;

class Verify {
    static int checks;
    public static void Expect(bool ok,string tag) {
        if(!ok) throw new Exception(tag); checks++;
    }
    static void Draw(Palette app,string file,double scale=1) {
        var panel=app.Find<Grid>("Surface");
        panel.Measure(new Size(820,628));
        panel.Arrange(new Rect(0,0,820,628));
        panel.UpdateLayout();
        var render=new RenderTargetBitmap((int)(820*scale),(int)(628*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        render.Render(panel);
        var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(render));
        using(var stream=File.Create(file)) png.Save(stream);
    }
    static void Tap(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    [STAThread] public static int Main() {
        try {
            var rand=new Random(424);
            Expect(Updates.Parse("{\"tag_name\":\"v"+Updates.Current.ToString(3)+"\"}")==Updates.Current,"Current release");
            Expect(Updates.Parse("{\"tag_name\":\"1.10\"}")>Updates.Parse("{\"tag_name\":\"v1.9.9\"}"),"Numeric versions");
            Expect(Updates.Parse("{\"tag_name\":\"v0.9.5\"}")<Updates.Current,"Ignore old release");
            foreach(var bad in new[]{"{\"tag_name\":\"v3.0\",\"draft\":true}","{\"tag_name\":\"v2.0\",\"prerelease\":true}","{\"tag_name\":\"v3.1-beta\"}","{}","invalid"}) {
                bool refused=false;
                try { Updates.Parse(bad); } catch { refused=true; }
                Expect(refused,"Bad release data");
            }
            for(int i=0;i<2000;i++){
                Color c=Color.FromRgb((byte)rand.Next(256),(byte)rand.Next(256),(byte)rand.Next(256)), round;
                double h=0,s,v;
                PaletteMath.Split(c,ref h,out s,out v);
                Expect(PaletteMath.Hsv(h,s,v)==c,"Hsv");
                Expect(PaletteMath.ParseHex(PaletteMath.Hex(c),out round) && round==c,"Hex");
            }
            Expect(Keyboard911.Packet(17,222,4).SequenceEqual(new byte[]{222,17,4,0xF0}),"GRB");
            Expect(BitConverter.ToUInt32(Keyboard911.Packet(0x33,0x99,0xAA),0)==0xF0AA3399u,"WMI packed value");
            string root=@"C:\Windows\System32\DriverStore\FileRepository";
            Expect(Keyboard911.PackagePath(root,root+@"\acpibridge1.inf_amd64_46c2643f8c307edd\DCHUService.exe"),"Linked system driver");
            Expect(!Keyboard911.PackagePath(root,@"C:\Test\InsydeDCHU.dll"),"Reject untrusted path");
            foreach(var model in new[]{"G5 KF","G5 MF","G5 KF5","G5 MF5","G5 GD","G5 KC","G5 KE","G6 KF","G6 MF","G7 KF","G7 MF"})
                Expect(Keyboard911.WmiCandidate("GIGABYTE Technology Co., Ltd.",model,""),"Gigabyte "+model);
            foreach(var model in new[]{"AORUS 15","AERO 16","G6X 9KG","G5","G7 Unknown"})
                Expect(!Keyboard911.WmiCandidate("GIGABYTE",model,""),"Reject WMI "+model);
            Expect(Keyboard911.WmiCandidate("THUNDEROBOT","911S","V150RNJS-HL"),"911S");
            Expect(Keyboard911.WmiCandidate("THUNDEROBOT","911S Core XD","V150RNx1-HL"),"911S XD candidate");
            using(var f=File.OpenRead(typeof(Verify).Assembly.Location))
                Expect(!DriverSources.Verified(f),"Unverified private DLL rejected");
            Expect(Keyboard911.WmiCandidate("THUNDEROBOT","911 Plus","V175RNC-HL"),"911 Plus");
            Expect(Keyboard911.WmiCandidate("THUNDEROBOT","911 MT Pro D","V155PNP-HL"),"911 MT Pro D");
            Expect(!Keyboard911.WmiCandidate("THUNDEROBOT","911 X Wild Hunter","V155PNP-HL"),"White only");
            Expect(Keyboard911.TypeIssue(6)==null && Keyboard911.TypeIssue(1)!=null && Keyboard911.TypeIssue(0xf3)!=null && Keyboard911.TypeIssue(2)!=null,"Reject other layouts");
            string[] set={"#32F7B5","#A56BFF","#FD70C8"};
            var mint=Color.FromRgb(50,247,181);
            Expect(Look.Decode("#32F7B5|5|5|4|").FlashType==Look.Fixed,"Upgrade existing flash");
            Expect(Look.Decode("#32F7B5|5|5|4|#000000,#FFFFFF|2")==null,"No black or singleton sets");
            foreach(int kind in new int[]{Look.Spectrum,Look.Custom}) {
                var opt=new Look(Colors.Black,Look.Flash,5,4,set,kind);
                var again=Look.Decode(opt.Encode());
                Expect(again!=null && again.Encode()==opt.Encode(),"Flash save and restore");
                Color prior=Colors.Black;
                for(int tick=0;tick<500;tick++) {
                    Color chosen=again.ChooseFlash(rand,prior);
                    Expect(chosen!=prior && chosen!=Colors.Black,"No repeated flashes");
                    if(kind==Look.Custom) Expect(set.Contains(PaletteMath.Hex(chosen)),"Chosen palette only");
                    Expect(again.Pulse(10,chosen)==chosen && again.Pulse(300,chosen)==Colors.Black,"Hold color through pulse");
                    prior=chosen;
                }
            }
            for(int i=0;i<7;i++) {
                var opt=new Look(mint,i,2,4,set);
                Expect(opt.Encode()==Look.Decode(opt.Encode()).Encode(),"Save mode");
                if(i==1) Expect(opt.At(1)==Colors.Black && opt.At(2)==mint,"Breath");
                if(i==2) Expect(opt.At(0)!=opt.At(1) && opt.At(2)==opt.At(0),"Cycle");
                if(i==3 || i==4) Expect(opt.At(2)==Color.FromRgb(165,107,255) && opt.At(6)==mint,"List cycle");
                if(i==5) Expect(opt.At(0)==Colors.Black && opt.Pulse(10)==mint && opt.Pulse(80).G<mint.G && opt.Pulse(150)==Colors.Black,"Pulse shape");
                if(i==6) {
                    var series=Enumerable.Range(0,800).Select(k=>opt.At(k*.055)).ToArray();
                    Expect(series.All(x=>x.R>x.G && x.G>x.B) && series.Distinct().Count()>60,"Warm irregular flicker");
                    Expect(series.Max(x=>x.G)-series.Min(x=>x.G)>65,"Fire contrast");
                }
            }
            IntPtr device=new IntPtr(10), other=new IntPtr(20);
            var edges=new PressEdges();
            Expect(!edges.Update(device,34,1,71),"Unmatched release");
            Expect(edges.Update(device,34,0,71),"First make");
            for(int i=0;i<300;i++) Expect(!edges.Update(device,34,0,71),"Ignore auto-repeat");
            Expect(edges.Update(device,35,0,72),"Different key while held");
            Expect(!edges.Update(device,34,0,71) && !edges.Update(device,35,0,72),"Alternating repeats");
            Expect(!edges.Update(device,34,1,71) && edges.Update(device,34,0,71),"Lift and repress immediately");
            Expect(edges.Update(other,34,0,71),"Same position on different keyboard");
            Expect(edges.Update(device,28,0,13) && edges.Update(device,28,2,13),"Distinguish two Enter keys");
            Expect(!edges.Update(device,28,3,13) && !edges.Update(device,28,0,13),"Extended release independent");
            Expect(edges.Update(device,0,0,175) && !edges.Update(device,0,0,175),"Unscanned button");
            Expect(!edges.Update(device,0,1,175) && edges.Update(device,0,0,175),"Unscanned button release");
            Expect(!edges.Update(device,255,0,71),"Overrun ignored");
            edges.Forget(device);
            Expect(edges.Update(device,34,0,71) && !edges.Update(other,34,0,71),"Detach clears one device");
            edges.Reset();
            Expect(edges.Update(device,34,0,71) && edges.Update(other,34,0,71),"Unlock resets state");
            var chord=new SwitchGesture();
            chord.Begin(0);
            Expect(chord.Raw(false,true,15) && chord.Delay(15)==80,"Fast Alt+Tab gives second peak");
            Expect(!chord.SwitchStarted(20) && !chord.Sample(true,25),"Merge switch and key notifications");
            for(int i=1;i<=200;i++) {
                Expect(!chord.Sample(true,i*15+30) && !chord.Raw(false,false,i*15+31),"Held Alt+Tab never repeats");
            }
            Expect(!chord.Raw(true,false,3100) && !chord.Sample(false,3101),"Release Tab while Alt held");
            Expect(chord.Sample(true,3200) && chord.Delay(3200)==0,"Missing raw make recovered");
            Expect(!chord.Raw(false,true,3205) && !chord.Raw(true,false,3250),"Late raw make merged");
            for(int i=0;i<10;i++) {
                Expect(chord.Sample(true,3300+i*65) && !chord.Sample(false,3330+i*65),"Tab again while Alt held");
            }
            chord.End();
            Expect(!chord.Sample(true,4020) && !chord.SwitchStarted(4020),"Ignore delayed notification");
            chord.Begin(4100);
            Expect(chord.SwitchStarted(4150) && !chord.Sample(true,4155) && !chord.Raw(false,true,4160),"Switcher-only notification first");
            Expect(!chord.Sample(false,4300) && chord.Sample(true,4500),"Missing raw release recovered");
            chord.End(); chord.Begin(4700);
            Expect(chord.Raw(false,true,4730),"No stale key between chords");
            chord.Clear();
            Expect(!chord.Watching && !chord.Sample(true,4750),"No detection while inactive");
            Expect(chord.SwitchStarted(4900) && !chord.SwitchStarted(4910),"Fast switch completed before shell notification");
            edges.Reset();
            Expect(edges.Update(device,29,0,17) && edges.Update(device,15,0,9) && !edges.Update(device,15,0,9)
                && !edges.Update(device,15,1,9) && edges.Update(device,15,0,9),"Ctrl+Tab remains independent");
            Expect(Tray.PowerEvent(0x218,4)==-1 && Tray.PowerEvent(0x218,18)==1 && Tray.PowerEvent(0x218,7)==1 && Tray.PowerEvent(0x2b1,8)==2,"Wake events");
            var evt=new AutoResetEvent(false); int count=0,frames=0;
            using (var engine=new Lighting((a,b,c)=>{if(b==null) evt.Set();},
                (color,level,resume)=>{if(Interlocked.Increment(ref count)<3)throw new IOException("late");},
                color=>Interlocked.Increment(ref frames),20)) {
                engine.Play(new Look(mint,2,3,4,set),true);
                Expect(evt.WaitOne(2200),"Delayed startup");
                Thread.Sleep(260);
                Expect(count>=4 && frames>0,"Recovery + effects");
                engine.Play(null,false); Thread.Sleep(100);
                int paused=frames; Thread.Sleep(120);
                Expect(paused==frames,"Suspended");
                engine.Play(new Look(mint,0,5,3,set),true);
                Expect(evt.WaitOne(2000),"Resume");
                Thread.Sleep(150);
                Expect(paused==frames,"Idle");
            }
            Console.WriteLine("Color, profile, retry, suspend and resume checks passed.");
            foreach(int kind in new int[]{Look.Fixed,Look.Spectrum,Look.Custom}) {
                edges.Reset();
                var scene=new Look(mint,Look.Flash,5,4,set,kind);
                var rng=new Random(731);
                Color current=Colors.Black;
                int pulses=0;
                for(int i=0;i<151;i++) {
                    if(edges.Update(device,30,0,65)) { current=scene.ChooseFlash(rng,current); pulses++; }
                    if(i>=10) Expect(scene.Pulse(i*33,current)==Colors.Black,"Release envelope ends in black");
                }
                Expect(pulses==1 && current!=Colors.Black,"One pulse per hold");
                Color previous=current;
                edges.Update(device,30,1,65);
                if(edges.Update(device,30,0,65)) { current=scene.ChooseFlash(rng,current); pulses++; }
                Expect(pulses==2 && (kind==Look.Fixed ? previous==current : previous!=current),"Next press changes random color");
            }
            var ready=new AutoResetEvent(false); var lit=new AutoResetEvent(false); var dark=new AutoResetEvent(false);
            int calls=0,starts=0; bool idleBlack=false;
            using(var engine=new Lighting((a,b,c)=>ready.Set(),
                (color,level,resume)=>{idleBlack=color==Colors.Black; if(level==0)Interlocked.Increment(ref starts);},
                color=>{Interlocked.Increment(ref calls); if(color==mint)lit.Set(); if(color==Colors.Black)dark.Set();},40)) {
                engine.Play(new Look(mint,5,5,4,new string[0]),false);
                Expect(ready.WaitOne(1200) && idleBlack,"Flash initially off");
                Thread.Sleep(100); Expect(calls==0,"No polling when idle");
                engine.Trigger(); Expect(lit.WaitOne(250),"Immediate flash");
                Thread.Sleep(120); engine.Trigger(); Expect(lit.WaitOne(250),"Retrigger");
                Expect(!dark.WaitOne(130) && dark.WaitOne(400),"Fade to true black");
                int n=calls; Thread.Sleep(100); Expect(n==calls,"No extra frames");
                engine.Play(new Look(Colors.Black,0,5,4,new string[0]),true);
                Expect(ready.WaitOne(300) && starts==1,"Black on wake");
                Thread.Sleep(500); Expect(starts==4,"Late dark retries");
                engine.Trigger(); Thread.Sleep(100); Expect(calls==n,"Trigger ignored in static");
            }
            foreach(int kind in new int[]{Look.Fixed,Look.Spectrum,Look.Custom}) {
                var scene=new Look(mint,Look.Flash,1,4,set,kind);
                object first=new object(),second=new object(),third=new object();
                var writes=new System.Collections.Concurrent.ConcurrentQueue<Color>();
                using(var started=new AutoResetEvent(false))
                using(var engine=new Lighting((a,b,c)=>started.Set(),
                    (color,level,resume)=>writes.Enqueue(color),color=>writes.Enqueue(color),40)) {
                    engine.Play(scene,false);
                    Expect(started.WaitOne(1200) && writes.Last()==Colors.Black,"Initially dark");
                    Color a1=engine.Change(first,true).Value;
                    Expect(a1!=Colors.Black && SpinWait.SpinUntil(()=>writes.Last()==a1,500),"Instant hold");
                    for(int i=0;i<60;i++) Expect(engine.Change(first,true)==a1,"Stable repeat");
                    Thread.Sleep(270);
                    Expect(writes.Last()==a1 && writes.Count==2,"Stays lit without further writes");
                    Color a2=engine.Change(second,true).Value;
                    Expect((kind==Look.Fixed ? a1==a2 : a1!=a2) && SpinWait.SpinUntil(()=>writes.Last()==a2,500),"Second key priority");
                    Expect(engine.Change(first,true)==a2 && engine.Change(second,false)==a1,"Release restores prior tint");
                    Expect(SpinWait.SpinUntil(()=>writes.Last()==a1,500),"Restoration complete");
                    Thread.Sleep(170);
                    Expect(writes.Last()==a1,"Underlying key steady");
                    engine.Change(second,true);
                    Color a3=engine.Change(third,true).Value;
                    Expect(engine.Change(first,false)==a3 && engine.Change(second,false)==a3,"Out of order release");
                    Expect(SpinWait.SpinUntil(()=>writes.Last()==a3,500),"Top stays on");
                    Expect(!engine.Change(third,false).HasValue && SpinWait.SpinUntil(()=>writes.Last()==Colors.Black,700),"All released and faded");
                    engine.Change(first,true);
                    Expect(SpinWait.SpinUntil(()=>writes.Last()!=Colors.Black,500),"New hold after fade");
                    engine.Play(null,false);
                    Expect(engine.Change(second,true)==null,"Ignore while asleep");
                    engine.Play(scene,false);
                    Expect(started.WaitOne(1200) && writes.Last()==Colors.Black && engine.Change(first,false)==null,"No stale holds after wake");
                }
            }
            Console.WriteLine("Fixed, random and palette hold/release checks passed.");
            var host=new Application();
            var file=Path.GetFullPath("work/test-"+Guid.NewGuid().ToString("N")+".txt");
            var app=new Palette(file,true);
            var report=Palette.ReportWindow("Проверка · 0x06",app.Window);
            var reportPanel=(DockPanel)report.Content;
            Expect(reportPanel.Children.OfType<TextBox>().Single().IsReadOnly,"Selectable read-only report");
            Expect(reportPanel.Children.OfType<StackPanel>().Single().Children.Count==2,"Report copy and close");
            Draw(app,"work/view.png");
            var hex=app.Find<TextBox>("Hex"); var red=app.Find<TextBox>("Red");
            var apply=app.Find<Button>("Apply");
            Expect(hex.Text=="#32F7B5","initial");
            hex.Text="Z"; Expect(!apply.IsEnabled,"No bad hex"); hex.Text="#6435FE";
            Expect(red.Text=="100" && apply.IsEnabled,"HEX to red");
            red.Text="256"; Expect(!apply.IsEnabled,"Invalid RGB");
            red.Text="125"; Expect(hex.Text=="#7D35FE" && apply.IsEnabled,"Red to HEX");
            Tap(app.Find<Button>("Save"));
            Expect(app.Find<Button>("Next").IsEnabled,"Added 10th");
            Tap(app.Find<Button>("Next")); Tap(app.Find<Button>("Prev"));
            app.Find<RadioButton>("Mode3").IsChecked=true;
            app.Find<Slider>("Light").Value=3;
            app.Find<Slider>("Period").Value=7;
            Expect(app.Find<TextBlock>("Time").Text=="7 с","Timing");
            Draw(app,"work/view-effect.png");
            Expect(app.Persist(),"Store");
            var app2=new Palette(file,true);
            Expect(app2.Find<TextBox>("Hex").Text=="#7D35FE","Reload");
            Tap(app2.Find<Button>("Save"));
            Expect(!app2.Find<Button>("Next").IsEnabled,"Remove");
            Expect(app2.Window.FindName("Hide")==null && app2.Window.FindName("Device")==null && app2.Window.FindName("Dot")==null,"Removed duplicate controls");
            app2.Find<RadioButton>("Mode5").IsChecked=true;
            Expect(app2.Find<TextBlock>("Time").Text=="300 мс","Default flash");
            app2.Find<Slider>("Period").Value=20;
            Draw(app2,"work/view-flash.png",1.5);
            app2.Choose(Colors.Black);
            Expect(!app2.Find<Button>("Apply").IsEnabled,"No invisible flash");
            app2.Find<RadioButton>("Mode6").IsChecked=true;
            Expect(app2.Find<Button>("Apply").IsEnabled && app2.Find<TextBlock>("Time").Text=="10 из 20","Fire independent of base");
            Draw(app2,"work/view-fire.png",1.25);
            app2.Find<RadioButton>("Mode5").IsChecked=true;
            Expect(app2.Find<TextBlock>("Time").Text=="1000 мс","Flash setting retained");
            app2.Find<RadioButton>("Kind1").IsChecked=true;
            Expect(app2.Find<Button>("Apply").IsEnabled,"RGB ignores black");
            app2.Find<RadioButton>("Kind2").IsChecked=true;
            Expect(!app2.Find<Button>("Apply").IsEnabled && !app2.Find<Button>("Save").IsEnabled,"Empty palette guard");
            app2.Choose(mint);
            Tap(app2.Find<Button>("Save"));
            Expect(!app2.Find<Button>("Apply").IsEnabled,"One color too few");
            app2.Choose(Colors.Coral);Tap(app2.Find<Button>("Save"));
            app2.Choose(Colors.DeepPink);Tap(app2.Find<Button>("Save"));
            Expect(app2.Find<Button>("Apply").IsEnabled && app2.Find<StackPanel>("Swatches").Children.Count==3,"Custom palette");
            Draw(app2,"work/view-custom.png");
            var app3=new Palette(file,true);
            app3.Find<RadioButton>("Mode5").IsChecked=true;
            Expect(app3.Find<RadioButton>("Kind2").IsChecked==true && app3.Find<StackPanel>("Swatches").Children.Count==3,"Reload custom palette");
            app3.Find<RadioButton>("Kind0").IsChecked=true;
            Expect(app3.Find<StackPanel>("Swatches").Children.Count==9,"Preserve original palette");
            Console.WriteLine("PASS "+checks+" checks.");
            host.Shutdown(); return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
