<#
.SYNOPSIS
    REA self-audit of CodeBench's own build artefacts (build plan Appendix D, checks RA-01..RA-09).
    Exits non-zero on any violation.

.DESCRIPTION
    Companion to check-rules.ps1: that script checks source, this one checks what we ship, using the
    REA CLI (npm i -g rea-agents) for static inspection. Evidence JSON is written to artifacts/rea/
    (git-ignored). Checks whose artefact doesn't exist yet report "skip"; with -Ci a missing artefact
    for an active check is a failure instead.

    Only ever point this at CodeBench artefacts (ADR 0006).

    Windows PowerShell 5.1 and pwsh (Windows and Linux - CI runs it on ubuntu) compatible.

    CI (build plan 3.7): ci.yml `rea-audit` runs -Build -Ci -SkipLive -DriftBaseline <last main artifact>;
    rea-visual.yml runs -OnlyLive -VisualBaseline <last main screenshots> against a compose stack.
    artifacts/rea/summary.md collects the results for $GITHUB_STEP_SUMMARY; artifacts/rea/drift-inputs/ holds the
    shipped DLLs the next run's RA-08 compares against.

.PARAMETER Build
    Run `dotnet build CodeBench.slnx -c <Configuration>` first.
.PARAMETER Ci
    Missing artefacts for active checks fail instead of skip.
