using Web.Api.Messaging;

namespace Web.Api.UnitTests.Messaging;

/// <summary>2.5.1: the polling cadence — 500 ms normally, at once after a full batch, doubling backoff while NATS is down.</summary>
public sealed class OutboxPublisherTests
{
    private static readonly TimeSpan Poll = OutboxPublisher.PollInterval;

    [Theory]
    [InlineData(0, 0)]    // idle
    [InlineData(3, 0)]    // partial batch
    [InlineData(2, 1)]    // some got through: NATS is up
    public void NextDelay_Should_PollAgainAfter500Ms_When_TheBatchWasNotFull(int published, int failed)
    {
        OutboxPublisher.NextDelay(new OutboxPublisher.BatchResult(published, failed), TimeSpan.FromSeconds(8)).ShouldBe(Poll);
    }

    [Fact]
    public void NextDelay_Should_RunAgainAtOnce_When_TheBatchWasFull()
    {
        OutboxPublisher.NextDelay(new OutboxPublisher.BatchResult(OutboxPublisher.BatchSize, 0), Poll).ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void NextDelay_Should_BackOffUpTo30Seconds_When_NothingGetsThrough()
    {
        var down = new OutboxPublisher.BatchResult(0, OutboxPublisher.MaxConsecutiveFailures);

        TimeSpan delay = Poll;
        List<TimeSpan> delays = [];
        for (int i = 0; i < 8; i++)
        {
            delay = OutboxPublisher.NextDelay(down, delay);
            delays.Add(delay);
        }

        delays.Take(3).ShouldBe([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)]);
        delays[^1].ShouldBe(OutboxPublisher.MaxBackoff);
        OutboxPublisher.NextDelay(new OutboxPublisher.BatchResult(1, 0), delay).ShouldBe(Poll);   // recovered
    }

    [Fact]
    public void NextDelay_Should_StartBackingOffFromThePollInterval_When_PreviousWasZero()
    {
        OutboxPublisher.NextDelay(new OutboxPublisher.BatchResult(0, 1), TimeSpan.Zero).ShouldBe(TimeSpan.FromSeconds(1));
    }
}
