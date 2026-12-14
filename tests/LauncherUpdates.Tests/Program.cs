using System.Net;
using System.Text;
using System.Text.Json;
using GameLauncher;

const string installer = "Huntframe-Setup-x64.exe";
const string bundle = "Huntframe.msixbundle";
const string downloadRoot = "https://github.com/johnjohn142004-ops/GameLauncher/releases/download";
var installed = new Version(1, 0, 2, 0);

foreach (var suffix in new[] { "", ".0" })
{
    foreach (var prefix in new[] { "", "v" })
    {
        var tag = $"{prefix}1.0.2{suffix}";
        foreach (var current in new[] { installed, new Version(1, 0, 2) })
        {
            Expect(await CheckAsync(() => Release(tag), current) is null, $"{tag} must equal {current}.");
        }

        var newer = $"{prefix}1.0.3{suffix}";
        var update = await CheckAsync(() => Release(newer, assets: [Asset(newer, installer)]), installed);
        Expect(update?.Version == new Version(1, 0, 3, 0), $"{newer} must be newer than {installed}.");
        Expect(update?.DownloadUri.AbsoluteUri == $"{downloadRoot}/{newer}/{installer}", "Preserve the exact release tag in the URL.");
    }
}

Expect(await CheckAsync(() => Release("v1.0.1.9"), installed) is null, "A lower build must not update.");
Expect(await CheckAsync(() => Release("1.0.2"), new Version(1, 0, 2, 1)) is null,
    "A missing revision must not supersede a nonzero installed revision.");

const string newerTag = "v1.0.2.1";
using (var release = Release(newerTag, assets:
    [Asset(newerTag, "Huntframe-Setup-arm64.exe"), Asset(newerTag, bundle), Asset(newerTag, installer, size: 123)]))
{
    string payload = await release.Content.ReadAsStringAsync();
    var exe = await CheckAsync(() => Json(payload), installed);
    var msix = await CheckAsync(() => Json(payload), installed, useInstaller: false);
    Expect(exe?.Version == new Version(1, 0, 2, 1) && exe.Size == 123 && exe.DownloadUri.AbsolutePath.EndsWith('/' + installer),
        "The EXE edition must select the x64 installer on a revision update.");
    Expect(msix?.DownloadUri.AbsolutePath.EndsWith('/' + bundle) == true, "The MSIX edition must select the bundle.");
}

foreach (var tag in new[] { "", "Release", "v1.0", "v1.0.2-beta", "1.0.65536" })
{
    await ExpectErrorAsync<InvalidDataException>(() => CheckAsync(() => Release(tag), installed), "invalid tag");
}

await ExpectErrorAsync<InvalidDataException>(() => CheckAsync(() => Release(newerTag, assets:
    [Asset(newerTag, installer, state: "new"), Asset(newerTag, installer, size: 0),
     Asset(newerTag, installer, url: "https://example.com/wrong.exe"), Asset(newerTag, bundle)]), installed), installer);
await ExpectErrorAsync<InvalidOperationException>(() => CheckAsync(() => Release(newerTag, draft: true), installed), "No public stable");
await ExpectErrorAsync<InvalidOperationException>(() => CheckAsync(() => Release(newerTag, prerelease: true), installed), "No public stable");
await ExpectErrorAsync<InvalidOperationException>(() => CheckAsync(() => new(HttpStatusCode.NotFound), installed), "No public stable");
await ExpectErrorAsync<InvalidOperationException>(() => CheckAsync(() => new(HttpStatusCode.ServiceUnavailable), installed), "HTTP 503");
await ExpectErrorAsync<InvalidOperationException>(() => CheckAsync(() => throw new HttpRequestException("Offline"), installed), "Could not reach GitHub");
await ExpectErrorAsync<InvalidDataException>(() => CheckAsync(() => Json("{"), installed), "unreadable release information");

Console.WriteLine("Huntframe updater tests passed.");

object Asset(string tag, string name, string state = "uploaded", int size = 10, string? url = null) =>
    new { name, state, size, browser_download_url = url ?? $"{downloadRoot}/{tag}/{name}" };

static HttpResponseMessage Release(string? tag, bool draft = false, bool prerelease = false, object[]? assets = null) =>
    Json(JsonSerializer.Serialize(new { tag_name = tag, draft, prerelease, assets = assets ?? [] }));

static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK)
{
    Content = new StringContent(content, Encoding.UTF8, "application/json")
};

static async Task<LauncherUpdate?> CheckAsync(Func<HttpResponseMessage> respond, Version installed, bool useInstaller = true)
{
    using var client = new HttpClient(new GitHubHandler(respond));
    return await LauncherUpdates.CheckAsync(installed, useInstaller, CancellationToken.None, client);
}

static async Task ExpectErrorAsync<T>(Func<Task> check, string message) where T : Exception
{
    try
    {
        await check();
    }
    catch (T ex) when (ex.Message.Contains(message, StringComparison.Ordinal))
    {
        return;
    }

    throw new InvalidOperationException($"Expected {typeof(T).Name} containing '{message}'.");
}

static void Expect(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

sealed class GitHubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Get || request.RequestUri?.AbsoluteUri !=
            "https://api.github.com/repos/johnjohn142004-ops/GameLauncher/releases/latest")
        {
            throw new InvalidOperationException("Expected a request for the latest stable GitHub release.");
        }

        return Task.FromResult(respond());
    }
}
