#
# libmpv 를 받아 native/libmpv-2.dll 에 둔다.
#
# DLL 은 120MB 라 저장소에 넣지 않는다(.gitignore). 개발 · 릴리스 빌드 모두 이 스크립트로 같은 빌드를 받는다.
# 상류(shinchiro/mpv-winbuild-cmake)는 오래된 릴리스를 지우므로, 이 저장소의 libmpv-<빌드> 릴리스에 보관한 사본을 받는다.
# 버전을 올릴 때는 DLL 과 대응 소스를 새 libmpv-<빌드> 릴리스에 올리고, 아래 세 값과
# bundle-libmpv-source.ps1 · THIRD-PARTY-NOTICES.md 를 함께 고친다.
#
#   powershell -ExecutionPolicy Bypass -File tools/fetch-libmpv.ps1
#
[CmdletBinding()]
param(
    # 이미 같은 DLL 이 있어도 다시 받는다.
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Windows PowerShell 5.1 의 진행 표시줄은 다운로드를 크게 느리게 만든다

# shinchiro/mpv-winbuild-cmake 릴리스 20260903 — mpv 커밋 69e63f425a
$ArchiveUrl    = 'https://github.com/iTIC1721/OtogeTrainer/releases/download/libmpv-20260903/libmpv-20260903-win-x64.zip'
$ArchiveSha256 = '9780a955b7229eeb154f344782d613f98e0de5eb5f8a70308a82d1a401e2e592'
$DllSha256     = '673e6397920ab64a9c5b3a618f7f16d38854efe72b58665f1f84e4e873b763a4'

$root   = Split-Path -Parent $PSScriptRoot
$native = Join-Path $root 'native'
$dll    = Join-Path $native 'libmpv-2.dll'

if (-not $Force -and (Test-Path $dll) -and (Get-FileHash $dll -Algorithm SHA256).Hash -eq $DllSha256) {
    Write-Host "libmpv 이미 있음: $dll"
    exit 0
}

$work = Join-Path ([IO.Path]::GetTempPath()) ("otoge-libmpv-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $archive = Join-Path $work 'source.zip'
    Write-Host "받는 중: $ArchiveUrl"
    Invoke-WebRequest -Uri $ArchiveUrl -OutFile $archive -UseBasicParsing

    $actual = (Get-FileHash $archive -Algorithm SHA256).Hash
    if ($actual -ne $ArchiveSha256) { throw "아카이브 해시 불일치: $actual (기대값 $ArchiveSha256)" }

    $extracted = Join-Path $work 'libmpv-2.dll'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $entry = $zip.Entries | Where-Object { $_.FullName -match '(^|[\\/])libmpv-2\.dll$' } | Select-Object -First 1
        if (-not $entry) { throw "아카이브에 libmpv-2.dll 이 없습니다." }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $extracted)
    }
    finally { $zip.Dispose() }

    $actual = (Get-FileHash $extracted -Algorithm SHA256).Hash
    if ($actual -ne $DllSha256) { throw "DLL 해시 불일치: $actual (기대값 $DllSha256)" }

    New-Item -ItemType Directory -Force -Path $native | Out-Null
    Copy-Item $extracted $dll -Force
    Write-Host "libmpv 배치 완료: $dll"
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
