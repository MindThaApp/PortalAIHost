<#
.SYNOPSIS  Runs a personal-build Portal AI Host from a temp copy with the test cloud provider (cloud:fake) switched on.
.DESCRIPTION
  Nothing here touches the real Host or its data: the copy, the data root and the pipe are all separate, and the
  test provider never leaves the PC and costs nothing.
  Steps: publish (once) -> copy ffmpeg -> start with PORTALAIHOST_TEST_DATA_ROOT and PORTALAIHOST_FAKE_CLOUD=1 ->
  print the base address -> approve access requests for a while so an app can get a token.
.PARAMETER Root        Folder for the copy and the data (default: %TEMP%\portalaihost-fakecloud).
.PARAMETER SlotScript  Path of the machine-wide build-slot script; the publish waits for a slot when given.
.PARAMETER ApproveSeconds  How long to approve access requests (default 600). 0 = do not approve.
.PARAMETER AllowExternalModels  Also switch on "use models from other apps" for each approved test app (default true), so it can reach a stub chat server.
.PARAMETER Stop        Stop the instance started from -Root (matched by its command line) and exit.
#>
param(
  [string]$Root = (Join-Path $env:TEMP 'portalaihost-fakecloud'),
  [string]$SlotScript = '',
  [int]$ApproveSeconds = 600,
  [switch]$Stop,
  [bool]$AllowExternalModels = $true
)
$ErrorActionPreference = 'Stop'
$bin = Join-Path $Root 'bin'; $data = Join-Path $Root 'data'
function Find-Own { Get-CimInstance Win32_Process -Filter "Name='PortalAIHost.Service.exe'" | Where-Object { $_.ExecutablePath -and ($_.ExecutablePath -replace '/','\').StartsWith($bin, 'OrdinalIgnoreCase') } }
if ($Stop) { Find-Own | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }; 'stopped'; return }

$repo = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path (Join-Path $bin 'PortalAIHost.Service.exe'))) {
  $slot = $null
  if ($SlotScript) { $slot = & $SlotScript -Take -Who 'host-fake-cloud' }
  try {
    $env:MSBUILDDISABLENODEREUSE = '1'
    dotnet publish (Join-Path $repo 'src\PortalAIHost.Service\PortalAIHost.Service.csproj') -c Release -r win-x64 --self-contained true `
      -p:PersonalBuild=true -p:PublishAot=false -nodeReuse:false -o $bin -v q 2>&1 | Select-String 'error|Warn.*[1-9] Warn' | Select-Object -First 10
  } finally { if ($slot) { & $SlotScript -Release -Slot $slot } }
}
if (-not (Test-Path (Join-Path $bin 'PortalAIHost.Service.exe'))) { throw 'publish failed' }

# ffmpeg for the test clip: the Host looks in <app>\engine\ffmpeg\ffmpeg.exe.
$ffDir = Join-Path $bin 'engine\ffmpeg'; New-Item -ItemType Directory -Force $ffDir | Out-Null
if (-not (Test-Path (Join-Path $ffDir 'ffmpeg.exe'))) {
  $ff = (Get-Command ffmpeg -ErrorAction SilentlyContinue).Source
  if (-not $ff) { throw 'ffmpeg.exe was not found on PATH; the test clip needs it.' }
  Copy-Item $ff $ffDir
  $probe = Join-Path (Split-Path $ff) 'ffprobe.exe'; if (Test-Path $probe) { Copy-Item $probe $ffDir }
}

New-Item -ItemType Directory -Force $data | Out-Null
# The Host refuses a test data root without this marker file (so a real folder is never taken for one).
if (-not (Test-Path (Join-Path $data '.portal-ai-host-test-root'))) { Set-Content -Path (Join-Path $data '.portal-ai-host-test-root') -Value 'test data root' }
if (-not (Find-Own)) {
  $psi = New-Object Diagnostics.ProcessStartInfo (Join-Path $bin 'PortalAIHost.Service.exe')
  $psi.WorkingDirectory = $bin; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
  $psi.Environment['PORTALAIHOST_TEST_DATA_ROOT'] = $data
  $psi.Environment['PORTALAIHOST_FAKE_CLOUD'] = '1'
  [void][Diagnostics.Process]::Start($psi)
}
$disc = Join-Path $data 'discovery\host.json'
for ($i = 0; $i -lt 60 -and -not (Test-Path $disc); $i++) { Start-Sleep -Milliseconds 500 }
if (-not (Test-Path $disc)) { throw "host did not write $disc" }
$info = Get-Content $disc -Raw | ConvertFrom-Json
"Host is up. Discovery file: $disc"
"Base address: $($info.base_url)"
"Run again with -Stop to quit it."

if ($ApproveSeconds -gt 0) {
  $sha = [Security.Cryptography.SHA256]::Create()
  $h = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes([IO.Path]::GetFullPath($data).ToUpperInvariant()))) -replace '-', '').Substring(0, 16)
  $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  $pipe = New-Object IO.Pipes.NamedPipeClientStream('.', "PortalAIHost.Control.$sid.test-$h", 'InOut')
  $pipe.Connect(15000)
  $rd = New-Object IO.StreamReader($pipe, [Text.Encoding]::UTF8); $wr = New-Object IO.StreamWriter($pipe, (New-Object Text.UTF8Encoding $false)); $wr.AutoFlush = $true
  "Approving access requests for $ApproveSeconds s (test instance only)..."
  $end = (Get-Date).AddSeconds($ApproveSeconds); $n = 0
  function Ask($type, $payload) {
    $script:n++; $id = "m$script:n"
    $o = @{ id = $id; type = $type }; if ($payload) { $o.payload = $payload }
    $wr.WriteLine(($o | ConvertTo-Json -Compress -Depth 4))
    while ($true) {   # events may arrive between requests: wait for the answer with our id
      $t = $rd.ReadLineAsync(); if (-not $t.Wait(10000) -or $null -eq $t.Result) { return $null }
      $m = $t.Result | ConvertFrom-Json; if ($m.id -eq $id) { return $m }
    }
  }
  if ($AllowExternalModels) { $cl = Ask 'clients.list' $null; foreach ($c in @($cl.payload.clients)) { if ($c.app_id -and -not $c.use_external_models) { [void](Ask 'apps.set_control' @{ app_id = $c.app_id; use_external_models = $true }) } } }
  while ((Get-Date) -lt $end) {
    $list = Ask 'approvals.list' $null; if ($null -eq $list) { break }
    foreach ($p in @($list.payload.pending)) { if ($p.request_id) { [void](Ask 'approvals.approve' @{ request_id = $p.request_id }); "approved $($p.app_id)"; if ($AllowExternalModels) { [void](Ask 'apps.set_control' @{ app_id = $p.app_id; use_external_models = $true }) } } }
    Start-Sleep -Seconds 2
  }
  $pipe.Dispose()
}
