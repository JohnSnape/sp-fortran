# SP Fortran spike 1: Fortran 77 to C# to .NET

Done 2026-11-25. Goal: compile real Fortran 77 programs to .NET 9 with output byte-identical to
the same program compiled by f2c + gcc + libf2c, and step through the `.f` file in the debugger.

## Result

**9 regression tests pass** (`tools\run-tests.ps1`), each compared byte for byte with the f2c
build (standard output, exit status, and data files where listed):

| Test | What it covers |
|---|---|
| FTEST | the feasibility test program: COMMON, EQUIVALENCE of DOUBLE with INTEGERs, FORMAT I/F/E/G/Z/A, list-directed output, arithmetic IF, computed GO TO, substrings, concatenation, LEN/INDEX/LGT, internal READ, a REAL FUNCTION with PARAMETER |
| FORMATS | every output edit descriptor: Iw.m, F, E, Ew.dEe, D, G across magnitudes, kP scale factors, SP/SS, L, A/Aw, Z, O, X, T, TL, TR, `/`, `:`, Hollerith, apostrophes, nested groups, format reversion, `****` overflow, formats in CHARACTER constants and variables, list-directed output of every type including line wrapping |
| CONTROL | DO with negative, real and zero-trip steps (and the variable's final value), nested DOs sharing a label, GO TO the terminal label, DO WHILE / END DO, block IF / ELSE IF / ELSE, computed and assigned GO TO, arithmetic IF, statement functions, adjustable 2-D arrays, an element passed as an array, CHARACTER*(*) dummies, SAVE + DATA |
| NUMERIC | integer division/MOD/ISIGN/IDIM/MAX/MIN, integer powers incl. negative, mixed-mode rules, every REAL and DOUBLE PRECISION intrinsic, single-precision accumulation, COMPLEX arithmetic and functions, logical operators, integer overflow, character intrinsics |
| INPUT | list-directed READ (separators, quotes, `r*` repeats, `/`, COMPLEX, LOGICAL, implied DO), formatted READ (I, F, A, BZ/BN), READ with END= |
| FILES | OPEN (NEW/OLD/UNKNOWN, ERR=, IOSTAT=), formatted and list-directed files, REWIND, BACKSPACE, appending after reading, CLOSE STATUS='DELETE', ERR= and IOSTAT= on a bad number, internal WRITE to a variable and to a CHARACTER array, internal READ from a substring. The written file is compared too |
| COMMONS | the same COMMON seen with different layouts, CHARACTER in COMMON, blank COMMON, EQUIVALENCE of arrays, of INTEGER*2 with INTEGER, of CHARACTER substrings, BLOCK DATA, DATA with implied DO and repeat counts |
| LINSYS | a LINPACK-style LU solve (GEFA/GESL with AXPY/SCAL/IAMAX on `A(K+1,K)` columns and `A(LDA,*)` dummies): the solution matches to the last bit, rounding errors included; Simpson's rule; a sieve with a LOGICAL array |
| MISC | lower-case source in DEC tab format, IMPLICIT DOUBLE PRECISION, PARAMETER CHARACTER*(*), bounds `0:N` and `-2:2`, INTEGER*2, LOGICAL arrays in COMMON, CHARACTER*8 FUNCTION, PRINT with no list, **two source files** |

The debugger check: `tools\PdbCheck` reads the program's PDB and lists, for every method, the
source lines its sequence points map to. For every program unit they map to the `.f` file
(e.g. LINSYS: all 10 subprograms, lines 16-183 of LINSYS.f), so breakpoints and F10/F11 work in
the Fortran source. Stepping through it by hand in the Visual Studio 2022 IDE is still to do.

## How it works

- `compiler/SpFortran.Compiler` (`spfortran.dll`): reads fixed-form source (`Source.cs`),
  compresses and classifies statements (`Lexer.cs`, `Parser.cs`), resolves types, PARAMETERs,
  COMMON and EQUIVALENCE layout (`Emitter.cs`, `Fold.cs`), and writes one C# file: a static class
  with one static method per program unit and a `#line` before every statement
  (`Emitter.cs`, `Expr.cs`, `Intrinsics.cs`, `IoEmit.cs`).
- `runtime/SpFortran.Runtime`: the libf2c port. `Fmt.cs` (FORMAT engine), `Io.cs` (units,
  records, list-directed I/O), `Files.cs` (OPEN, CLOSE, REWIND, BACKSPACE, ENDFILE), `F.cs`
  (program start, STOP/PAUSE, CHARACTER operations, intrinsics, COMPLEX), `FStr.cs` (CHARACTER),
  `FArr.cs` (array views, COMMON storage).
- `tools/run-f.ps1 PROG.f [MORE.f ...]`: compile, build and run (`-Save`, `-LongLines`, `-NoRun`).
- `tools/run-tests.ps1 [-Only NAME] [-Refresh]`: the regression tests; `tools/oracle.sh` builds the
  f2c reference.

Example, with `PARAMETER (PI = 3.14159265)`, `CIRCLE = PI * R ** 2` becomes
`const float PI = 3.1415927f;` and `CIRCLE = PI * __F.PowK(R, 2);`, and

```fortran
      DO 20 I = 1, N
         WRITE (6, 110) I, TABLE(I), SQRT(TABLE(I))
   20 CONTINUE
```

becomes

```csharp
for (__t2 = N, I = 1; I <= __t2; I++)
{
    __F.Wsfe(6, "(1X,I3,F10.3,E14.5)"); __F.W(I); __F.W(TABLE[I - 1]); __F.W(__F.Sqrt(TABLE[I - 1])); __F.End();
    L20: ;
}
```

with `TABLE` a view of COMMON /SHARED/ and `N` a `ref int` into the same block.

## Not done yet (spike 2 and later)

- Unformatted and direct-access files (REC=), INQUIRE, NAMELIST.
- ENTRY, alternate returns (`CALL S(*10)` / `RETURN 1`), dummy procedures (passing a subroutine
  or function name as an argument, EXTERNAL dummies).
- Passing a scalar to an array dummy, or an array of another type (the "work array" trick).
- CHARACTER*(*) functions, list-directed internal I/O, a FORMAT label held in a variable.
- Visual Studio integration: MSBuild SDK, `dotnet new` template, the VSIX with a fixed-form
  Fortran grammar (reuse SP COBOL's), and the hands-on IDE debugging check.
- A corpus run: the NIST FCVS Fortran 77 test suite (netlib `fcvs21`) and netlib codes such as
  LINPACK and EISPACK, the way SP Basic used the QB64 corpus.
