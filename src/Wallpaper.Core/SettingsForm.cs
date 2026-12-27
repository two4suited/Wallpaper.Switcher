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
        Source = edited.Source != shown.Source ? edited.Source : current.Source,
        NpsApiKey = edited.NpsApiKey != shown.NpsApiKey ? edited.NpsApiKey.Trim() : current.NpsApiKey,
        PhotoFolder = edited.PhotoFolder != shown.PhotoFolder ? edited.PhotoFolder.Trim() : current.PhotoFolder,
        AutoUpdate = edited.AutoUpdate != shown.AutoUpdate ? edited.AutoUpdate : current.AutoUpdate,
        FillScreen = edited.FillScreen != shown.FillScreen ? edited.FillScreen : current.FillScreen,
        CleanupDays = edited.CleanupDays != shown.CleanupDays ? edited.CleanupDays : current.CleanupDays,
    };
}
