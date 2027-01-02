using Avalonia.Controls;
using Wallpaper.Core;

namespace Wallpaper.App;

// The part of the menu about what is on screen. With one picture its title, credit and description are listed, and
// the actions below them are about it. With one per display, each picture has a line of its own with a submenu.
public sealed partial class App
{
    private readonly List<PictureItems> _pictures = [];

    // Whether the status line holds a message rather than a title.
    private bool _saying;

    // Made once and hidden until needed, like the description lines.
    private IEnumerable<NativeMenuItemBase> CreatePictureItems()
    {
        for (var i = 0; i < WallpaperService.MaxDisplays; i++)
        {
            var picture = new PictureItems();
            picture.Favorite.Click += (_, _) => SaveFavorite(picture.Shown);
            picture.Info.Click += (_, _) => OpenInfo(picture.Shown?.InfoUrl);
            picture.Hide.Click += async (_, _) => await HideAsync(picture.Shown);
            _pictures.Add(picture);
            _blockedWhileInstalling.Add(picture.Hide);
        }

        return _pictures.SelectMany(p => new NativeMenuItemBase[] { p.Title, p.Credit });
    }

    // The status line holds the title of a single picture, and otherwise only messages.
    private void Say(string message)
    {
        _saying = true;
        _status.Header = message;
        _status.IsVisible = true;
    }

    private void ShowPictures(bool clearMessage = false)
    {
        var shown = _service!.OnScreen;
        if (shown.Count == 0)
        {
            return;
        }

        var several = shown.Count > 1;
        var first = shown[0];
        _saying &= !clearMessage;
        if (!_saying)
        {
            _status.Header = Title(first);
            _status.IsVisible = !several;
        }

        _credit.Header = first.Credit;
        _credit.IsVisible = !several && first.Credit.Length > 0;
        Wrap(_description, several ? "" : first.Description);

        _hide.IsVisible = _favorite.IsVisible = _info.IsVisible = !several;
        _hide.IsEnabled = !_installing;
        _info.IsEnabled = first.InfoUrl is not null;

        for (var i = 0; i < _pictures.Count; i++)
        {
            var items = _pictures[i];
            var picture = several && i < shown.Count ? shown[i] : null;
            items.Shown = picture;
            items.Title.IsVisible = picture is not null;
            items.Credit.IsVisible = picture is { Credit.Length: > 0 };
            if (picture is not null)
            {
                items.Title.Header = Title(picture);
                items.Credit.Header = picture.Credit;
                items.Info.IsEnabled = picture.InfoUrl is not null;
                items.Hide.IsEnabled = !_installing;
                Wrap(items.Description, picture.Description);
            }
        }
    }

    private static string Title(ShownPhoto picture) => picture.Title.Length > 0 ? picture.Title : "Untitled photo";

    private static void Wrap(NativeMenuItem[] items, string text)
    {
        var lines = MenuText.Wrap(text);
        for (var i = 0; i < items.Length; i++)
        {
            items[i].Header = i < lines.Count ? lines[i] : "";
            items[i].IsVisible = i < lines.Count;
        }
    }

    private sealed class PictureItems
    {
        public PictureItems()
        {
            var menu = new NativeMenu();
            foreach (var item in (NativeMenuItem[])[.. Description, Hide, Favorite, Info])
            {
                menu.Items.Add(item);
            }

            Title.Menu = menu;
        }

        public ShownPhoto? Shown { get; set; }

        public NativeMenuItem Title { get; } = new() { Header = "", IsVisible = false };

        public NativeMenuItem Credit { get; } = new() { Header = "", IsEnabled = false, IsVisible = false };

        public NativeMenuItem[] Description { get; } =
            [.. Enumerable.Range(0, 4).Select(_ => new NativeMenuItem { IsEnabled = false, IsVisible = false })];

        public NativeMenuItem Hide { get; } = new() { Header = "Don't show this again" };

        public NativeMenuItem Favorite { get; } = new() { Header = "Save to favorites" };

        public NativeMenuItem Info { get; } = new() { Header = "Read more about this picture" };
    }
}
