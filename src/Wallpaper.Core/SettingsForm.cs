using Wallpaper.Core.Sources;

namespace Wallpaper.Core;

/// <summary>The rules behind the Settings window.</summary>
public static class SettingsForm
{
    /// <summary>What is wrong with these settings, in words for the user, or null if they can be saved.</summary>
    public static string? Problem(Settings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.PhotoFolder) && !Directory.Exists(FolderSource.FullPath(settings.PhotoFolder)))
        {
            return "Choose a photo folder that exists, or leave it empty.";
        }

        if (settings.SourceIds.Count == 0)
        {
            return "Choose at least one photo source.";
        }

        return settings.SourceIds.Contains("nps", StringComparer.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(settings.NpsApiKey)
            ? "The National Park Service needs a key."
            : null;
    }

    /// <summary>
    /// Applies what the user changed in the window, and nothing else, so a choice made from the tray menu
    /// while the window was open isn't undone.
    /// </summary>
    public static Settings Merge(Settings current, Settings shown, Settings edited) => current with
    {
        Source = MergeSources(current, shown, edited),
        NpsApiKey = edited.NpsApiKey != shown.NpsApiKey ? edited.NpsApiKey.Trim() : current.NpsApiKey,
        PhotoFolder = edited.PhotoFolder != shown.PhotoFolder ? edited.PhotoFolder.Trim() : current.PhotoFolder,
        AutoUpdate = edited.AutoUpdate != shown.AutoUpdate ? edited.AutoUpdate : current.AutoUpdate,
        FillScreen = edited.FillScreen != shown.FillScreen ? edited.FillScreen : current.FillScreen,
        PicturePerDisplay = edited.PicturePerDisplay != shown.PicturePerDisplay ? edited.PicturePerDisplay : current.PicturePerDisplay,
        ChangeHours = edited.ChangeHours != shown.ChangeHours ? edited.ChangeHours : current.ChangeHours,
        CleanupDays = edited.CleanupDays != shown.CleanupDays ? edited.CleanupDays : current.CleanupDays,
    };

    // Source by source, so one added to the file meanwhile isn't lost by ticking another in the window.
    private static string MergeSources(Settings current, Settings shown, Settings edited)
    {
        var added = edited.SourceIds.Except(shown.SourceIds, StringComparer.OrdinalIgnoreCase).ToList();
        var removed = shown.SourceIds.Except(edited.SourceIds, StringComparer.OrdinalIgnoreCase).ToList();
        if (added.Count == 0 && removed.Count == 0)
        {
            return current.Source;
        }

        var merged = current.SourceIds.Except(removed, StringComparer.OrdinalIgnoreCase)
            .Union(added, StringComparer.OrdinalIgnoreCase).ToList();
        return merged.Count > 0 ? string.Join(',', merged) : edited.Source;
    }
}
