param([string]$Target = "192.168.0.21", [int]$Minutes = 15, [string]$Out = "$env:LOCALAPPDATA\DesktopVRMirror\logs\netprobe.txt")
# ping spikes to file
$p = New-Object System.Net.NetworkInformation.Ping
$end = (Get-Date).AddMinutes($Minutes)
$max = 0; $lost = 0; $n = 0; $next = (Get-Date).AddSeconds(10)
"start $(Get-Date -Format HH:mm:ss.fff) target $Target" | Out-File $Out -Encoding utf8
while ((Get-Date) -lt $end) {
    $t0 = Get-Date
    try { $r = $p.Send($Target, 500) } catch { $r = $null }
    $n++
    if ($r -eq $null -or $r.Status -ne 'Success') { $lost++; "$(Get-Date -Format HH:mm:ss.fff) LOST" | Out-File $Out -Append -Encoding utf8 }
    else {
        if ($r.RoundtripTime -gt $max) { $max = $r.RoundtripTime }
        if ($r.RoundtripTime -ge 25) { "$(Get-Date -Format HH:mm:ss.fff) rtt $($r.RoundtripTime) ms" | Out-File $Out -Append -Encoding utf8 }
    }
    if ((Get-Date) -ge $next) { "$(Get-Date -Format HH:mm:ss) sum: $n pings, max $max ms, lost $lost" | Out-File $Out -Append -Encoding utf8; $max = 0; $lost = 0; $n = 0; $next = (Get-Date).AddSeconds(10) }
    $left = 50 - ((Get-Date) - $t0).TotalMilliseconds
    if ($left -gt 0) { Start-Sleep -Milliseconds $left }
}
