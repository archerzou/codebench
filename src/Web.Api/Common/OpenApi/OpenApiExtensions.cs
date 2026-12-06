using Microsoft.AspNetCore.OpenApi;
using Scalar.AspNetCore;

namespace Web.Api.Common.OpenApi;

/// <summary>The OpenAPI document (with the Clerk bearer scheme) and its Scalar UI, mapped in Development only.</summary>
internal static class OpenApiExtensions
{
    internal static IServiceCollection AddOpenApiWithAuth(this IServiceCollection services)
    {
        services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecuritySchemeTransformer>());

        return services;
    }

    internal static WebApplication MapOpenApiWithScalar(this WebApplication app)
    {
        app.MapOpenApi();
        app.MapScalarApiReference();

        return app;
    }
}
