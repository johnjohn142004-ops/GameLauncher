using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameLauncher;

public sealed record GameEntry(Guid Id, string Name, string ExecutablePath, string? PreviewPath)
{
    public long PreviewStartMilliseconds { get; init; }
    public long? PreviewEndMilliseconds { get; init; }
    public string? CoverArtworkPath { get; init; }
    public string? HeroArtworkPath { get; init; }
    public string? DefaultArtworkName { get; init; }
}

internal static class GameLibrary
{
    internal static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GameLauncher");
    private static readonly string LibraryDirectory = Path.Combine(DataDirectory, "Library");

    public static async Task<IReadOnlyList<GameEntry>> LoadAsync()
    {
        Directory.CreateDirectory(LibraryDirectory);
        var games = new List<GameEntry>();
        foreach (var path in Directory.EnumerateFiles(LibraryDirectory, "*.json"))
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, bufferSize: 4096, useAsync: true);
            var game = await JsonSerializer.DeserializeAsync(file, LibraryJsonContext.Default.GameEntry);
            if (game is null || game.Id == Guid.Empty ||
                string.IsNullOrWhiteSpace(game.Name) || string.IsNullOrWhiteSpace(game.ExecutablePath))
            {
                throw new JsonException($"Invalid game entry in {Path.GetFileName(path)}.");
            }

            games.Add(game);
        }

        return games.OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static async Task SaveAsync(GameEntry game)
    {
        Directory.CreateDirectory(LibraryDirectory);
        var path = GetEntryPath(game.Id);
        var temporaryPath = Path.Combine(LibraryDirectory, $"{Guid.NewGuid()}.tmp");
        try
        {
            await using (var file = File.Create(temporaryPath))
            {
                await JsonSerializer.SerializeAsync(file, game, LibraryJsonContext.Default.GameEntry);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    public static void Remove(Guid id) => File.Delete(GetEntryPath(id));

    private static string GetEntryPath(Guid id) => Path.Combine(LibraryDirectory, $"{id}.json");
}

[JsonSerializable(typeof(GameEntry))]
internal partial class LibraryJsonContext : JsonSerializerContext
{
}
