<#
  Build the SpFortran.Sdk NuGet package into dist\feed (a local package source).
    1. the runtime (Release)   -> stage\spfrt
    2. the compiler (Release)  -> stage\tools   (spfortran.exe + spfortran.dll; needs the .NET 9 runtime)
    3. dotnet pack             -> dist\feed\SpFortran.Sdk.<ver>.nupkg
  The package also goes to %LOCALAPPDATA%\SP Fortran\feed, the folder new projects read (the
  template's nuget.config), and the copy in the NuGet cache is removed so the next restore
  picks up the new build.
#>
$ErrorActionPreference = 'Stop'
$proj  = Split-Path -Parent $PSScriptRoot
$sdk   = Join-Path $proj 'sdk\SpFortran.Sdk'
$stage = Join-Path $sdk 'stage'
$feed  = Join-Path $proj 'dist\feed'

if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force "$stage\spfrt", "$stage\tools", $feed | Out-Null

dotnet build (Join-Path $proj 'runtime\SpFortran.Runtime\SpFortran.Runtime.csproj') -c Release -v q -nologo -o "$stage\spfrt" | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'runtime build failed' }
dotnet build (Join-Path $proj 'compiler\SpFortran.Compiler\SpFortran.Compiler.csproj') -c Release -v q -nologo -o "$stage\tools" | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'compiler build failed' }
Get-ChildItem "$stage\tools" | Where-Object { $_.Name -notmatch '^spfortran\.(exe|dll|runtimeconfig\.json|deps\.json)$' } | Remove-Item -Force -Recurse
Copy-Item (Join-Path $proj 'LICENSE'), (Join-Path $proj 'THIRD-PARTY-NOTICES.md') "$stage\tools"

$ver = ([xml](Get-Content (Join-Path $sdk 'SpFortran.Sdk.csproj'))).Project.PropertyGroup.Version
dotnet pack (Join-Path $sdk 'SpFortran.Sdk.csproj') -o $feed -v q -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'pack failed' }
$userFeed = Join-Path $env:LOCALAPPDATA 'SP Fortran\feed'
New-Item -ItemType Directory -Force $userFeed | Out-Null
Copy-Item (Join-Path $feed "SpFortran.Sdk.$ver.nupkg") $userFeed -Force
$cache = Join-Path $env:USERPROFILE ".nuget\packages\spfortran.sdk\$ver"
if (Test-Path $cache) { Remove-Item -Recurse -Force $cache }
"packed SpFortran.Sdk $ver -> $feed and $userFeed"
