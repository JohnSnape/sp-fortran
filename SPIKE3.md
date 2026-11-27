# SP Fortran spike 3: the NIST FCVS Fortran 77 validation suite

Done 2026-11-26. Goal: run the official Fortran 77 test suite, the 1978 Fortran Compiler
Validation System (FCVS 2.1, NIST), through SP Fortran and fix what it finds.

## The suite

192 audit programs, FM001 to FM923 (plus the data files the input tests read), about 1 MB. NIST's
own page is long gone and netlib doesn't carry it, so it came from the GitHub mirror
[gklimowicz/FCVS](https://github.com/gklimowicz/FCVS) of Arnaud Desitter's FCVS 2.1
distribution. It is kept **outside the project** at `D:\spfortran-build\fcvs\src` (the mirror has
no licence file; FCVS is a US government work).

`tools/fcvs.sh [FM001 ...]` builds every program both ways (SP Fortran, and f2c + gcc + libf2c),
runs both, four programs at a time, and compares their output byte for byte. A program that
PAUSEs is given `go` on standard input; one with a `.DAT` file gets that as input.

The mirror put an extra `PROGRAM FMnnn` line in front of 40 files that already began with one. The
runner drops the duplicate before compiling (f2c only got past it by reporting errors and
inventing a dummy main program).

## Result

| | first run | final |
|---|---|---|
| output byte-identical to the f2c build | 150 | **190** |
| different output | 0 | **0** |
| SP Fortran compile error | 40 | 0 |
| generated C# didn't build | 1 | 0 |
| f2c build impossible | 1 | 2 |

The two programs f2c can't build were checked by their own reports:

- **FM257** (PAUSE and STOP): libf2c's PAUSE calls Unix `pause()`, which doesn't link on Windows.
  SP Fortran passes tests 1-5, and test 6 ends the program with `STOP 'P ASS'` as designed.
- **FM903** (formats in character expressions, T and TL on input): f2c writes C that gcc rejects
  (a non-constant static initializer). All 13 of its "inspect" results are among the answers
  the test lists as correct.

FCVS grades itself: across the suite SP Fortran prints **3,347 PASS lines and 6 FAIL lines**, the
same 6 as the f2c build. One is FM001 test 2, which exists to check that a failure gets reported.
The other five, in FM909, compare an internal WRITE against one sample string and say
"N PERMISSIBLE REPRESENTATIONS, SEE NOTES". Each of ours differs from the sample only in what the
notes allow: a blank instead of the optional leading zero (`.3844E+04`), and E as the exponent
letter of D editing. So there are **no real failures**.

## What the suite found (all fixed)

- **ENDFILE on a unit that isn't open** (FM411): libf2c just creates an empty `fort.N` and leaves
  the unit unconnected, so a later unformatted READ connects it as unformatted. We connected it
  as formatted.
- **Alternate returns through an ENTRY** (FM509, FM517, FM719): `ENTRY EN858(IVD019,*,*)`.
- **Adjustable bounds from a COMMON variable** (FM711): the generated C# used the COMMON variable
  before declaring it; the bounds of adjustable arrays are now worked out after every declaration.
- **An assigned GO TO list naming a label twice** (FM013): C# refuses two equal `case` values.
- **T and TL moving back on standard input** (FM903): the current input record is now kept in
  memory, so backward tabbing works on the keyboard and on pipes. libf2c seeks the file instead.
  That fails on a pipe ("can't backspace file"), and also fails on a file, because the seek
  ignores a character it has pushed back. In `tests\CORPUS1.f`, reading `73` with
  `(I5, T1, I1)`, the f2c build stops with a false end of file. SP Fortran gives 73 and 7.

`tests\CORPUS1.f` keeps all five of these in the regression suite (with a hand-checked expected
output, `CORPUS1.f77.out`, because of the libf2c bug). **The suite is 13 tests, all passing.**

## Still not done

- NAMELIST (not in Fortran 77, so FCVS doesn't test it; common in VAX-era code).
- ENTRY of a different type from its FUNCTION; passing a dummy scalar on to an array dummy;
  LOGICAL*1/*2 in unformatted I/O written as 4 bytes.
- Visual Studio integration (MSBuild SDK, `dotnet new` template, VSIX) and the hands-on IDE
  debugging check.
