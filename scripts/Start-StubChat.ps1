<#
.SYNOPSIS  A stand-in chat server for tests: answers /v1/models and /v1/chat/completions with a fixed reply, and (optionally)
           registers itself as an external backend in the TEST data root of Start-HostFakeCloud.ps1.
.DESCRIPTION
  No model, no GPU, no network beyond 127.0.0.1. The reply text comes from -ReplyFile (for a planner test: the JSON the
  planner should "write"), or a short default sentence. Streaming (stream:true) and plain replies are both supported.
.PARAMETER Port       Loopback port (default 18999).
.PARAMETER ReplyFile  A file whose whole text is returned as the assistant message.
.PARAMETER Model      Model id shown in /v1/models (default stub-director).
.PARAMETER Register   Write backends.json into the test data root (needs the marker file) so the Host lists this server.
                      Restart the Host afterwards (Start-HostFakeCloud.ps1 -Stop, then start it again).
.PARAMETER Root       The Start-HostFakeCloud.ps1 root (default %TEMP%\portalaihost-fakecloud).
#>
param(
  [int]$Port = 18999,
  [string]$ReplyFile = '',
  [string]$Model = 'stub-director',
  [switch]$Register,
  [string]$Root = (Join-Path $env:TEMP 'portalaihost-fakecloud')
)
$ErrorActionPreference = 'Stop'
$reply = if ($ReplyFile) { Get-Content -Raw -LiteralPath $ReplyFile } else { 'This is the stub chat server.' }

if ($Register) {
  $data = Join-Path $Root 'data'
  if (-not (Test-Path (Join-Path $data '.portal-ai-host-test-root'))) { throw "No test data root at $data; run Start-HostFakeCloud.ps1 first." }
  $cfg = @{ schema_version = 1; settings = @{ enabled = $true; fallback_to_local = $false; backends = @(@{
      id = 'stub-director'; name = 'Stub chat'; profile_id = 'openai'; address = "http://127.0.0.1:$Port"; enabled = $true
      models = @(); added_at = (Get-Date).ToUniversalTime().ToString('o') }) } }
  $file = Join-Path $data 'backends.json'
  if (Test-Path $file) { throw "$file already exists; not overwriting it." }
  ($cfg | ConvertTo-Json -Depth 6) | Set-Content -LiteralPath $file -Encoding utf8
  "Registered the stub in $file. Restart the Host to pick it up."
}

function Send($ctx, [int]$code, [string]$type, [string]$body) {
  $b = [Text.Encoding]::UTF8.GetBytes($body)
  $ctx.Response.StatusCode = $code; $ctx.Response.ContentType = $type; $ctx.Response.ContentLength64 = $b.Length
  $ctx.Response.OutputStream.Write($b, 0, $b.Length); $ctx.Response.Close()
}
$l = New-Object Net.HttpListener; $l.Prefixes.Add("http://127.0.0.1:$Port/"); $l.Start()
"Stub chat on http://127.0.0.1:$Port/ (model $Model). Stop it with Ctrl+C or by ending this process."
while ($l.IsListening) {
  $ctx = $l.GetContext(); $path = $ctx.Request.Url.AbsolutePath
  try {
    if ($path -eq '/v1/models') { Send $ctx 200 'application/json' (@{ object = 'list'; data = @(@{ id = $Model; object = 'model'; owned_by = 'stub' }) } | ConvertTo-Json -Depth 4 -Compress) }
    elseif ($path -eq '/v1/chat/completions') {
      $body = (New-Object IO.StreamReader $ctx.Request.InputStream).ReadToEnd(); $stream = $body -match '"stream"\s*:\s*true'
      if ($stream) {
        $chunk = @{ id = 'stub-1'; object = 'chat.completion.chunk'; model = $Model; choices = @(@{ index = 0; delta = @{ role = 'assistant'; content = $reply }; finish_reason = $null }) } | ConvertTo-Json -Depth 6 -Compress
        $end = @{ id = 'stub-1'; object = 'chat.completion.chunk'; model = $Model; choices = @(@{ index = 0; delta = @{}; finish_reason = 'stop' }) } | ConvertTo-Json -Depth 6 -Compress
        Send $ctx 200 'text/event-stream' ("data: $chunk`n`ndata: $end`n`ndata: [DONE]`n`n")
      } else {
        Send $ctx 200 'application/json' (@{ id = 'stub-1'; object = 'chat.completion'; model = $Model; choices = @(@{ index = 0; message = @{ role = 'assistant'; content = $reply }; finish_reason = 'stop' }); usage = @{ prompt_tokens = 1; completion_tokens = 1; total_tokens = 2 } } | ConvertTo-Json -Depth 6 -Compress)
      }
    } else { Send $ctx 404 'application/json' '{"error":{"message":"not found"}}' }
  } catch { try { $ctx.Response.Abort() } catch {} }
}
