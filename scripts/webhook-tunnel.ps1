<#
.SYNOPSIS
    Exposes the local API to Clerk's webhooks through a Cloudflare quick tunnel (build plan 1.4,
    guide 08 "Clerk webhooks on a local machine").

.DESCRIPTION
    Runs `cloudflared tunnel --url http://localhost:80 --http-host-header api.codebench.localhost`.
    The host header matters: Traefik routes by hostname, so without it the tunnel's own hostname reaches
    Traefik and every delivery is a 404.

    A quick tunnel gets a NEW random URL every time it starts. After starting this script:
      1. Copy the printed https://<random>.trycloudflare.com URL.
      2. Clerk Dashboard -> Webhooks -> your endpoint -> Edit -> Endpoint URL =
         https://<random>.trycloudflare.com/webhooks/clerk  -> Save.
    The signing secret belongs to the endpoint, not the URL, so CLERK_WEBHOOK_SECRET stays the same.
    Only deleting/recreating the endpoint or rotating its secret needs a new secret in deploy/.env
    (then: docker compose ... --profile app up -d api).

    Leave this window open; closing it stops the tunnel.

.PARAMETER HostRun
    Tunnel to the host-run API (dotnet watch on http://localhost:5000) instead of the compose stack.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/webhook-tunnel.ps1
    powershell -ExecutionPolicy Bypass -File scripts/webhook-tunnel.ps1 -HostRun
#>
[CmdletBinding()]
param([switch]$HostRun)

if (-not (Get-Command cloudflared -ErrorAction SilentlyContinue)) {
    Write-Host 'cloudflared not found - install it with: winget install --id Cloudflare.cloudflared' -ForegroundColor Red
    Write-Host '(then open a new terminal so it is on PATH)'
    exit 1
}

if ($HostRun) {
    $arguments = @('tunnel', '--url', 'http://localhost:5000')
    $target = 'host-run API on http://localhost:5000'
}
else {
    $arguments = @('tunnel', '--url', 'http://localhost:80', '--http-host-header', 'api.codebench.localhost')
    $target = 'compose stack via Traefik (api.codebench.localhost)'
}

Write-Host "Tunnel -> $target" -ForegroundColor Cyan
Write-Host 'When the https://<random>.trycloudflare.com URL appears below:' -ForegroundColor Yellow
Write-Host '  Clerk Dashboard -> Webhooks -> your endpoint -> Edit URL -> https://<random>.trycloudflare.com/webhooks/clerk' -ForegroundColor Yellow
Write-Host '  The signing secret does not change - no .env update needed. Test: Testing -> Send example -> expect 204.' -ForegroundColor Yellow
Write-Host ''
& cloudflared @arguments
