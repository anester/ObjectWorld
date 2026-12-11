<#
.SYNOPSIS
  Spec 16: checks the app library in the running app through Windows UI Automation.

  Copies the Mini apps sample into a scratch folder under %TEMP% and starts ObjectWorld.Desktop with a
  scratch library, settings file, browser folder and data folder (never the user's own). It selects the
  Counter app, chooses Save to library, opens World â†’ App libraryâ€¦, inserts the saved app into the world,
  and checks the Apps folder of the scratch library. The app is always closed before the script ends. No
  keystrokes, no SendKeys; everything goes through InvokePattern and SelectionItemPattern.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-app-library.ps1 -Exe <path> -Sample <mini-apps.oworld.json> -Work <folder in %TEMP%>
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
$library = Join-Path $Work 'library'
$settings = Join-Path $Work 'settings.json'
$browser = Join-Path $Work 'browser'
$data = Join-Path $Work 'data'
New-Item -ItemType Directory -Force -Path $library | Out-Null
$worldFile = Join-Path $Work 'mini-apps.oworld.json'
Copy-Item -LiteralPath $Sample -Destination $worldFile

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$Descendants = [Windows.Automation.TreeScope]::Descendants
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

$argList = @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"", '--browser-data', "`"$browser`"", '--data', "`"$data`"", "`"$worldFile`"")
$proc = Start-Process -FilePath $Exe -ArgumentList $argList -PassThru

function Get-Windows {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)
    $AE::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $cond)
}
function Condition([string]$name, $type) {
    $byName = New-Object Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    New-Object Windows.Automation.AndCondition($byName, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
}
function Find-All([string]$name, $type, [int]$count = 1, [int]$timeoutSec = 10) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    do {
        $found = @()
        foreach ($w in Get-Windows) { $found += @($w.FindAll($Descendants, (Condition $name $type))) }
        if ($found.Count -ge $count) { return $found }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $found
}
# Elements whose name starts with a prefix.
function Find-Prefix([string]$prefix, $type, [int]$timeoutSec = 10) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    do {
        $found = @()
        foreach ($w in Get-Windows) {
            $found += @($w.FindAll($Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type))) | Where-Object { $_.Current.Name -like "$prefix*" })
        }
        if ($found.Count -ge 1) { return $found }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $found
}
function Select-Item($element) {
    $item = $element
    while ($item -and -not $item.GetSupportedPatterns().Contains([Windows.Automation.SelectionItemPattern]::Pattern)) {
        $item = [Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($item)
    }
    if ($item) { $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 800 }
    return $null -ne $item
}

# Elements of a control type whose name matches a -like pattern (the explorer's rows have long names).
function Find-Like([string]$pattern, $type, [int]$timeoutSec = 10) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    do {
        $found = @()
        foreach ($w in Get-Windows) {
            $found += @($w.FindAll($Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type))) | Where-Object { $_.Current.Name -like $pattern })
        }
        if ($found.Count -ge 1) { return $found }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $found
}
function Dump($parent) {
    foreach ($e in $parent.FindAll($Descendants, [Windows.Automation.Condition]::TrueCondition)) {
        Write-Output "      $($e.Current.ControlType.ProgrammaticName) '$($e.Current.Name)'"
    }
}

try {
    # The explorer lists the world's objects; the app's own name is "Counter app" or its title.
    $items = @(Find-Like '*TypeKey = app,*Name = Counter,*' $CT::ListItem 60)
    Check ($items.Count -ge 1) 'the explorer lists the Counter app'
    if ($items.Count -eq 0) { foreach ($w in Get-Windows) { Dump $w } }
    if ($items.Count -ge 1) {
        Check (Select-Item $items[0]) 'the Counter app can be selected'
        $save = @(Find-All 'Save to library' $CT::Button 1 10)
        Check ($save.Count -eq 1) 'the inspector offers Save to library'
        if ($save.Count -eq 1) {
            $save[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 1000
            $saved = @(Get-ChildItem -Path (Join-Path $library 'Apps') -Filter '*.oapp.json' -ErrorAction SilentlyContinue)
            Check ($saved.Count -eq 1) 'the app file is in the scratch library Apps folder'
        }
    }

    # The ribbon's World group may be collapsed into a button that opens its commands.
    $open = @(Find-All "App library$([char]0x2026)" $CT::Button 1 2)
    if ($open.Count -eq 0) {
        $group = @(Find-All 'World' $CT::Button 1 5)
        if ($group.Count -ge 1) { $group[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 800 }
        $open = @(Find-All "App library$([char]0x2026)" $CT::Button 1 5)
        if ($open.Count -eq 0) { $open = @(Find-All "App library$([char]0x2026)" $CT::MenuItem 1 5) }
    }
    Check ($open.Count -ge 1) 'the ribbon has App library'
    if ($open.Count -ge 1) {
        $open[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 1000
        $rows = @(Find-Prefix 'Counter' $CT::ListItem 10)
        Check ($rows.Count -ge 1) 'the app library lists the saved app'
        if ($rows.Count -ge 1) {
            Check (Select-Item $rows[0]) 'the saved app can be selected'
            $before = @(Find-Like '*TypeKey = app,*Name = Counter*' $CT::ListItem 2).Count
            $insert = @(Find-All 'Insert into this world' $CT::Button 1 5)
            Check ($insert.Count -eq 1) 'Insert into this world is there'
            if ($insert.Count -eq 1) {
                $insert[0].GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                Start-Sleep -Milliseconds 1500
                $after = @(Find-Like '*TypeKey = app,*Name = Counter*' $CT::ListItem 5).Count
                Check ($after -gt $before) 'inserting adds another Counter app to the world'
            }
        }
    }

    $main = Get-Windows | Select-Object -First 1
    $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0

