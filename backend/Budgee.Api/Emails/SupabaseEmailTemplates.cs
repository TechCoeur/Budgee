namespace Budgee.Api.Emails;

/// <summary>Export for operator installation only; does not call or configure Supabase.</summary>
/// <remarks>BG-58: logos are served by the PWA itself (mobile/budgee_app/web/email/) at <see cref="AssetBaseUrl"/>.</remarks>
public static class SupabaseEmailTemplates
{
    public static readonly Uri AssetBaseUrl = new("https://budgeeapp.techcoeur.com/email/");
    public const string ConfirmationLink = "{{ .ConfirmationURL }}";

    /// <summary>
    /// BG-60: recovery links carry the one-time token hash to the app's own callback
    /// (the validated redirect the app requested, e.g. https://budgeeapp.techcoeur.com/auth-callback).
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
                Message = recovery
                    ? "Use the secure button below to choose a new password. For your safety it works once and expires soon; if it has expired, request a new link from the Budgee sign-in screen. If you did not ask to reset your password, you can ignore this email and your password will stay the same."
                    : "Confirm your email to finish creating your Budgee account, then return to the app to sign in.",
                Action = new(recovery ? "Choose a new password" : "Confirm my email", new Uri(marker)),
                ActionFallback = true
            }, year, assetBaseUrl);
        // Only the provider supplies these Go-template values. Never interpolate them from user input.
        return email with { Html = email.Html.Replace(marker, recovery ? RecoveryLinkHtml : ConfirmationLink), Text = email.Text.Replace(marker, recovery ? RecoveryLink : ConfirmationLink) };
    }
}
