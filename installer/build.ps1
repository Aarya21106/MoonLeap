# Publishes both MoonLeap programs into one package folder and builds the installer from it. The release workflow and CI both run this,
# so a change that breaks packaging fails on a pull request and not when a tag is pushed.
#
#   pwsh installer/build.ps1 -Version 0.1.0
#
# Output: artifacts/package (the files the installer and the portable zip carry) and artifacts/MoonLeap-<version>-setup.exe.
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Artifacts = (Join-Path $PSScriptRoot '..' 'artifacts')
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$Artifacts = [IO.Path]::GetFullPath($Artifacts)
$package = Join-Path $Artifacts 'package'
if (Test-Path $package) { Remove-Item $package -Recurse -Force }

# The tray host: Native AOT, and a Windows (GUI) program so it opens no console window (MoonLeapGuiHost, see MoonLeap.TrayHost.csproj).
dotnet publish (Join-Path $root 'src/MoonLeap.TrayHost/MoonLeap.TrayHost.csproj') -c Release -r win-x64 "-p:Version=$Version" -p:MoonLeapGuiHost=true -o $package
if ($LASTEXITCODE -ne 0) { throw 'Publishing the tray host failed.' }

# The settings app: self-contained, so it runs without the .NET Desktop Runtime installed. Same folder: the host looks for it beside itself.
dotnet publish (Join-Path $root 'src/MoonLeap.Settings/MoonLeap.Settings.csproj') -c Release -r win-x64 --self-contained true "-p:Version=$Version" -o $package
if ($LASTEXITCODE -ne 0) { throw 'Publishing the settings app failed.' }

foreach ($path in 'MoonLeap.TrayHost.exe', 'MoonLeap.Settings.exe') {
    if (-not (Test-Path (Join-Path $package $path))) { throw "Missing from the package: $path" }
}
Copy-Item (Join-Path $root 'README.md'), (Join-Path $root 'docs/models.md'), (Join-Path $PSScriptRoot 'EULA.txt') -Destination $package
Write-Host ('MoonLeap.TrayHost.exe: {0:N1} MB; package: {1:N1} MB' -f ((Get-Item (Join-Path $package 'MoonLeap.TrayHost.exe')).Length / 1MB),
    ((Get-ChildItem $package -Recurse -File | Measure-Object Length -Sum).Sum / 1MB))

# Inno Setup 6 is on the GitHub Windows runner images; install it only where it is missing (a fresh runner image or a developer PC).
function Find-Iscc {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    $found = Get-ChildItem ${env:ProgramFiles(x86)}, $env:ProgramFiles -Filter ISCC.exe -Recurse -Depth 1 -ErrorAction SilentlyContinue |
        Where-Object { $_.DirectoryName -like '*Inno Setup*' } | Select-Object -First 1
    if ($found) { return $found.FullName }
    return $null
}
$iscc = Find-Iscc
if (-not $iscc) {
    Write-Host 'Inno Setup not found; installing it with Chocolatey.'
    choco install innosetup -y --no-progress
    if ($LASTEXITCODE -ne 0) { throw 'Installing Inno Setup failed.' }
    $iscc = Find-Iscc
    if (-not $iscc) { throw 'Inno Setup was installed but ISCC.exe was not found.' }
}
# The script needs Inno Setup 6.3 or later (x64compatible).
Write-Host "Inno Setup: $iscc ($((Get-Item $iscc).VersionInfo.ProductVersion))"
& $iscc /Qp "/DAppVersion=$Version" "/DSourceDir=$package" "/DOutputDir=$Artifacts" (Join-Path $PSScriptRoot 'MoonLeap.iss')
if ($LASTEXITCODE -ne 0) { throw 'Building the installer failed.' }
$setup = Join-Path $Artifacts "MoonLeap-$Version-setup.exe"
if (-not (Test-Path $setup)) { throw "The installer was not written: $setup" }
Write-Host ('{0}: {1:N1} MB' -f (Split-Path $setup -Leaf), ((Get-Item $setup).Length / 1MB))
