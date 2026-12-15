<#
Waits for the GitHub build of a commit pushed to this repository's origin, and reports how it ended.
Reads only the public GitHub API for the repository named by the origin remote (no sign-in, no token).
Usage: powershell -NoProfile -File scripts\wait-for-build.ps1 [-Sha <commit>] [-TimeoutMinutes 30]
Exit codes: 0 build succeeded, 1 build failed (the failed step is printed), 2 timed out or no run found.
#>
param([string]$Sha = (git rev-parse HEAD).Trim(), [int]$TimeoutMinutes = 30)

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
        exit 1
    }
    Start-Sleep -Seconds 60
}
Write-Host "Gave up waiting after $TimeoutMinutes minutes."
exit 2
