namespace Telbot.Core;

public static class AppPaths
{
    public static string GetDataDirectory(string rootDirectory)
    {
        // Reuse the original folder on upgrades so existing sessions and webhook settings still work.
        string legacyDirectory = Path.Combine(rootDirectory, ".dados");
        return Directory.Exists(legacyDirectory) ? legacyDirectory : Path.Combine(rootDirectory, ".data");
    }
}
