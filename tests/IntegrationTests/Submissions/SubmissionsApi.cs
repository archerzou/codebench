using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Web.Api.Database;
using Web.Api.Messaging;

namespace IntegrationTests.Submissions;

/// <summary>Shared by the Submissions slice tests: a valid solution body, the 202 contract, and the outbox lookup.</summary>
internal static class SubmissionsApi
{
    public const string Code = "public class Solution { public long SumOfEvens(int[] nums) => 0; }";

    /// <summary>Asserts the 202 contract (EP-06): <c>{ id }</c> body and <c>Location: /submissions/{id}</c>.</summary>
    public static async Task<Guid> AcceptedIdAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Guid id = body.GetProperty("id").GetGuid();
        response.Headers.Location!.OriginalString.ShouldBe($"/submissions/{id}");
        return id;
    }

    /// <summary>The outbox row for a submission, found through the jsonb payload the worker will read.</summary>
    public static async Task<OutboxMessage> OutboxRowAsync(ApplicationDbContext db, Guid submissionId)
    {
        string key = submissionId.ToString();
        Guid messageId = await db.Database.SqlQuery<Guid>(
            $"SELECT id AS \"Value\" FROM outbox_messages WHERE payload ->> 'submissionId' = {key}").SingleAsync();
        return await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == messageId);
    }
}
