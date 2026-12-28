<#
.SYNOPSIS
  Spec 43: checks the Music sample and its player in the running app through Windows UI Automation. Nothing is heard: the volume is 0.

.DESCRIPTION
  Everything is in a scratch folder under %TEMP%: the library, settings, data, secrets and browser folder, a copy of the Music extension, three
  generated tones, and a copy of the sample whose player has volume 0. The app is started twice. First the launcher must ask for the folder, and
  Cancel must not start the app. Then the folder is written into the scratch mounts.json, as if it was chosen, and the script searches, adds a song,
  plays, pauses, goes to the next track, stops and closes. At the end no file but mounts.json may say where the folder is.
  The app is always closed before the script ends. No keystrokes, no SendKeys: everything goes through UI Automation patterns.
  It needs a sound device, which it opens but sends only silence.

  Run with Windows PowerShell:
    powershell.exe -NoProfile -File uia-check-music.ps1 -Exe <path> -Extension <music build output> -Sample <music.oworld.json> -Work <new folder in %TEMP%>
  With -Picture <file.png> it also saves a picture of the app's own window while a track plays. Exit code 0 when every check passed.
#>
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Extension,
    [Parameter(Mandatory)][string]$Sample,
    [Parameter(Mandatory)][string]$Work,
    [string]$Picture
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
$Work = [IO.Path]::GetFullPath($Work).TrimEnd('\')
if (-not $Work.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase) -or $Work.Length -le $temp.Length) {
    throw "Work folder must be inside %TEMP% ($temp): $Work"
}
$songs = Join-Path $Work 'Telltale-songs'
$own = Join-Path $Work 'own'
$extensions = Join-Path $Work 'extensions'
New-Item -ItemType Directory -Force -Path $songs, (Join-Path $own 'library'), (Join-Path $own 'data'), (Join-Path $extensions 'objectworld.music') | Out-Null
Copy-Item -Path (Join-Path $Extension '*') -Destination (Join-Path $extensions 'objectworld.music') -Recurse

# Tones of 20 seconds, 8000 samples a second of 16 bits.
function New-Tone([string]$name, [double]$hertz) {
    $count = 160000
    $data = New-Object byte[] (2 * $count)
    $period = New-Object 'int16[]' 8000
    for ($i = 0; $i -lt 8000; $i++) { $period[$i] = [int16](8000 * [Math]::Sin(2 * [Math]::PI * $hertz * $i / 8000)) }
    for ($second = 0; $second -lt 20; $second++) { [Buffer]::BlockCopy($period, 0, $data, 16000 * $second, 16000) }
    $writer = New-Object IO.BinaryWriter([IO.File]::Create((Join-Path $songs $name)))
    try {
        $writer.Write([Text.Encoding]::ASCII.GetBytes('RIFF')); $writer.Write([int](36 + $data.Length))
        $writer.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt ')); $writer.Write([int]16); $writer.Write([int16]1); $writer.Write([int16]1)
        $writer.Write([int]8000); $writer.Write([int]16000); $writer.Write([int16]2); $writer.Write([int16]16)
        $writer.Write([Text.Encoding]::ASCII.GetBytes('data')); $writer.Write([int]$data.Length); $writer.Write($data)
    }
    finally { $writer.Close() }
}
New-Tone 'Harbour one.wav' 220
New-Tone 'Harbour two.wav' 330
New-Tone 'Low tide.wav' 440

# The sample, silenced.
$worldFile = Join-Path $Work 'music.oworld.json'
$json = [IO.File]::ReadAllText([IO.Path]::GetFullPath($Sample)) | ConvertFrom-Json
$app = $json.objects | Where-Object { $_.type -eq 'app' }
$player = $app.app.objects | Where-Object { $_.type -eq 'music.player' }
if (-not $player) { throw 'The sample has no player where this script looks for it.' }
$player.properties | Add-Member -Force -NotePropertyName 'volume' -NotePropertyValue ([pscustomobject]@{ kind = 'double'; value = 0.0 })
[IO.File]::WriteAllText($worldFile, ($json | ConvertTo-Json -Depth 100))

