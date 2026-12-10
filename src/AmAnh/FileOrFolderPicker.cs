using System.Runtime.InteropServices;

namespace AmAnh;

internal static class FileOrFolderPicker
{
    private const uint EditBox = 0x10;
    private const uint Resizable = 0x40;
    private const uint HideNewFolderButton = 0x200;
    private const uint IncludeFiles = 0x4000;
    private const uint FileSystemPath = 0x80058000;
    private static readonly Guid ComputerFolder = new("0AC0837C-BBF8-452A-850D-79D08E667CA7");

    internal static string? Show(nint owner)
    {
        SHGetKnownFolderIDList(in ComputerFolder, 0, 0, out var root);
        const int displayNameLength = 260;
        var displayName = Marshal.AllocCoTaskMem(displayNameLength * sizeof(char));
        nint selected = 0;
        nint path = 0;
        try
        {
            var info = new BrowseInfo
            {
                Owner = owner,
                Root = root,
                DisplayName = displayName,
                Prompt = "Chọn ổ đĩa, thư mục hoặc tệp MP3 / MP4.",
                Flags = EditBox | Resizable | HideNewFolderButton | IncludeFiles
            };
            selected = SHBrowseForFolderW(ref info);
            return selected != 0 && SHGetNameFromIDList(selected, FileSystemPath, out path) == 0
                ? Marshal.PtrToStringUni(path)
                : null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
            Marshal.FreeCoTaskMem(selected);
            Marshal.FreeCoTaskMem(displayName);
            if (root != 0)
                ILFree(root);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BrowseInfo
    {
        public nint Owner;
        public nint Root;
        public nint DisplayName;
        public string Prompt;
        public uint Flags;
        public nint Callback;
        public nint CallbackData;
        public int Image;
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderIDList(in Guid folder, uint flags, nint token, out nint idList);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern nint SHBrowseForFolderW(ref BrowseInfo info);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetNameFromIDList(nint idList, uint nameType, out nint name);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern void ILFree(nint idList);
}
