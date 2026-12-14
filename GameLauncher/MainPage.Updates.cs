using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel;

namespace GameLauncher;

public sealed partial class MainPage
{
    private Version? _stagedUpdateVersion;

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
    {
        var version = new TextBlock { Visibility = Visibility.Collapsed };
        var status = new TextBlock { Text = "Checking for updates…", TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var progressBar = new ProgressBar { IsIndeterminate = true };
        AutomationProperties.SetName(progressBar, "Update progress");
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(version);
        content.Children.Add(status);
        content.Children.Add(progressBar);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Huntframe updates",
            Content = content,
            CloseButtonText = "Close",
            IsPrimaryButtonEnabled = false
        };

        using var checkCancellation = new CancellationTokenSource();
        CancellationTokenSource? downloadCancellation = null;
        Package? installedPackage = null;
        LauncherUpdate? update = null;
        bool deploying = false;
#if HUNTFRAME_INSTALLER
        bool useInstaller = true;
#else
        bool useInstaller = false;
#endif

        dialog.Closing += (_, args) =>
        {
            if (downloadCancellation is not null)
            {
                args.Cancel = true;
                if (!deploying)
                {
                    downloadCancellation.Cancel();
                    status.Text = "Canceling download…";
                }
                return;
            }

            checkCancellation.Cancel();
        };

        dialog.Opened += async (_, _) =>
        {
            try
            {
                installedPackage = useInstaller ? null : LauncherUpdates.GetInstalledPackage();
                if (!useInstaller && installedPackage is null)
                {
                    status.Text = "Install Huntframe from a signed MSIX package to use in-app updates.";
                    return;
                }

                var installedVersion = installedPackage is null
                    ? typeof(MainPage).Assembly.GetName().Version!
                    : LauncherUpdates.GetVersion(installedPackage);
                version.Text = $"Installed version {installedVersion}";
                version.Visibility = Visibility.Visible;
                if (!useInstaller && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                {
                    status.Text = "In-app updates require Windows 10 version 2004 or later.";
                    return;
                }

                if (_stagedUpdateVersion is { } stagedVersion)
                {
                    status.Text = $"Version {stagedVersion} is ready. Close and reopen Huntframe to finish updating.";
                    return;
                }

                update = await LauncherUpdates.CheckAsync(installedVersion, useInstaller, checkCancellation.Token);
                if (checkCancellation.IsCancellationRequested)
                {
                    return;
                }

                if (update is null)
                {
                    status.Text = "No newer public release was found.";
                    return;
                }

                status.Text = $"Version {update.Version} is available ({update.Size / (1024.0 * 1024):0.0} MB).";
                dialog.PrimaryButtonText = useInstaller ? "Download installer" : "Download and install";
                dialog.IsPrimaryButtonEnabled = true;
            }
            catch (OperationCanceledException)
            {
                if (!checkCancellation.IsCancellationRequested)
                {
                    status.Text = "The update check timed out. Try again.";
                }
            }
            catch (Exception ex)
            {
                status.Text = $"Could not check for updates. {ex.Message}";
            }
            finally
            {
                progressBar.Visibility = Visibility.Collapsed;
            }
        };

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            if (useInstaller && update is not null)
            {
                dialog.IsPrimaryButtonEnabled = false;
                try
                {
                    status.Text = await Windows.System.Launcher.LaunchUriAsync(update.DownloadUri)
                        ? "Run the downloaded Huntframe installer to finish updating."
                        : "Could not open the installer download.";
                }
                catch (Exception ex)
                {
                    status.Text = $"Could not open the installer download. {ex.Message}";
                }
                finally
                {
                    dialog.IsPrimaryButtonEnabled = true;
                }
                return;
            }

            if (update is null || installedPackage is null || downloadCancellation is not null ||
                !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            {
                return;
            }

            using var cancellation = new CancellationTokenSource();
            downloadCancellation = cancellation;
            dialog.IsPrimaryButtonEnabled = false;
            dialog.CloseButtonText = "Cancel download";
            status.Text = $"Downloading version {update.Version}…";
            progressBar.IsIndeterminate = false;
            progressBar.Value = 0;
            progressBar.Visibility = Visibility.Visible;

            var progress = new Progress<int?>(percent =>
            {
                if (downloadCancellation != cancellation)
                {
                    return;
                }

                if (percent is int value)
                {
                    progressBar.Value = value;
                }
                else
                {
                    deploying = true;
                    status.Text = "Installing update…";
                    dialog.CloseButtonText = string.Empty;
                    progressBar.IsIndeterminate = true;
                }
            });

            try
            {
                await LauncherUpdates.InstallAsync(installedPackage, update, progress, cancellation.Token);
                _stagedUpdateVersion = update.Version;
                status.Text = $"Version {update.Version} is ready. Close and reopen Huntframe to finish updating.";
                dialog.PrimaryButtonText = string.Empty;
            }
            catch (OperationCanceledException)
            {
                status.Text = cancellation.IsCancellationRequested ? "Download canceled." : "The download timed out. Try again.";
            }
            catch (Exception ex)
            {
                status.Text = $"Could not install the update. {ex.Message}";
            }
            finally
            {
                downloadCancellation = null;
                deploying = false;
                dialog.IsPrimaryButtonEnabled = _stagedUpdateVersion is null;
                dialog.CloseButtonText = "Close";
                progressBar.Visibility = Visibility.Collapsed;
            }
        };

        await dialog.ShowAsync();
    }
}
