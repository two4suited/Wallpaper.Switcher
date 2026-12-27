namespace Wallpaper.Core.Startup;

/// <summary>Whether the app starts when the user logs in.</summary>
public interface IStartupRegistration
{
    bool IsEnabled { get; }

    void Enable(LaunchCommand command);

    void Disable();
}
