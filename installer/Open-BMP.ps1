# Opens BMP in the browser once the service answers. The first start after an install (or a boot) creates or upgrades the database,
# which can take a minute, so this waits for the health check instead of showing an error page.
param(
    [int] $Port = 5080,
    [int] $WaitSeconds = 240
)

$url = "http://localhost:$Port"
$deadline = (Get-Date).AddSeconds($WaitSeconds)
while ((Get-Date) -lt $deadline) {
    try {
        $answer = Invoke-WebRequest "$url/health/ready" -UseBasicParsing -TimeoutSec 3
        if ($answer.StatusCode -eq 200) { break }
    }
    catch { }
    Start-Sleep -Seconds 2
}

Start-Process $url
