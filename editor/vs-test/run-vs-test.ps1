# SP Fortran inside real Visual Studio (the 2022 experimental instance).
#
#   powershell -ExecutionPolicy Bypass -File tools\build-editor.ps1 -Deploy   # first
#   powershell -ExecutionPolicy Bypass -File editor\vs-test\run-vs-test.ps1
#
# Makes a project from the template, opens it in a Visual Studio window, and drives it through
# DTE automation only (no keystrokes or mouse input, so nothing can be typed into another window):
#   - Program.f opens with the SP Fortran editor (its content type),
#   - the project builds,
#   - breakpoints set in Program.f are hit (in the main program and in a subroutine), the
#     debugger shows the Fortran file and line, and the Locals window has the Fortran variables
#     with the right values,
#   - Step Over moves to the next Fortran statement.
# Closes Visual Studio afterwards.
param([int]$Version = 0)   # -Version 18: test in Visual Studio 2026
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\dte.ps1"

$dir = Join-Path $env:TEMP ('spfortran-vs-test-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $dir | Out-Null
Push-Location $dir
cmd /c "dotnet new fortran -o Hello >nul 2>&1"
Pop-Location
if (-not (Test-Path "$dir\Hello\Program.f")) { throw "dotnet new fortran failed (run tools\install.ps1 or install the template)" }
cmd /c "dotnet restore `"$dir\Hello\Hello.csproj`" >nul 2>&1"

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if ($Version) { $vs = & $vswhere -version "[$Version.0,$($Version + 1).0)" -latest -products * -property installationPath }
else {
    $vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VSSDK -property installationPath
    if (-not $vs) { $vs = & $vswhere -version '[17.0,19.0)' -latest -products * -property installationPath }
}
"Visual Studio: $vs"
$p = Start-Process "$vs\Common7\IDE\devenv.exe" -ArgumentList "/rootsuffix Exp `"$dir\Hello\Hello.csproj`"" -PassThru
$fail = 0
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Win {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  public struct RECT { public int L, T, R, B; }
}
"@
function Save-WindowPicture([IntPtr]$h, [string]$path) {
    $r = New-Object Win+RECT
    [Win]::GetWindowRect($h, [ref]$r) | Out-Null
    $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    [Win]::PrintWindow($h, $hdc, 2) | Out-Null    # PW_RENDERFULLCONTENT
    $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}
function Check($name, [bool]$ok, $detail) {
    if ($ok) { "PASS  $name" } else { $script:fail++; "FAIL  $name`n      $detail" }
}
try {
    $dte = $null
    for ($i = 0; $i -lt 180 -and -not $dte; $i++) { Start-Sleep -Seconds 1; $dte = Get-Dte $p.Id }
    if (-not $dte) { throw "Visual Studio didn't register for automation" }
    for ($i = 0; $i -lt 120; $i++) {
        try { if ($dte.Solution.IsOpen -and $dte.Solution.Projects.Count -gt 0) { break } } catch {}
        Start-Sleep -Seconds 1
    }
    Start-Sleep -Seconds 5

    # ---- the editor
    $src = "$dir\Hello\Program.f"
    Retry { $dte.ItemOperations.OpenFile($src) | Out-Null }
    Start-Sleep -Seconds 2
    # MEF editors report Language = "Plain Text" through DTE, so the colors are checked by a
    # picture of this Visual Studio window, taken below while stopped at the line-14 breakpoint
    Retry { $dte.MainWindow.WindowState = 1 }    # maximized
    $shot = Join-Path $PSScriptRoot ("editor-vs{0}.png" -f $(if ($Version) { $Version } else { 'latest' }))

    # ---- build
    Retry { $dte.Solution.SolutionBuild.Build($true) }
    $failedProjects = Retry { $dte.Solution.SolutionBuild.LastBuildInfo }
    Check 'the project builds in Visual Studio' ($failedProjects -eq 0) "$failedProjects project(s) failed"

    # ---- debugging
    Retry { $dte.Debugger.Breakpoints.Add('', $src, 14) | Out-Null }
    Retry { $dte.Debugger.Breakpoints.Add('', $src, 23) | Out-Null }
    function Wait-Break {
        for ($i = 0; $i -lt 120; $i++) {
            $m = Retry { $dte.Debugger.CurrentMode }
            if ($m -eq 2) { return $true }     # dbgBreakMode
            if ($m -eq 1 -and $i -gt 10) { return $false }   # design mode again: the program ended
            Start-Sleep -Milliseconds 500
        }
        $false
    }
    function Local($name) {
        Retry { foreach ($l in $dte.Debugger.CurrentStackFrame.Locals) { if ($l.Name -eq $name) { return $l.Value } } }
    }
    function Get-Pos() {
        Retry { "{0}:{1}" -f $dte.ActiveDocument.Name, $dte.ActiveDocument.Selection.ActivePoint.Line }
    }

    Retry { $dte.Debugger.Go($false) }
    $hit = Wait-Break
    Check 'breakpoint in SUBROUTINE SQUARES (Program.f line 23) is hit' $hit 'no break'
    if ($hit) {
        $fn = Retry { $dte.Debugger.CurrentStackFrame.FunctionName }
        Check 'the debugger shows Program.f at line 23' ((Get-Pos) -eq 'Program.f:23') "at $(Get-Pos)"
        Check 'the stack frame is SQUARES' ($fn -match 'SQUARES') "function = $fn"
        Check 'Locals: I = 1' ((Local 'I') -eq '1') "I = $(Local 'I')"
        Check 'Locals: N = 10 (a dummy argument)' ((Local 'N') -eq '10') "N = $(Local 'N')"
        Retry { $dte.Debugger.StepOver($true) }
        Check 'Step Over goes to the DO terminal statement (line 24)' ((Get-Pos) -eq 'Program.f:24') "at $(Get-Pos)"
        Retry { $dte.Debugger.Breakpoints.Item(2).Delete() }
        Retry { $dte.Debugger.Go($false) }
        $hit = Wait-Break
        Check 'breakpoint in the main program (line 14) is hit' $hit 'no break'
        if ($hit) {
            Check 'the debugger shows Program.f at line 14' ((Get-Pos) -eq 'Program.f:14') "at $(Get-Pos)"
            Check 'Locals: I = 1, N = 10' ((Local 'I') -eq '1' -and (Local 'N') -eq '10') "I = $(Local 'I'), N = $(Local 'N')"
            Start-Sleep -Seconds 3
            $p.Refresh()
            Save-WindowPicture $p.MainWindowHandle $shot
            Check 'picture of the editor at the breakpoint saved' ((Test-Path $shot) -and (Get-Item $shot).Length -gt 50000) $shot
            $t = Retry { $dte.Debugger.GetExpression('TABLE[2]', $true, 1000) }
            Check 'Watch: TABLE[2] (Fortran TABLE(3)) = 9' ($t.IsValidValue -and $t.Value -eq '9') "TABLE[2] = $($t.Value)"
            Retry { $dte.Debugger.StepOver($true) }
            Check 'Step Over goes to line 15' ((Get-Pos) -eq 'Program.f:15') "at $(Get-Pos)"
        }
        Retry { $dte.Debugger.Stop($true) }
    }
}
finally {
    # leave break mode first, or Visual Studio asks "stop debugging?" and Quit hangs
    try { if ($dte.Debugger.CurrentMode -ne 1) { $dte.Debugger.Stop($true) } } catch {}
    # opening a .csproj makes an unsaved solution: close it without saving, or Quit asks
    try { Retry { $dte.Solution.Close($false) } } catch {}
    try { Retry { $dte.Quit() } } catch { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
}
"$fail failed"
exit $fail
