<#
.SYNOPSIS
    Deploy CodeBench from GHCR on this machine (build plan 3.6) - the Windows twin of deploy/update.sh.

.DESCRIPTION
    GHCR login (only if GHCR_READ_TOKEN is set; never echoed) -> resolve the sandbox tag to its commit SHA -> note what
    is running now -> pull -> migrate + seed (a failed migration stops before the new API starts) -> up --wait ->
    /health -> prune dangling images. Every attempt is appended to deploy/deploy-history.log with status=ok|failed and
    before=<what was running>, so -Previous has a target even when the health check of a new deploy failed.
    Uses deploy/.env and the base compose file (no dev ports) with the app + grading profiles.

.PARAMETER Tag
    'latest' (default) or the full 40-character commit SHA images.yml tagged - pin or roll back.
.PARAMETER SandboxTag
    Sandbox image tag; default SANDBOX_TAG from deploy/.env, else 'latest'. Resolved to its commit SHA before deploying.
.PARAMETER Previous
    Go back to what ran before the last deploy attempt (deploy/deploy-history.log).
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
$healthUrlOverride = $env:DEPLOY_HEALTH_URL   # e.g. another host; tests use it to simulate a failing health check

function Test-Sha([string]$value) { $value -cmatch '^[0-9a-f]{40}$' }
function Test-ValidTag([string]$value) { $value -ceq 'latest' -or (Test-Sha $value) }

# A native command whose output we need; stderr never becomes a terminating error (PowerShell 5.1).
function Invoke-Native([string[]]$arguments) {
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & docker @arguments 2>$null
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Text = (@($output) -join "`n").Trim() }
    }
    finally { $ErrorActionPreference = $previousPreference }
}

function Invoke-Step([string]$exe, [string[]]$arguments) {
    if ($DryRun) { Write-Host "+ $exe $($arguments -join ' ')"; return }
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $exe @arguments
        if ($LASTEXITCODE -ne 0) { throw "$exe $($arguments -join ' ') failed (exit $LASTEXITCODE)" }
    }
    finally { $ErrorActionPreference = $previousPreference }
}

# Labels as JSON: PowerShell 5.1 drops the inner double quotes of a native argument ({{ index .Labels "…" }} breaks).
function Get-Label([string]$target, [string]$name) {
    $r = Invoke-Native @('inspect', $target, '--format', '{{json .Config.Labels}}')
    if ($r.ExitCode -ne 0 -or -not $r.Text -or $r.Text -eq 'null') { return '' }
    return [string](($r.Text | ConvertFrom-Json).$name)
}

if (-not (Test-Path $envFile)) { throw 'deploy/.env missing - copy deploy/.env.example and fill it in' }

# One value from deploy/.env, read the way compose reads it (values are never printed): surrounding whitespace trimmed,
# "double" / 'single' quoted values up to the closing quote, otherwise the text up to an inline comment ('#' after
# whitespace).
function Get-EnvValue([string]$name) {
    $line = Get-Content $envFile | Where-Object { $_ -match "^\s*$([regex]::Escape($name))\s*=" } | Select-Object -Last 1
    if (-not $line) { return '' }
    $value = $line.Substring($line.IndexOf('=') + 1).TrimStart()
    if ($value -match '^"([^"]*)"') { return $Matches[1] }
    if ($value -match "^'([^']*)'") { return $Matches[1] }
    return ($value -replace '\s+#.*$', '').TrimEnd()
}

# What runs now: the api container's revision label and the worker's sandbox image tag ('' when nothing runs).
function Get-RunningRevision {
    $id = (Invoke-Native ($compose + @('ps', '-q', 'api'))).Text
    if (-not $id) { return '' }
    return Get-Label $id 'org.opencontainers.image.revision'
}
function Get-RunningSandboxTag {
    $id = (Invoke-Native ($compose + @('ps', '-q', 'worker'))).Text
    if (-not $id) { return '' }
    $envJson = (Invoke-Native @('inspect', $id, '--format', '{{json .Config.Env}}')).Text
    if (-not $envJson) { return '' }
    # Into a variable first: PowerShell 5.1's ConvertFrom-Json emits a JSON array as ONE pipeline object.
    $variables = ConvertFrom-Json -InputObject $envJson
    $entry = @($variables | Where-Object { $_ -like 'Sandbox__Images__algorithms=*' }) | Select-Object -First 1
    if (-not $entry) { return '' }
    return ($entry -split ':')[-1]
}

if ($Previous) {
    if ($Tag) { throw '-Previous takes no -Tag' }
    $lines = @(if (Test-Path $history) { Get-Content $history | Where-Object { $_ } })
    if ($lines.Count -eq 0) { throw 'no deploy history in deploy/deploy-history.log' }
    $last = $lines[-1]
    $fromHistorySandbox = ''
    if ($last -match ' before=(\S+)') {
        $Tag = $Matches[1]
        if ($last -match ' before_sandbox=(\S+)') { $fromHistorySandbox = $Matches[1] }
    }
    else {   # an entry written before status/before existed: the line before it is the previous deploy
        if ($lines.Count -lt 2) { throw 'no previous deploy in deploy/deploy-history.log' }
        $line = $lines[-2]
        if ($line -match ' revision=(\S+)') { $Tag = $Matches[1] }
        if ($line -match ' sandbox_tag=(\S+)') { $fromHistorySandbox = $Matches[1] }
    }
    # Never fall back to 'latest' here: a rollback that can't name its target must stop.
    if (-not (Test-Sha $Tag)) { throw "cannot roll back: the previous revision is '$Tag', not a commit SHA (deploy/deploy-history.log)" }
    if (-not $SandboxTag -and (Test-ValidTag $fromHistorySandbox)) { $SandboxTag = $fromHistorySandbox }
    Write-Host "rolling back to $Tag"
}

