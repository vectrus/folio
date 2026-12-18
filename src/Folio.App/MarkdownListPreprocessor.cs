namespace Folio.App;

/// <summary>
/// Ports list-spacing fixes from the Python mdconvertor so Pandoc handles
/// bullet and numbered lists more reliably.
/// </summary>
public static class MarkdownListPreprocessor
{
    public static string Preprocess(string content)
    {
        string[] lines = (content ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var result = new List<string>();
        bool inList = false;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            bool isListItem = IsListItem(line);

            if (isListItem && !inList)
            {
                inList = true;
                if (i > 0 && result.Count > 0 && !string.IsNullOrWhiteSpace(result[^1]))
                {
                    result.Add(string.Empty);
                }
            }
            else if (!isListItem && inList && !string.IsNullOrWhiteSpace(line))
            {
                inList = false;
                if (result.Count > 0 && !string.IsNullOrWhiteSpace(result[^1]))
                {
                    result.Add(string.Empty);
                }
            }

            if (isListItem)
            {
                line = NormalizeListItem(line);
            }

            result.Add(line);
        }

        return string.Join("\n", result);
    }

    private static bool IsListItem(string line)
    {
        string trimmed = line.TrimStart();
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (trimmed.StartsWith('-') || trimmed.StartsWith('*') || trimmed.StartsWith('+'))
        {
            return true;
        }

        return trimmed.Length > 0
               && char.IsDigit(trimmed[0])
               && trimmed.IndexOf('.') is > 0 and < 3;
    }

    private static string NormalizeListItem(string line)
    {
        string trimmed = line.Trim();

        if (trimmed.StartsWith('-') || trimmed.StartsWith('*') || trimmed.StartsWith('+'))
        {
            char marker = trimmed[0];
            string text = trimmed.Length > 1 ? trimmed[1..].TrimStart() : string.Empty;
            return $"{marker} {text}";
        }

        int dot = trimmed.IndexOf('.');
        if (dot > 0 && trimmed.Length > 0 && char.IsDigit(trimmed[0]))
        {
            string number = trimmed[..dot];
            string text = trimmed[(dot + 1)..].TrimStart();
            return $"{number}. {text}";
        }

        return line;
    }
}
