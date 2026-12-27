using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Wallpaper.Core;

namespace Wallpaper.App;

/// <summary>What the window was opened with.</summary>
internal sealed record SettingsView(
    Settings Settings,
    IReadOnlyList<(string Id, string Name)> Sources,
    bool StartAtLogin,
    bool CanUpdate,
    string? Notice);

internal sealed class SettingsWindow : Window
{
    private readonly ComboBox _source = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _npsKey = new() { PasswordChar = '\u2022', PlaceholderText = "Only needed for the National Park Service" };
    private readonly TextBox _folder = new() { PlaceholderText = "Pictures/Wallpaper.Switcher Photos" };
    private readonly CheckBox _autoUpdate = new() { Content = "Update automatically" };
    private readonly CheckBox _startAtLogin = new() { Content = "Start at login" };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.OrangeRed };

    /// <param name="save">Saves the edited settings and returns what went wrong, or null.</param>
    public SettingsWindow(SettingsView view, Func<Settings, bool, Task<string?>> save)
    {
        Title = "Wallpaper Switcher Settings";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var settings = view.Settings;
        _source.ItemsSource = view.Sources.Select(s => s.Name).ToList();
        _source.SelectedIndex = Math.Max(0, view.Sources.ToList().FindIndex(s => s.Id.Equals(settings.Source, StringComparison.OrdinalIgnoreCase)));
        _npsKey.Text = settings.NpsApiKey;
        _folder.Text = settings.PhotoFolder;
        _autoUpdate.IsChecked = settings.AutoUpdate;
        _autoUpdate.IsVisible = view.CanUpdate;
        _startAtLogin.IsChecked = view.StartAtLogin;
        _message.Text = view.Notice;

        var showKey = new CheckBox { Content = "Show" };
        showKey.IsCheckedChanged += (_, _) => _npsKey.PasswordChar = showKey.IsChecked == true ? '\0' : '\u2022';

        var getKey = new HyperlinkButton
        {
            Content = "Get a free key from nps.gov",
            NavigateUri = new Uri("https://www.nps.gov/subjects/developer/get-started.htm"),
            Padding = new Thickness(0),
        };

        var browse = new Button { Content = "Choose..." };
        browse.Click += async (_, _) => await ChooseFolderAsync();

        var cancel = new Button { Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => Close();

        var apply = new Button { Content = "Save", IsDefault = true };
        apply.Click += async (_, _) =>
        {
            var edited = settings with
            {
                Source = view.Sources[_source.SelectedIndex].Id,
                NpsApiKey = _npsKey.Text ?? "",
                PhotoFolder = _folder.Text ?? "",
                AutoUpdate = _autoUpdate.IsChecked == true,
            };
            apply.IsEnabled = false;
            _message.Text = await save(edited, _startAtLogin.IsChecked == true);
            apply.IsEnabled = true;
            if (string.IsNullOrEmpty(_message.Text))
            {
                Close();
            }
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, apply },
        };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 6,
            Children =
            {
                Label("Photo source"), _source,
                Label("National Park Service key"), Beside(_npsKey, showKey), getKey,
                Label("Photo folder"), Beside(_folder, browse),
                _startAtLogin, _autoUpdate, _message, buttons,
            },
        };
    }

    private static TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 6, 0, 0) };

    private static Grid Beside(Control main, Control extra)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(extra, 1);
        grid.Children.Add(main);
        grid.Children.Add(extra);
        return grid;
    }

    private async Task ChooseFolderAsync()
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose your photo folder" });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            {
                _folder.Text = path;
            }
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError(e.ToString());
            _message.Text = "Couldn't open the folder picker. Type the path instead.";
        }
    }
}
