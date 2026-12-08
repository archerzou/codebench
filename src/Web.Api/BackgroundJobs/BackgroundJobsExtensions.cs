namespace Web.Api.BackgroundJobs;

internal static class BackgroundJobsExtensions
{
    /// <summary>Periodic jobs that aren't messaging (AR-07).</summary>
    internal static IServiceCollection AddBackgroundJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<StaleSubmissionsOptions>(configuration.GetSection(StaleSubmissionsOptions.SectionName));
        services.AddSingleton<StaleSubmissionsBackgroundService>();
        services.AddHostedService(sp => sp.GetRequiredService<StaleSubmissionsBackgroundService>());

        return services;
    }
}
