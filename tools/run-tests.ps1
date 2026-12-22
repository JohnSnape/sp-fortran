<#
  Regression tests: every tests\NAME.f is compiled with SP Fortran and with the oracle (netlib
  f2c + gcc + libf2c, tools\oracle.sh), both are run, and standard output must match byte for
  byte. tests\NAME.in is standard input if it exists. Files a test writes are compared too
  (tests\NAME.files lists them). The oracle's output is kept in tests\expected\NAME.out;
  -Refresh rebuilds it. tests\NAME.f77.out, if present, is a hand-checked expected output that
  wins over the oracle (where f2c's behaviour isn't what Fortran 77 says).
  Usage: powershell -File tools\run-tests.ps1 [-Only NAME] [-Refresh]
#>
param([string]$Only, [switch]$Refresh)
$ErrorActionPreference = 'Stop'
$proj = Split-Path -Parent $PSScriptRoot
$tests = Join-Path $proj 'tests'
$buildRoot = if ($env:SPFORTRAN_BUILD) { $env:SPFORTRAN_BUILD } elseif (Test-Path 'D:\spfortran-build') { 'D:\spfortran-build' } else { Join-Path $env:TEMP 'spfortran-build' }
$work = Join-Path $buildRoot 'tests'
$bash = 'C:\Program Files\Git\bin\bash.exe'
$env:SPFORTRAN_TIME_LIMIT = '20'
$pass = 0; $fail = @()

function RunExe($exe, $dir, $in, $out) {
    New-Item -ItemType Directory -Force $dir | Out-Null
    Get-ChildItem $dir -File | Remove-Item -Force
    $stdin = if (Test-Path $in) { "`"$in`"" } else { 'NUL' }
    cmd /c "cd /d `"$dir`" && `"$exe`" < $stdin > `"$out`" 2> `"$out.err`""
    return $LASTEXITCODE
}

foreach ($f in Get-ChildItem $tests | Where-Object { $_.Extension -in '.f', '.f90' } | Sort-Object Name) {
    $n = $f.BaseName
    if ($Only -and $n -ne $Only) { continue }
    $in = Join-Path $tests "$n.in"
    $exp = Join-Path $tests "expected\$n.out"
    $hand = Join-Path $tests "$n.f77.out"
    $filesList = Join-Path $tests "$n.files"
    $extra = @(); if (Test-Path (Join-Path $tests "$n.more")) { $extra = (Get-Content (Join-Path $tests "$n.more")) | ForEach-Object { Join-Path $tests $_ } }

    if ($Refresh -or -not (Test-Path $exp)) {
        $od = "$work\$n\oracle"
        $unix = @((@($f.FullName) + $extra) | ForEach-Object { $_.Replace('\', '/') })
        & $bash ($proj.Replace('\', '/') + '/tools/oracle.sh') $od.Replace('\', '/') $unix
        if ($LASTEXITCODE -ne 0) { $fail += "$n (oracle didn't build)"; continue }
        $orc = RunExe "$od\$n.exe" "$od\run" $in $exp
        Set-Content -Encoding ascii "$exp.rc" $orc
        if (Test-Path $filesList) { foreach ($x in Get-Content $filesList) { Copy-Item "$od\run\$x" (Join-Path $tests "expected\$n.$x") } }
    }

    $null = powershell -NoProfile -File (Join-Path $proj 'tools\run-f.ps1') $f.FullName $extra -NoRun 2>&1
    $exe = "$buildRoot\run\$n\bin\$n.exe"
    if ($LASTEXITCODE -ne 0) {
        $msg = powershell -NoProfile -File (Join-Path $proj 'tools\run-f.ps1') $f.FullName $extra -NoRun 2>&1 | Select-Object -First 3
        $fail += "$n (compile: $msg)"; continue
    }
    $ours = "$work\$n\ours.out"
    $rc = RunExe $exe "$work\$n\ours" $in $ours
    $want = if (Test-Path $hand) { $hand } else { $exp }
    $same = (Get-FileHash $ours).Hash -eq (Get-FileHash $want).Hash
    $orc = if (Test-Path $hand) { 0 } elseif (Test-Path "$exp.rc") { [int](Get-Content "$exp.rc") } else { 0 }
    if (($orc -eq 0) -ne ($rc -eq 0)) { $same = $false; "   exit codes differ: oracle $orc, ours $rc" }
    if ($same -and (Test-Path $filesList)) {
        foreach ($x in Get-Content $filesList) {
            if ((Get-FileHash "$work\$n\ours\$x").Hash -ne (Get-FileHash (Join-Path $tests "expected\$n.$x")).Hash) { $same = $false; $n = "$n (file $x)" }
        }
    }
    if ($same) { $pass++; "PASS $n" }
    else {
        $fail += $n
        "FAIL $n  (exit $rc)"
        $a = @(Get-Content $want); $b = @(Get-Content $ours)
        Compare-Object $a $b -SyncWindow 0 | Select-Object -First 6 | ForEach-Object { "   " + $_.SideIndicator + " " + $_.InputObject }
        if ((Get-Item "$ours.err").Length -gt 0) { "   stderr: " + ((Get-Content "$ours.err" | Select-Object -First 3) -join ' | ') }
    }
}
""
"$pass passed, $($fail.Count) failed"
if ($fail.Count) { $fail | ForEach-Object { "  $_" }; exit 1 }
