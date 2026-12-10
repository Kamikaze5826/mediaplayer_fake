using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace AmAnh;

internal static class FileAssociations
{
    private const string ProgId = "MP34.Media";
    private const string ApplicationKey = @"Applications\MP34.exe";

    public static void Register()
    {
        if (Environment.ProcessPath is not { } executable ||
            !Path.GetFileName(executable).Equals("MP34.exe", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
            var command = $"\"{executable}\" \"%1\"";
            var changed = SetValue($@"{ProgId}\shell\open\command", "", command);
            changed |= SetValue(ProgId, "FriendlyTypeName", "MP34");
            changed |= SetValue($@"{ApplicationKey}\shell\open\command", "", command);
            changed |= SetValue(ApplicationKey, "FriendlyAppName", "MP34");

            foreach (var extension in new[] { ".mp3", ".mp4" })
            {
                changed |= SetValue($@"{extension}\OpenWithProgids", ProgId, "");
                changed |= SetValue($@"{ApplicationKey}\SupportedTypes", extension, "");
            }

            if (changed)
                SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED

            bool SetValue(string path, string name, string value)
            {
                using var key = classes.CreateSubKey(path);
                if (key.GetValue(name) is string existing && existing == value)
                    return false;
                key.SetValue(name, value, RegistryValueKind.String);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            Trace.TraceWarning("Không đăng ký được mục Open with cho MP34: {0}", ex.Message);
        }
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