if (-not $Tag) { $Tag = 'latest' }
if (-not $SandboxTag) { $SandboxTag = Get-EnvValue 'SANDBOX_TAG' }
if (-not $SandboxTag) { $SandboxTag = 'latest' }
if (-not (Test-ValidTag $Tag)) { throw "tag must be 'latest' or a full 40-character commit SHA (got '$Tag')" }
if (-not (Test-ValidTag $SandboxTag)) { throw "sandbox tag must be 'latest' or a full 40-character commit SHA (got '$SandboxTag')" }

$owner = Get-EnvValue 'GHCR_OWNER'
if (-not $owner) { throw 'GHCR_OWNER missing in deploy/.env' }

# 1. Registry login - only with a configured read token (public packages need none).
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

# 2. The sandbox image, resolved to the commit it was built from. The worker pulls sandbox images only at start-up, so
#    a moving tag (latest) would leave a reused worker on the old image; with the SHA in its configuration, a new sandbox
#    image changes the worker's environment and compose recreates it. Also proves the worker will be able to pull it.
$sandboxImage = "ghcr.io/$owner/codebench-sandbox-algorithms"
if ($DryRun) { Write-Host "+ docker pull ${sandboxImage}:$SandboxTag   (resolve to its revision SHA)" }
else {
    if ((Invoke-Native @('pull', '--quiet', "${sandboxImage}:$SandboxTag")).ExitCode -ne 0) {
        throw "cannot pull ${sandboxImage}:$SandboxTag - set GHCR_USERNAME + GHCR_READ_TOKEN (read:packages) in deploy/.env, or make the package public"
    }
    if (-not (Test-Sha $SandboxTag)) {
        $resolved = Get-Label "${sandboxImage}:$SandboxTag" 'org.opencontainers.image.revision'
        if (-not (Test-Sha $resolved)) { throw "${sandboxImage}:$SandboxTag has no revision label - pin it with -SandboxTag <sha>" }
        $SandboxTag = $resolved
    }
}
$env:TAG = $Tag                  # the process environment beats --env-file in compose
$env:SANDBOX_TAG = $SandboxTag
Write-Host "Deploying ghcr.io/$owner/codebench-*:$Tag (sandbox :$SandboxTag)$(if ($DryRun) { ' - dry run' })"

# 3. What runs now - the recovery target, recorded whether this attempt succeeds or fails.
$before = Get-RunningRevision; if (-not $before) { $before = 'none' }
$beforeSandbox = Get-RunningSandboxTag; if (-not $beforeSandbox) { $beforeSandbox = 'none' }
function Write-History([string]$status) {
    if ($DryRun) { return }
    $revision = Get-Label "ghcr.io/$owner/codebench-api:$Tag" 'org.opencontainers.image.revision'
    if (-not (Test-Sha $revision) -and (Test-Sha $Tag)) { $revision = $Tag }   # a SHA tag is the revision
    if (-not $revision) { $revision = 'unknown' }
    $entry = '{0} status={1} tag={2} revision={3} sandbox_tag={4} before={5} before_sandbox={6}' -f `
        (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'), $status, $Tag, $revision, $SandboxTag, $before, $beforeSandbox
    [IO.File]::AppendAllText($history, "$entry`n")
    return $revision
}

try {
    # 4. Pull  5. Migrate + seed (own step)  6. Up and wait  7. Health  8. Prune dangling layers (SHA images stay)
    Invoke-Step 'docker' ($compose + @('pull', '--quiet'))
    Invoke-Step 'docker' ($compose + @('run', '--rm', 'api-migrate'))
    Invoke-Step 'docker' ($compose + @('up', '-d', '--remove-orphans', '--wait', '--wait-timeout', '300'))
    $apiUrl = Get-EnvValue 'API_URL'
    if (-not $apiUrl) { $apiUrl = 'http://api.codebench.localhost' }
    if ($healthUrlOverride) { $apiUrl = $healthUrlOverride }
    $healthUrl = "$($apiUrl -replace '/health$', '')/health"
    if ($DryRun) { Write-Host "+ GET $healthUrl (retry up to 60 s)" }
    else {
        $healthy = $false
        for ($i = 0; $i -lt 20 -and -not $healthy; $i++) {
            try { $healthy = (Invoke-WebRequest $healthUrl -UseBasicParsing -TimeoutSec 5).StatusCode -eq 200 } catch { Start-Sleep -Seconds 3 }
        }
        if (-not $healthy) { throw "$healthUrl did not answer 200" }
    }
    Invoke-Step 'docker' @('image', 'prune', '-f')
}
catch {
    [void](Write-History 'failed')
    Write-Host "deploy FAILED: $($_.Exception.Message)`nwhat ran before: $before - powershell -File deploy/update.ps1 -Previous" -ForegroundColor Red
    exit 1
}

$deployed = Write-History 'ok'
if (-not $DryRun) { Write-Host "Deployed $deployed (before: $before). Roll back with: powershell -File deploy/update.ps1 -Previous" }
