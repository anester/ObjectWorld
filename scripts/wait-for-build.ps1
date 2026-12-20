<#
Waits for the GitHub build of a commit pushed to this repository's origin, and reports how it ended.
Reads the public GitHub API for the repository named by the origin remote (no sign-in, no token in this script).
When a build fails and the GitHub CLI (`gh`) is installed and already signed in, it also reads the failed
steps' log with `gh run view --log-failed` (read-only) and prints the failing lines; the whole failed log
is saved to `$env:TEMP\autopilot-failed-log.txt`. Without `gh` it says so and prints only the failed step.
Usage: powershell -NoProfile -File scripts\wait-for-build.ps1 [-Sha <commit>] [-TimeoutMinutes 30]
Exit codes: 0 build succeeded, 1 build failed (the failed step is printed), 2 timed out or no run found.
#>
param([string]$Sha = (git rev-parse HEAD).Trim(), [int]$TimeoutMinutes = 30)


function Show-FailedLog([string]$Repo, [long]$RunId) {
    $gh = (Get-Command gh -ErrorAction SilentlyContinue).Source
    if (-not $gh -and (Test-Path 'C:\Program Files\GitHub CLI\gh.exe')) { $gh = 'C:\Program Files\GitHub CLI\gh.exe' }
    if (-not $gh) { Write-Host "Log not read: the GitHub CLI (gh) isn't installed."; return }
    & $gh auth status *> $null
    if ($LASTEXITCODE -ne 0) { Write-Host "Log not read: gh isn't signed in."; return }
    $out = Join-Path $env:TEMP 'autopilot-failed-log.txt'
    try {
        # Read-only. Strips the job/step/timestamp prefix so the lines are readable.
        $log = & $gh run view $RunId -R $Repo --log-failed 2>&1 | ForEach-Object { ($_ -replace '^.*?\t.*?\t\d{4}-\d\d-\d\dT[\d:.]+Z ', '') }
        $log | Set-Content -Path $out -Encoding utf8
        Write-Host "Full failed log: $out ($($log.Count) lines)"
        $key = $log | Where-Object { $_ -match '\[FAIL\]|^\s*Failed |Error Message|Assert\.|Expected|Actual|error [A-Z]+\d+|Unhandled|Exception' }
        Write-Host "--- failing lines ---"
        $key | Select-Object -First 60 | ForEach-Object { Write-Host $_ }
        if ($key.Count -gt 60) { Write-Host "(+$($key.Count - 60) more in the file)" }
        Write-Host "--- end ---"
    } catch { Write-Host "Log not read: $($_.Exception.Message)" }
}

$remote = (git remote get-url origin).Trim()
if ($remote -notmatch 'github\.com[:/]([^/]+)/([^/.]+?)(\.git)?$') { Write-Host "Origin is not a GitHub repository: $remote"; exit 2 }
$repo = "$($Matches[1])/$($Matches[2])"
$headers = @{ 'User-Agent' = 'objectworld-autopilot'; Accept = 'application/vnd.github+json' }
$deadline = (Get-Date).AddMinutes($TimeoutMinutes)
$started = Get-Date
Write-Host "Waiting for the build of $Sha in $repo"

while ((Get-Date) -lt $deadline) {
    try {
        $runs = (Invoke-RestMethod -Headers $headers -Uri "https://api.github.com/repos/$repo/actions/runs?head_sha=$Sha").workflow_runs
    } catch {
        Write-Host "GitHub didn't answer ($($_.Exception.Message)); trying again."
        Start-Sleep -Seconds 60; continue
    }
    $run = $runs | Select-Object -First 1
    if (-not $run) {
        if (((Get-Date) - $started).TotalMinutes -gt 5) { Write-Host "No build started for $Sha within 5 minutes."; exit 2 }
    }
    elseif ($run.status -eq 'completed') {
        Write-Host "Build $($run.id): $($run.conclusion)  $($run.html_url)"
        if ($run.conclusion -eq 'success') { exit 0 }
        try {
            $jobs = (Invoke-RestMethod -Headers $headers -Uri "https://api.github.com/repos/$repo/actions/runs/$($run.id)/jobs").jobs
            foreach ($job in $jobs) { foreach ($step in $job.steps) { if ($step.conclusion -eq 'failure') { Write-Host "Failed step: $($step.name)" } } }
        } catch { }
        Show-FailedLog -Repo $repo -RunId $run.id
        exit 1
    }
    Start-Sleep -Seconds 60
}
Write-Host "Gave up waiting after $TimeoutMinutes minutes."
exit 2
