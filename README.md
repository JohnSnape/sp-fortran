# SP Fortran

Fortran 77 for .NET. Write `.f` files, build and run them with the .NET SDK, and debug them in
Visual Studio 2022 or 2026: breakpoints, Locals, Watch and Step Over work on the Fortran source,
not on generated code.

The output of a compiled program is meant to be byte-identical to the same program built with
the classic Unix `f77` (f2c + libf2c): same FORMAT editing, same list-directed output, same
rounding. It is a sister project of SP COBOL and [SP Basic](https://github.com/JohnSnape/sp-basic).

**Status: release candidate 0.1.0-rc.1.** Please try your own programs on it and
[report what goes wrong](https://github.com/JohnSnape/sp-fortran/issues): a program that won't
compile, output that differs from your usual compiler, or a crash.

## How well it works

- All of ANSI Fortran 77, including NAMELIST, formatted, unformatted and direct-access
  files, INQUIRE, internal files, ENTRY, alternate returns, COMMON and EQUIVALENCE, ASSIGN and
  assigned GOTO, statement functions, and dummy procedures.
- Common extensions: `DO WHILE`, `END DO`, `IMPLICIT NONE`, `INCLUDE`, `INTEGER*1/2/8`,
  `LOGICAL*1/2`, `BYTE`, `REAL*8`, `COMPLEX*16`, `DOUBLE COMPLEX`, `!` comments, DEC tab-format
  lines.
- On the NIST FCVS Fortran 77 validation suite, 190 of the 192 programs produce output
  byte-identical to f2c's. The other two can't be built by f2c, and they pass their own checks.
- The Visual Studio editor extension colours Fortran (comments, keywords, intrinsics, strings,
  labels, the continuation mark, sequence numbers in columns 73-80) and draws guides at
  columns 6, 7 and 72.

## Install

You need Windows 10 or 11 and the [.NET 9 SDK](https://dot.net). Visual Studio 2022 or 2026 is
optional.

1. Download `SpFortran-0.1.0-rc.1.zip` from the
   [Releases page](https://github.com/JohnSnape/sp-fortran/releases) and unzip it.
2. Close Visual Studio, then run:

   ```
   powershell -ExecutionPolicy Bypass -File install.ps1
   ```

   It puts the compiler package in `%LOCALAPPDATA%\SP Fortran\feed`, installs the project
   template, and starts Visual Studio's extension installer, which asks before installing.
   Add `-NoEditor` to skip the Visual Studio part.

## Your first program

```
dotnet new fortran -o Hello
cd Hello
dotnet run
```

In Visual Studio, use File > New > Project > **Fortran 77 Console App**. F5 runs the program,
and you set breakpoints by clicking in the margin of a `.f` file.

A project file is one line, `<Project Sdk="SpFortran.Sdk/0.1.0-rc.1" />`, plus the
`nuget.config` the template makes. Every `.f`, `.for` and `.f77` file in the folder is part of
the program. `.inc` files are INCLUDE files. You can set these options in a `<PropertyGroup>`:

| Option | Effect |
|---|---|
| `<FortranSave>true</FortranSave>` | local variables keep their values between calls, as on VAX and many old compilers |
| `<FortranLongLines>true</FortranLongLines>` | statements may run past column 72 |

Compile errors appear in the Error List (or on the command line) at the Fortran file and line,
with a hint for the common mistakes: code before column 7, text past column 72, a missing END,
an undefined subroutine.

## Known limits

- Recursion works with the Fortran 90 form `RECURSIVE FUNCTION F(N) RESULT(R)` (and `RECURSIVE SUBROUTINE`). A function can't call itself by its own name as the result variable, as in `F = N * F(N-1)`.
- Free-form source works for files ending `.f90`, `.f95`, `.f03` or `.f08` (and `--free` on the command line makes every file free form). Fortran 90 modules work too: `MODULE`, `CONTAINS`, `END MODULE` and `USE`. Internal procedures work too (`CONTAINS` in a program or procedure, with the host's variables visible to them). Also accepted: `EXIT`, `CYCLE`, named and unnamed `DO ... END DO`, `SELECT CASE`, `==` and `/=`, `TRIM`, `LEN_TRIM` and `ADJUSTL`. Derived types work: `TYPE name ... END TYPE`, `TYPE(name) :: x`, components with `%`, nested types, array components, arrays of types, default values, structure constructors, and types in modules, as arguments and as function results. Allocatable arrays work too: `ALLOCATABLE` with `(:)` bounds, `ALLOCATE` (with `STAT=`), `DEALLOCATE`, `ALLOCATED`, `SIZE`, `LBOUND` and `UBOUND`, as locals, in modules and as arguments. Whole-array arithmetic works for whole arrays: `A = 0`, `C = A * B + 1`, `A = SQRT(B)`, `A = [1, 2, 3]`, `PRINT *, A / 2`, and `SUM`, `PRODUCT`, `MAXVAL`, `MINVAL`, `COUNT`, `ANY`, `ALL` and `DOT_PRODUCT`. Array sections work too: `A(2:4)`, `A(:,1)`, `A(::2)`, `A(5:1:-1)`, in expressions, on the left of `=`, in `PRINT` and `READ`, and as arguments. `WHERE` (the one-line form and the block with `ELSEWHERE`) and `FORALL` (one line or a block) work too. So does `MATMUL` (matrix times matrix, matrix times vector, vector times matrix) on whole numeric arrays, and `TRANSPOSE` turns a two-dimensional array of any numeric or LOGICAL type on its side. `RESHAPE(SOURCE, [2, 3])` fills an array of the shape you give, with an optional `PAD`, and `SPREAD(SOURCE, DIM, NCOPIES)` copies a value or an array along a new dimension, and `PACK(ARRAY, MASK [, VECTOR])` gathers the elements where the mask is true into a vector, and `UNPACK(VECTOR, MASK, FIELD)` puts them back, and `CSHIFT(ARRAY, SHIFT [, DIM])` rotates the elements round, and `EOSHIFT(ARRAY, SHIFT [, BOUNDARY, DIM])` shifts them and fills the gap. `SUM`, `PRODUCT`, `MAXVAL`, `MINVAL`, `COUNT`, `ANY` and `ALL` take `DIM` and `MASK` (`SUM(A, 1)`, `SUM(A, MASK=A > 0)`, `COUNT(A > 0, DIM=2)`), `MAXLOC` and `MINLOC`, `SHAPE`, `MERGE` and `SIZE` of an array expression work, `RESHAPE` takes `ORDER=`, and the array functions take their arguments by keyword (`SPREAD(SOURCE=V, DIM=1, NCOPIES=3)`). The rest of Fortran 90 is not: `INTERFACE`, pointers, the other array functions, allocatable `CHARACTER` and derived-type arrays, type extension and type-bound procedures, and `REAL*16`. NAMELIST works on external units, not on internal files, and a name in the input may be followed by a subscript but not by a range or a substring. Neither are VAX
  `STRUCTURE`/`RECORD` and Cray pointers.
- Watch expressions in the debugger use C# syntax with 0-based indexes. To see the Fortran
  element `TABLE(3)`, type `TABLE[2]`.
- There is no IntelliSense (completion, go to definition) for Fortran names.
- It has been tested on Windows only.

## Reporting a bug

Please include:
- the smallest program that shows the problem;
- what you expected, and if you have it, the output from another compiler;
- what SP Fortran did, with the error message or output.

Programs that read input or files need those files too.

## Building from source

- `tools\make-release.ps1` builds the SDK package, the template and the VSIX into `dist\`, and
  zips them.
- `tools\run-f.ps1 PROGRAM.f [MORE.f]` compiles and runs a program straight from the source
  tree. Its switches are `-Save`, `-LongLines` and `-NoRun`.
- `tools\run-tests.ps1` runs the regression tests. Each one is compared byte for byte with the
  program built by netlib f2c and gcc (`tools\oracle.sh`; the expected outputs are kept in
  `tests\expected`).
- `tools\fcvs.sh` runs the FCVS suite.
- `editor\vs-test\run-vs-test.ps1` drives a Visual Studio experimental instance.

How it was built is described in [SPIKE1.md](SPIKE1.md) through [SPIKE4.md](SPIKE4.md), and
design decisions are logged in [DECISIONS.md](DECISIONS.md).

## Licence

MIT (see [LICENSE](LICENSE)). The run-time library's I/O and intrinsics are ported from libf2c
(AT&T, Lucent Technologies and Bellcore). Its notice is in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
