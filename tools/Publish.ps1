# SPDX-License-Identifier: AGPL-3.0-only
[CmdletBinding()]
param([string] $Iscc, [switch] $Versioned, [switch] $DirectoryOnly, [string] $Python = 'python')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/Endfield.CardGame/Endfield.CardGame.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw -Encoding UTF8)).Project.PropertyGroup.Version
$outputName = if ($Versioned) { "portable-$version" } else { 'publish' }
$publish = Join-Path $root "artifacts/$outputName"
if (!(Test-Path -LiteralPath (Join-Path $root 'artifacts/Models/hyperdou.onnx'))) {
    & (Join-Path $PSScriptRoot 'PrepareModels.ps1') -Python $Python
}
# Publish to a clean staging directory. Never mix old DLLs or private files into a build.
$stage = Join-Path $root ('artifacts/stage-' + [Guid]::NewGuid().ToString('N'))
dotnet publish $project -c Release -r win-x64 --self-contained false -p:DebugType=None -p:DebugSymbols=false -o $stage
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
Get-ChildItem -LiteralPath $stage -File -Filter '*.lib' | Remove-Item
foreach ($name in 'Endfield.CardGame.exe','Models/hyperdou.onnx','onnxruntime.dll','OpenCvSharpExtern.dll','LICENSE','THIRD-PARTY.md','licenses/HyperDou.txt') {
    if (!(Test-Path -LiteralPath (Join-Path $stage $name) -PathType Leaf)) { throw "Missing $name." }
}
$files = @(Get-ChildItem -LiteralPath $stage -File -Recurse)
if (@($files | Where-Object Extension -EQ '.onnx').Count -ne 1 -or
    ($files | Where-Object { $_.Name -match '^(coreclr|hostfxr|PresentationFramework|System.Private.CoreLib)\.dll$|\.(pdb|pt|ckpt|jsonl|mp4|lib)$' })) {
    throw 'Unexpected payload. Inspect the staging directory.'
}
if (!$DirectoryOnly) {
    if (!$Iscc) {
        $Iscc = @((Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue).Source,
            "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
            (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Inno Setup 6\ISCC.exe')) |
            Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
    }
    if (!$Iscc) { throw 'Set -Iscc to your Inno Setup 6 compiler, or use -DirectoryOnly.' }
    $translation = Join-Path $root 'artifacts/ref/ChineseSimplified.isl'
    if (!(Test-Path -LiteralPath $translation)) {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($translation))
        $source = 'https://raw.githubusercontent.com/jrsoftware/issrc/d65fe00f2fbe05acad95cf810c3b28b5402853a4/Files/Languages/ChineseSimplified.isl'
        Invoke-WebRequest -Uri $source -OutFile "$translation.partial" -UseBasicParsing
        Move-Item -LiteralPath "$translation.partial" -Destination $translation
    }
    $script = Join-Path $root 'installer/Endfield.CardGame.iss'
    & $Iscc /Q "/DInputDir=$stage" "/DAppVersion=$version" $script
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }
    $setup = Get-Item -LiteralPath (Join-Path $root "artifacts/installer/Endfield-Card-Game-Tool-$version-win-x64.exe")
    Write-Host ("{0}  ({1:N2} MiB)" -f $setup.FullName, ($setup.Length/1MB))
}
if (Test-Path -LiteralPath $publish) {
    $old = Get-Item -LiteralPath $publish
    if (!$old.PSIsContainer -or $old.LinkType -or $old.FullName -ne [IO.Path]::GetFullPath($publish)) {
        throw "Unexpected output path: $publish"
    }
    if (Test-Path -LiteralPath (Join-Path $publish 'Endfield.CardGame.exe')) {
        Rename-Item -LiteralPath $old.FullName -NewName ('previous-' + [Guid]::NewGuid().ToString('N'))
    } elseif (Get-ChildItem -LiteralPath $publish -Force) {
        throw "An unrelated directory already exists: $publish"
    } else { Remove-Item -LiteralPath $publish }
}
Rename-Item -LiteralPath $stage -NewName $outputName
Write-Host ('{0}  ({1:N2} MiB)' -f $publish, (($files | Measure-Object Length -Sum).Sum/1MB))
