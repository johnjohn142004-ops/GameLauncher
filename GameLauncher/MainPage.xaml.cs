using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using LibVLCSharp.Platforms.Windows;
using LibVLCSharp.Shared;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.Storage.Pickers;

namespace GameLauncher;

public sealed partial class MainPage : Page
{
    private readonly ObservableCollection<GameEntry> _games = [];
    private WindowId _windowId;
    private LibVLC? _vlc;
    private MediaPlayer? _player;
    private bool _previewInitializationFailed;
    private bool _isEditing = true;

    public MainPage()
    {
        InitializeComponent();
        Games.ItemsSource = _games;
        AddGameButton.IsEnabled = false;
        Loaded += LoadLibrary;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _windowId = (WindowId)e.Parameter;
    }

    private async void LoadLibrary(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadLibrary;
        try
        {
            foreach (var game in await GameLibrary.LoadAsync())
            {
                _games.Add(game);
            }

            if (_games.Count > 0)
            {
                Games.SelectedIndex = 0;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ShowError("Could not load the library", ex);
        }
        finally
        {
            SetEditing(false);
        }
    }

    private async void AddGame_Click(object sender, RoutedEventArgs e)
    {
        SetEditing(true);
        LibraryStatus.IsOpen = false;
        try
        {
            var picker = new FileOpenPicker(_windowId);
            picker.FileTypeFilter.Add(".exe");
            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            var existingGame = _games.FirstOrDefault(game =>
                string.Equals(game.ExecutablePath, file.Path, StringComparison.OrdinalIgnoreCase));
            if (existingGame is not null)
            {
                Games.SelectedItem = existingGame;
                return;
            }

            var nameBox = new TextBox
            {
                Header = "Game name",
                Text = Path.GetFileNameWithoutExtension(file.Path)
            };
            var dialog = new ContentDialog
            {
                Title = "Add game",
                Content = nameBox,
                PrimaryButtonText = "Add",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = XamlRoot,
                IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text)
            };
            nameBox.TextChanged += (_, _) =>
                dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            var game = new GameEntry(Guid.NewGuid(), nameBox.Text.Trim(), file.Path, null);
            await GameLibrary.SaveAsync(game);
            _games.Add(game);
            Games.SelectedItem = game;
            Games.ScrollIntoView(game);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            ShowError("Could not add the game", ex);
        }
        finally
        {
            SetEditing(false);
        }
    }

    private async void ChoosePreview_Click(object sender, RoutedEventArgs e) =>
        await ChangePreviewAsync(chooseFile: true);

    private async void EditPreviewTiming_Click(object sender, RoutedEventArgs e) =>
        await ChangePreviewAsync(chooseFile: false);

    private async Task ChangePreviewAsync(bool chooseFile)
    {
        if (Games.SelectedItem is not GameEntry game)
        {
            return;
        }

        SetEditing(true);
        LibraryStatus.IsOpen = false;
        try
        {
            var path = game.PreviewPath;
            if (chooseFile)
            {
                var picker = new FileOpenPicker(_windowId)
                {
                    SuggestedStartLocation = PickerLocationId.VideosLibrary
                };
                foreach (var extension in new[] { ".mp4", ".mkv", ".mov", ".webm", ".m4v", ".avi", ".wmv" })
                {
                    picker.FileTypeFilter.Add(extension);
                }

                var file = await picker.PickSingleFileAsync();
                if (file is null)
                {
                    return;
                }

                path = file.Path;
            }

            if (path is null)
            {
                return;
            }

            var duration = await ReadPreviewDurationAsync(path);
            bool sameVideo = string.Equals(path, game.PreviewPath, StringComparison.OrdinalIgnoreCase);
            var timing = await AskPreviewTimingAsync(
                sameVideo ? game.PreviewStartMilliseconds : 0,
                sameVideo ? game.PreviewEndMilliseconds : null,
                duration);
            if (timing is null)
            {
                return;
            }

            var updatedGame = game with
            {
                PreviewPath = path,
                PreviewStartMilliseconds = timing.Value.Start,
                PreviewEndMilliseconds = timing.Value.End
            };
            await GameLibrary.SaveAsync(updatedGame);
            _games[_games.IndexOf(game)] = updatedGame;
            Games.SelectedItem = updatedGame;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            ShowError("Could not save the preview", ex);
        }
        finally
        {
            SetEditing(false);
        }
    }

    private static async Task<long?> ReadPreviewDurationAsync(string path)
    {
        try
        {
            using var vlc = new LibVLC();
            using var media = new Media(vlc, path, FromType.FromPath);
            await media.Parse(timeout: 2000);
            // Disposal must run outside the native parsing callback.
            await Task.Yield();
            return media.Duration > 0 ? media.Duration : null;
        }
        catch (VLCException)
        {
            return null;
        }
    }

