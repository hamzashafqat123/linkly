using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Linkly.Core.Validation;

/// <summary>Rules for custom aliases and for anything accepted on the redirect route.</summary>
public static partial class AliasRules
{
    public const int MinLength = 3;
    public const int MaxLength = 32;

    /// <summary>Paths the app itself serves; an alias must never shadow them.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "api", "swagger", "health", "index", "admin", "static", "assets", "css", "js", "img",
        "favicon", "robots", "login", "logout", "docs",
    };

    public static bool TryValidate(string alias, [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(alias);

        if (alias.Length is < MinLength or > MaxLength)
        {
            error = $"Alias must be between {MinLength} and {MaxLength} characters.";
            return false;
        }

        if (!CodePattern().IsMatch(alias))
        {
            error = "Alias may only contain letters, digits, '-' and '_'.";
            return false;
        }

        if (Reserved.Contains(alias))
        {
            error = $"'{alias}' is reserved.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>Cheap shape check used by the redirect route before touching cache or database.</summary>
    public static bool IsWellFormedCode(string? code) =>
        code is { Length: >= MinLength and <= MaxLength } && CodePattern().IsMatch(code);

    [GeneratedRegex("^[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}
