<#
.SYNOPSIS
  Spec 8 §5: checks full screen and the stretching desktop in the running app through Windows UI Automation.

.DESCRIPTION
  Copies the counter sample into a scratch folder under %TEMP% with its desktopSize set to stretch,
  and starts ObjectWorld.Desktop with `--run <that file> --fullscreen`, a scratch library and a
  scratch settings file (never the user's own). Checks that the window covers its monitor and that
  the desktop's size on screen matches it, then invokes ☰ → Full screen through the run bar's UIA
  patterns and checks the window is restored and the desktop followed it. The app is always closed
  (which also ends full screen) before the script ends. No keystrokes, no SendKeys.

  Run with Windows PowerShell:  powershell.exe -NoProfile -File uia-check-full-screen.ps1 -Exe <path> -Sample <counter.oworld.json> -Work <folder in %TEMP%>
  Exit code 0 when every check passed.
#>
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Sample,
    [Parameter(Mandatory)][string]$Work
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms

# The scratch folder must be strictly inside %TEMP%: a mangled argument once made the app use a drive root.
$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
$Work = [IO.Path]::GetFullPath($Work).TrimEnd('\')
if (-not $Work.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase) -or $Work.Length -le $temp.Length) {
    throw "Work folder must be inside %TEMP% ($temp): $Work"
}
$library = Join-Path $Work 'library'
$settings = Join-Path $Work 'settings.json'
New-Item -ItemType Directory -Force -Path $library | Out-Null
$worldFile = Join-Path $Work 'stretch.oworld.json'
$json = [IO.File]::ReadAllText($Sample)
$stretched = [regex]::Replace($json, '("desktopSize":\s*\{\s*"kind":\s*"string",\s*"value":\s*)"fixed"', '$1"stretch"')
if ($stretched -eq $json) { throw "The sample has no desktopSize to change: $Sample" }
# Small minimums, so the desktop follows the window at any monitor size.
$stretched = [regex]::Replace($stretched, '("min(Width|Height)":\s*\{\s*"kind":\s*"double",\s*"value":\s*)[0-9.]+', '${1}100')
[IO.File]::WriteAllText($worldFile, $stretched)

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

$argList = @('--no-extensions', '--library', "`"$library`"", '--settings', "`"$settings`"", '--run', "`"$worldFile`"", '--fullscreen')
$proc = Start-Process -FilePath $Exe -ArgumentList $argList -PassThru

function Get-Windows {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)
    $AE::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $cond)
}

function Find([string]$name, $type = $null, [int]$timeoutSec = 10) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    $cond = New-Object Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    if ($type) {
        $cond = New-Object Windows.Automation.AndCondition($cond, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type)))
    }
    do {
        foreach ($w in Get-Windows) {
            $found = $w.FindFirst([Windows.Automation.TreeScope]::Descendants, $cond)
            if ($found) { return $found }
        }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $null
}

function Invoke-Element($element) {
    $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 600
}

function Near([double]$a, [double]$b, [double]$tolerance = 4) { [Math]::Abs($a - $b) -le $tolerance }

try {
    $desktop = Find 'Desktop' $null 60
    Check ($null -ne $desktop) 'the app starts in run mode with the desktop named "Desktop"'
    Start-Sleep -Milliseconds 800
    $main = Get-Windows | Select-Object -First 1
    $screen = [System.Windows.Forms.Screen]::FromHandle([IntPtr]$main.Current.NativeWindowHandle).Bounds
    $window = $main.Current.BoundingRectangle
    Write-Output "      monitor $($screen.Width) x $($screen.Height), window $($window.Width) x $($window.Height)"
    Check ((Near $window.Width $screen.Width) -and (Near $window.Height $screen.Height) -and (Near $window.X $screen.X) -and (Near $window.Y $screen.Y)) '--fullscreen: the window covers its monitor'
    if ($desktop) {
        $d = $desktop.Current.BoundingRectangle
        Write-Output "      desktop $($d.Width) x $($d.Height)"
        Check ((Near $d.Width $screen.Width) -and (Near $d.Height $screen.Height)) 'the stretched desktop is the size of the monitor'
    }

    # The hidden run bar is slid above the screen but stays in the automation tree.
    $menu = Find 'Menu' $CT::Button 5
    Check ($null -ne $menu) 'the run bar''s menu button is reachable while the bar is hidden'
    if ($menu) {
        Invoke-Element $menu
        $item = Find 'Full screen' $CT::MenuItem 5
        Check ($null -ne $item) 'the menu has Full screen'
        if ($item) {
            Invoke-Element $item
            Start-Sleep -Milliseconds 800
            $window = $main.Current.BoundingRectangle
            Write-Output "      window $($window.Width) x $($window.Height)"
            Check (-not ((Near $window.Width $screen.Width) -and (Near $window.Height $screen.Height))) 'Full screen again restores the window'
            if ($desktop) {
                $d = $desktop.Current.BoundingRectangle
                Write-Output "      desktop $($d.Width) x $($d.Height)"
                Check ($d.Width -lt $screen.Width -and $d.Width -le $window.Width) 'the desktop follows the restored window'
            }
        }
    }

    $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    # Closing the window ends full screen too; stop only the instance this script started.
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }
}

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
