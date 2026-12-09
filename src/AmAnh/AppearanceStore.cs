using System.IO;

namespace AmAnh;

internal sealed class AppearanceStore(string folder)
{
    private readonly string _path = Path.Combine(folder, "theme.txt");

    public bool LoadDark()
    {
        try { return File.ReadAllText(_path).Trim() == "dark"; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public void Save(bool dark)
    {
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $".theme-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, dark ? "dark" : "light");
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
