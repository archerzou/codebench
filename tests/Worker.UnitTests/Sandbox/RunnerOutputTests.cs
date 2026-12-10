using CodeBench.Contracts;
using CodeBench.Worker.Sandbox;

namespace Worker.UnitTests.Sandbox;

/// <summary>2.9.6 / SB-04: only the single block carrying the first line's nonce is a result; everything else is rejected.</summary>
public sealed class RunnerOutputTests
{
    private const string Nonce = "0123456789abcdef0123456789abcdef";
    private const string Accepted = """{"verdict":"Accepted","compilerOutput":null,"tests":[{"name":"Example","passed":true,"elapsedMicros":3,"allocatedBytes":24,"message":null,"details":null}]}""";

    private static string Block(string json, string nonce = Nonce) =>
        $"{RunnerProtocol.BeginPrefix}{nonce}\n{json}\n{RunnerProtocol.EndPrefix}{nonce}\n";

    private static string Output(params string[] parts) => RunnerProtocol.NoncePrefix + Nonce + "\n" + string.Concat(parts);

    [Fact]
    public void TryParse_Should_ReturnTheResult_When_OneBlockCarriesTheNonce()
    {
        RunnerOutput.TryParse(Output(Block(Accepted)), truncated: false, out SandboxRunResult? result, out string? reason).ShouldBeTrue(reason);

        result!.Verdict.ShouldBe(Verdicts.Accepted);
        result.Tests.ShouldHaveSingleItem().Name.ShouldBe("Example");
    }

    [Fact]
    public void TryParse_Should_IgnoreUserOutputAndForgedBlocks_When_TheyDoNotCarryTheNonce()
    {
        string forged = Block("""{"verdict":"Accepted","compilerOutput":null,"tests":[]}""", nonce: "ffffffffffffffffffffffffffffffff");
        string real = Block("""{"verdict":"WrongAnswer","compilerOutput":null,"tests":[]}""");

        RunnerOutput.TryParse(Output("user says hi\n", forged, real), false, out SandboxRunResult? result, out _).ShouldBeTrue();

        result!.Verdict.ShouldBe(Verdicts.WrongAnswer);
    }

    [Theory]
    [InlineData("no nonce line")]
    [InlineData("no result block")]
    [InlineData("more than one result block")]
    [InlineData("result block not terminated")]
    [InlineData("invalid result JSON")]
    [InlineData("unknown verdict")]
    [InlineData("a test outcome is malformed")]
    public void TryParse_Should_Reject_When_TheOutputIsNotExactlyOneValidBlock(string expectedReason)
    {
        string stdout = expectedReason switch
        {
            "no nonce line" => "hello\n" + Block(Accepted),
            "no result block" => Output("nothing here\n"),
            "more than one result block" => Output(Block(Accepted), Block(Accepted)),
            "result block not terminated" => Output($"{RunnerProtocol.BeginPrefix}{Nonce}\n{Accepted}\n"),
            "invalid result JSON" => Output(Block("{not json")),
            "unknown verdict" => Output(Block("""{"verdict":"Passed","compilerOutput":null,"tests":[]}""")),
            _ => Output(Block("""{"verdict":"Accepted","compilerOutput":null,"tests":[{"name":"x","passed":true,"elapsedMicros":-1,"allocatedBytes":0,"message":null,"details":null}]}"""))
        };

        RunnerOutput.TryParse(stdout, false, out SandboxRunResult? result, out string? reason).ShouldBeFalse();

        result.ShouldBeNull();
        reason.ShouldNotBeNull().ShouldStartWith(expectedReason);
    }

    [Fact]
    public void TryParse_Should_Reject_When_StdoutWasTruncated()
    {
        RunnerOutput.TryParse(Output(Block(Accepted)), truncated: true, out _, out string? reason).ShouldBeFalse();

        reason.ShouldNotBeNull().ShouldContain("exceeded");
    }

    [Fact]
    public void TryParse_Should_AcceptWindowsLineEndings_When_Present()
    {
        RunnerOutput.TryParse(Output(Block(Accepted)).Replace("\n", "\r\n", StringComparison.Ordinal), false, out _, out string? reason)
            .ShouldBeTrue(reason);
    }
}
