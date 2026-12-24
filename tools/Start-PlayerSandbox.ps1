# Run on the host. Only explicitly named player files go into the read-only share.
[CmdletBinding()]
param(
    [string[]] $PlayerFile = @(),
    [switch] $Networking,
    [switch] $SaveResults,
    [switch] $PrepareOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$ffmpeg = (Get-Command ffmpeg.exe -CommandType Application).Source
$sandbox = (Get-Command WindowsSandbox.exe -CommandType Application).Source
$run = Join-Path $root ('build\player-sandbox\' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
$stage = New-Item -ItemType Directory -Path "$run\Input"
$players = New-Item -ItemType Directory -Path "$stage\Players"
foreach ($path in $PlayerFile) {
    $file = Get-Item -LiteralPath $path
    if ($file.PSIsContainer) { throw "Specify an individual installer or archive: $path" }
    if (Test-Path -LiteralPath "$players\$($file.Name)") { throw "Duplicate file name: $path" }
    Copy-Item -LiteralPath $file.FullName -Destination $players.FullName
}

dotnet publish "$root\src\SMTCBridge\SMTCBridge.csproj" -c Release -r win-x64 --self-contained true -p:DebugLog=true -o $stage.FullName
if ($LASTEXITCODE) { throw 'Could not publish the bridge.' }
Copy-Item -LiteralPath "$PSScriptRoot\Watch-PlayerSandbox.ps1" -Destination $stage.FullName

# Silent audio with real ID3 tags. Different covers make stale artwork visible.
foreach ($n in 1, 2) {
    $colour = @('0x13568c', '0xd48027')[$n - 1]
    & $ffmpeg -loglevel error -f lavfi -i "color=c=$($colour):size=200x200" -frames:v 1 "$run\$n.jpg"
    if ($LASTEXITCODE) { throw 'Could not generate artwork.' }
    $tags = @('-metadata', "title=Sandbox Track $n", '-metadata', 'artist=Bridge Test',
        '-metadata', 'album=Compatibility', '-metadata', "track=$n/2", '-metadata', 'genre=Test',
        '-metadata:s:v', 'title=Cover', '-metadata:s:v', 'comment=Cover (front)')
    & $ffmpeg -loglevel error -f lavfi -i 'anullsrc=r=44100:cl=stereo' -i "$run\$n.jpg" -t 180 -c:a libmp3lame -b:a 64k -c:v copy -map 0:a -map 1:v -id3v2_version 3 @tags "$stage\test$n.mp3"
    if ($LASTEXITCODE) { throw 'Could not generate test audio.' }
}

$network = if ($Networking) { 'Enable' } else { 'Disable' }
$outputMap = ''
if ($SaveResults) {
    $results = New-Item -ItemType Directory -Path "$run\Results"
    $outputMap = "<MappedFolder><HostFolder>$([Security.SecurityElement]::Escape($results.FullName))</HostFolder><SandboxFolder>C:\BridgeResults</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>"
    Write-Host "The guest can write to $results"
}
$config = "$run\Players.wsb"
@"
<Configuration>
  <Networking>$network</Networking>
  <AudioInput>Disable</AudioInput>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$([Security.SecurityElement]::Escape($stage.FullName))</HostFolder>
      <SandboxFolder>C:\BridgeInput</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
    $outputMap
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoProfile -NoExit -ExecutionPolicy Bypass -File C:\BridgeInput\Watch-PlayerSandbox.ps1</Command>
  </LogonCommand>
</Configuration>
"@ | Set-Content -LiteralPath $config -Encoding UTF8
Write-Host "Sandbox configuration saved to $config"
if (!$PrepareOnly) { Start-Process -FilePath $sandbox -ArgumentList ('"' + $config + '"') }
