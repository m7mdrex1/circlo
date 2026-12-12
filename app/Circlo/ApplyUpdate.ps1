param([int]$ParentId, [string]$Executable)

$ErrorActionPreference = 'Stop'
$destination = [IO.Path]::GetDirectoryName($Executable)
$source = Join-Path $PSScriptRoot 'package'
$prefix = $source + '\'
$changed = [Collections.Generic.List[object]]::new()
$updateLock = $null
$canRestart = $false
$launched = $null
$keepRecoveryFiles = $false

try {
    $updateLock = [Threading.Mutex]::new($false, 'Circlo.ApplyingUpdate')
    if (!$updateLock.WaitOne(0)) { throw 'Another Circlo update is already running.' }
    $parent = Get-Process -Id $ParentId -ErrorAction SilentlyContinue
    if ($parent -and $parent.Path -eq $Executable -and !$parent.WaitForExit(15000)) {
        throw 'Circlo did not close. Reopen Settings and try again.'
    }
    $canRestart = $true

    foreach ($file in Get-ChildItem -LiteralPath $source -Recurse -File) {
        $relative = $file.FullName.Substring($prefix.Length)
        $target = Join-Path $destination $relative
        $dir = Split-Path -Parent $target
        for ($path = $target; $path; $path = Split-Path -Parent $path) {
            if (Test-Path -LiteralPath $path) {
                if ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                    throw 'The installation uses a linked folder or file.'
                }
            }
        }
        [IO.Directory]::CreateDirectory($dir) | Out-Null
        $temporary = $target + '.circlo-new-' + [Guid]::NewGuid().ToString('N')
        try {
            [IO.File]::Copy($file.FullName, $temporary)
            $backup = $null
            if ([IO.File]::Exists($target)) {
                $backup = $temporary + '.backup'
                [IO.File]::Replace($temporary, $target, $backup)
            }
            else { [IO.File]::Move($temporary, $target) }
            $changed.Add([pscustomobject]@{ Target = $target; Backup = $backup })
        }
        finally {
            if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
        }
    }

    $updateLock.ReleaseMutex()
    $updateLock.Dispose()
    $updateLock = $null
    $launched = Start-Process -FilePath $Executable -WorkingDirectory $destination -WindowStyle Hidden -PassThru
    if ($launched.WaitForExit(3500)) { throw 'The updated app closed during startup.' }
    foreach ($entry in $changed) {
        if ($entry.Backup) { Remove-Item -LiteralPath $entry.Backup -Force -ErrorAction SilentlyContinue }
    }
}
catch {
    $reason = $_.Exception.Message
    for ($i = $changed.Count - 1; $i -ge 0; $i--) {
        $entry = $changed[$i]
        try {
            if ($entry.Backup) {
                $discard = $entry.Backup + '.discard'
                [IO.File]::Replace($entry.Backup, $entry.Target, $discard)
                Remove-Item -LiteralPath $discard -Force -ErrorAction SilentlyContinue
            }
            else { [IO.File]::Delete($entry.Target) }
        }
        catch { $keepRecoveryFiles = $true }
    }
    if ($updateLock) { $updateLock.Dispose(); $updateLock = $null }
    if ($canRestart -and !$keepRecoveryFiles) {
        Start-Process -FilePath $Executable -WorkingDirectory $destination -WindowStyle Hidden -ErrorAction SilentlyContinue
    }
    Add-Type -AssemblyName System.Windows.Forms
    $message = if ($keepRecoveryFiles) { "Circlo could not restore some files. Reinstall the Windows package in $destination." }
        else { "The update could not finish. Your previous files are still available. $reason" }
    [Windows.Forms.MessageBox]::Show($message, 'Circlo update', 'OK', 'Error') | Out-Null
    exit 1
}
finally {
    if ($updateLock) { $updateLock.Dispose() }
    if (!$keepRecoveryFiles -and [IO.Path]::GetFileName($PSScriptRoot) -like 'Circlo-update-*') {
        Remove-Item -LiteralPath $PSScriptRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
