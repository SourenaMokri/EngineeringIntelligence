param([string]$Container = 'observability', [string]$GrafanaUrl = 'http://localhost:3000')
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$dashboardPath = Join-Path $repository 'observability/grafana/dashboards/ai-semantic-cache-performance.json'
$providerPath = Join-Path $repository 'observability/grafana/provisioning/dashboards/semantic-cache.yaml'
docker exec $Container mkdir -p /data/grafana/dashboards
if ($LASTEXITCODE -ne 0) { throw 'Cannot create Grafana dashboard directory.' }
docker cp $dashboardPath "${Container}:/data/grafana/dashboards/ai-semantic-cache-performance.json"
if ($LASTEXITCODE -ne 0) { throw 'Cannot copy Grafana dashboard.' }
docker cp $providerPath "${Container}:/otel-lgtm/grafana/conf/provisioning/dashboards/semantic-cache.yaml"
if ($LASTEXITCODE -ne 0) { throw 'Cannot copy Grafana provider.' }
# The inspected local LGTM stack permits anonymous Admin imports. If disabled,
# import this file through an authenticated Grafana session instead.
$dashboard = Get-Content $dashboardPath -Raw | ConvertFrom-Json
$payload = @{ dashboard = $dashboard; overwrite = $true; message = 'Provision Module 3.12 semantic cache performance' } | ConvertTo-Json -Depth 40
$result = Invoke-RestMethod -Method Post -Uri "$GrafanaUrl/api/dashboards/db" -ContentType 'application/json' -Body $payload
Write-Output "Provisioned $($dashboard.title): $GrafanaUrl$($result.url)"
