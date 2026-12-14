using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using LibVLCSharp.Platforms.Windows;
using LibVLCSharp.Shared;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Windows.Storage.Pickers;
using Windows.Graphics.Imaging;
using Color = Windows.UI.Color;
using VirtualKey = Windows.System.VirtualKey;

namespace GameLauncher;

public sealed record LauncherCard(string Name, GameEntry Game)
{
    public ImageSource? CardArtwork { get; init; }
    public ImageSource? HeroArtwork { get; init; }
    public ImageSource? GameIcon { get; init; }
    public Brush? CardBackdrop { get; init; }
    public Color? ThemeAccent { get; init; }
    public bool UseLightIconPlate { get; init; }
    public bool HasCardArtwork => CardArtwork is not null;
    public bool ShowsIconArtwork => CardArtwork is null;
    public bool ShowGameIconPlaceholder => GameIcon is null;
}

public sealed partial class MainPage : Page
{
    internal const double CompactHeaderWidth = 520;
    private const double ReferenceWidth = 1672;
    private const double CardGap = 16;
    private const int CoverDecodeWidth = 1024;
    private const int HeroDecodeWidth = 2048;

    private readonly ObservableCollection<LauncherCard> _cards = [];
    private readonly GameExitMonitor _gameExitMonitor = new();
    private WindowId _windowId;
    private LibVLC? _vlc;
    private MediaPlayer? _player;
    private ScrollViewer? _libraryScrollViewer;
    private long _scrollableWidthToken;
    private bool _previewInitializationFailed;
    private bool _isEditing = true;
    private double _captionInset;
    private string? _previewName;

    public MainPage()
    {
        InitializeComponent();
        Games.ItemsSource = _cards;
        Loaded += LoadLibrary;
    }

    internal void SetCaptionInset(double inset)
    {
        _captionInset = inset;
        UpdateLayoutMetrics();
    }

    private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateLayoutMetrics();

    private void Games_Loaded(object sender, RoutedEventArgs e)
    {
        Games.ApplyTemplate();
        _libraryScrollViewer = FindScrollViewer(Games);
        if (_libraryScrollViewer is { } viewer)
        {
            viewer.ViewChanged += LibraryScroll_ViewChanged;
            _scrollableWidthToken = viewer.RegisterPropertyChangedCallback(ScrollViewer.ScrollableWidthProperty,
                (_, _) => UpdateLibraryArrows());
        }

        UpdateLayoutMetrics();
        UpdateLibraryArrows();
    }

