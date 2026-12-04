[CmdletBinding()]
param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '../artifacts'),
    [string] $ModelDirectory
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

    $bundle = Join-Path $work.FullName 'bundle'
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=None `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        "-p:RestorePackagesPath=$restore" -o $bundle | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Single-executable Windows publish failed.' }
    $bundleFiles = @(Get-ChildItem -LiteralPath $bundle -Force)
    if ($bundleFiles.Count -ne 1 -or $bundleFiles[0].Name -ne 'VoiceChange.exe' -or $bundleFiles[0].PSIsContainer -or
        [System.Diagnostics.FileVersionInfo]::GetVersionInfo($bundleFiles[0].FullName).FileVersion -ne "$version.0") {
        throw 'The bundled output must contain a single VoiceChange.exe at the requested version.'
    }

    $docs = [System.IO.Directory]::CreateDirectory((Join-Path $bundle 'Guide')).FullName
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
        $noticesDirectory = [System.IO.Directory]::CreateDirectory((Join-Path $docs 'licenses' $pack)).FullName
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

    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../README.md') -Destination (Join-Path $docs 'README.md')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../licenses/NAudio.txt') -Destination (Join-Path $docs 'licenses/NAudio.txt')
    if ($ModelDirectory) {
        $models = @(Get-ChildItem -LiteralPath $ModelDirectory -File | Where-Object { $_.Name -cmatch '^[a-z0-9-]+\.onnx$' })
        if ($models.Count -eq 0) { throw 'ModelDirectory must contain at least one character-named ONNX model.' }
        $modelOutput = [System.IO.Directory]::CreateDirectory((Join-Path $bundle 'Models')).FullName
        foreach ($model in $models) {
            Copy-Item -LiteralPath $model.FullName -Destination $modelOutput
        }
        $notices = Get-ChildItem -LiteralPath $ModelDirectory -File -Filter '*.txt'
        foreach ($notice in $notices) {
            Copy-Item -LiteralPath $notice.FullName -Destination $modelOutput
        }
    }
    $zipName = "VoiceChange-v$version-windows-x64.zip"
    $temporaryZip = Join-Path $work.FullName $zipName
    [System.IO.Compression.ZipFile]::CreateFromDirectory($bundle, $temporaryZip,
        [System.IO.Compression.CompressionLevel]::Optimal, $false)
    $archive = [System.IO.Compression.ZipFile]::OpenRead($temporaryZip)
    try {
        $rootFiles = @($archive.Entries | Where-Object { $_.Name -ne '' -and $_.FullName -notmatch '[/\\]' })
        if ($rootFiles.Count -ne 1 -or $rootFiles[0].Name -ne 'VoiceChange.exe') {
            throw 'VoiceChange.exe must be the only file beside the Guide folder.'
        }
    }
    finally { $archive.Dispose() }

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
