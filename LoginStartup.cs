using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Orbit
{
    internal enum LoginState { Off, On, OtherCopy, Conflict, Unavailable }

    // The shortcut is the setting. Never change it on normal launch or when repainting.
    internal sealed class LoginStartup
    {
        const string Name = "OrbitBattery.lnk";
        const string Description = "OrbitBattery · 电量球";
        public const string Argument = "--startup";
        readonly string folder, target;

        public LoginStartup(string directory, string executable)
        {
            folder = directory;
            target = Path.GetFullPath(executable);
        }

        public static LoginStartup CurrentUser()
        {
            return new LoginStartup(Environment.GetFolderPath(Environment.SpecialFolder.Startup,
                Environment.SpecialFolderOption.DoNotVerify), Assembly.GetExecutingAssembly().Location);
        }

        // IShellLinkW in vtable order, up to SetPath. Loading a link never executes it.
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface ILink
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, IntPtr findData, int flags);
            void GetIDList(out IntPtr id);
            void SetIDList(IntPtr id);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int length);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int command);
            void SetShowCmd(int command);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
            void Resolve(IntPtr window, int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }

        public LoginState Read()
        {
            if (String.IsNullOrEmpty(folder)) return LoginState.Unavailable;
            try
            {
                string file = Path.Combine(folder, Name);
                if (!File.Exists(file)) return Directory.Exists(file) ? LoginState.Conflict : LoginState.Off;
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return LoginState.Conflict;
                var link = (ILink)new ShellLink();
                try
                {
                    ((IPersistFile)link).Load(file, 0);
                    var desc = new StringBuilder(256);
                    var args = new StringBuilder(256);
                    var path = new StringBuilder(32768);
                    link.GetDescription(desc, desc.Capacity);
                    link.GetArguments(args, args.Capacity);
                    if (desc.ToString() != Description || args.ToString() != Argument) return LoginState.Conflict;
                    link.GetPath(path, path.Capacity, IntPtr.Zero, 4); // SLGP_RAWPATH
                    return String.Equals(target, path.ToString(), StringComparison.OrdinalIgnoreCase)
                        ? LoginState.On : LoginState.OtherCopy;
                }
                finally { Marshal.FinalReleaseComObject(link); }
            }
            catch (Exception) { return LoginState.Unavailable; }
        }

        public void Set(bool enable)
        {
            var state = Read();
            if (state == (enable ? LoginState.On : LoginState.Off)) return;
            if (state != LoginState.Off && state != LoginState.On && !(enable && state == LoginState.OtherCopy))
                throw new IOException("启动项不属于当前程序或无法访问。");
            string file = Path.Combine(folder, Name);
            if (!enable) File.Delete(file);
            else
            {
                if (!File.Exists(target)) throw new FileNotFoundException("请先将程序保存到固定位置。",target);
                Directory.CreateDirectory(folder);
                var link = (ILink)new ShellLink();
                try
                {
                    link.SetPath(target);
                    link.SetWorkingDirectory(Path.GetDirectoryName(target));
                    link.SetArguments(Argument);
                    link.SetDescription(Description);
                    ((IPersistFile)link).Save(file, true);
                }
                finally { Marshal.FinalReleaseComObject(link); }
            }
            if (Read() != (enable ? LoginState.On : LoginState.Off)) throw new IOException("启动项验证失败。");
        }
    }
}