.PARAMETER AppUrl
    RA-07 / RA-09 target (default http://app.codebench.localhost - the compose stack, --profile app).
.PARAMETER SiteUrl
    RA-09 marketing target (default http://codebench.localhost).
.PARAMETER BrowserPath
    Chromium-family executable for REA's Playwright scenarios; default: Playwright's cache, then Chrome / Edge.
.PARAMETER SandboxImage
    RA-03 (image): the algorithms sandbox image whose runner is copied out and inspected (default
    codebench-sandbox-algorithms:dev, scripts/load-sandbox-image.ps1). RA-07 (Run): the grading profile must be up.
.PARAMETER UpdateBaseline
    After a green run, copy the evidence to artifacts/rea/baseline/ (used by RA-08 drift reports).
.PARAMETER SkipLive
    Skip RA-07 / RA-09 (no running app) - reported as skip even with -Ci. The static checks still run.
.PARAMETER OnlyLive
    Run only RA-07 / RA-09 (+ the visual diff) against the running app; with -Ci an unreachable app fails.
.PARAMETER DriftBaseline
    A previous artifacts/rea folder (e.g. the last main run's `rea-audit` artifact). RA-08 then compares the API,
    Worker and Runner DLLs (compare-managed-members) and the web application graph (compare-application-versions).
    Informational: drift never fails the run.
.PARAMETER VisualBaseline
    A previous artifacts/rea folder with visual/*.json screenshots. RA-09 then diffs each page
    (compare-web-screenshots --channelThreshold 8). Informational.

.EXAMPLE
    powershell -File scripts/rea-audit.ps1 -Build
    powershell -File scripts/rea-audit.ps1 -UpdateBaseline
#>
[CmdletBinding(PositionalBinding = $false)]   # a stray positional (e.g. a splatted $null) fails instead of binding
param(
    [ValidateNotNullOrEmpty()][string]$Configuration = 'Release',
    [switch]$Build,
    [switch]$Ci,
    [switch]$UpdateBaseline,
    # RA-07 / RA-09: the running app (compose `--profile app`) and a Chromium-family browser for REA's scenarios.
    [string]$AppUrl = 'http://app.codebench.localhost',
    [string]$SiteUrl = 'http://codebench.localhost',
    [string]$BrowserPath,
    # RA-03 (image): the sandbox image the worker runs (built by scripts/load-sandbox-image.ps1 / CI).
    [string]$SandboxImage = 'codebench-sandbox-algorithms:dev',
    [switch]$SkipLive,
    [switch]$OnlyLive,
    [string]$DriftBaseline,
    [string]$VisualBaseline
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$evidenceDir = Join-Path $root 'artifacts/rea'
$baselineDir = Join-Path $evidenceDir 'baseline'
# RA-01 audits what ships: `dotnet publish src/Worker` exactly as src/Worker/Dockerfile does it.
$workerPublish = Join-Path $root 'artifacts/publish/worker'
$failed = 0
$utf8 = New-Object System.Text.UTF8Encoding $false
$onWindows = $PSVersionTable.PSEdition -eq 'Desktop' -or $IsWindows   # $IsWindows doesn't exist in Windows PowerShell 5.1
$driftInputs = Join-Path $evidenceDir 'drift-inputs'
$summary = New-Object System.Collections.Generic.List[string]          # check rows for artifacts/rea/summary.md
$details = New-Object System.Collections.Generic.List[string]          # drift / visual-diff sections after the table
if ($SkipLive -and $OnlyLive) { throw '-SkipLive and -OnlyLive exclude each other' }

# Accepted deviations: rule id -> list of hit prefixes (each needs a KD-xx row in code_rules.md).
$Baseline = @{}

# ---------------------------------------------------------------- policy
# Packages/assemblies that give database access — forbidden in the Worker (AR-02) and anything it loads.
$DbAccess = '^(Npgsql|Microsoft\.EntityFrameworkCore|Microsoft\.Data\.SqlClient|System\.Data\.SqlClient|Dapper|Web\.Api)(\b|$)'
# Sandbox.Runner allow-list (AR-04). Phase 5 adds EF Core + Npgsql for the database image only.
$RunnerAllowed = '^(System(\.|$)|netstandard$|mscorlib$|CodeBench\.Contracts$|Microsoft\.CodeAnalysis(\.|$))'
$RunnerPackagesAllowed = '^(Microsoft\.CodeAnalysis|System\.|Microsoft\.NETCore\.|Humanizer)'

# ---------------------------------------------------------------- reporting (same format as check-rules.ps1)
function Test-Baselined([string]$id, [string]$hit) {
    if (-not $Baseline.ContainsKey($id)) { return $false }
    foreach ($entry in $Baseline[$id]) { if ($hit.StartsWith($entry)) { return $true } }
    return $false
}

function Report([string]$id, [string]$title, $hits) {
    $real = @(); $based = @()
    foreach ($h in @($hits)) {
        if (-not $h) { continue }
        if (Test-Baselined $id $h) { $based += $h } else { $real += $h }
    }
    if ($real.Count -gt 0) {
        Write-Host ("FAIL {0,-6} {1}" -f $id, $title) -ForegroundColor Red
        $real | Select-Object -First 8 | ForEach-Object { Write-Host "       $_" }
        $script:failed++
        $script:summary.Add("| :x: FAIL | $id | $title |")
        $real | Select-Object -First 8 | ForEach-Object { $script:summary.Add("| | | ``$_`` |") }
    }
    elseif ($based.Count -gt 0) {
        Write-Host ("base {0,-6} {1} ({2} accepted)" -f $id, $title, $based.Count) -ForegroundColor Yellow
        $script:summary.Add("| base | $id | $title ($($based.Count) accepted) |")
    }
    else {
        Write-Host ("ok   {0,-6} {1}" -f $id, $title) -ForegroundColor Green
        $script:summary.Add("| ok | $id | $title |")
    }
}

function Skip([string]$id, [string]$title, [string]$why) {
    Write-Host ("skip {0,-6} {1} ({2})" -f $id, $title, $why) -ForegroundColor DarkGray
    $script:summary.Add("| skip | $id | $title - $why |")
}

function Info([string]$id, [string]$text) {
    Write-Host ("info {0,-6} {1}" -f $id, $text) -ForegroundColor Cyan
    $script:summary.Add("| info | $id | $text |")
}

# A missing artefact for an active check: skip locally, fail in CI.
function Missing([string]$id, [string]$title, [string]$path) {
    $rel = $path.Substring([Math]::Min($root.Length + 1, $path.Length)).Replace('\', '/')
    if ($Ci) { Report $id $title @("artefact missing: $rel") }
    else { Skip $id $title "not built: $rel - run with -Build" }
}

# ---------------------------------------------------------------- REA helpers
function Invoke-Rea([string[]]$arguments, [string]$evidenceName) {
    # REA writes diagnostics to stderr; under 'Stop', PS 5.1 would turn those into terminating errors.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $raw = & rea @arguments --format json 2>$null | Out-String }
    finally { $ErrorActionPreference = $previous }
    $exit = $LASTEXITCODE

    $outFile = Join-Path $evidenceDir $evidenceName
    [System.IO.File]::WriteAllText($outFile, $raw, $utf8)

    try { $json = $raw | ConvertFrom-Json }
    catch { throw "REA returned non-JSON output (exit $exit), see $outFile" }
    if ($json.PSObject.Properties.Name -contains 'ok' -and -not $json.ok) {
        throw "REA error $($json.error.code): $($json.error.message)"
    }
    if ($json.PSObject.Properties.Name -contains 'error' -and $json.PSObject.Properties.Name -contains 'code') {
        throw "REA error $($json.code): $($json.error) - $($json.message) (details in $outFile)"
    }
    return $json
}

# Secret-shaped values (SC-01): server keys, webhook secrets, live publishable keys, tokens, private keys and
# credentials in connection strings / URLs. Precise prefixes, so look-alikes ('pk_users', 'WebhookSecret is not
# configured') don't match. Shared by RA-04 (DLL string literals) and RA-05 (web bundle).
$SecretPatterns = [ordered]@{
    'server key (sk_)'          = 'sk_(test|live)_[A-Za-z0-9]{8,}'
    'webhook secret (whsec_)'   = 'whsec_[A-Za-z0-9+/=]{8,}'
    'live publishable key'      = 'pk_live_[A-Za-z0-9]{8,}'
    'GitHub token'              = 'ghp_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}'
    'Paddle secret'             = 'pdl_(ntfset|live|sdbx)_[A-Za-z0-9]{8,}'
    'private key'               = '-----BEGIN [A-Z ]*PRIVATE KEY-----'
    'AWS access key'            = 'AKIA[0-9A-Z]{16}'
    'connection-string password' = '(^|;)\s*Password\s*=\s*[^;\s{"''`]+'
    'Redis password'            = '[,;]\s*password=[^,;\s{"''`]+'
    'credentials in a URL'      = '[a-z][a-z0-9+.-]*://[^\s:@/"''`]+:[^\s@/"''`{]+@'
}

function Find-Secrets([string]$text, [string]$where) {
    foreach ($name in $SecretPatterns.Keys) {
        $m = [regex]::Match($text, $SecretPatterns[$name])
        if ($m.Success) {
            $sample = $m.Value; if ($sample.Length -gt 12) { $sample = $sample.Substring(0, 12) + '...' }
            "${where}: $name ($sample)"
        }
    }
}

# Hidden material from every problems/*.yaml (reference lines, hidden-test values, schema/seed/plan data, hidden and
# visible test names) - one implementation, shared with the marketing build guard (apps/marketing/scripts).
function Get-HiddenMaterial {
    $script = Join-Path $root 'apps/marketing/scripts/hidden-fragments.mjs'
    if (-not (Test-Path (Join-Path $root 'apps/marketing/node_modules/yaml'))) {
        throw 'apps/marketing dependencies missing - run npm ci in apps/marketing (hidden-fragments.mjs needs yaml)'
    }
    $raw = & node $script (Join-Path $root 'problems') | Out-String
    if ($LASTEXITCODE -ne 0) { throw 'hidden-fragments.mjs failed' }
    return $raw | ConvertFrom-Json
}

# A Chromium-family browser for REA's Playwright scenarios: -BrowserPath, Playwright's cache, then Chrome / Edge.
function Find-Browser {
    if ($BrowserPath) { if (Test-Path $BrowserPath) { return $BrowserPath } else { throw "-BrowserPath not found: $BrowserPath" } }
    $candidates = @()
    if ($onWindows) {
        $playwright = if ($env:LOCALAPPDATA) { Join-Path $env:LOCALAPPDATA 'ms-playwright' } else { '' }
        if ($playwright -and (Test-Path $playwright)) {
            $candidates += Get-ChildItem $playwright -Directory -Filter 'chromium-*' | Sort-Object Name -Descending |
                ForEach-Object { Join-Path $_.FullName 'chrome-win64\chrome.exe' }
        }
        $candidates += "$env:ProgramFiles\Google\Chrome\Application\chrome.exe",
            "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
            "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe"
    }
    else {
        # Linux (CI): `npx playwright install chromium` puts it under ~/.cache/ms-playwright; else a system Chrome.
        $playwright = Join-Path $HOME '.cache/ms-playwright'
        if (Test-Path $playwright) {
            # chrome-linux64 = Chrome-for-Testing builds (like chrome-win64 on Windows); chrome-linux = older Playwright.
            $candidates += Get-ChildItem $playwright -Directory -Filter 'chromium-*' | Sort-Object Name -Descending |
                ForEach-Object { (Join-Path $_.FullName 'chrome-linux64/chrome'), (Join-Path $_.FullName 'chrome-linux/chrome') }
        }
        $candidates += '/usr/bin/google-chrome', '/usr/bin/chromium', '/usr/bin/chromium-browser'
    }
    return $candidates | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
}

# A shell pipeline between two native commands, as bytes (PowerShell 5.1 would re-encode the stream in between):
# cmd on Windows, sh elsewhere. Callers pass only values they built themselves (image ids, repo paths).
function Invoke-ShellPipeline([string]$pipeline) {
    if ($onWindows) { return Invoke-Native { cmd /c $pipeline } }
    return Invoke-Native { sh -c $pipeline }
}

function Test-Reachable([string]$url) {
    try { $r = Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 5; return $r.StatusCode -lt 500 }
    catch { return $false }
}

# Runs one REA browser scenario (JSON written next to the evidence) and returns normalized_result.
function Invoke-Scenario([hashtable]$scenario, [string]$name) {
    $scenarioFile = Join-Path $evidenceDir "$name-scenario.json"
    [System.IO.File]::WriteAllText($scenarioFile, ($scenario | ConvertTo-Json -Depth 12), $utf8)
    $json = Invoke-Rea @('capture-browser-scenario', $scenarioFile) "$name.json"
    return $json.normalized_result
}

function ConvertFrom-Base64Text([string]$data) {
    if (-not $data) { return '' }
    return [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($data))
}

# Direct assembly references of a managed DLL (REA inspect-managed-artifact; no code is loaded).
function Get-AssemblyReferences([string]$dll, [string]$evidenceName) {
    $json = Invoke-Rea @('inspect-managed-artifact', $dll, '--filter-output',
        'normalized_result.assembly.name,normalized_result.references') $evidenceName
    return @($json.normalized_result.references | ForEach-Object { $_.name })
}

# REA lists DIRECT references only, so transitive packages come from the deps.json next to the DLL.
function Get-DepsLibraries([string]$depsJson) {
    if (-not (Test-Path $depsJson)) { return @() }
    $deps = Get-Content $depsJson -Raw | ConvertFrom-Json
    return @($deps.libraries.PSObject.Properties | ForEach-Object {
        [pscustomobject]@{ Name = ($_.Name -split '/')[0]; Version = ($_.Name -split '/')[1]; Type = $_.Value.type }
    })
}

function Get-BinPath([string]$project, [string]$assembly) {
    Join-Path $root "src/$project/bin/$Configuration/net10.0/$assembly"
}

# Configuration names of other components (API, web, payments) - never read by the worker (AR-02, SC-07).
$WorkerForeignConfig = @('Database', 'Redis', 'Clerk', 'Paddle', 'Stripe', 'Outbox', 'Admin',
    'ConnectionStrings:Database', 'ConnectionStrings:Redis')

# Every leaf key path of a parsed JSON settings file, configuration-style (`Sandbox:Images:algorithms`).
function Get-JsonKeyPaths($node, [string]$prefix) {
    if ($node -is [System.Management.Automation.PSCustomObject]) {
        foreach ($property in $node.PSObject.Properties) {
            $path = if ($prefix) { "${prefix}:$($property.Name)" } else { $property.Name }
            $children = @(Get-JsonKeyPaths $property.Value $path)
            if ($children.Count -eq 0) { $path } else { $children }
        }
    }
}

# A native command that may legitimately fail (a missing image is a skip, not an error). Under 'Stop', Windows
# PowerShell 5.1 turns any stderr line of a redirected native command into a terminating NativeCommandError, so these
# run with 'Continue' (as Invoke-Rea does) and the caller decides from the exit code.
function Invoke-Native([scriptblock]$command) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $command 2>$null
        return [pscustomobject]@{ Output = @($output); ExitCode = $LASTEXITCODE; Text = (@($output) -join "`n").Trim() }
    }
    finally { $ErrorActionPreference = $previous }
}

# ---------------------------------------------------------------- preflight
if (-not (Get-Command rea -ErrorAction SilentlyContinue)) {
    Write-Host 'FAIL REA    REA CLI not found - npm i -g rea-agents' -ForegroundColor Red
    exit 1
}
$reaVersion = (& rea --version 2>$null | Out-String).Trim()

if ($Build) {
    Write-Host "== dotnet build ($Configuration)"
    & dotnet build (Join-Path $root 'CodeBench.slnx') -c $Configuration --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { Write-Host 'FAIL BUILD  dotnet build failed' -ForegroundColor Red; exit 1 }
    foreach ($app in 'web', 'marketing') {
        $appDir = Join-Path $root "apps/$app"
        if (-not (Test-Path (Join-Path $appDir 'package.json'))) { continue }
        Write-Host "== npm run build ($app)"
        Push-Location $appDir
        try {
            if (-not (Test-Path 'node_modules')) { & npm ci --silent }
            & npm run build --silent | Out-Null
            if ($LASTEXITCODE -ne 0) { Write-Host "FAIL BUILD  npm run build failed in apps/$app" -ForegroundColor Red; exit 1 }
        }
        finally { Pop-Location }
    }
}

New-Item -ItemType Directory -Force $evidenceDir | Out-Null
Info 'REA' "rea $reaVersion - evidence in artifacts/rea/"

# Static checks RA-01..RA-06 (what we ship) - skipped with -OnlyLive.
if (-not $OnlyLive) {

# ---------------------------------------------------------------- RA-01 Worker has no database access (full)
Write-Host "`n== Assembly boundaries"
$id = 'RA-01'; $title = 'Worker publish output: no database access; config keys only ConnectionStrings:Nats, Sandbox:*, OTEL_*, DOCKER_HOST (AR-02)'
$workerDll = Join-Path $workerPublish 'CodeBench.Worker.dll'
$workerBuild = Get-BinPath 'Worker' 'CodeBench.Worker.dll'
if (Test-Path $workerBuild) {
    # Always re-published from the CURRENT build (--no-build: the same files src/Worker/Dockerfile ships, no
    # recompile), so `dotnet build` + this script never audits an older publish left in artifacts/.
    if (Test-Path $workerPublish) { Remove-Item $workerPublish -Recurse -Force }
    $publish = Invoke-Native { dotnet publish (Join-Path $root 'src/Worker') -c $Configuration --no-build -o $workerPublish -p:UseAppHost=false --nologo -v quiet }
    if ($publish.ExitCode -ne 0) { Write-Host "FAIL BUILD  dotnet publish src/Worker --no-build failed: $($publish.Text)" -ForegroundColor Red; exit 1 }
}
if (Test-Path $workerDll) {
    $hits = @()
    # 1. What the worker's IL references, its deps.json (transitive packages) and every assembly file that ships.
    $refs = Get-AssemblyReferences $workerDll 'RA-01-worker-refs.json'
    $hits += $refs | Where-Object { $_ -match $DbAccess } | ForEach-Object { "CodeBench.Worker.dll references $_" }
    $libs = Get-DepsLibraries (Join-Path $workerPublish 'CodeBench.Worker.deps.json')
    if ($libs.Count -eq 0) { $hits += 'artifacts/publish/worker/CodeBench.Worker.deps.json missing or empty' }
    $hits += $libs | Where-Object { $_.Name -match $DbAccess } |
        ForEach-Object { "CodeBench.Worker.deps.json pulls $($_.Name) $($_.Version) ($($_.Type))" }
    $shipped = @(Get-ChildItem $workerPublish -Recurse -File -Filter '*.dll' | ForEach-Object { $_.BaseName })
    $hits += $shipped | Where-Object { $_ -match $DbAccess } | ForEach-Object { "publish output ships $_.dll" }

    # 2. Config keys in the IL (ldstr literals). REA lists literals, not the call they feed, so the policy is on shape:
    #    environment-style names only DOCKER_HOST / OTEL_*, key paths only under ConnectionStrings:Nats / Sandbox:,
    #    and no name of another component's configuration at all.
    $json = Invoke-Rea @('inspect-managed-members', $workerDll, '--filter-output', 'normalized_result.user_strings') 'RA-01-worker-literals.json'
    $strings = $json.normalized_result.user_strings
    if ($strings.state -ne 'complete') { $hits += "CodeBench.Worker.dll: literal inventory $($strings.state) - can't prove which keys it reads" }
    $literals = @($strings.literals | ForEach-Object { $_.value })
    $hits += $literals | Where-Object { $_ -cmatch '^[A-Z][A-Z0-9]*(_[A-Z0-9]+)+$' -and $_ -cne 'DOCKER_HOST' -and $_ -cnotmatch '^OTEL_' } |
        ForEach-Object { "CodeBench.Worker.dll reads environment-style key '$_'" }
    $hits += $literals | Where-Object { $_ -cmatch '^[A-Za-z][A-Za-z0-9_]*(:[A-Za-z0-9_]+)+$' -and $_ -cnotmatch '^(ConnectionStrings:Nats$|Sandbox:)' } |
        ForEach-Object { "CodeBench.Worker.dll has config key path '$_'" }
    $hits += $literals | Where-Object { $WorkerForeignConfig -ccontains $_ } |
        ForEach-Object { "CodeBench.Worker.dll names another component's configuration: '$_'" }

    # 3. The settings files that ship with it: every key under an allowed root (Logging is the host's own).
    foreach ($settings in Get-ChildItem $workerPublish -File -Filter 'appsettings*.json') {
        $keys = @(Get-JsonKeyPaths ((Get-Content $settings.FullName -Raw) | ConvertFrom-Json) '')
        $hits += $keys | Where-Object { $_ -cnotmatch '^(Logging(:|$)|DOCKER_HOST$|ConnectionStrings(:Nats)?$|Sandbox(:|$)|OTEL_)' } |
            ForEach-Object { "$($settings.Name) configures '$_'" }
    }

    Report $id $title $hits
    $configLiterals = @($literals | Where-Object { $_ -ceq 'Nats' -or $_ -ceq 'Sandbox' -or $_ -ceq 'DOCKER_HOST' -or $_ -cmatch '^OTEL_' })
    Info $id ("{0} direct refs, {1} deps.json libraries, {2} assemblies shipped; config literals: {3}" -f
        $refs.Count, $libs.Count, $shipped.Count, (($configLiterals | Sort-Object -Unique) -join ', '))
}
else { Missing $id $title $workerBuild }

# ---------------------------------------------------------------- RA-02 Contracts is BCL-only
$id = 'RA-02'; $title = 'Contracts DLL references the BCL only (AR-03)'
$contractsDll = Get-BinPath 'Contracts' 'CodeBench.Contracts.dll'
if (Test-Path $contractsDll) {
    $hits = @()
    $refs = Get-AssemblyReferences $contractsDll 'RA-02-contracts-refs.json'
    $hits += $refs | Where-Object { $_ -notmatch '^(System(\.|$)|netstandard$|mscorlib$)' } |
        ForEach-Object { "CodeBench.Contracts.dll references $_" }
    $libs = Get-DepsLibraries ([System.IO.Path]::ChangeExtension($contractsDll, '.deps.json'))
    $hits += $libs | Where-Object { $_.Type -ne 'project' } |
        ForEach-Object { "CodeBench.Contracts.deps.json pulls $($_.Name) $($_.Version) ($($_.Type))" }
    Report $id $title $hits
}
else { Missing $id $title $contractsDll }

# ---------------------------------------------------------------- RA-03 Sandbox.Runner allow-list
$id = 'RA-03'; $title = 'Sandbox.Runner references only the allow-list (AR-04)'
$runnerDll = Get-BinPath 'Sandbox.Runner' 'CodeBench.Sandbox.Runner.dll'
if (Test-Path $runnerDll) {
    $hits = @()
    $refs = Get-AssemblyReferences $runnerDll 'RA-03-runner-refs.json'
    $hits += $refs | Where-Object { $_ -notmatch $RunnerAllowed } |
        ForEach-Object { "CodeBench.Sandbox.Runner.dll references $_" }
    $libs = Get-DepsLibraries ([System.IO.Path]::ChangeExtension($runnerDll, '.deps.json'))
    $hits += $libs | Where-Object { $_.Type -eq 'package' -and $_.Name -notmatch $RunnerPackagesAllowed } |
        ForEach-Object { "CodeBench.Sandbox.Runner.deps.json pulls $($_.Name) $($_.Version)" }
    $hits += $libs | Where-Object { $_.Name -match $DbAccess } |
        ForEach-Object { "CodeBench.Sandbox.Runner.deps.json pulls $($_.Name) (database grader only, Phase 5)" }
    Report $id $title $hits
}
else { Missing $id $title $runnerDll }

# ---------------------------------------------------------------- RA-03 (image) the runner that actually ships
$id = 'RA-03'; $title = "Runner copied out of $SandboxImage references only the allow-list; the image carries no problems (AR-04, ADR 0005)"
$imageProbe = Invoke-Native { docker image inspect $SandboxImage }
if ($imageProbe.ExitCode -eq 0) {
    $hits = @()
    $imageRunner = Join-Path $evidenceDir 'image-runner'
    if (Test-Path $imageRunner) { Remove-Item $imageRunner -Recurse -Force }
    # A stopped container is enough to read files: nothing in the image runs.
    $cid = (Invoke-Native { docker create $SandboxImage }).Text
    $listing = @()
    if (-not $cid) { $hits += "${SandboxImage}: docker create failed" }
    else {
        try {
            if ((Invoke-Native { docker cp "${cid}:/opt/runner" $imageRunner }).ExitCode -ne 0) { $hits += "${SandboxImage}: /opt/runner could not be copied out" }
            # Through a file, not `docker export | tar -tf -`: a pipeline's status is tar's alone, so an export that died
            # half-way would still list a prefix and pass. Each step's exit code is checked; any failure = no listing.
            $exportTar = Join-Path ([System.IO.Path]::GetTempPath()) "rea-ra03-$cid.tar"
            try {
                if ((Invoke-Native { docker export -o $exportTar $cid }).ExitCode -ne 0) { $hits += "${SandboxImage}: docker export failed" }
                else {
                    $tarList = Invoke-Native { tar -tf $exportTar }
                    if ($tarList.ExitCode -ne 0) { $hits += "${SandboxImage}: tar could not list the export" }
                    else { $listing = @($tarList.Output | Where-Object { $_ }) }
                }
            }
            finally { if (Test-Path $exportTar) { Remove-Item $exportTar -Force } }
        }
        finally { Invoke-Native { docker rm -f $cid } | Out-Null }
    }

    $imageDll = Join-Path $imageRunner 'CodeBench.Sandbox.Runner.dll'
    if (Test-Path $imageDll) {
        $refs = Get-AssemblyReferences $imageDll 'RA-03-image-runner-refs.json'
        $hits += $refs | Where-Object { $_ -notmatch $RunnerAllowed } | ForEach-Object { "image CodeBench.Sandbox.Runner.dll references $_" }
        $libs = Get-DepsLibraries (Join-Path $imageRunner 'CodeBench.Sandbox.Runner.deps.json')
        $hits += $libs | Where-Object { $_.Type -eq 'package' -and $_.Name -notmatch $RunnerPackagesAllowed } |
            ForEach-Object { "image CodeBench.Sandbox.Runner.deps.json pulls $($_.Name) $($_.Version)" }
        $hits += $libs | Where-Object { $_.Name -match $DbAccess } | ForEach-Object { "image runner pulls $($_.Name) (database grader only, Phase 5)" }
        # Every assembly file in /opt/runner, not only what the entry DLL references (satellite resources included).
        $files = @(Get-ChildItem $imageRunner -Recurse -File -Filter '*.dll' | ForEach-Object { $_.BaseName -replace '\.resources$', '' })
        $hits += $files | Where-Object { $_ -notmatch '^(CodeBench\.(Sandbox\.Runner|Contracts)|Microsoft\.CodeAnalysis(\..+)?)$' } |
            Sort-Object -Unique | ForEach-Object { "image /opt/runner ships $_.dll" }
    }
    else { $hits += "${SandboxImage}: no /opt/runner/CodeBench.Sandbox.Runner.dll" }

    # ADR 0005: the image holds the runtime and the runner only - problems and tests arrive per job on stdin.
    if ($listing.Count -eq 0) { $hits += "${SandboxImage}: filesystem listing failed (docker export, tar -tf)" }
    $hits += $listing | Where-Object { $_ -match '(^|/)problems?/' -or $_ -match '\.ya?ml$' -or $_ -match '(^|/)(problem|bundle)[^/]*\.json$' } |
        Select-Object -First 8 | ForEach-Object { "${SandboxImage} contains $_" }

    Report $id $title $hits
    $imageId = (Invoke-Native { docker image inspect $SandboxImage --format '{{.Id}}' }).Text
    Info $id ("{0} ({1}): {2} refs, {3} assemblies in /opt/runner, {4} files in the image" -f
        $SandboxImage, $imageId.Substring(7, 12), $refs.Count, $files.Count, $listing.Count)
}
elseif ($Ci) { Report $id $title @("image $SandboxImage not found - docker build -f sandbox-images/algorithms.Dockerfile -t $SandboxImage .") }
else { Skip $id $title "image $SandboxImage not found - powershell -File scripts/load-sandbox-image.ps1" }

# ---------------------------------------------------------------- RA-04 no secret literals in shipped DLLs
$id = 'RA-04'; $title = 'No secret-shaped string literals in API / Worker DLLs (SC-01)'
$dlls = @(
    @{ Name = 'api'; Path = (Get-BinPath 'Web.Api' 'Web.Api.dll') },
    @{ Name = 'worker'; Path = (Get-BinPath 'Worker' 'CodeBench.Worker.dll') }
)
$present = @($dlls | Where-Object { Test-Path $_.Path })
if ($present.Count -eq $dlls.Count) {
    $hits = @(); $counts = @()
    foreach ($dll in $dlls) {
        # ldstr literals only (--filter-output keeps the evidence small; the full member dump is ~8 MB).
        $json = Invoke-Rea @('inspect-managed-members', $dll.Path, '--filter-output', 'normalized_result.user_strings') "RA-04-$($dll.Name)-literals.json"
        $strings = $json.normalized_result.user_strings
        if ($strings.state -ne 'complete') { $hits += "$(Split-Path $dll.Path -Leaf): literal inventory $($strings.state) - can't prove absence" }
        $literals = @($strings.literals | ForEach-Object { $_.value })
        foreach ($literal in $literals) { $hits += @(Find-Secrets $literal (Split-Path $dll.Path -Leaf)) }
        $counts += "$(Split-Path $dll.Path -Leaf) $($literals.Count) literals"
    }
    Report $id $title $hits
    Info $id ($counts -join ', ')
}
else { foreach ($dll in $dlls | Where-Object { -not (Test-Path $_.Path) }) { Missing $id $title $dll.Path } }

# ---------------------------------------------------------------- RA-05 web bundle
Write-Host "`n== Shipped bundles"
$id = 'RA-05'; $title = 'Web bundle: no secrets / source maps / baked pk_ / devtools; routes = routes.tsx; admin lazy-only'
$webDist = Join-Path $root 'apps/web/dist'
if (Test-Path (Join-Path $webDist 'index.html')) {
    $hits = @()
    # REA's static application graph: modules, lazy chunks, workers, and which chunk exports what. The semantic
    # graph is capped - only the module graph is used - which halves the run time.
    $analysis = Invoke-Rea @('analyze-javascript-application', $webDist, '--artifact-format', 'directory',
        '--max-semantic-nodes', '2000', '--max-semantic-unknowns', '2000') 'RA-05-web-graph.json'   # full Evidence: RA-08 diffs it
    $graph = $analysis.normalized_result.graph

    $indexHtml = [IO.File]::ReadAllText((Join-Path $webDist 'index.html'))
    $entry = [regex]::Match($indexHtml, '<script[^>]*type="module"[^>]*src="/?([^"]+)"').Groups[1].Value
    if (-not $entry) { $hits += 'index.html: no module entry script found' }
    $exports = @($graph.nodes | Where-Object { $_.identity.namespace -eq 'module-export' } | ForEach-Object {
        $key = $_.identity.key | ConvertFrom-Json
        [pscustomobject]@{ File = $key[1]; Name = $key[2] }
    })
    # FE-08 / 3A.10: admin code only in lazy chunks - nothing Admin* may be exported from the entry chunk.
    $hits += $exports | Where-Object { $_.File -eq $entry -and $_.Name -match '^Admin' } |
        ForEach-Object { "$($_.File) (entry chunk) exports $($_.Name) - admin code must be lazy-loaded" }

    $textExtensions = '.js', '.mjs', '.html', '.css', '.json', '.svg', '.txt'
    $jsText = New-Object System.Text.StringBuilder
    foreach ($file in Get-ChildItem $webDist -Recurse -File) {
        $rel = $file.FullName.Substring($webDist.Length + 1).Replace('\', '/')
        if ($file.Extension -eq '.map') { $hits += "${rel}: source map shipped (FE-14)"; continue }
        if ($textExtensions -notcontains $file.Extension) { continue }
        $text = [IO.File]::ReadAllText($file.FullName)
        if ($file.Extension -in '.js', '.mjs') { [void]$jsText.Append($text) }
        $hits += @(Find-Secrets $text $rel)
        if ($text -match 'sourceMappingURL=') { $hits += "${rel}: sourceMappingURL comment (FE-14)" }
        $pk = [regex]::Match($text, 'pk_(test|live)_[A-Za-z0-9]{10,}')
        if ($pk.Success) { $hits += "${rel}: hard-coded Clerk publishable key ($($pk.Value.Substring(0, 12))...) - it must come from config.js (FE-05)" }
        if ($text.Contains('__REDUX_DEVTOOLS_EXTENSION__')) { $hits += "${rel}: zustand devtools in a production build (FE-15)" }
    }
    # Every route declared in routes.tsx must be in the shipped router (catches a stale or mismatched build).
    $routesFile = Join-Path $root 'apps/web/src/routes.tsx'
    $routes = @([regex]::Matches([IO.File]::ReadAllText($routesFile), "path:\s*['""``]([^'""``]+)['""``]") | ForEach-Object { $_.Groups[1].Value })
    $bundle = $jsText.ToString()
    foreach ($route in $routes) {
        $quoted = @("""$route""", "'$route'", "``$route``")
        if (-not ($quoted | Where-Object { $bundle.Contains($_) })) { $hits += "route '$route' from routes.tsx is not in the bundle (stale build?)" }
    }
    Report $id $title $hits
    $lazy = @($exports | Where-Object { $_.File -ne $entry } | ForEach-Object { "$($_.Name) ($($_.File))" })
    Info $id ("entry {0}; {1} routes matched; lazy exports: {2}" -f $entry, $routes.Count, ($(if ($lazy) { $lazy -join ', ' } else { 'none' })))
}
else { Missing $id $title (Join-Path $webDist 'index.html') }

# ---------------------------------------------------------------- RA-06 marketing bundle
$id = 'RA-06'; $title = 'Marketing bundle: no client JavaScript, summaries only (no hidden tests / reference code)'
$siteDist = Join-Path $root 'apps/marketing/dist'
if (Test-Path (Join-Path $siteDist 'index.html')) {
    $hits = @()
    $analysis = Invoke-Rea @('analyze-javascript-application', $siteDist, '--artifact-format', 'directory',
        '--filter-output', 'normalized_result.graph,normalized_result.summary') 'RA-06-marketing-graph.json'
    $nodes = @($analysis.normalized_result.graph.nodes)
    # FE-13 / ADR 0007: the site ships HTML + CSS only (the inline theme script is parsed as page scope, not a module).
    $hits += $nodes | Where-Object { $_.kind -in 'javascript-module', 'javascript-asset', 'worker' } |
        ForEach-Object { "ships JavaScript ($($_.kind)): $(if ($_.identity.key) { $_.identity.key } else { 'sha256 ' + $_.identity.sha256 })" }
    # Hidden material from every problem.yaml, matched against every text file (shared with the build guard).
    # Through the shell so stderr arrives as plain text (PS 5.1 wraps a native command's stderr in error records).
    $guardScript = Join-Path $root 'apps/marketing/scripts/verify-dist.mjs'
    $guardRun = Invoke-ShellPipeline "node `"$guardScript`" 2>&1"
    $guard = ($guardRun.Output) -join "`n"
    if ($guardRun.ExitCode -ne 0) {
        $hits += @($guard -split "`n" | Where-Object { $_ -match '^\s+\S.*:\s' } | ForEach-Object { $_.Trim() })
        if ($hits.Count -eq 0) { $hits += "verify-dist failed: $guard" }
    }
    Report $id $title $hits
    Info $id ("{0} artefacts, 0 JS modules expected; {1}" -f $nodes.Count, $guard.Trim())
}
else { Missing $id $title (Join-Path $siteDist 'index.html') }

}   # end of the static checks (-OnlyLive skips them)

# ---------------------------------------------------------------- RA-07 + RA-09 live app (REA browser scenarios)
Write-Host "`n== Live app"
$t7 = 'Own-app scenario (catalog -> problem): no hidden data in any captured response'
$t9 = 'Visual baselines: home, catalog, editor'
$browser = if ($SkipLive) { $null } else { Find-Browser }
$appUp = (-not $SkipLive) -and (Test-Reachable $AppUrl)
$siteUp = (-not $SkipLive) -and (Test-Reachable $SiteUrl)
if ($SkipLive) {
    $why = 'skipped (-SkipLive): the live checks run in rea-visual.yml against a compose stack'
    Skip 'RA-07' $t7 $why; Skip 'RA-09' $t9 $why
}
elseif (-not $browser -or -not $appUp -or -not $siteUp) {
    $why = if (-not $browser) { 'no Chromium-family browser - pass -BrowserPath' }
           else { "app not reachable at $(if (-not $appUp) { $AppUrl } else { $SiteUrl }) - docker compose ... --profile app up -d" }
    if ($Ci) { Report 'RA-07' $t7 @($why); Report 'RA-09' $t9 @($why) }
    else { Skip 'RA-07' $t7 $why; Skip 'RA-09' $t9 $why }
}
else {
    $visualDir = Join-Path $evidenceDir 'visual'
    New-Item -ItemType Directory -Force $visualDir | Out-Null
    $viewport = @{ viewport = @{ width = 1440; height = 900; device_scale_factor = 1 } }
    $problemLink = 'a[href="/problems/sum-of-evens"]'

    $app = Invoke-Scenario @{
        browser     = @{ mode = 'launch'; executable_path = $browser }
        start_url   = @{ url = "$AppUrl/"; query = @() }
        environment = $viewport
        actions     = @(
            @{ step_id = 'catalog-loaded'; action = 'wait_for'; locator = @{ kind = 'css'; selector = $problemLink }; state = 'visible'; timeout_ms = 20000 },
            @{ step_id = 'open-problem'; action = 'click'; locator = @{ kind = 'css'; selector = $problemLink }; timeout_ms = 10000 },
            @{ step_id = 'editor-loaded'; action = 'wait_for'; locator = @{ kind = 'css'; selector = '.monaco-editor' }; state = 'visible'; timeout_ms = 30000 }
        )
        capture     = @{ after_each_step = @('screenshot'); events = @('console', 'page-errors'); network = @{ response_body = $true } }
    } 'RA-07-app-scenario'

    # ---- RA-07
    $hits = @()
    $hits += @($app.steps | Where-Object { $_.status -ne 'completed' } | ForEach-Object { "scenario step '$($_.step_id)' $($_.status)" })
    $material = Get-HiddenMaterial
    $bySequence = @{}; foreach ($e in $app.events.items) { $bySequence[[int]$e.sequence] = $e }
    $bodies = @($app.events.items | Where-Object { $_.kind -eq 'network-content' -and $_.phase -eq 'response' } | ForEach-Object {
        $source = $bySequence[[int]$_.source_event_sequence]
        [pscustomobject]@{ Url = $source.url.url; State = $_.body.state; Media = $_.body.media_type
            Text = $(if ($_.body.state -eq 'captured') { ConvertFrom-Base64Text $_.body.content } else { '' }) }
    })
    $apiBodies = @($bodies | Where-Object { $_.Url -match '/problems(\?|/|$)' -and $_.Media -match 'json' })
    $list = @($apiBodies | Where-Object { $_.Url -match '/problems\?' -and $_.State -eq 'captured' })
    $detail = @($apiBodies | Where-Object { $_.Url -match '/problems/sum-of-evens$' -and $_.State -eq 'captured' })
    if ($list.Count -eq 0) { $hits += 'coverage: no captured GET /problems response - the scenario proves nothing' }
    if ($detail.Count -eq 0) { $hits += 'coverage: no captured GET /problems/sum-of-evens response - the scenario proves nothing' }

    foreach ($body in $bodies | Where-Object { $_.State -eq 'captured' }) {
        foreach ($secret in $material.secrets) {
            if ($body.Text.Contains($secret.fragment)) { $hits += "$($body.Url): hidden material of '$($secret.slug)' ($($secret.kind)): $($secret.fragment.Substring(0, [Math]::Min(50, $secret.fragment.Length)))" }
        }
    }
    foreach ($body in $apiBodies | Where-Object { $_.State -eq 'captured' }) {
        if ($body.Text -match '"(reference|referenceSolution|reference_solution)"\s*:') { $hits += "$($body.Url): a reference-solution field (QY-04)" }
        if ($body.Text -match '"(isHidden|hidden)"\s*:\s*true') { $hits += "$($body.Url): a hidden test in the response (QY-04)" }
        if ($body.Text -match '"\$(gen|ref)"') { $hits += "$($body.Url): test-generator data in the response (QY-04)" }
    }
    # The problem page lists exactly the visible tests from the YAML, and only the COUNT of hidden ones.
    foreach ($body in $detail) {
        $problem = $body.Text | ConvertFrom-Json
        $slug = $problem.slug
        $shown = (@($problem.visibleTests | ForEach-Object { $_.name }) | Sort-Object) -join ' | '
        $expected = (@($material.visibleTestNames | Where-Object { $_.slug -eq $slug } | ForEach-Object { $_.name }) | Sort-Object) -join ' | '
        if ($shown -ne $expected) { $hits += "/problems/${slug}: visible tests [$shown] differ from the YAML's visible tests [$expected]" }
        $hiddenCount = @($material.hiddenTestNames | Where-Object { $_.slug -eq $slug }).Count
        if ([int]$problem.hiddenTestCount -ne $hiddenCount) { $hits += "/problems/${slug}: hiddenTestCount $($problem.hiddenTestCount), YAML has $hiddenCount" }
    }
    Report 'RA-07' $t7 $hits
    $pageErrors = @($app.events.items | Where-Object { $_.kind -eq 'page-error' }).Count
    Info 'RA-07' ("{0} responses, {1} bodies checked against {2} hidden fragments; {3} page errors" -f
        @($app.events.items | Where-Object { $_.kind -eq 'response' }).Count, @($bodies | Where-Object { $_.State -eq 'captured' }).Count, @($material.secrets).Count, $pageErrors)

    # ---- RA-07 (Run): the grading pipeline's answer, as the browser receives it
    $tRun = 'Own-app Run scenario: Run -> graded result over HTTP; visible tests only, hidden data never exposed (QY-04)'
    $grading = (Invoke-Native { docker ps -q --filter 'label=com.docker.compose.service=worker' --filter 'status=running' }).Text
    if (-not $grading) {
        $why = 'grading profile not running - docker compose ... --profile grading up -d; powershell -File scripts/load-sandbox-image.ps1'
        if ($Ci) { Report 'RA-07' $tRun @($why) } else { Skip 'RA-07' $tRun $why }
    }
    else {
        $runResult = Invoke-Scenario @{
            browser     = @{ mode = 'launch'; executable_path = $browser }
            start_url   = @{ url = "$AppUrl/problems/sum-of-evens"; query = @() }
            environment = $viewport
            actions     = @(
                @{ step_id = 'editor-ready'; action = 'wait_for'; locator = @{ kind = 'css'; selector = '.monaco-editor' }; state = 'visible'; timeout_ms = 30000 },
                # The starter code (fresh profile, no draft): compiles, throws -> a graded WrongAnswer with result rows.
                @{ step_id = 'run'; action = 'click'; locator = @{ kind = 'css'; selector = 'button[aria-keyshortcuts^="Control+Enter"]:visible' }; timeout_ms = 10000 },
                @{ step_id = 'graded'; action = 'wait_for'; locator = @{ kind = 'css'; selector = 'ul[aria-label="Test results"]' }; state = 'visible'; timeout_ms = 90000 }
            )
            capture     = @{ after_each_step = @('screenshot'); events = @('console', 'page-errors'); network = @{ response_body = $true } }
        } 'RA-07-run-scenario'

        $hits = @()
        $hits += @($runResult.steps | Where-Object { $_.status -ne 'completed' } | ForEach-Object { "Run scenario step '$($_.step_id)' $($_.status)" })
        $runSeq = @{}; foreach ($e in $runResult.events.items) { $runSeq[[int]$e.sequence] = $e }
        $runBodies = @($runResult.events.items | Where-Object { $_.kind -eq 'network-content' -and $_.phase -eq 'response' -and $_.body.state -eq 'captured' } | ForEach-Object {
            [pscustomobject]@{ Url = $runSeq[[int]$_.source_event_sequence].url.url; Media = $_.body.media_type; Text = ConvertFrom-Base64Text $_.body.content }
        })
        $created = @($runBodies | Where-Object { $_.Url -match '/runs$' })
        $results = @($runBodies | Where-Object { $_.Url -match '/submissions/[0-9a-fA-F-]{36}$' -and $_.Media -match 'json' })
        if ($created.Count -eq 0) { $hits += 'coverage: no captured POST /runs response - the scenario proves nothing' }
        $final = @($results | Where-Object { ($_.Text | ConvertFrom-Json).status -eq 'graded' })
        if ($final.Count -eq 0) { $hits += 'coverage: no graded GET /submissions/{id} response captured (worker / sandbox image?)' }

        $visible = @($material.visibleTestNames | Where-Object { $_.slug -eq 'sum-of-evens' } | ForEach-Object { $_.name })
        $allowedFields = 'name', 'hidden', 'passed', 'elapsedMicros', 'allocatedBytes', 'message', 'details'
        foreach ($body in $runBodies) {
            foreach ($secret in $material.secrets) {
                if ($body.Text.Contains($secret.fragment)) { $hits += "$($body.Url): hidden material of '$($secret.slug)' ($($secret.kind))" }
            }
            if ($body.Text -match '"(reference|referenceSolution|reference_solution|code)"\s*:') { $hits += "$($body.Url): a reference / code field (QY-04, the code is never echoed)" }
            if ($body.Text -match '"\$(gen|ref)"') { $hits += "$($body.Url): test-generator data (QY-04)" }
        }
        foreach ($body in $results) {
            $submission = $body.Text | ConvertFrom-Json
            foreach ($test in @($submission.tests)) {
                $extra = @($test.PSObject.Properties.Name | Where-Object { $allowedFields -notcontains $_ })
                if ($extra) { $hits += "$($body.Url): test '$($test.name)' exposes [$($extra -join ', ')]" }
                if ($test.hidden) {
                    # A Run never grades hidden tests; any hidden row must still be name/passed/timings/generic message only.
                    if ($submission.kind -eq 'run') { $hits += "$($body.Url): a Run returned hidden test '$($test.name)'" }
                    if ($test.message -and $test.message -ne 'Hidden test failed.') { $hits += "$($body.Url): hidden test '$($test.name)' has message '$($test.message)'" }
                    if ($null -ne $test.details) { $hits += "$($body.Url): hidden test '$($test.name)' has details" }
                }
                elseif ($visible -notcontains $test.name) { $hits += "$($body.Url): test '$($test.name)' is not a visible test of sum-of-evens" }
            }
        }
        Report 'RA-07' $tRun $hits
        $last = if ($final) { $final[-1].Text | ConvertFrom-Json } else { $null }
        Info 'RA-07' ("Run: {0} polls, verdict {1}, tests [{2}]" -f $results.Count,
            $(if ($last) { $last.verdict } else { '-' }), $(if ($last) { (@($last.tests) | ForEach-Object { "$($_.name) $(if ($_.passed) { 'pass' } else { 'fail' }) $($_.elapsedMicros)us" }) -join '; ' } else { '' }))
    }

    # ---- RA-09 (catalog + editor from the app scenario, home from a second scenario)
    $site = Invoke-Scenario @{
        browser     = @{ mode = 'launch'; executable_path = $browser }
        start_url   = @{ url = "$SiteUrl/"; query = @() }
        environment = $viewport
        actions     = @(@{ step_id = 'home-loaded'; action = 'wait_for'; locator = @{ kind = 'css'; selector = 'main h1' }; state = 'visible'; timeout_ms = 20000 })
        capture     = @{ after_each_step = @('screenshot') }
    } 'RA-09-site-scenario'

    $hits = @(); $saved = @()
    foreach ($shot in @(@{ Name = 'home'; Steps = $site.steps; Step = 'home-loaded' },
                        @{ Name = 'catalog'; Steps = $app.steps; Step = 'catalog-loaded' },
                        @{ Name = 'editor'; Steps = $app.steps; Step = 'editor-loaded' })) {
        $step = $shot.Steps | Where-Object { $_.step_id -eq $shot.Step } | Select-Object -First 1
        $image = $step.artifacts.screenshot
        if (-not $step -or $step.status -ne 'completed' -or $image.state -ne 'captured') { $hits += "$($shot.Name): no screenshot (step '$($shot.Step)' $($step.status), screenshot $($image.state))"; continue }
        [IO.File]::WriteAllBytes((Join-Path $visualDir "$($shot.Name).png"), [Convert]::FromBase64String($image.value.data_base64))
        # The self-verifying artifact JSON REA's compare-web-screenshots takes (a later run diffs against it).
        [IO.File]::WriteAllText((Join-Path $visualDir "$($shot.Name).json"), ($image.value | ConvertTo-Json -Depth 8 -Compress), $utf8)
        $saved += "$($shot.Name).png $($image.value.sha256.Substring(0, 12))"
    }
    Report 'RA-09' $t9 $hits
    if ($saved) { Info 'RA-09' ("artifacts/rea/visual/: {0}" -f ($saved -join ', ')) }

    # ---- RA-09 visual diff against an earlier run's screenshots (informational; images stay in the artifact)
    if ($VisualBaseline) {
        $baselineVisual = Join-Path $VisualBaseline 'visual'
        if (-not (Test-Path $baselineVisual)) { Info 'RA-09' "visual diff: no baseline screenshots in $VisualBaseline" }
        else {
            $script:details.Add('#### RA-09 visual diff vs baseline (channel threshold 8)'); $script:details.Add('')
            $script:details.Add('| page | status | changed pixels |'); $script:details.Add('|---|---|---|')
            foreach ($page in 'home', 'catalog', 'editor') {
                $before = Join-Path $baselineVisual "$page.json"
                $after = Join-Path $visualDir "$page.json"
                if (-not (Test-Path $before) -or -not (Test-Path $after)) { $script:details.Add("| $page | no baseline or no capture | - |"); continue }
                try {
                    $diff = (Invoke-Rea @('compare-web-screenshots', $before, $after, '--channelThreshold', '8') "RA-09-$page-diff.json").normalized_result
                    $ratio = '{0:P2}' -f [double]$diff.changed_ratio
                    Info 'RA-09' "$page vs baseline: $($diff.status), $ratio of pixels changed"
                    $script:details.Add("| $page | $($diff.status) | $ratio |")
                }
                catch { Info 'RA-09' "$page vs baseline: comparison failed - $($_.Exception.Message)" }
            }
            Info 'RA-09' 'visual/*.png (this run) and the baseline images are attached to the run artifact'
        }
    }
}

# ---------------------------------------------------------------- RA-08 drift vs baseline (informational)
Write-Host "`n== Drift"
if ($OnlyLive) { }   # no static evidence this run - nothing to compare
elseif (Test-Path $baselineDir) {
    foreach ($file in Get-ChildItem $evidenceDir -Filter 'RA-0*-refs.json' -File) {
        $before = Join-Path $baselineDir $file.Name
        if (-not (Test-Path $before)) { Info 'RA-08' "$($file.Name): new (no baseline)"; continue }
        $old = @((Get-Content $before -Raw | ConvertFrom-Json).normalized_result.references | ForEach-Object { $_.name })
        $new = @((Get-Content $file.FullName -Raw | ConvertFrom-Json).normalized_result.references | ForEach-Object { $_.name })
        $added = @($new | Where-Object { $old -notcontains $_ })
        $removed = @($old | Where-Object { $new -notcontains $_ })
        if ($added.Count -eq 0 -and $removed.Count -eq 0) { Info 'RA-08' "$($file.Name): unchanged" }
        else { Info 'RA-08' ("{0}: +[{1}] -[{2}]" -f $file.Name, ($added -join ', '), ($removed -join ', ')) }
    }
}
elseif (-not $DriftBaseline) { Skip 'RA-08' 'Reference drift vs baseline' 'no baseline - run with -UpdateBaseline or -DriftBaseline <dir>' }

# Inputs for the NEXT run's drift report: the assemblies that ship (the web graph is RA-05-web-graph.json itself).
$driftAssemblies = [ordered]@{
    'Web.Api.dll'                  = (Get-BinPath 'Web.Api' 'Web.Api.dll')
    'CodeBench.Worker.dll'         = (Join-Path $workerPublish 'CodeBench.Worker.dll')
    'CodeBench.Sandbox.Runner.dll' = (Join-Path $evidenceDir 'image-runner/CodeBench.Sandbox.Runner.dll')
}
if (-not $OnlyLive) {
    New-Item -ItemType Directory -Force $driftInputs | Out-Null
    foreach ($name in $driftAssemblies.Keys) {
        if (Test-Path $driftAssemblies[$name]) { Copy-Item $driftAssemblies[$name] (Join-Path $driftInputs $name) -Force }
    }
}

# RA-08 against another run's artifacts/rea (CI: the last green main run). Informational - drift never fails.
if ($DriftBaseline) {
    if (-not (Test-Path $DriftBaseline)) { Info 'RA-08' "no drift baseline at $DriftBaseline (first run, or the main artifact expired)" }
    else {
        $details.Add(''); $details.Add('#### RA-08 drift vs baseline'); $details.Add('')
        $details.Add('| artefact | comparison | unchanged | changed | added | removed | unknown |'); $details.Add('|---|---|---|---|---|---|---|')
        foreach ($name in $driftAssemblies.Keys) {
            $before = Join-Path $DriftBaseline "drift-inputs/$name"
            $after = Join-Path $driftInputs $name
            if (-not (Test-Path $before) -or -not (Test-Path $after)) { $details.Add("| $name | not in both runs | | | | | |"); continue }
            if ((Get-FileHash $before).Hash -eq (Get-FileHash $after).Hash) { $details.Add("| $name | byte-identical | | | | | |"); Info 'RA-08' "${name}: identical to baseline"; continue }
            try {
                $s = (Invoke-Rea @('compare-managed-members', $before, $after, '--filter-output', 'normalized_result.summary') "RA-08-$name-members.json").normalized_result.summary
                $details.Add("| $name | managed members | $($s.unchanged) | $($s.changed) | $($s.added) | $($s.removed) | $($s.unknown) |")
                Info 'RA-08' "${name}: +$($s.added) -$($s.removed) ~$($s.changed) members"
            }
            catch { Info 'RA-08' "${name}: comparison failed - $($_.Exception.Message)" }
        }
        $beforeWeb = Join-Path $DriftBaseline 'RA-05-web-graph.json'
        $afterWeb = Join-Path $evidenceDir 'RA-05-web-graph.json'
        if ((Test-Path $beforeWeb) -and (Test-Path $afterWeb)) {
            if ((Get-FileHash $beforeWeb).Hash -eq (Get-FileHash $afterWeb).Hash) { $details.Add('| apps/web/dist | identical evidence | | | | | |') }
            else {
                # {"left": <baseline Evidence>, "right": <this run's>} - spliced as text, the files are large.
                $inputFile = Join-Path $evidenceDir 'RA-08-web-compare-input.json'
                [IO.File]::WriteAllText($inputFile, '{"left":' + [IO.File]::ReadAllText($beforeWeb) + ',"right":' + [IO.File]::ReadAllText($afterWeb) + '}', $utf8)
                try {
                    $s = (Invoke-Rea @('compare-application-versions', $inputFile, '--filter-output', 'normalized_result.summary,normalized_result.coverage') 'RA-08-web-versions.json').normalized_result
                    $details.Add("| apps/web/dist | application graph ($($s.coverage.status) coverage) | $($s.summary.unchanged) | $($s.summary.changed) | $($s.summary.added) | $($s.summary.removed) | $($s.summary.unknown) |")
                    Info 'RA-08' "web graph: +$($s.summary.added) -$($s.summary.removed) ~$($s.summary.changed) nodes ($($s.coverage.status) coverage)"
                }
                catch { Info 'RA-08' "web graph: comparison failed - $($_.Exception.Message)" }
                finally { Remove-Item $inputFile -ErrorAction SilentlyContinue }
            }
        }
        else { $details.Add('| apps/web/dist | not in both runs | | | | | |') }
    }
}

# ---------------------------------------------------------------- result
Write-Host ''
# Markdown for CI ($GITHUB_STEP_SUMMARY) and for the artifact.
$md = New-Object System.Collections.Generic.List[string]
$md.Add("### REA audit ($(if ($OnlyLive) { 'live' } elseif ($SkipLive) { 'static' } else { 'full' }), rea $reaVersion)"); $md.Add('')
$md.Add('| result | id | check |'); $md.Add('|---|---|---|')
foreach ($row in $summary) { $md.Add($row) }
if ($details.Count -gt 0) { $md.Add(''); foreach ($row in $details) { $md.Add($row) } }
New-Item -ItemType Directory -Force $evidenceDir | Out-Null
[IO.File]::WriteAllText((Join-Path $evidenceDir 'summary.md'), (($md -join "`n") + "`n"), $utf8)

if ($failed -gt 0) {
    Write-Host "$failed REA audit check(s) failed." -ForegroundColor Red
    exit 1
}

if ($UpdateBaseline) {
    New-Item -ItemType Directory -Force $baselineDir | Out-Null
    Get-ChildItem $evidenceDir -Filter '*.json' -File | Copy-Item -Destination $baselineDir -Force
    $sha = (& git -C $root rev-parse --short HEAD 2>$null | Out-String).Trim()
    $manifest = [ordered]@{ created = (Get-Date).ToUniversalTime().ToString('o'); commit = $sha; rea = $reaVersion;
        configuration = $Configuration; files = @(Get-ChildItem $baselineDir -Filter 'RA-*.json' | ForEach-Object Name) }
    [System.IO.File]::WriteAllText((Join-Path $baselineDir 'manifest.json'), ($manifest | ConvertTo-Json), $utf8)
    Info 'RA-08' "baseline updated (commit $sha) - artifacts/rea/baseline/"
}

Write-Host 'All active REA audit checks pass.' -ForegroundColor Green
exit 0
