# Circlo installer - runs from the self-extracting Circlo-Setup.exe (no admin needed).
# Unpacks circlo.tar.xz to %LOCALAPPDATA%\Programs\Circlo, adds shortcuts, optionally starts with Windows.
Add-Type -AssemblyName System.Windows.Forms
$ErrorActionPreference = 'Stop'
$title = 'Circlo Setup'
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Circlo'
$payload = Join-Path $PSScriptRoot 'circlo.tar.xz'
$stage = Join-Path (Split-Path $dest) ('Circlo-stage-' + [guid]::NewGuid())
$previous = Join-Path $stage 'previous'
$incoming = Join-Path $stage 'incoming'

function Say($text, $icon = 'Information') { [System.Windows.Forms.MessageBox]::Show($text, $title, 'OK', $icon) | Out-Null }

try {
    $answer = [System.Windows.Forms.MessageBox]::Show(
        "Install Circlo to:`n$dest`n`nCircle to Search (Home) and drag-and-drop file tools for Windows.",
        $title, 'OKCancel', 'Information')
    if ($answer -ne 'OK') { exit 0 }

    New-Item -ItemType Directory -Force $incoming | Out-Null
    & "$env:SystemRoot\System32\tar.exe" -xJf $payload -C $incoming
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath "$incoming\Circlo.exe" -PathType Leaf)) {
        throw "Could not unpack the files (tar exit $LASTEXITCODE)."
    }

    $exe = Join-Path $dest 'Circlo.exe'
    foreach ($running in @(Get-Process Circlo -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })) {
        Stop-Process -InputObject $running -Force
        if (-not $running.WaitForExit(10000)) { throw 'Circlo is still using the installation folder.' }
    }
    if (Test-Path -LiteralPath $dest) { [IO.Directory]::Move($dest, $previous) }
    try { [IO.Directory]::Move($incoming, $dest) }
    catch {
        if (Test-Path -LiteralPath $previous) { [IO.Directory]::Move($previous, $dest) }
        throw
    }
    $ws = New-Object -ComObject WScript.Shell
    function New-Shortcut($path, $target, $arguments = '', $desc = 'Circlo') {
        $s = $ws.CreateShortcut($path); $s.TargetPath = $target; $s.Arguments = $arguments
        $s.WorkingDirectory = $dest; $s.IconLocation = "$exe,0"; $s.Description = $desc; $s.Save()
    }

    $desktop = [Environment]::GetFolderPath('Desktop')
    $menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Circlo'
    New-Item -ItemType Directory -Force $menu | Out-Null
    New-Shortcut (Join-Path $desktop 'Circlo.lnk') $exe
    New-Shortcut (Join-Path $menu 'Circlo.lnk') $exe

    # Uninstaller: removes the app, shortcuts and startup entry.
    $uninstall = @"
Get-Process Circlo -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Remove-Item '$(Join-Path $desktop 'Circlo.lnk')', '$(Join-Path ([Environment]::GetFolderPath('Startup')) 'Circlo.lnk')' -ErrorAction SilentlyContinue
Remove-Item '$menu' -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item '$dest' -Recurse -Force -ErrorAction SilentlyContinue
Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.MessageBox]::Show('Circlo was removed.', 'Circlo') | Out-Null
"@
    $uninstallPath = Join-Path $env:LOCALAPPDATA 'Programs\Circlo-uninstall.ps1'
    Set-Content $uninstallPath $uninstall -Encoding UTF8
    New-Shortcut (Join-Path $menu 'Uninstall Circlo.lnk') "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$uninstallPath`"" 'Uninstall Circlo'

    $startup = [System.Windows.Forms.MessageBox]::Show('Start Circlo automatically when Windows starts?', $title, 'YesNo', 'Question')
    $settingsFolder = Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'Circlo'
    $settingsPath = Join-Path $settingsFolder 'settings.json'
    $settings = [pscustomobject]@{}
    if (Test-Path -LiteralPath $settingsPath) {
        try {
            $saved = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
            if ($saved -is [pscustomobject]) { $settings = $saved }
        }
        catch {}
    }
    $settings | Add-Member -NotePropertyName StartWithWindows -NotePropertyValue ($startup -eq 'Yes') -Force
    New-Item -ItemType Directory -Force $settingsFolder | Out-Null
    [IO.File]::WriteAllText($settingsPath, ($settings | ConvertTo-Json -Depth 10))
    $startupShortcut = Join-Path ([Environment]::GetFolderPath('Startup')) 'Circlo.lnk'
    if ($startup -eq 'Yes') { New-Shortcut $startupShortcut $exe }
    elseif (Test-Path -LiteralPath $startupShortcut) { Remove-Item -LiteralPath $startupShortcut }

    Start-Process -FilePath $exe -WorkingDirectory $dest -WindowStyle Hidden
    Say "Circlo is installed.`n`n- Default shortcut: Home for Circle to Search`n- Hold the scroll wheel down on a file in Explorer and drag for file tools`n`nUninstall from Start menu > Circlo > Uninstall Circlo."
}
catch {
    Say ("Circlo could not be installed:`n" + $_.Exception.Message) 'Error'
    exit 1
}
finally {
    if ((Test-Path -LiteralPath $previous) -and -not (Test-Path -LiteralPath $dest)) {
        Write-Warning "Previous installation preserved at $previous"
    }
    elseif ((Resolve-Path -LiteralPath $stage -ErrorAction SilentlyContinue).Path -eq $stage) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}

