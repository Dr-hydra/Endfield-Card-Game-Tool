# SPDX-License-Identifier: AGPL-3.0-only
# Only for source builds or the optional comparison. End users get the model in Setup.
[CmdletBinding()]
param([string] $Python = 'python', [switch] $Rebuild, [switch] $IncludeBaseline)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$reference = Join-Path $root 'artifacts/ref'
$models = Join-Path $root 'artifacts/Models'
$network = Join-Path $models 'hyperdou.onnx'
$code = '3fb4eb91e401f375e9550fdd7de6428371aa7f7e'
$weights = 'df1e16ebd09de7054aa8a0fac233fa84932fc71f'
$baseline = '57b3914046c2a0877016b8b8830fd07cf5b0ba08'
[void][IO.Directory]::CreateDirectory($models)

function Get-ModelInput([string] $Address, [string] $Destination) {
    if (Test-Path -LiteralPath $Destination -PathType Leaf) { return }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Destination))
    $temp = $Destination + '.partial'
    try {
        Write-Host "Downloading $([IO.Path]::GetFileName($Destination))"
        Invoke-WebRequest -Uri $Address -OutFile $temp -UseBasicParsing
        Move-Item -LiteralPath $temp -Destination $Destination
    } finally {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}

if ($Rebuild -or !(Test-Path -LiteralPath $network)) {
    & $Python -c 'import torch, onnx, onnxruntime, numpy'
    if ($LASTEXITCODE -ne 0) { throw 'Install the build-only Python dependencies in README.md first.' }
    $library = Join-Path $reference "HyperDou-$code"
    $checkpoint = Join-Path $reference "hyperdou-$weights.pt"
    foreach ($file in 'ftt_model.py','hl_gauss.py') {
        Get-ModelInput "https://raw.githubusercontent.com/ysyms/HyperDou/$code/hyperdou/$file" (Join-Path $library "hyperdou/$file")
    }
    Get-ModelInput "https://huggingface.co/ysyms/HyperDou/resolve/$weights/hyperdou_net_v1.0_bf16.pt" $checkpoint
    $candidate = Join-Path $reference 'hyperdou.pending.onnx'
    & $Python -X utf8 (Join-Path $PSScriptRoot 'export_hyperdou.py') $library $checkpoint $candidate
    if ($LASTEXITCODE -ne 0) { throw 'Failed to export and verify HyperDou-Net.' }
    Move-Item -Force -LiteralPath $candidate -Destination $network
}

if ($IncludeBaseline) {
    foreach ($seat in 'landlord','landlord_up','landlord_down') {
        Get-ModelInput "https://huggingface.co/palemoky/douzero-baselines/resolve/$baseline/models_onnx/douzero_WP/$seat.onnx" (Join-Path $models "$seat.onnx")
    }
}
Write-Host "Local model ready: $network"