$AE = [Windows.Automation.AutomationElement]
$CT = [Windows.Automation.ControlType]
$Descendants = [Windows.Automation.TreeScope]::Descendants
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Output "PASS  $what" } else { Write-Output "FAIL  $what"; $failures.Add($what) }
}
function Start-App([string]$run) {
    $list = @('--library', "`"$own\library`"", '--settings', "`"$own\settings.json`"", '--browser-data', "`"$own\browser`"", '--data', "`"$own\data`"",
        '--secrets', "`"$own\secrets.dat`"", '--extensions', "`"$extensions`"", '--trust-extension-folder', "`"$extensions`"", '--run', "`"$run`"", '--trust')
    $script:proc = Start-Process -FilePath $Exe -ArgumentList $list -PassThru
}
function Get-Windows {
    $cond = New-Object Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)
    foreach ($top in $AE::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $cond)) {
        $top
        $top.FindAll($Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
    }
}
function Wait-For([scriptblock]$what, [int]$timeoutSec = 15) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSec)
    do {
        try { $found = @(& $what) } catch [Windows.Automation.ElementNotAvailableException] { $found = @() }
        if ($found.Count -ge 1 -and $found[0]) { return $found[0] }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    return $null
}
# Anywhere in the app, by its name (with wildcards) and kind.
function Find([string]$like, $type, [int]$timeoutSec = 15) {
    Wait-For { Get-Windows | ForEach-Object { $_.FindAll($Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $type))) } | Where-Object { $_.Current.Name -like $like } } $timeoutSec
}
function Invoke-It($element) { $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Press([string]$name) {
    $button = Find $name $CT::Button
    Check ($null -ne $button) "there is a button '$name'"
    if ($button) { Invoke-It $button }
}
function Get-Launcher { Wait-For { Get-Windows | ForEach-Object { $_.FindAll($Descendants, (New-Object Windows.Automation.PropertyCondition($AE::NameProperty, 'Music'))) } | Where-Object {
            $pattern = $null
            $_.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$pattern) } } 60 }
