<#
.SYNOPSIS
Runs the connector integration tests against throwaway SQL Server, PostgreSQL and Redis servers on
the current kubectl cluster, as an alternative to Docker Desktop.

.DESCRIPTION
The SQL Server image is about 1.6 GB extracted and needs roughly 2 GB of free node disk on top of a
safety margin; on a small node, pulling it can trigger disk pressure and evict other workloads. It
is therefore opt-in: pass -Services mssql,postgres,redis only where there is room.

.EXAMPLE
./scripts/k8s-test-databases.ps1 up     # create namespace, secret and servers; wait until ready
./scripts/k8s-test-databases.ps1 test   # port-forward and run the integration test projects
./scripts/k8s-test-databases.ps1 down   # delete the namespace and everything in it
./scripts/k8s-test-databases.ps1 up -Services mssql,postgres,redis
#>
param(
    [Parameter(Mandatory)][ValidateSet('up', 'test', 'down')][string]$Action,
    [ValidateSet('mssql', 'postgres', 'redis')][string[]]$Services = @('postgres', 'redis')
)

$ErrorActionPreference = 'Stop'
$namespace = 'objectworld-test'
$root = Split-Path $PSScriptRoot -Parent

function Get-Password {
    $encoded = kubectl -n $namespace get secret test-db-credentials -o jsonpath='{.data.password}'
    [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded))
}

switch ($Action) {
    'up' {
        kubectl create namespace $namespace --dry-run=client -o yaml | kubectl apply -f - | Out-Null
        kubectl -n $namespace get secret test-db-credentials 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) {
            # Letters, digits and one of each class SQL Server's complexity rule wants; no characters
            # that need escaping in connection strings.
            $password = 'Ow1-' + (-join ((48..57) + (65..90) + (97..122) | Get-Random -Count 24 | ForEach-Object { [char]$_ }))
            kubectl -n $namespace create secret generic test-db-credentials --from-literal=password=$password | Out-Null
        }
        if ($Services -contains 'mssql') {
            $stats = kubectl get --raw '/api/v1/nodes' | ConvertFrom-Json
            foreach ($node in $stats.items.metadata.name) {
                $free = (kubectl get --raw "/api/v1/nodes/$node/proxy/stats/summary" | ConvertFrom-Json).node.runtime.imageFs.availableBytes
                if ($free -lt 6GB) {
                    throw "Node $node has $([math]::Round($free / 1GB, 1)) GB free for images; SQL Server needs about 6 GB to pull safely. Leave out mssql."
                }
            }
        }
        # Apply only the chosen services: each is a Deployment and a Service with the same name.
        $documents = (Get-Content (Join-Path $root 'tests/k8s/test-databases.yaml') -Raw) -split '(?m)^---\s*$'
        $chosen = $documents | Where-Object { $_ -match '(?m)^\s+name:\s+(\S+)' -and $Services -contains $Matches[1] }
        ($chosen -join "`n---`n") | kubectl apply -f -
        foreach ($app in $Services) {
            kubectl -n $namespace rollout status deployment/$app --timeout=10m
        }
    }

    'test' {
        $password = Get-Password
        $running = kubectl -n $namespace get deployments -o jsonpath='{.items[*].metadata.name}'
        $forwards = @(
            @{ Service = 'mssql'; Local = 14330; Remote = 1433 },
            @{ Service = 'postgres'; Local = 15432; Remote = 5432 },
            @{ Service = 'redis'; Local = 16379; Remote = 6379 }
        ) | Where-Object { ($running -split ' ') -contains $_.Service } | ForEach-Object {
            Start-Process kubectl -ArgumentList @('-n', $namespace, 'port-forward', "service/$($_.Service)", "$($_.Local):$($_.Remote)") -PassThru -WindowStyle Hidden
        }
        try {
            Start-Sleep -Seconds 3
            # Services that aren't running are left unset, so their tests skip (or use Docker if available).
            if ($running -match 'mssql') { $env:OBJECTWORLD_TEST_MSSQL = "Server=127.0.0.1,14330;User ID=sa;Password=$password;TrustServerCertificate=True;Encrypt=False" }
            if ($running -match 'postgres') { $env:OBJECTWORLD_TEST_POSTGRES = "Host=127.0.0.1;Port=15432;Username=objectworld;Password=$password;Database=objectworld" }
            if ($running -match 'redis') { $env:OBJECTWORLD_TEST_REDIS = "127.0.0.1:16379,password=$password" }
            dotnet test (Join-Path $root 'tests/ObjectWorld.Extensions.Sql.IntegrationTests') --blame-hang-timeout 300s
            $sql = $LASTEXITCODE
            dotnet test (Join-Path $root 'tests/ObjectWorld.Extensions.Redis.IntegrationTests') --blame-hang-timeout 300s
            if ($sql -ne 0 -or $LASTEXITCODE -ne 0) { exit 1 }
        }
        finally {
            Remove-Item Env:OBJECTWORLD_TEST_MSSQL, Env:OBJECTWORLD_TEST_POSTGRES, Env:OBJECTWORLD_TEST_REDIS -ErrorAction SilentlyContinue
            $forwards | Stop-Process -ErrorAction SilentlyContinue
        }
    }

    'down' {
        kubectl delete namespace $namespace --ignore-not-found
    }
}
