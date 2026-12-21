using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;

internal static class PaletteMath
{
    public static double Clamp(double x) { return Math.Min(1, Math.Max(0, x)); }
    static byte Byte(double level) { return (byte)Math.Round(Clamp(level)*255); }
    public static Color Hsv(double h, double s, double v)
    {
        double x = h * 6;
        int i = (int)Math.Floor(x);
        double f = x - i;
        byte a = Byte(v), b = Byte(v * (1-s)), c = Byte(v * (1-s*f)), d = Byte(v * (1-s*(1-f)));
        switch (i % 6) {
            case 0: return Color.FromRgb(a,d,b);
            case 1: return Color.FromRgb(c,a,b);
            case 2: return Color.FromRgb(b,a,d);
            case 3: return Color.FromRgb(b,c,a);
            case 4: return Color.FromRgb(d,b,a);
            default: return Color.FromRgb(a,b,c);
        }
    }
    public static void Split(Color color, ref double h, out double s, out double v)
    {
        double r = color.R, g = color.G, b = color.B;
        double max = Math.Max(Math.Max(r,g),b), range = max - Math.Min(Math.Min(r,g),b);
        v = max / 255;
        s = max == 0 ? 0 : range / max;
        if (range == 0) return; // keep the hue when crossing white or black
        h = (max == r ? (g-b)/range : max == g ? 2+(b-r)/range : 4+(r-g)/range)/6;
        if (h < 0) h++;
    }
    public static string Hex(Color color) { return String.Format("#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B); }
    public static bool ParseHex(string s, out Color value)
    {
        value = Colors.Black;
        s = (s ?? "").Trim();
        if (s.StartsWith("#")) s = s.Substring(1);
        int rgb;
        if (s.Length != 6 || !Int32.TryParse(s,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out rgb)) return false;
        value = Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
        return true;
    }
    public static SolidColorBrush Ink(Color c) { return new SolidColorBrush(c); }
    public static SolidColorBrush Rgb(int r, int g, int b) { return Ink(Color.FromRgb((byte)r,(byte)g,(byte)b)); }
}

internal class Picker : FrameworkElement
{
    readonly bool strip;
    public double H, S, V;
    public Action<Picker> Pick;
    public Picker(bool strip)
    {
        this.strip=strip;
        Focusable=true; Cursor=Cursors.Cross;
        System.Windows.Automation.AutomationProperties.SetName(this,strip ? "Тон" : "Насыщенность и яркость");
        ToolTip=strip ? "Цветовой тон  ·  ← →" : "Насыщенность и яркость  ·  ← ↑ ↓ →";
    }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 25 || h < 10) return;
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,w,h));
        Point marker;
        if (strip) {
            var band = new LinearGradientBrush { StartPoint=new Point(0,.5), EndPoint=new Point(1,.5) };
            for (int i=0;i<7;i++) band.GradientStops.Add(new GradientStop(PaletteMath.Hsv(i/6.0,1,1),i/6.0));
            dc.DrawRoundedRectangle(band,null,new Rect(0,(h-18)/2,w,18),9,9);
            marker = new Point(9+(w-18)*H,h/2);
        } else {
            var rect=new Rect(0,0,w,h);
            dc.DrawRoundedRectangle(new LinearGradientBrush(Colors.White, PaletteMath.Hsv(H,1,1),0),null,rect,11,11);
            dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromArgb(0,0,0,0),Colors.Black,90),null,rect,11,11);
            marker=new Point(S*w,(1-V)*h);
        }
        double r=strip?10:8;
        dc.DrawEllipse(null,new Pen(new SolidColorBrush(Color.FromArgb(130,0,0,0)),5),marker,r,r);
        dc.DrawEllipse(PaletteMath.Ink(PaletteMath.Hsv(H,strip?1:S,strip?1:V)),new Pen(Brushes.White,2.7),marker,r,r);
        if (IsKeyboardFocused && !IsMouseCaptured)
            dc.DrawRoundedRectangle(null,new Pen(PaletteMath.Rgb(141,157,167),1),new Rect(-4,-4,w+8,h+8),13,13);
    }
    void SetPoint(Point p)
    {
        if (strip) H=PaletteMath.Clamp((p.X-9)/(ActualWidth-18));
        else { S=PaletteMath.Clamp(p.X/ActualWidth); V=1-PaletteMath.Clamp(p.Y/ActualHeight); }
        Pick(this);
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus(); CaptureMouse(); SetPoint(e.GetPosition(this)); e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) SetPoint(e.GetPosition(this)); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if(IsMouseCaptured) { SetPoint(e.GetPosition(this)); ReleaseMouseCapture(); e.Handled=true; }
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        int x = e.Key == Key.Right ? 1 : e.Key == Key.Left ? -1 : 0;
        int y = e.Key == Key.Up ? 1 : e.Key == Key.Down ? -1 : 0;
        if (x==0 && y==0) return;
        double step = (Keyboard.Modifiers & ModifierKeys.Shift)!=0 ? 10 : 1;
        if (strip) H=PaletteMath.Clamp(H+(x+y)*step/360);
        else { S=PaletteMath.Clamp(S+x*step/255); V=PaletteMath.Clamp(V+y*step/255); }
        Pick(this); e.Handled=true;
    }
}

