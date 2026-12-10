using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("MP34")]
[assembly: AssemblyProduct("MP34")]

internal static class Launcher
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string title, uint options);

    [STAThread]
    private static int Main(string[] args)
    {
        var folder = AppDomain.CurrentDomain.BaseDirectory;
        var application = Path.Combine(folder, "artifacts", "mp34-win-x64", "MP34.exe");

        if (!File.Exists(application))
        {
            MessageBox(IntPtr.Zero,
                "Không tìm thấy bản phát hành MP34. Giữ thư mục artifacts cạnh tệp mở ứng dụng.",
                "MP34", 0x30);
            return 1;
        }

        try
        {
            var settings = new ProcessStartInfo(application)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(application),
                Arguments = args.Length == 0 ? "" : "\"" + Path.GetFullPath(args[0]) + "\""
            };
            using (Process.Start(settings))
                return 0;
        }
        catch (Exception ex)
        {
            MessageBox(IntPtr.Zero, "Không mở được MP34.\n" + ex.Message, "MP34", 0x10);
            return 1;
        }
    }
}
