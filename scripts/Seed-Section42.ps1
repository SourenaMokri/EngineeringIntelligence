param(
    [string]$BaseUrl = 'http://localhost:5000',
    [ValidateRange(1, 3600)][int]$TimeoutSeconds = 180
)
$ErrorActionPreference = 'Stop'
$deadline = [DateTimeOffset]::UtcNow.AddSeconds($TimeoutSeconds)
function Invoke-SeedRequest {
    param([string]$Uri, [string]$Method = 'Get', [string]$Body)
    $request = @{ Uri = $Uri; Method = $Method; TimeoutSec = 30 }
    if ($PSBoundParameters.ContainsKey('Body')) {
        $request.ContentType = 'application/json'
        $request.Body = $Body
    }
    while ($true) {
        try { return Invoke-RestMethod @request }
        catch {
            $response = $_.Exception.Response
            if (-not $response -or [int]$response.StatusCode -ne 429) { throw }
            $retrySeconds = 5
            $parsedSeconds = 0
            if ([int]::TryParse($response.Headers['Retry-After'], [ref]$parsedSeconds)) {
                $retrySeconds = [Math]::Max(1, [Math]::Min(30, $parsedSeconds))
            }
            if ([DateTimeOffset]::UtcNow.AddSeconds($retrySeconds) -ge $deadline) {
                throw 'Timed out waiting for the development API rate limit.'
            }
            Start-Sleep -Seconds $retrySeconds
        }
    }
}
$uri = [Uri]$BaseUrl
if (-not $uri.IsLoopback -or $uri.Scheme -notin @('http', 'https')) {
    throw 'This development-only seed script requires a loopback API URL.'
}
$BaseUrl = $BaseUrl.TrimEnd('/')
# OpenAPI and embedding lifecycle endpoints are available only in Development.
$openapi = Invoke-SeedRequest "$BaseUrl/openapi/v1.json"
if (-not $openapi.paths.'/api/semantic-search/documents') {
    throw 'Start the Development API before seeding.'
}
$active = Invoke-SeedRequest "$BaseUrl/api/embedding-versions/active"
if (-not $active.id -or -not $active.version) { throw 'An active embedding version is required.' }
$documents = Get-Content (Join-Path $PSScriptRoot '../database/seeds/section-4.2-documents.json') -Raw | ConvertFrom-Json
foreach ($document in $documents) {
    # Existing ingestion upserts stable document IDs and queues the active-version worker.
    # The worker reuses chunking, content-hash checks and guarded chunk upserts.
    $result = Invoke-SeedRequest "$BaseUrl/api/semantic-search/documents" -Method Post -Body (
        $document | ConvertTo-Json -Depth 8)
    if ($result.status -ne 'Queued') { throw 'Enable EmbeddingVersioning to seed through the active version.' }
}
$version = [Uri]::EscapeDataString($active.version)
do {
    $progress = Invoke-SeedRequest "$BaseUrl/api/embedding-versions/$version/progress"
    if ($progress.status -in @('Failed', 'Cancelled')) {
        throw "Active-version ingestion ended with status $($progress.status)."
    }
    if ($progress.status -eq 'Completed') { break }
    if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'Timed out waiting for active-version ingestion.' }
    Start-Sleep -Seconds 2
} while ($true)
if ($progress.failed -gt 0) { throw 'Active-version ingestion reported failed chunks.' }
$current = Invoke-SeedRequest "$BaseUrl/api/embedding-versions/active"
if ($current.id -ne $active.id) { throw 'The active embedding version changed. Retry seeding.' }
# Keyword retrieval reads persisted chunks without another embedding/model call.
$persisted = Invoke-SeedRequest "$BaseUrl/api/search/keyword" -Method Post -Body (
    @{ query = 'Project Orion'; topK = 100; filters = @{ tags = @('section-4.2', 'project-orion') } } | ConvertTo-Json -Depth 5)
if (@($persisted.results).Count -ge 100) { throw 'Chunk report reached the retrieval limit; inspect persisted chunks directly.' }
foreach ($document in $documents) {
    if (-not @($persisted.results | Where-Object { $_.documentId -ceq $document.id }).Count) {
        throw "No persisted active-version chunks found for $($document.id)."
    }
}
Write-Output "Persisted documents and chunks in active embedding version $($active.version):"
$persisted.results | Where-Object { $_.documentId -cin $documents.id } |
    Sort-Object documentId, chunkId | Select-Object documentId, chunkId
