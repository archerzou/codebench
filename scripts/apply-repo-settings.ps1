<#
.SYNOPSIS
    Applies CodeBench's GitHub repository settings (build plan 3.5) from files in the repo. Dry run by default.

.DESCRIPTION
    - Ruleset "main" from .github/rulesets/main.json: no deletion, no force-push, changes only through a pull
      request (0 approvals - one maintainer can't approve their own PR; conversations must be resolved), and the
      `ci` jobs must be green: dotnet, rules, frontend (web), frontend (marketing), compose-build.
      sandbox-images / e2e are not required: they run only on matching paths / nightly, and a required check that
      never runs blocks the PR forever.
    - Dependabot security updates + vulnerability alerts on (version updates come from .github/dependabot.yml).
    - Secret scanning + push protection: verified on, reported only.

    Without -Apply nothing changes: the script prints the current state and what it would do.
    Needs the GitHub CLI signed in with admin rights on the repository.

.EXAMPLE
    powershell -File scripts/apply-repo-settings.ps1            # dry run
    powershell -File scripts/apply-repo-settings.ps1 -Apply
#>
[CmdletBinding()]
param(
    [string]$Repository = 'archerzou/codebench',
    [switch]$Apply
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$rulesetFile = Join-Path $root '.github/rulesets/main.json'

# gh writes errors to stderr; under 'Stop' Windows PowerShell 5.1 would turn them into terminating errors.
function Invoke-Gh([string[]]$arguments) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & gh @arguments 2>&1
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Text = (@($output) -join "`n") }
    }
    finally { $ErrorActionPreference = $previous }
}

$desired = Get-Content $rulesetFile -Raw | ConvertFrom-Json
Write-Host "Repository $Repository - $(if ($Apply) { 'APPLY' } else { 'dry run (use -Apply to change settings)' })" -ForegroundColor Cyan

# ---------------------------------------------------------------- ruleset "main"
$list = Invoke-Gh @('api', "repos/$Repository/rulesets")
if ($list.ExitCode -ne 0) { throw "Can't read rulesets: $($list.Text)" }
# Into a variable first: Windows PowerShell 5.1's ConvertFrom-Json emits a JSON array as ONE pipeline object, so
# filtering it directly would pass the whole array (and `.id` would become "1 2" with two rulesets).
$rulesets = ConvertFrom-Json -InputObject $list.Text
$existing = @($rulesets | Where-Object { $_.name -eq $desired.name })
$checks = ($desired.rules | Where-Object { $_.type -eq 'required_status_checks' }).parameters.required_status_checks.context -join ', '
if ($existing.Count -gt 0) {
    Write-Host "ruleset '$($desired.name)' exists (id $($existing[0].id)) - would update it. Required checks: $checks"
    $method = 'PUT'; $path = "repos/$Repository/rulesets/$($existing[0].id)"
}
else {
    Write-Host "ruleset '$($desired.name)' missing - would create it. Required checks: $checks"
    $method = 'POST'; $path = "repos/$Repository/rulesets"
}
if ($Apply) {
    $result = Invoke-Gh @('api', '--method', $method, $path, '--input', $rulesetFile)
    if ($result.ExitCode -ne 0) { throw "Ruleset $method failed: $($result.Text)" }
    Write-Host "ruleset '$($desired.name)' $(if ($method -eq 'POST') { 'created' } else { 'updated' })" -ForegroundColor Green
}

# ---------------------------------------------------------------- Dependabot alerts + security updates
$alerts = Invoke-Gh @('api', "repos/$Repository/vulnerability-alerts", '--silent')
$alertsOn = $alerts.ExitCode -eq 0   # 204 = enabled, 404 = disabled
$repo = (Invoke-Gh @('api', "repos/$Repository")).Text | ConvertFrom-Json
$security = $repo.security_and_analysis
Write-Host ("vulnerability alerts: {0}; Dependabot security updates: {1}" -f $(if ($alertsOn) { 'on' } else { 'off' }), $security.dependabot_security_updates.status)
if ($Apply) {
    if (-not $alertsOn) {
        $r = Invoke-Gh @('api', '--method', 'PUT', "repos/$Repository/vulnerability-alerts", '--silent')
        if ($r.ExitCode -ne 0) { throw "Enabling vulnerability alerts failed: $($r.Text)" }
    }
    if ($security.dependabot_security_updates.status -ne 'enabled') {
        $r = Invoke-Gh @('api', '--method', 'PUT', "repos/$Repository/automated-security-fixes", '--silent')
        if ($r.ExitCode -ne 0) { throw "Enabling Dependabot security updates failed: $($r.Text)" }
    }
    Write-Host 'vulnerability alerts + Dependabot security updates: on' -ForegroundColor Green
}

# ---------------------------------------------------------------- secret scanning (report only)
Write-Host ("secret scanning: {0}; push protection: {1}" -f $security.secret_scanning.status, $security.secret_scanning_push_protection.status)
if ($security.secret_scanning.status -ne 'enabled' -or $security.secret_scanning_push_protection.status -ne 'enabled') {
    Write-Host 'secret scanning / push protection are OFF - turn them on in Settings > Code security' -ForegroundColor Yellow
}
