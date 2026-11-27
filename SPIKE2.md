# SP Fortran spike 2: the rest of Fortran 77's files and argument passing

Done 2026-11-26. Goal: the Fortran 77 features spike 1 left out, still byte-identical to the
f2c + libf2c build.

## Result

**12 regression tests pass** (`tools\run-tests.ps1`): the 9 from spike 1 and 3 new ones.

| Test | What it covers |
|---|---|
| UNFDIR | unformatted sequential files (records of different shapes, an empty record, INTEGER*2, LOGICAL, COMPLEX, CHARACTER items, reading part of a record, END=, two BACKSPACEs, IOSTAT at end), unformatted direct access (records written out of order, a hole, a short record read with ERR=, reading past the end), formatted direct access (blank-padded fixed-length records, no newlines), INQUIRE by unit and by file (ACCESS, FORM, RECL, NEXTREC, SEQUENTIAL, DIRECT, OPENED, EXIST, NAME, NAMED, NUMBER), list-directed READ and WRITE on an internal file, a FORMAT label held in an ASSIGNed variable. **The three data files the program writes are compared byte for byte too.** |
| PROCS | functions passed as arguments (to an integrator, and passed on one level further), an INTRINSIC function passed (SIN), a subroutine passed and called for each array element, alternate returns (`CALL S(I, *21, *22)` / `RETURN 1`), a single variable, a COMMON scalar and a constant passed to array dummies, a REAL array used as INTEGER workspace and an INTEGER array as REAL (whole and from an element on), a `CHARACTER*(*)` function whose length comes from the caller |
| ENTRY | a subroutine with three entry points (a stack: INIT / PUSH / POP), a REAL FUNCTION with a second ENTRY sharing its setup |

**One hand-checked output (`tests\PROCS.f77.out`):** passing the intrinsic SIN as an argument
prints `****` in the f2c build: with `-R`, f2c passes the C library's double-precision `sin`
where the program expects a REAL function, so the caller reads garbage. SP Fortran prints the
right value, 2.000329. Everything else in PROCS matches f2c exactly.

## What was built

- **Runtime** (`Unf.cs`, ported from libf2c `sue.c`, `uio.c`, `due.c`, `dfe.c`, `inquire.c`,
  `rsli.c`, `ilnw.c`): unformatted records with libf2c's 4-byte length before and after each
  one; direct-access records at `(REC-1)*RECL` bytes; formatted direct records padded with
  blanks; BACKSPACE for all three kinds of file; INQUIRE answering exactly what libf2c answers,
  including its habit of remembering a closed unit's FORM and RECL; list-directed internal
  files. OPEN takes ACCESS='DIRECT', RECL=, FORM='UNFORMATTED' and ACCESS='APPEND'.
- **I/O error routing like f2c's**: with only ERR= (or only END=) any error or end of file goes
  there; with both, end of file goes to END= and errors to ERR=; with IOSTAT=, only the matching
  sign jumps. Errors raised "under ERR=" and "under END=" follow libf2c (for example, a short
  direct-access record is reported as end of file but through ERR=).
- **Dummy procedures**: a dummy argument that is called (or declared EXTERNAL) becomes a C#
  delegate parameter. Its signature comes from the first call inside the subprogram, or from the
  procedure the caller passes, and the two are unified across the whole program over a few
  dry-run passes of the emitter. Subprograms are passed as method groups, intrinsics as small
  lambdas, dummy procedures are passed on unchanged.
- **Alternate returns**: a subroutine with `*` dummies returns which one to take; the caller's
  `CALL` becomes a `switch` of `goto`s.
- **A variable passed to an array dummy** lives in a one-element array (still a `ref` local, so
  the debugger shows it as before). A COMMON variable is passed as a view of the COMMON block,
  and an expression as a fresh one-element array.
- **An array passed as another type** (the old work-array trick) is kept in bytes, and the callee
  gets a view of the same bytes as its own type (`W.As<int>(0)`).
- **CHARACTER*(*) functions** get their result length from the caller's declaration, as passed
  by f2c.
- **ENTRY**: the subprogram becomes one private method entered through a `switch`, and each
  entry name (and the subprogram's own name) a one-line public method that calls it. Arguments
  an entry doesn't have are passed as blanks. In a FUNCTION the entry names are the same result
  variable.

## Test tool change

The oracle now runs f2c with `-K` (K&R C) and gcc with `-std=gnu89`. With f2c's ANSI
prototypes, gcc 16 refuses a program that passes one array as two different types, which is
legal Fortran 77. Every expected output from spike 1 was rebuilt this way and came out
byte-identical.

## Still not done

- NAMELIST.
- ENTRY points of a different type from their FUNCTION, ENTRY in a CHARACTER*(*) function,
  alternate returns through an ENTRY.
- Passing a dummy scalar argument on to an array dummy (a scalar of the caller, so there is no
  storage to view as an array).
- A LOGICAL*1 or LOGICAL*2 item in unformatted I/O is written as 4 bytes (bool doesn't remember
  its declared size).
- Visual Studio integration (MSBuild SDK, `dotnet new` template, the VSIX) and the hands-on IDE
  debugging check.
- A corpus run: the NIST FCVS Fortran 77 suite and netlib codes such as LINPACK and EISPACK.
