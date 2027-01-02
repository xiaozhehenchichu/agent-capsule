param(
    [int]$ListenPort = 8766,
    [string]$TargetHost = '127.0.0.1',
    [int]$TargetPort = 8765
)
$ErrorActionPreference = 'Stop'
$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Any, $ListenPort)
$listener.Start()
Write-Host ("AgentCapsule Mobile LAN Relay active: 0.0.0.0:{0} -> {1}:{2}" -f $ListenPort, $TargetHost, $TargetPort)
Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
    Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } |
    ForEach-Object { Write-Host ("  Android URL: http://{0}:{1}/pair?token=<TOKEN>" -f $_.IPAddress, $ListenPort) }
Write-Host 'Press Ctrl+C to stop.'
try {
    while ($true) {
        $client = $listener.AcceptTcpClient()
        [System.Threading.ThreadPool]::QueueUserWorkItem({
            param($state)
            $in = $state[0]; $th = $state[1]; $tp = $state[2]
            $out = $null
            try {
                $out = [System.Net.Sockets.TcpClient]::new()
                $ar = $out.BeginConnect($th, $tp, $null, $null)
                if (-not $ar.AsyncWaitHandle.WaitOne(2000)) { return }
                $out.EndConnect($ar)
                $sIn = $in.GetStream(); $sOut = $out.GetStream()
                $t1 = $sIn.CopyToAsync($sOut, 65536)
                $t2 = $sOut.CopyToAsync($sIn, 65536)
                [System.Threading.Tasks.Task]::WaitAny([System.Threading.Tasks.Task[]]@($t1, $t2)) | Out-Null
            } catch {
            } finally {
                try { $in.Close() } catch {}
                if ($out) { try { $out.Close() } catch {} }
            }
        }, @($client, $TargetHost, $TargetPort)) | Out-Null
    }
} finally {
    $listener.Stop()
}
