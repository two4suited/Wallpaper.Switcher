using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

/// <summary>What the window can do with the picture files.</summary>
internal sealed record PictureActions(
    Func<int?, bool, Task<Cleanup>> Find,
    Func<Cleanup, Task<int>> Delete,
    Action OpenFavorites,
    Func<Task<int>> ClearHidden);

internal sealed class SettingsWindow : Window
{
    private readonly List<(string Id, CheckBox Box)> _sources = [];
    private readonly UniformGrid _sourceGrid = new() { Columns = 2 };
    private readonly ComboBox _fill = new()
    {
        ItemsSource = new[] { "Fit the whole picture", "Fill the screen (crops the edges)" },
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    private readonly CheckBox _perDisplay = new() { Content = "Show a different picture on each display" };
    private readonly List<int> _changeChoices = [.. ChangeSchedule.Choices];
    private readonly ComboBox _change = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _npsKey = new() { PasswordChar = '\u2022', PlaceholderText = "Only needed for the National Park Service" };
    private readonly TextBox _folder = new() { PlaceholderText = "Pictures/Wallpaper.Switcher Photos" };
    private readonly CheckBox _autoUpdate = new() { Content = "Update automatically" };
    private readonly CheckBox _startAtLogin = new() { Content = "Start at login" };
    private readonly List<int> _cleanupChoices = [7, 30, 0];
    private readonly ComboBox _cleanup = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly WrapPanel _deleteRow = new() { Orientation = Orientation.Horizontal };

    private readonly CheckBox _favorites = new() { Content = "Delete saved favorites too" };
    private readonly TextBlock _cleaned = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.OrangeRed };

