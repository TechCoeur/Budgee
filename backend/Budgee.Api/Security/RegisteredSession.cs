using System.Security.Claims;

namespace Budgee.Api.Security;

public static class RegisteredSession
{
    public static bool IsValid(ClaimsPrincipal? principal)
    {
        if (principal is null) return false;
        var subjects = principal.FindAll("sub").ToArray();
        var roles = principal.FindAll("role").ToArray();
        var anonymous = principal.FindAll("is_anonymous").ToArray();
        var sessions = principal.FindAll("session_id").ToArray();
        return subjects.Length == 1 && Guid.TryParse(subjects[0].Value, out var user) && user != Guid.Empty &&
            roles.Length == 1 && roles[0].Value == "authenticated" &&
            anonymous.Length == 1 && anonymous[0].ValueType == ClaimValueTypes.Boolean && anonymous[0].Value == "false" &&
            sessions.Length == 1 && Guid.TryParse(sessions[0].Value, out var session) && session != Guid.Empty;
    }
}
