namespace Budgee.Api.Emails;

/// <summary>Export for operator installation only; does not call or configure Supabase.</summary>
public static class SupabaseEmailTemplates
{
    public const string ConfirmationLink = "{{ .ConfirmationURL }}";

    /// <summary>
    /// BG-60: recovery links carry the one-time token hash to the app's own callback
    /// (the validated redirect the app requested, e.g. https://budgee-1be.pages.dev/auth-callback).
    /// The app verifies it only after the user taps Continue, so it works in any browser
    /// (no PKCE verifier from the requesting browser is needed) and link scanners cannot spend it.
    /// </summary>
    public const string RecoveryLink = "{{ .RedirectTo }}?token_hash={{ .TokenHash }}&type=recovery";
    public const string RecoveryLinkHtml = "{{ .RedirectTo }}?token_hash={{ .TokenHash }}&amp;type=recovery";

    public static RenderedEmail Render(bool recovery, Uri assetBaseUrl, int year)
    {
        const string marker = "https://confirmation.invalid/budgee-provider-link";
        var email = BudgeeEmailRenderer.Render(recovery ? BudgeeEmailVariant.PasswordRecovery : BudgeeEmailVariant.Welcome,
            new BudgeeEmailContent
            {
                Message = recovery ? null : "Confirm your email to finish creating your Budgee account, then return to the app to sign in.",
                Action = new(recovery ? "Choose a new password" : "Confirm my email", new Uri(marker))
            }, year, assetBaseUrl);
        // Only the provider supplies these Go-template values. Never interpolate them from user input.
        return email with { Html = email.Html.Replace(marker, recovery ? RecoveryLinkHtml : ConfirmationLink), Text = email.Text.Replace(marker, recovery ? RecoveryLink : ConfirmationLink) };
    }
}
