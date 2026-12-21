using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Media;

internal sealed class Look
{
    public const int Flash=5, Fire=6;
    public const int Fixed=0, Spectrum=1, Custom=2;
    public readonly int FlashType;
    public bool CustomFlash { get { return Mode==Flash && FlashType==Custom; } }
    public bool ValidFlash { get { return Mode!=Flash || (CustomFlash ? Sequence.Length>=2 : FlashType==Spectrum || Base!=Colors.Black); } }
    public string Name { get { return Mode!=Flash ? Names[Mode] : FlashType==Spectrum ? "Вспышка RGB" : CustomFlash ? "Вспышка из набора" : "Вспышка"; } }
    public static readonly string[] Names={"Один цвет","Дыхание","Радуга","Перелив","Смена","Вспышка","Огонь"};
    public bool UsesPalette { get { return Mode==3 || Mode==4; } }
    public bool Dark { get { return (Mode==0 || Mode==1) && Base==Colors.Black; } }
    public int DriverLevel { get { return Dark?0:Level; } }
    public int FlashMs { get { return 50+50*Seconds; } }
    static int nextSeed=Environment.TickCount;
    readonly int seed;
    public readonly Color Base;
    public readonly Color[] Sequence;
    public readonly int Mode, Seconds, Level;
    readonly double startHue;
    public Look(Color color,int mode,int seconds,int level,IEnumerable<string> swatches,int flashType=Fixed)
    {
        Base=color; Mode=mode; Seconds=seconds; Level=level;
        FlashType=mode==Flash ? flashType : Fixed;
        double hue=0,s,v;
        PaletteMath.Split(color,ref hue,out s,out v);
        startHue=hue;
        var list=new List<Color>();
        if(mode==Fire) seed=Interlocked.Increment(ref nextSeed);
        if(UsesPalette || CustomFlash) foreach(string item in swatches) {
            Color c;
            if(PaletteMath.ParseHex(item,out c) && (!CustomFlash || (c!=Colors.Black && !list.Contains(c)))) list.Add(c);
        }
        int first=list.IndexOf(color);
        if(UsesPalette && first>0) {
            list.AddRange(list.GetRange(0,first));
            list.RemoveRange(0,first);
        }
        Sequence=list.ToArray();
    }
    public static Color Mix(Color a,Color b,double t)
    {
        return Color.FromRgb((byte)Math.Round(a.R+(b.R-a.R)*t),(byte)Math.Round(a.G+(b.G-a.G)*t),(byte)Math.Round(a.B+(b.B-a.B)*t));
    }
    public Color ChooseFlash(Random rng,Color previous)
    {
        if(FlashType==Spectrum) {
            double hue=0,sat,val;
            PaletteMath.Split(previous,ref hue,out sat,out val);
            double next=sat<.15 ? rng.NextDouble() : (hue+.12+.76*rng.NextDouble())%1;
            return PaletteMath.Hsv(next,.83+.17*rng.NextDouble(),1);
        }
        if(CustomFlash) {
            if(Sequence.Length<2) return Colors.Black;
            int avoid=Array.IndexOf(Sequence,previous);
            int choice=rng.Next(Sequence.Length-(avoid<0?0:1));
            if(avoid>=0 && choice>=avoid) ++choice;
            return Sequence[choice];
        }
        return Base;
    }
    public Color Pulse(double ageMs) { return Pulse(ageMs,Base); }
    public Color Pulse(double ageMs,Color tint)
    {
        if(ageMs<0 || ageMs>=FlashMs) return Colors.Black;
        double t=Math.Max(0,(ageMs-26)/(FlashMs-26));
        return Mix(Colors.Black,tint,(1-t)*(1-t)*(1+0.65*t));
    }
    // Interpolate random values on several different time scales to mimic irregular flame motion.
    double Point(int i,int band)
    {
        unchecked {
            uint x=(uint)(i*374761393+band*668265263+seed);
            x=(x^(x>>13))*1274126177u;
            return (x^(x>>16))/4294967295.0;
        }
    }
    double Noise(double x,int band)
    {
        int i=(int)Math.Floor(x);
        double f=x-i, a=Point(i,band);
        return a+(Point(i+1,band)-a)*f*f*(3-2*f);
    }
    Color Flame(double elapsed)
    {
        double t=elapsed*(0.32+Seconds*0.068);
        double ember=Noise(t*0.74,0), flutter=Noise(t*4.1,1), spark=Noise(t*7.7,2);
        double flare=Math.Pow(Noise(t*1.95,3),5);
        double heat=PaletteMath.Clamp(.015+.40*ember+.37*flutter+.16*spark+.29*flare);
        double red=PaletteMath.Clamp(.12+1.42*heat);
        double green=.008+.78*heat*heat;
        double blue=.19*Math.Pow(heat,6);
        return Color.FromRgb((byte)(255*red),(byte)(255*green),(byte)(255*blue));
    }
    public Color At(double time)
    {
        if(Mode==Flash) return Colors.Black;
        if(Mode==Fire) return Flame(time);
        double ticks=time/Seconds, x=ticks-Math.Floor(ticks);
        if(Mode==1) return Mix(Colors.Black,Base,0.5+0.5*Math.Cos(2*Math.PI*x));
        if(Mode==2) return PaletteMath.Hsv((startHue+x)%1,1,1);
        if(UsesPalette && Sequence.Length>0) {
            int i=(int)(Math.Floor(ticks)%Sequence.Length);
            return Mode==4 ? Sequence[i] : Mix(Sequence[i],Sequence[(i+1)%Sequence.Length],x*x*(3-2*x));
        }
        return Base;
    }
    public string Encode()
    {
        return String.Join("|",new[]{PaletteMath.Hex(Base),Mode.ToString(),Seconds.ToString(),Level.ToString(),
            String.Join(",",Array.ConvertAll(Sequence,PaletteMath.Hex))})+(Mode==Flash ? "|"+FlashType : "");
    }
    public static Look Decode(string line)
    {
        string[] fields=line.Split('|');
        int mode,sec,level;
        Color c;
        if((fields.Length!=5 && fields.Length!=6) || !PaletteMath.ParseHex(fields[0],out c) ||
           !Int32.TryParse(fields[1],out mode) || mode<0 || mode>=Names.Length ||
           !Int32.TryParse(fields[2],out sec) || sec<1 || sec>(mode==Flash?19:20) ||
           !Int32.TryParse(fields[3],out level) || level<1 || level>4) return null;
        int kind=Fixed;
        if(fields.Length==6 && (mode!=Flash || !Int32.TryParse(fields[5],out kind) || kind<Fixed || kind>Custom)) return null;
        var result=new Look(c,mode,sec,level,fields[4].Split(','),kind);
        if(!result.ValidFlash || result.Sequence.Length>512 || (result.UsesPalette && result.Sequence.Length<2)) return null;
        return result;
    }
}

