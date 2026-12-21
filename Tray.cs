using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Diagnostics;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

// Physical down/up state only. No strings, key history, timestamps or event log.
internal sealed class PressEdges
{
    readonly Dictionary<IntPtr,BitArray> down=new Dictionary<IntPtr,BitArray>();
    internal static int Slot(ushort scan,ushort flags,ushort fallback)
    { return scan==0 ? 1024+fallback : scan+((flags&6)<<7); }
    internal bool Update(IntPtr device,ushort scan,ushort flags,ushort fallback)
    {
        if(scan>=0xff || fallback==0xff) return false;
        if(scan==0 && (fallback==0 || fallback>254)) return false;
        // E0/E1 distinguish, for example, main Enter from numeric Enter.
        int slot=Slot(scan,flags,fallback);
        BitArray bits;
        bool release=(flags&1)!=0;
        if(!down.TryGetValue(device,out bits)) {
            if(release) return false;
            bits=new BitArray(1280); down.Add(device,bits);
        }
        bool fresh=!release && !bits[slot];
        bits[slot]=!release;
        return fresh;
    }
    internal void Forget(IntPtr device) { down.Remove(device); }
    internal void Lift(IntPtr device,int slot)
    {
        BitArray bits;
        if(slot>=0 && slot<1280 && down.TryGetValue(device,out bits)) bits[slot]=false;
    }
    internal void Reset() { down.Clear(); }
}

// Windows may route Tab to its own task switcher. Merge its notification,
// the physical transition and raw input into one edge per press.
internal sealed class SwitchGesture
{
    public bool Watching { get; private set; }
    bool down, seen, physical, awaitingRaw;
    long lastAlt=-1000, lastTab=-1000;
    public void Begin(long now)
    {
        if(Watching) return;
        Watching=true; lastAlt=now; seen=false;
    }
    public void End() { Watching=down=physical=awaitingRaw=false; }
    public void Clear()
    {
        Watching=down=seen=physical=awaitingRaw=false;
        lastAlt=lastTab=-1000;
    }
    bool Mark(long now,bool fromRaw)
    {
        if(down) {
            if(fromRaw) awaitingRaw=false;
            return false;
        }
        down=seen=true; awaitingRaw=!fromRaw; lastTab=now;
        return true;
    }
    public bool Raw(bool release,bool fresh,long now)
    {
        if(release) { down=physical=awaitingRaw=false; return false; }
        if(down && awaitingRaw) { awaitingRaw=false; return false; }
        if(!fresh) return false;
        return Mark(now,true);
    }
    public bool Sample(bool tabHeld,long now)
    {
        if(!Watching) return false;
        if(tabHeld) {
            physical=true;
            return Mark(now,false);
        }
        if(physical || (down && now-lastTab>=60)) {
            down=physical=awaitingRaw=false;
        }
        return false;
    }
    public bool SwitchStarted(long now)
    {
        // A late switch notification for a completed raw tap is not a new tap.
        if(!Watching) {
            if(now-lastTab<200) return false;
            lastTab=now;
            return true;
        }
        if(seen) return false;
        return Mark(now,false);
    }
    public int Delay(long now)
    {
        // Give a fast Alt and Tab separate visible peaks, even with a fixed color.
        return (int)Math.Max(0,95-(now-lastAlt));
    }
}

