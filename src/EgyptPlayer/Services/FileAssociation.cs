using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace EgyptPlayer.Services
{
    /// <summary>
    /// Registers Egypt.Player (per user, no admin needed) so it appears in "Open with"
    /// for all media formats and in Windows "Default apps".
    /// Windows 10/11 do not allow apps to silently force themselves as default;
    /// the user confirms once ("Always use this app") or from Default apps.
    /// </summary>
    public static class FileAssociation
    {
        public const string ProgId = "EgyptPlayer.Media";
        const string ExeName = "EgyptPlayer.exe";
        const string CapPath = @"Software\EgyptPlayer\Capabilities";
        const string AppName = "Egypt.Player";

        public static void Register(string exe)
        {
            string cmd = $"\"{exe}\" \"%1\"";
            string icon = $"\"{exe}\",0";

            using (var cls = Registry.CurrentUser.CreateSubKey(@"Software\Classes"))
            {
                using (var p = cls.CreateSubKey(ProgId))
                {
                    p.SetValue("", "Egypt.Player Media");
                    p.SetValue("FriendlyTypeName", "Egypt.Player Media");
                    using (var di = p.CreateSubKey("DefaultIcon")) di.SetValue("", icon);
                    using (var o = p.CreateSubKey(@"shell\open")) o.SetValue("FriendlyAppName", AppName);
                    using (var c = p.CreateSubKey(@"shell\open\command")) c.SetValue("", cmd);
                }

                using (var a = cls.CreateSubKey(@"Applications\" + ExeName))
                {
                    a.SetValue("FriendlyAppName", AppName);
                    using (var di = a.CreateSubKey("DefaultIcon")) di.SetValue("", icon);
                    using (var c = a.CreateSubKey(@"shell\open\command")) c.SetValue("", cmd);
                    using (var st = a.CreateSubKey("SupportedTypes"))
                        foreach (var ext in MediaFormats.AllExtensions) st.SetValue("." + ext, "");
                }

                foreach (var ext in MediaFormats.AllExtensions)
                    using (var k = cls.CreateSubKey("." + ext + @"\OpenWithProgids"))
                        k.SetValue(ProgId, "");
            }

            using (var cap = Registry.CurrentUser.CreateSubKey(CapPath))
            {
                cap.SetValue("ApplicationName", AppName);
                cap.SetValue("ApplicationDescription", "Egypt.Player - video & audio player");
                cap.SetValue("ApplicationIcon", icon);
                using (var fa = cap.CreateSubKey("FileAssociations"))
                    foreach (var ext in MediaFormats.AllExtensions) fa.SetValue("." + ext, ProgId);
            }

            using (var ra = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
                ra.SetValue(AppName, CapPath);

            NativeMethods.NotifyAssocChanged();
        }

        public static void Unregister()
        {
            using (var cls = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true))
            {
                if (cls != null)
                {
                    cls.DeleteSubKeyTree(ProgId, false);
                    cls.DeleteSubKeyTree(@"Applications\" + ExeName, false);
                    foreach (var ext in MediaFormats.AllExtensions)
                        using (var k = cls.OpenSubKey("." + ext + @"\OpenWithProgids", true))
                            k?.DeleteValue(ProgId, false);
                }
            }
            Registry.CurrentUser.DeleteSubKeyTree(CapPath, false);
            using (var ra = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true))
                ra?.DeleteValue(AppName, false);

            NativeMethods.NotifyAssocChanged();
        }

        public static void OpenDefaultApps()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(AppName)) { UseShellExecute = true }); }
            catch
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); } catch { }
            }
        }
    }
}