// One worker serializes all hardware operations. Signalling it interrupts waits, even on a static color.
internal sealed class Lighting : IDisposable
{
    readonly object gate=new object();
    readonly AutoResetEvent signal=new AutoResetEvent(false);
    readonly AutoResetEvent hit=new AutoResetEvent(false);
    readonly WaitHandle[] events;
    readonly Random rng=new Random();
    Color newest=Colors.Black;
    readonly List<KeyValuePair<object,Color>> held=new List<KeyValuePair<object,Color>>();
    Color fallback=Colors.Black;
    bool returning;
    readonly Thread worker;
    readonly Action<Color,int,bool> start;
    readonly Action<Color> frame;
    readonly Action<Look,string,bool> notify;
    readonly int delay;
    volatile bool exit;
    Look request;
    volatile int version;
    bool restoring;
    public Lighting(Action<Look,string,bool> report,Action<Color,int,bool> init,Action<Color> draw,int wakeDelay)
    {
        notify=report; start=init; frame=draw; delay=wakeDelay;
        events=new WaitHandle[]{signal,hit};
        worker=new Thread(Run){ IsBackground=true, Name="Palitra RGB" };
        worker.Start();
    }
    public void Play(Look look,bool resume)
    {
        lock(gate) {
            if(exit) return;
            request=look; restoring=resume; version++; hit.Reset(); newest=Colors.Black;
            held.Clear(); returning=false; signal.Set();
        }
    }
    public Color Trigger() { return Change(null,true) ?? Colors.Black; }
    // Tokens are opaque objects valid only from physical press until release.
    // A held key retains its original tint even when another key covers it.
    public Color? Change(object token,bool down)
    {
        lock(gate) {
            if(exit || request==null || request.Mode!=Look.Flash) return null;
            int index=token==null ? -1 : held.FindIndex(p=>ReferenceEquals(p.Key,token));
            if(down) {
                if(index>=0) return held[held.Count-1].Value;
                Color prior=held.Count==0 ? newest : held[held.Count-1].Value;
                newest=request.ChooseFlash(rng,prior);
                if(token!=null) held.Add(new KeyValuePair<object,Color>(token,newest));
                returning=false;
            } else {
                if(index<0) return held.Count==0 ? (Color?)null : held[held.Count-1].Value;
                bool top=index==held.Count-1;
                Color released=held[index].Value;
                held.RemoveAt(index);
                if(!top) return held[held.Count-1].Value;
                newest=released;
                returning=held.Count>0;
                if(returning) fallback=held[held.Count-1].Value;
            }
            hit.Set();
            if(!down && held.Count==0) return null;
            return returning ? fallback : newest;
        }
    }
    void Run()
    {
        int seen=0;
        while(!exit) {
            if(version==seen) { signal.WaitOne(); continue; }
            Look scene; bool resume;
            lock(gate) {
                if(exit) break;
                scene=request; resume=restoring; seen=version;
                signal.Reset();
            }
            if(scene==null) continue;
            if(resume && !scene.Dark && signal.WaitOne(delay)) continue;
            int fails=0;
            bool running=false;
            int refresh=resume ? (scene.Dark ? 1 : 3) : 0;
            var clock=new Stopwatch();
            var pulse=new Stopwatch();
            Color tint=Colors.Black;
            bool solid=false,transition=false;
            Color target=Colors.Black;
            Color last=Colors.Transparent;
            while(!exit && seen==version) {
                try {
                    if(!running) {
                        Color first=scene.At(0);
                        start(first,scene.DriverLevel,resume || fails>0);
                        if(seen!=version || exit) break;
                        last=first;
                        clock.Restart(); running=true;
                        if(scene.Mode==Look.Flash) {
                            lock(gate) {
                                if(held.Count>0 && version==seen) hit.Set();
                            }
                        }
                        notify(scene,null,resume);
                    }
                    bool reactive=scene.Mode==Look.Flash;
                    int wait=(scene.Mode==0 || scene.Dark) ? Timeout.Infinite : scene.Mode==4 ? 120 : 55;
                    if(reactive) wait=pulse.IsRunning ? 25 : Timeout.Infinite;
                    if(refresh>0) {
                        int untilRefresh=(int)Math.Max(0,delay*refresh-clock.ElapsedMilliseconds);
                        wait=wait<0?untilRefresh:Math.Min(wait,untilRefresh);
                    }
                    int reason=WaitHandle.WaitAny(events,wait);
                    if(reason==0 || seen!=version || exit) break;
                    if(reactive && reason==1) {
                        lock(gate) {
                            if(seen!=version || exit) break;
                            tint=newest;
                            solid=held.Count>0;
                            transition=solid && returning;
                            target=fallback;
                        }
                        if(solid && !transition) pulse.Reset(); else pulse.Restart();
                    }
                    double t=clock.Elapsed.TotalSeconds;
                    Color next;
                    if(reactive && transition) {
                        double blend=Math.Min(1,pulse.Elapsed.TotalMilliseconds/Math.Min(150,scene.FlashMs));
                        next=Look.Mix(tint,target,blend);
                        if(blend>=1) { tint=target; transition=false; pulse.Reset(); }
                    } else if(reactive && solid) next=tint;
                    else next=reactive && pulse.IsRunning ? scene.Pulse(pulse.Elapsed.TotalMilliseconds,tint) : scene.At(t);
                    if(reactive && next==Colors.Black) pulse.Reset();
                    // Some OEM hotkey services reapply their own state several seconds after resume.
                    if(refresh>0 && clock.ElapsedMilliseconds>=delay*refresh) {
                        start(next,scene.DriverLevel,true);
                        refresh=refresh==1 ? 4 : refresh<=4 ? 9 : 0;
                    } else if(next!=last) frame(next);
                    last=next; fails=0;
                } catch(Exception e) {
                    if(exit || version!=seen) break;
                    running=false;
                    if(++fails>=4) { notify(scene,e.Message,resume); break; }
                    if(signal.WaitOne(delay*(1<<fails))) break;
                }
            }
        }
    }
    public void Dispose()
    {
        lock(gate) {
            if(exit) return;
            exit=true; version++; signal.Set();
        }
        if(worker.Join(1500)) { signal.Dispose(); hit.Dispose(); }
    }
}
