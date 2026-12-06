using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Budgee.Api.Emails;

public enum BudgeeEmailVariant { Payday, Reminder, PaymentConfirmation, Overdue, WeeklyReport, AiInsight, Milestone, Welcome, Security, PasswordRecovery }
public sealed record EmailSummaryRow(string Label, string Value);
public sealed record EmailLink(string Label, Uri Url);

/// <summary>Presentation data only. Callers supply verified facts and authorized HTTPS links.</summary>
public sealed record BudgeeEmailContent
{
    public string? Name { get; init; }
    public string? Message { get; init; }
    public IReadOnlyList<EmailSummaryRow> Summary { get; init; } = [];
    public EmailLink? Action { get; init; }
    /// <summary>Also print the action URL as text, for clients that block buttons or styles.</summary>
    public bool ActionFallback { get; init; }
    public EmailLink? Preferences { get; init; }
    public EmailLink? Privacy { get; init; }
    public EmailLink? Help { get; init; }
    public string? Encouragement { get; init; }
    public string? SecurityCode { get; init; }
    public int? ValidMinutes { get; init; }
    public CultureInfo Culture { get; init; } = CultureInfo.GetCultureInfo("en-PH");
}
public sealed record RenderedEmail(string Subject, string Html, string Text);

/// <summary>No transport, scheduling, data lookup, or financial calculation.</summary>
public static class BudgeeEmailRenderer
{
    public const string Tagline = "A little better with every payday.";
    private static readonly string Layout = ReadText("BudgeeEmailLayout.html");
    private sealed record Copy(string Subject, string Eyebrow, string Heading, string Intro);
    private static Copy For(BudgeeEmailVariant variant) => variant switch
    {
        BudgeeEmailVariant.Payday => new("Your Budgee payday update", "YOUR PAYDAY UPDATE", "Small steps. Big progress.", "Review your upcoming payday plan in Budgee. Expected income stays a projection until you confirm it was received."),
        BudgeeEmailVariant.Reminder => new("Your Budgee payment reminder", "A GENTLE REMINDER", "A little planning goes a long way.", "You have an upcoming commitment to review. Open Budgee for the latest details and your next steps."),
        BudgeeEmailVariant.PaymentConfirmation => new("Payment recorded in Budgee", "PAYMENT RECORDED", "One step forward.", "Your payment was recorded in Budgee. This confirms your app record; it is not a bank or creditor receipt."),
        BudgeeEmailVariant.Overdue => new("A commitment needs your attention", "LET’S REVIEW YOUR PLAN", "Take your next step at your pace.", "An unpaid commitment is past its planned date. Review the details in Budgee and choose a manageable next step."),
        BudgeeEmailVariant.WeeklyReport => new("Your Budgee weekly report", "YOUR WEEK IN REVIEW", "Make space for your progress.", "Your weekly summary is ready to review. Confirmed activity and upcoming projections are shown separately in Budgee."),
        BudgeeEmailVariant.AiInsight => new("An insight for your Budgee plan", "A LITTLE ENCOURAGEMENT", "Your plan can grow with you.", "Review this suggestion alongside your current commitments. You stay in control of every financial decision."),
        BudgeeEmailVariant.Milestone => new("A little progress worth celebrating", "YOUR PROGRESS", "Every steady step counts.", "Budgee has a progress update for you. Take a moment to review your recorded activity at your own pace."),
        BudgeeEmailVariant.Welcome => new("Welcome to Budgee", "WELCOME TO BUDGEE", "Your money. Your future.", "Start with the money you have today, then add your expected income and commitments. Build a plan that works for you, one payday at a time."),
        BudgeeEmailVariant.PasswordRecovery => new("Reset your Budgee password", "ACCOUNT RECOVERY", "Let’s get you back to your plan.", "Use the secure link below to choose a new password. If you did not request this, you can ignore this email."),
        BudgeeEmailVariant.Security => new("Your Budgee sign-in code", "KEEPING YOUR ACCOUNT SAFE", "Your sign-in code", "Use this code only in the Budgee app. Never share it with anyone, including someone claiming to be from Budgee or TechCoeur."),
        _ => throw new ArgumentOutOfRangeException(nameof(variant))
    };

