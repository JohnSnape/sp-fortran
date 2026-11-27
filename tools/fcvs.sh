#!/bin/bash
# Run the NIST FCVS Fortran 77 suite (FM*.FOR) through SP Fortran and through the f2c oracle,
# and compare their outputs. The suite is kept outside the project (no licence file in the
# mirror): by default D:/spfortran-build/fcvs/src/FCVS-main.
#   tools/fcvs.sh [FM001 FM002 ...]      (no names: every program; 4 at a time)
# Results: D:/spfortran-build/fcvs/run/NAME/{oracle.out,ours.out,status}, summary at the end.
set -u
proj=$(cd "$(dirname "$0")/.." && pwd)
src=${FCVS_SRC:-/d/spfortran-build/fcvs/src/FCVS-main}
out=/d/spfortran-build/fcvs/run
tools=$out/_tools
mkdir -p "$out" "$tools"

dotnet build "$proj/compiler/SpFortran.Compiler/SpFortran.Compiler.csproj" -v q -nologo -o "$tools/compiler" >/dev/null || { echo "compiler build failed"; exit 1; }
dotnet build "$proj/runtime/SpFortran.Runtime/SpFortran.Runtime.csproj" -v q -nologo -o "$tools/runtime" >/dev/null || { echo "runtime build failed"; exit 1; }
rt=$(cygpath -w "$tools/runtime/SpFortran.Runtime.dll")

one() {
  n=$1
  d=$out/$n
  rm -rf "$d"; mkdir -p "$d/run-o" "$d/run-s" "$d/cs"
  f=$d/$n.FOR
  # the mirror put an extra "PROGRAM FMnnn" line in front of files that already had one: drop it
  if [ "$(sed -n 3p "$src/$n.FOR" | cut -c1-72 | sed "s/ *$//")" = "$(sed -n 1p "$src/$n.FOR" | sed "s/ *$//")" ]; then
    tail -n +3 "$src/$n.FOR" >"$f"
  else cp "$src/$n.FOR" "$f"; fi
  dat=/dev/null; [ -f "$src/$n.DAT" ] && dat=$src/$n.DAT
  # PAUSE waits for the operator to type "go"
  if [ $dat = /dev/null ] && grep -q "^      PAUSE" "$f"; then yes go | head -100 >"$d/go.txt"; dat=$d/go.txt; fi
  # oracle
  if "$proj/tools/oracle.sh" "$d/oracle" "$f" >"$d/oracle.build" 2>&1; then
    (cd "$d/run-o" && "$d/oracle/$n.exe" <"$dat" >"$d/oracle.out" 2>"$d/oracle.err"); orc=$?
  else orc=-1; fi
  # SP Fortran
  if dotnet "$tools/compiler/spfortran.dll" "$(cygpath -w "$d/cs")" "$(cygpath -w "$f")" >"$d/ours.build" 2>&1; then
    cat >"$d/cs/$n.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType><TargetFramework>net9.0</TargetFramework>
    <Nullable>disable</Nullable><ImplicitUsings>disable</ImplicitUsings>
    <AssemblyName>$n</AssemblyName>
    <StartupObject>SpFortranPrograms.${n}_Program</StartupObject>
  </PropertyGroup>
  <ItemGroup><Reference Include="SpFortran.Runtime"><HintPath>$rt</HintPath></Reference></ItemGroup>
</Project>
EOF
    if dotnet build "$d/cs/$n.csproj" -v q -nologo -o "$d/bin" >>"$d/ours.build" 2>&1; then
      (cd "$d/run-s" && SPFORTRAN_TIME_LIMIT=30 "$d/bin/$n.exe" <"$dat" >"$d/ours.out" 2>"$d/ours.err"); rc=$?
      if [ $orc = -1 ]; then st="ORACLE-BUILD"
      elif cmp -s "$d/oracle.out" "$d/ours.out" && [ $(( orc == 0 )) = $(( rc == 0 )) ]; then st="SAME"
      else st="DIFF"; fi
    else st="CS-BUILD"; fi
  else st="COMPILE"; fi
  echo "$st" >"$d/status"
  echo "$n $st"
}
export -f one
export proj src out tools rt

if [ $# -gt 0 ]; then names="$*"; else names=$(cd "$src" && ls FM*.FOR | sed 's/\.FOR$//'); fi
printf '%s\n' $names | xargs -P 4 -I{} bash -c 'one {}'
echo
for s in SAME DIFF COMPILE CS-BUILD ORACLE-BUILD; do
  c=$(grep -l "^$s\$" "$out"/FM*/status 2>/dev/null | wc -l)
  echo "$s: $c"
done