    private async Task<(long Start, long? End)?> AskPreviewTimingAsync(long start, long? end, long? duration)
    {
        var startBox = new TextBox { Header = "Start time", Text = FormatPreviewTime(start) };
        var endBox = new TextBox
        {
            Header = "End time",
            PlaceholderText = "End of video",
            Text = end is long endTime ? FormatPreviewTime(endTime) : string.Empty
        };
        var validation = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var content = new StackPanel { Spacing = 8 };
        if (duration is long videoDuration)
        {
            content.Children.Add(new TextBlock { Text = $"Video length {FormatPreviewTime(videoDuration)}" });
        }

        content.Children.Add(new TextBlock
        {
            Text = "Use m:ss or h:mm:ss. Leave the end time blank to play to the end of the video.",
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(startBox);
        content.Children.Add(endBox);
        content.Children.Add(validation);
        var dialog = new ContentDialog
        {
            Title = "Set preview timing",
            Content = content,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        (long Start, long? End)? timing = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var startTime = ParsePreviewTime(startBox.Text);
            bool playToEnd = string.IsNullOrWhiteSpace(endBox.Text);
            var endTime = playToEnd ? null : ParsePreviewTime(endBox.Text);
            string? error = null;
            if (startTime is null || (!playToEnd && endTime is null))
            {
                error = "Enter a valid time in m:ss or h:mm:ss.";
            }
            else if (endTime <= startTime)
            {
                error = "The end time must be after the start time.";
            }
            else if (startTime >= duration || endTime > duration)
            {
                error = "The selected times must be within the video.";
            }

            if (error is not null)
            {
                validation.Message = error;
                validation.IsOpen = true;
                args.Cancel = true;
                return;
            }

            timing = (startTime!.Value, endTime);
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary ? timing : null;
    }

    private static long? ParsePreviewTime(string text)
    {
        var value = text.Trim();
        if (TimeSpan.TryParseExact(value, [@"m\:ss", @"m\:ss\.FFF"], CultureInfo.InvariantCulture, out var time) ||
            (value.Count(character => character == ':') == 2 &&
                TimeSpan.TryParseExact(value, "c", CultureInfo.InvariantCulture, out time) && time >= TimeSpan.Zero))
        {
            return time.Ticks / TimeSpan.TicksPerMillisecond;
        }

        return null;
    }

    private static string FormatPreviewTime(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(milliseconds);
        var format = time.TotalHours < 1 ? @"m\:ss\.fff" : "c";
        var text = time.ToString(format, CultureInfo.InvariantCulture);
        return format != "c" || time.Milliseconds != 0 ? text.TrimEnd('0').TrimEnd('.') : text;
    }

    private void Games_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.Item is GameEntry game)
        {
            AutomationProperties.SetName(e.ItemContainer, game.Name);
        }
    }

    private void Games_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var game = Games.SelectedItem as GameEntry;
        SelectedGameName.Text = game?.Name ?? "Game preview";
        var previewName = Path.GetFileName(game?.PreviewPath);
        if (previewName is not null &&
            game is { PreviewStartMilliseconds: > 0 } or { PreviewEndMilliseconds: not null })
        {
            var start = FormatPreviewTime(game.PreviewStartMilliseconds);
            var end = game.PreviewEndMilliseconds is long endTime ? FormatPreviewTime(endTime) : "end";
            previewName = $"{start}–{end}  ·  {previewName}";
        }

        SelectedPreviewName.Text = previewName ?? string.Empty;
        SelectedPreviewName.Visibility = previewName is null ? Visibility.Collapsed : Visibility.Visible;
        ChoosePreviewButton.Content = game?.PreviewPath is null ? "Choose preview" : "Replace preview";
        UpdateGameButtons();
        PlaySelectedPreview(resetAudio: true);
    }

    private void PreviewView_Initialized(object? sender, InitializedEventArgs e)
    {
        if (_vlc is not null)
        {
            return;
        }

        try
        {
            _vlc = new LibVLC([.. e.SwapChainOptions, "--vout=direct3d11", "--no-video-title-show"]);
        }
        catch (VLCException)
        {
            _previewInitializationFailed = true;
        }

        PlaySelectedPreview();
    }

    private void ReplayPreview_Click(object sender, RoutedEventArgs e) => PlaySelectedPreview();