    public static RenderedEmail Render(BudgeeEmailVariant variant, BudgeeEmailContent data, int year, Uri? assetBaseUrl = null)
    {
        var copy = For(variant);
        if (assetBaseUrl is not null) Https(assetBaseUrl);
        if (data.SecurityCode is not null && (variant != BudgeeEmailVariant.Security ||
            data.SecurityCode.Length != 6 || !data.SecurityCode.All(char.IsAsciiDigit) || data.ValidMinutes is null or <= 0))
            throw new ArgumentException("A security code must be six digits with a positive lifetime.", nameof(data));
        var greeting = string.IsNullOrWhiteSpace(data.Name) ? "Hi there!" : $"Hi {data.Name}!";
        var intro = data.Message ?? copy.Intro;
        var text = new StringBuilder($"Budgee\n{Tagline}\n\n{copy.Heading}\n\n{greeting}\n\n{intro}\n");
        var content = new StringBuilder();
        if (data.SecurityCode is { } code)
        {
            content.Append($"<p class=\"summary\" style=\"padding:20px;background-color:#EFF6F1;color:#07574F;font-size:32px;font-weight:700;letter-spacing:6px;text-align:center;\">{E(code)}</p><p>It expires in {data.ValidMinutes} minutes and works once.</p><p>If you did not just sign in to Budgee, someone may know your password. Change it from the Budgee sign-in screen.</p>");
            text.Append($"\nYour Budgee sign-in code is {code}\nIt expires in {data.ValidMinutes} minutes and works once.\nIf you did not just sign in to Budgee, someone may know your password. Change it from the Budgee sign-in screen.\n");
        }
        if (data.Summary.Count > 0)
        {
            content.Append("<table width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" border=\"0\" class=\"summary\" style=\"background-color:#EFF6F1;color:#263B38;table-layout:fixed;\"><caption style=\"text-align:left;padding:8px 0;font-weight:600;\">Your summary</caption><tbody>");
            foreach (var row in data.Summary)
            {
                content.Append($"<tr><th scope=\"row\" style=\"padding:12px;text-align:left;font-weight:400;overflow-wrap:anywhere;\">{E(row.Label)}</th><td style=\"padding:12px;text-align:right;font-weight:600;overflow-wrap:anywhere;\">{E(row.Value)}</td></tr>");
                text.Append($"\n{row.Label}: {row.Value}");
            }
            content.Append("</tbody></table>");
        }
        if (!string.IsNullOrWhiteSpace(data.Encouragement))
        {
            content.Append($"<p class=\"summary\" style=\"padding:16px;background-color:#EFF6F1;border-left:4px solid #FF7865;color:#263B38;\">{E(data.Encouragement)}</p>");
            text.Append($"\n\n{data.Encouragement}\n");
        }
        if (data.Action is { } action)
        {
            content.Append($"<table role=\"presentation\" cellspacing=\"0\" cellpadding=\"0\" border=\"0\" style=\"margin-top:24px;\"><tr><td bgcolor=\"#07574F\" style=\"border-radius:12px;mso-padding-alt:14px 24px;\"><a href=\"{E(Https(action.Url))}\" style=\"display:inline-block;padding:14px 24px;border:1px solid #07574F;border-radius:12px;background-color:#07574F;color:#FFFFFF;text-decoration:none;font-weight:600;\">{E(action.Label)}</a></td></tr></table>");
            if (data.ActionFallback)
                content.Append($"<p class=\"muted\" style=\"margin:16px 0 0;font-size:13px;color:#4F6461;\">If the button does not work, copy this link into your browser:<br><a class=\"heading\" href=\"{E(Https(action.Url))}\" style=\"color:#07574F;text-decoration:underline;word-break:break-all;overflow-wrap:anywhere;\">{E(Https(action.Url))}</a></p>");
            text.Append($"\n\n{action.Label}: {action.Url.AbsoluteUri}\n");
        }
        var links = new StringBuilder();
        foreach (var link in new[] { data.Privacy, data.Help, data.Preferences }.OfType<EmailLink>())
        {
            links.Append($"<p style=\"margin:8px 0;font-size:13px;\"><a class=\"heading\" href=\"{E(Https(link.Url))}\" style=\"color:#07574F;text-decoration:underline;\">{E(link.Label)}</a></p>");
            text.Append($"\n{link.Label}: {link.Url.AbsoluteUri}");
        }
        text.Append($"\n\nThe Budgee Team\nThoughtfully built by TechCoeur\n© {year} TechCoeur. All rights reserved.\n");
        string Logo(string name, string cid) => assetBaseUrl is null ? $"cid:{cid}" : new Uri(new Uri(assetBaseUrl.AbsoluteUri.TrimEnd('/') + "/"), name).AbsoluteUri;
        var values = new Dictionary<string, string>
        {
            ["lang"] = E(data.Culture.Name), ["subject"] = E(copy.Subject), ["preheader"] = E(copy.Heading),
            ["eyebrow"] = E(copy.Eyebrow), ["heading"] = E(copy.Heading), ["greeting"] = E(greeting), ["intro"] = E(intro),
            ["content"] = content.ToString(), ["footerLinks"] = links.ToString(), ["year"] = year.ToString(CultureInfo.InvariantCulture),
            ["budgeeLogo"] = E(Logo("budgee-symbol.png", "budgee-symbol")), ["techCoeurLogo"] = E(Logo("TechCoeur.png", "techcoeur-logo"))
        };
        // One pass so user text resembling a template token cannot alter markup.
        var html = Regex.Replace(Layout, @"\{\{(\w+)\}\}", match => values[match.Groups[1].Value]);
        return new(copy.Subject, html, text.ToString());
    }

    private static string E(string value) => WebUtility.HtmlEncode(value);
    private static string Https(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo)
        ? uri.AbsoluteUri : throw new ArgumentException("Email URLs must be absolute HTTPS URLs without credentials.");
    public static byte[] LogoBytes(string name) => name is "budgee-symbol.png" or "TechCoeur.png"
        ? ReadBytes("Assets." + name) : throw new ArgumentException("Unknown brand asset.", nameof(name));
    private static byte[] ReadBytes(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Budgee.Api.Emails." + name)
            ?? throw new InvalidOperationException("Missing embedded email resource.");
        using var buffer = new MemoryStream(); stream.CopyTo(buffer); return buffer.ToArray();
    }
    private static string ReadText(string name) => Encoding.UTF8.GetString(ReadBytes(name));
}