    private void Games_Unloaded(object sender, RoutedEventArgs e)
    {
        if (_libraryScrollViewer is { } viewer)
        {
            viewer.ViewChanged -= LibraryScroll_ViewChanged;
            viewer.UnregisterPropertyChangedCallback(ScrollViewer.ScrollableWidthProperty, _scrollableWidthToken);
            _libraryScrollViewer = null;
        }
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer)
        {
            return viewer;
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(root, index)) is { } childViewer)
            {
                return childViewer;
            }
        }

        return null;
    }

    private void LibraryScroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => UpdateLibraryArrows();

    private void UpdateLibraryArrows()
    {
        double offset = _libraryScrollViewer?.HorizontalOffset ?? 0;
        double limit = _libraryScrollViewer?.ScrollableWidth ?? 0;
        bool canGoBack = offset > 1;
        bool canGoForward = offset < limit - 1;
        bool moveFocus = (!canGoBack && PreviousGamesButton.FocusState == FocusState.Keyboard) ||
            (!canGoForward && NextGamesButton.FocusState == FocusState.Keyboard);

        PreviousGamesButton.Visibility = canGoBack ? Visibility.Visible : Visibility.Collapsed;
        NextGamesButton.Visibility = canGoForward ? Visibility.Visible : Visibility.Collapsed;

        if (moveFocus)
        {
            Control focusTarget = canGoBack ? PreviousGamesButton : canGoForward ? NextGamesButton : Games;
            focusTarget.Focus(FocusState.Keyboard);
        }
    }

    private void PreviousGames_Click(object sender, RoutedEventArgs e) => ScrollLibrary(-1);

    private void NextGames_Click(object sender, RoutedEventArgs e) => ScrollLibrary(1);

    private void ScrollLibrary(int direction)
    {
        if (_libraryScrollViewer is not { } viewer)
        {
            return;
        }

        double step = viewer.ViewportWidth;
        if (Games.ItemsPanelRoot is ItemsWrapGrid { ItemWidth: > 0 } panel)
        {
            step = Math.Max(1, Math.Floor(step / panel.ItemWidth)) * panel.ItemWidth;
        }

        double offset = Math.Clamp(viewer.HorizontalOffset + direction * step, 0, viewer.ScrollableWidth);
        viewer.ChangeView(offset, null, null);
    }

    private void UpdateLayoutMetrics()
    {
        double width = Viewport.ActualWidth;
        if (width <= 0)
        {
            return;
        }

        double scale = Math.Clamp(width / ReferenceWidth, 0.56, 1.3);
        double gutter = Math.Max(14, width * 45 / ReferenceWidth);
        double bottom = 36 * scale;
        double contentWidth = Math.Max(0, width - 2 * gutter);
        double cardWidth = Math.Max(208, (contentWidth - 2 * CardGap) / 3);
        double cardHeight = cardWidth * 204 / 514;
        double height = Math.Max(Viewport.ActualHeight, cardHeight + 440 * scale);

        Stage.Height = height;
        LauncherLayout.Margin = new Thickness(gutter, 0, gutter, bottom);
        HeroMedia.Height = height - bottom - cardHeight - 36 * scale;

        Header.Height = Math.Max(36, 54 * scale);
        Header.Margin = new Thickness(0, 18 * scale, 0, 0);
        Brand.Spacing = 19 * scale;
        BrandMark.Width = 42 * scale;
        BrandMark.Height = 40 * scale;
        BrandName.FontSize = 36 * scale;
        PreviewAudioButton.Margin = new Thickness(0, 0, Math.Max(0, _captionInset - gutter), 0);
        PreviewAudioIcon.FontSize = Math.Max(16, 27 * scale);
        PreviewAudioLabel.FontSize = Math.Max(13, 21 * scale);
        PreviewAudioLabel.Visibility = width < CompactHeaderWidth ? Visibility.Collapsed : Visibility.Visible;

        GameActionButton.Margin = new Thickness(0, 0, 0, 65 * scale);
        GameActionButton.Width = Math.Min(contentWidth, 319 * scale);
        GameActionButton.Height = 81 * scale;
        GameActionContent.Spacing = 20 * scale;
        GameActionIcon.FontSize = 32 * scale;
        GameActionLabel.FontSize = 37 * scale;
        PreviewMessage.Margin = new Thickness(0, 0, 0, 16 * scale);

        LibraryPanel.RowSpacing = 12 * scale;
        LibraryHeader.MinHeight = Math.Max(32, 42 * scale);
        LibraryHeading.FontSize = 32 * scale;
        Games.Height = cardHeight;
        Games.Margin = new Thickness(0, 0, -CardGap, 0);
        if (Games.ItemsPanelRoot is ItemsWrapGrid itemsPanel)
        {
            itemsPanel.ItemWidth = cardWidth + CardGap;
            itemsPanel.ItemHeight = cardHeight;
        }

        LibraryStatus.Margin = new Thickness(gutter, 0, gutter, bottom);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _windowId = (WindowId)e.Parameter;
    }

    private async void LoadLibrary(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadLibrary;
        Guid? lastPlayedGame = null;
        try
        {
            ReturnAfterPlayingOption.IsChecked = LauncherPreferences.LoadReturnAfterPlaying();
            lastPlayedGame = LauncherPreferences.LoadLastPlayedGame();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not load launcher settings", ex);
        }

        try
        {
            foreach (var game in await GameLibrary.LoadAsync())
            {
                _cards.Add(await LoadGameCardAsync(game));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ShowError("Could not load the library", ex);
        }
        finally
        {
            var lastPlayedCard = lastPlayedGame is Guid id ? _cards.FirstOrDefault(card => card.Game.Id == id) : null;
            Games.SelectedItem = lastPlayedCard ?? _cards.FirstOrDefault();
            SetEditing(false);
            if (lastPlayedCard is not null)
            {
                Games.ScrollIntoView(lastPlayedCard);
            }

            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, FocusLibraryOnStartup);
        }
    }

    private void FocusLibraryOnStartup()
    {
        if (XamlRoot is not { } root || FocusManager.GetFocusedElement(root) is not null)
        {
            return;
        }

        if (Games.SelectedItem is not LauncherCard card ||
            Games.ContainerFromItem(card) is not GridViewItem container || !container.Focus(FocusState.Programmatic))
        {
            GameActionButton.Focus(FocusState.Programmatic);
        }
    }

    private static async Task<LauncherCard> LoadGameCardAsync(GameEntry game)
    {
        var iconTask = Task.Run(() => ExecutableIcon.ReadPixels(game.ExecutablePath));
        var cover = await ReadSavedArtworkAsync(game.CoverArtworkPath, CoverDecodeWidth);
        var card = new LauncherCard(game.Name, game);
        var pixels = await iconTask;
        if (pixels is null)
        {
            return WithArtwork(card, cover);
        }

        var (accent, lightPlate) = LauncherTheme.ReadIconColors(pixels);
        if (accent is null)
        {
            return WithArtwork(card, cover);
        }

        var icon = new WriteableBitmap(ExecutableIcon.Size, ExecutableIcon.Size);
        using (var buffer = icon.PixelBuffer.AsStream())
        {
            buffer.Write(pixels);
        }

        icon.Invalidate();
        return WithArtwork(card with { GameIcon = icon, ThemeAccent = accent, UseLightIconPlate = lightPlate }, cover);
    }

    private static LauncherCard WithArtwork(LauncherCard card, ImageSource? customCover = null)
    {
        if (customCover is not null)
        {
            return card with { CardArtwork = customCover, HeroArtwork = customCover, CardBackdrop = null };
        }

        var artwork = (card.Game.DefaultArtworkName ?? card.Name).ToUpperInvariant() switch
        {
            "NIGHT RELAY" => "NightRelay",
            "EMBER COAST" => "EmberCoast",
            "LAST ORBIT" => "LastOrbit",
            _ => null
        };
        var cardArtwork = artwork is null ? null : new BitmapImage(new Uri($"ms-appx:///Assets/{artwork}Card.png"));
        var heroArtwork = artwork == "NightRelay"
            ? new BitmapImage(new Uri("ms-appx:///Assets/NightRelayHero.png"))
            : cardArtwork;
        var backdrop = cardArtwork is null ? LauncherTheme.CreateCardBackdrop(card.ThemeAccent) : null;
        return card with { CardArtwork = cardArtwork, HeroArtwork = heroArtwork, CardBackdrop = backdrop };
    }

    private async void AddGame_Click(object sender, RoutedEventArgs e) => await AddGameAsync();

    private async Task AddGameAsync()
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

            var existingCard = _cards.FirstOrDefault(card =>
                string.Equals(card.Game.ExecutablePath, file.Path, StringComparison.OrdinalIgnoreCase));
            if (existingCard is not null)
            {
                Games.SelectedItem = existingCard;
                Games.ScrollIntoView(existingCard);
                return;
            }

            var name = await AskGameNameAsync("Add game", Path.GetFileNameWithoutExtension(file.Path), "Add");
            if (name is null)
            {
                return;
            }

            var game = new GameEntry(Guid.NewGuid(), name, file.Path, null);
            await GameLibrary.SaveAsync(game);
            var card = await LoadGameCardAsync(game);
            _cards.Add(card);
            Games.SelectedItem = card;
            Games.ScrollIntoView(card);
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

    private async void RenameGame_Click(object sender, RoutedEventArgs e)
    {
        if (Games.SelectedItem is not LauncherCard { Game: { } game } card)
        {
            return;
        }

        SetEditing(true);
        LibraryStatus.IsOpen = false;
        try
        {
            var name = await AskGameNameAsync("Rename game", game.Name, "Save");
            if (name is null || name == game.Name)
            {
                return;
            }

            var renamedGame = game with
            {
                Name = name,
                DefaultArtworkName = game.DefaultArtworkName ?? game.Name
            };
            await SaveCardAsync(card, card with { Name = name, Game = renamedGame });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not rename the game", ex);
        }
        finally
        {
            SetEditing(false);
        }
    }

    private async Task<string?> AskGameNameAsync(string title, string initialName, string confirmButton)
    {
        var nameBox = new TextBox { Header = "Game name", Text = initialName };
        var dialog = new ContentDialog
        {
            Title = title,
            Content = nameBox,
            PrimaryButtonText = confirmButton,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
            IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(initialName)
        };
        nameBox.Loaded += (_, _) => nameBox.SelectAll();
        nameBox.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(nameBox.Text);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? nameBox.Text.Trim() : null;
    }

    private async void RemoveGame_Click(object sender, RoutedEventArgs e)
    {
        if (_isEditing || Games.SelectedItem is not LauncherCard { Game: { } game })
        {
            return;
        }

        int index = Games.SelectedIndex;
        SetEditing(true);
        LibraryStatus.IsOpen = false;
        try
        {
            var dialog = new ContentDialog
            {
                Title = "Remove game",
                Content = new TextBlock
                {
                    Text = $"Remove \"{game.Name}\" from your library? The game and its files will stay on your computer.",
                    TextWrapping = TextWrapping.Wrap
                },
                PrimaryButtonText = "Remove",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }

            GameLibrary.Remove(game.Id);
            _cards.RemoveAt(index);
            var nextCard = _cards.Count == 0 ? null : _cards[Math.Min(index, _cards.Count - 1)];
            Games.SelectedItem = nextCard;
            if (nextCard is not null)
            {
                Games.ScrollIntoView(nextCard);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not remove the game", ex);
        }
        finally
        {
            SetEditing(false);
        }
    }

    private async void ChooseCover_Click(object sender, RoutedEventArgs e) => await ChooseArtworkAsync(isCover: true);

    private async void ChooseHero_Click(object sender, RoutedEventArgs e) => await ChooseArtworkAsync(isCover: false);

    private async Task ChooseArtworkAsync(bool isCover)
    {
        if (Games.SelectedItem is not LauncherCard { Game: { } game } card)
        {
            return;
        }

        SetEditing(true);
        LibraryStatus.IsOpen = false;
        try
        {
            var picker = new FileOpenPicker(_windowId)
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary
            };
            foreach (var extension in new[] { ".png", ".jpg", ".jpeg", ".bmp" })
            {
                picker.FileTypeFilter.Add(extension);
            }

            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return;
            }

            var image = await DecodeArtworkAsync(file.Path, isCover ? CoverDecodeWidth : HeroDecodeWidth);
            var updatedCard = isCover
                ? WithArtwork(card with { Game = game with { CoverArtworkPath = file.Path } }, image)
                : card with { Game = game with { HeroArtworkPath = file.Path } };
            await SaveCardAsync(card, updatedCard);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            ShowError("Could not set the artwork", ex);
        }
        finally
        {
            SetEditing(false);
        }
    }

    private async void ResetArtwork_Click(object sender, RoutedEventArgs e)
    {
        if (Games.SelectedItem is not LauncherCard { Game: { } game } card)
        {
            return;
        }

        SetEditing(true);
        LibraryStatus.IsOpen = false;
        try
        {
            var updatedGame = game with { CoverArtworkPath = null, HeroArtworkPath = null };
            await SaveCardAsync(card, WithArtwork(card with { Game = updatedGame }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not reset the artwork", ex);
        }
        finally
        {
            SetEditing(false);
        }
    }

    private static async Task<BitmapImage> DecodeArtworkAsync(string path, int maxPixels)
    {
        using var file = File.OpenRead(path);
        using var stream = file.AsRandomAccessStream();
        var dimensions = await BitmapDecoder.CreateAsync(stream);
        var image = new BitmapImage();
        if (dimensions.OrientedPixelWidth >= dimensions.OrientedPixelHeight && dimensions.OrientedPixelWidth > maxPixels)
        {
            image.DecodePixelWidth = maxPixels;
        }
        else if (dimensions.OrientedPixelHeight > maxPixels)
        {
            image.DecodePixelHeight = maxPixels;
        }

        stream.Seek(0);
        await image.SetSourceAsync(stream);
        return image;
    }

    private static async Task<BitmapImage?> ReadSavedArtworkAsync(string? path, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return await DecodeArtworkAsync(path, decodeWidth);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            return null;
        }
    }

    private async Task SaveCardAsync(LauncherCard card, LauncherCard updatedCard)
    {
        await GameLibrary.SaveAsync(updatedCard.Game);
        _cards[_cards.IndexOf(card)] = updatedCard;
        Games.SelectedItem = updatedCard;
    }

    private async void ChoosePreview_Click(object sender, RoutedEventArgs e) =>
        await ChangePreviewAsync(chooseFile: true);

    private async void EditPreviewTiming_Click(object sender, RoutedEventArgs e) =>
        await ChangePreviewAsync(chooseFile: false);

    private async Task ChangePreviewAsync(bool chooseFile)
    {
        if (Games.SelectedItem is not LauncherCard { Game: { } game } card)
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
            await SaveCardAsync(card, card with { Game = updatedGame });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            ShowError("Could not save the trailer", ex);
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
            Title = "Set trailer timing",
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
        if (!e.InRecycleQueue && e.Item is LauncherCard card)
        {
            AutomationProperties.SetName(e.ItemContainer, card.Name);
        }
    }

    private void Games_ItemClick(object sender, ItemClickEventArgs e) => Games.SelectedItem = e.ClickedItem;

    private async void Games_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // WinUI reports a controller's accept button as Space and retains its identity in OriginalKey.
        bool activatesCard = e.Key == VirtualKey.Enter || e.OriginalKey is VirtualKey.GamepadA or VirtualKey.NavigationAccept;
        if (_isEditing || !activatesCard || XamlRoot is not { } root ||
            FindGameContainer(FocusManager.GetFocusedElement(root) as DependencyObject) is not { } container ||
            Games.ItemFromContainer(container) is not LauncherCard card)
        {
            return;
        }

        e.Handled = true;
        if (!e.KeyStatus.WasKeyDown)
        {
            await LaunchGameAsync(card.Game);
        }
    }

    private GridViewItem? FindGameContainer(DependencyObject? element)
    {
        while (element is not null && element != Games && element is not GridViewItem)
        {
            element = VisualTreeHelper.GetParent(element);
        }

        return element as GridViewItem;
    }

    private void Games_ContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (_isEditing)
        {
            return;
        }

        var container = FindGameContainer(e.OriginalSource as DependencyObject);
        if (container is null && !e.TryGetPosition(Games, out _) && XamlRoot is { } root)
        {
            container = FindGameContainer(FocusManager.GetFocusedElement(root) as DependencyObject);
        }

        if (container is null || Games.ItemFromContainer(container) is not LauncherCard card)
        {
            return;
        }

        Games.SelectedItem = card;
        e.Handled = true;
        var options = new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        if (e.TryGetPosition(container, out var position))
        {
            options.Placement = FlyoutPlacementMode.Auto;
            options.Position = position;
        }

        LibraryOptionsMenu.ShowAt(container, options);
    }

    private void Games_ContextCanceled(UIElement sender, RoutedEventArgs e)
    {
        if (LibraryOptionsMenu.Target is GridViewItem)
        {
            LibraryOptionsMenu.Hide();
        }
    }

    private async void Games_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var card = Games.SelectedItem as LauncherCard;
        var game = card?.Game;
        LauncherTheme.Apply(card?.ThemeAccent);
        HeroArtwork.Source = card?.HeroArtwork;
        var previewName = Path.GetFileName(game?.PreviewPath);
        if (previewName is not null &&
            game is { PreviewStartMilliseconds: > 0 } or { PreviewEndMilliseconds: not null })
        {
            var start = FormatPreviewTime(game.PreviewStartMilliseconds);
            var end = game.PreviewEndMilliseconds is long endTime ? FormatPreviewTime(endTime) : "end";
            previewName = $"{start}–{end}  ·  {previewName}";
        }

        _previewName = previewName;
        ToolTipService.SetToolTip(ReplayPreviewButton, _previewName);
        GameActionLabel.Text = game is null ? "Add game" : "Play";
        GameActionIcon.Glyph = game is null ? "\uE710" : "\uE768";
        AutomationProperties.SetName(GameActionButton, game is null ? "Add game" : $"Play {game.Name}");
        ChoosePreviewButton.Text = game?.PreviewPath is null ? "Choose trailer" : "Replace trailer";
        ChooseCoverButton.Text = game?.CoverArtworkPath is null ? "Choose cover image" : "Replace cover image";
        ChooseHeroButton.Text = game?.HeroArtworkPath is null ? "Choose hero image" : "Replace hero image";
        UpdateGameButtons();
        UpdatePreviewAudioLabel();
        PlaySelectedPreview();

        var hero = await ReadSavedArtworkAsync(game?.HeroArtworkPath, HeroDecodeWidth);
        if (hero is not null && ReferenceEquals(card, Games.SelectedItem))
        {
            HeroArtwork.Source = hero;
            HeroScrim.Visibility = Visibility.Visible;
        }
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

    private void PlaySelectedPreview()
    {
        StopPreview();
        ReplayPreviewButton.IsEnabled = false;
        PreviewAudioButton.IsEnabled = false;
        if (Games.SelectedItem is not LauncherCard { Game: { } game })
        {
            ShowPreviewMessage(null);
            return;
        }

        if (game.PreviewPath is null)
        {
            ShowPreviewMessage(null);
            return;
        }

        if (!File.Exists(game.PreviewPath))
        {
            ShowPreviewMessage("The trailer file is missing. Select Replace trailer in Library options.");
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

        ShowPreviewMessage("Loading trailer…");
        PreviewAudioButton.IsEnabled = true;
        try
        {
            var player = new MediaPlayer(_vlc)
            {
                EnableHardwareDecoding = true
            };
            _player = player;
            player.Playing += (_, _) => UpdatePreview(player, () =>
            {
                HeroPoster.Visibility = Visibility.Collapsed;
                HeroScrim.Visibility = Visibility.Visible;
                PreviewMessage.Visibility = Visibility.Collapsed;
            });
            player.EndReached += (_, _) => UpdatePreview(player, () =>
            {
                if (!TryPlayPreviewSegment(player, game, game.PreviewPath))
                {
                    ShowPreviewPlaybackError();
                }
            });
            player.EncounteredError += (_, _) => UpdatePreview(player, ShowPreviewPlaybackError);
            if (!TryPlayPreviewSegment(player, game, game.PreviewPath))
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

    private bool TryPlayPreviewSegment(MediaPlayer player, GameEntry game, string path, long? position = null)
    {
        if (_vlc is null)
        {
            return false;
        }

        try
        {
            using var media = new Media(_vlc, path, FromType.FromPath);
            if (PreviewAudioButton.IsChecked != true)
            {
                // Some audio outputs ignore mute until playback starts.
                media.AddOption(":no-audio");
            }

            long start = game.PreviewStartMilliseconds;
            if (position is long time && time > start && time < (game.PreviewEndMilliseconds ?? long.MaxValue))
            {
                start = time;
            }

            if (start > 0)
            {
                media.AddOption(FormattableString.Invariant($":start-time={start / 1000m}"));
            }

            if (game.PreviewEndMilliseconds is long end)
            {
                media.AddOption(FormattableString.Invariant($":stop-time={end / 1000m}"));
            }

            return player.Play(media);
        }
        catch (VLCException)
        {
            return false;
        }
    }

    private void ShowPreviewPlaybackError()
    {
        StopPreview();
        ShowPreviewMessage("This video could not be played. Select Replace trailer in Library options.");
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
        UpdatePreviewAudioLabel();
        if (_player is { } player && Games.SelectedItem is LauncherCard { Game: { PreviewPath: { } path } game })
        {
            if (!TryPlayPreviewSegment(player, game, path, player.Time))
            {
                ShowPreviewPlaybackError();
            }
        }
        else if (PreviewAudioButton.IsEnabled)
        {
            PlaySelectedPreview();
        }
    }

    private void UpdatePreviewAudioLabel()
    {
        bool audioOn = PreviewAudioButton.IsChecked == true;
        var label = audioOn ? "Trailer audio on" : "Trailer audio off";
        PreviewAudioLabel.Text = label;
        PreviewAudioIcon.Glyph = audioOn ? "\uE767" : "\uE74F";
        AutomationProperties.SetName(PreviewAudioButton, label);
        ToolTipService.SetToolTip(PreviewAudioButton, _previewName is null ? label : $"{label}\n{_previewName}");
    }

    private async void GameAction_Click(object sender, RoutedEventArgs e)
    {
        if (Games.SelectedItem is LauncherCard card)
        {
            await LaunchGameAsync(card.Game);
        }
        else
        {
            await AddGameAsync();
        }
    }

    private void ReturnAfterPlaying_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = ReturnAfterPlayingOption.IsChecked;
        try
        {
            LauncherPreferences.SaveReturnAfterPlaying(enabled);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReturnAfterPlayingOption.IsChecked = !enabled;
            ShowError("Could not save launcher settings", ex);
        }
    }

    private async Task LaunchGameAsync(GameEntry game)
    {
        LibraryStatus.IsOpen = false;
        if (!File.Exists(game.ExecutablePath))
        {
            LibraryStatus.Title = "Game executable is missing";
            LibraryStatus.Message = game.ExecutablePath;
            LibraryStatus.IsOpen = true;
            return;
        }

        Process? process;
        try
        {
            process = Process.Start(new ProcessStartInfo(game.ExecutablePath)
            {
                WorkingDirectory = Path.GetDirectoryName(game.ExecutablePath),
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            ShowError("Could not start the game", ex);
            return;
        }

        _gameExitMonitor.Cancel();
        try
        {
            LauncherPreferences.SaveLastPlayedGame(game.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not remember the last-played game", ex);
        }

        var presenter = AppWindow.GetFromWindowId(_windowId)?.Presenter as OverlappedPresenter;
        bool wasMaximized = presenter?.State == OverlappedPresenterState.Maximized;
        presenter?.Minimize(activateWindow: false);
        var watch = _gameExitMonitor.WatchAsync(process, () => RestoreAfterPlaying(wasMaximized));

        if (_player is not null)
        {
            StopPreview();
            PreviewAudioButton.IsEnabled = false;
            ShowPreviewMessage("Select Replay trailer in Library options to watch it again.");
        }

        try
        {
            await watch;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            if (ReturnAfterPlayingOption.IsChecked)
            {
                ShowError("Could not watch for the game to close", ex);
            }
        }
    }

    private void RestoreAfterPlaying(bool wasMaximized)
    {
        if (!ReturnAfterPlayingOption.IsChecked ||
            AppWindow.GetFromWindowId(_windowId)?.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            return;
        }

        if (wasMaximized)
        {
            presenter.Maximize();
        }
        else
        {
            presenter.Restore(activateWindow: true);
        }
    }

    internal void ClosePreview()
    {
        _gameExitMonitor.Cancel();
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

    private void ShowPreviewMessage(string? message)
    {
        var card = Games.SelectedItem as LauncherCard;
        HeroPoster.Visibility = Visibility.Visible;
        bool usesShadedPoster = card is { HeroArtwork: { } poster } &&
            !ReferenceEquals(poster, card.CardArtwork) && ReferenceEquals(poster, HeroArtwork.Source);
        HeroScrim.Visibility = usesShadedPoster ? Visibility.Collapsed : Visibility.Visible;
        PreviewMessage.Text = message ?? string.Empty;
        PreviewMessage.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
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
        var card = Games.SelectedItem as LauncherCard;
        var game = card?.Game;
        LibraryOptionsButton.IsEnabled = !_isEditing && game is not null;
        LibraryOptionsButton.Visibility = game is null ? Visibility.Collapsed : Visibility.Visible;
        EditPreviewTimingButton.IsEnabled = !_isEditing && game?.PreviewPath is not null;
        ResetArtworkButton.IsEnabled = !_isEditing && game is { CoverArtworkPath: not null } or { HeroArtworkPath: not null };
        GameActionButton.IsEnabled = !_isEditing;
    }

    private void ShowError(string title, Exception exception)
    {
        LibraryStatus.Title = title;
        LibraryStatus.Message = exception.Message;
        LibraryStatus.IsOpen = true;
    }
}
