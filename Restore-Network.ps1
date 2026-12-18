param([string]$ExpectedSid)
$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$sid = $identity.User.Value
try {
    if ($ExpectedSid -and $sid -ne $ExpectedSid) { throw 'Use the same Windows account that ran NetSwitch.' }
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    if (!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        $arguments = @('-NoProfile','-NoExit','-File',('"' + $PSCommandPath + '"'),'-ExpectedSid',$sid)
        Start-Process -FilePath "$PSHOME\powershell.exe" -Verb RunAs -ArgumentList $arguments
        exit 0
    }
    $mutex = [Threading.Mutex]::new($false,"Global\NetSwitch-$sid")
    $locked = $false
    try {
        try { $locked = $mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $locked = $true }
        if (!$locked) { throw 'Close NetSwitch using Exit in its notification-area menu, then run this again.' }
        $path = Join-Path $env:LOCALAPPDATA 'NetSwitch\routing-recovery.json'
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
            Write-Host 'No saved NetSwitch route changes require recovery.'
            exit 0
        }
        function Find-SavedRoute($Change) {
            $family = switch ([int]$Change.Key.Family) { 2 { '0.0.0.0/0' } 23 { '::/0' } default { throw 'Invalid saved route family.' } }
            $guid = [guid]$Change.Key.AdapterId
            $gateway = [Net.IPAddress]::Parse($Change.Key.Gateway)
            $interfaces = @(Get-NetAdapter -IncludeHidden | Where-Object { [guid]$_.InterfaceGuid -eq $guid })
            if ($interfaces.Count -ne 1) { return $null }
            $routes = @(Get-NetRoute -PolicyStore ActiveStore -DestinationPrefix $family -InterfaceIndex $interfaces[0].ifIndex -ErrorAction SilentlyContinue |
                Where-Object { [Net.IPAddress]::Parse($_.NextHop).Equals($gateway) })
            if ($routes.Count -ne 1) { return $null }
            $routes[0]
        }
        function Restore-Phase($Changes) {
            $items = @($Changes)
            [array]::Reverse($items)
            $errors = [Collections.Generic.List[string]]::new()
            foreach ($change in $items) {
                try {
                    $route = Find-SavedRoute $change
                    if ($null -eq $route) {
                        Write-Host "Skipped gone/offline default route ($($change.Key.AdapterId) -> $($change.Key.Gateway))."
                        continue
                    }
                    $before = [uint32]$change.Before
                    $after = [uint32]$change.After
                    if ($route.RouteMetric -eq $before) { continue }
                    if ($route.RouteMetric -ne $after) { throw 'A saved route was changed by Windows or another program.' }
                    Set-NetRoute -InputObject $route -RouteMetric $before -Confirm:$false
                    if ((Find-SavedRoute $change).RouteMetric -ne $before) { throw 'Windows did not confirm recovery of a saved route.' }
                } catch { $errors.Add($_.Exception.Message) }
            }
            if ($errors.Count) { throw ($errors -join [Environment]::NewLine) }
        }
        function Restore-InterfacePhase($Changes) {
            if ($null -eq $Changes) { return }
            $items = @($Changes)
            [array]::Reverse($items)
            $errors = [Collections.Generic.List[string]]::new()
            foreach ($change in $items) {
                try {
                    $family = switch ([int]$change.Key.Family) { 2 { 'IPv4' } 23 { 'IPv6' } default { throw 'Invalid saved interface family.' } }
                    $guid = [guid]$change.Key.AdapterId
                    $adapters = @(Get-NetAdapter -IncludeHidden | Where-Object { [guid]$_.InterfaceGuid -eq $guid })
                    if ($adapters.Count -ne 1) {
                        Write-Host "Skipped unplugged/missing network adapter ($guid)."
                        continue
                    }
                    $idx = $adapters[0].ifIndex
                    $iface = Get-NetIPInterface -PolicyStore ActiveStore -AddressFamily $family -InterfaceIndex $idx
                    $beforeAuto = [bool]$change.Before.Automatic
                    $beforeMetric = [uint16]$change.Before.Metric
                    $afterAuto = [bool]$change.After.Automatic
                    $afterMetric = [uint16]$change.After.Metric
                    $curAuto = ($iface.AutomaticMetric -eq 'Enabled')
                    if ($beforeAuto -and $curAuto) { continue }
                    if (!$beforeAuto -and !$curAuto -and $iface.InterfaceMetric -eq $beforeMetric) { continue }
                    if (($afterAuto -and !$curAuto) -or (!$afterAuto -and ($curAuto -or $iface.InterfaceMetric -ne $afterMetric))) {
                        throw 'A saved interface metric was changed by Windows or another program.'
                    }
                    if ($beforeAuto) {
                        Set-NetIPInterface -InterfaceIndex $idx -AddressFamily $family -AutomaticMetric Enabled -Confirm:$false
                        if ((Get-NetIPInterface -PolicyStore ActiveStore -AddressFamily $family -InterfaceIndex $idx).AutomaticMetric -ne 'Enabled') {
                            throw 'Windows did not confirm automatic metric recovery.'
                        }
                    } else {
                        Set-NetIPInterface -InterfaceIndex $idx -AddressFamily $family -InterfaceMetric $beforeMetric -Confirm:$false
                        $check = Get-NetIPInterface -PolicyStore ActiveStore -AddressFamily $family -InterfaceIndex $idx
                        if ($check.AutomaticMetric -ne 'Disabled' -or $check.InterfaceMetric -ne $beforeMetric) {
                            throw 'Windows did not confirm interface metric recovery.'
                        }
                    }
                } catch { $errors.Add($_.Exception.Message) }
            }
            if ($errors.Count) { throw ($errors -join [Environment]::NewLine) }
        }
        $journal = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json
        if ($null -eq $journal -or !$journal.PSObject.Properties['Original'] -or !$journal.PSObject.Properties['Pending']) {
            throw 'Invalid NetSwitch recovery journal.'
        }
        $hasPendingIf = $journal.PSObject.Properties['PendingInterfaces'] -and $null -ne $journal.PendingInterfaces
        if ($null -ne $journal.Pending -or $hasPendingIf) {
            if ($null -ne $journal.Pending) { Restore-Phase $journal.Pending }
            if ($hasPendingIf) { Restore-InterfacePhase $journal.PendingInterfaces }
            $journal.Pending = $null
            if ($journal.PSObject.Properties['PendingInterfaces']) { $journal.PendingInterfaces = $null }
            $pendingPath = "$path.manual.tmp"
            $json = $journal | ConvertTo-Json -Depth 8
            $stream = [IO.File]::Open($pendingPath,[IO.FileMode]::Create,[IO.FileAccess]::Write,[IO.FileShare]::None)
            try {
                $bytes = [Text.Encoding]::UTF8.GetBytes($json)
                $stream.Write($bytes,0,$bytes.Length)
                $stream.Flush($true)
            } finally { $stream.Dispose() }
            [IO.File]::Replace($pendingPath,$path,[NullString]::Value)
        }
        Restore-Phase $journal.Original
        if ($journal.PSObject.Properties['OriginalInterfaces'] -and $null -ne $journal.OriginalInterfaces) {
            Restore-InterfacePhase $journal.OriginalInterfaces
        }
        Remove-Item -LiteralPath $path
        Write-Host 'Windows confirmed restoration of saved NetSwitch routes and interface metrics.'
    } finally {
        if ($locked) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    Write-Host 'If a recovery journal exists, it has been retained.'
    exit 1
}