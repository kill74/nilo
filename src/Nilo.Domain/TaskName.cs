using System.Text.RegularExpressions;

namespace Nilo.Domain;

/// <summary>Task name format shared by the agent-facing API and the dashboard.</summary>
public static partial class TaskName
{
    public static bool IsValid(string? name) =>
        !string.IsNullOrEmpty(name) && Pattern().IsMatch(name);

    // Lowercase slug, 1-64 chars: ^[a-z0-9][a-z0-9-]{0,63}$
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
