namespace Wallpaper.Core;

public static class MenuText
{
    /// <summary>Breaks text into a few short lines for a menu, ending with an ellipsis if some is left out.</summary>
    public static IReadOnlyList<string> Wrap(string text, int width = 60, int maxLines = 4)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = word.Length > width ? word[..width] : word;
            if (line.Length > 0 && line.Length + 1 + next.Length > width)
            {
                lines.Add(line);
                if (lines.Count == maxLines)
                {
                    lines[^1] += "\u2026";
                    return lines;
                }

                line = "";
            }

            line = line.Length == 0 ? next : line + " " + next;
        }

        if (line.Length > 0)
        {
            lines.Add(line);
        }

        return lines;
    }
}
