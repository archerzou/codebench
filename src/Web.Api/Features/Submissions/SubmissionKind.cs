namespace Web.Api.Features.Submissions;

/// <summary>A Run grades the visible tests only (anonymous allowed on free problems); a Submit grades all tests.</summary>
public enum SubmissionKind
{
    Run,
    Submit
}
