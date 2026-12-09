using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("Mở Âm Ảnh")]
[assembly: AssemblyProduct("Âm Ảnh")]

internal static class Launcher
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string title, uint options);

    [STAThread]
    private static int Main()
    {
        var folder = AppDomain.CurrentDomain.BaseDirectory;
        var application = Path.Combine(folder, "artifacts", "AmAnh-win-x64", "AmAnh.exe");
        if (!File.Exists(application))
            application = Path.Combine(folder, "AmAnh.exe");

        if (!File.Exists(application))
        {
            MessageBox(IntPtr.Zero,
                "Không tìm thấy bản chạy Âm Ảnh. Đặt tệp này ở thư mục gốc của workspace hoặc cạnh AmAnh.exe trong thư mục phát hành.",
                "Âm Ảnh", 0x30);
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
            MessageBox(IntPtr.Zero, "Không mở được Âm Ảnh.\n" + ex.Message, "Âm Ảnh", 0x10);
            return 1;
        }
    }
}
