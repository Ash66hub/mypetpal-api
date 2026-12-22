using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;

namespace mypetpal.Auth
{
    public static class CallerExtensions
    {
        public static long? GetUserId(this ClaimsPrincipal? principal) =>
            long.TryParse(principal?.FindFirst(TokenService.UserIdClaim)?.Value, out var id) ? id : null;

        public static bool IsUser(this ClaimsPrincipal? principal, long userId) =>
            principal.GetUserId() == userId;

        public static string GetCallerId(this HubCallerContext context) =>
            context.User.GetUserId()?.ToString() ?? throw new HubException("Not signed in.");

        // Clients still send their own ID. It is only ever compared, never trusted.
        public static string RequireSelf(this HubCallerContext context, string userId)
        {
            var callerId = context.GetCallerId();
            return callerId == userId ? callerId : throw new HubException("Not allowed.");
        }

        // For minimal APIs that take the caller's ID as a query parameter
        public static RouteHandlerBuilder RequireCallerIs(this RouteHandlerBuilder builder, string queryName) =>
            builder.AddEndpointFilter(async (context, next) =>
                long.TryParse(context.HttpContext.Request.Query[queryName].ToString(), out var id)
                    && context.HttpContext.User.IsUser(id)
                    ? await next(context)
                    : Results.Forbid());
    }
}
