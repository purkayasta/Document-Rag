#!/usr/bin/env pwsh
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

function Write-Step($msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }

Write-Step "Stopping running Document-Rag.Api (if any)"
$api = Get-Process -Name 'Document-Rag.Api' -ErrorAction SilentlyContinue
if ($api) {
    $api | Stop-Process -Force
    Write-Host "  stopped $($api.Count) process(es)" -ForegroundColor Yellow
    Start-Sleep -Milliseconds 500
} else {
    Write-Host "  none running" -ForegroundColor DarkGray
}

Write-Step "Removing bin/ and obj/ folders"
$dirs = Get-ChildItem -Path $root -Recurse -Directory -Force |
    Where-Object { $_.Name -in 'bin', 'obj' }
foreach ($d in $dirs) {
    Write-Host "  deleting $($d.FullName)" -ForegroundColor DarkGray
    Remove-Item -Recurse -Force $d.FullName
}
Write-Host "  removed $($dirs.Count) folder(s)" -ForegroundColor Green

$solution = Join-Path $root 'Document-Rag.slnx'

Write-Step "dotnet clean"
dotnet clean $solution
if ($LASTEXITCODE -ne 0) { Write-Host "clean failed" -ForegroundColor Red; exit $LASTEXITCODE }

Write-Step "dotnet build"
dotnet build $solution
if ($LASTEXITCODE -ne 0) { Write-Host "`nBUILD FAILED" -ForegroundColor Red; exit $LASTEXITCODE }

Write-Host "`nBUILD SUCCEEDED" -ForegroundColor Green
