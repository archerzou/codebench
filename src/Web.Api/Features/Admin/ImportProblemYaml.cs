using System.Text;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Common.Endpoints;
using Web.Api.Common.Extensions;
using Web.Api.Common.Messaging;
using Web.Api.Database;
using Web.Api.Database.Seeding;
using Web.Api.Features.Problems;

namespace Web.Api.Features.Admin;

/// <summary>
/// <c>POST /admin/problems/import</c> with a <c>problem.yaml</c> body (the seed format of <c>problems/&lt;slug&gt;/</c>, guide 09)
/// — creates a <b>Draft</b> with its tests (3A.5); like any draft it goes live through Validate → Publish.
/// <list type="bullet">
/// <item>Read by the seeder's own <see cref="ProblemDefinitionReader"/> (unknown keys rejected, kebab slug, ≥ 1 visible test,
/// unique test names, …), then held to the same rules as <c>CreateProblem</c> / <c>CreateTestCase</c>, so an import
/// can't create what the editor couldn't. Any of it → 400 <c>Problems.InvalidYaml</c> naming the problem.</item>
/// <item>A slug already in use → 409 <c>Problems.SlugTaken</c> (pre-check + unique index).</item>
/// <item>201 + <c>Location</c> + <c>ETag</c>, as <c>CreateProblem</c>.</item>
/// </list>
/// </summary>
public static class ImportProblemYaml
{
    /// <summary>Upper bound for an uploaded file: a seed file is a few KB; large inputs belong in generators.</summary>
    public const int MaxYamlBytes = 512 * 1024;

    private static readonly ProblemContentValidator ContentRules = new();
    private static readonly TestCaseContentValidator TestRules = new();

    public sealed record Command(string Yaml) : ICommand<Response>;

    public sealed record Response(Guid Id, string Slug, string ETag, int TestCount);

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.Yaml).NotEmpty().MaximumLength(MaxYamlBytes);
        }
    }

    internal sealed class Handler(ApplicationDbContext db, IDateTimeProvider clock) : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            ProblemDefinition definition;
            try
            {
                definition = ProblemDefinitionReader.Read(command.Yaml, "problem.yaml");
            }
            catch (ProblemDefinitionException exception)
            {
                return Result.Failure<Response>(ProblemErrors.InvalidYaml(exception.Message));
            }

            ProblemContent content = definition.ToContent();
            List<TestCaseContent> tests = [.. definition.Tests.Select(t => t.ToContent())];
            string? broken = BrokenRules(content, tests);
            if (broken is not null)
            {
                return Result.Failure<Response>(ProblemErrors.InvalidYaml($"problem.yaml: {broken}"));
            }

            if (await db.Problems.AnyAsync(p => p.Slug == content.Slug, cancellationToken))
            {
                return Result.Failure<Response>(ProblemErrors.SlugTaken(content.Slug));
            }

            var problem = Problem.CreateDraft(content, clock.UtcNow);
            db.Problems.Add(problem);
            db.TestCases.AddRange(tests.Select((test, order) => TestCase.Create(problem.Id, order, test)));

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Result.Failure<Response>(ProblemErrors.SlugTaken(content.Slug));
            }

            return new Response(problem.Id, problem.Slug, ProblemETag.Format(ProblemETag.Of(db, problem)), tests.Count);
        }

        /// <summary>The editor's rules (<see cref="ProblemContentValidator"/>, <see cref="TestCaseContentValidator"/>), joined, or null.</summary>
        private static string? BrokenRules(ProblemContent content, List<TestCaseContent> tests)
        {
            List<string> errors = [.. ContentRules.Validate(content).Errors.Select(e => e.ErrorMessage)];
            foreach (TestCaseContent test in tests)
            {
                ValidationResult result = TestRules.Validate(test);
                errors.AddRange(result.Errors.Select(e => $"test '{test.Name}': {e.ErrorMessage}"));
            }

            return errors.Count == 0 ? null : string.Join("; ", errors);
        }
    }

    public sealed class Endpoint : IAdminEndpoint
    {
        public void MapEndpoint(RouteGroupBuilder admin)
        {
            admin.MapPost("problems/import", async (HttpContext httpContext, ICommandHandler<Command, Response> handler, CancellationToken cancellationToken) =>
            {
                // The body is the YAML text itself. Cap it before reading (Kestrel answers 413 past the limit).
                if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                {
                    limit.MaxRequestBodySize = MaxYamlBytes;
                }

                using var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8);
                string yaml = await reader.ReadToEndAsync(cancellationToken);

                return (await handler.Handle(new Command(yaml), cancellationToken)).Match(
                    created =>
                    {
                        httpContext.Response.Headers.ETag = created.ETag;
                        return Results.Created($"/admin/problems/{created.Id}", created);
                    },
                    CustomResults.Problem);
            })
            .HasPermission(Permissions.ProblemsWrite)
            .Accepts<string>("application/yaml", "text/yaml", "text/plain")
            .WithName(nameof(ImportProblemYaml))
            .Produces<Response>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status413PayloadTooLarge);
        }
    }
}
