using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("Mở mp34")]
[assembly: AssemblyProduct("mp34")]

internal static class Launcher
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string title, uint options);

    [STAThread]
    private static int Main()
    {
        var folder = AppDomain.CurrentDomain.BaseDirectory;
        var application = Path.Combine(folder, "artifacts", "mp34-win-x64", "mp34.exe");
        if (!File.Exists(application))
            application = Path.Combine(folder, "mp34.exe");

        if (!File.Exists(application))
        {
            MessageBox(IntPtr.Zero,
                "Không tìm thấy bản chạy mp34. Đặt tệp này ở thư mục gốc của workspace hoặc cạnh mp34.exe trong thư mục phát hành.",
                "mp34", 0x30);
            return 1;
        }

        try
        {
            var settings = new ProcessStartInfo(application)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(application)
            };
            using (Process.Start(settings))
                return 0;
        }
        catch (Exception ex)
        {
            MessageBox(IntPtr.Zero, "Không mở được mp34.\n" + ex.Message, "mp34", 0x10);
            return 1;
        }
    }
}
