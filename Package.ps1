$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet publish WiiPointer.csproj -c Release -r win-x64 --self-contained true -o artifacts/win-x64
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
    Copy-Item LICENSE, README.md, THIRD_PARTY_NOTICES.md -Destination artifacts/win-x64
    $assets = Get-Content obj/project.assets.json -Raw | ConvertFrom-Json
    $runtimeNotices = @('Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.WindowsDesktop.App.Runtime.win-x64')
    foreach ($package in $runtimeNotices) {
        $entry = $assets.project.frameworks.PSObject.Properties.Value.downloadDependencies |
            Where-Object { $_.name -eq $package } | Select-Object -First 1
        if (!$entry) { throw "Missing restored runtime $package" }
        $version = ($entry.version -split ',')[0].Trim('[', ' ')
        $copied = $false
        foreach ($root in $assets.packageFolders.PSObject.Properties.Name) {
            $packagePath = Join-Path $root "$($package.ToLowerInvariant())/$version"
            if (!(Test-Path -LiteralPath $packagePath)) { continue }
            $names = if ($package -like 'Microsoft.WindowsDesktop.*') { @('LICENSE') }
                else { @('LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT') }
            foreach ($name in $names) {
                $source = Join-Path $packagePath $name
                if (!(Test-Path -LiteralPath $source)) { throw "Missing $name for $package" }
                Copy-Item -LiteralPath $source -Destination "artifacts/win-x64/$package.$name"
            }
            $copied = $true
            break
        }
        if (!$copied) { throw "Could not locate notices for $package" }
    }
    Compress-Archive -Path artifacts/win-x64/* -DestinationPath artifacts/WiiPointer-win-x64.zip -Force
    Get-FileHash artifacts/WiiPointer-win-x64.zip -Algorithm SHA256
} finally {
    Pop-Location
}