    /// <param name="save">Saves the edited settings and returns what went wrong, or null.</param>
    /// <param name="uninstall">Removes the app and returns what went wrong, or null; not given where there is none.</param>
    public SettingsWindow(SettingsView view, Func<Settings, bool, Task<string?>> save, PictureActions pictures,
        Func<string?>? uninstall)
    {
        Title = "Wallpaper Switcher Settings";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var settings = view.Settings;
        var chosen = settings.SourceIds;
        foreach (var (id, name) in view.Sources)
        {
            var box = new CheckBox { Content = name, IsChecked = chosen.Contains(id, StringComparer.OrdinalIgnoreCase) };
            _sources.Add((id, box));
            _sourceGrid.Children.Add(box);
        }

        // Settings naming no known source show the first, which is the one in use.
        if (_sources.All(s => s.Box.IsChecked != true))
        {
            _sources[0].Box.IsChecked = true;
        }

        _fill.SelectedIndex = settings.FillScreen ? 1 : 0;
        _perDisplay.IsChecked = settings.PicturePerDisplay;
        // A number typed into the file gets its own entry, so it is shown as it is.
        var hours = new ChangeSchedule(settings.ChangeHours).Hours;
        if (!_changeChoices.Contains(hours))
        {
            _changeChoices.Add(hours);
        }

        _change.ItemsSource = _changeChoices.Select(ChangeSchedule.Label).ToList();
        _change.SelectedIndex = _changeChoices.IndexOf(hours);
        _npsKey.Text = settings.NpsApiKey;
        _folder.Text = settings.PhotoFolder;
        _autoUpdate.IsChecked = settings.AutoUpdate;
        _autoUpdate.IsVisible = view.CanUpdate;
        _startAtLogin.IsChecked = view.StartAtLogin;
        _message.Text = view.Notice;
        // A number typed into the file gets its own entry, so it is shown as it is.
        var days = Math.Max(0, settings.CleanupDays);
        if (!_cleanupChoices.Contains(days))
        {
            _cleanupChoices.Add(days);
        }

        _cleanup.ItemsSource = _cleanupChoices.Select(d => d == 0 ? "Keep them" : $"Delete after {d} days").ToList();
        _cleanup.SelectedIndex = _cleanupChoices.IndexOf(days);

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
                Source = string.Join(',', _sources.Where(s => s.Box.IsChecked == true).Select(s => s.Id)),
                FillScreen = _fill.SelectedIndex == 1,
                PicturePerDisplay = _perDisplay.IsChecked == true,
                // An untouched choice leaves the file's own number, even one out of range.
                ChangeHours = _changeChoices[_change.SelectedIndex] == hours ? settings.ChangeHours : _changeChoices[_change.SelectedIndex],
                NpsApiKey = _npsKey.Text ?? "",
                PhotoFolder = _folder.Text ?? "",
                AutoUpdate = _autoUpdate.IsChecked == true,
                CleanupDays = _cleanupChoices[_cleanup.SelectedIndex],
            };
            apply.IsEnabled = false;
            _message.Text = await save(edited, _startAtLogin.IsChecked == true);
            apply.IsEnabled = true;
            if (string.IsNullOrEmpty(_message.Text))
            {
                Close();
            }
        };

        foreach (var (label, age) in new (string, int?)[] { ("All but current", null), ("Older than 7 days", 7), ("Older than 30 days", 30) })
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 8, 4) };
            button.Click += async (_, _) => await CleanUpAsync(pictures, age);
            _deleteRow.Children.Add(button);
        }

        var openFavorites = new Button { Content = "Open favorites folder" };
        openFavorites.Click += (_, _) => pictures.OpenFavorites();

        var clearHidden = new Button { Content = "Show hidden pictures again" };
        var cleared = new TextBlock { TextWrapping = TextWrapping.Wrap };
        clearHidden.Click += async (_, _) =>
        {
            try
            {
                var count = await pictures.ClearHidden();
                cleared.Text = count == 0 ? "No pictures are hidden."
                    : $"{count} hidden picture{(count == 1 ? "" : "s")} can be shown again.";
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError(e.ToString());
                cleared.Text = "Couldn't clear the hidden list.";
            }
        };

        var remove = new Button { Content = "Uninstall...", IsVisible = uninstall is not null };
        remove.Click += async (_, _) =>
        {
            if (await ConfirmAsync("Uninstall", "Move Wallpaper Switcher to the Trash and stop starting it at login? Your settings and favorites are kept."))
            {
                _message.Text = uninstall!();
            }
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, apply },
        };

        // The key is only of use to the Park Service, so it is only shown while that is ticked.
        var key = new StackPanel
        {
            Spacing = 6,
            Children = { Label("National Park Service key"), Beside(_npsKey, showKey), getKey },
        };
        if (_sources.Find(s => s.Id == "nps").Box is { } nps)
        {
            key.IsVisible = nps.IsChecked == true;
            nps.IsCheckedChanged += (_, _) => key.IsVisible = nps.IsChecked == true;
        }

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 6,
            Children =
            {
                Label("Photo sources (several take turns)"), _sourceGrid,
                Label("Change the wallpaper"), _change,
                Label("Picture size"), _fill,
                _perDisplay,
                key,
                Label("Photo folder"), Beside(_folder, browse),
                _startAtLogin, _autoUpdate,
                Label("Downloaded pictures"), _cleanup,
                Label("Delete now"), _deleteRow, _favorites, _cleaned, openFavorites,
                Label("Hidden pictures"), clearHidden, cleared,
                remove,
                _message, buttons,
            },
        };
    }

    private async Task CleanUpAsync(PictureActions pictures, int? days)
    {
        // Read once, so the question matches what was listed, and one request at a time.
        var withFavorites = _favorites.IsChecked == true;
        _deleteRow.IsEnabled = _favorites.IsEnabled = false;
        _cleaned.Text = "Looking...";
        try
        {
            var found = await pictures.Find(days, withFavorites);
            if (found.Files.Count == 0)
            {
                _cleaned.Text = "There is nothing to delete.";
                return;
            }

            var what = $"{found.Files.Count} picture{(found.Files.Count == 1 ? "" : "s")} ({found.Bytes / 1_000_000.0:0.#} MB)";
            var favorites = withFavorites ? ", including favorites" : "";
            _cleaned.Text = "";
            if (await ConfirmAsync("Delete", $"Delete {what}{favorites}? This can't be undone."))
            {
                var deleted = await pictures.Delete(found);
                _cleaned.Text = $"Deleted {deleted} of {found.Files.Count}.";
            }
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError(e.ToString());
            _cleaned.Text = "Couldn't delete the pictures.";
        }
        finally
        {
            _deleteRow.IsEnabled = _favorites.IsEnabled = true;
        }
    }

    private async Task<bool> ConfirmAsync(string action, string question)
    {
        var dialog = new Window
        {
            Title = action == "Delete" ? "Delete pictures" : action,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        // Cancel is the default, so Enter doesn't delete.
        var cancel = new Button { Content = "Cancel", IsCancel = true, IsDefault = true };
        cancel.Click += (_, _) => dialog.Close(false);
        var confirm = new Button { Content = action };
        confirm.Click += (_, _) => dialog.Close(true);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
                    Children = { cancel, confirm },
                },
            },
        };
        return await dialog.ShowDialog<bool>(this);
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
