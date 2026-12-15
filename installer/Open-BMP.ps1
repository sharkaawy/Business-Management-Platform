# Opens BMP in the browser once the service answers. The first start after an install (or a boot) creates or upgrades the database,
# which can take a minute, so this waits for the health check instead of showing an error page.
param(
    [int] $Port = 5080,
    [int] $WaitSeconds = 240
)

$url = "http://localhost:$Port"
$deadline = (Get-Date).AddSeconds($WaitSeconds)
$ready = $false
while ((Get-Date) -lt $deadline) {
    try {
        $answer = Invoke-WebRequest "$url/health/ready" -UseBasicParsing -TimeoutSec 3
        if ($answer.StatusCode -eq 200) { $ready = $true; break }
    }
    catch { }
    Start-Sleep -Seconds 2
}

if ($ready) {
    Start-Process $url
}
else {
    # The service could not prepare its database: show why instead of a browser error page.
    $why = Join-Path $env:ProgramData 'BMP\data\startup-error.txt'
    if (Test-Path $why) { Start-Process notepad.exe $why } else { Start-Process $url }
}
