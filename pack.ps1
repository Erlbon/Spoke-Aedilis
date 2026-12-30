# Packages Spoke-Aedilis into release\Spoke-Aedilis-<version>-win-x64.zip, which has .NET in it and runs with or without Roda, and
# Spoke-Aedilis-<version>-win-x64-net10.zip, for Roda, which gives its Spokes one .NET 10 to share; + SHA256SUMS.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
$name = "Spoke-Aedilis-$version-win-x64"
if (git status --porcelain) { throw 'There are changes that are not committed. A release must be what is in Git.' }
dotnet test Aedilis.slnx -c Release
if ($LASTEXITCODE -ne 0) { throw 'A test failed, so nothing is packed.' }

if (Test-Path release) { Remove-Item release -Recurse -Force }

foreach ($withDotNet in $true, $false) {
    $zip = if ($withDotNet) { $name } else { "$name-net10" }
    $dir = Join-Path $PSScriptRoot "release\$zip"

    dotnet publish src\Aedilis\Aedilis.csproj -c Release -r win-x64 --self-contained $withDotNet.ToString().ToLowerInvariant() -o $dir -p:DebugType=none
    if ($LASTEXITCODE -ne 0) { throw "Publishing Aedilis failed." }

    Copy-Item LICENSE, THIRD-PARTY-NOTICES.md, README.md, part.json $dir -Force
    if ($withDotNet) {   # .NET's own licence and notices, from the package that this publish took .NET from
        $dotNet = (Get-Content "$dir\aedilis.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App'
        $package = Join-Path ((dotnet nuget locals global-packages --list) -replace '^global-packages: ') "microsoft.netcore.app.runtime.win-x64\$($dotNet.version)"
        Copy-Item "$package\LICENSE.TXT" "$dir\DotNet-LICENSE.txt"
        Copy-Item "$package\THIRD-PARTY-NOTICES.TXT" "$dir\DotNet-THIRD-PARTY-NOTICES.txt"
    }
    foreach ($need in 'aedilis.exe', 'part.json', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'Fonts\Jost-OFL.txt') {
        if (-not (Test-Path (Join-Path $dir $need))) { throw "$need is missing from the release folder." }
    }

    Compress-Archive -Path "$dir\*" -DestinationPath "release\$zip.zip"
    Remove-Item $dir -Recurse -Force
}

$sums = Get-ChildItem release -File | ForEach-Object {
    "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)`n"
}
[IO.File]::WriteAllText("$PSScriptRoot\release\SHA256SUMS", -join $sums)
Get-ChildItem release
