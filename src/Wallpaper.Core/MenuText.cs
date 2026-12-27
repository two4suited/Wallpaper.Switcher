namespace Wallpaper.Core;

public static class MenuText
{
    /// <summary>Breaks text into a few short lines for a menu, ending with an ellipsis if some is left out.</summary>
    public static IReadOnlyList<string> Wrap(string text, int width = 60, int maxLines = 4)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).SelectMany(w => Pieces(w, width)))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > width)
            {
                lines.Add(line);
                if (lines.Count == maxLines)
                {
                    lines[^1] += "\u2026";
                    return lines;
                }

                line = "";
            }

            line = line.Length == 0 ? word : line + " " + word;
        }

        if (line.Length > 0)
        {
            lines.Add(line);
        }

        return lines;
    }

    // Text without spaces, as in Japanese or Chinese, is cut into line-sized pieces.
    private static IEnumerable<string> Pieces(string word, int width)
    {
        var start = 0;
        while (word.Length - start > width)
        {
            // Never between the two halves of one character.
            var length = char.IsHighSurrogate(word[start + width - 1]) ? width - 1 : width;
            yield return word.Substring(start, length);
            start += length;
        }

        yield return word[start..];
    }
}
