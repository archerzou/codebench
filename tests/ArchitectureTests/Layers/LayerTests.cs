using NetArchTest.Rules;
using Shouldly;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Messaging;

namespace ArchitectureTests.Layers;

public class LayerTests : BaseTest
{
    private const string AdminNamespace = "Web.Api.Features.Admin";

    [Fact]
    public void CommandAndQueryHandlers_Should_BeSealed()
    {
        TestResult result = Types.InAssembly(WebApiAssembly)
            .That()
            .ImplementInterface(typeof(ICommandHandler<>))
            .Or()
            .ImplementInterface(typeof(ICommandHandler<,>))
            .Or()
            .ImplementInterface(typeof(IQueryHandler<,>))
            .Should()
            .BeSealed()
            .GetResult();

        result.IsSuccessful.ShouldBeTrue();
    }

    [Fact]
    public void Endpoints_Should_BeSealed()
    {
        TestResult result = Types.InAssembly(WebApiAssembly)
            .That()
            .ImplementInterface(typeof(IEndpoint))
            .Or()
            .ImplementInterface(typeof(IAdminEndpoint))
            .Should()
            .BeSealed()
            .GetResult();

        result.IsSuccessful.ShouldBeTrue();
    }

    [Fact]
    public void AdminEndpoints_Should_LiveInFeaturesAdmin()
    {
        // EP-04 / 3A.1: admin slices are in Features/Admin/ and nowhere else.
        TestResult result = Types.InAssembly(WebApiAssembly)
            .That()
            .ImplementInterface(typeof(IAdminEndpoint))
            .Should()
            .ResideInNamespace(AdminNamespace)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void FeaturesAdmin_Should_MapOnlyThroughTheAdminGroup()
    {
        // An IEndpoint in Features/Admin would be mapped at the root, outside /admin and its admin:access check.
        TestResult result = Types.InAssembly(WebApiAssembly)
            .That()
            .ResideInNamespace(AdminNamespace)
            .Should()
            .NotImplementInterface(typeof(IEndpoint))
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }
}
