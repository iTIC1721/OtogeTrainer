#
# 종단 검증. 실제 창 · 재생 엔진 · 임시 DB 로 사용자 시나리오를 돌린다. 사용자 라이브러리는 건드리지 않는다.
#
#   powershell -ExecutionPolicy Bypass -File tools/smoketest.ps1                    # 두 묶음 동시에
#   powershell -ExecutionPolicy Bypass -File tools/smoketest.ps1 -Suite library     # 한 묶음만
#   powershell -ExecutionPolicy Bypass -File tools/smoketest.ps1 -Exe <경로>        # 배포본 등 이미 만든 exe 로
#
# 기본은 "보이지 않는 데스크톱"(Win32 CreateDesktop)에서 돈다. 화면에 창이 뜨지 않고, 커서 · 키보드 · 포커스를
# 건드리지 않으며, 소리도 나지 않는다. (작업 보기의 가상 데스크톱과 다르다 — 그쪽은 입력과 포커스를 공유한다)
#
# -RealInput 은 지금 화면에 창을 띄우고 실제 마우스로 누른다. 1분쯤 PC 사용을 멈춰야 한다.
#
[CmdletBinding()]
param(
    [ValidateSet('all', 'player', 'library')]
    [string]$Suite = 'all',
    [string]$Configuration = 'Debug',
    [string]$Exe,
    [switch]$RealInput,
    [switch]$NoBuild,
    [int]$TimeoutSeconds = 240
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$root    = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\OtogeTrainer.App\OtogeTrainer.App.csproj'

if ($Exe) {
    $target = Get-Item $Exe
}
else {
    if (-not $NoBuild) {
        dotnet build $project -c $Configuration -v q --nologo
        if ($LASTEXITCODE) { throw "빌드 실패 (exit $LASTEXITCODE)" }
    }
    $target = Get-ChildItem (Join-Path $root "src\OtogeTrainer.App\bin\$Configuration") -Filter OtogeTrainer.exe -Recurse |
        Where-Object { $_.FullName -notmatch '\\win-x64\\' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $target) { throw 'OtogeTrainer.exe 가 없습니다. -NoBuild 없이 실행하세요.' }
}

Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

public static class HiddenDesktop
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr devmode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string app, System.Text.StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit,
        uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    const uint GENERIC_ALL = 0x10000000;

    public static IntPtr Create(string name)
    {
        var desktop = CreateDesktopW(name, IntPtr.Zero, IntPtr.Zero, 0, GENERIC_ALL, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        return desktop;
    }

    public static void Close(IntPtr desktop) { CloseDesktop(desktop); }

    public static System.Diagnostics.Process Start(string desktop, string commandLine, string directory)
    {
        var si = new STARTUPINFO();
        si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
        si.lpDesktop = "winsta0\\" + desktop;
        PROCESS_INFORMATION pi;
        if (!CreateProcessW(null, new System.Text.StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, false, 0,
                IntPtr.Zero, directory, ref si, out pi))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var process = System.Diagnostics.Process.GetProcessById(pi.dwProcessId);
        var keep = process.Handle;   // 끝난 뒤에도 ExitCode 를 읽을 수 있게 핸들을 잡아 둔다
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return process;
    }
}
'@

$suites = if ($Suite -eq 'all') { 'player', 'library' } else { , $Suite }
$failed = 0

function Wait-Suite($run, $deadline) {
    $left = [math]::Max(0, [int]($deadline - (Get-Date)).TotalMilliseconds)
    $done = $run.Process.WaitForExit($left)
    if (-not $done) { $run.Process.Kill(); $run.Process.WaitForExit() }

    $log = Join-Path $target.DirectoryName "smoketest-$($run.Suite).log"
    if (Test-Path $log) { Get-Content $log -Encoding UTF8 | Out-Host }
    if (-not $done) { Write-Host "[$($run.Suite)] $TimeoutSeconds 초 안에 끝나지 않아 종료했습니다."; return 1 }
    if ($run.Process.ExitCode) { Write-Host "[$($run.Suite)] exit $($run.Process.ExitCode)"; return 1 }
    return 0
}

if ($RealInput) {
    # 실제 커서를 함께 쓰므로 동시에 돌릴 수 없다
    foreach ($s in $suites) {
        $process = Start-Process $target.FullName -ArgumentList '--smoketest', $s, '--real-input' -PassThru
        $null = $process.Handle
        $failed += Wait-Suite @{ Suite = $s; Process = $process } (Get-Date).AddSeconds($TimeoutSeconds)
    }
}
else {
    # 묶음마다 데스크톱을 따로 준다. 같은 데스크톱이면 서로 창 활성화를 뺏어 재생이 일시정지된다(FR-507)
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $runs = @()
    try {
        foreach ($s in $suites) {
            $name = "OtogeSmoke-$s-$PID"
            $run = @{ Suite = $s; Desktop = [HiddenDesktop]::Create($name); Process = $null }
            $runs += $run
            $run.Process = [HiddenDesktop]::Start($name, "`"$($target.FullName)`" --smoketest $s", $target.DirectoryName)
        }
        foreach ($run in $runs) { $failed += Wait-Suite $run $deadline }
    }
    finally {
        foreach ($run in $runs) {
            if ($run.Process -and -not $run.Process.HasExited) { $run.Process.Kill() }
            [HiddenDesktop]::Close($run.Desktop)
        }
    }
}

if ($failed) { Write-Host "종단 검증 실패: $failed 묶음"; exit 1 }
Write-Host '종단 검증 통과'
