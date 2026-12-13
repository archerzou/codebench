<#
.SYNOPSIS
    Deploy CodeBench from GHCR on this machine (build plan 3.6) - the Windows twin of deploy/update.sh.

.DESCRIPTION
    GHCR login (only if GHCR_READ_TOKEN is set; piped, never echoed) -> pull -> migrate + seed (a failed migration
    stops here, before the new API starts) -> up --wait -> /health -> prune dangling images -> deploy-history.log.
    Uses deploy/.env and the base compose file (no dev ports) with the app + grading profiles.

.PARAMETER Tag
    'latest' (default) or the full 40-character commit SHA images.yml tagged - pin or roll back.
.PARAMETER SandboxTag
    Sandbox image tag; default SANDBOX_TAG from deploy/.env, else 'latest'.
.PARAMETER Previous
    Roll back to the deploy before the current one (deploy/deploy-history.log).
.PARAMETER DryRun
    Print the commands, change nothing.

.EXAMPLE
    powershell -File deploy/update.ps1
    powershell -File deploy/update.ps1 -Tag 7db1f1eff8ad17c1b9d105efe392e98d39dee10b
    powershell -File deploy/update.ps1 -Previous
#>
[CmdletBinding()]
param(
    [string]$Tag = '',
    [string]$SandboxTag = '',
    [switch]$Previous,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$envFile = Join-Path $here '.env'
$history = Join-Path $here 'deploy-history.log'
$compose = @('compose', '-f', (Join-Path $here 'docker-compose.yml'), '--env-file', $envFile, '--profile', 'app', '--profile', 'grading')

# Native commands: stderr must not become terminating errors (PowerShell 5.1); the exit code decides.
function Invoke-Step([string]$exe, [string[]]$arguments, [switch]$Quiet) {
    if ($DryRun) { Write-Host "+ $exe $($arguments -join ' ')"; return }
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        if ($Quiet) { & $exe @arguments *> $null } else { & $exe @arguments }
        if ($LASTEXITCODE -ne 0) { throw "$exe $($arguments -join ' ') failed (exit $LASTEXITCODE)" }
    }
    finally { $ErrorActionPreference = $previousPreference }
}

function Test-ValidTag([string]$value) { $value -ceq 'latest' -or $value -cmatch '^[0-9a-f]{40}$' }

if (-not (Test-Path $envFile)) { throw 'deploy/.env missing - copy deploy/.env.example and fill it in' }
# Only the keys this script needs; values are never printed.
function Get-EnvValue([string]$name) {
    $line = Get-Content $envFile | Where-Object { $_ -match "^$name=" } | Select-Object -Last 1
    if (-not $line) { return '' }
    return ($line.Substring($name.Length + 1) -split '\s', 2)[0] -replace '^#.*$', ''
}

if ($Previous) {
    if ($Tag) { throw '-Previous takes no -Tag' }
    $lines = @(if (Test-Path $history) { Get-Content $history })
    if ($lines.Count -lt 2) { throw 'no previous deploy in deploy/deploy-history.log' }
    $line = $lines[$lines.Count - 2]
    if ($line -notmatch 'revision=([0-9a-f]{40})') { throw "previous deploy has no known revision: $line" }
    $Tag = $Matches[1]
    if (-not $SandboxTag -and $line -match 'sandbox_tag=(\S+)') { $SandboxTag = $Matches[1] }
    Write-Host "rolling back to $Tag (from: $line)"
}

if (-not $Tag) { $Tag = 'latest' }
if (-not $SandboxTag) { $SandboxTag = Get-EnvValue 'SANDBOX_TAG' }
if (-not $SandboxTag) { $SandboxTag = 'latest' }
if (-not (Test-ValidTag $Tag)) { throw "tag must be 'latest' or a full 40-character commit SHA (got '$Tag')" }
if (-not (Test-ValidTag $SandboxTag)) { throw "sandbox tag must be 'latest' or a full 40-character commit SHA (got '$SandboxTag')" }
$env:TAG = $Tag                  # the process environment beats --env-file in compose
$env:SANDBOX_TAG = $SandboxTag

$owner = Get-EnvValue 'GHCR_OWNER'
if (-not $owner) { throw 'GHCR_OWNER missing in deploy/.env' }
Write-Host "Deploying ghcr.io/$owner/codebench-*:$Tag (sandbox :$SandboxTag)$(if ($DryRun) { ' - dry run' })"

