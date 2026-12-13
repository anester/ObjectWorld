# A small made-up workload for the Kubernetes extension's live tests, in objectworld-test only.
# Use: k8s-test-workload.ps1 up|down, with KUBECONFIG naming a test cluster.
param([Parameter(Mandatory)][ValidateSet('up', 'down')][string]$Action)
$ErrorActionPreference = 'Stop'
if (-not $env:KUBECONFIG) { throw 'Set KUBECONFIG to the test cluster first; this script never uses the default.' }
$file = Join-Path $PSScriptRoot '..\tests\k8s\test-workload.yaml'
if ($Action -eq 'up') {
    kubectl apply -n objectworld-test -f $file
    kubectl rollout status -n objectworld-test deployment/ow-web --timeout=120s
}
else {
    kubectl delete -n objectworld-test -f $file --ignore-not-found --wait=false
}
if ($LASTEXITCODE -ne 0) { throw "kubectl failed ($LASTEXITCODE)" }
