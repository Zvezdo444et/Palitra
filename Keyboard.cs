using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Management;
using System.Collections.Generic;
using Microsoft.Win32;

// The keyboard protocol is selected independently of the application's original name.
internal static class Keyboard911
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
    static extern IntPtr GetProcAddress(IntPtr library, string name);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr library);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate int GetSpec(int id, IntPtr buffer);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate int SetRgb(int id, [In] byte[] payload, int count);

    static readonly object Gate = new object();
    static IntPtr module;
    static GetSpec get;
    static SetRgb set;
    static ManagementObject wmi;
    static string wmiInput;
    static bool viaWmi,ready;
    static string route="Проверка не выполнена";
    static readonly List<string> notes=new List<string>();
    static string sourceFile;
    static string lastWriteIssue;
    const string Bios=@"HARDWARE\DESCRIPTION\System\BIOS";
    static string Manufacturer { get { return ReadValue(Bios,"SystemManufacturer").Trim(); } }
    static string Product { get { return ReadValue(Bios,"SystemProductName").Trim(); } }
    static string Board { get { return ReadValue(Bios,"BaseBoardProduct").Trim(); } }
    static string ReadValue(string key, string name)
    {
        return Convert.ToString(Registry.GetValue(@"HKEY_LOCAL_MACHINE\" + key, name, ""));
    }

    // WMI without a verified DCHU type is restricted to known single-zone families.
    internal static bool WmiCandidate(string make,string model,string board)
    {
        string vendor=make.Trim().ToUpperInvariant();
        string id=Regex.Replace(model.ToUpperInvariant(),@"[\s_-]+","");
        if(vendor.StartsWith("GIGABYTE",StringComparison.Ordinal))
            return Regex.IsMatch(id,@"^(GIGABYTE)?(G5(KF5?|MF5?|GD|KD|MD|GE|KE|ME|KC)|G6(KF|MF)|G7(KF|MF|MD|GD|KD))(\b|[0-9]{2,}|REV|202[1-5]|$)");
        if(vendor=="THUNDEROBOT" || vendor=="THUNDER ROBOT")
            return Regex.IsMatch(id,@"^(THUNDEROBOT)?911(S|PLUS|MT)") &&
                Regex.IsMatch(board.ToUpperInvariant(),@"^(V1(50|55|57|58|70|75)(RN|PN)|NH[57][0-9](HP|E))");
        return false;
    }
    internal static bool PackagePath(string root,string path)
    {
        return Regex.IsMatch(path, "^"+Regex.Escape(root)+@"\\acpibridge1?\.inf_amd64_[0-9a-f]{16}\\DCHUService\.exe$",
                           RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
    static string DriverPath()
    {
        string svc = ReadValue(@"SYSTEM\CurrentControlSet\Services\CCDCHUService", "ImagePath").Trim().Trim('"');
        string root = Path.Combine(Environment.SystemDirectory, @"DriverStore\FileRepository");
        if(PackagePath(root,svc)) {
            string linked=Path.Combine(Path.GetDirectoryName(svc),"InsydeDCHU.dll");
            if(File.Exists(linked)) return linked;
        }
        // A few OEMs install the bridge without the matching CC hotkey service.
        string sys=ReadValue(@"SYSTEM\CurrentControlSet\Services\AcpiBridge","ImagePath");
        if(!sys.EndsWith(@"\drivers\AcpiBridge.sys",StringComparison.OrdinalIgnoreCase)) return null;
        string newest=null;
        foreach(string sub in Directory.EnumerateDirectories(root,"acpibridge*.inf_amd64_*")) {
            if(!PackagePath(root,Path.Combine(sub,"DCHUService.exe"))) continue;
            string dll=Path.Combine(sub,"InsydeDCHU.dll");
            if(File.Exists(dll) && (newest==null || File.GetLastWriteTimeUtc(dll)>File.GetLastWriteTimeUtc(newest)))
                newest=dll;
        }
        return newest;
    }
    static void Disconnect()
    {
        get=null; set=null; sourceFile=null;
        if(module!=IntPtr.Zero) { FreeLibrary(module); module=IntPtr.Zero; }
    }
    static bool Connect(string file)
    {
        if (get!=null && set!=null && file==sourceFile) return true;
        Disconnect();
        bool portable=String.Equals(file,DriverSources.Portable,StringComparison.OrdinalIgnoreCase);
        int err;
        try {
            // Hold the file read-only through verification and loading. Resolve
            // dependencies for the portable copy exclusively from System32.
            using(FileStream local=portable?File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read):null) {
                if(local!=null && !DriverSources.Verified(local)) {
                    notes.Add("Рядом с EXE · не совпадает версия DLL или её подпись");
                    return false;
                }
                module=LoadLibraryEx(file,IntPtr.Zero,portable?0x800u:0x900u);
                err=Marshal.GetLastWin32Error();
            }
        } catch(Exception e) {
            notes.Add(DriverSources.Label(file)+" · "+e.GetType().Name);
            Disconnect(); return false;
        }
        if (module==IntPtr.Zero) {
            notes.Add(DriverSources.Label(file)+" · Win32 "+err+
                (err==5?" (доступ запрещён)":err==193?" (не подходит для x64)":err==126?" (не найден модуль или его зависимость)":""));
            return false;
        }
        IntPtr read = GetProcAddress(module, "GetDCHU_Data_Buffer");
        IntPtr write = GetProcAddress(module, "SetDCHU_Data");
        if (read == IntPtr.Zero || write == IntPtr.Zero) {
            notes.Add(DriverSources.Label(file)+" · нет команд DCHU");
            Disconnect(); return false;
        }
        get = (GetSpec)Marshal.GetDelegateForFunctionPointer(read, typeof(GetSpec));
        set = (SetRgb)Marshal.GetDelegateForFunctionPointer(write, typeof(SetRgb));
        sourceFile=file;
        return true;
    }
    static bool Probe(string file)
    {
        if(!Connect(file)) return false;
        IntPtr buf=Marshal.AllocHGlobal(4096);
        try {
            Marshal.Copy(new byte[4096],0,buf,4096);
            int result=get(13,buf);
            int type=Marshal.ReadByte(buf,15);
            string label=DriverSources.Label(file);
            notes.Add(label+" · ответ "+result+" · тип 0x"+type.ToString("X2"));
            if(result!=13) { Disconnect(); return false; }
            string problem=TypeIssue(type);
            if(problem!=null) throw new InvalidOperationException(problem);
            viaWmi=false; ready=true;
            route="CLEVO DCHU · 0x06 · одна зона RGB";
            return true;
        } finally { Marshal.FreeHGlobal(buf); }
    }
    static void ConnectWmi()
    {
        if(!WmiCandidate(Manufacturer,Product,Board))
            throw new InvalidOperationException("Не найден совместимый драйвер RGB. Проверьте комплект Control Center для этой модели.");
        if(wmi!=null) { wmi.Dispose(); wmi=null; }
        try {
            using(var cls=new ManagementClass(@"root\WMI:CLEVO_GET")) {
                cls.Get();
                MethodData command=null;
                foreach(MethodData m in cls.Methods) if(m.Name=="SetKBLED") command=m;
                if(command==null || command.InParameters==null || command.InParameters.Properties.Count!=1)
                    throw new InvalidOperationException("Контроллер не предоставляет SetKBLED для RGB.");
                foreach(PropertyData field in command.InParameters.Properties) {
                    if(field.IsArray || field.Type!=CimType.UInt32)
                        throw new InvalidOperationException("Неподдерживаемый формат команды SetKBLED.");
                    wmiInput=field.Name;
                }
                using(var devices=cls.GetInstances()) {
                    foreach(ManagementObject device in devices) {
                        using(device) {
                            if(device["Active"] is bool && !(bool)device["Active"]) continue;
                            wmi=new ManagementObject(device.Path);
                            wmi.Get();
                            break;
                        }
                    }
                }
            }
        } catch(UnauthorizedAccessException) {
            throw new InvalidOperationException("Windows ограничила доступ к CLEVO WMI. Проверьте права на этом ноутбуке.");
        } catch(ManagementException e) {
            string wmiError=e.ErrorCode+" (0x"+((int)e.ErrorCode).ToString("X8")+")";
            throw new InvalidOperationException(e.ErrorCode==ManagementStatus.AccessDenied ?
                "Нет доступа к CLEVO WMI." : "CLEVO WMI · "+wmiError);
        }
        if(wmi==null) throw new InvalidOperationException("В Windows нет активного устройства CLEVO WMI.");
        viaWmi=true; ready=true;
        route="CLEVO WMI · SetKBLED · экспериментальная поддержка по модели";
    }
    internal static string TypeIssue(int type)
    {
        if(type==6) return null;
        if(type==1) return "Контроллер сообщает об одноцветной подсветке. RGB недоступен.";
        if(type==2 || type==0xf3) return "Для этой клавиатуры нужен другой режим управления зонами.";
        return "Не удалось подтвердить одну зону RGB. Код 0x"+type.ToString("X2")+".";
    }
    internal static string Describe()
    {
        lock(Gate) {
            string message;
            try { Check(); message=route; }
            catch(Exception e) { message=e.Message.Replace(" Откройте отчёт о совместимости.",""); }
            string service=String.IsNullOrEmpty(ReadValue(@"SYSTEM\CurrentControlSet\Services\CCDCHUService","ImagePath"))?"нет":"есть";
            string bridge=String.IsNullOrEmpty(ReadValue(@"SYSTEM\CurrentControlSet\Services\AcpiBridge","ImagePath"))?"нет":"есть";
            bool admin;
            using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent())
                admin=new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            const string system=@"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            return Manufacturer+"  "+Product+"\r\nПлата  "+Board+" · BIOS "+ReadValue(Bios,"BIOSVersion")+
                "\r\nWindows x64 · "+ReadValue(system,"DisplayVersion")+" · сборка "+ReadValue(system,"CurrentBuildNumber")+" · "+(admin?"с повышением":"обычный запуск")+
                "\r\nAcpiBridge "+bridge+" · CCDCHUService "+service+"\r\n\r\n"+message+
                (lastWriteIssue==null?"":"\r\nПоследняя отправка · "+lastWriteIssue)+
                "\r\n\r\n"+String.Join("\r\n",notes);
        }
    }

    public static void Check()
    {
        lock (Gate) {
            ready=false; notes.Clear();
            if(!Environment.Is64BitProcess) throw new InvalidOperationException("Нужна Windows x64.");
            var tried=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string file=sourceFile;
            if(file!=null && tried.Add(file) && Probe(file)) return;
            try { file=DriverPath(); }
            catch(Exception e) { file=null; notes.Add("DriverStore · "+e.GetType().Name); }
            if(file!=null && tried.Add(file) && Probe(file)) return;
            if(file==null) notes.Add("DriverStore · основной пакет не найден");
            foreach(string extra in DriverSources.Extra(notes))
                if(tried.Add(extra) && Probe(extra)) return;
            try {
                if(IsOriginal()) throw new InvalidOperationException("Для этой платы требуется рабочий DCHU.");
                ConnectWmi();
            } catch(Exception e) {
                notes.Add(e.Message);
                string problem=tried.Count==0?"Библиотека CLEVO не найдена":"Нет ответа от CLEVO DCHU";
                throw new InvalidOperationException(problem+". Откройте отчёт о совместимости.");
            }
        }
    }
    static bool IsOriginal()
    {
        return Manufacturer=="THUNDEROBOT" && Product=="911S" && Board=="V150RNJS-HL";
    }
    internal static byte[] Packet(byte r, byte g, byte b)
    {
        // The firmware takes a little-endian zone-0 color word 0xF0BBRRGG.
        return new byte[] { g, r, b, 0xF0 };
    }
    static void Write(byte[] data)
    {
        try { SendPacket(data); lastWriteIssue=null; }
        catch(Exception e) {
            lastWriteIssue=viaWmi ? "WMI · 0x"+e.HResult.ToString("X8") : e.Message;
            throw;
        }
    }
    static void SendPacket(byte[] data)
    {
        if(!ready) throw new InvalidOperationException("Контроллер не прошёл проверку.");
        if(viaWmi) {
            if(data[3]!=0xF0 && data[3]!=0xF4) throw new InvalidOperationException("Команда не поддерживается через WMI.");
            using(var input=wmi.GetMethodParameters("SetKBLED")) {
                input[wmiInput]=BitConverter.ToUInt32(data,0);
                using(var output=wmi.InvokeMethod("SetKBLED",input,null)) {
                    if(output!=null) foreach(PropertyData prop in output.Properties) {
                        if(prop.Name=="ReturnValue" && prop.Value!=null && Convert.ToInt64(prop.Value)!=0)
                            throw new InvalidOperationException("Драйвер CLEVO WMI вернул код "+prop.Value+".");
                    }
                }
            }
            return;
        }
        int rc=set(103,data,data.Length);
        if(rc!=103) throw new InvalidOperationException("Драйвер не подтвердил команду. Код "+rc+".");
    }
    public static void Begin(byte r, byte g, byte b, int level, bool resume)
    {
        lock (Gate) {
            if(level < 0 || level > 4 || (level==0 && (r|g|b)!=0)) throw new ArgumentOutOfRangeException("level");
            Check();
            if(level==0) {
                Write(new byte[] { 0,0,0,0xF4 });
                Write(Packet(0,0,0));
                return;
            }
            if(resume && !viaWmi && IsOriginal()) Write(new byte[] { 1, 0xF0, 7, 0xE0 });
            Write(Packet(r,g,b));
            Write(new byte[] { (byte)(48*level-1),0,0,0xF4 });
        }
    }
    public static void Frame(byte r, byte g, byte b)
    {
        lock (Gate) {
            if(!ready) throw new InvalidOperationException("Нет связи с CLEVO.");
            Write(Packet(r,g,b));
        }
    }
}
