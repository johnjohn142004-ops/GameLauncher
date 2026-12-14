using Microsoft.UI;
using Microsoft.UI.Xaml;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace GameLauncher
{
    /// <summary>
    /// The application window. This hosts a Frame that displays pages. Add your
    /// UI and logic to MainPage.xaml / MainPage.xaml.cs instead of here so you
    /// can use Page features such as navigation events and the Loaded lifecycle.
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
            AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
            AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            AppWindow.TitleBar.ButtonForegroundColor = Colors.White;

            RootFrame.Navigate(typeof(MainPage), AppWindow.Id);
            WindowLayout.Loaded += (_, _) =>
            {
                WindowLayout.XamlRoot.Changed += (_, _) => UpdateTitleBar();
                UpdateTitleBar();
            };
            AppWindow.Closing += (_, _) => (RootFrame.Content as MainPage)?.ClosePreview();
        }

        private void UpdateTitleBar()
        {
            double captionWidth = AppWindow.TitleBar.RightInset / WindowLayout.XamlRoot.RasterizationScale;
            if (RootFrame.Content is MainPage page)
            {
                page.SetCaptionInset(captionWidth);
            }

            // The audio toggle sits between the drag region and the caption buttons.
            double audioSpace = WindowLayout.ActualWidth < MainPage.CompactHeaderWidth ? 56 : 198;
            AppTitleBar.Margin = new Thickness(0, 0, captionWidth + audioSpace, 0);
        }
    }
}
