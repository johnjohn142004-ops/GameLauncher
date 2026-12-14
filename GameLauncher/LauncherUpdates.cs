using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Windows.ApplicationModel;
using Windows.Management.Deployment;
using Windows.Storage;

namespace GameLauncher;

internal sealed record LauncherUpdate(Version Version, Uri DownloadUri, long Size);

internal static class LauncherUpdates
{
    private const string Repository = "johnjohn142004-ops/GameLauncher";
    private const string BundleName = "Huntframe.msixbundle";
    private const string InstallerName = "Huntframe-Setup-x64.exe";
    private const string NoStableRelease = "No public stable Huntframe release is available on GitHub.";
    private const int NoPackageIdentity = unchecked((int)0x80073D54);
    private static readonly HttpClient Http = new();

    internal static Package? GetInstalledPackage()
    {
        try
        {
            var package = Package.Current;
            return package.IsDevelopmentMode ? null : package;
        }
        catch (Exception ex) when (ex.HResult == NoPackageIdentity)
        {
            return null;
        }
    }

    internal static Version GetVersion(Package package)
    {
        var version = package.Id.Version;
        return new Version(version.Major, version.Minor, version.Build, version.Revision);
    }

    internal static async Task<LauncherUpdate?> CheckAsync(Version installedVersion, bool useInstaller,
        CancellationToken cancellationToken, HttpClient? client = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("Huntframe-Updater/1.0");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        try
        {
            using var response = await (client ?? Http).SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new InvalidOperationException(NoStableRelease);
            }

            response.EnsureSuccessStatusCode();
            await using var body = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var release = await JsonDocument.ParseAsync(body, cancellationToken: timeout.Token).ConfigureAwait(false);
            return ReadRelease(release.RootElement, installedVersion, useInstaller ? InstallerName : BundleName);
        }
        catch (HttpRequestException ex)
        {
            var message = ex.StatusCode is { } status
                ? $"GitHub returned HTTP {(int)status}. Try again later."
                : "Could not reach GitHub. Check your internet connection and try again.";
            throw new InvalidOperationException(message, ex);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException("The connection to GitHub was interrupted. Try again.", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("GitHub returned unreadable release information.", ex);
        }
    }

