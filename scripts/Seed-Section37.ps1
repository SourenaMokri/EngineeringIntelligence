param(
    [string]$BaseUrl = 'http://localhost:5000',
    [switch]$Force
)
$ErrorActionPreference = 'Stop'
$uri = [Uri]$BaseUrl
if (-not $uri.IsLoopback -or $uri.Scheme -notin @('http', 'https')) {
    throw 'This development-only seed script requires a loopback API URL.'
}
$BaseUrl = $BaseUrl.TrimEnd('/')
# OpenAPI is mapped only in Development in this application.
$openapi = Invoke-RestMethod "$BaseUrl/openapi/v1.json"
if (-not $openapi.paths.'/api/search/keyword') { throw 'Start the Development API with Section 3.7 enabled.' }
$documents = Get-Content (Join-Path $PSScriptRoot '../database/seeds/section-3.7-documents.json') -Raw | ConvertFrom-Json
$existing = Invoke-RestMethod "$BaseUrl/api/search/keyword" -Method Post -ContentType 'application/json' -Body (
    @{ query = 'engineering'; topK = 100; filters = @{ tags = @('section-3.7') } } | ConvertTo-Json -Depth 5)
$ids = @{}
foreach ($result in $existing.results) { $ids[$result.documentId] = $true }
$indexed = 0
foreach ($document in $documents) {
    if (-not $Force -and $ids.ContainsKey($document.id)) { continue }
    # Existing ingestion performs the embedding and guarded tenant-scoped upsert.
    $null = Invoke-RestMethod "$BaseUrl/api/semantic-search/documents" -Method Post -ContentType 'application/json' -Body (
        $document | ConvertTo-Json -Depth 8)
    $indexed++
}
Write-Output "Indexed $indexed documents; skipped $($documents.Count - $indexed) existing documents."
