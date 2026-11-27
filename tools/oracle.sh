#!/bin/bash
# The test oracle: compile Fortran with netlib f2c (-R: REAL stays single precision; -a: locals
# are automatic unless SAVEd) and gcc against libf2c, then run it.
#   tools/oracle.sh OUTDIR PROGRAM.f [MORE.f ...]      -> OUTDIR/NAME.exe, run with stdin from /dev/null
# f2c and libf2c were built from netlib sources in D:\lp-build (see language-ports\fortran).
set -e
out=$1; shift
mkdir -p "$out"
export PATH=/c/msys64/ucrt64/bin:$PATH TMP="$out" TEMP="$out"
F2CDIR=${F2C_DIR:-/d/lp-build/f2c}    # netlib f2c built in $F2CDIR/src, libf2c in $F2CDIR/libf2c
F2C=$F2CDIR/src/f2c.exe
LIB=$F2CDIR/libf2c
name=$(basename "${1%.*}")
cs=()
for f in "$@"; do
  b=$(basename "${f%.*}")
  cp "$f" "$out/$b.f"
  (cd "$out" && $F2C -R -a -K "$b.f" >/dev/null 2>"$b.f2c.err") || { cat "$out/$b.f2c.err"; exit 1; }
  cs+=("$out/$b.c")
done
gcc -pipe -O -w -fcommon -std=gnu89 -I$LIB "${cs[@]}" $LIB/libf2c.a -lm -o "$out/$name.exe"