internal sealed class KeyPreview : FrameworkElement
{
    public Color Tint;
    static readonly string[] rows = {
        "esc F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12 ins del",
        "~ 1 2 3 4 5 6 7 8 9 0 - = ⌫:2",
        "tab:1.55 Q W E R T Y U I O P [ ] \\:1.45",
        "caps:1.8 A S D F G H J K L ; ' ↵:2.2",
        "shift:2.3 Z X C V B N M , . / ↑ shift:1.7",
        "ctrl:1.35 fn ⊞ alt:1.15 _:5.15 alt:1.15 ctrl:1.2 ← ↓ →"
    };
    static readonly string[] pad = { "pr sc pa end", "num / × –", "7 8 9 +", "4 5 6 _", "1 2 3 ↵", "0:2 . _" };
    static readonly Typeface type = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly System.Collections.Generic.Dictionary<string,Geometry> labels =
        new System.Collections.Generic.Dictionary<string,Geometry>();
    static Geometry Label(string key)
    {
        Geometry glyph;
        if (!labels.TryGetValue(key,out glyph)) {
            var text=new FormattedText(key,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,type,
                key.Length>1 ? 7.6 : 9.5,Brushes.White,1.0);
            glyph = text.BuildGeometry(new Point(-text.Width/2,-text.Height/2));
            glyph.Freeze(); labels.Add(key,glyph);
        }
        return glyph;
    }
    protected override void OnRender(DrawingContext dc)
    {
        double scale=Math.Min(ActualWidth/390,ActualHeight/149);
        if (scale<=0) return;
        dc.PushTransform(new TranslateTransform((ActualWidth-390*scale)/2,(ActualHeight-149*scale)/2));
        dc.PushTransform(new ScaleTransform(scale,scale));
        var glow=new RadialGradientBrush(Color.FromArgb(55,Tint.R,Tint.G,Tint.B),Color.FromArgb(0,Tint.R,Tint.G,Tint.B));
        dc.DrawRectangle(glow,null,new Rect(0,0,390,149));
        var stroke=new Pen(PaletteMath.Rgb(32+(int)(Tint.R*.56),32+(int)(Tint.G*.56),36+(int)(Tint.B*.56)),.9);
        var surface=PaletteMath.Rgb(22+Tint.R/28,23+Tint.G/28,28+Tint.B/28);
        var light=PaletteMath.Rgb(45+(int)(Tint.R*.82),45+(int)(Tint.G*.82),45+(int)(Tint.B*.82));
        for (int row=0; row<6; row++) {
            for(int num=0;num<2;num++) {
                double x=num==0 ? 14 : 303;
                double unit=num==0?18.95:18.9;
                foreach(string part in (num==0?rows[row]:pad[row]).Split(' ')) {
                    string[] p=part.Split(':');
                    string key=p[0];
                    double size=p.Length==1?1:Double.Parse(p[1],CultureInfo.InvariantCulture);
                    if(num==0 || key!="_") {
                        double height=num==1 && (key=="+" || key=="↵") ? 37 : (row==0?12:17);
                        var box=new Rect(x, row==0 ? 18 : 34+20*(row-1),unit*size-2.7,height);
                        dc.DrawRoundedRectangle(surface,stroke,box,2.6,2.6);
                        if(key!="_") {
                            dc.PushTransform(new TranslateTransform(box.X+box.Width/2,box.Y+box.Height/2));
                            dc.DrawGeometry(light,null,Label(key));
                            dc.Pop();
                        } else {
                            dc.DrawRoundedRectangle(light,null,new Rect(x+box.Width/2-12,box.Y+11,24,1),.5,.5);
                        }
                    }
                    x+=unit*size;
                }
            }
        }
        dc.Pop(); dc.Pop();
    }
}
