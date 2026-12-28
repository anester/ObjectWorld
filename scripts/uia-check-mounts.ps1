<#
.SYNOPSIS
  Spec 42: checks required mounts in the running app through Windows UI Automation.

  Makes a world that requires a folder "Music" from a sample, in a scratch folder under %TEMP%, and starts ObjectWorld.Desktop twice with a
  scratch library, settings, data, secrets and browser folder (never the user's own). Without --mount the dialog must appear, Open must be
  off, and Cancel must lead to the library and a new world. With --mount the world must open at once. The app is always closed before the
  script ends. No keystrokes, no SendKeys; everything goes through InvokePattern and WindowPattern.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-mounts.ps1 -Exe <path> -Sample <counter.oworld.json> -Work <folder in %TEMP%>
  Exit code 0 when every check passed.
#>
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Sample,
    [Parameter(Mandatory)][string]$Work
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
$Work = [IO.Path]::GetFullPath($Work).TrimEnd('\')
if (-not $Work.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase) -or $Work.Length -le $temp.Length) {
    throw "Work folder must be inside %TEMP% ($temp): $Work"
}
$music = Join-Path $Work 'Telltale-music'
New-Item -ItemType Directory -Force -Path $music | Out-Null
Set-Content -LiteralPath (Join-Path $music 'one.txt') -Value 'one'
$worldFile = Join-Path $Work 'needs-music.oworld.json'
$json = [IO.File]::ReadAllText($Sample) | ConvertFrom-Json
($json.objects | Where-Object { $_.type -eq 'world' }).properties.mounts.value = '[{"name":"Music","purpose":"Songs to play","required":true}]'
[IO.File]::WriteAllText($worldFile, ($json | ConvertTo-Json -Depth 100))

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$Descendants = [Windows.Automation.TreeScope]::Descendants
$ellipsis = [char]0x2026
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}
function Start-App([string]$name, [string[]]$more) {
    $folder = Join-Path $Work $name
    New-Item -ItemType Directory -Force -Path (Join-Path $folder 'library') | Out-Null
    $list = @('--no-extensions', '--library', "`"$folder\library`"", '--settings', "`"$folder\settings.json`"", '--browser-data', "`"$folder\browser`"",
        '--data', "`"$folder\data`"", '--secrets', "`"$folder\secrets.dat`"") + $more + "`"$worldFile`""
    $script:proc = Start-Process -FilePath $Exe -ArgumentList $list -PassThru
}
# Every window of the app, dialogs included: UI Automation shows an owned window at the top or under its owner.
function Get-Windows {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)
    foreach ($top in $AE::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $cond)) {
        $top
        $top.FindAll($Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
    }
}
function Wait-For([scriptblock]$what, [int]$timeoutSec = 30) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    do {
        try { $found = @(& $what) } catch [Windows.Automation.ElementNotAvailableException] { $found = @() }
        if ($found.Count -ge 1) { return $found[0] }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $null
}
function Find-Window([string]$like, [int]$timeoutSec = 30) { Wait-For { Get-Windows | Where-Object { $_.Current.Name -like $like } } $timeoutSec }
function Find-In($window, [string]$name, $type, [int]$timeoutSec = 10) {
    Wait-For { $window.FindAll($Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type))) | Where-Object { $_.Current.Name -like $name } } $timeoutSec
}
function Invoke-It($element) { $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Close-It($window) { $window.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
function Stop-App {
    $main = Find-Window '*ObjectWorld' 10
    if ($main) { Close-It $main }
    Check ($proc.WaitForExit(30000)) 'the app exits after its window is closed'
}

$proc = $null
try {
    # Without a folder: asked, before anything of the world is shown.
    Start-App 'asked' @()
    $dialog = Find-Window 'Folders needed' 60
    Check ($null -ne $dialog) 'the dialog for required folders appears at startup'
    if ($dialog) {
        Check ($null -ne (Find-In $dialog 'Songs to play' $CT::Text)) 'it says what the folder is for'
        Check ($null -ne (Find-In $dialog 'Choose folder for Music' $CT::Button)) 'it offers Choose folder'
        $open = Find-In $dialog 'Open' $CT::Button
        Check ($open -and -not $open.Current.IsEnabled) 'Open is off'
        Check ($null -eq (Find-Window 'Counter sample*' 1)) 'the world is not open'
        Invoke-It (Find-In $dialog 'Cancel' $CT::Button)
        $library = Find-Window 'Worlds' 15
        Check ($null -ne $library) 'Cancel shows the library'
        if ($library) {
            Check ($null -ne (Find-In $library 'Counter sample*' $CT::Text)) 'the imported world is in it'
            Close-It $library
            Check ($null -ne (Find-Window 'Untitled world*' 15)) 'closing the library leaves a new world'
        }
    }
    Stop-App

    # With --mount: no question.
    Start-App 'mounted' @('--mount', "`"Music=$music`"")
    Check ($null -ne (Find-Window 'Counter sample*' 60)) 'with --mount the world opens'
    Check ($null -eq (Find-Window 'Folders needed' 2)) 'and nothing is asked'
    Stop-App
    $saved = @(Get-ChildItem -LiteralPath (Join-Path $Work 'mounted') -Recurse -File | Where-Object {
        $_.FullName -notlike '*\browser\*' -and [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($_.FullName)).Contains('Telltale') })
    Check ($saved.Count -eq 0) 'the folder of --mount is in no file'
}
finally {
    if ($proc -and -not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
