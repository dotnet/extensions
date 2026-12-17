Describe "Solution generation launch behavior" {
    BeforeAll {
        $fixture = Join-Path $TestDrive "repo"
        $common = New-Item -ItemType Directory -Path (Join-Path $fixture "eng\common") -Force
        $scripts = New-Item -ItemType Directory -Path (Join-Path $fixture "scripts") -Force
        Copy-Item (Join-Path $PSScriptRoot "..\eng\build.ps1") (Join-Path $fixture "eng\build.ps1")
        Copy-Item (Join-Path $PSScriptRoot "Slngen.ps1") $scripts

        # Execute the real entry points, replacing only external tools and IDE startup.
        Set-Content (Join-Path $common "tools.ps1") @'
function InitializeDotNetCli {
    param([switch]$install)
    return "test-dotnet"
}
'@
        Set-Content (Join-Path $common "build.ps1") @'
param(
    [switch]$restore,
    [switch]$help,
    [Parameter(ValueFromRemainingArguments=$true)][object[]]$properties
)
if ($help) { Write-Output "Common build help" }
else { Add-Content $EventsPath "restore:$restore" }
'@
        $runner = Join-Path $TestDrive "runner.ps1"
        Set-Content $runner @'
param($ScriptPath, $ParametersPath, $EventsPath)
$ErrorActionPreference = "Stop"
function dotnet { $global:LASTEXITCODE = 0 }
function Start-Process {
    param($FilePath, $ArgumentList, [switch]$Wait, [switch]$PassThru, [switch]$NoNewWindow)
    if ($FilePath -eq "dotnet") {
        Add-Content $EventsPath ("slngen:" + ($ArgumentList -join " "))
        return [pscustomobject]@{ ExitCode = 0 }
    }
    if ($FilePath -eq "./start-vs.cmd") {
        Add-Content $EventsPath "visual-studio"
        return
    }
    throw "Unexpected process: $FilePath"
}
$scriptParameters = Import-Clixml $ParametersPath
& $ScriptPath @scriptParameters
'@
        $engine = (Get-Process -Id $PID).Path

        function Invoke-Fixture {
            param([string]$Script, [hashtable]$Parameters)
            $parametersPath = Join-Path $TestDrive "parameters.xml"
            $eventsPath = Join-Path $TestDrive "events.txt"
            $Parameters | Export-Clixml $parametersPath
            Set-Content $eventsPath ""
            $output = & $engine -NoProfile -File $runner (Join-Path $fixture $Script) $parametersPath $eventsPath 2>&1
            $exitCode = $LASTEXITCODE
            [pscustomobject]@{
                ExitCode = $exitCode
                Output = $output -join "`n"
                Events = @(Get-Content $eventsPath | Where-Object { $_ })
            }
        }
    }

    It "Generates and restores without launching for filter <Filter>" -TestCases @(
        @{ Filter = "Fakes" }
        @{ Filter = "*" }
    ) {
        param($Filter)
        $result = Invoke-Fixture "eng\build.ps1" @{ vs = $Filter }
        $result.ExitCode | Should -Be 0
        @($result.Events | Where-Object { $_ -like "slngen:*" }).Count | Should -Be 1
        ($result.Events -join "`n") | Should -Match "--launch False"
        $result.Events | Should -Contain "restore:True"
        $result.Events | Should -Not -Contain "visual-studio"
    }

    It "Launches only when requested with -vs" {
        $result = Invoke-Fixture "eng\build.ps1" @{ vs = "Fakes"; launch = $true }
        $result.ExitCode | Should -Be 0
        ($result.Events -join "`n") | Should -Match "--launch False"
        @($result.Events | Where-Object { $_ -eq "visual-studio" }).Count | Should -Be 1
        ($result.Events -join "`n") | Should -Not -Match "restore:"
    }

    It "Rejects -launch without -vs before invoking tools" {
        $result = Invoke-Fixture "eng\build.ps1" @{ launch = $true }
        $result.ExitCode | Should -Not -Be 0
        $result.Output | Should -Match "-launch requires -vs"
        $result.Events.Count | Should -Be 0
    }

    It "Documents opt-in launch in build help" {
        $result = Invoke-Fixture "eng\build.ps1" @{ help = $true }
        $result.ExitCode | Should -Be 0
        $result.Output | Should -Match "-launch\s+Open the generated solution"
        $result.Output | Should -Not -Match "-noLaunch"
        $result.Events.Count | Should -Be 0
    }

    It "Passes explicit launch <Launch> to the Slngen tool" -TestCases @(
        @{ Launch = $false }
        @{ Launch = $true }
    ) {
        param($Launch)
        $result = Invoke-Fixture "scripts\Slngen.ps1" @{ Keywords = @("Fakes"); Launch = $Launch }
        $result.ExitCode | Should -Be 0
        ($result.Events -join "`n") | Should -Match "--launch $Launch"
        @($result.Events | Where-Object { $_ -like "slngen:*" }).Count | Should -Be 1
    }

    It "Does not launch when Slngen is called without a launch switch" {
        $result = Invoke-Fixture "scripts\Slngen.ps1" @{ All = $true }
        $result.ExitCode | Should -Be 0
        ($result.Events -join "`n") | Should -Match "--launch False"
    }

    It "Documents the Slngen launch switch" {
        $result = Invoke-Fixture "scripts\Slngen.ps1" @{ Help = $true }
        $result.ExitCode | Should -Be 0
        $result.Output | Should -Match "-Launch"
        $result.Output | Should -Not -Match "-NoLaunch"
        $result.Events.Count | Should -Be 0
    }
}
