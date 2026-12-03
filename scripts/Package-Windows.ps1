[CmdletBinding()]
param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '../artifacts')
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path (Join-Path $PSScriptRoot '../src/VoiceChange/VoiceChange.csproj')).Path
$version = ([xml][System.IO.File]::ReadAllText($project)).Project.PropertyGroup.Version
if ($version -cnotmatch '^\d+\.\d+\.\d+$') {
    throw 'VoiceChange.csproj must declare a version in MAJOR.MINOR.PATCH form.'
}

$destination = [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetFullPath($OutputDirectory)).FullName
$work = [System.IO.Directory]::CreateTempSubdirectory('voice-change-package-')
try {
    $publish = Join-Path $work.FullName 'VoiceChange'
    $restore = Join-Path $work.FullName 'packages'
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=None "-p:RestorePackagesPath=$restore" -o $publish | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Windows publish failed.' }

    $executable = Join-Path $publish 'VoiceChange.exe'
    if (!(Test-Path -LiteralPath $executable -PathType Leaf) -or
        !(Test-Path -LiteralPath (Join-Path $publish 'coreclr.dll') -PathType Leaf) -or
        !(Test-Path -LiteralPath (Join-Path $publish 'PresentationFramework.dll') -PathType Leaf)) {
        throw 'The publish folder does not contain the app and its bundled .NET Desktop Runtime.'
    }
    $fileVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($executable).FileVersion
    if ($fileVersion -ne "$version.0") { throw "Unexpected executable version: $fileVersion" }

    $dependencies = Get-Content -LiteralPath (Join-Path $publish 'VoiceChange.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $coreLicense = $null
    foreach ($pack in @('Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.WindowsDesktop.App.Runtime.win-x64')) {
        $entry = $dependencies.libraries.Keys | Where-Object { $_ -like "runtimepack.$pack/*" } | Select-Object -First 1
        if (!$entry) { throw "Could not identify the version of runtime pack $pack." }
        $runtimeVersion = ($entry -split '/', 2)[1]
        $packDirectory = Join-Path $restore $pack.ToLowerInvariant() $runtimeVersion
        $packFiles = Get-ChildItem -LiteralPath $packDirectory -File -Recurse
        $license = $packFiles | Where-Object { $_.Name -match '^licen[cs]e(?:\..+)?$' } | Select-Object -First 1
        $notices = $packFiles | Where-Object { $_.Name -match '^third[-_ ]?party[-_ ]?notices?(?:\..+)?$' } | Select-Object -First 1
        $noticesDirectory = [System.IO.Directory]::CreateDirectory((Join-Path $publish 'licenses' $pack)).FullName
        if ($pack -like 'Microsoft.NETCore.*') {
            if (!$license -or !$notices) { throw "Missing license or third-party notices for $pack." }
            $coreLicense = $license.FullName
        }
        if ($license) { Copy-Item -LiteralPath $license.FullName -Destination $noticesDirectory }
        if ($notices) { Copy-Item -LiteralPath $notices.FullName -Destination $noticesDirectory }

        # Windows Desktop runtime packs can omit notices that their upstream source distributions provide.
        if (!$license -or !$notices) {
            if ($runtimeVersion -cnotmatch '^\d+\.\d+\.\d+$') { throw "Unexpected runtime version: $runtimeVersion" }
            $tag = "v$runtimeVersion"
            Copy-Item -LiteralPath $coreLicense -Destination (Join-Path $noticesDirectory 'DOTNET-LIBRARY-LICENSE.txt')
            Invoke-WebRequest -Uri "https://raw.githubusercontent.com/dotnet/windowsdesktop/$tag/LICENSE" `
                -OutFile (Join-Path $noticesDirectory 'MIT-LICENSE.txt')
            foreach ($component in @('wpf', 'winforms')) {
                Invoke-WebRequest -Uri "https://raw.githubusercontent.com/dotnet/$component/$tag/THIRD-PARTY-NOTICES.TXT" `
                    -OutFile (Join-Path $noticesDirectory "$component-THIRD-PARTY-NOTICES.txt")
            }
        }
    }

    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../README.md') -Destination (Join-Path $publish 'README.md')
    $zipName = "VoiceChange-v$version-windows-x64.zip"
    $temporaryZip = Join-Path $work.FullName $zipName
    [System.IO.Compression.ZipFile]::CreateFromDirectory($publish, $temporaryZip,
        [System.IO.Compression.CompressionLevel]::Optimal, $true)

    $hash = (Get-FileHash -LiteralPath $temporaryZip -Algorithm SHA256).Hash.ToLowerInvariant()
    $zipPath = Join-Path $destination $zipName
    Copy-Item -LiteralPath $temporaryZip -Destination $zipPath -Force
    Set-Content -LiteralPath "$zipPath.sha256" -Value "$hash  $zipName" -Encoding ascii
    [pscustomobject]@{ Version = $version; ZipPath = $zipPath; ChecksumPath = "$zipPath.sha256" }
}
finally {
    # Only remove the temporary directory that this process created.
    $tempRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
    if ($work.Parent.FullName.TrimEnd('\', '/') -eq $tempRoot.TrimEnd('\', '/') -and
        $work.Name.StartsWith('voice-change-package-', [StringComparison]::Ordinal)) {
        Remove-Item -LiteralPath $work.FullName -Recurse -Force
    }
}
