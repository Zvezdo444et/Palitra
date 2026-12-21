using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

[assembly: AssemblyTitle("Палитра")]
[assembly: AssemblyProduct("Palitra")]
[assembly: AssemblyVersion("1.0.1.0")]
[assembly: AssemblyFileVersion("1.0.1.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal sealed class Updates
{
    const string Api="https://api.github.com/repos/Zvezdo444et/Palitra/releases/latest";
    const string Releases="https://github.com/Zvezdo444et/Palitra/releases/latest";
    internal static readonly Version Current=typeof(Updates).Assembly.GetName().Version;
    [DataContract] sealed class Release {
        [DataMember(Name="tag_name", IsRequired=true)] public string Tag {get;set;}
        [DataMember(Name="draft")] public bool Draft {get;set;}
        [DataMember(Name="prerelease")] public bool Preview {get;set;}
    }
    internal static Version Parse(string json)
    {
        var decoder=new DataContractJsonSerializer(typeof(Release));
        using(var stream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))) {
            var data=(Release)decoder.ReadObject(stream);
            if(data==null || data.Draft || data.Preview) throw new InvalidDataException();
            return ParseVersion(data.Tag);
        }
    }
    static Version ParseVersion(string tag)
    {
        Version v;
        if(tag==null || !System.Text.RegularExpressions.Regex.IsMatch(tag,@"^[vV]?[0-9]{1,6}(\.[0-9]{1,6}){1,2}$") ||
           !Version.TryParse(tag.TrimStart('v','V'),out v)) throw new InvalidDataException();
        return new Version(v.Major,v.Minor,Math.Max(v.Build,0),0);
    }
    internal static async Task<Version> Latest()
    {
        System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
        using(var client=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false})) {
            client.Timeout=TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize=1024*1024;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Palitra/"+Current.ToString(3));
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            string json=await client.GetStringAsync(Api).ConfigureAwait(false);
            return Parse(json);
        }
    }
    readonly Button button;
    readonly TextBlock label;
    readonly DispatcherTimer timer=new DispatcherTimer();
    readonly string cache;
    readonly Action<string> announce;
    Version available;
    bool busy,stopped;
    public Updates(Button view, TextBlock value, string folder,Action<string> notify)
    {
        button=view; label=value; announce=notify;
        cache=Path.Combine(folder,"latest-release.txt");
        timer.Interval=TimeSpan.FromSeconds(12);
        timer.Tick+=delegate {
            timer.Interval=TimeSpan.FromDays(1);
            Check(false);
        };
        timer.Start();
    }
    internal void Stop() { stopped=true; timer.Stop(); }
    internal void Manual()
    {
        if(available==null) { Check(true); return; }
        try { Process.Start(new ProcessStartInfo(Releases){ UseShellExecute=true }); }
        catch { MessageBox.Show("Откройте страницу релиза в браузере\n"+Releases,"Палитра"); }
    }
    internal async void Check(bool manual)
    {
        if(stopped || busy) return;
        busy=true;
        if(manual) { button.IsEnabled=false; label.Text="Проверяю…"; }
        try {
            Version latest=null;
            if(!manual) {
                try {
                    var file=new FileInfo(cache);
                    var age=DateTime.UtcNow-file.LastWriteTimeUtc;
                    if(file.Exists && file.Length<=32 && age>=TimeSpan.Zero && age<TimeSpan.FromDays(1)) {
                        latest=ParseVersion(File.ReadAllText(cache));
                        timer.Interval=TimeSpan.FromDays(1)-age+TimeSpan.FromSeconds(1);
                    }
                } catch { latest=null; }
            }
            if(latest==null) {
                latest=await Task.Run((Func<Task<Version>>)Latest);
                try {
                    Directory.CreateDirectory(Path.GetDirectoryName(cache));
                    File.WriteAllText(cache,latest.ToString(3));
                } catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
            if(stopped) return;
            if(latest>Current) {
                available=latest;
                string text="Скачать "+latest.ToString(3);
                label.Text=text;
                button.ToolTip="Открыть новый выпуск на GitHub";
                button.Foreground=PaletteMath.Rgb(151,242,216);
                announce(text);
            } else if(manual) {
                label.Text="Установлена последняя версия";
                button.ToolTip="Проверить обновления ещё раз";
            }
        } catch {
            if(manual && !stopped) {
                label.Text="Повторить проверку";
                button.ToolTip="Не удалось проверить версию на GitHub. Нажмите ещё раз.";
            }
        } finally { busy=false; if(!stopped) button.IsEnabled=true; }
    }
}