function Items([string]$list) {
    $at = Find $list $CT::List 5
    if ($at) { @($at.FindAll($Descendants, (New-Object Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::ListItem)))) }
}
function Get-Position { (Find 'Position' $CT::Slider 5).GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).Current.Value }
function Stop-App {
    $main = Wait-For { Get-Windows | Where-Object { $_.Current.Name -like '*ObjectWorld' } }
    if ($main) { $main.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    Check ($proc.WaitForExit(30000)) 'the app exits after its window is closed'
}
function Save-Picture([string]$path) {
    Add-Type -AssemblyName System.Drawing
    Add-Type -Namespace Ow -Name Native -MemberDefinition '[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);'
    $main = Wait-For { Get-Windows | Where-Object { $_.Current.Name -like '*ObjectWorld' } }
    $at = $main.Current.BoundingRectangle
    $bitmap = New-Object Drawing.Bitmap([int]$at.Width, [int]$at.Height)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $dc = $graphics.GetHdc()
    [void][Ow.Native]::PrintWindow([IntPtr]$main.Current.NativeWindowHandle, $dc, 2)
    $graphics.ReleaseHdc($dc); $graphics.Dispose()
    $bitmap.Save($path); $bitmap.Dispose()
}

$proc = $null
try {
    # Without a folder.
    Start-App $worldFile
    $launcher = Get-Launcher
    Check ($null -ne $launcher) 'the world opens without asking, with the launcher'
    if ($launcher) {
        Invoke-It $launcher
        Check ($null -ne (Find 'Songs to play' $CT::Text)) 'launching the app asks for the folder'
        Press 'Cancel'
        Check ($null -eq (Find 'Play all' $CT::Button 2)) 'and Cancel doesn''t start it'
    }
    Stop-App

    # With one, as the dialog would have kept it.
    $world = Get-ChildItem -LiteralPath (Join-Path $own 'library') -Recurse -File -Filter '*.oworld.json' | Select-Object -First 1
    $id = ([IO.File]::ReadAllText($world.FullName) | ConvertFrom-Json).worldId
    $choice = ConvertTo-Json -InputObject @(@{ world = $id; app = $app.id; name = 'Music'; folder = $songs })
    [IO.File]::WriteAllText((Join-Path $own 'data\mounts.json'), $choice)
    Start-App $id
    $launcher = Get-Launcher
    if ($launcher) { Invoke-It $launcher }
    Check ($null -ne (Find 'Songs: 3.*' $CT::Text 60)) 'the app starts and lists three songs'
    $volume = Find 'Volume' $CT::Slider
    if (-not $volume -or $volume.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).Current.Value -ne 0) { throw 'The volume is not 0: nothing is played.' }

    (Find 'Search' $CT::Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('low')
    # Enter or leaving the box starts the search; giving another box the focus is that.
    (Find 'Search' $CT::Edit).SetFocus()
    (Find 'Name' $CT::Edit).SetFocus()
    Check ($null -ne (Find 'Songs: 1.*' $CT::Text)) 'the search finds one'
    $item = Wait-For { Items 'Found' | Where-Object { $_.Current.Name -eq 'Low tide' } }
    if ($item) { $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
    Check ($null -ne (Wait-For { Items 'Playlist' | Where-Object { $_.Current.Name -eq 'Low tide' } })) 'a click adds it to the player'

    (Find 'Search' $CT::Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('harbour')
    (Find 'Search' $CT::Edit).SetFocus()
    (Find 'Name' $CT::Edit).SetFocus()
    Check ($null -ne (Find 'Songs: 2.*' $CT::Text)) 'another search finds two'
    Press 'Play all'
    Check ($null -ne (Wait-For { Items 'Playlist' | Where-Object { $_.Current.Name -like '*Harbour one' -and $_.Current.Name -ne 'Harbour one' } })) 'the first plays'
    Check ($null -ne (Wait-For { (Get-Position) -gt 1 })) 'and the position goes on'
    if ($Picture) { Save-Picture ([IO.Path]::GetFullPath($Picture)) }
    Press 'Pause'
    Check ($null -ne (Find 'Play' $CT::Button)) 'it is paused'
    $at = Get-Position
    Start-Sleep -Milliseconds 800
    Check ($at -eq (Get-Position)) 'and the position stands still'
    Press 'Next'
    Check ($null -ne (Wait-For { Items 'Playlist' | Where-Object { $_.Current.Name -like '*Harbour two' -and $_.Current.Name -ne 'Harbour two' } })) 'Next plays the second'
    Check ($null -ne (Find 'Pause' $CT::Button)) 'which plays'

    (Find 'Name' $CT::Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('Evening')
    Press 'Save'
    Check ($null -ne (Find 'Saved as Evening.' $CT::Text)) 'the playlist is saved'
    Press 'Stop'
    Check ($null -ne (Find 'Play' $CT::Button)) 'Stop stops'
    Press 'Play'
    Check ($null -ne (Find 'Pause' $CT::Button)) 'and it can play again'
    Stop-App # while it plays
    $told = @(Get-ChildItem -LiteralPath $own -Recurse -File | Where-Object {
        $_.FullName -notlike '*\browser\*' -and [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($_.FullName)).Contains('Telltale') } | ForEach-Object Name)
    Check (($told -join ',') -eq 'mounts.json') "only mounts.json says where the folder is ($($told -join ', '))"
}
finally {
    if ($proc -and -not $proc.HasExited) { Stop-Process -Id $proc.Id -Force } # only the instance this script started
}

if ($failures.Count -gt 0) { Write-Output "$($failures.Count) check(s) failed."; exit 1 }
Write-Output 'All checks passed.'
exit 0
