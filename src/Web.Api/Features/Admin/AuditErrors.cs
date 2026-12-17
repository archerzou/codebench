using Web.Api.Common;

namespace Web.Api.Features.Admin;

public static class AuditErrors
{
    public static readonly Error UnknownEntityType = Error.Problem(
        "AuditLogs.UnknownEntityType",
        "Unknown entity. Use entity=problem, entity=testCase or entity=user.");
}
