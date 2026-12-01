// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Infrastructure.Platform;

namespace Aftory.Api.Http;

/// <summary>Sets the actor and correlation id that every audit event and job of this request carries.</summary>
internal sealed class AuditContextMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context, AuditContext audit)
    {
        var userId = context.User.UserId();
        audit.Set(userId is null ? "anonymous" : AuditContext.User, userId?.ToString(), context.TraceIdentifier);
        return next(context);
    }
}
