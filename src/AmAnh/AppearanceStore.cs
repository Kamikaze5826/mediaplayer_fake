using System.IO;

namespace AmAnh;

internal sealed class AppearanceStore(string folder)
{
    public bool LoadDark() => ReadSetting("theme.txt") == "dark";
    public bool LoadEnglish() => ReadSetting("language.txt") == "en";
    public void Save(bool dark) => WriteSetting("theme.txt", dark ? "dark" : "light");
    public void SaveLanguage(bool english) => WriteSetting("language.txt", english ? "en" : "vi");

    private string? ReadSetting(string file)
    {
        try { return File.ReadAllText(Path.Combine(folder, file)).Trim(); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private void WriteSetting(string file, string value)
    {
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $".{file}-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, value);
            File.Move(temp, Path.Combine(folder, file), overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