# 1. Registry login - only with a configured read token (public packages need none). Piped, never echoed.
$token = Get-EnvValue 'GHCR_READ_TOKEN'
if ($token) {
    if ($DryRun) { Write-Host '+ docker login ghcr.io -u <GHCR_USERNAME> --password-stdin   (token from deploy/.env)' }
    else {
        # Not `$token | docker login`: with a UTF-8 console, Windows PowerShell 5.1 / .NET Framework open the child's
        # stdin with a BOM-emitting UTF-8 writer (written as soon as the stream is created), so the registry receives
        # "<BOM>token" and answers "denied". Start docker with a BOM-free input encoding, then write the exact token.
        $start = New-Object System.Diagnostics.ProcessStartInfo 'docker'
        $start.Arguments = "login ghcr.io -u $(Get-EnvValue 'GHCR_USERNAME') --password-stdin"
        $start.UseShellExecute = $false
        $start.RedirectStandardInput = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $savedEncoding = [Console]::InputEncoding
        [Console]::InputEncoding = New-Object System.Text.UTF8Encoding $false
        try { $login = [System.Diagnostics.Process]::Start($start) }
        finally { [Console]::InputEncoding = $savedEncoding }
        $login.StandardInput.Write($token)
        $login.StandardInput.Close()
        $loginError = $login.StandardError.ReadToEnd()
        [void]$login.StandardOutput.ReadToEnd()
        $login.WaitForExit()
        if ($login.ExitCode -ne 0) { throw "docker login ghcr.io failed - check GHCR_USERNAME / GHCR_READ_TOKEN ($($loginError.Trim()))" }
    }
}
$token = $null

# The worker pulls the sandbox image inside sandbox-daemon; check it is reachable now, not after the worker hangs.
$sandboxImage = "ghcr.io/$owner/codebench-sandbox-algorithms:$SandboxTag"
if (-not $DryRun) {
    try { Invoke-Step 'docker' @('manifest', 'inspect', $sandboxImage) -Quiet }
    catch { throw "cannot read $sandboxImage - set GHCR_USERNAME + GHCR_READ_TOKEN (read:packages) in deploy/.env, or make the package public" }
}

# 2. Pull  3. Migrate + seed (own step)  4. Up and wait  5. Health  6. Prune dangling layers (SHA images stay)
Invoke-Step 'docker' ($compose + @('pull', '--quiet'))
Invoke-Step 'docker' ($compose + @('run', '--rm', 'api-migrate'))
Invoke-Step 'docker' ($compose + @('up', '-d', '--remove-orphans', '--wait', '--wait-timeout', '300'))
$apiUrl = Get-EnvValue 'API_URL'
if (-not $apiUrl) { $apiUrl = 'http://api.codebench.localhost' }
if ($DryRun) { Write-Host "+ GET $apiUrl/health (retry up to 60 s)" }
else {
    $healthy = $false
    for ($i = 0; $i -lt 20 -and -not $healthy; $i++) {
        try { $healthy = (Invoke-WebRequest "$apiUrl/health" -UseBasicParsing -TimeoutSec 5).StatusCode -eq 200 } catch { Start-Sleep -Seconds 3 }
    }
    if (-not $healthy) { throw "$apiUrl/health did not answer 200" }
}
Invoke-Step 'docker' @('image', 'prune', '-f')

# 7. History: what `latest` resolved to, for -Previous / -Tag <sha>.
if (-not $DryRun) {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    # Labels as JSON: Windows PowerShell 5.1 drops the inner double quotes of a native argument, which breaks a
    # `{{ index .Config.Labels "…" }}` format string.
    try { $labelsJson = (& docker image inspect "ghcr.io/$owner/codebench-api:$Tag" --format '{{json .Config.Labels}}' 2>$null | Out-String).Trim() }
    finally { $ErrorActionPreference = $previousPreference }
    $revision = if ($labelsJson) { ($labelsJson | ConvertFrom-Json).'org.opencontainers.image.revision' } else { '' }
    if (-not $revision -and $Tag -ne 'latest') { $revision = $Tag }   # a SHA tag is the revision
    if (-not $revision) { $revision = 'unknown' }
    $entry = '{0} tag={1} revision={2} sandbox_tag={3}' -f (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'), $Tag, $revision, $SandboxTag
    [IO.File]::AppendAllText($history, "$entry`n")
    Write-Host "Deployed revision $revision. Roll back with: powershell -File deploy/update.ps1 -Previous"
}
