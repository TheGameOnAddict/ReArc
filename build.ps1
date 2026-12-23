# Copyright (C) 2026 TheGameOnAddict
# SPDX-License-Identifier: GPL-3.0-only
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = Join-Path $root 'src\ReArcPatcher.cs'
$manifest = Join-Path $root 'src\app.manifest'
$icon = Join-Path $root 'src\ReArc.ico'
$tile = Join-Path $root 'src\ReArcTile.png'
$output = Join-Path $root 'ReArc Patcher.exe'

if (-not (Test-Path -LiteralPath $csc)) {
    throw "The .NET Framework compiler was not found at $csc"
}

& $csc /nologo /target:winexe /platform:x64 /optimize+ /debug- /codepage:65001 `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Web.Extensions.dll `
    /reference:System.Windows.Forms.dll `
    /reference:Microsoft.CSharp.dll `
    /win32manifest:$manifest `
    /win32icon:$icon `
    "/resource:$icon,ReArc.ico" `
    "/resource:$tile,ReArcTile.png" `
    /out:$output `
    $source

if ($LASTEXITCODE -ne 0) {
    throw "ReArc Patcher compilation failed with exit code $LASTEXITCODE"
}

$file = Get-Item -LiteralPath $output
$hash = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash
Set-Content -LiteralPath (Join-Path $root 'SHA256.txt') -Value "$hash  $($file.Name)" -Encoding ASCII
Write-Host "Built $($file.FullName) ($($file.Length) bytes)"
