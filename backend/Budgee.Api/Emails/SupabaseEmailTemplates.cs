namespace Budgee.Api.Emails;

/// <summary>Export for operator installation only; does not call or configure Supabase.</summary>
public static class SupabaseEmailTemplates
{
    public static RenderedEmail Render(bool recovery, Uri assetBaseUrl, int year)
    {
        const string marker = "https://confirmation.invalid/budgee-provider-link";
        var email = BudgeeEmailRenderer.Render(recovery ? BudgeeEmailVariant.PasswordRecovery : BudgeeEmailVariant.Welcome,
            new BudgeeEmailContent
            {
                Message = recovery ? null : "Confirm your email to finish creating your Budgee account, then return to the app to sign in.",
                Action = new(recovery ? "Choose a new password" : "Confirm my email", new Uri(marker))
            }, year, assetBaseUrl);
        // Only the provider supplies this Go-template URL. Never interpolate it from user input.
        return email with { Html = email.Html.Replace(marker, "{{ .ConfirmationURL }}"), Text = email.Text.Replace(marker, "{{ .ConfirmationURL }}") };
    }
}
