using System;
using System.Text;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

// Only Windows driver packages, installed CLEVO applications and the exact
// signed x64 library verified with this build are eligible.
internal static class DriverSources
{
    internal static readonly string Portable=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"InsydeDCHU.dll");
    const string Expected="D385DEF14C5AA6CBB8EB60FD34D0EFEB92EAF39E875AB28DE05FE0FDAA7CAB9C";
    internal static bool Verified(FileStream stream)
    {
        if(stream.Length!=2503032) return false;
        using(var sha=SHA256.Create()) {
            string hash=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
            return hash==Expected && ValidSignature(stream.Name);
        }
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetPackagesByPackageFamily(string family,ref uint count,IntPtr names,ref uint chars,IntPtr buffer);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetPackagePathByFullName(string name,ref uint length,StringBuilder path);

    static List<string> Packages(string name)
    {
        var result=new List<string>();
        string family=name+"_6h6z29zh29qx0";
        uint count=0,length=0;
        if(GetPackagesByPackageFamily(family,ref count,IntPtr.Zero,ref length,IntPtr.Zero)!=122 ||
           count==0 || count>128 || length==0 || length>131072) return result;
        IntPtr names=Marshal.AllocHGlobal((int)count*IntPtr.Size);
        IntPtr data=Marshal.AllocHGlobal((int)length*2);
        try {
            if(GetPackagesByPackageFamily(family,ref count,names,ref length,data)!=0) return result;
            for(int i=0;i<count;i++) {
                string full=Marshal.PtrToStringUni(Marshal.ReadIntPtr(names,i*IntPtr.Size));
                if(!Regex.IsMatch(full,"^"+Regex.Escape(name)+@"_[0-9.]+_(x64|neutral)__6h6z29zh29qx0$",RegexOptions.IgnoreCase)) continue;
                uint size=0;
                if(GetPackagePathByFullName(full,ref size,null)!=122 || size==0 || size>32768) continue;
                var location=new StringBuilder((int)size);
                if(GetPackagePathByFullName(full,ref size,location)!=0) continue;
                string path=location.ToString();
                if(Path.IsPathRooted(path) && !path.StartsWith(@"\\") &&
                    path.EndsWith(@"\WindowsApps\"+full,StringComparison.OrdinalIgnoreCase))
                    result.Add(path);
            }
        } finally { Marshal.FreeHGlobal(data); Marshal.FreeHGlobal(names); }
        return result;
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileInfoW {
        internal uint size;
        [MarshalAs(UnmanagedType.LPWStr)] internal string name;
        internal IntPtr handle,subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
        internal uint size;
        internal IntPtr policy,sip;
        internal uint ui,revocation,choice;
        internal IntPtr file;
        internal uint action;
        internal IntPtr state,url;
        internal uint flags,context;
        internal IntPtr signature;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref TrustData data);
    static bool ValidSignature(string path)
    {
        var file=new FileInfoW { size=(uint)Marshal.SizeOf(typeof(FileInfoW)),name=path };
        IntPtr p=Marshal.AllocHGlobal((int)file.size);
        Marshal.StructureToPtr(file,p,false);
        var data=new TrustData { size=(uint)Marshal.SizeOf(typeof(TrustData)),ui=2,choice=1,file=p,flags=0x1000 };
        var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        try { return WinVerifyTrust(new IntPtr(-1),ref action,ref data)==0; }
        finally { Marshal.DestroyStructure(p,typeof(FileInfoW)); Marshal.FreeHGlobal(p); }
    }
    static IEnumerable<string> StoreApps(List<string> notes)
    {
        string[] apps={"CLEVOCO.LedKeyboardSetting","CLEVOCO.FnhotkeysandOSD","CLEVOCO.ControlCenter3.0"};
        string[][] paths={new[]{@"CC",""},new[]{@"FnKey",@"FnKey\CC40",@"FnKey\DCHU",@"FnKey\CC30"},new[]{@"ControlCenter30",""}};
        for(int i=0;i<apps.Length;i++) {
            List<string> installed;
            try { installed=Packages(apps[i]); }
            catch(Exception e) { notes.Add(apps[i]+" · "+e.GetType().Name); continue; }
            if(installed.Count==0) notes.Add(apps[i]+" · пакет x64 не найден");
            foreach(string parent in installed) {
                bool found=false;
                foreach(string relative in paths[i]) {
                    string path=Path.Combine(parent,relative,"InsydeDCHU.dll");
                    if(File.Exists(path)) { found=true; yield return path; }
                }
                if(!found) notes.Add(Path.GetFileName(parent)+" · DLL недоступна");
            }
        }
    }
    internal static IEnumerable<string> Extra(List<string> notes)
    {
        bool found=false;
        foreach(var baseDir in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles}) {
            string dir=Environment.GetFolderPath(baseDir);
            if(String.IsNullOrEmpty(dir)) continue;
            foreach(var name in new[]{"ControlCenter","Control Center","ControlCenter3"})
            foreach(var part in new[]{"DCHU","","FnKey","CC","ControlCenter30",@"FnKey\DCHU",@"FnKey\CC40"}) {
                string dll=Path.Combine(dir,name,part,"InsydeDCHU.dll");
                if(!File.Exists(dll)) continue;
                found=true;
                bool signed;
                try { signed=ValidSignature(dll); }
                catch(Exception e) { notes.Add(Label(dll)+" · "+e.GetType().Name); continue; }
                if(signed) yield return dll;
                else notes.Add(Label(dll)+" · подпись DLL не подтверждена");
            }
        }
        if(!found) notes.Add("ControlCenter · DLL в Program Files не найдена");
        // Different Control Center installers use different ACPI bridge INF names.
        string root=Path.Combine(Environment.SystemDirectory,@"DriverStore\FileRepository");
        string[] folders;
        try { folders=Directory.GetDirectories(root,"acpibridge*.inf_amd64_*"); }
        catch(Exception e) { notes.Add("DriverStore · "+e.GetType().Name); folders=new string[0]; }
        foreach(string folder in folders) {
            if(!Regex.IsMatch(Path.GetFileName(folder),@"^acpibridge[0-9_]*\.inf_amd64_[0-9a-f]{16}$",RegexOptions.IgnoreCase)) continue;
            foreach(string arch in new[]{"","x64"}) {
                string file=Path.Combine(folder,arch,"InsydeDCHU.dll");
                if(File.Exists(file)) yield return file;
            }
        }
        if(File.Exists(Portable)) yield return Portable;
        else notes.Add("Рядом с EXE · резервной DLL нет");
        foreach(string path in StoreApps(notes)) yield return path;
    }
    internal static string Label(string file)
    {
        string dir=Path.GetDirectoryName(file);
        if(String.Equals(file,Portable,StringComparison.OrdinalIgnoreCase)) return "Рядом с EXE · InsydeDCHU.dll";
        foreach(string name in new[]{@"\WindowsApps\",@"\FileRepository\",@"\ControlCenter\"}) {
            int i=dir.IndexOf(name,StringComparison.OrdinalIgnoreCase);
            if(i<0) continue;
            string label=dir.Substring(i+name.Length).Replace("_x64__6h6z29zh29qx0","").Replace("_neutral__6h6z29zh29qx0","");
            return (name==@"\ControlCenter\"?"ControlCenter ":"")+label;
        }
        return "ControlCenter";
    }
}
