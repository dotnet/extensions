#requires -Version 7.4
<#
.SYNOPSIS
Restores every manifest package at its exact version, per TFM, from clean consumer-visible sources.
.DESCRIPTION
For each manifest row, the package nuspec/lib/ref TFMs determine a throwaway consumer project that
references the package at [version]. Restores use a generated NuGet.config (<clear /> plus only the
specified sources), a fresh global packages folder and HTTP cache, and no Directory.* imports.

Prepublication mode adds PackageDir as a local source mapped to exactly the manifest package IDs, so
candidate packages can only come from the staged artifacts and everything else (upstream packages
and previously published packages) must come from the feeds. The artifact SHA256 must match the
manifest. Published mode restores everything from the feeds only; PackageDir is read for metadata.

Restore errors, NU1603 (requested minimum not found), NU1605 (downgrade), NU1107 (conflict),
NU1608 (outside constraint) and NU1202 (incompatible) fail the package. NU1301 and other source
transport failures are 'source-unavailable' (unknown, exit 2), not missing packages. Template and
tool packages use PackageDownload. Each result records resolved direct dependency versions and the
source of every resolved package. Exit 0 = all resolved; 1 = a check failed; 2 = incomplete/unknown.
.EXAMPLE
.\Test-DependencyResolution.ps1 -ManifestPath C:\rel\manifest.tsv -PackageDir C:\rel\packages -ReportPath C:\rel\deps-pre.json
.EXAMPLE
.\Test-DependencyResolution.ps1 -ManifestPath C:\rel\manifest.tsv -PackageDir C:\rel\packages -Mode Published -ReportPath C:\rel\deps-published.json
#>
[CmdletBinding()]
param(
    [string]$ManifestPath,
    [string]$PackageDir,
    [ValidateSet('Prepublication', 'Published')][string]$Mode = 'Prepublication',
    [string[]]$Feed = @('https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json'),
    [string]$DefaultTargetFramework = 'net10.0',
    [string]$WorkDir,
    [switch]$KeepWorkDir,
    [string]$ReportPath,
    [ValidateRange(0, [int]::MaxValue)][int]$Max = 0
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$script:FailingWarningCodes = @('NU1107', 'NU1202', 'NU1603', 'NU1605', 'NU1608')
$script:SourceFailureCodes = @('NU1301', 'NU1302', 'NU1303')

function ConvertTo-ShortTfm {
    param([string]$Framework)
    if ([string]::IsNullOrWhiteSpace($Framework)) { return $null }
    $f = $Framework.Trim()
    if ($f -match '^(?i)(net\d+\.\d+(-[a-z]+[\d.]*)?|netstandard\d+\.\d+|netcoreapp\d+\.\d+|net\d{2,3})$') {
        return $f.ToLowerInvariant()
    }
    if ($f -match '^(?i)\.NETStandard,?(?:Version=v)?(\d+)\.(\d+)$') { return "netstandard$($Matches[1]).$($Matches[2])" }
    if ($f -match '^(?i)\.NETFramework,?(?:Version=v)?(\d+)\.(\d+)(?:\.(\d+))?$') {
        return "net$($Matches[1])$($Matches[2])$($Matches[3])"
    }
    if ($f -match '^(?i)\.NETCoreApp,?(?:Version=v)?(\d+)\.(\d+)$') {
        if ([int]$Matches[1] -ge 5) { return "net$($Matches[1]).$($Matches[2])" }
        return "netcoreapp$($Matches[1]).$($Matches[2])"
    }
    return $null
}

function Read-ReleaseManifest {
    param([Parameter(Mandatory)][string]$Path)
    $rows = foreach ($line in Get-Content -LiteralPath $Path) {
        if ([string]::IsNullOrWhiteSpace($line) -or $line.TrimStart().StartsWith('#')) { continue }
        $cols = $line -split "`t"
        if ($cols.Count -lt 3 -or -not $cols[0].Trim() -or -not $cols[1].Trim() -or -not $cols[2].Trim()) {
            throw "Manifest row needs id, version and filename: '$line'"
        }
        if ($cols.Count -ne 4 -or $cols[3].Trim() -notmatch '^[0-9a-f]{64}$') {
            throw "Manifest row for '$($cols[0])' needs a valid SHA256 hash."
        }
        [pscustomobject]@{
            Id = $cols[0].Trim(); Version = $cols[1].Trim(); FileName = $cols[2].Trim()
            Sha256 = $cols[3].Trim().ToUpperInvariant()
        }
    }
    if (-not $rows) { throw "Manifest '$Path' has no packages." }
    $duplicates = @($rows | Group-Object Id | Where-Object Count -gt 1)
    if ($duplicates) { throw "Manifest lists package IDs more than once: $($duplicates.Name -join ', ')" }
    , @($rows)
}

function Read-NupkgRestorePlan {
    param([Parameter(Mandatory)][string]$Path, [string]$DefaultTfm = 'net10.0')
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $nuspecEntry = @($zip.Entries | Where-Object { $_.FullName -notmatch '/' -and $_.Name -like '*.nuspec' })
        if ($nuspecEntry.Count -ne 1) { throw "Expected one root nuspec in $Path." }
        $reader = [IO.StreamReader]::new($nuspecEntry[0].Open())
        try { [xml]$nuspec = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $assetTfms = @($zip.Entries | ForEach-Object {
                if ($_.FullName -match '^(lib|ref)/([^/]+)/[^/]+$') { $Matches[2] }
            } | Sort-Object -Unique)
    }
    finally { $zip.Dispose() }

    $meta = $nuspec.package.metadata
    $types = @($meta.packageTypes.packageType | Where-Object { $_ } | ForEach-Object { $_.name })
    $groups = [Collections.Generic.List[object]]::new()
    $unknown = [Collections.Generic.List[string]]::new()
    foreach ($group in @($meta.dependencies.group | Where-Object { $_ })) {
        $tfm = ConvertTo-ShortTfm $group.targetFramework
        if (-not $tfm) { $unknown.Add([string]$group.targetFramework); continue }
        $deps = @($group.dependency | Where-Object { $_ } | ForEach-Object { [pscustomobject]@{ Id = $_.id; Range = $_.version } })
        $groups.Add([pscustomobject]@{ Tfm = $tfm; Dependencies = $deps })
    }
    $flat = @($meta.dependencies.dependency | Where-Object { $_ } | ForEach-Object { [pscustomobject]@{ Id = $_.id; Range = $_.version } })
    foreach ($folder in $assetTfms) {
        if (-not (ConvertTo-ShortTfm $folder)) { $unknown.Add($folder) }
    }
    $kind = if ($types | Where-Object { $_ -in @('Template', 'DotnetTool', 'DotnetCliTool') }) { 'PackageDownload' } else { 'PackageReference' }
    if ($kind -eq 'PackageDownload') {
        if (-not $groups.Count -and $flat) {
            $groups.Add([pscustomobject]@{ Tfm = $DefaultTfm; Dependencies = $flat })
        }
        $tfms = @($groups.Tfm | Sort-Object -Unique)
        if (-not $tfms) { $tfms = @($DefaultTfm) }
    }
    else {
        $tfms = @(@($groups.Tfm) + @($assetTfms | ForEach-Object { ConvertTo-ShortTfm $_ }) |
            Where-Object { $_ } | Sort-Object -Unique)
        if (-not $tfms) { $tfms = @($DefaultTfm) }
        if (-not $groups.Count -and $flat) {
            foreach ($tfm in $tfms) { $groups.Add([pscustomobject]@{ Tfm = $tfm; Dependencies = $flat }) }
        }
    }
    [pscustomobject]@{
        Id = $meta.id; Version = $meta.version; PackageTypes = $types; Kind = $kind; Tfms = $tfms
        DependencyGroups = $groups.ToArray(); UnknownFrameworks = $unknown.ToArray()
    }
}

function New-RestoreNuGetConfig {
    param(
        [Parameter(Mandatory)][string]$Path, [string]$LocalSource, [string[]]$LocalIds,
        [string[]]$Feeds, [Parameter(Mandatory)][string]$GlobalPackagesFolder
    )
    $esc = { param($s) [Security.SecurityElement]::Escape($s) }
    $sources = [Text.StringBuilder]::new()
    $mapping = [Text.StringBuilder]::new()
    if ($LocalSource) {
        [void]$sources.AppendLine("    <add key=`"candidate`" value=`"$(& $esc $LocalSource)`" />")
        [void]$mapping.AppendLine('    <packageSource key="candidate">')
        foreach ($id in $LocalIds) { [void]$mapping.AppendLine("      <package pattern=`"$(& $esc $id)`" />") }
        [void]$mapping.AppendLine('    </packageSource>')
    }
    for ($i = 0; $i -lt @($Feeds).Count; $i++) {
        [void]$sources.AppendLine("    <add key=`"feed$i`" value=`"$(& $esc $Feeds[$i])`" />")
        [void]$mapping.AppendLine("    <packageSource key=`"feed$i`">`n      <package pattern=`"*`" />")
        # Manifest IDs also map to the feeds so older dependency floors (for example a package that
        # moved into this repo) still resolve; the exact candidate versions are verified to be local.
        foreach ($id in $LocalIds) { [void]$mapping.AppendLine("      <package pattern=`"$(& $esc $id)`" />") }
        [void]$mapping.AppendLine('    </packageSource>')
    }
    @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="globalPackagesFolder" value="$(& $esc $GlobalPackagesFolder)" />
  </config>
  <packageSources>
    <clear />
$($sources.ToString().TrimEnd())
  </packageSources>
  <packageSourceMapping>
    <clear />
$($mapping.ToString().TrimEnd())
  </packageSourceMapping>
  <fallbackPackageFolders>
    <clear />
  </fallbackPackageFolders>
  <disabledPackageSources>
    <clear />
  </disabledPackageSources>
</configuration>
"@ | Set-Content -LiteralPath $Path -Encoding utf8
}

function Get-RangeMinimum {
    param([string]$Range)
    if ($Range -match '^\s*[\[(]\s*([^,\])]*)') { return $Matches[1].Trim() }
    return $Range.Trim()
}

function Invoke-PackageRestore {
    param(
        [Parameter(Mandatory)]$Plan, [Parameter(Mandatory)][string]$ProjectRoot,
        [Parameter(Mandatory)][string]$ConfigPath, [Parameter(Mandatory)][string]$GlobalPackagesFolder,
        [string]$LocalSource, [hashtable]$ManifestVersions = @{}
    )
    $dir = Join-Path $ProjectRoot ($Plan.Id + '.' + $Plan.Version)
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $project = Join-Path $dir 'consumer.csproj'
    $escape = { param([string]$Value) [Security.SecurityElement]::Escape($Value) }
    $items = [Text.StringBuilder]::new()
    if ($Plan.Kind -eq 'PackageDownload') {
        [void]$items.AppendLine('  <ItemGroup>')
        $id = & $escape $Plan.Id
        $version = & $escape $Plan.Version
        [void]$items.AppendLine("    <PackageDownload Include=`"$id`" Version=`"[$version]`" />")
        [void]$items.AppendLine('  </ItemGroup>')
        foreach ($group in $Plan.DependencyGroups) {
            $tfm = & $escape $group.Tfm
            $condition = "'`$(TargetFramework)' == '$tfm'"
            [void]$items.AppendLine("  <ItemGroup Condition=`"$condition`">")
            foreach ($dependency in $group.Dependencies) {
                $dependencyId = & $escape $dependency.Id
                $dependencyRange = & $escape $dependency.Range
                [void]$items.AppendLine("    <PackageReference Include=`"$dependencyId`" Version=`"$dependencyRange`" />")
            }
            [void]$items.AppendLine('  </ItemGroup>')
        }
    }
    else {
        [void]$items.AppendLine('  <ItemGroup>')
        $id = & $escape $Plan.Id
        $version = & $escape $Plan.Version
        [void]$items.AppendLine("    <PackageReference Include=`"$id`" Version=`"[$version]`" />")
        [void]$items.AppendLine('  </ItemGroup>')
    }
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>$($Plan.Tfms -join ';')</TargetFrameworks>
    <NuGetAudit>false</NuGetAudit>
    <CheckEolTargetFramework>false</CheckEolTargetFramework>
    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
  </PropertyGroup>
$($items.ToString().TrimEnd())
</Project>
"@ | Set-Content -LiteralPath $project -Encoding utf8

    $output = & dotnet restore $project --configfile $ConfigPath --disable-build-servers -nologo `
        -p:ImportDirectoryBuildProps=false -p:ImportDirectoryBuildTargets=false `
        -p:ImportDirectoryPackagesProps=false 2>&1 | Out-String
    $exitCode = $LASTEXITCODE

    $row = [ordered]@{
        Package = $Plan.Id; Version = $Plan.Version; Kind = $Plan.Kind; Tfms = $Plan.Tfms
        Result = 'resolved'; Detail = ''; RestoreExitCode = $exitCode; Failures = @(); Warnings = @()
        CandidateSource = ''; ResolvedDependencies = @(); ResolvedPackages = @(); RestoreOutput = ''
    }
    $assetsPath = Join-Path $dir 'obj\project.assets.json'
    if (-not (Test-Path -LiteralPath $assetsPath)) {
        $row.Result = if ($output -match 'NU130[123]') { 'source-unavailable' } else { 'restore-failed' }
        $row.Detail = 'No project.assets.json; see RestoreOutput.'
        $row.RestoreOutput = $output
        return [pscustomobject]$row
    }
    $assets = Get-Content -LiteralPath $assetsPath -Raw | ConvertFrom-Json -AsHashtable
    $logs = @($assets['logs'] | Where-Object { $_ })
    $sourceFailures = @($logs | Where-Object { $_['code'] -in $script:SourceFailureCodes })
    $failures = @($logs | Where-Object {
            $_['code'] -notin $script:SourceFailureCodes -and
            ($_['level'] -eq 'Error' -or $_['code'] -in $script:FailingWarningCodes)
        })
    $row.Failures = @($failures | ForEach-Object { "$($_['code']): $($_['message'])" })
    $row.Warnings = @($logs | Where-Object { $_ -notin $failures -and $_ -notin $sourceFailures } |
        ForEach-Object { "$($_['code']): $($_['message'])" })

    $libraries = @{}
    foreach ($key in @($assets['libraries'].Keys)) {
        $lib = $assets['libraries'][$key]
        if ($lib['type'] -ne 'package') { continue }
        $id, $version = $key -split '/', 2
        $metadata = Join-Path $GlobalPackagesFolder "$($id.ToLowerInvariant())\$($version.ToLowerInvariant())\.nupkg.metadata"
        $source = if (Test-Path -LiteralPath $metadata) { (Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json).source } else { '' }
        $libraries[$key] = [pscustomobject]@{ Id = $id; Version = $version; Source = $source }
    }
    if ($Plan.Kind -eq 'PackageDownload') {
        # PackageDownload items are not in the assets libraries; read them from the packages folder.
        $metadata = Join-Path $GlobalPackagesFolder "$($Plan.Id.ToLowerInvariant())\$($Plan.Version.ToLowerInvariant())\.nupkg.metadata"
        if (Test-Path -LiteralPath $metadata) {
            $source = (Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json).source
            $libraries["$($Plan.Id)/$($Plan.Version)"] = [pscustomobject]@{ Id = $Plan.Id; Version = $Plan.Version; Source = $source }
        }
    }
    $row.ResolvedPackages = @($libraries.Values | Sort-Object Id, Version, Source)

    $dependencies = [Collections.Generic.List[object]]::new()
    $targets = @{}
    foreach ($key in @($assets['targets'].Keys)) { $targets[(ConvertTo-ShortTfm ($key -split '/')[0])] = $assets['targets'][$key] }
    foreach ($tfm in $Plan.Tfms) {
        $target = $targets[$tfm]
        if (-not $target) {
            $row.Failures += "No restore graph was produced for $tfm."
            continue
        }
        if ($Plan.Kind -eq 'PackageReference' -and -not $target.ContainsKey("$($Plan.Id)/$($Plan.Version)")) {
            $row.Failures += "Package $($Plan.Id) $($Plan.Version) is not in the $tfm restore graph."
            continue
        }
        $group = $Plan.DependencyGroups | Where-Object Tfm -eq $tfm | Select-Object -First 1
        foreach ($dep in @($group.Dependencies | Where-Object { $_ })) {
            $resolvedKey = @($target.Keys | Where-Object { ($_ -split '/', 2)[0] -eq $dep.Id }) | Select-Object -First 1
            $resolved = if ($resolvedKey) { ($resolvedKey -split '/', 2)[1] } else { '' }
            $minimum = Get-RangeMinimum $dep.Range
            $resolvedLibrary = if ($resolvedKey) { $libraries[$resolvedKey] } else { $null }
            $dependencies.Add([pscustomobject]@{
                    Tfm = $tfm; Id = $dep.Id; Range = $dep.Range; Resolved = $resolved
                    Source = if ($resolvedLibrary) { $resolvedLibrary.Source } else { '' }
                    MatchesMinimum = ($resolved -and $resolved -eq $minimum)
                })
            if (-not $resolved) { $row.Failures += "$tfm dependency $($dep.Id) $($dep.Range) did not resolve." }
        }
    }
    $row.ResolvedDependencies = $dependencies.ToArray()

    $candidate = $libraries["$($Plan.Id)/$($Plan.Version)"]
    $row.CandidateSource = if ($candidate) { $candidate.Source } else { '' }
    if (-not $candidate -or $candidate.Version -ne $Plan.Version) {
        $row.Failures += "Candidate $($Plan.Id) $($Plan.Version) was not restored at its exact version."
    }
    $localPath = if ($LocalSource) { [IO.Path]::GetFullPath($LocalSource).TrimEnd('\') } else { '' }
    foreach ($lib in $libraries.Values) {
        $fromLocal = $localPath -and $lib.Source -and ([IO.Path]::GetFullPath($lib.Source).TrimEnd('\') -eq $localPath)
        $candidateVersion = $ManifestVersions[$lib.Id]
        if ($LocalSource -and $candidateVersion -eq $lib.Version -and -not $fromLocal) {
            $row.Failures += "Candidate $($lib.Id) $($lib.Version) resolved from '$($lib.Source)', not the staged artifacts (already published?)."
        }
        if ($fromLocal -and $candidateVersion -ne $lib.Version) {
            $row.Failures += "Non-candidate package $($lib.Id) $($lib.Version) resolved from the staged artifacts."
        }
    }

    if ($sourceFailures) {
        $row.Result = 'source-unavailable'
        $row.Detail = (@($sourceFailures | ForEach-Object { "$($_['code']): $($_['message'])" }) -join ' | ')
    }
    elseif ($row.Failures -or $exitCode -ne 0) {
        $row.Result = 'unresolved'
        $row.Detail = if ($row.Failures) { $row.Failures -join ' | ' } else { "dotnet restore exit $exitCode; see RestoreOutput." }
    }
    if ($row.Result -ne 'resolved') { $row.RestoreOutput = $output }
    [pscustomobject]$row
}

function Invoke-DependencyResolutionCheck {
    param(
        [Parameter(Mandatory)][string]$Manifest, [Parameter(Mandatory)][string]$Packages,
        [ValidateSet('Prepublication', 'Published')][string]$CheckMode = 'Prepublication',
        [string[]]$Sources = @(), [string]$DefaultTfm = 'net10.0', [Parameter(Mandatory)][string]$Root,
        [int]$Limit = 0
    )
    if ($CheckMode -eq 'Published' -and -not $Sources) { throw 'Published mode requires at least one feed.' }
    $entries = Read-ReleaseManifest -Path $Manifest
    if ($Limit -gt 0) { $entries = @($entries | Select-Object -First $Limit) }
    $allEntries = Read-ReleaseManifest -Path $Manifest
    $allIds = @($allEntries.Id)
    $versions = @{}
    foreach ($e in $allEntries) { $versions[$e.Id] = $e.Version }
    $packagesRoot = [IO.Path]::GetFullPath($Packages)

    $global = Join-Path $Root 'packages'
    $projects = Join-Path $Root 'projects'
    $config = Join-Path $Root 'NuGet.config'
    New-Item -ItemType Directory -Path $global, $projects -Force | Out-Null
    if (Get-ChildItem -LiteralPath $global -Force) { throw "Global packages folder '$global' is not empty." }
    $local = if ($CheckMode -eq 'Prepublication') { $packagesRoot } else { $null }
    New-RestoreNuGetConfig -Path $config -LocalSource $local -LocalIds $allIds -Feeds $Sources -GlobalPackagesFolder $global

    $saved = @{}
    $environment = @{
        NUGET_PACKAGES = $global; NUGET_HTTP_CACHE_PATH = (Join-Path $Root 'http-cache')
        NUGET_PLUGINS_CACHE_PATH = (Join-Path $Root 'plugins-cache'); DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        DOTNET_NOLOGO = '1'; DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    }
    foreach ($name in $environment.Keys) {
        $saved[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $environment[$name])
    }
    Push-Location $Root
    try {
        foreach ($entry in $entries) {
            $file = Join-Path $packagesRoot $entry.FileName
            $base = [ordered]@{
                Package = $entry.Id; Version = $entry.Version; Kind = ''; Tfms = @(); Result = ''; Detail = ''
                RestoreExitCode = $null; Failures = @(); Warnings = @(); CandidateSource = ''
                ResolvedDependencies = @(); ResolvedPackages = @(); RestoreOutput = ''
            }
            if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
                $base.Result = 'artifact-mismatch'; $base.Detail = "Missing artifact $file."
                [pscustomobject]$base; continue
            }
            if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $entry.Sha256) {
                $base.Result = 'artifact-mismatch'; $base.Detail = "SHA256 of $($entry.FileName) does not match the manifest."
                [pscustomobject]$base; continue
            }
            $plan = Read-NupkgRestorePlan -Path $file -DefaultTfm $DefaultTfm
            if ($plan.Id -ne $entry.Id -or $plan.Version -ne $entry.Version) {
                $base.Result = 'artifact-mismatch'; $base.Detail = "Nuspec identity $($plan.Id) $($plan.Version) does not match the manifest."
                [pscustomobject]$base; continue
            }
            if ($plan.UnknownFrameworks) {
                $base.Kind = $plan.Kind; $base.Tfms = $plan.Tfms; $base.Result = 'unsupported-framework'
                $base.Detail = "Cannot map frameworks: $($plan.UnknownFrameworks -join ', ')"
                [pscustomobject]$base; continue
            }
            Invoke-PackageRestore -Plan $plan -ProjectRoot $projects -ConfigPath $config -GlobalPackagesFolder $global `
                -LocalSource $local -ManifestVersions $versions
        }
    }
    finally {
        Pop-Location
        foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    $report = [ordered]@{
        Mode = $Mode; ManifestPath = $ManifestPath; ManifestSha256 = ''; PackageDir = $PackageDir
        Feeds = @($Feed); LocalSourceMappedToManifestIds = ($Mode -eq 'Prepublication')
        CleanGlobalPackagesFolder = $true; Sdk = ''; StartedUtc = [DateTime]::UtcNow.ToString('o'); CompletedUtc = ''
        Partial = ($Max -gt 0); Results = @(); UpstreamPackages = @(); Errors = @(); Succeeded = $false
    }
    $exitCode = 2
    $rows = [Collections.Generic.List[object]]::new()
    $ownsWorkDir = -not $WorkDir
    $root = if ($WorkDir) { $WorkDir } else { Join-Path ([IO.Path]::GetTempPath()) ('release-deps-' + [guid]::NewGuid().ToString('N')) }
    try {
        if (-not $ManifestPath -or -not $PackageDir) { throw 'ManifestPath and PackageDir are required.' }
        $report.ManifestSha256 = (Get-FileHash -LiteralPath $ManifestPath -Algorithm SHA256).Hash
        New-Item -ItemType Directory -Path $root -Force | Out-Null
        $root = (Resolve-Path -LiteralPath $root).Path
        Push-Location $root
        try { $report.Sdk = (& dotnet --version | Out-String).Trim() } finally { Pop-Location }
        Invoke-DependencyResolutionCheck -Manifest $ManifestPath -Packages $PackageDir -CheckMode $Mode -Sources $Feed `
            -DefaultTfm $DefaultTargetFramework -Root $root -Limit $Max | ForEach-Object { $rows.Add($_) }
        $manifestPackages = @((Read-ReleaseManifest -Path $ManifestPath) | ForEach-Object { "$($_.Id)/$($_.Version)" })
        $report.UpstreamPackages = @($rows | ForEach-Object { $_.ResolvedPackages } |
            Where-Object { $_ -and "$($_.Id)/$($_.Version)" -notin $manifestPackages } |
            Sort-Object Id, Version, Source -Unique)
        $unknown = @($rows | Where-Object Result -eq 'source-unavailable')
        $failures = @($rows | Where-Object { $_.Result -notin @('resolved', 'source-unavailable') })
        $report.Succeeded = ($failures.Count -eq 0 -and $unknown.Count -eq 0 -and -not $report.Partial)
        $exitCode = if ($failures.Count) { 1 } elseif ($unknown.Count -or $report.Partial) { 2 } else { 0 }
    }
    catch {
        $report.Errors = @($_.Exception.Message)
        [Console]::Error.WriteLine("Dependency resolution check could not complete: $($_.Exception.Message)")
    }
    finally {
        $report.CompletedUtc = [DateTime]::UtcNow.ToString('o')
        $report.Results = $rows.ToArray()
        if ($ReportPath) {
            $report | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $ReportPath -Encoding utf8
            $report.Results | Select-Object Package, Version, Kind, @{ n = 'Tfms'; e = { $_.Tfms -join ';' } }, Result, Detail |
                Format-Table -AutoSize -Wrap | Out-Host
        }
        else {
            $report | ConvertTo-Json -Depth 12 | Write-Output
        }
        if ($report.Partial) { [Console]::Error.WriteLine('Partial check (-Max): not release sign-off evidence.') }
        if ($ownsWorkDir -and -not $KeepWorkDir -and (Test-Path -LiteralPath $root)) {
            Remove-Item -LiteralPath $root -Recurse -Force
        }
    }
    exit $exitCode
}
