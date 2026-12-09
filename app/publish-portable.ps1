# Rebuilds everything in ..\installers:
#   Circlo-Portable\          the unpacked build (desktop + Startup shortcuts on this PC run it)
#   Circlo-Setup.exe          one-file installer for friends (xz-compressed, no admin needed, Circlo icon)
#   Circlo-Portable.zip       current portable download
# Run:  powershell -ExecutionPolicy Bypass -File <this folder>\publish-portable.ps1
# Note: a self-contained *folder* build is required; single-file builds can't load Tesseract's native DLLs.

param([switch]$NoLaunch)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$installers = (Resolve-Path -LiteralPath (Join-Path $root 'installers')).Path
$out = Join-Path $installers 'Circlo-Portable'
$stage = Join-Path $installers ('.circlo-publish-' + [guid]::NewGuid())
$portable = Join-Path $stage 'Circlo-Portable'
$previous = Join-Path $stage 'previous'
$zipName = 'Circlo-Portable.zip'
$setup = Join-Path $installers 'Circlo-Setup.exe'

New-Item -ItemType Directory -Path $stage | Out-Null
try {
    dotnet publish "$PSScriptRoot\Circlo\Circlo.csproj" -c Release -r win-x64 --self-contained true -p:DebugType=none -o $portable
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)" }

    Get-ChildItem -LiteralPath $portable -Filter '*.xml' -File | Remove-Item
    $x86 = Join-Path $portable 'x86'
    if ((Resolve-Path -LiteralPath $x86 -ErrorAction SilentlyContinue).Path -eq $x86) {
        Remove-Item -LiteralPath $x86 -Recurse -Force
    }
    Copy-Item -LiteralPath "$PSScriptRoot\installer\README.txt" -Destination $portable

    # Dependencies may load only when opening a window or running a feature.
    $deps = Get-Content -Raw -LiteralPath (Join-Path $portable 'Circlo.deps.json') | ConvertFrom-Json
    $target = $deps.targets.PSObject.Properties[$deps.runtimeTarget.name].Value
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE'), (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Destination $portable
    $licenseDir = Join-Path $portable 'licenses'
    Copy-Item -LiteralPath (Join-Path $root 'licenses') -Destination $licenseDir -Recurse
    $assets = Get-Content -Raw -LiteralPath "$PSScriptRoot\Circlo\obj\project.assets.json" | ConvertFrom-Json
    foreach ($runtime in $deps.libraries.PSObject.Properties.Name -match '^runtimepack\.Microsoft\.(NETCore|WindowsDesktop)\.App\.Runtime\.') {
        $package, $version = $runtime.Substring('runtimepack.'.Length).Split('/')
        $packageDir = $assets.packageFolders.PSObject.Properties.Name |
            ForEach-Object { Join-Path $_ ($package.ToLowerInvariant() + '\' + $version) } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
        if (-not $packageDir) { throw "Could not locate license files for $package $version." }
        $notices = @(Get-ChildItem -LiteralPath $packageDir -File | Where-Object Name -match '^(LICENSE|THIRD-PARTY-NOTICES)(\.|$)')
        if (-not $notices) { throw "No license files found for $package $version." }
        $componentLicenses = New-Item -ItemType Directory -Path (Join-Path $licenseDir $package)
        $notices | Copy-Item -Destination $componentLicenses.FullName
    }
    $required = @('Circlo.exe', 'Circlo.runtimeconfig.json', 'x64\leptonica-1.82.0.dll',
        'x64\tesseract50.dll', 'tessdata\ara.traineddata')
    foreach ($library in $target.PSObject.Properties) {
        foreach ($group in @($library.Value.runtime, $library.Value.native)) {
            if ($null -eq $group) { continue }
            foreach ($asset in $group.PSObject.Properties.Name) { $required += Split-Path $asset -Leaf }
        }
    }
    $missing = $required | Where-Object { -not (Test-Path -LiteralPath (Join-Path $portable $_) -PathType Leaf) }
    if ($missing) { throw "Portable build is missing: $($missing -join ', ')" }

    $stagedZip = Join-Path $stage $zipName
    Compress-Archive -Path "$portable\*" -DestinationPath $stagedZip
    $payload = Join-Path $stage 'circlo.tar.xz'
    & "$env:SystemRoot\System32\tar.exe" -cJf $payload --options xz:compression-level=9 -C $portable .
    if ($LASTEXITCODE -ne 0) { throw "Could not archive the portable build (tar exit $LASTEXITCODE)" }

    # The .NET Framework stub embeds the xz archive and install script.
    $stagedSetup = Join-Path $stage 'Circlo-Setup.exe'
    $csc = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    & $csc /nologo /target:winexe /optimize "/win32icon:$PSScriptRoot\Circlo\Assets\circlo.ico" "/resource:$PSScriptRoot\installer\install.ps1,install.ps1" "/resource:$payload,circlo.tar.xz" "/out:$stagedSetup" "$PSScriptRoot\installer\Setup.cs"
    if ($LASTEXITCODE -ne 0) { throw "Could not build the installer (compiler exit $LASTEXITCODE)" }

    $exe = Join-Path $out 'Circlo.exe'
    foreach ($running in @(Get-Process Circlo -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })) {
        Stop-Process -InputObject $running -Force
        if (-not $running.WaitForExit(10000)) { throw "Circlo is still using the portable folder." }
    }
    if (Test-Path -LiteralPath $out) { [IO.Directory]::Move($out, $previous) }
    try {
        [IO.Directory]::Move($portable, $out)
    }
    catch {
        if (Test-Path -LiteralPath $previous) { [IO.Directory]::Move($previous, $out) }
        throw
    }

    $zip = Join-Path $installers $zipName
    Move-Item -LiteralPath $stagedZip -Destination $zip -Force
    Move-Item -LiteralPath $stagedSetup -Destination $setup -Force
}
finally {
    if ((Test-Path -LiteralPath $previous) -and -not (Test-Path -LiteralPath $out)) {
        Write-Warning "The previous portable build is still at $previous"
    }
    elseif ((Resolve-Path -LiteralPath $stage).Path -eq $stage) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}

Write-Host ("Built {0} ({1:N1} MB) and {2} ({3:N1} MB)" -f $setup, ((Get-Item $setup).Length / 1MB), $zip, ((Get-Item $zip).Length / 1MB))
if (-not $NoLaunch) { Start-Process -FilePath $exe -WorkingDirectory $out -WindowStyle Hidden }
