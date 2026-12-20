using System.Windows.Forms;

namespace ThumbGlide.App;

/// <summary>
/// Checks the properties that make the tray menu usable without a mouse: a
/// unique access key, an accessible name and a description on every item.
/// </summary>
internal static class MenuAccessibility
{
    /// <summary>Returns one message per problem; empty when the menu is sound.</summary>
    public static IReadOnlyList<string> Problems(ContextMenuStrip menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        var problems = new List<string>();
        Check(menu.Items, "menu", problems);
        return problems;
    }

    /// <summary>
    /// Finds the character after the first single ampersand. A doubled
    /// ampersand is a literal one and is skipped.
    /// </summary>
    public static char? AccessKey(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] != '&')
            {
                continue;
            }

            if (text[i + 1] == '&')
            {
                i++;
                continue;
            }

            return text[i + 1];
        }

        return null;
    }

    private static void Check(ToolStripItemCollection items, string path, List<string> problems)
    {
        var keys = new Dictionary<char, string>();
        foreach (ToolStripItem item in items)
        {
            if (item is ToolStripSeparator)
            {
                continue;
            }

            var label = string.IsNullOrWhiteSpace(item.Text)
                ? item.AccessibleName ?? item.Name ?? "unnamed"
                : item.Text.Replace("&", string.Empty);
            var where = $"{path} > {label}";

            if (string.IsNullOrWhiteSpace(item.AccessibleName))
            {
                problems.Add($"{where}: missing AccessibleName");
            }

            if (string.IsNullOrWhiteSpace(item.AccessibleDescription))
            {
                problems.Add($"{where}: missing AccessibleDescription");
            }

            var key = AccessKey(item.Text);
            if (key is null)
            {
                problems.Add($"{where}: no access key ('&')");
            }
            else if (keys.TryGetValue(char.ToUpperInvariant(key.Value), out var other))
            {
                problems.Add($"{where}: access key '{key}' is already used by '{other}'");
            }
            else
            {
                keys[char.ToUpperInvariant(key.Value)] = label;
            }

            if (item is ToolStripMenuItem { DropDownItems.Count: > 0 } parent)
            {
                Check(parent.DropDownItems, where, problems);
            }
        }
    }
}
