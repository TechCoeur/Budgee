using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using Budgee.Api.Emails;
using Budgee.Api.Security;

namespace Budgee.Tests;

public sealed class EmailTemplateTests
{
    public static List<string> DecodeTextParts(string mime) => Regex.Matches(mime,
        @"Content-Type: text/(?:plain|html); charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n([A-Za-z0-9+/=\r\n]+?)(?=\r\n--)")
        .Select(m => Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value))).ToList();

    [Fact]
    public void UntrustedContentCannotBecomeMarkupOrRewriteLayoutTokens()
    {
        var email = BudgeeEmailRenderer.Render(BudgeeEmailVariant.Payday, new()
        {
            Name = "<script>unsafe</script>{{content}}",
            Message = "<img src=x onerror=alert(1)>",
            Summary = [new("<b>Expected</b>", "₱40,000.00 & pending")],
            Encouragement = "<iframe>"
        }, 2026);
        Assert.DoesNotContain("<script>", email.Html);
        Assert.DoesNotContain("<img src=x", email.Html);
        Assert.DoesNotContain("<iframe>", email.Html);
        Assert.Contains("&lt;b&gt;Expected&lt;/b&gt;", email.Html);
        Assert.Contains("{{content}}", email.Html); // User token remains literal, never evaluated.
        Assert.Contains("₱40,000.00 & pending", email.Text);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://example.test")]
    [InlineData("https://user:password@example.test")]
    public void UnsafeLinksAndAssetOriginsAreRejected(string url)
    {
        Assert.Throws<ArgumentException>(() => BudgeeEmailRenderer.Render(BudgeeEmailVariant.Welcome,
            new() { Action = new("Open Budgee", new Uri(url)) }, 2026));
        Assert.Throws<ArgumentException>(() => BudgeeEmailRenderer.Render(BudgeeEmailVariant.Welcome, new(), 2026, new Uri(url)));
    }

    [Theory]
    [InlineData("<script>", 10)]
    [InlineData("123456", 0)]
    [InlineData("１２３４５６", 10)]
    public void SecurityCodeContractIsValidated(string code, int minutes) =>
        Assert.Throws<ArgumentException>(() => LoginCodeEmail.Render(code, TimeSpan.FromMinutes(minutes), 2026));

    [Fact]
    public void ExistingSmtpTransportGetsTextHtmlAndMatchingOriginalInlineLogos()
    {
        using var mail = new MailMessage("sender@example.test", "recipient@example.test");
        EmailTransportContent.Attach(mail, LoginCodeEmail.Render("123456", TimeSpan.FromMinutes(10), 2026));
        Assert.False(mail.IsBodyHtml);
        Assert.Contains("123456", mail.Body);
        var html = Assert.Single(mail.AlternateViews);
        Assert.Equal("text/html", html.ContentType.MediaType);
        Assert.Equal(2, html.LinkedResources.Count);
        foreach (var resource in html.LinkedResources)
        {
            using var bytes = new MemoryStream();
            resource.ContentStream.CopyTo(bytes);
            var name = resource.ContentId == "budgee-symbol" ? "budgee-symbol.png" : "TechCoeur.png";
            Assert.Equal(BudgeeEmailRenderer.LogoBytes(name), bytes.ToArray());
        }
    }

    [Fact]
    public void AllVariantsRenderWithoutSendingAndCanBePreviewedOffline()
    {
        var preview = Environment.GetEnvironmentVariable("BUDGEE_EMAIL_PREVIEW_DIR");
        if (preview is not null) Directory.CreateDirectory(preview);
        foreach (var variant in Enum.GetValues<BudgeeEmailVariant>())
        {
            var data = new BudgeeEmailContent
            {
                Name = "Alex",
                Summary = variant == BudgeeEmailVariant.Payday ? [new("Expected income · projection", "₱40,000.00"), new("Planned payments", "₱24,500.00"), new("Planned savings", "₱5,000.00")] : [],
                SecurityCode = variant == BudgeeEmailVariant.Security ? "123456" : null,
                ValidMinutes = variant == BudgeeEmailVariant.Security ? 10 : null,
                Action = variant == BudgeeEmailVariant.Security ? null : new("Review in Budgee", new Uri("https://app.example.test/"))
            };
            var email = BudgeeEmailRenderer.Render(variant, data, 2026);
            Assert.Contains(BudgeeEmailRenderer.Tagline, email.Html);
            Assert.Contains("max-width:600px", email.Html);
            Assert.Contains("<!--[if mso]>", email.Html);
            Assert.Contains("prefers-color-scheme: dark", email.Html);
            Assert.DoesNotContain("{{heading}}", email.Html);
            Assert.Contains("cid:techcoeur-logo", email.Html);
            if (variant != BudgeeEmailVariant.Payday) Assert.DoesNotContain("₱", email.Html);
            if (preview is not null)
                File.WriteAllText(Path.Combine(preview, $"{variant}.html"), email.Html
                    .Replace("cid:budgee-symbol", "budgee-symbol.png").Replace("cid:techcoeur-logo", "TechCoeur.png"));
        }
        if (preview is not null)
            foreach (var name in new[] { "budgee-symbol.png", "TechCoeur.png" })
                File.WriteAllBytes(Path.Combine(preview, name), BudgeeEmailRenderer.LogoBytes(name));
    }

    [Fact]
    public void ProviderExportsPreserveConfirmationUrlAndShareTheSameLayout()
    {
        var export = Environment.GetEnvironmentVariable("BUDGEE_SUPABASE_EXPORT_DIR");
        if (export is not null) Directory.CreateDirectory(export);
        foreach (var recovery in new[] { false, true })
        {
            var email = SupabaseEmailTemplates.Render(recovery, SupabaseEmailTemplates.AssetBaseUrl, 2026);
            // BG-58: real HTTPS logo host served by the PWA, plain-text fallback link, alt text for blocked images.
            Assert.DoesNotContain("replace-with-your-asset-host", email.Html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("src=\"https://budgeeapp.techcoeur.com/email/budgee-symbol.png\"", email.Html);
            Assert.Contains("src=\"https://budgeeapp.techcoeur.com/email/TechCoeur.png\"", email.Html);
            Assert.Contains("alt=\"Budgee\"", email.Html);
            Assert.Contains("alt=\"TechCoeur\"", email.Html);
            Assert.Contains("If the button does not work, copy this link", email.Html);
            // Button href, fallback href and fallback text all carry the provider link.
            Assert.Equal(3, CountOf(email.Html, recovery ? SupabaseEmailTemplates.RecoveryLinkHtml : SupabaseEmailTemplates.ConfirmationLink));
            if (recovery) Assert.Contains("you can ignore this email", email.Html);
            if (recovery)
            {
                Assert.Contains("href=\"{{ .RedirectTo }}?token_hash={{ .TokenHash }}&amp;type=recovery\"", email.Html);
                Assert.DoesNotContain("{{ .ConfirmationURL }}", email.Html);
                Assert.DoesNotContain("{{ .Token }}", email.Html);
            }
            else Assert.Contains("{{ .ConfirmationURL }}", email.Html);
            Assert.DoesNotContain("confirmation.invalid", email.Html);
            Assert.DoesNotContain("cid:", email.Html);
            Assert.Contains(recovery ? "Choose a new password" : "Confirm my email", email.Html);
            var committed = Path.Combine(AppContext.BaseDirectory, "emails", recovery ? "recovery.html" : "confirmation.html");
            if (export is null) Assert.Equal(email.Html, File.ReadAllText(committed));
            if (export is not null) File.WriteAllText(Path.Combine(export, recovery ? "recovery.html" : "confirmation.html"), email.Html);
        }
    }

    [Fact]
    public void PwaHostsTheOriginalEmailLogosByteForByte()
    {
        var web = Path.Combine(AppContext.BaseDirectory, "email-assets");
        foreach (var name in new[] { "budgee-symbol.png", "TechCoeur.png" })
            Assert.Equal(BudgeeEmailRenderer.LogoBytes(name), File.ReadAllBytes(Path.Combine(web, name)));
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal)) count++;
        return count;
    }
}
