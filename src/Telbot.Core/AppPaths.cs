namespace Telbot.Core;

public static class AppPaths
{
    public static string GetDataDirectory(string rootDirectory) => Path.Combine(rootDirectory, ".data");
}
