using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Diagnostics;
using System.Threading;

internal sealed class Palette
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int flag, ref int value,int size);
    internal readonly Window Window;
    internal readonly Picker plane = new Picker(false), strip = new Picker(true);
    readonly KeyPreview preview = new KeyPreview();
    readonly StackPanel swatches;
    readonly TextBox hex, red, green, blue;
    readonly TextBlock selected, status;
    readonly Button apply, save, prev, next;
    readonly Border chip;
    readonly List<string> colors = new List<string>();
    readonly List<string> flashColors = new List<string>();
    readonly Random previewRng=new Random();
    Color previewColor=Colors.Black;
    RadioButton[] kinds;
    int savedKind;
    bool custom;
    List<string> Samples { get { return custom ? flashColors : colors; } }
    readonly List<Button> tiles = new List<Button>();
    readonly string file;
    readonly bool testMode;
    const int pageSize=9;
    int page;
    bool updating, busy, valid=true;
    double h, s, v;
    Color color;
    CheckBox wake, startup;
    Slider light, period;
    RadioButton[] modes;
    Look active, pending, draft;
    Tray tray;
    Updates updates;
    readonly bool checkUpdates;
    Lighting engine;
    readonly Stopwatch animation=Stopwatch.StartNew();
    readonly Stopwatch previewHit=new Stopwatch();
    bool previewHeld;
    readonly int[] tempos={5,5,5,5,5,5,10};
    int lastMode=-1;
    bool locked, restartOnPress;
    readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(55) };
    bool closing, defaultWake=true, suspend;
    public bool Background;
    string lastMessage;
    readonly Brush normal = PaletteMath.Rgb(168,173,186), alert = PaletteMath.Rgb(255,157,153);
    internal T Find<T>(string name) where T:class { return (T)Window.FindName(name); }
    internal Palette(string settingsFile, bool test, bool checkReleases=true)
    {
        checkUpdates=checkReleases;
        testMode=test; file=settingsFile;
        using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Palette.xaml"))
            Window=(Window)XamlReader.Load(stream);
        Window.SourceInitialized += delegate {
            int on=1;
            DwmSetWindowAttribute(new WindowInteropHelper(Window).Handle,20,ref on,4);
        };
        if (!test) {
            var area=SystemParameters.WorkArea;
            Window.MinWidth=Math.Min(Window.MinWidth,area.Width);
            Window.MinHeight=Math.Min(Window.MinHeight,area.Height);
            Window.Height=Math.Min(Window.Height,area.Height);
            Window.Width=Math.Min(Window.Width,area.Width);
        }
        Find<Grid>("FieldHost").Children.Add(plane);
        Find<Grid>("HueHost").Children.Add(strip);
        Find<Grid>("PreviewHost").Children.Add(preview);
        swatches=Find<StackPanel>("Swatches");
        hex=Find<TextBox>("Hex"); red=Find<TextBox>("Red"); green=Find<TextBox>("Green"); blue=Find<TextBox>("Blue");
        selected=Find<TextBlock>("Selected"); status=Find<TextBlock>("Status");
        status.MouseLeftButtonUp+=delegate { if(tray!=null && lastMessage!=null) tray.Diagnose(); };
        apply=Find<Button>("Apply"); save=Find<Button>("Save"); prev=Find<Button>("Prev"); next=Find<Button>("Next");
        Find<TextBlock>("VersionText").Text="v"+Updates.Current.ToString(3);
        Find<Button>("Update").Click+=delegate { if(updates!=null) updates.Manual(); };
        chip=Find<Border>("Chip");
        plane.Pick=strip.Pick=delegate(Picker p) {
            h=p.H; s=p.S; v=p.V;
            color=PaletteMath.Hsv(h,s,v);
            Refresh(null);
        };
        foreach (TextBox t in new[]{hex,red,green,blue}) {
            t.TextChanged+=Edited;
            t.GotKeyboardFocus+=delegate(object o,KeyboardFocusChangedEventArgs args) { ((TextBox)o).SelectAll(); };
            t.PreviewMouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e) {
                var input=(TextBox)o;
                if (!input.IsKeyboardFocusWithin) { e.Handled=true; input.Focus(); }
            };
            t.LostKeyboardFocus+=delegate(object o,KeyboardFocusChangedEventArgs args) {
                if(valid && !updating) { updating=true; Fields(null); updating=false; }
            };
            t.PreviewKeyDown+=delegate(object o,KeyEventArgs e) {
                var input=(TextBox)o;
                if(e.Key==Key.Escape) { Refresh(null); input.SelectAll(); e.Handled=true; }
                if(input!=hex && (e.Key==Key.Up || e.Key==Key.Down)) {
                    int old;
                    if(Int32.TryParse(input.Text,out old) && old>=0 && old<=255) {
                        int step=(Keyboard.Modifiers & ModifierKeys.Shift)!=0 ? 10 : 1;
                        input.Text=Math.Max(0,Math.Min(255,old+(e.Key==Key.Up?step:-step))).ToString();
                        input.SelectAll(); e.Handled=true;
                    }
                }
            };
        }
        apply.Click+=delegate { Send(); };
        save.Click+=delegate { Toggle(); };
        prev.Click+=delegate { page--; DrawColors(); };
        next.Click+=delegate { page++; DrawColors(); };
        Window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
            if(e.IsRepeat) return;
            if(draft!=null && draft.Mode==Look.Flash && (active==null || active.Mode!=Look.Flash)) PreviewPress(null);
            if(e.Key==Key.S && Keyboard.Modifiers==ModifierKeys.Control && valid) { Toggle(); e.Handled=true; }
        };
        wake=Find<CheckBox>("Wake"); startup=Find<CheckBox>("Startup");
        light=Find<Slider>("Light"); period=Find<Slider>("Period");
        modes=new RadioButton[Look.Names.Length];
        for(int i=0;i<modes.Length;i++) modes[i]=Find<RadioButton>("Mode"+i);
        kinds=new[]{Find<RadioButton>("Kind0"),Find<RadioButton>("Kind1"),Find<RadioButton>("Kind2")};
        Load();
        if(active!=null && active.Mode==Look.Flash) savedKind=active.FlashType;
        kinds[savedKind].IsChecked=true;
        wake.IsChecked=defaultWake;
        if(active!=null) {
            color=active.Base; modes[active.Mode].IsChecked=true;
            light.Value=active.Level; period.Value=active.Seconds; tempos[active.Mode]=active.Seconds;
        }
        foreach(var mode in modes) mode.Checked+=delegate { Refresh(null); };
        foreach(var kind in kinds) kind.Checked+=delegate { Refresh(null); };
        Find<Grid>("PreviewHost").MouseLeftButtonDown+=delegate { if(draft.Mode==Look.Flash) PreviewPress(null); };
        light.ValueChanged+=delegate { Refresh(null); };
        period.ValueChanged+=delegate { if(!updating) Refresh(null); };
        timer.Tick+=delegate { if(Window.IsVisible && draft!=null && draft.Mode!=0) Preview(); };
        if(!testMode) {
            startup.IsChecked=Tray.Auto;
            startup.Click+=delegate {
                try {
                    if(startup.IsChecked==true && !Persist()) throw new IOException("Не удалось сохранить режим.");
                    Tray.Auto=startup.IsChecked==true;
                    Message(Tray.Auto ? "При входе в Windows программа запустится в трее" : "Автозапуск выключен",false);
                } catch(Exception ex) { startup.IsChecked=Tray.Auto; Message(ex.Message,true); }
            };
            wake.Click+=delegate {
                if(Persist()) Message(wake.IsChecked==true ? "После сна вернётся применённый режим" : "Восстановление выключено",false);
                else Message("Не удалось сохранить настройку",true);
            };
            Window.Loaded+=delegate { if(engine==null) Start(); };
            Window.StateChanged+=delegate { if(Window.WindowState==WindowState.Minimized && tray!=null) Window.Hide(); };
            Window.IsVisibleChanged+=delegate { AnimateIfVisible(); };
            Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
                if(tray!=null && !tray.Quitting && !closing) { e.Cancel=true; Window.Hide(); return; }
                closing=true; timer.Stop();
                if(updates!=null) updates.Stop();
                if(engine!=null) engine.Dispose();
                if(tray!=null) tray.Dispose();
            };
            Window.Closed+=delegate { Persist(); };
        }
        DrawColors();
        Choose(color);
    }

    void Load()
    {
        PaletteMath.ParseHex("#32F7B5",out color);
        try {
            if(File.Exists(file) && new FileInfo(file).Length<65536) {
                string[] lines=File.ReadAllLines(file);
                Color saved;
                if(lines.Length>0 && PaletteMath.ParseHex(lines[0],out saved)) {
                    color=saved;
                    for(int i=1;i<lines.Length;i++) {
                        if(lines[i]=="wake=0") defaultWake=false;
                        if(lines[i].StartsWith("look=")) active=Look.Decode(lines[i].Substring(5));
                        if(lines[i]=="kind=1") savedKind=1;
                        if(lines[i]=="kind=2") savedKind=2;
                        if(lines[i].StartsWith("flash=")) {
                            foreach(string code in lines[i].Substring(6).Split(',')) {
                                Color tone;
                                if(flashColors.Count<512 && PaletteMath.ParseHex(code,out tone) && tone!=Colors.Black &&
                                    !flashColors.Contains(PaletteMath.Hex(tone))) flashColors.Add(PaletteMath.Hex(tone));
                            }
                        }
                        Color item;
                        if(colors.Count<512 && PaletteMath.ParseHex(lines[i],out item) && !colors.Contains(PaletteMath.Hex(item)))
                            colors.Add(PaletteMath.Hex(item));
                    }
                    return;
                }
            }
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
        colors.AddRange(new[] {"#FF435F","#FF962F","#FFE181","#32F7B5","#28D7FF","#4977FF","#A56BFF","#FD70C8","#FFFFFF"});
    }
    internal bool Persist()
    {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            var values=new List<string>(colors);
            values.Insert(0,PaletteMath.Hex(color));
            values.Add(wake.IsChecked==true ? "wake=1":"wake=0");
            values.Add("kind="+savedKind);
            values.Add("flash="+String.Join(",",flashColors));
            if(active!=null) values.Add("look="+active.Encode());
            File.WriteAllLines(tmp,values);
            if(File.Exists(file)) File.Replace(tmp,file,null);
            else File.Move(tmp,file);
            return true;
        } catch(Exception) { return false; }
    }
    void DrawColors()
    {
        swatches.Children.Clear();
        tiles.Clear();
        var samples=Samples;
        Find<TextBlock>("PaletteTitle").Text=custom ? "Набор" : "Палитра";
        page=Math.Max(0,Math.Min(page,(samples.Count-1)/pageSize));
        prev.Visibility=next.Visibility=samples.Count>pageSize ? Visibility.Visible : Visibility.Hidden;
        prev.IsEnabled=page>0;
        next.IsEnabled=(page+1)*pageSize<samples.Count;
        for(int i=page*pageSize;i<Math.Min(samples.Count,(page+1)*pageSize);i++) {
            string value=samples[i];
            Color c;
            if (!PaletteMath.ParseHex(value,out c)) continue;
            var tile=new Button { Width=39, Height=39, Margin=new Thickness(3.5,0,3.5,0), ToolTip=value,
                Background=Brushes.Transparent, BorderThickness=new Thickness(1.5), Tag=value,
                Content=new Border { Width=30, Height=30, CornerRadius=new CornerRadius(6),
                    Background=PaletteMath.Ink(c), BorderBrush=new SolidColorBrush(Color.FromArgb(48,255,255,255)),
                    BorderThickness=new Thickness(1) } };
            System.Windows.Automation.AutomationProperties.SetName(tile,"Выбрать "+value);
            tile.Click+=delegate { Choose(c); };
            swatches.Children.Add(tile); tiles.Add(tile);
        }
        if (samples.Count==0)
            swatches.Children.Add(new TextBlock { Text=custom?"Выберите оттенок и добавьте его в набор":"Сохраните первый оттенок", Foreground=normal, VerticalAlignment=VerticalAlignment.Center });
        MarkSelection();
    }
    void MarkSelection()
    {
        string value=PaletteMath.Hex(color);
        foreach (var tile in tiles)
            tile.BorderBrush=(string)tile.Tag==value ? Brushes.White : Brushes.Transparent;
        bool saved=Samples.Contains(value);
        save.Content=custom ? (saved ? "−  Убрать из набора" : "＋  Добавить в набор") : saved ? "−  Убрать из палитры" : "＋  Сохранить цвет";
        save.ToolTip=save.Content+" (Ctrl+S)";
    }
    void Toggle()
    {
        if(!valid || !save.IsEnabled) return;
        string value=PaletteMath.Hex(color);
        var samples=Samples;
        bool removed=samples.Remove(value);
        if(!removed) {
            if(samples.Count>=512) { Message("Нет места. Удалите один из цветов.",true); return; }
            samples.Insert(0,value); page=0;
        }
        DrawColors(); Refresh(null);
        if(!Persist()) Message("Нет доступа к файлу палитры. Изменения действуют до выхода.",true);
        else if(custom) Message(samples.Count<2?"Для вспышек добавьте хотя бы два цвета":"В наборе "+samples.Count+" · Нажмите «Применить»",false);
        else Message(removed ? "Цвет убран из палитры" : "Цвет сохранён в палитре",false);
    }
    static bool Channel(string text,out byte result)
    {
        return Byte.TryParse(text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out result);
    }
    void Edited(object sender, TextChangedEventArgs args)
    {
        if(updating) return;
        Color c;
        if(sender==hex) {
            if(!PaletteMath.ParseHex(hex.Text,out c)) { Invalid("Введите 6 знаков HEX, например #32F7B5"); return; }
        } else {
            byte r,g,b;
            if(!Channel(red.Text,out r) || !Channel(green.Text,out g) || !Channel(blue.Text,out b)) {
                Invalid("Для каждого канала нужно число от 0 до 255"); return;
            }
            c=Color.FromRgb(r,g,b);
        }
        color=c;
        PaletteMath.Split(color,ref h,out s,out v);
        Refresh((TextBox)sender);
    }
    void Invalid(string text)
    {
        valid=false; Buttons(); Message(text,true);
    }
    void Buttons()
    {
        apply.IsEnabled=valid && !busy && (draft==null ||
            ((!draft.UsesPalette || colors.Count>1) && draft.ValidFlash));
        save.IsEnabled=valid && !busy && (!custom || color!=Colors.Black);
    }
    internal void Choose(Color c)
    {
        color=c;
        PaletteMath.Split(c,ref h,out s,out v);
        Refresh(null);
    }
    void Fields(TextBox origin)
    {
        if(origin!=hex) hex.Text=PaletteMath.Hex(color);
        if(origin!=red) red.Text=color.R.ToString();
        if(origin!=green) green.Text=color.G.ToString();
        if(origin!=blue) blue.Text=color.B.ToString();
    }
    void SetFlashLayout(bool expanded)
    {
        Find<Grid>("FlashBar").Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
        Find<RowDefinition>("HeaderRow").Height=new GridLength(expanded?64:74);
        Find<RowDefinition>("ColorsRow").Height=new GridLength(expanded?72:84);
        Find<RowDefinition>("ModesRow").Height=new GridLength(expanded?96:50);
        Find<RowDefinition>("SlidersRow").Height=new GridLength(expanded?42:50);
        Find<RowDefinition>("PrefsRow").Height=new GridLength(expanded?42:48);
        Find<RowDefinition>("FinalRow").Height=new GridLength(expanded?70:80);
        Find<Grid>("PreviewHost").Cursor=expanded?Cursors.Hand:Cursors.Arrow;
        Find<Grid>("PreviewHost").ToolTip=expanded?"Щёлкните для примера вспышки":"Предпросмотр цвета на клавиатуре";
    }
    void Refresh(TextBox origin)
    {
        valid=true;
        updating=true;
        Fields(origin);
        updating=false;
        int mode=Math.Max(0,Array.FindIndex(modes,m=>m.IsChecked==true));
        savedKind=Math.Max(0,Array.FindIndex(kinds,k=>k.IsChecked==true));
        bool useCustom=mode==Look.Flash && savedKind==Look.Custom;
        if(useCustom!=custom) { custom=useCustom; page=0; DrawColors(); }
        if(mode!=lastMode) {
            SetFlashLayout(mode==Look.Flash);
            updating=true;
            period.Maximum=mode==Look.Flash?19:20;
            period.Value=tempos[mode];
            updating=false;
            lastMode=mode;
        }
        tempos[mode]=(int)period.Value;
        selected.Text=mode==Look.Fire ? "Огонь" : PaletteMath.Hex(color);
        chip.Background=PaletteMath.Ink(mode==Look.Fire ? Color.FromRgb(255,97,8) : color);
        draft=new Look(color,mode,(int)period.Value,(int)light.Value,Samples,savedKind);
        if(mode==Look.Flash) {
            previewColor=draft.ChooseFlash(previewRng,previewColor);
            if(savedKind!=Look.Fixed) {
                selected.Text=custom?"Мои цвета · "+flashColors.Count:"Случайный RGB";
                chip.Background=PaletteMath.Ink(previewColor);
            }
        }
        period.IsEnabled=mode!=0;
        Find<TextBlock>("Power").Text=draft.Level+" из 4";
        string label=mode==Look.Flash?"Затухание":mode==Look.Fire?"Скорость":draft.UsesPalette?"Переход":"Период";
        Find<TextBlock>("Time").Text=mode==0 ? "—" : mode==Look.Flash?draft.FlashMs+" мс" : mode==Look.Fire ? draft.Seconds+" из 20" : draft.Seconds+" с";
        Find<TextBlock>("TimeLabel").Text=label;
        System.Windows.Automation.AutomationProperties.SetName(period,label);
        period.ToolTip=mode==Look.Flash?"Время затухания после отпускания последней клавиши":mode==Look.Fire?"От тихих углей до быстрого пламени":"Длительность в секундах";
        animation.Restart();
        previewHeld=false;
        if(mode==Look.Flash) previewHit.Restart(); else previewHit.Reset();
        Preview();
        AnimateIfVisible();
        foreach(Picker p in new[]{plane,strip}) {
            p.H=h; p.S=s; p.V=v; p.InvalidateVisual();
        }
        MarkSelection(); Buttons();
        if (!busy) {
            if(lastMessage!=null) Message(lastMessage,true);
            else if(draft.UsesPalette && colors.Count<2) Message("Добавьте в палитру хотя бы два цвета",true);
            else if(custom && !draft.ValidFlash) Message("Добавьте в набор хотя бы два разных цвета ярче чёрного",true);
            else if(!draft.ValidFlash) Message("Для вспышки выберите цвет ярче чёрного",true);
            else if(active!=null && draft.Encode()==active.Encode()) Message("Активный режим · "+draft.Name,false);
            else if(draft.UsesPalette) Message("Используются все цвета палитры ("+colors.Count+")",false);
            else if(mode==Look.Flash) Message("Нажмите клавишу для предпросмотра вспышки",false);
            else if(mode==Look.Fire) Message("Пламя меняет цвет от тлеющих углей до золотистых искр",false);
            else if(draft.Dark) Message("Чёрный цвет погасит подсветку",false);
            else Message("Нажмите «Применить», чтобы изменить подсветку",false);
        }
    }
    void Message(string text,bool error)
    {
        bool link=error && lastMessage!=null;
        status.Text=text;
        status.ToolTip=link ? text+"\nНажмите, чтобы открыть отчёт о совместимости" : text;
        status.Cursor=link?Cursors.Hand:Cursors.Arrow;
        status.TextDecorations=link?TextDecorations.Underline:null;
        status.Foreground=error ? alert : normal;
    }
    internal static Window ReportWindow(string report,Window parent)
    {
        var dialog=new Window { Title="Совместимость подсветки",FontFamily=new FontFamily("Segoe UI"),
            FontSize=14,Width=Math.Min(670,SystemParameters.WorkArea.Width),MinWidth=405,
            Height=Math.Min(505,SystemParameters.WorkArea.Height),MinHeight=265,
            Background=PaletteMath.Rgb(20,21,25),Foreground=Brushes.White,
            WindowStartupLocation=WindowStartupLocation.CenterScreen };
        if(parent!=null && parent.IsVisible) {
            dialog.Owner=parent;
            dialog.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        }
        dialog.SourceInitialized+=delegate {
            int on=1; DwmSetWindowAttribute(new WindowInteropHelper(dialog).Handle,20,ref on,4);
        };
        var body=new DockPanel { Margin=new Thickness(22) };
        var title=new TextBlock { Text="Отчёт о совместимости",FontSize=21,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,15) };
        DockPanel.SetDock(title,Dock.Top); body.Children.Add(title);
        var footer=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0) };
        var copy=new Button { Content="Скопировать отчёт",Width=180,Height=39,Background=PaletteMath.Rgb(151,242,216),Foreground=PaletteMath.Rgb(18,29,26),BorderThickness=new Thickness(0) };
        var close=new Button { Content="Закрыть",Width=104,Height=39,Margin=new Thickness(10,0,0,0),IsCancel=true };
        if(parent!=null) copy.Style=close.Style=(Style)parent.FindResource(typeof(Button));
        footer.Children.Add(copy); footer.Children.Add(close);
        DockPanel.SetDock(footer,Dock.Bottom); body.Children.Add(footer);
        var data=new TextBox { Text=report,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Background=PaletteMath.Rgb(33,35,41),BorderThickness=new Thickness(0),Foreground=PaletteMath.Rgb(238,240,246),
            FontSize=14,FontFamily=new FontFamily("Consolas"),Padding=new Thickness(13) };
        body.Children.Add(data); dialog.Content=body;
        copy.Click+=delegate {
            try { Clipboard.SetText(report); copy.Content="Скопировано"; }
            catch(ExternalException) { data.Focus(); data.SelectAll(); copy.Content="Нажмите Ctrl+C"; }
        };
        return dialog;
    }
    void PreviewPress(Color? live,bool hold=false)
    {
        previewHeld=hold;
        previewColor=live ?? draft.ChooseFlash(previewRng,previewColor);
        if(draft.FlashType!=Look.Fixed) chip.Background=PaletteMath.Ink(previewColor);
        if(hold) previewHit.Reset(); else previewHit.Restart();
        Preview();
        AnimateIfVisible();
    }
    internal void KeyChange(object key,bool down)
    {
        if(closing || suspend || locked || engine==null) return;
        if(restartOnPress) {
            if(!down || active==null || active.Mode!=Look.Flash) return;
            restartOnPress=false;
            engine.Play(active,false);
        }
        Color? tone=engine.Change(key,down);
        if(draft.Mode!=Look.Flash) return;
        if(active!=null && (active==draft || active.Encode()==draft.Encode())) {
            if(tone.HasValue) PreviewPress(tone,true);
            else if(previewHeld) PreviewPress(previewColor);
        } else if(Window.IsVisible && down) PreviewPress(null);
    }
    bool InputFor(Look scene)
    {
        if(tray==null) return true;
        bool enable=scene!=null && scene.Mode==Look.Flash && !suspend && !locked;
        if(!enable) previewHeld=false;
        if(tray.Listen(enable ? (Action<object,bool>)KeyChange : null)) return true;
        if(!enable) return true;
        Message("Windows не передаёт нажатия. Повторите попытку.",true);
        return false;
    }
    void AnimateIfVisible()
    {
        if(!testMode && !closing && !suspend && !locked && Window.IsVisible && draft!=null && draft.Mode!=0 &&
           (draft.Mode!=Look.Flash || previewHit.IsRunning)) timer.Start();
        else timer.Stop();
    }
    void Preview()
    {
        Color c=draft.At(animation.Elapsed.TotalSeconds);
        if(draft.Mode==Look.Flash && previewHeld) c=previewColor;
        if(draft.Mode==Look.Flash && previewHit.IsRunning) {
            c=draft.Pulse(previewHit.Elapsed.TotalMilliseconds,previewColor);
            if(previewHit.ElapsedMilliseconds>=draft.FlashMs) { previewHit.Reset(); timer.Stop(); }
        }
        if(draft.Mode==Look.Fire) chip.Background=PaletteMath.Ink(c);
        preview.Tint=Look.Mix(Colors.Black,c,draft.Level/4.0);
        preview.InvalidateVisual();
    }
    public void Show()
    {
        if(tray!=null) tray.Show();
        else { Window.Show(); Window.Activate(); }
    }
    public void Quit() { closing=true; }
    void Start()
    {
        tray=new Tray(Window,Power,delegate { if(active==null) Show(); else Restore(true); },
            delegate { Show(); if(updates!=null) updates.Manual(); });
        if(checkUpdates) updates=new Updates(Find<Button>("Update"),Find<TextBlock>("UpdateLabel"),Path.GetDirectoryName(file),tray.UpdateAvailable);
        engine=new Lighting(Report,
            (c,l,w)=>Keyboard911.Begin(c.R,c.G,c.B,l,w),
            c=>Keyboard911.Frame(c.R,c.G,c.B),950);
        if(Background && active!=null) Window.Hide();
        Window.Opacity=1;
        if(active!=null) Restore(Background);
        else Detect();
    }
    internal void Power(int reason)
    {
        if(reason==-1) suspend=true;
        if(reason==-2) locked=true;
        if(reason==1 || reason==2) suspend=false;
        if(reason==2) locked=false;
        AnimateIfVisible();
        if(reason<0) {
            InputFor(null);
            bool flash=active!=null && active.Mode==Look.Flash;
            if(reason==-2 && !flash && (wake.IsChecked!=true || (active!=null && active.Dark))) return;
            if(engine!=null) engine.Play(null,false);
            pending=null; busy=false; Buttons();
        } else if(active!=null) {
            if(wake.IsChecked==true && (!locked || active.Dark)) Restore(true);
            else if(!locked && active.Mode==Look.Flash) {
                restartOnPress=true;
                InputFor(active);
            }
        }
    }
    void Restore(bool delayed)
    {
        if(active==null || engine==null || closing) return;
        if(!InputFor(active)) return;
        restartOnPress=false;
        pending=active;
        engine.Play(active,delayed);
        if(valid) Message("Восстановление подсветки…",false);
    }
    async void Detect()
    {
        busy=true; Buttons();
        try {
            await Task.Run((Action)Keyboard911.Check);
        } catch(Exception ex) {
            lastMessage=ex.Message; if(valid) Message(lastMessage,true);
        } finally { busy=false; Buttons(); }
    }
    void Send()
    {
        if(!valid || busy || engine==null || suspend || locked || !apply.IsEnabled || !InputFor(draft)) return;
        restartOnPress=false;
        busy=true; Buttons(); Message("Отправка настроек…",false);
        pending=draft; engine.Play(pending,false);
    }
    void Report(Look change, string error, bool restored)
    {
        Window.Dispatcher.BeginInvoke(new Action(delegate {
            if(closing || suspend || (pending!=null ? pending!=change : active!=change)) return;
            busy=false; pending=null; Buttons();
            lastMessage=error;
            if(error!=null) {
                InputFor(null);
                tray.Status("Нет связи");
                if(valid) Message(error,true);
                return;
            }
            bool saveNew=active!=change;
            active=change;
            tray.Status(active.Name+(active.Mode==Look.Fire || active.FlashType!=Look.Fixed?"":" · "+PaletteMath.Hex(active.Base)));
            if(valid) Message((restored?"Восстановлено · ":"Применено · ")+active.Name,false);
            if(saveNew && !Persist() && valid) Message("Применено. Не удалось сохранить настройки на диске.",true);
        }));
    }
}

internal static class Program
{
    [STAThread]
    internal static int Main(string[] args)
    {
        try {
            if(Array.IndexOf(args,"--diagnose")>=0) {
                Palette.ReportWindow(Keyboard911.Describe(),null).ShowDialog();
                return 0;
            }
            bool isFirst;
            bool background=Array.IndexOf(args,"--tray")>=0;
            using(var single=new Mutex(true,@"Local\Palette911S-One",out isFirst))
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Palette911S-Show")) {
                if(!isFirst) { if(!background) show.Set(); return 0; }
                var app=new Application();
                string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Palette911S","colors.txt");
                var palette=new Palette(file,false) { Background=background };
                if(background) palette.Window.Opacity=0;
                app.SessionEnding+=delegate { palette.Quit(); };
                var reg=ThreadPool.RegisterWaitForSingleObject(show,delegate(object state,bool timeout) {
                    if(!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(palette.Show));
                },null,-1,false);
                int result=app.Run(palette.Window);
                reg.Unregister(null);
                return result;
            }
        } catch(Exception e) {
            MessageBox.Show(e.GetBaseException().Message,"Палитра",MessageBoxButton.OK,MessageBoxImage.Error);
            return 1;
        }
    }
}
