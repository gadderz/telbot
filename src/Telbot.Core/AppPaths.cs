namespace Telbot.Core;

public static class AppPaths
{
    public static string GetDataDirectory(string rootDirectory)
    {
        string? directory = Environment.GetEnvironmentVariable("TELBOT_DATA_DIR");
        return string.IsNullOrWhiteSpace(directory) ? Path.Combine(rootDirectory, ".data") : Path.GetFullPath(directory, rootDirectory);
    }
}