internal sealed class Tray : IDisposable
{
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr hwnd,int flag);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
    [StructLayout(LayoutKind.Sequential)]
    struct InputDevice {
        internal ushort page, usage;
        internal uint flags;
        internal IntPtr target;
    }
    // x64 RAWINPUTHEADER followed by RAWKEYBOARD. Never translate to text.
    [StructLayout(LayoutKind.Explicit,Size=48)]
    struct Activity {
        [FieldOffset(0)] internal uint type;
        [FieldOffset(8)] internal IntPtr device;
        [FieldOffset(24)] internal ushort scan;
        [FieldOffset(26)] internal ushort flags;
        [FieldOffset(30)] internal ushort fallback;
    }
    readonly PressEdges edges=new PressEdges();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    delegate void SwitchHandler(IntPtr hook,uint eventId,IntPtr ignoredWindow,int obj,int child,uint thread,uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr lib,SwitchHandler callback,uint pid,uint tid,uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    // EVENT_SYSTEM_SWITCHSTART only. This is a shell notification, not a keyboard hook.
    const uint SwitchStart=0x14;
    readonly SwitchGesture chord=new SwitchGesture();
    readonly Stopwatch clock=Stopwatch.StartNew();
    readonly DispatcherTimer sample=new DispatcherTimer(DispatcherPriority.Input);
    readonly DispatcherTimer delayed=new DispatcherTimer(DispatcherPriority.Input);
    readonly DispatcherTimer guard=new DispatcherTimer(DispatcherPriority.Background);
    sealed class KeyHold {
        internal IntPtr Device;
        internal int Slot, Virtual, Missed;
    }
    readonly List<KeyHold> held=new List<KeyHold>();
    readonly SwitchHandler switchHandler;
    IntPtr switchEvents;
    int upTicks;
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool RegisterRawInputDevices(ref InputDevice device,uint count,uint bytes);
    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr handle,uint command,out Activity info,ref uint bytes,uint headerSize);
    Action<object,bool> pressed;
    internal bool Listen(Action<object,bool> callback)
    {
        if((pressed==null)==(callback==null)) { pressed=callback; return true; }
        guard.Stop(); held.Clear();
        sample.Stop(); delayed.Stop(); chord.Clear(); upTicks=0;
        if(switchEvents!=IntPtr.Zero) { UnhookWinEvent(switchEvents); switchEvents=IntPtr.Zero; }
        edges.Reset();
        var d=new InputDevice {page=1,usage=6,flags=callback==null?1u:0x2100u,target=callback==null?IntPtr.Zero:hwnd};
        bool ok=RegisterRawInputDevices(ref d,1,(uint)Marshal.SizeOf(typeof(InputDevice)));
        pressed=ok?callback:null;
        if(pressed!=null) {
            switchEvents=SetWinEventHook(SwitchStart,SwitchStart,IntPtr.Zero,switchHandler,0,0,0);
            if(GetAsyncKeyState(0x12)<0) WatchAlt();
        }
        return ok;
    }
    void Make(IntPtr device,int slot,int vk)
    {
        if(pressed==null || held.Exists(k=>k.Device==device && k.Slot==slot)) return;
        var item=new KeyHold {Device=device,Slot=slot,Virtual=vk};
        held.Add(item);
        guard.Start(); pressed(item,true);
    }
    void Lift(KeyHold k)
    {
        if(k==null || !held.Remove(k)) return;
        edges.Lift(k.Device,k.Slot);
        if(held.Count==0) guard.Stop();
        if(pressed!=null) pressed(k,false);
    }
    void CheckReleases(object sender,EventArgs args)
    {
        // Only check currently active buttons. Lost key-up must not leave the LEDs on.
        for(int i=held.Count-1;i>=0;i--) {
            KeyHold k=held[i];
            if(k.Virtual<=0 || k.Virtual>=255) continue;
            if(GetAsyncKeyState(k.Virtual)<0) k.Missed=0;
            else if(++k.Missed>=2) Lift(k);
        }
    }
    void TabDown()
    {
        Make(IntPtr.Zero,-1,9);
        if(GetAsyncKeyState(9)>=0) TabUp();
    }
    void TabUp() { Lift(held.Find(k=>k.Slot==-1)); }
    void WatchAlt()
    {
        chord.Begin(clock.ElapsedMilliseconds);
        upTicks=0; sample.Start();
    }
    void TabFlash()
    {
        if(pressed==null) return;
        if(delayed.IsEnabled) { delayed.Stop(); TabDown(); }
        int delay=chord.Delay(clock.ElapsedMilliseconds);
        if(delay<=0) TabDown();
        else {
            delayed.Interval=TimeSpan.FromMilliseconds(delay);
            delayed.Start();
        }
    }
    void OnSwitch(IntPtr hook,uint id,IntPtr ignoredWindow,int obj,int child,uint thread,uint time)
    {
        if(pressed==null || hook!=switchEvents || id!=SwitchStart) return;
        if(!chord.Watching && GetAsyncKeyState(0x12)<0) WatchAlt();
        if(chord.SwitchStarted(clock.ElapsedMilliseconds)) TabFlash();
    }
    void CheckAltTab(object sender,EventArgs e)
    {
        if(pressed==null || !chord.Watching) { sample.Stop(); return; }
        bool alt=GetAsyncKeyState(0x12)<0;
        bool tab=GetAsyncKeyState(0x09)<0;
        if(chord.Sample(tab,clock.ElapsedMilliseconds)) TabFlash();
        if(!tab) TabUp();
        if(alt) upTicks=0;
        else if(++upTicks>=2) {
            sample.Stop(); chord.End();
        }
    }
    void Raw(Activity info)
    {
        bool fresh=edges.Update(info.device,info.scan,info.flags,info.fallback);
        bool up=(info.flags&1)!=0;
        bool alt=info.scan==0x38 || info.fallback==0x12 || info.fallback==0xA4 || info.fallback==0xA5;
        bool tab=info.scan==0x0F || info.fallback==9;
        int slot=PressEdges.Slot(info.scan,info.flags,info.fallback);
        if(up) {
            Lift(held.Find(k=>k.Device==info.device && k.Slot==slot));
            if(tab) TabUp();
        }
        if(alt && !up && !chord.Watching) WatchAlt();
        if(tab && !up && !chord.Watching && GetAsyncKeyState(0x12)<0) WatchAlt();
        if(tab && (chord.Watching || up)) {
            if(chord.Raw(up,fresh,clock.ElapsedMilliseconds)) TabFlash();
            return;
        }
        if(fresh) Make(info.device,slot,info.fallback);
    }
    const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run", Value="Palette911S";
    static string Command { get { return "\""+Assembly.GetExecutingAssembly().Location+"\" --tray"; } }
    public static bool Auto
    {
        get { return String.Equals(Convert.ToString(Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,Value,null)),Command,StringComparison.OrdinalIgnoreCase); }
        set {
            using (var k=Registry.CurrentUser.CreateSubKey(Key)) {
                if(value) k.SetValue(Value,Command,RegistryValueKind.String);
                else k.DeleteValue(Value,false);
            }
        }
    }
    readonly Window window;
    readonly Forms.NotifyIcon icon;
    readonly System.Drawing.Icon graphic;
    readonly Action<int> power;
    readonly IntPtr hwnd;
    readonly HwndSource source;
    readonly bool registered;
    public bool Quitting;
    readonly Forms.ToolStripItem release;
    public void UpdateAvailable(string caption) { release.Text=caption+" · GitHub"; }
    public Tray(Window w,Action<int> powerChange,Action restore,Action update)
    {
        window=w; power=powerChange;
        switchHandler=OnSwitch;
        sample.Interval=TimeSpan.FromMilliseconds(12);
        sample.Tick+=CheckAltTab;
        guard.Interval=TimeSpan.FromMilliseconds(220);
        guard.Tick+=CheckReleases;
        delayed.Tick+=delegate { delayed.Stop(); if(pressed!=null) TabDown(); };
        hwnd=new WindowInteropHelper(w).Handle;
        source=HwndSource.FromHwnd(hwnd); source.AddHook(Receive);
        registered=WTSRegisterSessionNotification(hwnd,0);
        graphic=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
        icon=new Forms.NotifyIcon { Icon=graphic, Text="Палитра", ContextMenuStrip=new Forms.ContextMenuStrip() };
        icon.ContextMenuStrip.Items.Add("Открыть палитру",null,delegate { Show(); });
        icon.ContextMenuStrip.Items.Add("Восстановить подсветку",null,delegate { restore(); });
        icon.ContextMenuStrip.Items.Add("Проверить совместимость",null,delegate { Diagnose(); });
        release=icon.ContextMenuStrip.Items.Add("Проверить обновления",null,delegate { update(); });
        icon.ContextMenuStrip.Items.Add(new Forms.ToolStripSeparator());
        icon.ContextMenuStrip.Items.Add("Выйти",null,delegate { Quitting=true; window.Close(); });
        icon.MouseClick+=delegate(object sender,Forms.MouseEventArgs e) { if(e.Button==Forms.MouseButtons.Left) Show(); };
        icon.Visible=true;
    }
    bool checking;
    internal async void Diagnose()
    {
        if(checking || Quitting) return;
        checking=true;
        try {
            string info=await Task.Run((Func<string>)Keyboard911.Describe);
            if(!Quitting) Palette.ReportWindow(info,window).ShowDialog();
        } catch(Exception e) {
            if(!Quitting) MessageBox.Show(e.GetBaseException().Message,"Совместимость подсветки");
        } finally { checking=false; }
    }
    internal static int PowerEvent(int message,int detail)
    {
        if(message==0x218) {
            if(detail==4) return -1; // PBT_APMSUSPEND
            if(detail==7 || detail==18 || detail==6) return 1; // resume, automatic or critical
        }
        if(message==0x2B1 && detail==8) return 2; // WTS_SESSION_UNLOCK
        if(message==0x2B1 && detail==7) return -2; // WTS_SESSION_LOCK
        return 0;
    }
    IntPtr Receive(IntPtr handle,int message,IntPtr wp,IntPtr lp,ref bool handled)
    {
        if(message==0xFF && pressed!=null) {
            uint size=48;
            Activity info;
            uint got=GetRawInputData(lp,0x10000003,out info,ref size,24);
            if(got>=40 && got<=48 && info.type==1) Raw(info);
        }
        if(message==0xFE) {
            for(int i=held.Count-1;i>=0;i--) if(held[i].Device==lp) Lift(held[i]);
            edges.Forget(lp);
        }
        int which=PowerEvent(message,unchecked((int)wp.ToInt64()));
        if(which!=0) power(which);
        return IntPtr.Zero;
    }
    public void Show()
    {
        if(Quitting) return;
        window.Show(); window.WindowState=WindowState.Normal; window.Activate();
    }
    public void Status(string title)
    {
        string text="Палитра · "+title;
        icon.Text=text.Substring(0,Math.Min(63,text.Length));
    }
    public void Dispose()
    {
        Quitting=true;
        Listen(null);
        if(registered) WTSUnRegisterSessionNotification(hwnd);
        if(!source.IsDisposed) source.RemoveHook(Receive);
        icon.Visible=false; icon.ContextMenuStrip.Dispose(); icon.Dispose(); if(graphic!=null) graphic.Dispose();
    }
}
