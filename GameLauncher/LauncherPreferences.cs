namespace GameLauncher;

internal static class LauncherPreferences
{
    private static readonly string LastPlayedPath = Path.Combine(GameLibrary.DataDirectory, "last-played-game.txt");
    private static readonly string ReturnAfterPlayingPath = Path.Combine(GameLibrary.DataDirectory, "return-after-playing.txt");

    internal static Guid? LoadLastPlayedGame() => Guid.TryParse(Read(LastPlayedPath), out var id) ? id : null;

    internal static bool LoadReturnAfterPlaying() => !bool.TryParse(Read(ReturnAfterPlayingPath), out var enabled) || enabled;

    internal static void SaveLastPlayedGame(Guid id) => Write(LastPlayedPath, id.ToString("D"));

    internal static void SaveReturnAfterPlaying(bool enabled) => Write(ReturnAfterPlayingPath, enabled.ToString());

    private static string? Read(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(file);
            return reader.ReadToEnd();
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static void Write(string path, string value)
    {
        Directory.CreateDirectory(GameLibrary.DataDirectory);
        var temporaryPath = Path.Combine(GameLibrary.DataDirectory, $"{Guid.NewGuid()}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, value);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