    private static LauncherUpdate? ReadRelease(JsonElement metadata, Version installedVersion, string assetName)
    {
        if (metadata.ValueKind != JsonValueKind.Object ||
            !metadata.TryGetProperty("draft", out var draft) || draft.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !metadata.TryGetProperty("prerelease", out var prerelease) || prerelease.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new InvalidDataException("GitHub returned incomplete release information.");
        }

        if (draft.GetBoolean() || prerelease.GetBoolean())
        {
            throw new InvalidOperationException(NoStableRelease);
        }

        string? tag = ReadString(metadata, "tag_name");
        if (tag is null || !TryParseReleaseVersion(tag, out var version))
        {
            throw new InvalidDataException("The GitHub release has an invalid tag. Use a version such as v1.0.3 or 1.0.3.0.");
        }

        if (version <= NormalizeVersion(installedVersion))
        {
            return null;
        }

        var expectedDownloadUrl = $"https://github.com/{Repository}/releases/download/{Uri.EscapeDataString(tag)}/{assetName}";
        if (metadata.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind == JsonValueKind.Object && ReadString(asset, "name") == assetName &&
                    ReadString(asset, "state") == "uploaded" &&
                    ReadString(asset, "browser_download_url") == expectedDownloadUrl &&
                    asset.TryGetProperty("size", out var assetSize) && assetSize.ValueKind == JsonValueKind.Number &&
                    assetSize.TryGetInt64(out long size) && size > 0)
                {
                    return new LauncherUpdate(version, new Uri(expectedDownloadUrl), size);
                }
            }
        }

        throw new InvalidDataException($"Release {tag} has no usable {assetName} download.");
    }

    private static string? ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    [SupportedOSPlatform("windows10.0.19041.0")]
    internal static async Task InstallAsync(Package installedPackage, LauncherUpdate update,
        IProgress<int?> progress, CancellationToken cancellationToken)
    {
        string path = Path.Combine(ApplicationData.Current.TemporaryFolder.Path, $"{Guid.NewGuid()}.msixbundle");
        try
        {
            await DownloadAsync(update, path, progress, cancellationToken).ConfigureAwait(false);
            using var bundle = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var identity = installedPackage.Id;
            ValidateBundle(bundle, identity.Name, identity.Publisher, update.Version);
            cancellationToken.ThrowIfCancellationRequested();

            progress.Report(null);
            var manager = new PackageManager();
            var options = new AddPackageOptions { DeferRegistrationWhenPackagesAreInUse = true };
            var result = await manager.AddPackageByUriAsync(new Uri(path), options);
            if (result.ExtendedErrorCode is { HResult: < 0 } error)
            {
                throw new InvalidOperationException(result.ErrorText, error);
            }
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"Could not remove the temporary update package: {ex.Message}");
            }
        }
    }

    private static async Task DownloadAsync(LauncherUpdate update, string path, IProgress<int?> progress,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(20));
        var token = timeout.Token;
        using var response = await Http.GetAsync(update.DownloadUri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        var buffer = new byte[65536];
        long bytesWritten = 0;
        int percent = 0;
        int count;
        while ((count = await source.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            bytesWritten += count;
            if (bytesWritten > update.Size)
            {
                throw new InvalidDataException("The download is larger than the release package.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            int nextPercent = (int)(bytesWritten * 100.0 / update.Size);
            if (nextPercent != percent)
            {
                percent = nextPercent;
                progress.Report(percent);
            }
        }

        if (bytesWritten != update.Size)
        {
            throw new InvalidDataException("The update download is incomplete.");
        }
    }

    private static void ValidateBundle(Stream file, string installedName, string installedPublisher, Version expectedVersion)
    {
        using var bundle = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        using var manifest = (bundle.GetEntry("AppxMetadata/AppxBundleManifest.xml") ??
            throw new InvalidDataException("The download is missing its MSIX bundle manifest.")).Open();
        using var reader = XmlReader.Create(manifest, new XmlReaderSettings { MaxCharactersInDocument = 1024 * 1024 });
        XNamespace ns = "http://schemas.microsoft.com/appx/2013/bundle";
        var root = XDocument.Load(reader).Root;
        var identity = root?.Element(ns + "Identity");
        if (root?.Name != ns + "Bundle" || (string?)identity?.Attribute("Name") != installedName ||
            (string?)identity?.Attribute("Publisher") != installedPublisher)
        {
            throw new InvalidDataException("The update package does not match this Huntframe installation.");
        }

        var applications = root.Element(ns + "Packages")?.Elements(ns + "Package")
            .Where(package => (string?)package.Attribute("Type") == "application").ToArray();
        if (applications is not { Length: > 0 } || applications.Any(package =>
            (string?)package.Attribute("Version") != expectedVersion.ToString() ||
            package.Attribute("FileName") is not { Value: var fileName } || bundle.GetEntry(fileName) is null))
        {
            throw new InvalidDataException("The MSIX bundle must contain the application packages for the release version.");
        }
    }

    private static bool TryParseReleaseVersion(string tag, out Version version)
    {
        var value = tag.StartsWith('v') || tag.StartsWith('V') ? tag[1..] : tag;
        version = new Version();
        if (!Version.TryParse(value, out var parsed) || parsed.Build < 0 ||
            parsed.Major is 0 or > ushort.MaxValue || parsed.Minor > ushort.MaxValue ||
            parsed.Build > ushort.MaxValue || parsed.Revision > ushort.MaxValue)
        {
            return false;
        }

        version = NormalizeVersion(parsed);
        return value == version.ToString(parsed.Revision < 0 ? 3 : 4);
    }

    private static Version NormalizeVersion(Version version) =>
        new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
}
