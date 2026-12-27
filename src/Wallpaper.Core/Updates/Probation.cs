namespace Wallpaper.Core.Updates;

/// <summary>
/// Watches a newly installed version until it has shown that it keeps running. Each start counts against it until
/// it is confirmed, so one that keeps crashing can be rolled back.
/// </summary>
public sealed class Probation(string path)
{
    private const int AllowedStarts = 2;

    public void Begin(string version) => Write(version, 0);

    public bool Pending => File.Exists(path);

    /// <summary>Counts a start of this version. True when it has had its chances and never been confirmed.</summary>
    public bool StartFailsTooOften(string version)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            var lines = File.ReadAllLines(path);
            if (lines.Length != 2 || lines[0] != version || !int.TryParse(lines[1], out var starts))
            {
                End();
                return false;
            }

            Write(version, starts + 1);
            return starts >= AllowedStarts;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void End()
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void Write(string version, int starts)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, [version, starts.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
