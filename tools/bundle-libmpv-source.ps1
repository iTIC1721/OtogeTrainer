#
# 배포에 포함하는 libmpv 의 대응 소스(GPL) zip 을 받는다. 릴리스마다 함께 올린다.
#
#   powershell -ExecutionPolicy Bypass -File tools/bundle-libmpv-source.ps1
#
# 결과: artifacts/release/libmpv-source-20260903.zip
#
# 상류의 빌드 스크립트 태그(20260903)가 지워져 새로 묶을 수 없으므로, v0.1.1 릴리스에 올린 zip 을 그대로 쓴다.
# 들어 있는 것: mpv 69e63f425a · FFmpeg 9fc8c785e · mpv-winbuild-cmake 20260903
#
# libmpv 버전을 올릴 때는 fetch-libmpv.ps1 · 여기 · THIRD-PARTY-NOTICES.md 를 함께 고친다.
#
[CmdletBinding()]
param(
    [string]$OutDir
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Name   = 'libmpv-source-20260903.zip'
$Url    = "https://github.com/iTIC1721/OtogeTrainer/releases/download/v0.1.1/$Name"
$Sha256 = '51d68e27121eaf804ca20168bc8abd2aa7086c3faf768a8b0891fbe8bd8cf03f'

$root = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $root 'artifacts\release' }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$zip = Join-Path $OutDir $Name
Write-Host "받는 중: $Url"
Invoke-WebRequest -Uri $Url -OutFile $zip -UseBasicParsing

$actual = (Get-FileHash $zip -Algorithm SHA256).Hash
if ($actual -ne $Sha256) {
    Remove-Item -Force $zip
    throw "소스 zip 해시 불일치: $actual (기대값 $Sha256)"
}

$sizeMb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "완료: $zip ($sizeMb MB)"
