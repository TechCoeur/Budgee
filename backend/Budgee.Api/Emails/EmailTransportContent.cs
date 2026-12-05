using System.Net.Mail;
using System.Net.Mime;
using System.Text;

namespace Budgee.Api.Emails;

/// <summary>Both existing mail providers use the same text/HTML alternatives and original inline logos.</summary>
public static class EmailTransportContent
{
    private static readonly (string File, string Id)[] Logos = [("budgee-symbol.png", "budgee-symbol"), ("TechCoeur.png", "techcoeur-logo")];

    public static void Attach(MailMessage message, RenderedEmail email)
    {
        message.Subject = email.Subject;
        message.SubjectEncoding = Encoding.UTF8;
        message.BodyEncoding = Encoding.UTF8;
        message.Body = email.Text;
        message.IsBodyHtml = false;
        var html = AlternateView.CreateAlternateViewFromString(email.Html, Encoding.UTF8, MediaTypeNames.Text.Html);
        foreach (var (file, id) in Logos)
            html.LinkedResources.Add(new LinkedResource(new MemoryStream(BudgeeEmailRenderer.LogoBytes(file)), "image/png")
            { ContentId = id, TransferEncoding = TransferEncoding.Base64 });
        message.AlternateViews.Add(html);
    }

    public static string MimeBody(RenderedEmail email)
    {
        var alternative = "budgee-alt-" + Guid.NewGuid().ToString("N");
        var related = "budgee-related-" + Guid.NewGuid().ToString("N");
        var lines = new List<string>
        {
            $"Content-Type: multipart/alternative; boundary=\"{alternative}\"", "",
            $"--{alternative}", "Content-Type: text/plain; charset=UTF-8", "Content-Transfer-Encoding: base64", "", B64(Encoding.UTF8.GetBytes(email.Text)),
            $"--{alternative}", $"Content-Type: multipart/related; boundary=\"{related}\"; type=\"text/html\"", "",
            $"--{related}", "Content-Type: text/html; charset=UTF-8", "Content-Transfer-Encoding: base64", "", B64(Encoding.UTF8.GetBytes(email.Html))
        };
        foreach (var (file, id) in Logos)
            lines.AddRange([$"--{related}", $"Content-Type: image/png; name=\"{file}\"", "Content-Transfer-Encoding: base64",
                $"Content-ID: <{id}>", $"Content-Disposition: inline; filename=\"{file}\"", "", B64(BudgeeEmailRenderer.LogoBytes(file))]);
        lines.AddRange([$"--{related}--", $"--{alternative}--", ""]);
        return string.Join("\r\n", lines);
    }
    private static string B64(byte[] bytes) => Convert.ToBase64String(bytes, Base64FormattingOptions.InsertLineBreaks);
}
