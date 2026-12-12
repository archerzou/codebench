using System.Diagnostics;
using System.Text.Json;
using CodeBench.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NATS.Client.ObjectStore;
using Web.Api;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Messaging;

namespace IntegrationTests.Messaging;

/// <summary>
/// 2.4 against real Postgres + NATS: seeding writes <c>{slug}/v{version}</c> with every test (hidden ones included),
/// a key is never overwritten (MQ-06), and problems without a bundle are back-filled — on demand and at API start.
/// </summary>
public sealed class ProblemBundlePublisherTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly DateTime Now = new(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc);

    private async Task<INatsObjStore> BucketAsync() =>
        await Factory.Services.GetRequiredService<INatsObjContext>().CreateObjectStoreAsync(JetStreamSetup.ProblemBundlesBucket());

    private async Task<ProblemBundle?> ReadBundleAsync(string key)
    {
        INatsObjStore bucket = await BucketAsync();
        try
        {
            byte[] bytes = await bucket.GetBytesAsync(key);
            return JsonSerializer.Deserialize<ProblemBundle>(bytes, JsonSerializerOptions.Web);
        }
        catch (NatsObjNotFoundException)
        {
            return null;
        }
    }

    private async Task<T> WithPublisherAsync<T>(Func<ProblemBundlePublisher, Task<T>> action)
    {
        using IServiceScope scope = Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ProblemBundlePublisher>());
    }

    /// <summary>A published problem saved straight to the database — no seeder, so no bundle yet.</summary>
    private async Task<Problem> InsertPublishedAsync(string signature = "public int F()")
    {
        var problem = Problem.CreateDraft(new ProblemContent
        {
            Slug = $"bundle-{Guid.NewGuid():N}"[..30],
            Title = "Bundle test",
            Track = Track.Algorithms,
            Difficulty = Difficulty.Easy,
            GraderKind = GraderKind.Algorithms,
            IsFree = true,
            Signature = signature,
            StatementMarkdown = "Return 1.",
            StarterCode = "public class Solution { }",
            ReferenceSolution = "public class Solution { public int F() => 1; }"
        }, Now);
        problem.Publish(Now);
        await WithDbAsync(async db =>
        {
            db.Problems.Add(problem);
            db.TestCases.Add(TestCase.Create(problem.Id, 0, new TestCaseContent { Name = "Example", ArgsJson = "[]", ExpectedJson = "1" }));
            db.TestCases.Add(TestCase.Create(problem.Id, 1, new TestCaseContent { Name = "Hidden", IsHidden = true, ArgsJson = "[]", ExpectedJson = "1" }));
            return await db.SaveChangesAsync();
        });
        return problem;
    }

    [Fact]
    public async Task Seeder_Should_WriteABundleWithHiddenTests_When_ProblemsAreSeeded()
    {
        await SeedProblemsAsync();

        ProblemBundle? bundle = await ReadBundleAsync(Buckets.ProblemBundleKey("sum-of-evens", 1));

        bundle.ShouldNotBeNull();
        bundle.Signature.ShouldBe("public long SumOfEvens(int[] nums)");
        bundle.GraderKind.ShouldBe("algorithms");
        bundle.Tests.Count(t => !t.IsHidden).ShouldBe(3);
        bundle.Tests.Where(t => t.IsHidden).Select(t => t.Name).ShouldBe(["All odd", "200k elements"], ignoreOrder: true);
    }

    [Fact]
    public async Task PublishAsync_Should_NeverOverwrite_When_TheKeyExists()
    {
        Problem problem = await InsertPublishedAsync(signature: "public int Original()");
        ProblemBundlePublisher.PublishedBundle first = await WithPublisherAsync(p => p.PublishAsync(problem.Id, CancellationToken.None));

        // Same version, different content (only possible by bypassing the domain): the stored bundle must not change.
        await WithDbAsync(db => db.Problems.Where(p => p.Id == problem.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.Signature, "public int Changed()")));
        ProblemBundlePublisher.PublishedBundle second = await WithPublisherAsync(p => p.PublishAsync(problem.Id, CancellationToken.None));

        first.ShouldBe(new ProblemBundlePublisher.PublishedBundle($"{problem.Slug}/v1", Written: true));
        second.ShouldBe(new ProblemBundlePublisher.PublishedBundle($"{problem.Slug}/v1", Written: false));
        (await ReadBundleAsync(first.Key))!.Signature.ShouldBe("public int Original()");
    }

    [Fact]
    public async Task BackfillAsync_Should_WriteMissingBundles_When_ProblemsHaveNone()
    {
        Problem problem = await InsertPublishedAsync();
        string key = Buckets.ProblemBundleKey(problem.Slug, 1);
        (await ReadBundleAsync(key)).ShouldBeNull();

        IReadOnlyList<string> written = await WithPublisherAsync(p => p.BackfillAsync(CancellationToken.None));

        written.ShouldContain(key);
        (await ReadBundleAsync(key))!.Tests.Select(t => t.Name).ShouldBe(["Example", "Hidden"]);
        (await WithPublisherAsync(p => p.BackfillAsync(CancellationToken.None))).ShouldNotContain(key);   // idempotent
    }

    [Fact]
    public async Task ProblemBundleBackfill_Should_WriteMissingBundles_When_TheApiStarts()
    {
        Problem problem = await InsertPublishedAsync();
        string key = Buckets.ProblemBundleKey(problem.Slug, 1);

        // A fresh API host over the same database + NATS: its start-up back-fill must find the bundle-less problem.
        using WebApplicationFactory<Program> restarted = Factory.WithWebHostBuilder(_ => { });
        using HttpClient client = restarted.CreateClient();   // starts the host and its hosted services

        var clock = Stopwatch.StartNew();
        while (await ReadBundleAsync(key) is null && clock.Elapsed < TimeSpan.FromSeconds(15))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }

        (await ReadBundleAsync(key)).ShouldNotBeNull();
    }

    [Fact]
    public async Task PublishAsync_Should_Throw_When_ProblemIsADraft()
    {
        var draft = Problem.CreateDraft(new ProblemContent
        {
            Slug = $"draft-{Guid.NewGuid():N}"[..30],
            Title = "Draft",
            Track = Track.Algorithms,
            Difficulty = Difficulty.Easy,
            GraderKind = GraderKind.Algorithms,
            IsFree = true,
            Signature = "public int F()",
            StatementMarkdown = "x",
            StarterCode = "x",
            ReferenceSolution = "x"
        }, Now);
        await WithDbAsync(db =>
        {
            db.Problems.Add(draft);
            return db.SaveChangesAsync();
        });

        await Should.ThrowAsync<InvalidOperationException>(() => WithPublisherAsync(p => p.PublishAsync(draft.Id, CancellationToken.None)));
        (await ReadBundleAsync(Buckets.ProblemBundleKey(draft.Slug, 0))).ShouldBeNull();
        (await ReadBundleAsync(Buckets.ProblemBundleKey(draft.Slug, 1))).ShouldBeNull();
    }
}
