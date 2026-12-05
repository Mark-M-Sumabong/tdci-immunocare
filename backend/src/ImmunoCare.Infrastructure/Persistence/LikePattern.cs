namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>Searches for text as typed: % and _ are not wildcards. Pass <see cref="Escape"/> to EF.Functions.ILike.</summary>
internal static class LikePattern
{
    public const string Escape = "\\";

    public static string EscapeText(string text) =>
        text.Replace(Escape, Escape + Escape, StringComparison.Ordinal)
            .Replace("%", Escape + "%", StringComparison.Ordinal)
            .Replace("_", Escape + "_", StringComparison.Ordinal);

    /// <summary>A pattern matching values that contain the text anywhere.</summary>
    public static string Contains(string text) => $"%{EscapeText(text)}%";
}
