<#
.SYNOPSIS
  Spec 11 §6: checks the Browser in the running app through Windows UI Automation.

.DESCRIPTION
  Serves three pages from an HttpListener on 127.0.0.1 (a free port), copies the Docs browser sample
  into a scratch folder under %TEMP% with every bookmark pointed at those pages, and installs the
  Browser extension's build output there. Starts ObjectWorld.Desktop with `--run <that file> --trust`,
  a scratch library, settings file and browser profile (`--browser-data`), never the user's own. It
  checks the start page loads (address bar and the sample's status line), navigates through the
  address bar's ValuePattern, and picks a bookmark. The app and the listener are always stopped
  before the script ends. Only loopback pages are visited. No keystrokes, no SendKeys.

  Run with Windows PowerShell:
    powershell.exe -NoProfile -File uia-check-browser.ps1 -Exe <path> -Extension <browser build output> -Sample <docs-browser.oworld.json> -Work <folder in %TEMP%>
  Exit code 0 when every check passed.
#>
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Extension,
    [Parameter(Mandatory)][string]$Sample,
    [Parameter(Mandatory)][string]$Work
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

# The scratch folder must be strictly inside %TEMP%: a mangled argument once made the app use a drive root.
$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
$Work = [IO.Path]::GetFullPath($Work).TrimEnd('\')
if (-not $Work.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase) -or $Work.Length -le $temp.Length) {
    throw "Work folder must be inside %TEMP% ($temp): $Work"
}
$library = Join-Path $Work 'library'
$settings = Join-Path $Work 'settings.json'
$profileDir = Join-Path $Work 'browser-profile'
$extensions = Join-Path $Work 'extensions'
New-Item -ItemType Directory -Force -Path $library, (Join-Path $extensions 'objectworld.browser') | Out-Null
Copy-Item -Path (Join-Path $Extension '*') -Destination (Join-Path $extensions 'objectworld.browser') -Recurse

# A loopback site on a free port.
$probe = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
$probe.Start(); $port = $probe.LocalEndpoint.Port; $probe.Stop()
$root = "http://127.0.0.1:$port/"
$listener = New-Object Net.HttpListener
$listener.Prefixes.Add($root)
$listener.Start()
$server = [PowerShell]::Create()
[void]$server.AddScript({
    param($listener)
    $pages = @{ '/' = 'Loopback home'; '/two' = 'Loopback two'; '/three' = 'Loopback three' }
    while ($listener.IsListening) {
        try { $context = $listener.GetContext() } catch { break }
        $path = $context.Request.Url.AbsolutePath
        if ($pages.ContainsKey($path)) {
            $bytes = [Text.Encoding]::UTF8.GetBytes("<!doctype html><html><head><title>$($pages[$path])</title></head><body><h1>$($pages[$path])</h1></body></html>")
            $context.Response.ContentType = 'text/html'
            $context.Response.OutputStream.Write($bytes, 0, $bytes.Length)
        } else { $context.Response.StatusCode = 404 }
        $context.Response.Close()
    }
}).AddArgument($listener)
$serving = $server.BeginInvoke()

# The sample, with its bookmarks (and start page) pointed at the loopback site.
$worldFile = Join-Path $Work 'docs-browser.oworld.json'
$json = [IO.File]::ReadAllText($Sample)
$json = $json.Replace('https://learn.microsoft.com/microsoft-edge/webview2/', $root).Replace('https://docs.avaloniaui.net/', "${root}two").Replace('https://learn.microsoft.com/dotnet/csharp/', "${root}three")
if ($json -match 'https?://(?!127\.0\.0\.1)') { throw 'The sample still has an address that is not on the loopback site.' }
[IO.File]::WriteAllText($worldFile, $json)

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}

$proc = $null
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

function Value($element) { $element.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value }

# Waits until the address bar shows $url; returns whether it did.
function Wait-Address($address, [string]$url, [int]$timeoutSec = 20) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    do {
        if ((Value $address) -eq $url) { return $true }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    return $false
}

try {
    $argList = @('--library', "`"$library`"", '--settings', "`"$settings`"", '--browser-data', "`"$profileDir`"",
                 '--extensions', "`"$extensions`"", '--trust-extension-folder', "`"$extensions`"",
                 '--run', "`"$worldFile`"", '--trust')
    $proc = Start-Process -FilePath $Exe -ArgumentList $argList -PassThru

    $address = Find 'Address' $CT::Edit 60
    Check ($null -ne $address) 'the app starts in run mode with the browser''s address bar'
    if ($address) {
        Check (Wait-Address $address $root 30) 'the trusted world loads its (loopback) start page'
        Check ($null -ne (Find "Loopback home ($root)" $null 15)) 'Navigated puts the page title in the status line'

        $address.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue("${root}two")
        Check (Wait-Address $address "${root}two") 'setting the address bar''s value navigates'
        Check ($null -ne (Find "Loopback two (${root}two)" $null 15)) 'the status line follows to page two'

        $back = Find 'Back' $CT::Button 5
        Check ($null -ne $back) 'the Back button is there'
        if ($back) {
            $back.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
            Check (Wait-Address $address $root) 'Back returns to the start page'
        }

        $bookmark = Find "${root}three" $null 5
        Check ($null -ne $bookmark) 'the bookmarks list the loopback pages'
        if ($bookmark) {
            $pattern = $null
            if ($bookmark.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) { $pattern.Select() }
            elseif ($bookmark.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) { $pattern.Toggle() }
            else { $bookmark.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
            Check (Wait-Address $address "${root}three") 'picking a bookmark navigates'
        }
    }
    Check (Test-Path -LiteralPath $profileDir) 'the browser profile is the --browser-data folder'

    $main = Get-Windows | Select-Object -First 1
    if ($main) { $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    if (-not $proc.WaitForExit(30000)) { Check $false 'app exits after closing its window' }
}
finally {
    if ($proc -and -not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
    $listener.Stop()
    $listener.Close()
    [void]$server.EndInvoke($serving)
    $server.Dispose()
}

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
