using Budgee.Application.Shared;
namespace Budgee.Api.Security;

public sealed class CurrentUser(IHttpContextAccessor accessor, JobTenant job) : ICurrentUser
{
    public Guid Id => job.UserId ?? (Guid.TryParse(accessor.HttpContext?.User.FindFirst("sub")?.Value, out var id) ? id : Guid.Empty);
}

// Set only by the scheduled job runner, inside its own DI scope, from a claimed job's
// owner. HTTP requests never set it, so a request's identity always comes from its JWT.
public sealed class JobTenant
{
    public Guid? UserId { get; private set; }
    public void Use(Guid userId)
    {
        if (userId == Guid.Empty || UserId is not null) throw new InvalidOperationException("A job scope serves exactly one tenant.");
        UserId = userId;
    }
}
