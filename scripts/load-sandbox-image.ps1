<#
.SYNOPSIS
  Builds a sandbox image and loads it into the compose stack's sandbox-daemon (build plan 2.8).

.DESCRIPTION
  The worker starts sandboxes on the sandbox-daemon (Docker-in-Docker), never on the host daemon, so a locally built
  image has to be copied into it: docker save | docker compose exec -T sandbox-daemon docker load.
  Starts sandbox-daemon if it isn't running, then lists the images it holds.

.EXAMPLE
  powershell -File scripts/load-sandbox-image.ps1
  powershell -File scripts/load-sandbox-image.ps1 -Grader algorithms -Tag dev
#>
param(
    [ValidateSet('algorithms')]
    [string]$Grader = 'algorithms',
    [string]$Tag = 'dev'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$image = "codebench-sandbox-${Grader}:$Tag"
$compose = @('compose', '-f', "$root/deploy/docker-compose.yml", '-f', "$root/deploy/docker-compose.dev.yml", '--env-file', "$root/deploy/.env")

function Invoke-Docker([string[]]$arguments) {
    & docker @arguments
    if ($LASTEXITCODE -ne 0) { throw "docker $($arguments -join ' ') failed ($LASTEXITCODE)" }
}

Write-Host "Building $image ..." -ForegroundColor Cyan
Invoke-Docker (@('build', '-f', "$root/sandbox-images/$Grader.Dockerfile", '-t', $image, $root))

Write-Host 'Starting sandbox-daemon ...' -ForegroundColor Cyan
Invoke-Docker ($compose + @('up', '-d', 'sandbox-daemon'))
$ready = $false
foreach ($attempt in 1..30) {
    & docker @compose exec -T sandbox-daemon docker version --format '{{.Server.Version}}' 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) { $ready = $true; break }
    Start-Sleep -Seconds 2
}
if (-not $ready) { throw 'sandbox-daemon did not become ready within 60 s' }

Write-Host "Loading $image into sandbox-daemon ..." -ForegroundColor Cyan
# cmd /c keeps the image tar a raw byte stream (PowerShell 5.1 pipes would re-encode it as text).
cmd /c "docker save $image | docker $($compose -join ' ') exec -T sandbox-daemon docker load"
if ($LASTEXITCODE -ne 0) { throw 'docker save | docker load failed' }

Invoke-Docker ($compose + @('exec', '-T', 'sandbox-daemon', 'docker', 'images', '--format', '{{.Repository}}:{{.Tag}}  {{.Size}}'))
