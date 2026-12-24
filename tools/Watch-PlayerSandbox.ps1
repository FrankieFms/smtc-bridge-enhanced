# Guest only. Keep the bridge, player files and logs off the read-only input share.
$ErrorActionPreference = 'Stop'
if ($PSScriptRoot -ne 'C:\BridgeInput' -or $env:USERNAME -ne 'WDAGUtilityAccount') {
    throw 'Run Start-PlayerSandbox.ps1 on the host instead.'
}
$lab = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Bridge Test'
Copy-Item -LiteralPath $PSScriptRoot -Destination $lab -Recurse
$results = if (Test-Path 'C:\BridgeResults') { 'C:\BridgeResults' } else { $lab }
$report = Join-Path $results ('sessions-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.jsonl')
$app = Start-Process -FilePath "$lab\SMTC-Bridge.exe" -WorkingDirectory $lab -PassThru
Write-Host "Play test1.mp3 and test2.mp3 from $lab in each player. Both tracks are silent."
Write-Host "Installers are in the Players folder. See http://127.0.0.1:5000/ for artwork."
Write-Host "Saving observations to $report. Press Ctrl+C to stop monitoring."
$last = ''
while (!$app.HasExited) {
    try {
        $data = Invoke-RestMethod 'http://127.0.0.1:5000/now-playing' -TimeoutSec 5
        if ($data.error) { throw $data.error }
        $rows = @(foreach ($session in $data.sessions) {
            $media = $session.media_properties
            $time = $session.timeline_properties
            [ordered]@{
                app = $session.source_app_id
                status = $session.playback_info.PlaybackStatus
                title = $media.Title
                artist = $media.Artist
                album = $media.AlbumTitle
                artwork = [bool]$media.Thumbnail
                positionMs = $time.Position
                durationMs = $time.EndTime
            }
        })
        $snapshot = [ordered]@{ current = $data.current_session_id; sessions = $rows }
    } catch {
        $snapshot = [ordered]@{ error = $_.Exception.Message }
    }
    $line = ConvertTo-Json $snapshot -Depth 5 -Compress
    if ($line -ne $last) {
        $last = $line
        $snapshot.time = (Get-Date).ToString('o')
        $line = ConvertTo-Json $snapshot -Depth 5 -Compress
        Write-Host $line
        Add-Content -LiteralPath $report -Value $line -Encoding UTF8
    }
    Start-Sleep -Seconds 1
}
Write-Host "The bridge closed with exit code $($app.ExitCode)."
