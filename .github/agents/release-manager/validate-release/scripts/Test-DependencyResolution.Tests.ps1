#requires -Version 7.4
#requires -Modules @{ ModuleName = 'Pester'; ModuleVersion = '5.0.0' }
# Run with Pester 5: Invoke-Pester .\.github\agents\release-manager\validate-release\scripts\Test-DependencyResolution.Tests.ps1
# Restores are offline: local folders stand in for the staged artifacts and the upstream feed.

Describe 'Release dependency resolution' {
    BeforeAll {
        . (Join-Path $PSScriptRoot 'Test-DependencyResolution.ps1')
        Add-Type -AssemblyName System.IO.Compression

        function New-TestNupkg {
            param([string]$Dir, [string]$Id, [string]$Version, [string]$Tfm = 'net10.0',
                [object[]]$Dependencies = @(), [string]$PackageType,
                [object[]]$DependencyGroups = @(), [string[]]$AssetTfms = @(),
                [object[]]$FlatDependencies = @())
            New-Item -ItemType Directory -Path $Dir -Force | Out-Null
            $deps = ($Dependencies | ForEach-Object { "<dependency id=`"$($_.Id)`" version=`"$($_.Range)`" />" }) -join ''
            $types = if ($PackageType) { "<packageTypes><packageType name=`"$PackageType`" /></packageTypes>" } else { '' }
            $groups = if ($DependencyGroups) {
                ($DependencyGroups | ForEach-Object {
                        $groupDeps = ($_.Dependencies | ForEach-Object { "<dependency id=`"$($_.Id)`" version=`"$($_.Range)`" />" }) -join ''
                        "<group targetFramework=`"$($_.Tfm)`">$groupDeps</group>"
                    }) -join ''
            }
            elseif ($FlatDependencies) {
                ($FlatDependencies | ForEach-Object { "<dependency id=`"$($_.Id)`" version=`"$($_.Range)`" />" }) -join ''
            }
            else { "<group targetFramework=`"$Tfm`">$deps</group>" }
            $nuspec = "<?xml version=`"1.0`"?><package xmlns=`"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd`"><metadata>" +
                "<id>$Id</id><version>$Version</version><authors>t</authors><description>t</description>$types" +
                "<dependencies>$groups</dependencies></metadata></package>"
            $path = Join-Path $Dir "$Id.$Version.nupkg"
            $zip = [IO.Compression.ZipFile]::Open($path, 'Create')
            try {
                $assetFrameworks = if ($AssetTfms) { $AssetTfms } else { @($Tfm) }
                $entries = [Collections.Generic.List[object]]::new()
                $entries.Add([string[]]@("$Id.nuspec", $nuspec))
                foreach ($assetTfm in $assetFrameworks) { $entries.Add([string[]]@("lib/$assetTfm/_._", '')) }
                foreach ($entry in $entries) {
                    $writer = [IO.StreamWriter]::new($zip.CreateEntry($entry[0]).Open())
                    try { $writer.Write($entry[1]) } finally { $writer.Dispose() }
                }
            }
            finally { $zip.Dispose() }
            Get-Item -LiteralPath $path
        }

        function New-Manifest {
            param([string]$Path, [object[]]$Packages)
            $lines = @('# test manifest') + @($Packages | ForEach-Object {
                    "$($_.Id)`t$($_.Version)`t$($_.FileName)`t$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)"
                })
            Set-Content -LiteralPath $Path -Value $lines
        }

        function New-CandidatePackage {
            param([string]$Dir, [string]$Id, [string]$Version, [object[]]$Dependencies = @(),
                [string]$PackageType, [object[]]$DependencyGroups = @(), [string[]]$AssetTfms = @())
            $file = New-TestNupkg -Dir $Dir -Id $Id -Version $Version -Dependencies $Dependencies `
                -PackageType $PackageType -DependencyGroups $DependencyGroups -AssetTfms $AssetTfms
            [pscustomobject]@{ Id = $Id; Version = $Version; FileName = $file.Name; FullName = $file.FullName }
        }
    }

    It 'maps nuspec frameworks to short TFMs' {
        ConvertTo-ShortTfm '.NETStandard2.0' | Should -Be 'netstandard2.0'
        ConvertTo-ShortTfm '.NETFramework4.6.2' | Should -Be 'net462'
        ConvertTo-ShortTfm '.NETCoreApp,Version=v8.0' | Should -Be 'net8.0'
        ConvertTo-ShortTfm 'net10.0' | Should -Be 'net10.0'
        ConvertTo-ShortTfm 'Xamarin.iOS10' | Should -BeNullOrEmpty
    }

    It 'uses PackageDownload for template and tool packages' {
        $file = New-TestNupkg -Dir (Join-Path $TestDrive 'plan') -Id 'T' -Version '1.0.0' -PackageType 'Template'
        $plan = Read-NupkgRestorePlan -Path $file.FullName
        $plan.Kind | Should -Be 'PackageDownload'
        $plan.Tfms | Should -Be @('net10.0')
        $plan.DependencyGroups[0].Dependencies | Should -BeNullOrEmpty
    }

    It 'applies flat dependencies to every package TFM' {
        $file = New-TestNupkg -Dir (Join-Path $TestDrive 'flat-dependencies') -Id 'T' -Version '1.0.0' `
            -FlatDependencies @([pscustomobject]@{ Id = 'Shared.Dependency'; Range = '1.0.0' }) `
            -AssetTfms @('net10.0', 'net10.0-windows')
        $plan = Read-NupkgRestorePlan -Path $file.FullName
        $plan.DependencyGroups.Tfm | Should -Be @('net10.0', 'net10.0-windows')
        $plan.DependencyGroups.Dependencies.Id | Should -Be @('Shared.Dependency', 'Shared.Dependency')
    }

    It 'rejects a manifest with no packages' {
        $manifest = Join-Path $TestDrive 'empty.tsv'
        Set-Content -LiteralPath $manifest -Value '# test manifest'
        { Read-ReleaseManifest -Path $manifest } | Should -Throw '*no packages*'
    }

    It 'rejects <Label> artifact hashes' -ForEach @(
        @{ Label = 'missing'; HashColumn = '' }
        @{ Label = 'invalid'; HashColumn = "`tnot-a-hash" }
    ) {
        $manifest = Join-Path $TestDrive "$Label.tsv"
        Set-Content -LiteralPath $manifest -Value "Candidate.A`t1.0.0`tCandidate.A.1.0.0.nupkg$HashColumn"
        { Read-ReleaseManifest -Path $manifest } | Should -Throw '*SHA256*'
    }

    Context 'offline restore' {
        BeforeEach {
            $root = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
            $candidates = Join-Path $root 'candidates'
            $feed = Join-Path $root 'feed'
            New-TestNupkg -Dir $feed -Id 'Upstream.Lib' -Version '2.1.0' | Out-Null
        }

        It 'resolves candidates from staged artifacts and dependencies at their exact minimum from feeds' {
            $a = New-CandidatePackage -Dir $candidates -Id 'Candidate.A' -Version '1.0.0' -Dependencies @(
                [pscustomobject]@{ Id = 'Upstream.Lib'; Range = '2.1.0' })
            $b = New-CandidatePackage -Dir $candidates -Id 'Candidate.B' -Version '1.0.0' -Dependencies @(
                [pscustomobject]@{ Id = 'Candidate.A'; Range = '1.0.0' })
            New-Manifest -Path (Join-Path $root 'm.tsv') -Packages @($a, $b)

            $rows = @(Invoke-DependencyResolutionCheck -Manifest (Join-Path $root 'm.tsv') -Packages $candidates `
                    -Sources @($feed) -Root (Join-Path $root 'work'))
            $rows.Result | Should -Be @('resolved', 'resolved')
            $rows[0].ResolvedDependencies[0].Resolved | Should -Be '2.1.0'
            $rows[0].ResolvedDependencies[0].MatchesMinimum | Should -BeTrue
            $rows[1].CandidateSource | Should -Be ([IO.Path]::GetFullPath($candidates))
        }

        It 'preserves dependency versions and sources across target frameworks' {
            New-TestNupkg -Dir $feed -Id 'Upstream.Lib' -Version '1.0.0' | Out-Null
            $a = New-CandidatePackage -Dir $candidates -Id 'Candidate.MultiTfm' -Version '1.0.0' `
                -DependencyGroups @(
                    [pscustomobject]@{ Tfm = 'net10.0'; Dependencies = @([pscustomobject]@{ Id = 'Upstream.Lib'; Range = '1.0.0' }) }
                    [pscustomobject]@{ Tfm = 'net10.0-windows'; Dependencies = @([pscustomobject]@{ Id = 'Upstream.Lib'; Range = '2.1.0' }) }
                ) -AssetTfms @('net10.0', 'net10.0-windows')
            New-Manifest -Path (Join-Path $root 'm.tsv') -Packages @($a)

            $row = Invoke-DependencyResolutionCheck -Manifest (Join-Path $root 'm.tsv') -Packages $candidates `
                -Sources @($feed) -Root (Join-Path $root 'work')
            $row.Result | Should -Be 'resolved'
            $row.ResolvedDependencies | ForEach-Object { $_.Source | Should -Be ([IO.Path]::GetFullPath($feed)) }
            $row.ResolvedDependencies | ForEach-Object { "$($_.Tfm):$($_.Resolved)" } |
                Should -Be @('net10.0:1.0.0', 'net10.0-windows:2.1.0')
            $row.ResolvedPackages | Where-Object Id -eq 'Upstream.Lib' | ForEach-Object Version |
                Should -Be @('1.0.0', '2.1.0')
        }

        It 'restores published candidates and dependencies from the feed' {
            $a = New-CandidatePackage -Dir $candidates -Id 'Candidate.A' -Version '1.0.0' -Dependencies @(
                [pscustomobject]@{ Id = 'Upstream.Lib'; Range = '2.1.0' })
            New-Manifest -Path (Join-Path $root 'm.tsv') -Packages @($a)
            Copy-Item -LiteralPath $a.FullName -Destination $feed

            $row = Invoke-DependencyResolutionCheck -Manifest (Join-Path $root 'm.tsv') -Packages $candidates `
                -CheckMode Published -Sources @($feed) -Root (Join-Path $root 'work')
            $row.Result | Should -Be 'resolved'
            $row.CandidateSource | Should -Be ([IO.Path]::GetFullPath($feed))
            $row.ResolvedDependencies[0].Resolved | Should -Be '2.1.0'
            $row.ResolvedDependencies[0].Source | Should -Be ([IO.Path]::GetFullPath($feed))
        }

        It 'does not restore published candidates from staged artifacts' {
            $a = New-CandidatePackage -Dir $candidates -Id 'Candidate.A' -Version '1.0.0'
            New-Manifest -Path (Join-Path $root 'm.tsv') -Packages @($a)

            $row = Invoke-DependencyResolutionCheck -Manifest (Join-Path $root 'm.tsv') -Packages $candidates `
                -CheckMode Published -Sources @($feed) -Root (Join-Path $root 'work')
            $row.Result | Should -Be 'unresolved'
            $row.Detail | Should -Match 'NU1101'
            $row.CandidateSource | Should -BeNullOrEmpty
        }


        It 'fails when an upstream minimum version is not yet available (NU1603)' {
            $a = New-CandidatePackage -Dir $candidates -Id 'Candidate.A' -Version '1.0.0' -Dependencies @(
                [pscustomobject]@{ Id = 'Upstream.Lib'; Range = '2.0.0' })
            New-Manifest -Path (Join-Path $root 'm.tsv') -Packages @($a)

            $row = Invoke-DependencyResolutionCheck -Manifest (Join-Path $root 'm.tsv') -Packages $candidates `
                -Sources @($feed) -Root (Join-Path $root 'work')
            $row.Result | Should -Be 'unresolved'
            $row.Detail | Should -Match 'NU1603'
        }

        It 'fails when an upstream dependency is missing entirely' {
            $a = New-CandidatePackage -Dir $candidates -Id 'Candidate.A' -Version '1.0.0' -Dependencies @(
                [pscustomobject]@{ Id = 'Missing.Lib'; Range = '1.0.0' })
            New-Manifest -Path (Join-Path $root 'm.tsv') -Packages @($a)

            $row = Invoke-DependencyResolutionCheck -Manifest (Join-Path $root 'm.tsv') -Packages $candidates `
                -Sources @($feed) -Root (Join-Path $root 'work')
            $row.Result | Should -Be 'unresolved'
            $row.Detail | Should -Match 'NU1101'
        }

        It 'fails when a template dependency is missing' {
            $template = New-CandidatePackage -Dir $candidates -Id 'Template.Candidate' -Version '1.0.0' `
                -PackageType 'Template' -Dependencies @(
                    [pscustomobject]@{ Id = 'Missing.Template.Dependency'; Range = '1.0.0' })
            New-Manifest -Path (Join-Path $root 'm.tsv') -Packages @($template)

            $row = Invoke-DependencyResolutionCheck -Manifest (Join-Path $root 'm.tsv') -Packages $candidates `
                -Sources @($feed) -Root (Join-Path $root 'work')
            $row.Result | Should -Be 'unresolved'
            $row.Detail | Should -Match 'NU1101'
            $row.ResolvedDependencies[0].Resolved | Should -BeNullOrEmpty
        }

        It 'reports an artifact whose hash does not match the manifest' {
            $a = New-CandidatePackage -Dir $candidates -Id 'Candidate.A' -Version '1.0.0'
            New-Manifest -Path (Join-Path $root 'm.tsv') -Packages @($a)
            Add-Content -LiteralPath $a.FullName -Value 'tampered'

            $row = Invoke-DependencyResolutionCheck -Manifest (Join-Path $root 'm.tsv') -Packages $candidates `
                -Sources @($feed) -Root (Join-Path $root 'work')
            $row.Result | Should -Be 'artifact-mismatch'
        }
    }
}
