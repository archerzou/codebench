using System.Reflection;
using CodeBench.Contracts;
using NATS.Client.JetStream.Models;
using NATS.Client.ObjectStore;
using Web.Api.Messaging;

namespace Web.Api.UnitTests.Messaging;

/// <summary>2.3.2 / 2.3.3: the topology as configured — names from Contracts, work-queue streams, 1 h jobs, file storage.</summary>
public sealed class JetStreamSetupTests
{
    private static IEnumerable<string> AllSubjects() => typeof(Subjects)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral)
        .Select(f => (string)f.GetRawConstantValue()!);

    /// <summary>NATS <c>&gt;</c> wildcard: <c>jobs.&gt;</c> matches one or more tokens after <c>jobs.</c>.</summary>
    private static bool Captures(string filter, string subject) =>
        filter.EndsWith(".>", StringComparison.Ordinal)
            ? subject.StartsWith(filter[..^1], StringComparison.Ordinal) && subject.Length > filter.Length - 1
            : subject == filter;

    [Fact]
    public void JobsStream_Should_BeAOneHourWorkQueue_When_Configured()
    {
        StreamConfig jobs = JetStreamSetup.JobsStream();

        jobs.Name.ShouldBe("JOBS");
        jobs.Subjects.ShouldBe(["jobs.>"]);
        jobs.Retention.ShouldBe(StreamConfigRetention.Workqueue);
        jobs.Storage.ShouldBe(StreamConfigStorage.File);
        jobs.MaxAge.ShouldBe(TimeSpan.FromHours(1));
        jobs.DuplicateWindow.ShouldBe(TimeSpan.FromMinutes(10));
    }

    [Fact]
    public void ResultsStream_Should_BeAWorkQueue_When_Configured()
    {
        StreamConfig results = JetStreamSetup.ResultsStream();

        results.Name.ShouldBe("RESULTS");
        results.Subjects.ShouldBe(["results.>"]);
        results.Retention.ShouldBe(StreamConfigRetention.Workqueue);
        results.Storage.ShouldBe(StreamConfigStorage.File);
    }

    [Fact]
    public void ProblemBundlesBucket_Should_UseTheContractName_When_Configured()
    {
        NatsObjConfig bucket = JetStreamSetup.ProblemBundlesBucket();

        bucket.Bucket.ShouldBe("problem-bundles");
        bucket.Storage.ShouldBe(NatsObjStorageType.File);
        Buckets.ProblemBundleKey("sum-of-evens", 3).ShouldBe("sum-of-evens/v3");
    }

    [Fact]
    public void Streams_Should_CaptureEverySubjectExactlyOnce_When_SubjectsAreAdded()
    {
        string[] filters = [.. new[] { JetStreamSetup.JobsStream(), JetStreamSetup.ResultsStream() }.SelectMany(s => s.Subjects!)];

        // A subject no stream captures is published into the void ("no responders"); one captured twice is rejected.
        AllSubjects().ShouldAllBe(subject => filters.Count(filter => Captures(filter, subject)) == 1);
    }
}
