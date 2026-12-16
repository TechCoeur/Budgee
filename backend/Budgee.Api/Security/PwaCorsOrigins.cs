namespace Budgee.Api.Security;

/// <summary>
/// Browser origins allowed to call the API. The production PWA origins are always allowed.
/// A staging API adds its own PWA address through <c>Cors__ExtraOrigins</c>
/// (semicolon or comma separated, https origins only, e.g. https://develop.budgee-1be.pages.dev).
/// </summary>
public static class PwaCorsOrigins
{
    // Production PWA origin (custom domain), plus the original Cloudflare Pages address so
    // installed Home Screen copies keep working until users reopen Budgee on the new domain.
    public static readonly string[] Production = ["https://budgeeapp.techcoeur.com", "https://budgee-1be.pages.dev"];

    public static string[] Resolve(string? extraOrigins)
    {
        var origins = new List<string>(Production);
        foreach (var raw in (extraOrigins ?? "").Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw.Contains('*') || !Uri.TryCreate(raw, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps
                || url.AbsolutePath != "/" || raw.TrimEnd('/') != url.GetLeftPart(UriPartial.Authority)
                || !string.IsNullOrEmpty(url.UserInfo))
                throw new InvalidOperationException("Cors__ExtraOrigins must list https origins only, like https://develop.budgee-1be.pages.dev (no path, query or wildcard).");
            var origin = url.GetLeftPart(UriPartial.Authority);
            if (!origins.Contains(origin, StringComparer.OrdinalIgnoreCase)) origins.Add(origin);
        }
        return [.. origins];
    }
}
