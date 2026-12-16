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
                [object[]]$Dependencies = @(), [string]$PackageType)
            New-Item -ItemType Directory -Path $Dir -Force | Out-Null
            $deps = ($Dependencies | ForEach-Object { "<dependency id=`"$($_.Id)`" version=`"$($_.Range)`" />" }) -join ''
            $types = if ($PackageType) { "<packageTypes><packageType name=`"$PackageType`" /></packageTypes>" } else { '' }
            $nuspec = "<?xml version=`"1.0`"?><package xmlns=`"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd`"><metadata>" +
                "<id>$Id</id><version>$Version</version><authors>t</authors><description>t</description>$types" +
                "<dependencies><group targetFramework=`"$Tfm`">$deps</group></dependencies></metadata></package>"
            $path = Join-Path $Dir "$Id.$Version.nupkg"
            $zip = [IO.Compression.ZipFile]::Open($path, 'Create')
            try {
                foreach ($entry in @(@("$Id.nuspec", $nuspec), @("lib/$Tfm/_._", ''))) {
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
            param([string]$Dir, [string]$Id, [string]$Version, [object[]]$Dependencies = @())
            $file = New-TestNupkg -Dir $Dir -Id $Id -Version $Version -Dependencies $Dependencies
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

        It 'restores published candidates from the feed' {
            $a = New-CandidatePackage -Dir $candidates -Id 'Candidate.A' -Version '1.0.0'
            New-Manifest -Path (Join-Path $root 'm.tsv') -Packages @($a)
            Copy-Item -LiteralPath $a.FullName -Destination $feed

            $row = Invoke-DependencyResolutionCheck -Manifest (Join-Path $root 'm.tsv') -Packages $candidates `
                -CheckMode Published -Sources @($feed) -Root (Join-Path $root 'work')
            $row.Result | Should -Be 'resolved'
            $row.CandidateSource | Should -Be ([IO.Path]::GetFullPath($feed))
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
