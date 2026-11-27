<#
  Compile a Fortran 77 program with SP Fortran and run it.
  Usage:  powershell -File tools\run-f.ps1 PROGRAM.f [MORE.f ...] [-Save] [-LongLines] [-NoRun]
  All the files make one program (a main program and its subroutines and functions).
  -Save: local variables keep their values between calls, as on compilers that made every
  variable static.  -LongLines: statements may run past column 72.
  The generated C#, project and exe go to BUILD\run\NAME\, where BUILD is $env:SPFORTRAN_BUILD
  (default: D:\spfortran-build if it exists, else %TEMP%\spfortran-build); the program runs in the
  folder you started from, so its data files land there.
#>
param([Parameter(Mandatory = $true, ValueFromRemainingArguments = $true)][string[]]$Files,
      [switch]$Save, [switch]$LongLines, [switch]$NoRun)

$ErrorActionPreference = 'Stop'
$proj = Split-Path -Parent $PSScriptRoot
$srcs = @($Files | ForEach-Object { (Resolve-Path $_).Path })
$n = [IO.Path]::GetFileNameWithoutExtension($srcs[0])
$cls = ($n -replace '[^A-Za-z0-9_]', '_'); if ($cls -match '^\d') { $cls = '_' + $cls }
$buildRoot = if ($env:SPFORTRAN_BUILD) { $env:SPFORTRAN_BUILD } elseif (Test-Path 'D:\spfortran-build') { 'D:\spfortran-build' } else { Join-Path $env:TEMP 'spfortran-build' }
$work = Join-Path $buildRoot "run\$n"
New-Item -ItemType Directory -Force $work | Out-Null
$compiler = Join-Path $work '_compiler\spfortran.dll'

$b = dotnet build (Join-Path $proj 'compiler\SpFortran.Compiler\SpFortran.Compiler.csproj') -v q -nologo -o (Join-Path $work '_compiler') 2>&1
if ($LASTEXITCODE -ne 0) { $b | Select-String ' error '; exit 1 }

$flags = @(); if ($Save) { $flags += '--save' }; if ($LongLines) { $flags += '--long-lines' }
dotnet $compiler $work $srcs $flags
if ($LASTEXITCODE -ne 0) { exit 1 }

$ref = Join-Path $proj 'runtime\SpFortran.Runtime\SpFortran.Runtime.csproj'
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
    <Nullable>disable</Nullable><ImplicitUsings>disable</ImplicitUsings>
    <AssemblyName>$n</AssemblyName>
    <StartupObject>SpFortranPrograms.${cls}_Program</StartupObject>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include="$ref" /></ItemGroup>
</Project>
"@ | Set-Content -Encoding utf8 (Join-Path $work "$n.csproj")

$b = dotnet build (Join-Path $work "$n.csproj") -v q -nologo -o (Join-Path $work 'bin') 2>&1
if ($LASTEXITCODE -ne 0) { $b | Select-String ' error ' | Select-Object -First 30; exit 1 }
$exe = Join-Path $work "bin\$n.exe"
if ($NoRun) { "Built $exe"; exit 0 }
& $exe
exit $LASTEXITCODE