    private void PlaySelectedPreview(bool resetAudio = false)
    {
        StopPreview();
        ReplayPreviewButton.IsEnabled = false;
        PreviewAudioButton.IsEnabled = false;
        if (resetAudio)
        {
            PreviewAudioButton.IsChecked = Games.SelectedItem is GameEntry { PreviewPath: not null };
        }

        if (Games.SelectedItem is not GameEntry game)
        {
            ShowPreviewMessage("Add a game to get started.");
            return;
        }

        if (game.PreviewPath is null)
        {
            ShowPreviewMessage("Choose a video from your device for this game.");
            return;
        }

        if (!File.Exists(game.PreviewPath))
        {
            ShowPreviewMessage("The preview file is missing. Choose a replacement to play a video.");
            return;
        }

        if (_vlc is null)
        {
            ShowPreviewMessage(_previewInitializationFailed
                ? "The video player could not start."
                : "Starting the video player…");
            if (PreviewView is null)
            {
                FindName(nameof(PreviewView));
            }

            return;
        }

        ShowPreviewMessage("Loading preview…");
        try
        {
            var player = new MediaPlayer(_vlc)
            {
                EnableHardwareDecoding = true,
                Mute = PreviewAudioButton.IsChecked != true
            };
            _player = player;
            player.Playing += (_, _) => UpdatePreview(player, () =>
            {
                PreviewOverlay.Visibility = Visibility.Collapsed;
                PreviewAudioButton.IsEnabled = true;
            });
            player.EndReached += (_, _) => UpdatePreview(player, () =>
            {
                // Setting the media again starts a fresh input on the same player.
                using var currentMedia = player.Media;
                if (currentMedia is null || !player.Play(currentMedia))
                {
                    ShowPreviewPlaybackError();
                }
            });
            player.EncounteredError += (_, _) => UpdatePreview(player, ShowPreviewPlaybackError);
            using var media = new Media(_vlc, game.PreviewPath, FromType.FromPath);
            if (game.PreviewStartMilliseconds > 0)
            {
                media.AddOption(FormattableString.Invariant($":start-time={game.PreviewStartMilliseconds / 1000m}"));
            }

            if (game.PreviewEndMilliseconds is long endTime)
            {
                media.AddOption(FormattableString.Invariant($":stop-time={endTime / 1000m}"));
            }

            if (!player.Play(media))
            {
                ShowPreviewPlaybackError();
                return;
            }

            ReplayPreviewButton.IsEnabled = true;
        }
        catch (VLCException)
        {
            ShowPreviewPlaybackError();
        }
    }

    private void ShowPreviewPlaybackError()
    {
        StopPreview();
        PreviewAudioButton.IsEnabled = false;
        ShowPreviewMessage("This video could not be played. Choose another preview.");
    }

    private void UpdatePreview(MediaPlayer player, Action update)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ReferenceEquals(player, _player))
            {
                update();
            }
        });
    }

    private void PreviewAudio_Changed(object sender, RoutedEventArgs e)
    {
        if (_player is not null)
        {
            _player.Mute = PreviewAudioButton.IsChecked != true;
        }
    }

    private void PlayGame_Click(object sender, RoutedEventArgs e)
    {
        if (Games.SelectedItem is not GameEntry game)
        {
            return;
        }

        LibraryStatus.IsOpen = false;
        if (!File.Exists(game.ExecutablePath))
        {
            LibraryStatus.Title = "Game executable is missing";
            LibraryStatus.Message = game.ExecutablePath;
            LibraryStatus.IsOpen = true;
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(game.ExecutablePath)
            {
                WorkingDirectory = Path.GetDirectoryName(game.ExecutablePath),
                UseShellExecute = true
            });

            if (_player is not null)
            {
                StopPreview();
                PreviewAudioButton.IsEnabled = false;
                ShowPreviewMessage("Select Replay to watch the preview again.");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            ShowError("Could not start the game", ex);
        }
    }

    internal void ClosePreview()
    {
        StopPreview();
        _vlc?.Dispose();
        _vlc = null;
        if (PreviewView is not null)
        {
            UnloadObject(PreviewView);
        }
    }

    private void StopPreview()
    {
        if (_player is not MediaPlayer player)
        {
            return;
        }

        _player = null;
        player.Stop();
        player.Dispose();
    }

    private void ShowPreviewMessage(string message)
    {
        PreviewMessage.Text = message;
        PreviewOverlay.Visibility = Visibility.Visible;
    }

    private void SetEditing(bool isEditing)
    {
        _isEditing = isEditing;
        AddGameButton.IsEnabled = !isEditing;
        Games.IsEnabled = !isEditing;
        UpdateGameButtons();
    }

    private void UpdateGameButtons()
    {
        bool canAct = !_isEditing && Games.SelectedItem is GameEntry;
        ChoosePreviewButton.IsEnabled = canAct;
        EditPreviewTimingButton.IsEnabled = !_isEditing && Games.SelectedItem is GameEntry { PreviewPath: not null };
        PlayGameButton.IsEnabled = canAct;
    }

    private void ShowError(string title, Exception exception)
    {
        LibraryStatus.Title = title;
        LibraryStatus.Message = exception.Message;
        LibraryStatus.IsOpen = true;
    }
}
